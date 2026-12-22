using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TimberProfiler.Core {
#pragma warning disable CS0649
  internal sealed class ComparedRun {
    public string[] EnabledMods = Array.Empty<string>();
    public bool Deep;
    public string CaptureMode;
    public int Day, Beavers, Bots, Frames;
    public double Speed, ActiveSeconds, AverageMs, P50Ms, P95Ms, P99Ms, TicksPerSecond;
  }
#pragma warning restore CS0649

  internal static class ReportComparison {
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static ComparedRun Parse(string report) {
      if (string.IsNullOrWhiteSpace(report) || !report.Contains("TIMBER PROFILER"))
        throw new FormatException("Not a Timber Profiler text report.");
      var lines = report.Replace("\r\n", "\n").Split('\n');
      var modsStart = Array.FindIndex(lines, line => line.Trim() == "Enabled mods:");
      if (modsStart < 0) throw new FormatException("Enabled mod list is missing.");
      var mods = lines.Skip(modsStart + 1).TakeWhile(line => line.StartsWith("    "))
          .Select(line => line.Trim()).ToArray();
      return new ComparedRun {
        EnabledMods = mods,
        Deep = lines.Any(line => line.StartsWith("DEEP RECORDING:", StringComparison.Ordinal)),
        CaptureMode = lines.FirstOrDefault(line => line.StartsWith("Capture mode: ", StringComparison.Ordinal))
            ?.Substring("Capture mode: ".Length),
        ActiveSeconds = Number(lines, @"Recorded duration: ([0-9.]+) s"),
        Day = (int)Number(lines, @"Day ([0-9]+); speed"),
        Speed = Number(lines, @"Day [0-9]+; speed ([0-9.]+)x"),
        Beavers = (int)Number(lines, @"; ([0-9]+) beavers;"),
        Bots = (int)Number(lines, @"beavers; ([0-9]+) bots"),
        Frames = (int)Number(lines, @"Frames: ([0-9]+); average"),
        AverageMs = Number(lines, @"Frames: [0-9]+; average ([0-9.]+) ms"),
        P50Ms = Number(lines, @"p50 ([0-9.]+) ms"),
        P95Ms = Number(lines, @"p95 ([0-9.]+) ms"),
        P99Ms = Number(lines, @"p99 ([0-9.]+) ms"),
        TicksPerSecond = Number(lines, @"Actual (?:singleton visits|ticks)/s: ([0-9.]+)")
      };
    }

    public static string Compare(ComparedRun withMod, ComparedRun withoutMod, string modName) {
      if (string.IsNullOrWhiteSpace(modName)) throw new ArgumentException("Mod name is required.");
      if (!HasMod(withMod, modName)) throw new ArgumentException("The first report does not include " + modName + ".");
      if (HasMod(withoutMod, modName)) throw new ArgumentException("The second report still includes " + modName + ".");
      if (withMod.Deep || withoutMod.Deep)
        throw new ArgumentException("Deep recordings inflate frame times. Use two ordinary recordings for comparison.");
      var b = new StringBuilder();
      b.AppendLine("TIMBER PROFILER — SEPARATE-RUN COMPARISON");
      b.AppendLine("Target mod: " + modName);
      b.AppendLine("First report: with mod; second report: without mod.");
      b.AppendLine("Conditions: with day " + withMod.Day + ", " + withMod.Beavers + " beavers, "
          + withMod.Bots + " bots, selected speed " + N(withMod.Speed, "F1") + "x, "
          + N(withMod.ActiveSeconds, "F1") + " s; without day " + withoutMod.Day + ", "
          + withoutMod.Beavers + " beavers, " + withoutMod.Bots + " bots, selected speed "
          + N(withoutMod.Speed, "F1") + "x, " + N(withoutMod.ActiveSeconds, "F1") + " s.");
      if (Math.Abs(withMod.Speed - withoutMod.Speed) > 0.01)
        b.AppendLine("WARNING: Selected game speeds differ; this comparison is not controlled.");
      if (withMod.CaptureMode != null && withoutMod.CaptureMode != null
          && !withMod.CaptureMode.Equals(withoutMod.CaptureMode, StringComparison.OrdinalIgnoreCase))
        b.AppendLine("WARNING: Capture modes differ; instrumentation overhead and coverage may differ.");
      if (withMod.Day != withoutMod.Day || withMod.Beavers != withoutMod.Beavers
          || withMod.Bots != withoutMod.Bots)
        b.AppendLine("WARNING: Colony snapshots differ; load the same save for a stronger comparison.");
      var withOthers = withMod.EnabledMods.Where(mod => !Matches(mod, modName)).ToArray();
      if (!withOthers.SequenceEqual(withoutMod.EnabledMods, StringComparer.OrdinalIgnoreCase))
        b.AppendLine("WARNING: Other enabled mods or versions differ.");
      b.AppendLine("Metric                      With mod       Without mod    Difference");
      Row(b, "Average frame", withMod.AverageMs, withoutMod.AverageMs, "ms", higherIsWorse: true);
      Row(b, "p50 frame", withMod.P50Ms, withoutMod.P50Ms, "ms", higherIsWorse: true);
      Row(b, "p95 frame", withMod.P95Ms, withoutMod.P95Ms, "ms", higherIsWorse: true);
      Row(b, "p99 frame", withMod.P99Ms, withoutMod.P99Ms, "ms", higherIsWorse: true);
      Row(b, "Singleton visits/s", withMod.TicksPerSecond, withoutMod.TicksPerSecond,
          "visits/s", higherIsWorse: false);
      b.AppendLine("Difference = with mod minus without mod. Positive frame-time differences mean slower frames.");
      b.AppendLine("Separate runs can differ because of simulation state, camera view, screenshots, or background work.");
      b.AppendLine("Measured method totals are partial and are not used as the mod's full cost.");
      return b.ToString();
    }

    private static bool HasMod(ComparedRun run, string name) =>
        run.EnabledMods.Any(mod => Matches(mod, name));

    private static bool Matches(string entry, string name) =>
        entry.Equals(name, StringComparison.OrdinalIgnoreCase)
        || entry.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase);

    private static double Number(string[] lines, string pattern) {
      foreach (var line in lines) {
        var match = Regex.Match(line, pattern, RegexOptions.CultureInvariant);
        if (match.Success) return double.Parse(match.Groups[1].Value, Invariant);
      }
      throw new FormatException("Missing report field: " + pattern);
    }

    private static void Row(StringBuilder b, string label, double withMod, double withoutMod,
        string unit, bool higherIsWorse) {
      var delta = withMod - withoutMod;
      var percent = withoutMod == 0 ? "n/a" : N(delta * 100.0 / withoutMod, "F1") + "%";
      b.AppendLine(label.PadRight(27) + (N(withMod) + " " + unit).PadLeft(15)
          + (N(withoutMod) + " " + unit).PadLeft(18)
          + (N(delta, "+0.000;-0.000;0.000") + " " + unit + " (" + percent + ")").PadLeft(20)
          + (delta == 0 ? "" : higherIsWorse == (delta > 0) ? " slower" : " faster"));
    }

    private static string N(double value, string format = "F3") => value.ToString(format, Invariant);
  }
}
