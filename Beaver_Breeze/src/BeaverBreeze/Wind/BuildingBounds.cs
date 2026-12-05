using System.Runtime.CompilerServices;
using BeaverBreeze.Core;
using Timberborn.BlockSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// The box around a building's blocks (tile coordinates, inclusive), measured once per building and place.
  /// </summary>
  public readonly struct BuildingBounds {

    public readonly Vector3Int Min, Max;

    private BuildingBounds(Vector3Int min, Vector3Int max) {
      Min = min;
      Max = max;
    }

    /// <summary>Tiles across in x and in y.</summary>
    public int SizeX => Max.x - Min.x + 1;
    public int SizeY => Max.y - Min.y + 1;

    /// <summary>Grid-space middle of the footprint, in the top block (a windmill's rotor, a roof).</summary>
    public Vector3 TopCenter => new((Min.x + Max.x + 1) * 0.5f, (Min.y + Max.y + 1) * 0.5f, Max.z + 0.5f);

    /// <summary>Grid-space middle of the footprint, in the lowest block (where beavers breathe).</summary>
    public Vector3 GroundCenter => new((Min.x + Max.x + 1) * 0.5f, (Min.y + Max.y + 1) * 0.5f, Min.z + 0.5f);

    /// <summary>Grid-space middle of every tile of the footprint on its top <paramref name="levels"/> levels.</summary>
    public Vector3[] TopTiles(int levels) {
      var bottom = Max.z - levels + 1;
      var tiles = new Vector3[SizeX * SizeY * levels];
      var n = 0;
      for (var z = bottom; z <= Max.z; z++) {
        for (var y = Min.y; y <= Max.y; y++) {
          for (var x = Min.x; x <= Max.x; x++) {
            tiles[n++] = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
          }
        }
      }
      return tiles;
    }

    /// <summary>Whether the two footprints touch along a side (Footprints.ShareSide; corners don't count).</summary>
    public bool ShareSide(BuildingBounds other) =>
        Footprints.ShareSide(Min.x, Min.y, Max.x, Max.y, other.Min.x, other.Min.y, other.Max.x, other.Max.y);

    private sealed class Entry {
      public readonly Vector3Int Coordinates;
      public readonly BuildingBounds Bounds;

      public Entry(Vector3Int coordinates, BuildingBounds bounds) {
        Coordinates = coordinates;
        Bounds = bounds;
      }
    }

    // One immutable entry per building, swapped whole when it moves, so readers on other threads never see half.
    private sealed class Slot {
      public Entry Entry;
    }

    private static readonly ConditionalWeakTable<BlockObject, Slot> Cache = new();

    /// <summary>The bounds of a positioned building.</summary>
    public static BuildingBounds Of(BlockObject blockObject) {
      var slot = Cache.GetOrCreateValue(blockObject);
      var entry = slot.Entry;
      if (entry == null || entry.Coordinates != blockObject.Coordinates) {
        slot.Entry = entry = new Entry(blockObject.Coordinates, Measure(blockObject));
      }
      return entry.Bounds;
    }

    private static BuildingBounds Measure(BlockObject blockObject) {
      var min = new Vector3Int(int.MaxValue, int.MaxValue, int.MaxValue);
      var max = new Vector3Int(int.MinValue, int.MinValue, int.MinValue);
      foreach (var c in blockObject.PositionedBlocks.GetAllCoordinates()) {
        min = Vector3Int.Min(min, c);
        max = Vector3Int.Max(max, c);
      }
      return new BuildingBounds(min, max);
    }
  }
}
