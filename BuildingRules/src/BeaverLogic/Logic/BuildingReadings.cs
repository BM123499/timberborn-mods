using BeaverLogic.Core.Blocks;
using Timberborn.Automation;
using Timberborn.BlockSystem;
using Timberborn.DwellingSystem;
using Timberborn.MechanicalSystem;
using Timberborn.PopulationWorkStatistics;
using Timberborn.ScienceSystem;
using Timberborn.GameCycleSystem;
using Timberborn.GameDistricts;
using Timberborn.Goods;
using Timberborn.HazardousWeatherSystem;
using Timberborn.ResourceCountingSystem;
using Timberborn.TimeSystem;
using Timberborn.WaterSystem;
using Timberborn.WeatherSystem;
using Timberborn.WorkSystem;
using Timberborn.Workshops;
using UnityEngine;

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

    public ReadingServices(ResourceCountingService resourceCounting, IGoodService goods, WeatherService weather,
                           HazardousWeatherService hazardousWeather, GameCycleService gameCycle,
                           IDayNightCycle dayNight, WorkingHoursManager workingHours, IThreadSafeWaterMap waterMap,
                           ScienceService science) {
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
    private readonly Automatable _automatable;
    private readonly MechanicalNode _mechanicalNode;
    private readonly Workplace _workplace;
    private readonly WaterSpots _water;
    private readonly System.Func<string, string> _stateOf;

    /// <summary>The game's worker type of beavers (<c>WorkerTypeHelper.BeaverWorkerType</c>, in a UI assembly).</summary>
    private const string BeaverWorkerType = "Beaver";

    public BuildingReadings(ReadingServices services, BlockObject blockObject, DistrictBuilding districtBuilding,
                            Manufactory manufactory, Automatable automatable, MechanicalNode mechanicalNode,
                            Workplace workplace,
                            WaterSpots water, System.Func<string, string> stateOf) {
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
    /// <summary>Only buildings that touch water read it (<see cref="WaterSpots"/>).</summary>
    public bool HasIntakeWater => _water?.Intake != null;
    public bool HasOutletWater => _water?.Outlet != null;
    public WaterNaming WaterNaming => _water?.Naming ?? WaterNaming.Single;
    public bool HasPower => _mechanicalNode;
    public bool UsesPower => _mechanicalNode && _mechanicalNode.IsConsumer;
    public bool HasWorkers => _workplace;

    public string StateOf(string setting) => _stateOf?.Invoke(setting);

    public float? Read(Measure measure, string good) {
      switch (measure) {
        case Measure.DistrictStock:
        case Measure.DistrictFillRate: {
          if (string.IsNullOrEmpty(good) || !_s.Goods.HasGood(good) || !_districtBuilding) {
            return null;
          }
          var district = _districtBuilding.GetInstantOrConstructionDistrict();
          if (!district) {
            return null;
          }
          var count = _s.ResourceCounting.GetDistrictResourceCounter(district).GetResourceCount(good);
          return measure == Measure.DistrictStock ? count.AvailableStock : count.FillRate * 100f;
        }
        case Measure.OutputStock:
          return OutputStock(good);
        case Measure.InputStock:
          if (!_manufactory || _manufactory.Inventory == null || string.IsNullOrEmpty(good)) {
            return null;
          }
          return _manufactory.Inventory.AmountInStock(good);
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
        case Measure.PowerSupply:
        case Measure.PowerDemand:
        case Measure.BatteryCharge:
          return Power(measure);
        case Measure.DistrictBeavers:
        case Measure.DistrictBots:
        case Measure.DistrictBeds:
        case Measure.DistrictHomeless:
        case Measure.DistrictUnemployed:
          return Population(measure);
        case Measure.Workers:
          return _workplace ? _workplace.NumberOfAssignedWorkers : null;
        case Measure.SciencePoints:
          return _s.Science.SciencePoints;
        default:
          return null;
      }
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
        _ => graph.BatteryCapacity > 0 ? graph.BatteryChargeLevel * 100f : null,
      };
    }

    /// <summary>The district's population, counted like the game's population panel.</summary>
    private float? Population(Measure measure) {
      var district = _districtBuilding ? _districtBuilding.GetInstantOrConstructionDistrict() : null;
      if (!district) {
        return null;
      }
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
