using System.Collections.Generic;
using Timberborn.BlockSystem;
using Timberborn.GameCycleSystem;
using Timberborn.GameDistricts;
using Timberborn.NeedSystem;
using Timberborn.Goods;
using Timberborn.GoodsSampling;
using Timberborn.HazardousWeatherSystem;
using Timberborn.Planting;
using Timberborn.Population;
using Timberborn.ResourceCountingSystem;
using Timberborn.ScienceSystem;
using Timberborn.TimeSystem;
using Timberborn.WaterSystem;
using Timberborn.WeatherSystem;
using Timberborn.Wellbeing;
using Timberborn.WorkSystem;
using UnityEngine;

namespace BuildingRules.Logic {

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

    private readonly Dictionary<(DistrictCenter, string), (int Frame, int Met, int Total)> _needs = new();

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

    /// <summary>
    /// Of a district's beavers with <paramref name="need"/>, how many have it met (for a need that only ever hurts:
    /// how many it hurts now). Counted once per frame: it goes beaver by beaver.
    /// </summary>
    public (int Met, int Total) NeedCount(DistrictCenter district, string need) {
      var key = (district, need);
      if (_needs.TryGetValue(key, out var cached) && cached.Frame == Time.frameCount) {
        return (cached.Met, cached.Total);
      }
      int met = 0, total = 0;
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
      _needs[key] = (Time.frameCount, met, total);
      return (met, total);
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

}
