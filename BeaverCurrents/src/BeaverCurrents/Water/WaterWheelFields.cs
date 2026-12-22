using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Timberborn.PowerGeneration;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverCurrents.Water {
  /// <summary>
  /// The game's private state of a water wheel (WaterPoweredGenerator), read by the power patch, the drag component,
  /// the build menu tooltip and the diagnostic dump.
  /// </summary>
  internal static class WaterWheelFields {

    /// <summary>The wheel's water tiles: it follows the building's orientation and position.</summary>
    public static readonly AccessTools.FieldRef<WaterPoweredGenerator, List<Vector3Int>> GroundedCoordinates =
        AccessTools.FieldRefAccess<WaterPoweredGenerator, List<Vector3Int>>("_groundedCoordinates");

    /// <summary>The direction the wheel's water should flow (one axis is 0; its sign is the turning direction).</summary>
    public static readonly AccessTools.FieldRef<WaterPoweredGenerator, Vector2> ExpectedWaterDirection =
        AccessTools.FieldRefAccess<WaterPoweredGenerator, Vector2>("_expectedWaterDirection");

    public static readonly AccessTools.FieldRef<WaterPoweredGenerator, IThreadSafeWaterMap> WaterMap =
        AccessTools.FieldRefAccess<WaterPoweredGenerator, IThreadSafeWaterMap>("_threadSafeWaterMap");

    // The spec type is internal: its field and MinRequiredOutflow are read by reflection.
    private static readonly FieldInfo SpecField =
        AccessTools.Field(typeof(WaterPoweredGenerator), "_waterPoweredGeneratorSpec");
    private static readonly PropertyInfo MinOutflowProperty =
        SpecField == null ? null : AccessTools.Property(SpecField.FieldType, "MinRequiredOutflow");

    /// <summary>The flow (m³/s per metre) below which the game gives a wheel tile nothing; 0 if unknown.</summary>
    public static float MinRequiredOutflow(WaterPoweredGenerator generator) =>
        TryGetMinRequiredOutflow(generator, out var value) ? value : 0f;

    /// <summary>
    /// <see cref="MinRequiredOutflow"/>, false while it can't be read yet (the game sets the spec in the wheel's
    /// Awake) or at all. Reflection: callers that ask every tick keep the value.
    /// </summary>
    public static bool TryGetMinRequiredOutflow(WaterPoweredGenerator generator, out float value) {
      var spec = SpecField?.GetValue(generator);
      if (spec != null && MinOutflowProperty?.GetValue(spec) is float found) {
        value = found;
        return true;
      }
      value = 0f;
      return false;
    }
  }
}
