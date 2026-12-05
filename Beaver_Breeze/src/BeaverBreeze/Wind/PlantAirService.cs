using System;
using System.Collections.Generic;
using BeaverBreeze.Core;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Settings;
using Timberborn.BlockSystem;
using Timberborn.Cutting;
using Timberborn.EntitySystem;
using Timberborn.Forestry;
using Timberborn.Growing;
using Timberborn.NaturalResourcesLifecycle;
using Timberborn.NaturalResourcesModelSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Plants in the air, updated only when a plant changes: its model changes (NaturalResourceModel.ModelChanged:
  /// grown, cut, died, revived, gathered) or it is deleted (EntityDeletedEvent).
  ///  - smog: each living plant adds plant cover to its air cells (Covers; SmogService writes them as negative
  ///    sources, SmogParams.PlantUptake). A grown tree covers its crown (the level above its tile) fully and its
  ///    trunk level by half; a bush covers its tile by half, a crop by a third. Per tile, averaged over the tiles
  ///    of a coarse cell, capped at 1 per cell when read.
  ///  - wind: each living plant makes its voxels porous (GameVoxelSource asks VoxelDrag): tree crown 0.3, trunk
  ///    0.1, bush 0.2, crop 0.05, x "Plants slow the wind". Changed voxels are collected and their cells
  ///    re-rasterised at most every FlushInterval ticks (WindGridService.RefreshCells), which bumps only the grid's
  ///    DragVersion: the live air flow picks it up, the sweep is not recomputed.
  /// Saplings count for Sapling of a grown plant in both; stumps and dead plants for nothing.
  /// </summary>
  public class PlantAirService : ILoadableSingleton, ITickableSingleton, IUnloadableSingleton {

    private const int FlushInterval = 25;

    /// <summary>A sapling's share of a grown plant's smog cover and porosity.</summary>
    private const float Sapling = 0.25f;

    // Smog cover per tile.
    private const float TreeCrownCover = 1f;
    private const float TreeTrunkCover = 0.5f;
    private const float BushCover = 0.5f;
    private const float CropCover = 1f / 3f;

    // Porosity per voxel ("Plants slow the wind" 100%).
    private const float TreeCrownDrag = 0.3f;
    private const float TreeTrunkDrag = 0.1f;
    private const float BushDrag = 0.2f;
    private const float CropDrag = 0.05f;

    /// <summary>Plants initialised and not yet taken in (TreeSwayPatches).</summary>
    private static readonly List<NaturalResourceModel> Pending = new();

    private enum Kind { Tree, Bush, Crop }

    private sealed class Plant {
      public NaturalResourceModel Model;
      public BlockObject Block;
      public LivingNaturalResource Living;
      public Cuttable Cuttable;
      public Growable Growable;
      public Kind Kind;
      public Vector3Int Voxel;
      /// <summary>Voxel drag bytes written for it: trunk / own tile, and crown (trees); -1 = none yet.</summary>
      public int Trunk = -1, Crown = -1;
      /// <summary>Cover added to cells (-1 = none): own tile / trunk, crown.</summary>
      public int CoverCell0 = -1, CoverCell1 = -1;
      public float Cover0, Cover1;
      public bool Dirty;
    }

    private readonly WindGridService _windGridService;
    private readonly BeaverBreezeSettings _settings;
    private readonly EventBus _eventBus;
    private readonly Dictionary<NaturalResourceModel, Plant> _plants = new();
    private readonly List<Plant> _dirty = new();
    private readonly Dictionary<int, float> _covers = new();
    private readonly HashSet<int> _dirtyCells = new();

    private byte[] _voxelDrag = Array.Empty<byte>();
    private int _mapX, _mapY, _mapZ;
    private WindGrid _grid;
    private int _sinceFlush = FlushInterval;

    public PlantAirService(WindGridService windGridService, BeaverBreezeSettings settings, EventBus eventBus) {
      _windGridService = windGridService;
      _settings = settings;
      _eventBus = eventBus;
    }

    public static void Register(NaturalResourceModel model) {
      lock (Pending) {
        Pending.Add(model);
      }
    }

    /// <summary>
    /// Plant cover per air cell of CoversGrid (cell index -> cover; cap at 1 when reading). Changes only when a
    /// plant changes.
    /// </summary>
    public IReadOnlyDictionary<int, float> Covers => _covers;

    /// <summary>The grid Covers are indexed for (null before the first update).</summary>
    public WindGrid CoversGrid => _grid;

    public int PlantCount => _plants.Count;

    public void Load() {
      _windGridService.PlantPorosity = VoxelDrag;
      _settings.PlantWindDragPercent.ValueChanged += OnDragSettingChanged;
      _eventBus.Register(this);
    }

    public void Unload() {
      _windGridService.PlantPorosity = null;
      _settings.PlantWindDragPercent.ValueChanged -= OnDragSettingChanged;
      _eventBus.Unregister(this);
      lock (Pending) {
        Pending.Clear();
      }
      foreach (var plant in _plants.Values) {
        plant.Model.ModelChanged -= OnModelChanged;
      }
      _plants.Clear();
      _dirty.Clear();
      _covers.Clear();
    }

    /// <summary>Porosity a plant gives an open voxel (0 = none). Main thread (grid rasterisation).</summary>
    public float VoxelDrag(int x, int y, int z) {
      if ((uint) x >= (uint) _mapX || (uint) y >= (uint) _mapY || (uint) z >= (uint) _mapZ) {
        return 0f;
      }
      return _voxelDrag[x + _mapX * (y + _mapY * z)] / 255f;
    }

    [OnEvent]
    public void OnEntityDeleted(EntityDeletedEvent e) {
      var model = e.Entity.GetComponent<NaturalResourceModel>();
      if (model == null || !_plants.TryGetValue(model, out var plant)) {
        return;
      }
      model.ModelChanged -= OnModelChanged;
      _plants.Remove(model);
      plant.Dirty = false;
      if (_grid != null) {
        SetCover(plant, -1, 0f, -1, 0f);
        WriteDrag(_grid, plant, 0, 0);
      }
    }

    private void OnModelChanged(object sender, EventArgs e) {
      if (sender is NaturalResourceModel model && _plants.TryGetValue(model, out var plant)) {
        MarkDirty(plant);
      }
    }

    private void OnDragSettingChanged(object sender, int percent) => MarkAllDirty();

    private void MarkDirty(Plant plant) {
      if (!plant.Dirty) {
        plant.Dirty = true;
        _dirty.Add(plant);
      }
    }

    private void MarkAllDirty() {
      foreach (var plant in _plants.Values) {
        MarkDirty(plant);
      }
    }

    public void Tick() {
      _sinceFlush++;
      TakePending();
      var grid = _windGridService.Grid;
      if (grid == null) {
        return;
      }
      if (grid != _grid) {
        Reset(grid);
      }
      if (_dirty.Count > 0) {
        using var perf = BreezePerf.PlantUpdate.Measure();
        foreach (var plant in _dirty) {
          if (plant.Dirty) {
            plant.Dirty = false;
            Update(grid, plant);
          }
        }
        _dirty.Clear();
      }
      if (_dirtyCells.Count > 0 && _sinceFlush >= FlushInterval) {
        _sinceFlush = 0;
        _windGridService.RefreshCells(_dirtyCells);
        _dirtyCells.Clear();
      }
    }

    /// <summary>
    /// A new grid (load, cell size, map height): covers are rebuilt for its cells; voxel drag is kept if the map
    /// size is the same (the new grid was rasterised with it).
    /// </summary>
    private void Reset(WindGrid grid) {
      _grid = grid;
      _dirtyCells.Clear();
      _covers.Clear();
      var resized = grid.MapX != _mapX || grid.MapY != _mapY || grid.MapZ != _mapZ;
      if (resized) {
        _mapX = grid.MapX;
        _mapY = grid.MapY;
        _mapZ = grid.MapZ;
        _voxelDrag = new byte[_mapX * _mapY * _mapZ];
      }
      foreach (var plant in _plants.Values) {
        plant.CoverCell0 = plant.CoverCell1 = -1;
        if (resized) {
          plant.Trunk = plant.Crown = -1;
        }
        MarkDirty(plant);
      }
    }

    private void Update(WindGrid grid, Plant plant) {
      if (!plant.Model || !plant.Block.Positioned) {
        return;
      }
      var alive = !(plant.Living && plant.Living.IsDead)
                  && !(plant.Cuttable && plant.Cuttable.Yielder != null && plant.Cuttable.Yielder.IsYieldRemoved);
      if (!alive) {
        SetCover(plant, -1, 0f, -1, 0f);
        WriteDrag(grid, plant, 0, 0);
        return;
      }
      var stage = !plant.Growable || plant.Growable.IsGrown ? 1f : Sapling;
      var perTile = stage / (grid.CellSize * grid.CellSize * grid.LayerHeight);
      var drag = stage * _settings.PlantWindDragPercent.Value / 100f;
      var c = plant.Block.Coordinates;
      switch (plant.Kind) {
        case Kind.Tree:
          SetCover(plant, CellOf(grid, c.x, c.y, c.z), TreeTrunkCover * perTile,
                   CellOf(grid, c.x, c.y, c.z + 1), TreeCrownCover * perTile);
          WriteDrag(grid, plant, Byte(TreeTrunkDrag * drag), Byte(TreeCrownDrag * drag));
          break;
        case Kind.Bush:
          SetCover(plant, CellOf(grid, c.x, c.y, c.z), BushCover * perTile, -1, 0f);
          WriteDrag(grid, plant, Byte(BushDrag * drag), 0);
          break;
        default:
          SetCover(plant, CellOf(grid, c.x, c.y, c.z), CropCover * perTile, -1, 0f);
          WriteDrag(grid, plant, Byte(CropDrag * drag), 0);
          break;
      }
    }

    private static int Byte(float drag) => Mathf.Clamp(Mathf.RoundToInt(drag * 255f), 0, 255);

    /// <summary>Open air cell of a voxel, or -1 (below the grid or solid).</summary>
    private static int CellOf(WindGrid grid, int x, int y, int z) {
      if (z < grid.BaseZ) {
        return -1;
      }
      var i = grid.Index(grid.CellX(x), grid.CellY(y), grid.CellZ(z));
      return grid.Solidity[i] >= 128 ? -1 : i;
    }

    /// <summary>Replaces a plant's cover contributions (two cells at most).</summary>
    private void SetCover(Plant plant, int cell0, float cover0, int cell1, float cover1) {
      if (cell0 == plant.CoverCell0 && cell1 == plant.CoverCell1 && cover0 == plant.Cover0 && cover1 == plant.Cover1) {
        return;
      }
      AddCover(plant.CoverCell0, -plant.Cover0);
      AddCover(plant.CoverCell1, -plant.Cover1);
      AddCover(cell0, cover0);
      AddCover(cell1, cover1);
      plant.CoverCell0 = cell0;
      plant.CoverCell1 = cell1;
      plant.Cover0 = cover0;
      plant.Cover1 = cover1;
    }

    private void AddCover(int cell, float cover) {
      if (cell < 0 || cover == 0f) {
        return;
      }
      var total = (_covers.TryGetValue(cell, out var current) ? current : 0f) + cover;
      if (total > 1e-4f) {
        _covers[cell] = total;
      } else {
        _covers.Remove(cell);
      }
    }

    /// <summary>Writes a plant's voxel drag where it changed (trunk / own tile, crown above), marking the cells.</summary>
    private void WriteDrag(WindGrid grid, Plant plant, int trunk, int crown) {
      if (plant.Trunk < 0) {
        plant.Trunk = plant.Crown = 0;
      }
      var v = plant.Voxel;
      if (trunk != plant.Trunk) {
        plant.Trunk = trunk;
        SetVoxel(grid, v.x, v.y, v.z, trunk);
      }
      if (crown != plant.Crown) {
        plant.Crown = crown;
        SetVoxel(grid, v.x, v.y, v.z + 1, crown);
      }
    }

    private void SetVoxel(WindGrid grid, int x, int y, int z, int value) {
      if ((uint) x >= (uint) _mapX || (uint) y >= (uint) _mapY || (uint) z >= (uint) _mapZ) {
        return;
      }
      _voxelDrag[x + _mapX * (y + _mapY * z)] = (byte) value;
      if (z >= grid.BaseZ) {
        _dirtyCells.Add(grid.Index(grid.CellX(x), grid.CellY(y), grid.CellZ(z)));
      }
    }

    private void TakePending() {
      lock (Pending) {
        if (Pending.Count == 0) {
          return;
        }
        foreach (var model in Pending) {
          if (!model || _plants.ContainsKey(model)) {
            continue;
          }
          var block = model.GetComponent<BlockObject>();
          if (block == null || !block.Positioned) {
            continue;
          }
          var kind = model.GetComponent<TreeComponent>() != null ? Kind.Tree
              : model.GetComponent<BushSpec>() != null ? Kind.Bush : Kind.Crop;
          var plant = new Plant {
              Model = model, Block = block, Kind = kind, Voxel = block.Coordinates,
              Living = model.GetComponent<LivingNaturalResource>(),
              Cuttable = model.GetComponent<Cuttable>(),
              Growable = model.GetComponent<Growable>(),
          };
          _plants[model] = plant;
          model.ModelChanged += OnModelChanged;
          MarkDirty(plant);
        }
        Pending.Clear();
      }
    }
  }
}
