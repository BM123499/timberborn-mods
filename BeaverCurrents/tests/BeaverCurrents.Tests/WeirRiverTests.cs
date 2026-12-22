using System;
using BeaverCurrents.Core;
using Xunit;
using Xunit.Abstractions;

namespace BeaverCurrents.Tests {
  /// <summary>
  /// <see cref="Weir.Limit"/> on moving water: one row of the game's water (face rule with its gate rule, and the apply
  /// step), as in tools/weir_1d.js. The rule reads depths taken every other substep, as the mod's copy is.
  /// </summary>
  public class WeirRiverTests {

    private const float Dt = 0.3f;
    private const int N = 100, Edge = 50;

    private readonly ITestOutputHelper _output;

    public WeirRiverTests(ITestOutputHelper output) => _output = output;

    private sealed class River {
      public readonly float[] Floor = new float[N + 1], Gate = new float[N + 1];
      public float[] Depth = new float[N + 1], Old = new float[N + 1], Copy = new float[N + 1];
      private readonly float[,] _stored = new float[N + 1, 2];
      public float Source;
      public float EdgeFlow;
      private int _step;

      public River(float source) {
        Source = source;
        for (var i = 0; i < N; i++) {
          Floor[i] = 1f;
          Gate[i] = -1f;
        }
        Gate[N] = -1f;
      }

      private float Face(int i, int k, int j) {
        var head = Floor[i] + Depth[i] - Floor[j] - Depth[j];
        var carried = _stored[i, k] * 0.999f;
        var gate = Gate[j];
        if (gate >= 0f) {
          carried *= 0.995f;
          var above = Floor[i] + Depth[i] - Floor[j];
          if (above < gate) {
            var smoothing = Math.Clamp(1f - (Depth[i] - Old[i]) * 2.25f, 0.5f, 2f);
            return carried - 0.02f * Math.Clamp(Math.Clamp((gate - above) / 0.1f, 0f, 1f) * smoothing, 0f, 1f);
          }
          if (above - gate < 0.1f && head > 0f) {
            head *= (above - gate) / 0.1f;
          }
        } else if (Depth[j] == 0f && Floor[i] == Floor[j]) {
          head -= 0.1f;
        }
        var q = carried + 2.25f * Dt * head;
        if (Floor[i] != Floor[j] || gate >= 0f) {
          var crest = gate >= 0f ? Floor[j] + gate : Math.Max(Floor[i], Floor[j]);
          q = Weir.Limit(q, Floor[i] + Copy[i] - crest, _stored[i, k], Copy[i], Floor[j] + Copy[j] - crest, Dt);
        }
        return q;
      }

      private void Substep() {
        if (++_step % 2 == 1) {
          Array.Copy(Depth, Copy, N + 1);
        }
        var flows = new float[N + 1, 2];
        for (var i = 0; i < N; i++) {
          if (Depth[i] <= 0f) {
            continue;
          }
          for (var k = 0; k < 2; k++) {
            var j = k == 0 ? i - 1 : i + 1;
            if (j >= 0 && Floor[j] < Floor[i] + Depth[i]) {
              flows[i, k] = Math.Max(0f, Face(i, k, j));
            }
          }
          var share = Depth[i] / ((flows[i, 0] + flows[i, 1]) * Dt);
          if (share < 1f) {
            flows[i, 0] *= share;
            flows[i, 1] *= share;
          }
        }
        var next = (float[]) Depth.Clone();
        for (var i = 0; i < N; i++) {
          var fromLeft = i > 0 ? flows[i - 1, 1] : 0f;
          var fromRight = flows[i + 1, 0];
          _stored[i, 0] = Math.Max(0f, flows[i, 0] - fromLeft * 0.8f);
          _stored[i, 1] = Math.Max(0f, flows[i, 1] - fromRight * 0.8f);
          var evaporation = Depth[i] < 0.02f ? 0.001f : 0.0001f;
          next[i] = Math.Max(0f, Depth[i] + (fromLeft - flows[i, 0] + fromRight - flows[i, 1] - evaporation) * Dt);
        }
        next[0] += Dt * Source;
        Old = Depth;
        Depth = next;
        EdgeFlow = flows[Edge - 1, 1];
      }

      public River Run(int substeps = 48000) {
        for (var t = 0; t < substeps; t++) {
          Substep();
        }
        return this;
      }

      /// <summary>The lake's height above <paramref name="top"/> and its range over 200 more substeps.</summary>
      public (float Level, float Swing) Lake(float top) {
        float low = float.MaxValue, high = float.MinValue;
        for (var t = 0; t < 200; t++) {
          Substep();
          var level = Floor[Edge - 5] + Depth[Edge - 5] - top;
          low = Math.Min(low, level);
          high = Math.Max(high, level);
        }
        return (high, high - low);
      }
    }

    private static River Sill(float source) {
      var river = new River(source);
      river.Floor[Edge] = 2f;
      return river;
    }

    private static River Dam(float source, bool second = false) {
      var river = new River(source);
      river.Gate[Edge] = 0.65f;
      if (second) {
        river.Gate[80] = 0.65f;
      }
      return river;
    }

    private void Check(string name, River river, float top, float expected) {
      var (level, swing) = river.Lake(top);
      _output.WriteLine($"{name}: {level:0.000} m, swing {swing:0.0000}, flow {river.EdgeFlow:0.000}");
      Assert.InRange(level, expected - 0.03f, expected + 0.03f);
      Assert.InRange(swing, 0f, 0.005f);
    }

    [Theory]
    [InlineData(0.25f, 0.27f)]
    [InlineData(1f, 0.69f)]
    [InlineData(4f, 1.68f)]
    public void ALakeBehindASill(float q, float height) => Check("sill " + q, Sill(q).Run(), 2f, height);

    [Theory]
    [InlineData(0.25f, 0.27f)]
    [InlineData(1f, 0.68f)]
    [InlineData(4f, 1.63f)]
    public void ALakeBehindADam(float q, float height) => Check("dam " + q, Dam(q).Run(), 1.65f, height);

    [Fact]
    public void TheSameLevelAfterAFlood() {
      var river = Sill(4f).Run(12000);
      river.Source = 1f;
      Check("after a flood", river.Run(), 2f, 0.69f);
    }

    [Theory]
    [InlineData(1f, 0.73f)]
    [InlineData(4f, 1.85f)]
    public void ADamDrownedByAnEqualDam(float q, float height) =>
        Check("drowned " + q, Dam(q, second: true).Run(), 1.65f, height);
  }
}
