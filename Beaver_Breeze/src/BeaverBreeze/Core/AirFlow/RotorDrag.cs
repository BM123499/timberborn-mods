using System;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// Windmill rotors slow the air passing through them: their rotor blocks (3x3 tiles, the top level of a small
  /// windmill, the top two of a large one: WindmillRotor) are porous (WindGrid.Drag), like a hedge but thinner. The drag also lowers the speed the windmill reads on its own rotor, so a lone windmill
  /// would lose power; Measure finds that loss once (a lone rotor block, Width x Width tiles and Levels high, in
  /// an open, flat test grid), and windmills divide their own readings by it. Only windmills in another one's
  /// wake then lose power.
  /// </summary>
  public static class RotorDrag {

    private const int Nx = 32, Ny = 13, Nz = 8, RotorX = 10, RotorY = 6, RotorZ = 4;
    private const int Steps = 900;

    /// <summary>Mean speed over the rotor's own cells with the drag / without, for the sweep and the live air flow.</summary>
    public readonly struct Factors {
      public readonly float Sweep;
      public readonly float Live;
      public Factors(float sweep, float live) {
        Sweep = sweep;
        Live = live;
      }
      public static Factors None => new(1f, 1f);
    }

    /// <summary>The whole measurement (also the wake behind the rotor, for tests and the log).</summary>
    public sealed class Measurement {
      public Factors Self;
      /// <summary>Live speed with drag / without, 1..6 cells behind the rotor's back, on its middle row and top level.</summary>
      public float[] Wake;
    }

    /// <summary>
    /// The live self factor by wind speed. Moving air keeps its momentum through the porous rotor, so the drag takes
    /// a smaller share of strong wind than of light wind (at 10%: the rotor keeps 68% of light wind, 85% of the
    /// strongest). One factor for all weathers made lone windmills lose power in light wind and gain in strong wind.
    /// Keyed by the open-air speed at the rotor (flow units), so weather, height and fans are all covered.
    /// </summary>
    public sealed class SelfCurve {
      public static readonly SelfCurve None = new(new[] { 1f }, new[] { 1f }, 1f);

      /// <summary>Open-air speed at the rotor without it (ascending), and the live factor at each.</summary>
      public readonly float[] Speeds, Live;
      /// <summary>The sweep's factor (no momentum: the same at every speed).</summary>
      public readonly float Sweep;

      public SelfCurve(float[] speeds, float[] live, float sweep) {
        Speeds = speeds;
        Live = live;
        Sweep = sweep;
      }

      /// <summary>The live factor at an open-air speed (clamped to the measured range).</summary>
      public float LiveAt(float openSpeed) {
        if (openSpeed <= Speeds[0]) {
          return Live[0];
        }
        for (var i = 1; i < Speeds.Length; i++) {
          if (openSpeed <= Speeds[i]) {
            var t = (openSpeed - Speeds[i - 1]) / Math.Max(1e-6f, Speeds[i] - Speeds[i - 1]);
            return Live[i - 1] + (Live[i] - Live[i - 1]) * t;
          }
        }
        return Live[Live.Length - 1];
      }

      /// <summary>
      /// The live factor for a speed read on the rotor (with its drag): the open speed u solves u x factor(u) =
      /// reading; the factor changes slowly with speed, so a few fixed-point steps settle it.
      /// </summary>
      public float LiveForReading(float reading) {
        var f = LiveAt(reading);
        for (var k = 0; k < 4; k++) {
          f = LiveAt(reading / Math.Max(0.05f, f));
        }
        return f;
      }
    }

    /// <summary>Air flow scales measured for SelfCurve: light breeze to well above the strongest weather.</summary>
    public static readonly float[] CurveScales = { 0.25f, 0.5f, 1f, 1.5f, 2f, 3f, 4f };

    /// <summary>The self factor at every CurveScales speed; `atAverage` is the scale-1 measurement (wake, logs).</summary>
    public static SelfCurve MeasureCurve(float porosity, SweepParams sweep, AirFlowParams air, int width, int levels,
                                         out Measurement atAverage) {
      atAverage = null;
      if (porosity <= 0f) {
        atAverage = Measure(0f, sweep, air, width, levels);
        return SelfCurve.None;
      }
      var speeds = new float[CurveScales.Length];
      var live = new float[CurveScales.Length];
      var sweepFactor = 1f;
      for (var k = 0; k < CurveScales.Length; k++) {
        var m = Measure(porosity, sweep, air, width, levels, CurveScales[k], out var open);
        speeds[k] = open;
        live[k] = m.Self.Live;
        sweepFactor = m.Self.Sweep;
        if (CurveScales[k] == 1f) {
          atAverage = m;
        }
      }
      return new SelfCurve(speeds, live, sweepFactor);
    }

    /// <param name="width">Rotor width and depth in tiles (a windmill's footprint).</param>
    /// <param name="levels">Rotor height in levels (its top levels).</param>
    /// <param name="scale">The air flow's scale (AirFlowParams.ReferenceScale: 1 = average weather).</param>
    public static Measurement Measure(float porosity, SweepParams sweep, AirFlowParams air, int width = 1,
                                      int levels = 1, float scale = 1f) {
      return Measure(porosity, sweep, air, width, levels, scale, out _);
    }

    private static Measurement Measure(float porosity, SweepParams sweep, AirFlowParams air, int width, int levels,
                                       float scale, out float openSpeed) {
      openSpeed = 0f;
      if (porosity <= 0f) {
        return new Measurement { Self = Factors.None, Wake = new[] { 1f, 1f, 1f, 1f, 1f, 1f } };
      }
      width = Math.Max(1, Math.Min(5, width));
      levels = Math.Max(1, Math.Min(3, levels));
      Run(0f, width, levels, sweep, air, scale, out var sweepOpen, out var liveOpen);
      Run(porosity, width, levels, sweep, air, scale, out var sweepDrag, out var liveDrag);
      var g = new WindGrid(Nx, Ny, Nz, 1, 1, 0);
      float sweepD = 0f, sweepO = 0f, liveD = 0f, liveO = 0f;
      var n = 0;
      foreach (var i in Cells(g, width, levels)) {
        sweepD += sweepDrag[i];
        sweepO += sweepOpen[i];
        liveD += liveDrag[i];
        liveO += liveOpen[i];
        n++;
      }
      openSpeed = n > 0 ? liveO / n : 0f;
      var wake = new float[6];
      var back = RotorX - width / 2 + width - 1;
      for (var d = 1; d <= wake.Length; d++) {
        var i = g.Index(back + d, RotorY, RotorZ);
        wake[d - 1] = Ratio(liveDrag[i], liveOpen[i]);
      }
      return new Measurement { Self = new Factors(Ratio(sweepD, sweepO), Ratio(liveD, liveO)), Wake = wake };
    }

    private static System.Collections.Generic.IEnumerable<int> Cells(WindGrid g, int width, int levels) {
      var x0 = RotorX - width / 2;
      var y0 = RotorY - width / 2;
      for (var z = RotorZ - levels + 1; z <= RotorZ; z++) {
        for (var y = y0; y < y0 + width; y++) {
          for (var x = x0; x < x0 + width; x++) {
            yield return g.Index(x, y, z);
          }
        }
      }
    }

    private static float Ratio(float a, float b) => b > 1e-4f ? Math.Max(0.05f, Math.Min(1f, a / b)) : 1f;

    /// <summary>Flat ground (z 0), wind toward +x, one porous cell; speeds per cell (sweep, settled live air).</summary>
    private static void Run(float porosity, int width, int levels, SweepParams sweepParams, AirFlowParams airParams,
                            float scale, out float[] sweep, out float[] live) {
      var g = new WindGrid(Nx, Ny, Nz, 1, 1, 0);
      for (var y = 0; y < Ny; y++) {
        for (var x = 0; x < Nx; x++) {
          g.Solidity[g.Index(x, y, 0)] = 255;
        }
      }
      var drag = (byte) Math.Round(CoreMath.Clamp01(porosity) * 255f);
      foreach (var i in Cells(g, width, levels)) {
        g.Drag[i] = drag;
      }
      var bytes = new byte[g.CellCount];
      DirectionalSweep.Run(g, 1f, 0f, Nz, sweepParams, bytes);
      sweep = new float[g.CellCount];
      for (var i = 0; i < sweep.Length; i++) {
        sweep[i] = bytes[i] / 255f;
      }
      var p = airParams;
      p.ReferenceScale = scale;
      var air = new AirFlowSimulation(g, p);
      var reference = sweep;
      air.SetReference((x, y, z) => reference[g.Index(x, y, z)], 0f, parallel: false);
      air.ResetToReference();
      for (var s = 0; s < Steps; s++) {
        air.Step(parallel: false);
      }
      live = new float[g.CellCount];
      for (var z = 0; z < Nz; z++) {
        for (var y = 0; y < Ny; y++) {
          for (var x = 0; x < Nx; x++) {
            live[g.Index(x, y, z)] = air.Speed(x, y, z);
          }
        }
      }
    }

  }
}
