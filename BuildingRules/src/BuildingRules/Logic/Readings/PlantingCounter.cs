using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.Planting;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>
  /// The tiles a forester or farmhouse could plant now: of the marked tiles in its range, those the game would let
  /// its planters take (<c>PlantingSpotFinder.CanPlantAt</c>). Tiles a beaver has already reserved aren't counted.
  /// The game's range and finder are internal, so they are reached by reflection. Read once per frame.
  /// </summary>
  public sealed class PlantingCounter {
    private static bool _warned;
    private readonly PlantingService _planting;
    private readonly object _finder;
    private readonly System.Reflection.MethodInfo _canPlantAt;
    private readonly object _range;
    private readonly System.Reflection.MethodInfo _coordinates;
    private System.Reflection.FieldInfo _set;
    private int _count;
    private int _readFrame = -1;

    private PlantingCounter(PlantingService planting, object finder, System.Reflection.MethodInfo canPlantAt,
                            object range, System.Reflection.MethodInfo coordinates) {
      _planting = planting;
      _finder = finder;
      _canPlantAt = canPlantAt;
      _range = range;
      _coordinates = coordinates;
    }

    /// <summary>Null for buildings that don't plant, or if a game update renames its parts.</summary>
    public static PlantingCounter For(BaseComponent building, PlantingService planting) {
      var planter = building.GetComponent<PlanterBuilding>();
      if (!planter) {
        return null;
      }
      var finder = building.AllComponents.FirstOrDefault(c => c.GetType().Name == "PlantingSpotFinder");
      var range = building.AllComponents.FirstOrDefault(c => c.GetType().Name == "InRangePlantingCoordinates");
      var canPlantAt = finder == null ? null : AccessTools.Method(finder.GetType(), "CanPlantAt");
      var coordinates = range == null ? null : AccessTools.Method(range.GetType(), "GetCoordinates");
      if (canPlantAt == null || coordinates == null) {
        if (!_warned) {
          _warned = true;
          Debug.LogWarning("[BuildingRules] The planting spots weren't found: no \"spots to plant\" condition.");
        }
        return null;
      }
      return new PlantingCounter(planting, finder, canPlantAt, range, coordinates);
    }

    public int Spots() {
      if (_readFrame == Time.frameCount) {
        return _count;
      }
      _readFrame = Time.frameCount;
      _count = 0;
      // ReadOnlyHashSet<T> isn't an IEnumerable: read the set inside it.
      var readOnly = _coordinates.Invoke(_range, null);
      _set ??= AccessTools.Field(readOnly.GetType(), "_set");
      if (_set?.GetValue(readOnly) is not IEnumerable<Vector3Int> tiles) {
        return _count;
      }
      var arguments = new object[2];
      foreach (var tile in tiles) {
        var spot = _planting.GetSpotAt(tile);
        if (!spot.HasValue) {
          continue;
        }
        arguments[0] = spot.Value;
        if ((bool) _canPlantAt.Invoke(_finder, arguments)) {
          _count++;
        }
      }
      return _count;
    }
  }
}
