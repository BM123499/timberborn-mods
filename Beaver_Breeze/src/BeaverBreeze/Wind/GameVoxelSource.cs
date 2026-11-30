using System.Runtime.CompilerServices;
using BeaverBreeze.Core;
using Timberborn.BlockSystem;
using Timberborn.NaturalResources;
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

    private bool IsIgnored(BlockObject blockObject) {
      return (bool) _ignored.GetValue(blockObject,
                                      bo => bo.GetComponent<NaturalResource>() != null ? Yes : No);
    }

  }
}
