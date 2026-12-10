using System;
using System.Collections.Generic;
using System.Diagnostics;
using BeaverBreeze.Core;
using Timberborn.BlockSystem;
using Timberborn.SingletonSystem;
using Timberborn.TerrainSystem;
using BeaverBreeze.Settings;
using Debug = UnityEngine.Debug;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Owns the WindGrid: full build after load, then incremental updates of dirty cells
  /// (coalesced once per frame, so it also works while paused) when buildings
  /// finish/disappear or terrain changes.
  /// </summary>
  public class WindGridService : IPostLoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    /// <summary>Levels above the highest solid voxel where free-stream ("sky") wind starts.</summary>
    public const int SkyMargin = 3;

    public int CellSize { get; private set; } = 1;
    public int LayerHeight => 1;

    public WindGrid Grid { get; private set; }

    /// <summary>Height where wind reaches full free-stream strength (top solid + SkyMargin).</summary>
    public int SkyZ { get; private set; }

    /// <summary>Incremented on every grid change.</summary>
    public int Version { get; private set; }

    /// <summary>Incremented when terrain changes or the grid is rebuilt (not for buildings).</summary>
    public int TerrainVersion { get; private set; }

    public double LastBuildMs { get; private set; }
    public CellRegion LastRegion { get; private set; } = CellRegion.Empty;

    private readonly ITerrainService _terrainService;
    private readonly EventBus _eventBus;
    private readonly BeaverBreezeSettings _settings;
    private readonly GameVoxelSource _voxelSource;
    private CellRegion _dirty = CellRegion.Empty;
    private bool _fullRebuildRequested;

    public WindGridService(ITerrainService terrainService, IBlockService blockService, EventBus eventBus,
                           BeaverBreezeSettings settings) {
      _terrainService = terrainService;
      _eventBus = eventBus;
      _settings = settings;
      _voxelSource = new GameVoxelSource(terrainService, blockService);
    }

    public void PostLoad() {
      CellSize = Math.Max(1, _settings.CellSize.Value);
      _settings.CellSize.ValueChanged += OnCellSizeChanged;
      _voxelSource.RotorPorosity = _settings.WindmillResistancePercent.Value / 100f;
      _settings.WindmillResistancePercent.ValueChanged += OnWindmillResistanceChanged;
      FullRebuild();
      _eventBus.Register(this);
      _terrainService.TerrainHeightChanged += OnTerrainHeightChanged;
      _terrainService.MinMaxTerrainHeightChanged += OnMinMaxTerrainHeightChanged;
    }

    public void Unload() {
      _settings.CellSize.ValueChanged -= OnCellSizeChanged;
      _settings.WindmillResistancePercent.ValueChanged -= OnWindmillResistanceChanged;
      _eventBus.Unregister(this);
      _terrainService.TerrainHeightChanged -= OnTerrainHeightChanged;
      _terrainService.MinMaxTerrainHeightChanged -= OnMinMaxTerrainHeightChanged;
    }

    public void RequestFullRebuild() => _fullRebuildRequested = true;

    /// <summary>
    /// Bumped when only porous drag changed in a few cells (plants, RefreshCells): the live air flow re-reads the
    /// grid, the sweep is not recomputed (Version stays).
    /// </summary>
    public int DragVersion { get; private set; }

    /// <summary>Porosity plants give open voxels (PlantAirService), read when rasterising; null = none.</summary>
    public Func<int, int, int, float> PlantPorosity {
      set => _voxelSource.PlantPorosity = value;
    }

    /// <summary>Re-rasterises single cells (their porous drag changed) and bumps DragVersion.</summary>
    public void RefreshCells(IEnumerable<int> cells) {
      var grid = Grid;
      if (grid == null) {
        return;
      }
      using var perf = Diagnostics.BreezePerf.WindGridRebuild.Measure();
      int layer = grid.Nx * grid.Ny, count = 0;
      foreach (var i in cells) {
        if ((uint) i >= (uint) grid.CellCount) {
          continue;
        }
        int cz = i / layer, rest = i - cz * layer, cy = rest / grid.Nx, cx = rest - cy * grid.Nx;
        var region = CellRegion.Empty;
        region.Include(cx, cy, cz);
        SolidityRasterizer.Rasterize(grid, _voxelSource, region);
        count++;
      }
      if (count > 0) {
        DragVersion++;
        Diagnostics.BreezePerf.Event($"plant drag refresh: {count} cell(s)");
      }
    }

    private void OnCellSizeChanged(object sender, int cellSize) {
      CellSize = Math.Max(1, cellSize);
      RequestFullRebuild();
    }

    private void OnWindmillResistanceChanged(object sender, int percent) {
      _voxelSource.RotorPorosity = percent / 100f;
      RequestFullRebuild();
    }

    /// <summary>Debug: why a voxel is (not) solid for wind.</summary>
    public string ExplainVoxel(UnityEngine.Vector3Int coords) => _voxelSource.Explain(coords);

    public void UpdateSingleton() {
      if (_fullRebuildRequested) {
        FullRebuild();
      } else if (!_dirty.IsEmpty) {
        var region = _dirty;
        _dirty = CellRegion.Empty;
        Rebuild(region);
      }
    }

    [OnEvent]
    public void OnEnteredFinishedState(EnteredFinishedStateEvent e) => MarkDirty(e.BlockObject);

    [OnEvent]
    public void OnExitedFinishedState(ExitedFinishedStateEvent e) => MarkDirty(e.BlockObject);

    private void MarkDirty(BlockObject blockObject) {
      if (Grid == null || !blockObject.Positioned) {
        return;
      }
      foreach (var c in blockObject.PositionedBlocks.GetOccupiedCoordinates()) {
        _dirty.IncludeVoxels(Grid, c.x, c.y, c.z, c.x, c.y, c.z);
      }
    }

    private void OnTerrainHeightChanged(object sender, TerrainHeightChangeEventArgs e) {
      if (Grid == null) {
        return;
      }
      TerrainVersion++;
      var change = e.Change;
      var c = change.Coordinates;
      _dirty.IncludeVoxels(Grid, c.x, c.y, Math.Min(change.From, change.To),
                           c.x, c.y, Math.Max(change.From, change.To));
    }

    private void OnMinMaxTerrainHeightChanged(object sender, EventArgs e) {
      // BaseZ / sky height may change: rebuild everything on the next frame.
      _fullRebuildRequested = true;
    }

    private void FullRebuild() {
      _fullRebuildRequested = false;
      _dirty = CellRegion.Empty;
      TerrainVersion++;
      var size = _terrainService.Size;
      Grid = new WindGrid(size.x, size.y, size.z, CellSize, LayerHeight, _terrainService.MinTerrainHeight);
      _voxelSource.ResetMaxSolidZ();
      var region = CellRegion.All(Grid);
      var shapesBefore = Diagnostics.BreezePerf.AirShapes.Read();
      var solid = Rebuild(region, newGrid: true);
      var shapes = Diagnostics.BreezePerf.AirShapes.Read();
      Debug.Log($"[BeaverBreeze] Wind grid built: map {size.x}x{size.y}x{size.z}, "
                + $"cells {Grid.Nx}x{Grid.Ny}x{Grid.Nz} (size {CellSize}, layer {LayerHeight}, baseZ {Grid.BaseZ}), "
                + $"skyZ {SkyZ}, solid voxels {solid}, {LastBuildMs:F1} ms (building air shapes: "
                + $"{shapes.Calls - shapesBefore.Calls} measured in {shapes.TotalMs - shapesBefore.TotalMs:F0} ms)");
    }

    /// <summary>
    /// Rasterises a region. Version (which recomputes the sweep and refreshes the air flow) changes only when a cell's
    /// solidity or drag, or the sky height, actually changed: many finished blocks don't change any cell (paths,
    /// stages inside a cell already solid, crops), and each sweep recompute is expensive.
    /// </summary>
    private long Rebuild(CellRegion region, bool newGrid = false) {
      using var perf = Diagnostics.BreezePerf.WindGridRebuild.Measure();
      var sw = Stopwatch.StartNew();
      var grid = Grid;
      var count = newGrid ? 0 : SaveRegion(grid, region);
      var skyBefore = SkyZ;
      var previousMaxSolidZ = _voxelSource.MaxSolidZ;
      var solid = SolidityRasterizer.Rasterize(grid, _voxelSource, region);
      if (!newGrid && region.Z0 <= grid.CellZ(previousMaxSolidZ)
          && region.Z1 >= grid.CellZ(previousMaxSolidZ)) {
        var highest = -1;
        for (var cz = grid.Nz - 1; cz >= 0 && highest < 0; cz--) {
          for (var i = cz * grid.Nx * grid.Ny; i < (cz + 1) * grid.Nx * grid.Ny; i++) {
            if (grid.Solidity[i] > 0) {
              highest = grid.BaseZ + cz * grid.LayerHeight + grid.LayerHeight - 1;
              break;
            }
          }
        }
        _voxelSource.SetMaxSolidZ(highest);
      }
      SkyZ = Math.Max(_voxelSource.MaxSolidZ + 1, _terrainService.MaxTerrainHeight) + SkyMargin;
      var changed = newGrid || SkyZ != skyBefore || RegionChanged(grid, region, count);
      LastBuildMs = sw.Elapsed.TotalMilliseconds;
      LastRegion = region;
      if (changed) {
        Version++;
      }
      if (Diagnostics.BreezePerf.Recording) {
        Diagnostics.BreezePerf.Event(changed
            ? $"wind grid rebuild #{Version}: {region}, {LastBuildMs:F1} ms (the wind sweep is recomputed)"
            : $"wind grid check: {region}, nothing changed (no sweep)");
      }
      return solid;
    }

    private byte[] _saved = Array.Empty<byte>();

    /// <summary>Copies the region's solidity and drag (x rows) into _saved; returns the cell count.</summary>
    private int SaveRegion(WindGrid grid, CellRegion region) {
      var count = region.CellCount;
      if (_saved.Length < 2 * count) {
        _saved = new byte[2 * count];
      }
      var n = 0;
      var row = region.X1 - region.X0 + 1;
      for (var cz = region.Z0; cz <= region.Z1; cz++) {
        for (var cy = region.Y0; cy <= region.Y1; cy++) {
          var start = grid.Index(region.X0, cy, cz);
          Buffer.BlockCopy(grid.Solidity, start, _saved, n, row);
          Buffer.BlockCopy(grid.Drag, start, _saved, count + n, row);
          n += row;
        }
      }
      return count;
    }

    private bool RegionChanged(WindGrid grid, CellRegion region, int count) {
      var n = 0;
      for (var cz = region.Z0; cz <= region.Z1; cz++) {
        for (var cy = region.Y0; cy <= region.Y1; cy++) {
          var start = grid.Index(region.X0, cy, cz);
          for (var cx = region.X0; cx <= region.X1; cx++, n++) {
            var i = start + cx - region.X0;
            if (grid.Solidity[i] != _saved[n] || grid.Drag[i] != _saved[count + n]) {
              return true;
            }
          }
        }
      }
      return false;
    }

  }
}
