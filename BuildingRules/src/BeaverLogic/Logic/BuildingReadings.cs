using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;
using Timberborn.Attractions;
using Timberborn.Automation;
using Timberborn.EnterableSystem;
using Timberborn.GoodConsumingBuildingSystem;
using Timberborn.NeedSystem;
using Timberborn.Wellbeing;
using Timberborn.BlockSystem;
using Timberborn.ConstructionSites;
using Timberborn.Reproduction;
using Timberborn.DwellingSystem;
using Timberborn.MechanicalSystem;
using Timberborn.PopulationWorkStatistics;
using Timberborn.ScienceSystem;
using Timberborn.Stockpiles;
using Timberborn.GameCycleSystem;
using Timberborn.GameDistricts;
using Timberborn.Goods;
using Timberborn.GoodsSampling;
using Timberborn.InventorySystem;
using Timberborn.Planting;
using Timberborn.Population;
using Timberborn.HazardousWeatherSystem;
using Timberborn.ResourceCountingSystem;
using Timberborn.TimeSystem;
using Timberborn.WaterSystem;
using Timberborn.WaterBuildings;
using Timberborn.WeatherSystem;
using Timberborn.WorkSystem;
using Timberborn.Wonders;
using Timberborn.Workshops;
using UnityEngine;
using TimberProfiler.Metrics;

namespace BeaverLogic.Logic {

  /// <summary>The game services every building's readings use (one instance, shared).</summary>
  public class ReadingServices {
    public readonly ResourceCountingService ResourceCounting;
    public readonly IGoodService Goods;
    public readonly WeatherService Weather;
    public readonly HazardousWeatherService HazardousWeather;
    public readonly GameCycleService GameCycle;
    public readonly IDayNightCycle DayNight;
    public readonly WorkingHoursManager WorkingHours;
    public readonly IThreadSafeWaterMap WaterMap;
    public readonly ScienceService Science;
    public readonly DistrictCenterRegistry Districts;
    public readonly DistrictFinder DistrictFinder;
    public readonly SignalFinder Signals;
    public readonly WellbeingService Wellbeing;
    /// <summary>The whole settlement's daily samples (the game's statistics window).</summary>
    public readonly GlobalGoodSamplingRegistry GlobalSamples;
    public readonly IBlockService Blocks;
    public readonly GlobalVariables Globals;
    public readonly PlantingService Planting;
    private readonly PopulationService _population;
    private readonly PopulationDataCollector _collector;
    private readonly Dictionary<DistrictCenter, (int Frame, PopulationData Data)> _districtPopulations = new();

    /// <summary>The counts the game's population counter shows, of one district, collected once per frame.</summary>
    public PopulationData PopulationOf(DistrictCenter district) {
      if (!_districtPopulations.TryGetValue(district, out var cached)) {
        cached = (-1, new PopulationData());
      }
      if (cached.Frame != Time.frameCount) {
        _collector.CollectData(district, cached.Data);
        _districtPopulations[district] = (Time.frameCount, cached.Data);
      }
      return cached.Data;
    }

    /// <summary>The same counts for the whole settlement (the game keeps them).</summary>
    public PopulationData GlobalPopulation => _population.GlobalPopulationData;

    public ReadingServices(ResourceCountingService resourceCounting, IGoodService goods, WeatherService weather,
                           HazardousWeatherService hazardousWeather, GameCycleService gameCycle,
                           IDayNightCycle dayNight, WorkingHoursManager workingHours, IThreadSafeWaterMap waterMap,
                           ScienceService science, DistrictCenterRegistry districts,
                           GlobalGoodSamplingRegistry globalSamples, DistrictFinder districtFinder,
                           WellbeingService wellbeing, IBlockService blocks, GlobalVariables globals, PlantingService planting,
                           PopulationService population, PopulationDataCollector collector, SignalFinder signals) {
      Signals = signals;
      Planting = planting;
      _population = population;
      _collector = collector;
      Globals = globals;
      Blocks = blocks;
      Wellbeing = wellbeing;
      Districts = districts;
      DistrictFinder = districtFinder;
      GlobalSamples = globalSamples;
      ResourceCounting = resourceCounting;
      Goods = goods;
      Weather = weather;
      HazardousWeather = hazardousWeather;
      GameCycle = gameCycle;
      DayNight = dayNight;
      WorkingHours = workingHours;
      WaterMap = waterMap;
      Science = science;
    }
  }

  /// <summary>What a building's program reads: its district, its own stock, the water at it, the season.</summary>
  public sealed class BuildingReadings : IReadings {
    private readonly ReadingServices _s;
    private readonly BlockObject _blockObject;
    private readonly DistrictBuilding _districtBuilding;
    private readonly Manufactory _manufactory;
    private readonly Stockpile _stockpile;
    private readonly StreamGauge _streamGauge;
    private readonly ConstructionSite _site;
    private readonly BreedingPod _pod;
    private readonly WonderInventory _wonder;
    private readonly Inventories _inventories;
    private readonly Dwelling _dwelling;
    private readonly PlantingCounter _planting;
    private readonly System.Func<float?> _finishedBatches;
    private readonly Automatable _automatable;
    private readonly MechanicalNode _mechanicalNode;
    private readonly Workplace _workplace;
    private readonly WaterSpots _water;
    private readonly System.Func<string, string> _stateOf;
    /// <summary>Attractions: their places (null on other buildings, whose Enterable holds workers or residents).</summary>
    private readonly Enterable _visited;
    private readonly GoodConsumingBuilding _consuming;
    private readonly YieldCounter _yields;
    private readonly WorkshopProductivityCounter _productivity;
    /// <summary>This building's variables (null: none).</summary>
    private readonly System.Func<string, float?> _local;

    /// <summary>The game's worker type of beavers (<c>WorkerTypeHelper.BeaverWorkerType</c>, in a UI assembly).</summary>
    private const string BeaverWorkerType = "Beaver";

    public BuildingReadings(ReadingServices services, BlockObject blockObject, DistrictBuilding districtBuilding,
                            Manufactory manufactory, Automatable automatable, MechanicalNode mechanicalNode,
                            Workplace workplace,
                            WaterSpots water, System.Func<string, string> stateOf, Attraction attraction = null,
                            Enterable enterable = null, GoodConsumingBuilding consuming = null,
                            YieldCounter yields = null, WorkshopProductivityCounter productivity = null,
                            System.Func<string, float?> local = null, Stockpile stockpile = null,
                            System.Func<float?> finishedBatches = null, StreamGauge streamGauge = null,
                            ConstructionSite site = null, BreedingPod pod = null, WonderInventory wonder = null, Inventories inventories = null,
                            Dwelling dwelling = null, PlantingCounter planting = null) {
      _inventories = inventories ? inventories : null;
      _dwelling = dwelling ? dwelling : null;
      _planting = planting;
      _wonder = wonder ? wonder : null;
      _site = site ? site : null;
      _pod = pod ? pod : null;
      _streamGauge = streamGauge ? streamGauge : null;
      _finishedBatches = finishedBatches;
      _stockpile = stockpile;
      _local = local;
      _yields = yields;
      _productivity = productivity ? productivity : null;
      _visited = attraction && enterable ? enterable : null;
      _consuming = consuming ? consuming : null;
      _s = services;
      _blockObject = blockObject;
      _districtBuilding = districtBuilding;
      _manufactory = manufactory;
      _automatable = automatable;
      _mechanicalNode = mechanicalNode;
      _workplace = workplace;
      _water = water;
      _stateOf = stateOf;
    }

    public bool HasDistrict => _districtBuilding;
    public bool HasRecipes => _manufactory && _manufactory.ProductionRecipes.Length > 0;
    public bool HasStockpile => _stockpile && _stockpile.Inventory != null;
    /// <summary>Only buildings that touch water read it (<see cref="WaterSpots"/>).</summary>
    public bool HasIntakeWater => _water?.Intake != null || _streamGauge;
    public bool HasOutletWater => _water?.Outlet != null;
    /// <summary>Still a construction site (the condition is offered only then; once built it reads 100).</summary>
    public bool HasConstruction => _site && _blockObject.IsUnfinished;
    public bool HasBreeding => _pod;
    public bool HasStreamGauge => _streamGauge;
    /// <summary>A wonder: it takes goods of its own before it can launch.</summary>
    public WonderInventory Wonder => _wonder;
    public bool IsHome => _dwelling;
    /// <summary>A forester or farmhouse: what's ready to be planted.</summary>
    public PlantingCounter Planting => _planting;

    /// <summary>
    /// The building's inventories that take goods in (<paramref name="input"/>) or give them out, without the
    /// construction site's. Read when asked: the game attaches them after this is made.
    /// </summary>
    private IEnumerable<Inventory> Held(bool input) => _inventories == null
        ? Enumerable.Empty<Inventory>()
        : _inventories.AllInventories.Where(i => (!_site || i != _site.Inventory) && (input ? i.IsInput : i.IsOutput));

    public List<string> HeldGoods(bool input) {
      var goods = new SortedSet<string>(System.StringComparer.Ordinal);
      foreach (var inventory in Held(input)) {
        // The game's read-only sets aren't IEnumerable: go through the allowed goods.
        foreach (var allowed in inventory.AllowedGoods) {
          var id = allowed.StorableGood.GoodId;
          if ((input ? inventory.InputGoods.Contains(id) : inventory.OutputGoods.Contains(id)) && _s.Goods.HasGood(id)) {
            goods.Add(id);
          }
        }
      }
      return goods.ToList();
    }

    private float? HeldStock(string good, bool input) {
      var found = false;
      var total = 0;
      foreach (var inventory in Held(input)) {
        if (string.IsNullOrEmpty(good)) {
          found = true;
          total += inventory.TotalAmountInStock;
        } else if (input ? inventory.InputGoods.Contains(good) : inventory.OutputGoods.Contains(good)) {
          found = true;
          total += inventory.AmountInStock(good);
        }
      }
      return found ? total : null;
    }
    public WaterNaming WaterNaming => _water?.Naming ?? WaterNaming.Single;
    public bool HasPower => _mechanicalNode;
    public bool IsGenerator => _mechanicalNode && _mechanicalNode.IsGenerator;
    public bool UsesPower => _mechanicalNode && _mechanicalNode.IsConsumer;
    public bool HasWorkers => _workplace;
    public bool HasVisitors => _visited;
    /// <summary>Uses goods (the Agora, a sauna…): has a supply that runs out.</summary>
    public bool HasSupply => _consuming;
    /// <summary>Collects from plants in a range (a gatherer's flag, a farmhouse): what's ready there.</summary>
    public YieldCounter Yields => _yields;
    /// <summary>A workshop: the game counts its productivity.</summary>
    public bool HasProductivity => _productivity;

    public string StateOf(string setting) => _stateOf?.Invoke(setting);

    /// <summary>Timer names, one per measure, made once (no string built per reading).</summary>
    private static readonly string[] ReadingNames = System.Enum.GetValues(typeof(Measure)).Cast<Measure>()
        .Select(m => "Beaver Logic reading: " + m).ToArray();

    /// <summary>Time each reading for Timber Profiler (dev mode only: set before each evaluation).</summary>
    public static bool TimeEachReading;

    public float? Read(Measure measure, string good, DistrictScope scope = default, int days = 1) {
      if (!TimeEachReading) {
        return ReadValue(measure, good, scope, days);
      }
      var index = (int) measure;
      using var timing = PerfKit.Measure(index >= 0 && index < ReadingNames.Length ? ReadingNames[index]
          : "Beaver Logic reading: other");
      return ReadValue(measure, good, scope, days);
    }

    private float? ReadValue(Measure measure, string good, DistrictScope scope, int days) {
      // No doorway, no district of its own: "this district" reads all of them.
      if (!_districtBuilding && scope.IsOwn) {
        scope = DistrictScope.All;
      }
      switch (measure) {
        // Rounded down, as the game's bars are, so "at least 100" is true only when it is.
        case Measure.ConstructionProgress:
          if (_blockObject && _blockObject.IsFinished) return 100f;
          return _site ? Mathf.Floor(_site.BuildTimeProgress * 100f) : null;
        case Measure.BreedingProgress:
          return _pod ? Mathf.Floor(_pod.CalculateProgress() * 100f) : null;
        case Measure.GreatestWaterDepth:
          return _streamGauge ? _streamGauge.HighestWaterLevel : null;
        case Measure.FinishedBatches:
          return _manufactory ? _finishedBatches?.Invoke() : null;
        case Measure.StockpileStock:
          return HasStockpile ? _stockpile.Inventory.TotalAmountInStock : null;
        case Measure.StockpileFill:
          return HasStockpile && _stockpile.Inventory.Capacity > 0
              ? 100f * _stockpile.Inventory.TotalAmountInStock / _stockpile.Inventory.Capacity : null;
        case Measure.DistrictStock:
        case Measure.DistrictFillRate:
        case Measure.DistrictCapacity: {
          if (string.IsNullOrEmpty(good) || !_s.Goods.HasGood(good)) {
            return null;
          }
          ResourceCount count;
          if (scope.IsAll) {
            count = _s.ResourceCounting.GetGlobalResourceCount(good);
          } else {
            var district = DistrictOf(scope);
            if (!district) {
              return null;
            }
            count = _s.ResourceCounting.GetDistrictResourceCounter(district).GetResourceCount(good);
          }
          return measure switch {
            Measure.DistrictStock => count.AvailableStock,
            Measure.DistrictCapacity => count.TotalCapacity,
            _ => count.FillRate * 100f,
          };
        }
        case Measure.DistrictProduced:
        case Measure.DistrictConsumed:
        case Measure.DistrictNet:
          return Daily(measure, good, scope, days);
        case Measure.Residents:
          return _dwelling ? _dwelling.NumberOfDwellers : null;
        case Measure.FreeBedsHere:
          return _dwelling ? Mathf.Max(0, _dwelling.MaxBeavers - _dwelling.NumberOfDwellers) : null;
        case Measure.SpotsToPlant:
          return _planting?.Spots();
        case Measure.DayNumber:
          return _s.DayNight.DayNumber;
        case Measure.CycleNumber:
          return _s.GameCycle.Cycle;
        case Measure.OutputStock:
          return _manufactory ? OutputStock(good) : HeldStock(good, false);
        case Measure.InputStock:
          if (string.IsNullOrEmpty(good)) {
            return null;
          }
          if (!_manufactory) {
            return HeldStock(good, true);
          }
          return _manufactory.Inventory == null ? null : _manufactory.Inventory.AmountInStock(good);
        case Measure.WaterDepth:
        case Measure.WaterFlow:
        case Measure.WaterContamination:
        case Measure.OutletDepth:
        case Measure.OutletFlow:
        case Measure.OutletContamination:
          return Water(measure);
        case Measure.DaysUntilHazard:
          return _s.Weather.IsHazardousWeather ? 0f
              : Mathf.Max(0f, _s.Weather.HazardousWeatherStartCycleDay - _s.GameCycle.PartialCycleDay);
        case Measure.DaysUntilTemperate:
          return !_s.Weather.IsHazardousWeather ? 0f
              : Mathf.Max(0f, _s.Weather.CycleLengthInDays + 1 - _s.GameCycle.PartialCycleDay);
        case Measure.HazardDuration:
          return _s.Weather.HazardousWeatherDuration;
        case Measure.OwnPowerOutput:
          return _mechanicalNode && _mechanicalNode.IsGenerator ? _mechanicalNode.Actuals.PowerOutput : null;
        case Measure.PowerSurplus:
        case Measure.BatteryStored:
        case Measure.BatteryCapacity:
        case Measure.PowerSupply:
        case Measure.PowerDemand:
        case Measure.BatteryCharge:
        case Measure.PowerMet:
          return Power(measure);
        case Measure.DistrictBeavers:
        case Measure.DistrictBots:
        case Measure.DistrictBeds:
        case Measure.DistrictHomeless:
        case Measure.DistrictUnemployed:
          return Population(measure, scope);
        case Measure.Workers:
          return _workplace ? _workplace.NumberOfAssignedWorkers : null;
        case Measure.Visitors:
          return _visited ? _visited.NumberOfEnterersInside : null;
        case Measure.SupplyHours: {
          if (!_consuming || _consuming.Inventory == null) {
            return null;
          }
          var hours = _consuming.HoursUntilNoSupply();
          // No goods it uses (float.MaxValue): it never runs out.
          return hours > 100000f ? 100000f : hours;
        }
        case Measure.DistrictNeed:
          return NeedMet(good, scope);
        case Measure.DistrictWellbeing: {
          if (scope.IsAll) {
            return _s.Wellbeing.AverageGlobalWellbeing;
          }
          var district = DistrictOf(scope);
          return district ? _s.Wellbeing.GetAverageDistrictWellbeing(district) : null;
        }
        case Measure.SciencePoints:
          return _s.Science.SciencePoints;
        case Measure.ReadyToCollect:
          return _yields?.Ready(good);
        case Measure.Productivity:
          // Counted only once built, like the game's panel.
          return _productivity && _productivity.Enabled ? _productivity.CalculateProductivity() * 100f : null;
        case Measure.ProductionProgress:
          return _manufactory && _manufactory.HasCurrentRecipe ? _manufactory.ProductionProgress * 100f : null;
        default:
          return DistrictMeasures.IsPopulation(measure) ? Counted(measure, scope) : null;
      }
    }

    private float? Counted(Measure measure, DistrictScope scope) {
      PopulationData data;
      if (scope.IsAll) {
        data = _s.GlobalPopulation;
      } else {
        var district = DistrictOf(scope);
        if (!district) {
          return null;
        }
        data = _s.PopulationOf(district);
      }
      return measure switch {
        Measure.DistrictPopulation => data.TotalPopulation,
        Measure.DistrictAdults => data.NumberOfAdults,
        Measure.DistrictChildren => data.NumberOfChildren,
        Measure.DistrictOccupiedBeds => data.BedData.OccupiedBeds,
        Measure.DistrictFreeBeds => data.BedData.FreeBeds,
        Measure.DistrictJobs => data.BeaverWorkplaceData.TotalWorkslots,
        Measure.DistrictEmployed => data.BeaverWorkplaceData.OccupiedWorkslots,
        Measure.DistrictVacancies => data.BeaverWorkplaceData.FreeWorkslots,
        Measure.DistrictWorkers => data.BeaverWorkforceData.Total,
        Measure.DistrictHealthyWorkers => data.BeaverWorkforceData.Employable,
        Measure.DistrictUnhealthyWorkers => data.BeaverWorkforceData.Unemployable,
        Measure.DistrictContaminated => data.ContaminationData.ContaminatedTotal,
        Measure.DistrictContaminatedAdults => data.ContaminationData.ContaminatedAdults,
        Measure.DistrictContaminatedChildren => data.ContaminationData.ContaminatedChildren,
        _ => null,
      };
    }

    /// <summary>The building's power network, like the game's power meter (null: not on one).</summary>
    private float? Power(Measure measure) {
      var graph = _mechanicalNode ? _mechanicalNode.Graph : null;
      if (graph == null) {
        return null;
      }
      return measure switch {
        Measure.PowerSupply => graph.PowerSupply,
        Measure.PowerDemand => graph.PowerDemand,
        Measure.PowerMet => graph.PowerEfficiency * 100f,
        Measure.PowerSurplus => graph.PowerSurplus,
        // No battery on the network: nothing to read.
        _ when graph.BatteryCapacity <= 0 => null,
        Measure.BatteryStored => graph.BatteryCharge,
        Measure.BatteryCapacity => graph.BatteryCapacity,
        _ => graph.BatteryChargeLevel * 100f,
      };
    }

    private DistrictCenter OwnDistrict => _districtBuilding ? _districtBuilding.GetInstantOrConstructionDistrict() : null;

    /// <summary>The one district a measure reads: the chosen one (null when it's gone), else the building's own.</summary>
    private DistrictCenter DistrictOf(DistrictScope scope) => scope.IsNamed ? _s.DistrictFinder.Find(scope) : OwnDistrict;

    /// <summary>
    /// A good made / used / made minus used per day, averaged over the last <paramref name="days"/> samples: the
    /// game's statistics, taken at each dawn (fewer days at the start of a game: those there are; none: 0).
    /// </summary>
    private float? Daily(Measure measure, string good, DistrictScope scope, int days) {
      if (string.IsNullOrEmpty(good) || !_s.Goods.HasGood(good)) {
        return null;
      }
      GoodSamplingRegistry registry;
      if (scope.IsAll) {
        registry = _s.GlobalSamples.GoodSamplingRegistry;
      } else {
        var district = DistrictOf(scope);
        var sampling = district ? district.GetComponent<DistrictGoodSamplingRegistry>() : null;
        if (!sampling) {
          return null;
        }
        registry = sampling.GoodSamplingRegistry;
      }
      if (registry == null) {
        return null;
      }
      var samples = registry.GetGoodSampleHistory(good).GoodSamples;
      if (samples.Count == 0) {
        return 0f;
      }
      var n = Mathf.Clamp(days, 1, samples.Count);
      float made = 0f, used = 0f;
      for (var i = samples.Count - n; i < samples.Count; i++) {
        made += samples[i].Production;
        used += Mathf.Abs(samples[i].Consumption);
      }
      var total = measure switch {
        Measure.DistrictProduced => made,
        Measure.DistrictConsumed => used,
        _ => made - used,
      };
      return total / n;
    }

    /// <summary>
    /// Of the beavers (bots have no wellbeing), the share with <paramref name="need"/> met, 0..100 %: the game's
    /// wellbeing window ("12 / 30"); for a need that only ever hurts (IsNeverPositive), those it hurts now.
    /// </summary>
    private float? NeedMet(string need, DistrictScope scope) {
      if (string.IsNullOrEmpty(need)) {
        return null;
      }
      int met = 0, total = 0;
      if (scope.IsAll) {
        foreach (var district in _s.Districts.FinishedDistrictCenters) {
          CountNeed(district, need, ref met, ref total);
        }
      } else {
        var district = DistrictOf(scope);
        if (!district) {
          return null;
        }
        CountNeed(district, need, ref met, ref total);
      }
      return total == 0 ? 0f : met * 100f / total;
    }

    private static void CountNeed(DistrictCenter district, string need, ref int met, ref int total) {
      foreach (var beaver in district.DistrictPopulation.Beavers) {
        var needs = beaver.GetComponent<NeedManager>();
        if (!needs || !needs.HasNeed(need)) {
          continue;
        }
        total++;
        var favorable = needs.NeedIsFavorable(need);
        if (needs.GetNeedSpec(need).IsNeverPositive ? !favorable : favorable) {
          met++;
        }
      }
    }

    /// <summary>The district's population (or all districts'), counted like the game's population panel.</summary>
    private float? Population(Measure measure, DistrictScope scope) {
      if (!scope.IsAll) {
        var district = DistrictOf(scope);
        return district ? Population(measure, district) : null;
      }
      var sum = 0f;
      foreach (var district in _s.Districts.FinishedDistrictCenters) {
        sum += Population(measure, district) ?? 0f;
      }
      return sum;
    }

    private static float? Population(Measure measure, DistrictCenter district) {
      var population = district.DistrictPopulation;
      switch (measure) {
        case Measure.DistrictBeavers:
          return population.NumberOfAdults + population.NumberOfChildren;
        case Measure.DistrictBots:
          return population.NumberOfBots;
        case Measure.DistrictBeds: {
          var beds = district.GetComponent<DistrictDwellingStatisticsProvider>().GetDwellingStatistics();
          return beds.OccupiedBeds + beds.FreeBeds;
        }
        case Measure.DistrictHomeless: {
          var beds = district.GetComponent<DistrictDwellingStatisticsProvider>().GetDwellingStatistics();
          return Mathf.Max(0, population.NumberOfAdults + population.NumberOfChildren - beds.OccupiedBeds);
        }
        default: {
          var workers = district.GetComponent<DistrictWorkRefusingStatisticsProvider>()
              .GetWorkRefusingStatistics(BeaverWorkerType).NotRefusingWorkers;
          var employed = district.GetComponent<DistrictEmploymentStatisticsProvider>()
              .GetEmploymentStatistics(BeaverWorkerType).EmployedWorkers;
          return Mathf.Max(0, workers - employed);
        }
      }
    }

    public float? Variable(string name, bool global, Combine combine) {
      if (string.IsNullOrEmpty(name)) {
        return null;
      }
      return global ? _s.Globals.Read(name, combine) : _local?.Invoke(name) ?? 0f;
    }

    public bool? Signal(string id, string name) {
      if (!TimeEachReading) {
        return ReadSignal(id, name);
      }
      using var timing = PerfKit.Measure("Beaver Logic reading: Signal");
      return ReadSignal(id, name);
    }

    private bool? ReadSignal(string id, string name) {
      var source = _s.Signals.Find(id, name);
      return source && source.State != AutomatorState.Error ? source.State == AutomatorState.On : null;
    }

    public bool? Is(BuildingState state) {
      switch (state) {
        case BuildingState.MissingInputs: {
          var recipe = _manufactory ? _manufactory.CurrentRecipe : null;
          if (recipe == null || !recipe.ConsumesIngredients || _manufactory.Inventory == null) {
            return null;
          }
          return !_manufactory.HasAllIngredients;
        }
        case BuildingState.OutputFull: {
          var recipe = _manufactory ? _manufactory.CurrentRecipe : null;
          if (recipe == null || !recipe.ProducesProducts || _manufactory.Inventory == null) {
            return null;
          }
          return !_manufactory.HasUnreservedCapacityForCurrentProducts();
        }
        case BuildingState.Full:
          return _visited ? _visited.NumberOfEnterersInside >= _visited.Capacity : null;
        case BuildingState.NoPower:
          if (!UsesPower) {
            return null;
          }
          return _mechanicalNode.Graph == null || !_mechanicalNode.Graph.Powered;
        default:
          return null;
      }
    }

    private float? OutputStock(string good) {
      if (!_manufactory || _manufactory.Inventory == null) {
        return null;
      }
      var inventory = _manufactory.Inventory;
      if (!string.IsNullOrEmpty(good)) {
        return inventory.AmountInStock(good);
      }
      var recipe = _manufactory.CurrentRecipe;
      if (recipe == null || !recipe.ProducesProducts) {
        return null;
      }
      var total = 0;
      foreach (var product in recipe.Products) {
        total += inventory.AmountInStock(product.Id);
      }
      return total;
    }

    /// <summary>
    /// The water at one of the building's spots (<see cref="WaterSpots"/>): of its cells, the one with the deepest
    /// water. A floodgate's upstream is its deeper side, downstream the other.
    /// </summary>
    private float? Water(Measure measure) {
      if (_streamGauge) {
        return WaterMeasures.Base(measure) switch {
          Measure.WaterDepth => _streamGauge.WaterLevel,
          Measure.WaterFlow => _streamGauge.WaterCurrent,
          _ => _streamGauge.ContaminationLevel * 100f,
        };
      }
      var outlet = WaterMeasures.IsOutlet(measure);
      var spot = _water == null ? null : outlet ? _water.Outlet : _water.Intake;
      if (spot == null) {
        return null;
      }
      var at = Deepest(spot());
      if (_water.DeeperIsIntake) {
        var other = Deepest((outlet ? _water.Intake : _water.Outlet)());
        // Upstream: the other side when deeper; downstream: when shallower (a tie keeps each its own side).
        if (outlet ? other.Depth < at.Depth : other.Depth > at.Depth) {
          at = other;
        }
      }
      if (!at.Cell.HasValue) {
        return 0f;
      }
      return WaterMeasures.Base(measure) switch {
        Measure.WaterDepth => at.Depth,
        Measure.WaterFlow => _s.WaterMap.WaterFlowDirection(at.Cell.Value).magnitude,
        _ => _s.WaterMap.ColumnContamination(at.Cell.Value) * 100f,
      };
    }

    /// <summary>Of <paramref name="cells"/>, the one with the deepest water (null cell, depth 0: all dry).</summary>
    private (Vector3Int? Cell, float Depth) Deepest(System.Collections.Generic.IEnumerable<Vector3Int> cells) {
      Vector3Int? best = null;
      var bestDepth = 0f;
      foreach (var c in cells) {
        if (!_s.WaterMap.TryGetColumnFloor(c, out var floor)) {
          continue;  // no water column here: dry
        }
        var cell = new Vector3Int(c.x, c.y, floor);
        var depth = _s.WaterMap.WaterDepth(cell);
        if (!best.HasValue || depth > bestDepth) {
          bestDepth = depth;
          best = cell;
        }
      }
      return (best, bestDepth);
    }

    public bool? InputsAvailable {
      get {
        if (!TimeEachReading) {
          return ReadInputs();
        }
        using var timing = PerfKit.Measure("Beaver Logic reading: Inputs");
        return ReadInputs();
      }
    }

    private bool? ReadInputs() {
      var recipe = _manufactory ? _manufactory.CurrentRecipe : null;
      if (recipe == null || !recipe.ConsumesIngredients || _manufactory.Inventory == null) {
        return null;
      }
      var district = _districtBuilding ? _districtBuilding.GetInstantOrConstructionDistrict() : null;
      var counter = district ? _s.ResourceCounting.GetDistrictResourceCounter(district) : null;
      foreach (var ingredient in recipe.Ingredients) {
        var have = _manufactory.Inventory.AmountInStock(ingredient.Id);
        if (have >= ingredient.Amount) {
          continue;
        }
        var available = counter ? counter.GetResourceCount(ingredient.Id).AvailableStock : 0;
        if (have + available < ingredient.Amount) {
          return false;
        }
      }
      return true;
    }

    public Season Season {
      get {
        if (!_s.Weather.IsHazardousWeather) {
          return Season.Temperate;
        }
        return _s.HazardousWeather.CurrentCycleHazardousWeather switch {
          DroughtWeather => Season.Drought,
          BadtideWeather => Season.Badtide,
          _ => Season.None,
        };
      }
    }

    public float HoursToday => _s.DayNight.HoursPassedToday;

    public float WorkEndHours => _s.WorkingHours.EndHours;

    public WireState Wire {
      get {
        if (!_automatable) {
          return WireState.Disconnected;
        }
        return _automatable.State switch {
          ConnectionState.On => WireState.On,
          ConnectionState.Off => WireState.Off,
          _ => WireState.Disconnected,
        };
      }
    }
  }
}
