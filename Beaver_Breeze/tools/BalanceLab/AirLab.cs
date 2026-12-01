using System.Diagnostics;
using System.IO.Compression;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;

/// <summary>Water-like air-flow model on a real map: settle cost, live behaviour, balance vs sweep, PNG slices.</summary>
static class AirLab {

  private const float ValueScale = 2f;

  public static void Run(WindGrid grid, int skyZ, string outDir, AirFlowParams p) {
    Directory.CreateDirectory(outDir);
    Console.WriteLine($"Cores {Environment.ProcessorCount}; air params: alpha {p.PressureToFlow}, beta {p.FlowToPressure}, "
                      + $"relax {p.Relaxation}, tol {p.SettleTolerance}, max {p.MaxSettleSteps}");
    var sw = Stopwatch.StartNew();
    var sweep = WindField.Compute(grid, skyZ, SweepParams.Default);
    Console.WriteLine($"Sweep 16 dirs: {sw.ElapsedMilliseconds} ms");

    // --- Settle every direction from scratch (offline precompute / first warm-up) ---
    var sim = new AirFlowSimulation(grid, p);
    var fields = new byte[WindField.DirectionCount][];
    var totalSteps = 0;
    sw.Restart();
    for (var k = 0; k < WindField.DirectionCount; k++) {
      var angle = WindField.BinAngleOf(k);
      sim.SetReference(sweep, angle);
      sim.ResetToReference();
      var steps = sim.Settle();
      totalSteps += steps;
      fields[k] = sim.SpeedsToBytes(ValueScale);
      Console.WriteLine($"  dir {k * 22.5,5:F1}: {steps,5} steps, residual {sim.LastResidual:E1}");
    }
    var settleMs = sw.Elapsed.TotalMilliseconds;
    Console.WriteLine($"Air 16 dirs from scratch: {settleMs / 1000:F1} s, {totalSteps} steps "
                      + $"({settleMs / totalSteps:F1} ms/step)");
    var air = WindField.FromFields(grid, skyZ, SweepParams.Default, fields, ValueScale, settleMs);

    // --- Live behaviour: wind turns 90 degrees from a settled state ---
    sim.SetReference(sweep, 0f);
    sim.ResetToReference();
    sim.Settle();
    sim.SetReference(sweep, MathF.PI / 2);
    var turnSteps = sim.Settle();
    Console.WriteLine($"Live: wind turns 90 deg -> re-settles in {turnSteps} steps (no reset)");

    // --- Live behaviour: a 6x6x6 block appears in the middle of the map ---
    var block = (x: grid.MapX / 2, y: grid.MapY / 2, z: 8);
    for (var z = block.z; z < block.z + 6; z++) {
      for (var y = block.y; y < block.y + 6; y++) {
        for (var x = block.x; x < block.x + 6; x++) {
          grid.Solidity[grid.Index(x, y, z)] = 255;
        }
      }
    }
    sim.RefreshSolidity();
    var buildSteps = sim.Settle();
    Console.WriteLine($"Live: a 6x6x6 building appears -> re-settles in {buildSteps} steps");
    for (var z = block.z; z < block.z + 6; z++) {
      for (var y = block.y; y < block.y + 6; y++) {
        for (var x = block.x; x < block.x + 6; x++) {
          grid.Solidity[grid.Index(x, y, z)] = 0;
        }
      }
    }

    // --- Balance: both models calibrated to vanilla parity ---
    foreach (var (name, field) in new[] { ("sweep", sweep), ("air", air) }) {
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
        WritePng(Path.Combine(outDir, $"z{level:00}_dir{deg:000}_sweep.png"), grid, sweep, level, k);
        WritePng(Path.Combine(outDir, $"z{level:00}_dir{deg:000}_air.png"), grid, air, level, k);
      }
    }
    Console.WriteLine($"Images written to {Path.GetFullPath(outDir)}");
  }

  /// <summary>Raw normalised wind (no gain): 0 dark blue, 1 teal, >= 1.6 yellow; solid grey.</summary>
  private static void WritePng(string path, WindGrid g, WindField field, int level, int k) {
    const int scale = 3;
    int w = g.MapX * scale, h = g.MapY * scale;
    var rgb = new byte[w * h * 3];
    for (var py = 0; py < h; py++) {
      var y = g.MapY - 1 - py / scale;
      for (var px = 0; px < w; px++) {
        var x = px / scale;
        var c = level >= g.MapZ || g.IsSolid(x, y, level)
            ? ((byte) 70, (byte) 70, (byte) 70)
            : Ramp(field.Trilinear(field.Fields[k], x + 0.5f, y + 0.5f, level + 0.5f));
        var o = (py * w + px) * 3;
        (rgb[o], rgb[o + 1], rgb[o + 2]) = c;
      }
    }
    Png.Write(path, w, h, rgb);
  }

  private static (byte, byte, byte) Ramp(float v) {
    (float r, float g, float b) calm = (0.05f, 0.10f, 0.45f), mid = (0f, 0.65f, 0.65f), strong = (1f, 0.9f, 0.1f);
    var (from, to, t) = v < 1f ? (calm, mid, Math.Clamp(v, 0f, 1f)) : (mid, strong, Math.Clamp((v - 1f) / 0.6f, 0f, 1f));
    return ((byte) ((from.r + (to.r - from.r) * t) * 255), (byte) ((from.g + (to.g - from.g) * t) * 255),
            (byte) ((from.b + (to.b - from.b) * t) * 255));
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
    header[8] = 8;
    header[9] = 2;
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
    var crc = 0xFFFFFFFFu;
    foreach (var b in typeBytes.Concat(data)) {
      crc ^= b;
      for (var k = 0; k < 8; k++) {
        crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
      }
    }
    var crcBytes = new byte[4];
    BigEndian(crcBytes, 0, (int) (crc ^ 0xFFFFFFFFu));
    s.Write(crcBytes);
  }

  private static void BigEndian(byte[] buffer, int offset, int value) {
    buffer[offset] = (byte) (value >> 24);
    buffer[offset + 1] = (byte) (value >> 16);
    buffer[offset + 2] = (byte) (value >> 8);
    buffer[offset + 3] = (byte) value;
  }

}
