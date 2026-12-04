using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>Windmill rotors as porous cells: a wake behind, and the self factor that keeps a lone windmill's power.</summary>
  public class RotorDragTests {

    private readonly ITestOutputHelper _out;

    public RotorDragTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void NoDrag_ChangesNothing() {
      var m = RotorDrag.Measure(0f, SweepParams.Default, AirFlowParams.Default);
      Assert.Equal(1f, m.Self.Sweep);
      Assert.Equal(1f, m.Self.Live);
      Assert.All(m.Wake, w => Assert.Equal(1f, w));
    }

    [Theory]
    [InlineData(0.10f)]
    [InlineData(0.15f)]
    [InlineData(0.25f)]
    [InlineData(0.50f)]
    public void Drag_SlowsTheWakeAndIsMeasuredInTheRotorCell(float porosity) {
      var m = RotorDrag.Measure(porosity, SweepParams.Default, AirFlowParams.Default);
      _out.WriteLine($"porosity {porosity:F2}: self sweep {m.Self.Sweep:F3}, live {m.Self.Live:F3}; wake "
                     + string.Join(" ", m.Wake.Select(w => w.ToString("F3"))));
      Assert.InRange(m.Self.Sweep, 1f - porosity - 0.01f, 1f - porosity + 0.01f);
      Assert.True(m.Self.Live < 1f, "the rotor cell itself is slowed");
      Assert.True(m.Wake[0] < 0.99f, "slower just behind the rotor");
      Assert.True(m.Wake[5] > m.Wake[0], "the wake recovers");
    }

    [Fact]
    public void Drag_GrowsWithPorosity() {
      var light = RotorDrag.Measure(0.15f, SweepParams.Default, AirFlowParams.Default);
      var strong = RotorDrag.Measure(0.4f, SweepParams.Default, AirFlowParams.Default);
      Assert.True(strong.Wake[1] < light.Wake[1]);
      Assert.True(strong.Self.Live < light.Self.Live);
    }

  }
}
