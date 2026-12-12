using System.Globalization;
using System.Text;
using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class RunReportTests {
  [Fact]
  public void ReportExplainsFramesSourcesAndLimitsWithInvariantNumbers() {
    var previous = CultureInfo.CurrentCulture;
    try {
      CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
      var history = new FrameHistory();
      history.Add(16.25, 1);
      history.Add(45.5, 2);
      var report = new RunReport {
        ActiveSeconds = 0.06175, CapMinutes = 5, HotMethodLimit = 2000,
        CsvEnabled = true, TicksRecorded = 4, TicksInFrames = 3,
        Frames = history.Summarize(), SlowestFrames = history.Slowest(2),
        EnabledMods = new[] { "Beaver Breeze 1.0" },
        Sources = new[] { new ReportSource {
          Name = "Beaver Breeze", MainSelfTicks = 500, PatchSelfTicks = 100,
          HotMethods = 1, UnmeasuredMethods = new[] { "Hot.Update" },
          TopMethods = new[] { new ReportMethod {
            Source = "Beaver Breeze", Kind = "UpdateSingleton", Name = "Breeze.Tick",
            MainSelfTicks = 500, Calls = 2
          } }
        } },
        Diagnostics = new ReportDiagnostics {
          Day = 12, Beavers = 42, GameTimersEnabled = true,
          GameTimers = new[] { new ReportTimer("Behavior", "Tick", 30) }
        }
      };
      var text = RunReportWriter.Write(report, 1000);
      Assert.Contains("Frames: 2; average 30.875 ms", text);
      Assert.Contains("Singleton visits in accepted frames: 3", text);
      Assert.Contains("Singleton visits recorded: 4; outside accepted frames: 1", text);
      Assert.Contains("#2 | 45.500 ms | 2 singleton visits | multiple singleton visits", text);
      Assert.Contains("Beaver Breeze: 500.000 ms main self total", text);
      Assert.Contains("UNMEASURED Hot.Update", text);
      Assert.Contains("Behavior / Tick: 30 ms", text);
      Assert.Contains("Allocation rate is global", text);
      Assert.DoesNotContain("30,875", text);
    } finally {
      CultureInfo.CurrentCulture = previous;
    }
  }

  [Fact]
  public void CsvEscapesHeadersAndMatchesReportedFrameAndTickTotals() {
    var csv = new StringBuilder();
    FrameCsv.Header(csv, new[] { "Mod, \"quoted\"\nname" });
    FrameCsv.FramePrefix(csv, 1, 16.25, 2, 2, false);
    csv.Append(",0.5000").AppendLine();
    var history = new FrameHistory();
    history.Add(16.25, 2);
    var report = new RunReport {
      Frames = history.Summarize(), TicksInFrames = 2, TicksRecorded = 2
    };
    Assert.StartsWith("frame,frame_ms,cumulative_singleton_visits,singleton_visit_delta,stutter,\"Mod, \"\"quoted\"\"\nname\"",
        csv.ToString());
    Assert.Contains("1,16.2500,2,2,0,0.5000", csv.ToString());
    Assert.Contains("Frames: 1", RunReportWriter.Write(report, 1000));
    Assert.Contains("Singleton visits in accepted frames: 2", RunReportWriter.Write(report, 1000));
  }

  [Fact]
  public void DeepReportWarnsThatFrameTimesAreInflatedAndListsCoverage() {
    var report = new RunReport {
      DeepMod = "Beaver Breeze", DeepCandidates = 620, DeepHookLimit = 500,
      DeepHooked = 498, DeepLimitSkipped = 120,
      DeepSkipped = new[] { "Breeze.NativeRun (no managed body)" },
      DeepUncalled = new[] { "Breeze.OptionalRun" }
    };
    var text = RunReportWriter.Write(report, 1000);
    Assert.Contains("DEEP RECORDING: Beaver Breeze", text);
    Assert.Contains("frame times and method costs may be inflated", text);
    Assert.Contains("Initial extra method hooks: 498 / 500 cap", text);
    Assert.Contains("Breeze.NativeRun (no managed body)", text);
    Assert.Contains("Breeze.OptionalRun", text);
  }
}
