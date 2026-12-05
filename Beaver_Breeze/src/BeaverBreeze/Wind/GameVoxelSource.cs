using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BeaverBreeze.Buildings;
using BeaverBreeze.Core;
using Timberborn.AutomationBuildings;
using Timberborn.BlockSystem;
using Timberborn.NaturalResources;
using Timberborn.PowerGeneration;
using Timberborn.TemplateSystem;
using Timberborn.TerrainSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Answers "does this voxel block wind?" from live game state:
  /// terrain, plus finished buildings by the shape of their 3D model (BuildingAirShapes: per block solid, porous
  /// or open; by the blocks' occupations when the model cannot be read).
  /// Natural resources (trees, bushes, crops) are never solid; they are porous through PlantPorosity
  /// (PlantAirService, updated lazily). Windbreak hedges are porous (open, with
  /// drag), and so are windmill rotors (RotorPorosity); wind generators' towers, weather stations and our
  /// chimneys and masts are transparent.
  /// </summary>
  internal sealed class GameVoxelSource : IPorousVoxelSource {

    /// <summary>
    /// Walkways the air passes under, around and through (template name before the faction suffix, or a prefix
    /// for the sized families): platforms, overhangs, suspension bridges and stairs. Only used when their model
    /// cannot be read (their model shape lets the air through, slowed by legs and railings).
    /// </summary>
    private static readonly string[] SeeThroughPrefixes = {
        "Platform", "DoublePlatform", "TriplePlatform", "MetalPlatform", "Overhang", "SuspensionBridge", "Stairs",
        "SpiralStairs",
    };

    private const BlockOccupations WindBlocking =
        BlockOccupations.Bottom | BlockOccupations.Middle | BlockOccupations.Top;

    private readonly ITerrainService _terrainService;
    private readonly IBlockService _blockService;
    private readonly ConditionalWeakTable<BlockObject, Kind> _kinds = new();
    private readonly BuildingAirShapes _shapes = new();

    /// <summary>How a building affects the wind: solid (by occupation), ignored, or porous.</summary>
    private sealed class Kind {
      public static readonly Kind Solid = new(false, 0f);
      public static readonly Kind Ignored = new(true, 0f);
      public readonly bool Ignore;
      public readonly float Porosity;
      /// <summary>
      /// Wind generators: z range of the rotor (its top levels, WindmillRotor), porous by RotorPorosity;
      /// else empty (int.MaxValue..int.MinValue).
      /// </summary>
      public readonly int RotorBottom, RotorTop;
      /// <summary>Model shape per block, relative to Anchor (BuildingAirShape values), or null.</summary>
      public readonly Dictionary<Vector3Int, byte> Shape;
      public readonly Vector3Int Anchor;
      public Kind(bool ignore, float porosity, int rotorBottom = int.MaxValue, int rotorTop = int.MinValue) {
        Ignore = ignore;
        Porosity = porosity;
        RotorBottom = rotorBottom;
        RotorTop = rotorTop;
      }
      public Kind(Dictionary<Vector3Int, byte> shape, Vector3Int anchor) : this(false, 0f) {
        Shape = shape;
        Anchor = anchor;
      }
      public byte ShapeAt(Vector3Int coords) => Shape.TryGetValue(coords - Anchor, out var v) ? v : (byte) 0;
    }

    /// <summary>Porosity of a wind generator's rotor blocks (setting "Windmill air resistance"; 0 = free air).</summary>
    public float RotorPorosity { get; set; }

    /// <summary>Porosity plants give a voxel (PlantAirService.VoxelDrag); null = none.</summary>
    public System.Func<int, int, int, float> PlantPorosity { get; set; }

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
        if (!blockObject.IsFinished) {
          continue;
        }
        var kind = KindOf(blockObject);
        if (kind.Shape != null) {
          if (kind.ShapeAt(coords) == BuildingAirShape.Solid) {
            return true;
          }
          continue;
        }
        if (kind != Kind.Solid) {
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
    /// Porosity of an open voxel: the largest of the finished windbreaks and windmill rotors occupying it
    /// (0 = free air).
    /// </summary>
    public float Porosity(int x, int y, int z) {
      var coords = new Vector3Int(x, y, z);
      var objects = _blockService.GetObjectsAt(coords);
      var porosity = PlantPorosity?.Invoke(x, y, z) ?? 0f;
      for (var i = 0; i < objects.Count; i++) {
        var blockObject = objects[i];
        if (!blockObject.IsFinished) {
          continue;
        }
        var kind = KindOf(blockObject);
        var p = kind.Shape != null ? ShapePorosity(kind.ShapeAt(coords))
            : z >= kind.RotorBottom && z <= kind.RotorTop ? RotorPorosity : kind.Porosity;
        if (p > porosity && blockObject.PositionedBlocks.TryGetBlock(coords, out var block)
            && !block.Underground) {
          porosity = p;
        }
      }
      return porosity;
    }

    private static float ShapePorosity(byte value) =>
        value == BuildingAirShape.Solid ? 0f : value / 255f;

    private bool IsIgnored(BlockObject blockObject) => KindOf(blockObject).Ignore;

    /// <summary>Building types whose model shape was measured.</summary>
    public int MeasuredShapes => _shapes.Count;

    /// <summary>
    /// Ignored for wind: natural resources (trees, crops), wind generators (a spinning rotor lets
    /// wind through, only slowing it a little: porous top blocks), weather stations (a thin mast that measures the
    /// air it stands in) and thin structures (masts, chimneys). Windbreaks are porous.
    /// </summary>
    private Kind KindOf(BlockObject blockObject) {
      return _kinds.GetValue(blockObject, bo => {
        if (bo.GetComponent<BreezeWindbreakSpec>() is { } windbreak) {
          return new Kind(true, Mathf.Clamp01(windbreak.Porosity));
        }
        if (bo.GetComponent<WindPoweredGenerator>() != null) {
          var top = int.MinValue;
          foreach (var c in bo.PositionedBlocks.GetAllCoordinates()) {
            top = Mathf.Max(top, c.z);
          }
          return new Kind(true, 0f, top - WindmillRotor.Levels(bo) + 1, top);
        }
        if (bo.GetComponent<NaturalResource>() != null
            || bo.GetComponent<WeatherStation>() != null
            || bo.GetComponent<BreezeWindTransparentSpec>() != null) {
          return Kind.Ignored;
        }
        var shape = _shapes.Of(bo);
        if (shape != null) {
          return new Kind(shape, bo.Coordinates);
        }
        return IsSeeThrough(bo) ? Kind.Ignored : Kind.Solid;
      });
    }

    private static bool IsSeeThrough(BlockObject blockObject) {
      if (!blockObject.TryGetComponent<TemplateSpec>(out var template) || template.TemplateName == null) {
        return false;
      }
      var name = template.TemplateName;
      var dot = name.IndexOf('.');
      var baseName = dot >= 0 ? name.Substring(0, dot) : name;
      foreach (var prefix in SeeThroughPrefixes) {
        // Exact name, or a sized variant (Overhang3x1, MetalPlatform5x5): the prefix then a digit.
        if (baseName.StartsWith(prefix, System.StringComparison.Ordinal)
            && (baseName.Length == prefix.Length || char.IsDigit(baseName[prefix.Length]))) {
          return true;
        }
      }
      return false;
    }

    /// <summary>Why a voxel is (not) solid, for the probe tool.</summary>
    public string Explain(Vector3Int coords) {
      var sb = new System.Text.StringBuilder();
      sb.Append(_terrainService.Underground(coords) ? "terrain" : "air");
      var objects = _blockService.GetObjectsAt(coords);
      for (var i = 0; i < objects.Count; i++) {
        var bo = objects[i];
        var hasBlock = bo.PositionedBlocks.TryGetBlock(coords, out var block);
        var kind = KindOf(bo);
        sb.Append($" | {bo.Name} finished={bo.IsFinished} ignored={IsIgnored(bo)} porosity={kind.Porosity:F2}");
        if (kind.Shape != null) {
          var v = kind.ShapeAt(coords);
          sb.Append(v == BuildingAirShape.Solid ? " shape=solid" : v == 0 ? " shape=open" : $" shape=porous {v / 255f:F2}");
        }
        if (hasBlock) {
          sb.Append($" occ={block.Occupation} underground={block.Underground} "
                    + $"blocksWind={(block.Occupation & WindBlocking) != 0}");
        }
      }
      return sb.ToString();
    }

  }
}
