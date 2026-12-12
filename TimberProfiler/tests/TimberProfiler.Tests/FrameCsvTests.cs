using System.Globalization;
using System.Text;
using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class FrameCsvTests {
  [Theory]
  [InlineData("frame only")]
  [InlineData("methods")]
  [InlineData("phases (experimental)")]
  [InlineData("phases (experimental; workers on)")]
  [InlineData("phases (experimental; workers off)")]
  public void CsvCarriesCaptureModeWithMatchingHeaderWidth(string mode) {
    var output = new StringBuilder();
    FrameCsv.Header(output, System.Array.Empty<string>());
    FrameCsv.Write(output, new FrameEvidence { CaptureMode = mode });
    var lines = output.ToString().Trim().Split('\n');
    Assert.Equal(lines[0].Split(',').Length, lines[1].Split(',').Length);
    Assert.Contains("," + mode + ",", lines[1].TrimEnd('\r'));
  }

  [Fact]
  public void HeaderAndFrameUseStableColumnsAndInvariantDecimal() {
    var previousCulture = CultureInfo.CurrentCulture;
    try {
      CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
      var output = new StringBuilder();
      FrameCsv.Header(output, new[] { "mod_beaver_currents_ms", "mod_other_ms" });
      var interval = new FrameInterval(7, 4, 3, 100, 116, IntervalStatus.Accepted, 2, 9);
      var stutter = new Stutter { Cause = "provisional", TimingStatus = TimingEvidenceStatus.Pending };
      var frame = new FrameEvidence {
        Interval = interval, FrameMs = 16.25, Visits = 42, ModMs = new[] { 0.5, 0.0 },
        ModMetrics = "Beaver Breeze/counter/Air ticks dropped=1.0000", Stutter = stutter,
        NaturalCycles = 1, SelectedSpeed = 3, EffectiveSpeed = 2.5f, ExcludedTotalMs = 12,
        GameMs = 5, KnownModsMs = 0.5, ResidualMs = 10.75, WorkerMs = 1.5, Focused = true,
        Incidents = "Save, screenshot \"request\"", BackgroundRunning = true, VSync = 1, TargetFps = -1
      };
      stutter.Cause = "final";
      stutter.TimingStatus = TimingEvidenceStatus.HeuristicMatch;
      FrameCsv.Write(output, frame);

      var rows = output.ToString().Trim().Split('\n');
      Assert.Equal("frame,frame_ms,cumulative_singleton_visits,singleton_visit_delta,stutter,mod_beaver_currents_ms,mod_other_ms,mod_metrics,"
          + "stutter_cause,session_id,interval_id,start_timestamp,end_timestamp,interval_status,coverage_version,natural_cycles,forced_cycles,selected_speed,effective_speed,excluded_total_ms,schema_version,game_ms,known_mods_ms,unknown_ms,measured_main_ms,residual_ms,worker_elapsed_ms,wait_subset_ms,recorder_ms,panel_ms,hook_estimate_ms,profiler_work,focused,hook_count,hot_count,stutter_timing_status,capture_mode,incidents,background_running,vsync,target_fps,stutter_confidence", rows[0].TrimEnd('\r'));
      Assert.StartsWith("3,16.2500,42,2,1,0.5000,0.0000,Beaver Breeze/counter/Air ticks dropped=1.0000,"
          + "final: ,7,4,100,116,accepted,9,1,0,3.000,2.500,12.000,4,5.0000,0.5000,0.0000,5.5000,10.7500,1.5000", rows[1].TrimEnd('\r'));
      Assert.Contains(",heuristicmatch,methods,", rows[1].TrimEnd('\r'));
      Assert.EndsWith("\"Save, screenshot \"\"request\"\"\",1,1,-1,observed clues; Unity link heuristic; cause unproven", rows[1].TrimEnd('\r'));
    } finally {
      CultureInfo.CurrentCulture = previousCulture;
    }
  }
}
