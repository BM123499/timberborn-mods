using System;
using System.Diagnostics;
using BeaverBreeze.Core;
using Timberborn.BlockSystem;
using Timberborn.SingletonSystem;
using Timberborn.TerrainSystem;
using Timberborn.TickSystem;
using Debug = UnityEngine.Debug;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Owns the WindGrid: full build after load, then incremental updates of dirty
  /// cells (coalesced once per tick) when buildings finish/disappear or terrain changes.
  /// </summary>
  public class WindGridService : IPostLoadableSingleton, ITickableSingleton, IUnloadableSingleton {

    /// <summary>Levels above the highest solid voxel where free-stream ("sky") wind starts.</summary>
    public const int SkyMargin = 3;

    // TODO(M5): from Mod Settings.
    public int CellSize { get; set; } = 1;
    public int LayerHeight { get; set; } = 1;

    public WindGrid Grid { get; private set; }

    /// <summary>Height where wind reaches full free-stream strength (top solid + SkyMargin).</summary>
    public int SkyZ { get; private set; }

    /// <summary>Incremented on every grid change.</summary>
    public int Version { get; private set; }

    /// <summary>Raised after the grid changed; argument is the rebuilt region.</summary>
    public event Action<CellRegion> GridChanged;

    public double LastBuildMs { get; private set; }
    public CellRegion LastRegion { get; private set; } = CellRegion.Empty;

    private readonly ITerrainService _terrainService;
    private readonly EventBus _eventBus;
    private readonly GameVoxelSource _voxelSource;
    private CellRegion _dirty = CellRegion.Empty;
    private bool _fullRebuildRequested;

    public WindGridService(ITerrainService terrainService, IBlockService blockService, EventBus eventBus) {
      _terrainService = terrainService;
      _eventBus = eventBus;
      _voxelSource = new GameVoxelSource(terrainService, blockService);
    }

    public void PostLoad() {
      FullRebuild();
      _eventBus.Register(this);
      _terrainService.TerrainHeightChanged += OnTerrainHeightChanged;
      _terrainService.MinMaxTerrainHeightChanged += OnMinMaxTerrainHeightChanged;
    }

    public void Unload() {
      _eventBus.Unregister(this);
      _terrainService.TerrainHeightChanged -= OnTerrainHeightChanged;
      _terrainService.MinMaxTerrainHeightChanged -= OnMinMaxTerrainHeightChanged;
    }

    public void RequestFullRebuild() => _fullRebuildRequested = true;

    /// <summary>Debug: why a voxel is (not) solid for wind.</summary>
    public string ExplainVoxel(UnityEngine.Vector3Int coords) => _voxelSource.Explain(coords);

    public void Tick() {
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
      var change = e.Change;
      var c = change.Coordinates;
      _dirty.IncludeVoxels(Grid, c.x, c.y, Math.Min(change.From, change.To),
                           c.x, c.y, Math.Max(change.From, change.To));
    }

    private void OnMinMaxTerrainHeightChanged(object sender, EventArgs e) {
      // BaseZ / sky height may change: rebuild everything on the next tick.
      _fullRebuildRequested = true;
    }

    private void FullRebuild() {
      _fullRebuildRequested = false;
      _dirty = CellRegion.Empty;
      var size = _terrainService.Size;
      Grid = new WindGrid(size.x, size.y, size.z, CellSize, LayerHeight, _terrainService.MinTerrainHeight);
      _voxelSource.ResetMaxSolidZ();
      var region = CellRegion.All(Grid);
      var solid = Rebuild(region);
      Debug.Log($"[BeaverBreeze] Wind grid built: map {size.x}x{size.y}x{size.z}, "
                + $"cells {Grid.Nx}x{Grid.Ny}x{Grid.Nz} (size {CellSize}, layer {LayerHeight}, baseZ {Grid.BaseZ}), "
                + $"skyZ {SkyZ}, solid voxels {solid}, {LastBuildMs:F1} ms");
    }

    private long Rebuild(CellRegion region) {
      var sw = Stopwatch.StartNew();
      var solid = SolidityRasterizer.Rasterize(Grid, _voxelSource, region);
      SkyZ = Math.Max(_voxelSource.MaxSolidZ + 1, _terrainService.MaxTerrainHeight) + SkyMargin;
      LastBuildMs = sw.Elapsed.TotalMilliseconds;
      LastRegion = region;
      Version++;
      GridChanged?.Invoke(region);
      return solid;
    }

  }
}
