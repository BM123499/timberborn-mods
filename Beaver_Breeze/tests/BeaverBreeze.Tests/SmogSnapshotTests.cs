using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>The smog saved with a game: round trip, precision, size, and a different grid restoring nothing.</summary>
  public class SmogSnapshotTests {

    private readonly ITestOutputHelper _out;

    public SmogSnapshotTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void RoundTrip_KeepsFaintAndThickSmog() {
      var grid = new WindGrid(256, 256, 22, 1, 1, 0);
      var c = new float[grid.CellCount];
      var random = new Random(1);
      // A plume: thick near a source, fading out; most of the map clean.
      for (var z = 0; z < 8; z++) {
        for (var y = 100; y < 140; y++) {
          for (var x = 50; x < 200; x++) {
            c[grid.Index(x, y, z)] = (float) (Math.Exp(-(x - 50) / 30.0) * random.NextDouble());
          }
        }
      }
      var text = SmogSnapshot.Encode(grid, c);
      _out.WriteLine($"{grid.CellCount} cells -> {text.Length / 1024} KB of save text");
      var back = new float[grid.CellCount];
      Assert.True(SmogSnapshot.TryDecode(text, grid, back, out var problem), problem);
      for (var i = 0; i < c.Length; i++) {
        var tolerance = Math.Max(2e-5f, 0.01f * MathF.Sqrt(c[i]));  // half a step on the square-root scale
        Assert.InRange(back[i], c[i] - tolerance, c[i] + tolerance);
      }
      Assert.True(text.Length < grid.CellCount / 4, "clean air packs small");
    }

    [Fact]
    public void Quantisation_IsMonotonicAndExactAtTheEnds() {
      Assert.Equal(0f, SmogSnapshot.FromByte(SmogSnapshot.ToByte(0f)));
      Assert.Equal(0f, SmogSnapshot.FromByte(SmogSnapshot.ToByte(-0.3f)));
      Assert.Equal(1f, SmogSnapshot.FromByte(SmogSnapshot.ToByte(1f)));
      Assert.Equal(1f, SmogSnapshot.FromByte(SmogSnapshot.ToByte(2f)));
      for (var b = 1; b < 256; b++) {
        Assert.True(SmogSnapshot.FromByte((byte) b) > SmogSnapshot.FromByte((byte) (b - 1)));
        Assert.Equal((byte) b, SmogSnapshot.ToByte(SmogSnapshot.FromByte((byte) b)));
      }
    }

    [Fact]
    public void OtherGrid_OrBrokenText_RestoresNothing() {
      var grid = new WindGrid(32, 32, 8, 1, 1, 0);
      var c = new float[grid.CellCount];
      c[5] = 0.5f;
      var text = SmogSnapshot.Encode(grid, c);

      var other = new WindGrid(32, 32, 8, 2, 1, 0);
      var target = new float[other.CellCount];
      Assert.False(SmogSnapshot.TryDecode(text, other, target, out var problem));
      _out.WriteLine(problem);
      Assert.All(target, v => Assert.Equal(0f, v));

      var same = new float[grid.CellCount];
      Assert.False(SmogSnapshot.TryDecode("not base64!", grid, same, out _));
      Assert.False(SmogSnapshot.TryDecode(Convert.ToBase64String(new byte[] { 1, 2, 3 }), grid, same, out _));
      Assert.All(same, v => Assert.Equal(0f, v));
    }
  }
}
