using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class ReportComparisonTests {
  private static string Sample(string mods, string frameMs, string ticks) =>
      "TIMBER PROFILER\n" +
      "Recorded duration: 120.0 s (unfocused pauses excluded)\n" +
      "CONTEXT\n" +
      "  Day 12; speed 7.0x; 100 beavers; 4 bots\n" +
      "  Enabled mods:\n" + mods +
      "FRAME AND TICK TOTALS\n" +
      "  Frames: 4000; average " + frameMs + " ms\n" +
      "  Actual ticks/s: " + ticks + "\n" +
      "FRAME DISTRIBUTION\n" +
      "  p50 20.000 ms | p95 40.000 ms | p99 70.000 ms\n";

  [Fact]
  public void ComparesSeparateReportsAndFlagsPartialAttribution() {
    var withMod = ReportComparison.Parse(Sample(
        "    Harmony 2.4\n    Beaver Breeze 1.1\n", "30.000", "7.50"));
    var without = ReportComparison.Parse(Sample("    Harmony 2.4\n", "25.000", "8.00"));
    var result = ReportComparison.Compare(withMod, without, "Beaver Breeze");
    Assert.Contains("Average frame", result);
    Assert.Contains("+5.000 ms (20.0%)", result);
    Assert.Contains("Singleton visits/s", result);
    Assert.Contains("Measured method totals are partial", result);
    Assert.DoesNotContain("WARNING:", result);
  }

  [Fact]
  public void RejectsDeepRunsForFrameComparison() {
    var withMod = ReportComparison.Parse("DEEP RECORDING: Beaver Breeze\n" + Sample(
        "    Beaver Breeze 1.1\n", "40.000", "6.00"));
    var without = ReportComparison.Parse(Sample("", "25.000", "8.00"));
    Assert.Throws<ArgumentException>(() => ReportComparison.Compare(withMod, without, "Beaver Breeze"));
  }

  [Fact]
  public void RejectsMissingTargetMod() {
    var both = ReportComparison.Parse(Sample("    Harmony 2.4\n", "25.000", "8.00"));
    Assert.Throws<ArgumentException>(() => ReportComparison.Compare(both, both, "Beaver Breeze"));
  }

  [Fact]
  public void ParsesNewSingletonVisitLabelAndLegacyTickLabel() {
    var newReport = Sample("", "20.000", "6.25")
        .Replace("Actual ticks/s:", "Actual singleton visits/s:");
    Assert.Equal(6.25, ReportComparison.Parse(newReport).TicksPerSecond);
    Assert.Equal(6.25, ReportComparison.Parse(Sample("", "20.000", "6.25")).TicksPerSecond);
  }

  [Fact]
  public void WarnsWhenCaptureModesDiffer() {
    var withMod = ReportComparison.Parse("Capture mode: methods\n" + Sample(
        "    Beaver Breeze 1.1\n", "30.000", "7.50"));
    var without = ReportComparison.Parse("Capture mode: frame only (no method detours)\n" + Sample(
        "", "25.000", "8.00"));
    Assert.Contains("WARNING: Capture modes differ", ReportComparison.Compare(withMod, without, "Beaver Breeze"));
  }
}
