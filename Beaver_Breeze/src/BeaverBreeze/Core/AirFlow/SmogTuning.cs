using System;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// The smog's tuning per game tick and its split into steps: used by SmogService, and by the reports so they run
  /// the game's numbers.
  /// </summary>
  public static class SmogTuning {

    /// <summary>
    /// Smog moves this many tiles per tick per unit of air speed (average-wind units: weather and fans included) at
    /// "Smog speed" 100%. No wind: the smog stays put, spreading only by mixing, until the wind returns.
    /// </summary>
    public const float AdvectionPerTick = 1f;

    /// <summary>
    /// A source of strength s adds s x this per tick. Where the air replaces the cell u times per tick, its smog
    /// settles near s x EmissionPerTick / u: about 2 s in average wind near the ground (capped at 1), more in calm
    /// air (build-up), less in strong wind.
    /// </summary>
    public const float EmissionPerTick = 1.5f;

    /// <summary>
    /// Settling ("Smog settling in calm air", levels per tick) and water absorption are divided by
    /// 1 + (speed / CalmSpeed)^2: full in still air and in the lee of obstacles, about a twelfth in the open in
    /// average wind (speed 1).
    /// </summary>
    public const float CalmSpeed = 0.3f;

    /// <summary>
    /// Water exchange (SmogSimulation.Exchange): emission closes this share of the gap to the balance level per tick
    /// at evaporation factor 1; absorption takes in this share of the smog above it in still air.
    /// </summary>
    public const float WaterEmitPerTick = 0.075f;
    public const float WaterAbsorbPerTick = 0.05f;

    /// <summary>
    /// Water contamination gained per tick per unit of smog absorbed, in water 1 deep at "Contaminates water" 100%:
    /// still water 1 deep under thick smog (1, kept up by its sources) gains about 0.1 a day (768 ticks).
    /// </summary>
    public const float WaterContaminationPerSmog = 0.0026f;

    /// <summary>
    /// Water gets at most this share of the contamination that balances with the smog above it: each pond downwind
    /// of another drops to a third at most, so the water-smog-water relay fades quickly.
    /// </summary>
    public const float WaterSaturation = 1f / 3f;

    /// <summary>
    /// Plants ("Plants take in smog" 100%): a cell fully covered by plants (a grown tree's crown) takes in this share
    /// of its smog per tick, about 3x the decay everywhere.
    /// </summary>
    public const float PlantUptakePerTick = 0.04f;

    /// <summary>
    /// Parameters for one of `substeps` steps per tick. The settings as fractions (1 = 100%): speed ("Smog speed"),
    /// settling ("Settling in calm air", levels per tick), vertical mixing and plant uptake ("Plants take in smog").
    /// Shares taken per tick (decay, diffusion, water, plants) become shares per step that compound to the same.
    /// </summary>
    public static SmogParams StepParams(int substeps, float speed = 1f, float settling = 0.3f,
                                        float verticalMixing = 0.25f, float plantUptake = 1f,
                                        int cellSize = 1, int layerHeight = 1) {
      var perTick = SmogParams.Default;
      var inverse = 1f / substeps;
      float PerStep(float share) => 1f - MathF.Pow(1f - share, inverse);
      return new SmogParams {
          Advection = AdvectionPerTick * speed * inverse / Math.Max(1, cellSize),
          VerticalAdvectionScale = (float) Math.Max(1, cellSize) / Math.Max(1, layerHeight),
          WindScale = 1f,
          Diffusion = PerStep(perTick.Diffusion),
          Decay = PerStep(perTick.Decay),
          SourceRate = EmissionPerTick * inverse,
          Settling = settling * inverse,
          SettlingInvCalm2 = 1f / (CalmSpeed * CalmSpeed),
          VerticalMixing = verticalMixing,
          WaterEmit = PerStep(WaterEmitPerTick),
          WaterAbsorb = PerStep(WaterAbsorbPerTick),
          PlantUptake = PerStep(Math.Min(0.9f, PlantUptakePerTick * plantUptake)),
      };
    }

    /// <summary>1 in still air, less in wind: 1 / (1 + speed^2 / CalmSpeed^2).</summary>
    public static float StillAir(float speedSquared) => 1f / (1f + speedSquared / (CalmSpeed * CalmSpeed));
  }
}
