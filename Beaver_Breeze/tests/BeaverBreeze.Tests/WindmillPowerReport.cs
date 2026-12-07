using System.Text;
using System.Text.Json;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>
  /// Balancing report, not a check: real-sized windmills (3x3 rotors; small = its top level at z 4, large = its
  /// top two levels at z 4..5) read tile by tile, power by the linear (vanilla) or capped cube rule.
  ///   1. Rows in the natural wind: how much the windmills behind lose, per rotor resistance.
  ///   2. A fan blowing into windmills: what its air alone would give them (in game none: windmills near a blowing
  ///      fan read at most the weather's wind, FanService.NearBlowingFan), against its 200 hp.
  ///   3. Battery: a large windmill over 200 game days of weather, with and without gusts.
  /// Runs only with BREEZE_REPORT=1; BREEZE_REPORT_JSON=path also writes the data for the page.
  /// </summary>
  [Trait("Category", "Report")]
  public class WindmillPowerReport {

    private readonly ITestOutputHelper _out;

    public WindmillPowerReport(ITestOutputHelper output) => _out = output;

    private const int Nx = 64, Ny = 25, Nz = 10, MidY = 12;
    private const float FanSpeed = 2.5f, FanPower = 200f;  // as the fan's blueprint

    private sealed class Voxels : IVoxelSource {
      private readonly Func<int, int, int, bool> _solid;
      public Voxels(Func<int, int, int, bool> solid) => _solid = solid;
      public bool IsSolid(int x, int y, int z) => _solid(x, y, z);
    }

    private sealed record Mill(string Name, int Levels, float Max, float CutIn) {
      public int Top => 4 + Levels - 1;
      // Game defaults: full power at strength 1.0, up to 150% above it.
      public float Rated => 1f;
      public const float Cap = 1.5f;
    }

    private static readonly Mill Small = new("small", 1, 150f, 0.3f);
    private static readonly Mill Large = new("large", 2, 300f, 0.2f);

    /// <summary>Windmills at these centre x (all on the middle row); fan (optional) blowing +x, outlet face at fanFace.</summary>
    // Like the game's calibration: the weather's strength is what a lone small windmill reads in open, flat land.
    private static float _gain = 1f;

    private static (WindGrid g, AirFlowSimulation air) Run(Mill mill, int[] centres, float porosity, float wind,
                                                           int? fanFace, int fanY = MidY) {
      var fanX = fanFace - 1;
      var top = mill.Top;
      var g = new WindGrid(Nx, Ny, Nz, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new Voxels((x, y, z) => z == 0 || (fanX.HasValue && x == fanX && y == fanY
                                                                       && (z == top || z == top - 1))),
                                   CellRegion.All(g));
      var drag = (byte) Math.Round(porosity * 255f);
      foreach (var c in centres) {
        foreach (var i in RotorCells(g, mill, c)) {
          g.Drag[i] = drag;
        }
      }
      var bytes = new byte[g.CellCount];
      DirectionalSweep.Run(g, 1f, 0f, Nz, SweepParams.Default, bytes);
      var p = AirFlowParams.Default;
      p.ReferenceScale = wind / 0.5f * _gain;
      var air = new AirFlowSimulation(g, p);
      air.SetReference((x, y, z) => bytes[g.Index(x, y, z)] / 255f, 0f);
      air.ResetToReference();
      if (fanFace.HasValue) {
        air.SetPins(FanPins.Build(g, new[] { FanJet.Axis(fanFace.Value, fanY, top, 1, 0, 10, FanSpeed) }));
      }
      for (var i = 0; i < 900; i++) {
        air.Step();
      }
      return (g, air);
    }

    private static IEnumerable<int> RotorCells(WindGrid g, Mill mill, int cx) {
      for (var z = mill.Top - mill.Levels + 1; z <= mill.Top; z++) {
        for (var y = MidY - 1; y <= MidY + 1; y++) {
          for (var x = cx - 1; x <= cx + 1; x++) {
            yield return g.Index(x, y, z);
          }
        }
      }
    }

    private static float CellSpeed(AirFlowSimulation a, int i) {
      var g = a.Grid;
      var rest = i % (g.Nx * g.Ny);
      a.Velocity(rest % g.Nx, rest / g.Nx, i / (g.Nx * g.Ny), out var vx, out var vy, out _);
      return MathF.Sqrt(vx * vx + vy * vy);
    }

    /// <summary>Power of each windmill (hp) and its mean rotor strength.</summary>
    private static (float[] power, float[] strength) Powers(WindGrid g, AirFlowSimulation air, Mill mill, int[] centres,
                                                            RotorDrag.SelfCurve self, bool cube) {
      var power = new float[centres.Length];
      var strength = new float[centres.Length];
      var tiles = new List<float>();
      for (var k = 0; k < centres.Length; k++) {
        tiles.Clear();
        foreach (var i in RotorCells(g, mill, centres[k])) {
          var raw = CellSpeed(air, i);
          tiles.Add(raw / self.LiveForReading(raw) * 0.5f);
        }
        strength[k] = tiles.Average();
        power[k] = mill.Max * WindmillPower.Fraction(tiles, tiles.Count, mill.CutIn, mill.Rated, cube, Mill.Cap);
      }
      return (power, strength);
    }

    private readonly Dictionary<string, object> _json = new();
    private static readonly Dictionary<(float, int), RotorDrag.SelfCurve> SelfCache = new();

    private static RotorDrag.SelfCurve Self(float resistance, Mill mill) {
      if (!SelfCache.TryGetValue((resistance, mill.Levels), out var f)) {
        SelfCache[(resistance, mill.Levels)] = f =
            RotorDrag.MeasureCurve(resistance, SweepParams.Default, AirFlowParams.Default, 3, mill.Levels, out _);
      }
      return f;
    }

    [Fact]
    public void Report() {
      if (Environment.GetEnvironmentVariable("BREEZE_REPORT") != "1") {
        return;
      }
      _gain = 1f;
      {
        var (g, air) = Run(Small, new[] { 12 }, 0f, 0.5f, null);
        _gain = 0.5f / Powers(g, air, Small, new[] { 12 }, RotorDrag.SelfCurve.None, false).strength[0];
        _out.WriteLine($"Gain {_gain:F3}: a lone small windmill reads the weather's strength");
      }
      foreach (var mill in new[] { Small, Large }) {
        _out.WriteLine($"{mill.Name}: {mill.Max} hp, minimum {mill.CutIn}, cube rule rated at {mill.Rated:F3} "
                       + $"({mill.Rated * 10:F1} m/s); weather average linear {mill.Max * WindmillPower.WeatherAverage(mill.CutIn, 1f, false):F0} hp, "
                       + $"cube {mill.Max * WindmillPower.WeatherAverage(mill.CutIn, mill.Rated, true, cap: Mill.Cap):F0} hp");
      }
      Rows();
      Fans();
      var path = Environment.GetEnvironmentVariable("BREEZE_REPORT_JSON");
      if (!string.IsNullOrEmpty(path)) {
        File.WriteAllText(path, JsonSerializer.Serialize(_json));
      }
    }

    // ---- 1. Rows in the natural wind ------------------------------------------------------------------------

    private void Rows() {
      var rows = new List<object>();
      foreach (var wind in new[] { 0.5f, 1f }) {
        _out.WriteLine("");
        _out.WriteLine($"==== Rows of 4 along the wind (game {wind}): power of each windmill as % of the lone windmill's");
        foreach (var mill in new[] { Small, Large }) {
          foreach (var resistance in new[] { 0f, 0.02f, 0.10f }) {
            var self = Self(resistance, mill);
            var (lg, lair) = Run(mill, new[] { 12 }, resistance, wind, null);
            var loneL = Powers(lg, lair, mill, new[] { 12 }, self, false).power[0];
            var loneC = Powers(lg, lair, mill, new[] { 12 }, self, true).power[0];
            foreach (var spacing in new[] { 3, 5, 8 }) {
              var centres = Enumerable.Range(0, 4).Select(k => 12 + k * spacing).ToArray();
              var (g, air) = Run(mill, centres, resistance, wind, null);
              var lin = Powers(g, air, mill, centres, self, false);
              var cub = Powers(g, air, mill, centres, self, true);
              _out.WriteLine($"{mill.Name,-5} resistance {resistance,3:P0} self {self.LiveAt(0.75f):F3} spacing {spacing}: "
                             + $"lone {loneL:F0}/{loneC:F0} hp; linear "
                             + string.Join(" ", lin.power.Select(p => $"{p / loneL,4:P0}"))
                             + "  cube " + string.Join(" ", cub.power.Select(p => $"{p / loneC,4:P0}"))
                             + "  strengths " + string.Join(" ", cub.strength.Select(v => $"{v:F2}")));
              rows.Add(new { wind, mill = mill.Name, resistance, spacing, loneLinear = loneL, loneCube = loneC,
                             linear = lin.power, cube = cub.power, strength = lin.strength });
            }
          }
        }
      }
      _json["rows"] = rows;
    }

    // ---- 2. Fans into windmills (calm) ----------------------------------------------------------------------

    private void Fans() {
      const float resistance = 0.10f;
      var cases = new (string name, int[] centres, int fanFace)[] {
          ("1 windmill touching the fan", new[] { 22 }, 21),
          ("1 windmill, 2 tiles gap", new[] { 24 }, 21),
          ("1 windmill, 5 tiles gap", new[] { 27 }, 21),
          ("row of 3, touching", new[] { 22, 25, 28 }, 21),
          ("behind + 2 in front", new[] { 18, 22, 25 }, 21),
      };
      var list = new List<object>();
      foreach (var (weather, wind) in new[] { ("calm", 0f), ("light", 0.25f), ("average", 0.5f) }) {
        _out.WriteLine("");
        _out.WriteLine($"==== Fan ({FanSpeed}x average wind, {FanPower} hp) into windmills at rotor height, {weather} weather, resistance {resistance:P0}");
        foreach (var mill in new[] { Small, Large }) {
          var self = Self(resistance, mill);
          foreach (var (name, centres, fanFace) in cases) {
            var (g, air) = Run(mill, centres, resistance, wind, fanFace);
            var (wg, wair) = Run(mill, centres, resistance, wind, null);
            var lin = Powers(g, air, mill, centres, self, false);
            var cub = Powers(g, air, mill, centres, self, true);
            var windLin = Powers(wg, wair, mill, centres, self, false).power.Sum();
            var windCub = Powers(wg, wair, mill, centres, self, true).power.Sum();
            float gainL = lin.power.Sum() - windLin, gainC = cub.power.Sum() - windCub;
            _out.WriteLine($"{mill.Name,-5} {name,-28} strength " + string.Join(" ", lin.strength.Select(s => $"{s:F2}"))
                           + $" | fan adds: linear {gainL,4:F0} hp, cube {gainC,4:F0} hp");
            var fanY = MidY;
            list.Add(new {
                weather, mill = mill.Name, name, centres = centres.Select(c => c - fanFace).ToArray(),
                strength = lin.strength, linear = lin.power, cube = cub.power, windLinear = windLin, windCube = windCub,
                gainLinear = gainL, gainCube = gainC, field = Field(air, mill.Top, fanFace, fanY),
            });
          }
        }
      }
      _json["fans"] = list;
    }

    /// <summary>Horizontal air at the rotor's top level around the fan: rows of (vx, vy) as game strength.</summary>
    private static object Field(AirFlowSimulation a, int z, int fanFace, int fanY) {
      int x0 = fanFace - 6, x1 = fanFace + 17, y0 = fanY - 6, y1 = fanY + 6;
      var rows = new List<float[]>();
      for (var y = y0; y <= y1; y++) {
        var row = new List<float>();
        for (var x = x0; x <= x1; x++) {
          a.Velocity(x, y, z, out var vx, out var vy, out _);
          row.Add(MathF.Round(vx * 0.5f, 3));
          row.Add(MathF.Round(vy * 0.5f, 3));
        }
        rows.Add(row.ToArray());
      }
      return new { x0 = x0 - fanFace, y0 = y0 - fanY, rows };
    }

    // ---- 2b. Steam engine exhaust into windmills ----------------------------------------------------------------

    /// <summary>A running steam engine (3x3x3, 400 hp) blowing its exhaust out of its back into windmills.</summary>
    [Fact]
    public void EngineReport() {
      if (Environment.GetEnvironmentVariable("BREEZE_REPORT") != "1") {
        return;
      }
      _gain = 1f;
      {
        var (g0, a0) = Run(Small, new[] { 12 }, 0f, 0.5f, null);
        _gain = 0.5f / Powers(g0, a0, Small, new[] { 12 }, RotorDrag.SelfCurve.None, false).strength[0];
      }
      const float resistance = 0.10f;
      const int engineX = 10, outlet = engineX + 3;
      var centres = new[] { outlet + 1, outlet + 4, outlet + 7 };
      _out.WriteLine("Steam engine exhaust (3 wide, top level + above the roof) into a row of 3 touching windmills; hp added");
      foreach (var mill in new[] { Small, Large }) {
        var self = Self(resistance, mill);
        foreach (var (weather, wind) in new[] { ("calm", 0f), ("light", 0.25f), ("average", 0.5f) }) {
          var (wg, wair) = RunEngine(mill, centres, resistance, wind, 0f);
          var baseL = Powers(wg, wair, mill, centres, self, false).power;
          var baseC = Powers(wg, wair, mill, centres, self, true).power;
          var sb = new StringBuilder($"{mill.Name,-5} {weather,-7}");
          foreach (var speed in new[] { 0.5f, 0.75f, 1f }) {
            var (g, air) = RunEngine(mill, centres, resistance, wind, speed);
            var lin = Powers(g, air, mill, centres, self, false);
            var cub = Powers(g, air, mill, centres, self, true);
            sb.Append($" | speed {speed:F2}: first {cub.power[0] - baseC[0],4:F0}, row {cub.power.Sum() - baseC.Sum(),4:F0} "
                      + $"(linear {lin.power.Sum() - baseL.Sum(),4:F0})");
          }
          _out.WriteLine(sb.ToString());
        }
      }
    }

    private static (WindGrid g, AirFlowSimulation air) RunEngine(Mill mill, int[] centres, float porosity, float wind,
                                                                 float speed) {
      const int engineX = 10;
      var g = new WindGrid(Nx, Ny, Nz, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new Voxels((x, y, z) => z == 0 || (x >= engineX && x <= engineX + 2
                                                                        && y >= MidY - 1 && y <= MidY + 1 && z <= 3)),
                                   CellRegion.All(g));
      var drag = (byte) Math.Round(porosity * 255f);
      foreach (var c in centres) {
        foreach (var i in RotorCells(g, mill, c)) {
          g.Drag[i] = drag;
        }
      }
      var bytes = new byte[g.CellCount];
      DirectionalSweep.Run(g, 1f, 0f, Nz, SweepParams.Default, bytes);
      var p = AirFlowParams.Default;
      p.ReferenceScale = wind / 0.5f * _gain;
      var air = new AirFlowSimulation(g, p);
      air.SetReference((x, y, z) => bytes[g.Index(x, y, z)] / 255f, 0f);
      air.ResetToReference();
      if (speed > 0f) {
        // As FanService.WithTailwind: never slower than the wind alone through the outlet.
        var tail = bytes[g.Index(engineX + 3, MidY, 4)] / 255f * p.ReferenceScale;
        air.SetPins(FanPins.Build(g, new[] {
            new FanJet { Ox = engineX + 3, Oy = MidY + 0.5f, Cz = 4, Levels = 2, Dx = 1, Dy = 0, Width = 3, Length = 6,
                         Speed = Math.Max(speed, tail), NormalX = 1, NormalY = 0, Depth = 3 },
        }));
      }
      for (var i = 0; i < 900; i++) {
        air.Step();
      }
      return (g, air);
    }

    // ---- 3. Battery over 400 game days (fast: no air flow) ----------------------------------------------------

    /// <summary>Wind and power over time; BREEZE_REPORT_JSON gets ".battery.json" appended for its data.</summary>
    [Fact]
    public void BatteryReport() {
      if (Environment.GetEnvironmentVariable("BREEZE_REPORT") != "1") {
        return;
      }
      Battery();
      var path = Environment.GetEnvironmentVariable("BREEZE_REPORT_JSON");
      if (!string.IsNullOrEmpty(path)) {
        File.WriteAllText(path + ".battery.json", JsonSerializer.Serialize(_json));
      }
    }

    private void Battery() {
      const int days = 400;
      const float step = 0.1f;  // hours
      var rng = new Random(12345);
      var allWeather = new List<(double start, float strength, float hours)>();
      for (double t = 0; t < days * 24; ) {
        var hours = 5f + (float) rng.NextDouble() * 7f;
        allWeather.Add((t, (float) rng.NextDouble(), hours));
        t += hours;
      }
      // The same rolls with each weather lasting half as long ("Weather lasts" 50%).
      var halfWeather = new List<(double start, float strength, float hours)>();
      for (double t = 0, k = 0; t < days * 24; k++) {
        var (_, strength, hours) = allWeather[(int) k % allWeather.Count];
        halfWeather.Add((t, strength, hours * 0.5f));
        t += hours * 0.5f;
      }
      var mill = Large;
      _out.WriteLine("");
      _out.WriteLine($"==== Battery: one large windmill over {days} game days (weather every 5-12 h, uniform strength)");
      _out.WriteLine("Load = half the windmill's average power. Storage = hp-hours the battery must hold so the load never stops.");
      var list = new List<object>();
      foreach (var (label, cube, gusts, transition, half) in new[] {
                   ("vanilla (linear, jumps)", false, 0f, 0f, false), ("cube, jumps", true, 0f, 0f, false),
                   ("cube, transitions + gusts 30%", true, 0.3f, 1f, false),
                   ("cube, weather 50%, transitions + gusts 30%", true, 0.3f, 1f, true),
                   ("linear, weather 50%, transitions + gusts 30%", false, 0.3f, 1f, true),
               }) {
        var series = new List<float>();
        var winds = new List<float>();
        var w = 0;
        var weather = half ? halfWeather : allWeather;
        for (double t = 0; t < days * 24; t += step) {
          while (w + 1 < weather.Count && weather[w + 1].start <= t) {
            w++;
          }
          var target = weather[w].strength;
          var previous = w > 0 ? weather[w - 1].strength : target;
          var mix = WindGusts.Transition(t - weather[w].start, transition);
          var s = previous + (target - previous) * mix;
          s = WindGusts.Strength(s, t, gusts, 99);
          winds.Add(s);
          series.Add(mill.Max * WindmillPower.Uniform(s, mill.CutIn, mill.Rated, cube, Mill.Cap));
        }
        var mean = series.Average();
        var load = vanillaMean(mill) * 0.5f;
        float deficit = 0f, worst = 0f, stillRun = 0f, longestStill = 0f;
        foreach (var p in series) {
          deficit = Math.Max(0f, deficit + (load - p) * step);
          worst = Math.Max(worst, deficit);
          stillRun = p < load ? stillRun + step : 0f;
          longestStill = Math.Max(longestStill, stillRun);
        }
        var off = series.Count(p => p <= 0f) / (float) series.Count;
        var full = series.Count(p => p >= mill.Max - 0.5f) / (float) series.Count;
        _out.WriteLine($"{label,-32} average {mean,4:F0} hp, off {off,4:P0}, full {full,4:P0}, "
                       + $"longest spell below the load {longestStill,5:F1} h, storage needed {worst,6:F0} hp-h");
        list.Add(new { label, mean, off, full, longestStill, storage = worst, load,
                       sample = series.Take((int) (10 * 24 / step)).Where((_, i) => i % 5 == 0).Select(p => MathF.Round(p)).ToArray(),
                       wind = winds.Take((int) (4 * 24 / step)).Select(v => MathF.Round(v, 3)).ToArray(), step });
      }
      _json["battery"] = list;
    }

    private static float vanillaMean(Mill mill) => mill.Max * WindmillPower.WeatherAverage(mill.CutIn, 1f, false);
  }
}
