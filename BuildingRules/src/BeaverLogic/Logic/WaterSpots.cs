using System;
using System.Collections.Generic;
using System.Linq;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.PowerGeneration;
using Timberborn.WaterBuildings;
using UnityEngine;

namespace BeaverLogic.Logic {

  /// <summary>
  /// Where a building reads the water ("Water here"), or null for buildings that don't touch it (a bakery):
  /// pumps at their intake, water wheels under them, floodgates on their deeper (upstream) side, valves at
  /// their inlet. Read each time: pipes and placement can change.
  /// </summary>
  internal static class WaterSpots {
    private static readonly Vector3Int[] Sides =
        { new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0) };

    public static Func<IEnumerable<Vector3Int>> For(BaseComponent building, BlockObject blockObject) {
      if (building.GetComponent<WaterInput>() is { } input && input) {
        return () => new[] { input.Coordinates };
      }
      if (building.GetComponent<WaterPoweredGenerator>() is { } wheel && wheel) {
        // Its wheel blocks are in an internal spec: read its footprint at its base instead.
        return () => Footprint(blockObject);
      }
      if (building.GetComponent<Floodgate>() is { } floodgate && floodgate) {
        return () => AroundFootprint(blockObject);
      }
      if (building.GetComponent<FillValve>() is { } fill && fill
          || building.GetComponent<ThrottlingValve>() is { } valve && valve) {
        return () => new[] { blockObject.Coordinates };
      }
      return null;
    }

    /// <summary>The building's tiles at its base level.</summary>
    private static IEnumerable<Vector3Int> Footprint(BlockObject blockObject) {
      if (!blockObject.Positioned) {
        return Enumerable.Empty<Vector3Int>();
      }
      var z = blockObject.Coordinates.z;
      return blockObject.PositionedBlocks.GetAllCoordinates().Where(c => c.z == z);
    }

    /// <summary>The tiles next to the building at its base level, outside its footprint.</summary>
    private static IEnumerable<Vector3Int> AroundFootprint(BlockObject blockObject) {
      if (!blockObject.Positioned) {
        yield break;
      }
      var z = blockObject.Coordinates.z;
      var footprint = new HashSet<Vector2Int>(
          blockObject.PositionedBlocks.GetAllCoordinates().Select(c => new Vector2Int(c.x, c.y)));
      foreach (var tile in footprint) {
        foreach (var side in Sides) {
          var next = new Vector2Int(tile.x + side.x, tile.y + side.y);
          if (!footprint.Contains(next)) {
            yield return new Vector3Int(next.x, next.y, z);
          }
        }
      }
    }
  }
}
