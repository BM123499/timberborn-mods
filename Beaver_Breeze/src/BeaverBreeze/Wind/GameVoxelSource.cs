using System.Runtime.CompilerServices;
using BeaverBreeze.Core;
using Timberborn.AutomationBuildings;
using Timberborn.BlockSystem;
using Timberborn.NaturalResources;
using Timberborn.PowerGeneration;
using Timberborn.TerrainSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Answers "does this voxel block wind?" from live game state:
  /// terrain, plus finished buildings whose block occupies more than floor/path.
  /// Natural resources (trees, bushes, crops) are ignored for now.
  /// </summary>
  internal sealed class GameVoxelSource : IVoxelSource {

    private const BlockOccupations WindBlocking =
        BlockOccupations.Bottom | BlockOccupations.Middle | BlockOccupations.Top;

    private readonly ITerrainService _terrainService;
    private readonly IBlockService _blockService;
    private readonly ConditionalWeakTable<BlockObject, object> _ignored = new();
    private static readonly object Yes = true;
    private static readonly object No = false;

    /// <summary>Highest solid voxel z seen since the last reset (-1 if none).</summary>
    public int MaxSolidZ { get; private set; } = -1;

    public GameVoxelSource(ITerrainService terrainService, IBlockService blockService) {
      _terrainService = terrainService;
      _blockService = blockService;
    }

    public void ResetMaxSolidZ() => MaxSolidZ = -1;

    public bool IsSolid(int x, int y, int z) {
      var coords = new Vector3Int(x, y, z);
      if (_terrainService.Underground(coords) || IsBuildingSolid(coords)) {
        if (z > MaxSolidZ) {
          MaxSolidZ = z;
        }
        return true;
      }
      return false;
    }

    private bool IsBuildingSolid(Vector3Int coords) {
      var objects = _blockService.GetObjectsAt(coords);
      for (var i = 0; i < objects.Count; i++) {
        var blockObject = objects[i];
        if (!blockObject.IsFinished || IsIgnored(blockObject)) {
          continue;
        }
        if (blockObject.PositionedBlocks.TryGetBlock(coords, out var block)
            && !block.Underground
            && (block.Occupation & WindBlocking) != 0) {
          return true;
        }
      }
      return false;
    }

    /// <summary>
    /// Ignored for wind: natural resources (trees, crops), wind generators (a spinning rotor lets
    /// wind through and must not shelter itself) and weather stations (a thin mast that measures the
    /// air it stands in).
    /// </summary>
    private bool IsIgnored(BlockObject blockObject) {
      return (bool) _ignored.GetValue(blockObject,
                                      bo => bo.GetComponent<NaturalResource>() != null
                                            || bo.GetComponent<WindPoweredGenerator>() != null
                                            || bo.GetComponent<WeatherStation>() != null
                                                ? Yes
                                                : No);
    }

    /// <summary>Why a voxel is (not) solid, for the probe tool.</summary>
    public string Explain(Vector3Int coords) {
      var sb = new System.Text.StringBuilder();
      sb.Append(_terrainService.Underground(coords) ? "terrain" : "air");
      var objects = _blockService.GetObjectsAt(coords);
      for (var i = 0; i < objects.Count; i++) {
        var bo = objects[i];
        var hasBlock = bo.PositionedBlocks.TryGetBlock(coords, out var block);
        sb.Append($" | {bo.Name} finished={bo.IsFinished} ignored={IsIgnored(bo)}");
        if (hasBlock) {
          sb.Append($" occ={block.Occupation} underground={block.Underground} "
                    + $"blocksWind={(block.Occupation & WindBlocking) != 0}");
        }
      }
      return sb.ToString();
    }

  }
}
