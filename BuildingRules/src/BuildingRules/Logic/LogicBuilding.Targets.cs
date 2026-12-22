using BuildingRules.Core.Blocks;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;
using Timberborn.DistributionSystem;
using Timberborn.Emptying;
using Timberborn.Explosions;
using Timberborn.Fields;
using Timberborn.FireworkSystem;
using Timberborn.GameDistricts;
using Timberborn.GameDistrictsMigration;
using Timberborn.Gathering;
using Timberborn.Hauling;
using Timberborn.Illumination;
using Timberborn.InventorySystem;
using Timberborn.Planting;
using Timberborn.PowerManagement;
using Timberborn.StockpilePrioritySystem;
using Timberborn.Stockpiles;
using Timberborn.WaterBuildings;
using Timberborn.WorldPersistence;
using Timberborn.WaterSourceSystem;
using Timberborn.WorkSystem;
using Timberborn.Workshops;

namespace BuildingRules.Logic {

  // Which settings a building has, from its components.
  public partial class LogicBuilding {
    /// <summary>The settings this building has, found by its components. Called once, from Awake.</summary>
    private void FindTargets(Manufactory manufactory, StreamGauge gauge) {
      if (manufactory) {
        manufactory.RecipeChanged += (_, _) => _finishedBatches = 0;
        manufactory.ProductionFinished += (_, _) => {
          if (_finishedBatches < int.MaxValue) _finishedBatches++;
        };
      }
      if (manufactory && manufactory.ProductionRecipes.Length > 1) {
        Add(new RecipeTarget(manufactory, _loc));
      }
      if (GetComponent<Gate>() is { } gate && gate) {
        Add(new GateTarget(gate, _loc, () => Ruled(Settings.Gate)));
      }
      if (GetComponent<Floodgate>() is { } floodgate && floodgate) {
        Add(new FloodgateTarget(floodgate, _loc));
      }
      if (GetComponent<Workplace>() is { } workplace && workplace && workplace.MaxWorkers > 1) {
        Add(new WorkersTarget(workplace, _loc));
      }
      // Only where both may work (not where the spec allows a single type, like the bot assembler's).
      if (GetComponent<WorkplaceWorkerType>() is { } workerType && workerType
          && GetComponent<WorkplaceSpec>() is { } workplaceSpec && !workplaceSpec.DisallowOtherWorkerTypes) {
        Add(new WorkerTypeTarget(workerType, _loc));
      }
      if (GetComponent<WorkplacePriority>() is { } priority && priority) {
        Add(new PriorityTarget(priority, _loc));
      }
      if (GetComponent<HaulPrioritizable>() is { } haul && haul) {
        Add(new HaulersTarget(haul, _loc));
      }
      // Storage only: a building that empties itself while paused (AutoEmptiable) would fight the control.
      if (GetComponent<Emptiable>() is { } storage && storage && !GetComponent<AutoEmptiable>()) {
        Add(new EmptyingTarget(storage, GetComponent<StockpilePriority>(), _loc));
      }
      if (GetComponent<Clutch>() is { } clutch && clutch) {
        Add(new ClutchTarget(clutch, _loc, () => Ruled(Settings.Clutch)));
      }
      if (GetComponent<ITransmitter>() != null) {
        _output = GetComponent<Automator>();
        Add(new SignalTarget(_output, _loc));
      }
      if (GetComponent<CustomizableIlluminator>() is { } light && light) {
        Add(new ColorTarget(light, _illumination, _loc));
      }
      if (GetComponent<FillValve>() is { } fillValve && fillValve) {
        Add(new FillValveTarget(fillValve, _loc));
      }
      if (GetComponent<ThrottlingValve>() is { } valve && valve) {
        Add(new ValveTarget(valve, _loc));
      }
      // Mechanical pumps: fluid and flow rate; every pump with a pipe (mechanical or worked): its depth limit.
      if (GetComponent<WaterMover>() is { } mover && mover) {
        Add(new PumpFluidTarget(mover, _loc));
        Add(new PumpFlowTarget(mover, _loc));
      }
      if (GetComponent<WaterInputPipeCoordinates>() is { } pipe && pipe && GetComponent<WaterInputPipeSpec>() is { } pipeSpec) {
        Add(new PumpDepthTarget(pipe, pipeSpec, _loc));
      }
      if (GetComponent<WaterSourceRegulator>() is { } regulator && regulator) {
        Add(new RegulatorTarget(regulator, _loc, () => Ruled(Settings.Regulator)));
      }
      // A water source of the map: dev mode only, as in the game's panel (its strength; contamination is left out:
      // the game doesn't save it and badtide rewrites it every tick).
      if (GetComponent<WaterSource>() is { } source && source) {
        Add(new WaterStrengthTarget(source, _waterStrengths, _loc));
        _devOnly.Add(Settings.WaterStrength);
        _devOnlyEntity = true;
      }
      if (GetComponent<FarmHouse>() is { } farmHouse && farmHouse) {
        Add(new FarmWorkTarget(farmHouse, _loc));
      }
      if (GetComponent<DistrictDefaultWorkerType>() is { } districtWorkerType && districtWorkerType) {
        Add(new DistrictWorkerTypeTarget(districtWorkerType, _loc));
      }
      if (GetComponent<PlantablePrioritizer>() is { } planting && planting
          && GetComponent<PlanterBuilding>() is { } planter && planter) {
        Add(new PlantingTarget(planting, planter, _loc));
      }
      if (GetComponent<GatherablePrioritizer>() is { } gathering && gathering
          && GetComponent<GathererFlag>() is { } flag && flag) {
        Add(new GatheringTarget(gathering, flag, _loc, _goods));
      }
      if (GetComponent<DistrictCenter>() is { } center && center) {
        AddMigration("AdultsDistributor", Settings.AdultsMinimum, Settings.AdultsEmigration, Settings.AdultsImmigration);
        AddMigration("ChildrenDistributor", Settings.ChildrenMinimum, Settings.ChildrenEmigration,
            Settings.ChildrenImmigration);
        AddMigration("BotsDistributor", Settings.BotsMinimum, Settings.BotsEmigration, Settings.BotsImmigration);
        AddMigration("ContaminatedDistributor", Settings.ContaminatedMinimum, Settings.ContaminatedEmigration,
            Settings.ContaminatedImmigration);
      }
      // The district centre: import and export, a setting per good.
      if (GetComponent<DistrictDistributionSetting>() is { } district && district) {
        foreach (var good in _goods.Goods) {
          Add(new ImportTarget(district, good, _loc));
          Add(new ExportTarget(district, good, _loc));
        }
      }
      if (GetComponent<SingleGoodAllower>() is { } allower && allower && GetComponent<Stockpile>() is { } stockpile && stockpile) {
        Add(new StoredGoodTarget(allower, stockpile, _loc, _goods));
      }
      if (GetComponent<FireworkLauncher>() is { } launcher && launcher) {
        Add(new FireworkTarget(launcher, _fireworks));
        Add(new FireworkModeTarget(launcher, _loc));
        Add(new WholeNumberTarget(Settings.FireworkHeading, FireworkLimits.MinHeading, FireworkLimits.MaxHeading, 5, "°",
            "BuildingRules.State.Degrees", () => launcher.Heading, launcher.SetHeading, _loc, -90, 0, 90, 180));
        Add(new WholeNumberTarget(Settings.FireworkPitch, FireworkLimits.MinPitch, FireworkLimits.MaxPitch, 1, "°",
            "BuildingRules.State.Degrees", () => launcher.Pitch, launcher.SetPitch, _loc, -30, -15, 0, 15, 30));
        Add(new WholeNumberTarget(Settings.FireworkDistance, FireworkLimits.MinFlightDistance, FireworkLimits.MaxFlightDistance, 1,
            "m", "BuildingRules.State.Meters", () => launcher.FlightDistance, launcher.SetFlightDistance, _loc, 10, 20, 30, 40));
      }
      if (GetComponent<Dynamite>() is { } dynamite && dynamite) {
        Add(new DynamiteTarget(dynamite, _loc));
      }
      if (DetonatorTarget.Of(this, _loc) is { } detonator) {
        Add(detonator);
      }
      if (GetComponent<UnstableCore>() is { } core && core) {
        // The game shows these only in dev mode or the map editor (UnstableCoreFragment, UnstableCoreDebugFragment).
        Add(new CoreDetonateTarget(core, _loc));
        Add(new WholeNumberTarget(Settings.CoreRadius, core.MinExplosionRadius, core.MaxExplosionRadius, 1, "m",
            "BuildingRules.State.Meters", () => core.ExplosionRadius, core.SetRadius, _loc,
            core.MinExplosionRadius, core.MaxExplosionRadius));
        _devOnly.Add(Settings.Detonate);
        _devOnly.Add(Settings.CoreRadius);
      }
      if (GetComponent<PowerUse>() is { } powerUse && powerUse && powerUse.Applies) {
        _powerUse = powerUse;
        Add(new WholeNumberTarget(Settings.PowerUse, 0, PowerUse.Full, 5, "%", "BuildingRules.State.Percent",
            () => powerUse.Percent, powerUse.Set, _loc, 25, 50, 75, 100));
      }
      if (gauge) {
        Add(new DepthResetTarget(gauge, _loc));
      }
      _notice = new NoticeTarget(_loc, _badges, _sounds);
      Add(_notice);
    }

    /// <summary>One group's migration settings, as the game's migration panel has them.</summary>
    private void AddMigration(string componentName, string minimum, string emigration, string immigration) {
      var distributor = this.GetNamedComponent<PopulationDistributor>(componentName);
      if (distributor == null) {
        return;
      }
      Add(new WholeNumberTarget(minimum, 0, 999, 1, "", "BuildingRules.State.Count",
          () => distributor.Minimum, distributor.SetMinimumAndMigrate, _loc, 0, 5, 10, 20, 50));
      Add(new MigrationAllowTarget(emigration, distributor, false, _loc));
      Add(new MigrationAllowTarget(immigration, distributor, true, _loc));
    }
  }

}
