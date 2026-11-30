using System.Diagnostics;
using System.IO.Compression;
using BeaverBreeze.Core;
using BeaverBreeze.Core.Lbm;

/// <summary>LBM benchmark + comparison against the sweep, with PNG slices.</summary>
static class LbmLab {

  public static void Run(WindGrid grid, int skyZ, string outDir, LbmParams p) {
    Directory.CreateDirectory(outDir);
    var sweepParams = SweepParams.Default;
    Console.WriteLine($"Cores: {Environment.ProcessorCount}");
    Console.WriteLine($"LBM params: coarse {p.CoarseCellSize}, patch {p.PatchSize}+{p.PatchMargin}, refine>={p.RefineThreshold}, "
                      + $"max {p.MaxPatches}, U0 {p.FreeStreamSpeed}, tau {p.Tau}, Cs {p.Smagorinsky}, "
                      + $"passes coarse {p.CoarseWarmupPasses}+{p.CoarseAveragePasses} fine {p.FineWarmupPasses}+{p.FineAveragePasses}");

    var sw = Stopwatch.StartNew();
    var sweep = WindField.Compute(grid, skyZ, sweepParams);
    Console.WriteLine($"Sweep: {sw.ElapsedMilliseconds} ms");

    var before = GC.GetTotalMemory(true);
    var lbm = LbmWindSolver.Compute(grid, skyZ, sweepParams, p, out var report);
    Console.WriteLine($"LBM:   {report}");
    Console.WriteLine($"       peak managed memory ~{(GC.GetTotalMemory(false) - before) / 1e6:F0} MB after run "
                      + $"(process working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1e6:F0} MB)");
    PrintBlockScores(report);

    foreach (var (name, field) in new[] { ("sweep", sweep), ("lbm", lbm) }) {
      var gain = GainCalibrator.Solve(field, 1f);
      var samples = GainCalibrator.SampleSurface(field, GainCalibrator.ReferenceHeightBlocks);
      var spots = samples.Length / WindField.DirectionCount;
      var power = new List<float>();
      for (var s = 0; s < spots; s++) {
        var sum = 0f;
        for (var k = 0; k < WindField.DirectionCount; k++) {
          sum += GainCalibrator.Expected(samples[s * WindField.DirectionCount + k] * gain, 0.3f);
        }
        power.Add(sum / WindField.DirectionCount / GainCalibrator.Expected(1f, 0.3f));
      }
      power.Sort();
      float P(double q) => power[(int) (q * (power.Count - 1))];
      Console.WriteLine($"{name,-6} gain {gain:F2}  windmill power/vanilla: p10 {P(.1):F2}  p25 {P(.25):F2}  "
                        + $"median {P(.5):F2}  p75 {P(.75):F2}  p90 {P(.9):F2}  max {power[^1]:F2}");
    }

    foreach (var level in new[] { 8, 12, 17 }) {
      foreach (var k in new[] { 0, 4, 10 }) {
        var deg = k * 360 / WindField.DirectionCount;
        WritePng(Path.Combine(outDir, $"z{level:00}_dir{deg:000}_sweep.png"), grid, sweep, level, k, null);
        WritePng(Path.Combine(outDir, $"z{level:00}_dir{deg:000}_lbm.png"), grid, lbm, level, k, report);
      }
    }
    Console.WriteLine($"Images written to {Path.GetFullPath(outDir)}");
  }

  private static void PrintBlockScores(LbmWindSolver.Report report) {
    Console.WriteLine("Block complexity (refined blocks marked *), row y = max first:");
    for (var by = report.BlocksY - 1; by >= 0; by--) {
      Console.Write("  ");
      for (var bx = 0; bx < report.BlocksX; bx++) {
        var refined = report.Patches.Any(p => p.Bx == bx && p.By == by);
        Console.Write($"{report.BlockScores[bx, by],4}{(refined ? "*" : " ")}");
      }
      Console.WriteLine();
    }
  }

  /// <summary>Raw normalised wind (no gain): 0 dark blue, 1 teal, >= 1.6 yellow; solid grey; patch borders red.</summary>
  private static void WritePng(string path, WindGrid g, WindField field, int level, int k, LbmWindSolver.Report report) {
    const int scale = 3;
    int w = g.MapX * scale, h = g.MapY * scale;
    var rgb = new byte[w * h * 3];
    for (var py = 0; py < h; py++) {
      var y = g.MapY - 1 - py / scale;
      for (var px = 0; px < w; px++) {
        var x = px / scale;
        byte r, gr, b;
        if (level >= g.MapZ || g.IsSolid(x, y, level)) {
          r = gr = b = 70;
        } else {
          var v = field.Trilinear(field.Fields[k], x + 0.5f, y + 0.5f, level + 0.5f);
          (r, gr, b) = Ramp(v);
        }
        if (report != null) {
          var bs = 32;
          var onEdge = (x % bs == 0 && px % scale == 0) || (y % bs == 0 && py % scale == scale - 1);
          if (onEdge && report.Patches.Any(p => p.Bx == x / bs && p.By == y / bs)) {
            (r, gr, b) = ((byte) 230, (byte) 40, (byte) 40);
          }
        }
        var o = (py * w + px) * 3;
        rgb[o] = r;
        rgb[o + 1] = gr;
        rgb[o + 2] = b;
      }
    }
    Png.Write(path, w, h, rgb);
  }

  private static (byte, byte, byte) Ramp(float v) {
    (float r, float g, float b) calm = (0.05f, 0.10f, 0.45f), mid = (0f, 0.65f, 0.65f), strong = (1f, 0.9f, 0.1f);
    (float r, float g, float b) c;
    if (v < 1f) {
      var t = Math.Clamp(v, 0f, 1f);
      c = (calm.r + (mid.r - calm.r) * t, calm.g + (mid.g - calm.g) * t, calm.b + (mid.b - calm.b) * t);
    } else {
      var t = Math.Clamp((v - 1f) / 0.6f, 0f, 1f);
      c = (mid.r + (strong.r - mid.r) * t, mid.g + (strong.g - mid.g) * t, mid.b + (strong.b - mid.b) * t);
    }
    return ((byte) (c.r * 255), (byte) (c.g * 255), (byte) (c.b * 255));
  }

}

/// <summary>Minimal RGB PNG writer.</summary>
static class Png {

  public static void Write(string path, int width, int height, byte[] rgb) {
    using var fs = File.Create(path);
    fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    var header = new byte[13];
    BigEndian(header, 0, width);
    BigEndian(header, 4, height);
    header[8] = 8; // bit depth
    header[9] = 2; // RGB
    Chunk(fs, "IHDR", header);
    using var raw = new MemoryStream();
    using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true)) {
      for (var y = 0; y < height; y++) {
        z.WriteByte(0);
        z.Write(rgb, y * width * 3, width * 3);
      }
    }
    Chunk(fs, "IDAT", raw.ToArray());
    Chunk(fs, "IEND", Array.Empty<byte>());
  }

  private static void Chunk(Stream s, string type, byte[] data) {
    var len = new byte[4];
    BigEndian(len, 0, data.Length);
    s.Write(len);
    var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
    s.Write(typeBytes);
    s.Write(data);
    var crc = Crc(typeBytes, data);
    var crcBytes = new byte[4];
    BigEndian(crcBytes, 0, (int) crc);
    s.Write(crcBytes);
  }

  private static uint Crc(byte[] type, byte[] data) {
    var c = 0xFFFFFFFFu;
    foreach (var b in type.Concat(data)) {
      c ^= b;
      for (var k = 0; k < 8; k++) {
        c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
      }
    }
    return c ^ 0xFFFFFFFFu;
  }

  private static void BigEndian(byte[] buffer, int offset, int value) {
    buffer[offset] = (byte) (value >> 24);
    buffer[offset + 1] = (byte) (value >> 16);
    buffer[offset + 2] = (byte) (value >> 8);
    buffer[offset + 3] = (byte) value;
  }

}
