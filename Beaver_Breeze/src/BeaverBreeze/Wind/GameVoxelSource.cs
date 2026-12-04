using System.Runtime.CompilerServices;
using BeaverBreeze.Buildings;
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
  /// Natural resources (trees, bushes, crops) are ignored for now. Windbreak hedges are porous (open, with
  /// drag), masts and chimneys are transparent.
  /// </summary>
  internal sealed class GameVoxelSource : IPorousVoxelSource {

    private const BlockOccupations WindBlocking =
        BlockOccupations.Bottom | BlockOccupations.Middle | BlockOccupations.Top;

    private readonly ITerrainService _terrainService;
    private readonly IBlockService _blockService;
    private readonly ConditionalWeakTable<BlockObject, Kind> _kinds = new();

    /// <summary>How a building affects the wind: solid (by occupation), ignored, or porous.</summary>
    private sealed class Kind {
      public static readonly Kind Solid = new(false, 0f);
      public static readonly Kind Ignored = new(true, 0f);
      public readonly bool Ignore;
      public readonly float Porosity;
      public Kind(bool ignore, float porosity) {
        Ignore = ignore;
        Porosity = porosity;
      }
    }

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
        if (!blockObject.IsFinished || KindOf(blockObject) != Kind.Solid) {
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

    /// <summary>Porosity of an open voxel: the largest of the finished windbreaks occupying it (0 = free air).</summary>
    public float Porosity(int x, int y, int z) {
      var coords = new Vector3Int(x, y, z);
      var objects = _blockService.GetObjectsAt(coords);
      var porosity = 0f;
      for (var i = 0; i < objects.Count; i++) {
        var blockObject = objects[i];
        if (!blockObject.IsFinished) {
          continue;
        }
        var kind = KindOf(blockObject);
        if (kind.Porosity > porosity && blockObject.PositionedBlocks.TryGetBlock(coords, out var block)
            && !block.Underground) {
          porosity = kind.Porosity;
        }
      }
      return porosity;
    }

    private bool IsIgnored(BlockObject blockObject) => KindOf(blockObject).Ignore;

    /// <summary>
    /// Ignored for wind: natural resources (trees, crops), wind generators (a spinning rotor lets
    /// wind through and must not shelter itself), weather stations (a thin mast that measures the
    /// air it stands in) and thin structures (masts, chimneys). Windbreaks are porous.
    /// </summary>
    private Kind KindOf(BlockObject blockObject) {
      return _kinds.GetValue(blockObject, bo => {
        if (bo.GetComponent<BreezeWindbreakSpec>() is { } windbreak) {
          return new Kind(true, Mathf.Clamp01(windbreak.Porosity));
        }
        return bo.GetComponent<NaturalResource>() != null
               || bo.GetComponent<WindPoweredGenerator>() != null
               || bo.GetComponent<WeatherStation>() != null
               || bo.GetComponent<BreezeWindTransparentSpec>() != null
                   ? Kind.Ignored
                   : Kind.Solid;
      });
    }

    /// <summary>Why a voxel is (not) solid, for the probe tool.</summary>
    public string Explain(Vector3Int coords) {
      var sb = new System.Text.StringBuilder();
      sb.Append(_terrainService.Underground(coords) ? "terrain" : "air");
      var objects = _blockService.GetObjectsAt(coords);
      for (var i = 0; i < objects.Count; i++) {
        var bo = objects[i];
        var hasBlock = bo.PositionedBlocks.TryGetBlock(coords, out var block);
        sb.Append($" | {bo.Name} finished={bo.IsFinished} ignored={IsIgnored(bo)} porosity={KindOf(bo).Porosity:F2}");
        if (hasBlock) {
          sb.Append($" occ={block.Occupation} underground={block.Underground} "
                    + $"blocksWind={(block.Occupation & WindBlocking) != 0}");
        }
      }
      return sb.ToString();
    }

  }
}
