using System;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// Windmill rotors slow the air passing through them: their top cell is porous (WindGrid.Drag), like a
  /// hedge but thinner. The drag also lowers the speed the windmill reads in its own cell, so a lone windmill
  /// would lose power; SelfFactors measures that loss once (a lone rotor cell in an open, flat test grid), and
  /// windmills divide their own reading by it. Only windmills in another one's wake then lose power.
  /// </summary>
  public static class RotorDrag {

    private const int Nx = 28, Ny = 9, Nz = 7, RotorX = 10, RotorY = 4, RotorZ = 3;
    private const int Steps = 900;

    /// <summary>Speed in the rotor's own cell with the drag / without, for the sweep and the live air flow.</summary>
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
      /// <summary>Live speed with drag / without, 1..6 cells behind the rotor (index 0 = 1 behind).</summary>
      public float[] Wake;
    }

    public static Factors SelfFactors(float porosity, SweepParams sweep, AirFlowParams air) =>
        Measure(porosity, sweep, air).Self;

    public static Measurement Measure(float porosity, SweepParams sweep, AirFlowParams air) {
      if (porosity <= 0f) {
        return new Measurement { Self = Factors.None, Wake = new[] { 1f, 1f, 1f, 1f, 1f, 1f } };
      }
      Run(0f, sweep, air, out var sweepOpen, out var liveOpen);
      Run(porosity, sweep, air, out var sweepDrag, out var liveDrag);
      var g = new WindGrid(Nx, Ny, Nz, 1, 1, 0);
      var rotor = g.Index(RotorX, RotorY, RotorZ);
      var wake = new float[6];
      for (var d = 1; d <= wake.Length; d++) {
        var i = g.Index(RotorX + d, RotorY, RotorZ);
        wake[d - 1] = Ratio(liveDrag[i], liveOpen[i]);
      }
      return new Measurement {
          Self = new Factors(Ratio(sweepDrag[rotor], sweepOpen[rotor]), Ratio(liveDrag[rotor], liveOpen[rotor])),
          Wake = wake,
      };
    }

    private static float Ratio(float a, float b) => b > 1e-4f ? Math.Max(0.05f, Math.Min(1f, a / b)) : 1f;

    /// <summary>Flat ground (z 0), wind toward +x, one porous cell; speeds per cell (sweep, settled live air).</summary>
    private static void Run(float porosity, SweepParams sweepParams, AirFlowParams airParams,
                            out float[] sweep, out float[] live) {
      var g = new WindGrid(Nx, Ny, Nz, 1, 1, 0);
      for (var y = 0; y < Ny; y++) {
        for (var x = 0; x < Nx; x++) {
          g.Solidity[g.Index(x, y, 0)] = 255;
        }
      }
      g.Drag[g.Index(RotorX, RotorY, RotorZ)] = (byte) Math.Round(Math.Max(0f, Math.Min(1f, porosity)) * 255f);
      var bytes = new byte[g.CellCount];
      DirectionalSweep.Run(g, 1f, 0f, Nz, sweepParams, bytes);
      sweep = new float[g.CellCount];
      for (var i = 0; i < sweep.Length; i++) {
        sweep[i] = bytes[i] / 255f;
      }
      var p = airParams;
      p.ReferenceScale = 1f;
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
