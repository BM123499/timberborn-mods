using System;
using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;
using Timberborn.AutomationBuildings;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Coordinates;
using Timberborn.PowerGeneration;
using Timberborn.WaterBuildings;
using Timberborn.WaterSourceSystem;
using UnityEngine;

namespace BeaverLogic.Logic {

  /// <summary>
  /// Where a building reads the water: an intake spot (the measures <see cref="Measure.WaterDepth"/> …) and an outlet
  /// spot (<see cref="Measure.OutletDepth"/> …), either missing. Null for buildings that don't touch water (a bakery).
  /// Water sources and their regulators read the source's tiles.
  /// Cells are read each time: pipes and placement can change.
  /// </summary>
  public sealed class WaterSpots {
    public WaterNaming Naming { get; private set; }
    /// <summary>The intake (or upstream side, or only spot); null when there is none.</summary>
    public Func<IEnumerable<Vector3Int>> Intake { get; private set; }
    /// <summary>The outlet (or downstream side); null when there is none.</summary>
    public Func<IEnumerable<Vector3Int>> Outlet { get; private set; }
    /// <summary>Floodgates: the deeper of the two sides is upstream, read each time (water can come from either).</summary>
    public bool DeeperIsIntake { get; private set; }

    public static WaterSpots For(BaseComponent building, BlockObject blockObject) {
      // The water sensors: where the game's own sensor reads (set when it initializes, so read each time).
      if (building.GetComponent<DepthSensor>() is { } depth && depth) {
        return At(() => depth.SensorCoordinates);
      }
      if (SensorOf<FlowSensor>(building) is { } flow) {
        return At(flow);
      }
      if (SensorOf<ContaminationSensor>(building) is { } contamination) {
        return At(contamination);
      }
      var input = building.GetComponent<WaterInput>();
      var output = building.GetComponent<WaterOutput>();
      if (input || output) {
        // Pumps (intake), mechanical pumps (intake and outlet), showers (intake), the discharge (outlet).
        return new WaterSpots {
            Naming = input ? WaterNaming.IntakeOutlet : WaterNaming.Single,
            Intake = input ? () => new[] { input.Coordinates } : null,
            Outlet = output && OutputCell != null ? () => new[] { (Vector3Int) OutputCell.GetValue(output) } : null,
        };
      }
      if (building.GetComponent<WaterPoweredGenerator>() is { } wheel && wheel) {
        // Its wheel blocks are in an internal spec: read its footprint at its base instead.
        return new WaterSpots { Naming = WaterNaming.Single, Intake = () => Footprint(blockObject) };
      }
      if (building.GetComponent<Floodgate>() is { } floodgate && floodgate) {
        // Water passes across the gate along its orientation (the game's valves let it through the same way).
        return new WaterSpots {
            Naming = WaterNaming.UpstreamDownstream,
            Intake = () => Shifted(blockObject, -Forward(blockObject)),
            Outlet = () => Shifted(blockObject, Forward(blockObject)),
            DeeperIsIntake = true,
        };
      }
      if (building.GetComponent<FillValve>() is { } fill && fill) {
        return new WaterSpots {
            Naming = WaterNaming.IntakeOutlet,
            Intake = () => new[] { blockObject.Coordinates },
            Outlet = () => new[] { fill.OutputCoordinates },
        };
      }
      if (building.GetComponent<ThrottlingValve>() is { } valve && valve) {
        // The valve's own tile is its intake; it lets water out forward only (the game's direction limiter).
        return new WaterSpots {
            Naming = WaterNaming.IntakeOutlet,
            Intake = () => new[] { blockObject.Coordinates },
            Outlet = () => new[] { blockObject.Coordinates + Forward(blockObject) },
        };
      }
      if (building.GetComponent<WaterSourceRegulator>() is { } regulator && regulator) {
        // The source under it, else its own tiles (the source is found when the regulator initializes).
        var under = building.GetComponent<UnderlyingWaterSource>();
        return new WaterSpots {
            Naming = WaterNaming.Single,
            Intake = () => under && under.WaterSource is { } s && s && !s.Coordinates.IsDefault
                ? (IEnumerable<Vector3Int>) s.Coordinates : Footprint(blockObject),
        };
      }
      if (building.GetComponent<WaterSource>() is { } source && source) {
        // A map's water source: the tiles it adds water to.
        return new WaterSpots {
            Naming = WaterNaming.Single,
            Intake = () => source.Coordinates.IsDefault ? Footprint(blockObject) : source.Coordinates,
        };
      }
      return null;
    }

    private static WaterSpots At(Func<Vector3Int> cell) =>
        new() { Naming = WaterNaming.Single, Intake = () => new[] { cell() } };

    /// <summary>A flow or contamination sensor's cell: private in the game (its spec is internal).</summary>
    private static Func<Vector3Int> SensorOf<T>(BaseComponent building) where T : BaseComponent {
      var sensor = building.GetComponent<T>();
      if (!sensor) {
        return null;
      }
      var field = typeof(T).GetField("_sensorCoordinates",
          System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
      if (field == null || field.FieldType != typeof(Vector3Int)) {
        Debug.LogWarning($"[BeaverLogic] {typeof(T).Name}'s water cell not found: no water conditions on it.");
        return null;
      }
      return () => (Vector3Int) field.GetValue(sensor);
    }

    /// <summary>
    /// Where a <see cref="WaterOutput"/> adds its water: private in the game (its spec is internal), set when the
    /// building initializes. Null (no outlet conditions) if a game update renames it.
    /// </summary>
    private static readonly System.Reflection.FieldInfo OutputCell = FindOutputCell();

    private static System.Reflection.FieldInfo FindOutputCell() {
      var field = typeof(WaterOutput).GetField("_waterCoordinatesTransformed",
          System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
      if (field == null || field.FieldType != typeof(Vector3Int)) {
        Debug.LogWarning("[BeaverLogic] WaterOutput's water cell not found: no outlet water conditions on pumps and discharges.");
        return null;
      }
      return field;
    }

    /// <summary>The way water passes the building (the game's <c>Orientation.ToFlowDirection</c>).</summary>
    private static Vector3Int Forward(BlockObject blockObject) => blockObject.Orientation switch {
      Orientation.Cw0 => new Vector3Int(0, 1, 0),
      Orientation.Cw90 => new Vector3Int(1, 0, 0),
      Orientation.Cw180 => new Vector3Int(0, -1, 0),
      _ => new Vector3Int(-1, 0, 0),
    };

    /// <summary>The building's tiles at its base level.</summary>
    private static IEnumerable<Vector3Int> Footprint(BlockObject blockObject) {
      if (!blockObject.Positioned) {
        return Enumerable.Empty<Vector3Int>();
      }
      var z = blockObject.Coordinates.z;
      return blockObject.PositionedBlocks.GetAllCoordinates().Where(c => c.z == z);
    }

    /// <summary>The tiles next to the footprint on one side, outside it.</summary>
    private static IEnumerable<Vector3Int> Shifted(BlockObject blockObject, Vector3Int by) {
      var footprint = Footprint(blockObject).ToList();
      var tiles = new HashSet<Vector3Int>(footprint);
      return footprint.Select(c => c + by).Where(c => !tiles.Contains(c)).Distinct();
    }
  }
}
