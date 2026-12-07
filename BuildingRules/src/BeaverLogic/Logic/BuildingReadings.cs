using BeaverLogic.Core.Blocks;
using Timberborn.Automation;
using Timberborn.BlockSystem;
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

    public ReadingServices(ResourceCountingService resourceCounting, IGoodService goods, WeatherService weather,
                           HazardousWeatherService hazardousWeather, GameCycleService gameCycle,
                           IDayNightCycle dayNight, WorkingHoursManager workingHours, IThreadSafeWaterMap waterMap) {
      ResourceCounting = resourceCounting;
      Goods = goods;
      Weather = weather;
      HazardousWeather = hazardousWeather;
      GameCycle = gameCycle;
      DayNight = dayNight;
      WorkingHours = workingHours;
      WaterMap = waterMap;
    }
  }

  /// <summary>What a building's program reads: its district, its own stock, the water at it, the season.</summary>
  public sealed class BuildingReadings : IReadings {
    private readonly ReadingServices _s;
    private readonly BlockObject _blockObject;
    private readonly DistrictBuilding _districtBuilding;
    private readonly Manufactory _manufactory;
    private readonly Automatable _automatable;
    private readonly bool _hasWater;

    public BuildingReadings(ReadingServices services, BlockObject blockObject, DistrictBuilding districtBuilding,
                            Manufactory manufactory, Automatable automatable, bool hasWater) {
      _s = services;
      _blockObject = blockObject;
      _districtBuilding = districtBuilding;
      _manufactory = manufactory;
      _automatable = automatable;
      _hasWater = hasWater;
    }

    public bool HasDistrict => _districtBuilding;
    public bool HasRecipes => _manufactory && _manufactory.ProductionRecipes.Length > 0;
    public bool HasWater => _hasWater;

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
          return Water(measure);
        case Measure.DaysUntilHazard:
          return _s.Weather.IsHazardousWeather ? 0f
              : Mathf.Max(0f, _s.Weather.HazardousWeatherStartCycleDay - _s.GameCycle.PartialCycleDay);
        case Measure.DaysUntilTemperate:
          return !_s.Weather.IsHazardousWeather ? 0f
              : Mathf.Max(0f, _s.Weather.CycleLengthInDays + 1 - _s.GameCycle.PartialCycleDay);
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

    private float? Water(Measure measure) {
      if (!_hasWater) {
        return null;
      }
      var c = _blockObject.Coordinates;
      if (!_s.WaterMap.TryGetColumnFloor(c, out var floor)) {
        return 0f;  // no water column here: dry
      }
      var cell = new Vector3Int(c.x, c.y, floor);
      return measure switch {
        Measure.WaterDepth => _s.WaterMap.WaterDepth(cell),
        Measure.WaterFlow => _s.WaterMap.WaterFlowDirection(cell).magnitude,
        _ => _s.WaterMap.ColumnContamination(cell) * 100f,
      };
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
