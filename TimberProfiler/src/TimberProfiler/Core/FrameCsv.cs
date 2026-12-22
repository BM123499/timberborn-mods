using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TimberProfiler.Core {
  internal static class FrameCsv {
    public const int SchemaVersion = 4;
    public static void Header(StringBuilder output, IEnumerable<string> modColumns) {
      output.Append("frame,frame_ms,cumulative_singleton_visits,singleton_visit_delta,stutter");
      foreach (var column in modColumns) output.Append(',').Append(Escape(column));
      output.AppendLine(",mod_metrics,stutter_cause,session_id,interval_id,start_timestamp,end_timestamp,interval_status,coverage_version,natural_cycles,forced_cycles,selected_speed,effective_speed,excluded_total_ms,schema_version,game_ms,known_mods_ms,unknown_ms,measured_main_ms,residual_ms,worker_elapsed_ms,wait_subset_ms,recorder_ms,panel_ms,hook_estimate_ms,profiler_work,focused,hook_count,hot_count,stutter_timing_status,capture_mode,incidents,background_running,vsync,target_fps,stutter_confidence");
    }

    public static void FramePrefix(StringBuilder output, int frame, double frameMs,
        long cumulativeTicks, int tickDelta, bool stutter) {
      output.Append(frame.ToString(CultureInfo.InvariantCulture)).Append(',')
          .Append(frameMs.ToString("F4", CultureInfo.InvariantCulture))
          .Append(',').Append(cumulativeTicks.ToString(CultureInfo.InvariantCulture))
          .Append(',').Append(tickDelta.ToString(CultureInfo.InvariantCulture))
          .Append(',').Append(stutter ? '1' : '0');
    }

    public static void IntervalSuffix(StringBuilder output, FrameInterval interval, long naturalCycles,
        long forcedCycles, float selectedSpeed, float effectiveSpeed, double excludedMilliseconds) {
      output.Append(',').Append(interval.SessionId).Append(',').Append(interval.IntervalId)
          .Append(',').Append(interval.StartedAt).Append(',').Append(interval.EndedAt)
          .Append(',').Append(interval.Status.ToString().ToLowerInvariant())
          .Append(',').Append(interval.CoverageVersion)
          .Append(',').Append(naturalCycles).Append(',').Append(forcedCycles)
          .Append(',').Append(selectedSpeed.ToString("F3", CultureInfo.InvariantCulture))
          .Append(',').Append(effectiveSpeed.ToString("F3", CultureInfo.InvariantCulture))
          .Append(',').Append(excludedMilliseconds.ToString("F3", CultureInfo.InvariantCulture));
    }

    public static void Write(StringBuilder output, in FrameEvidence frame) {
      FramePrefix(output, (int)frame.Interval.FrameId, frame.FrameMs, frame.Visits,
          (int)System.Math.Min(int.MaxValue, frame.Interval.SingletonVisits), frame.Stutter != null);
      if (frame.ModMs != null)
        foreach (var value in frame.ModMs) Number(output, value);
      output.Append(',').Append(Escape(frame.ModMetrics));
      output.Append(',').Append(Escape(frame.Stutter == null ? ""
          : frame.Stutter.Cause + ": " + frame.Stutter.Detail));
      IntervalSuffix(output, frame.Interval, frame.NaturalCycles, frame.ForcedCycles,
          frame.SelectedSpeed, frame.EffectiveSpeed, frame.ExcludedTotalMs);
      output.Append(',').Append(SchemaVersion);
      Number(output, frame.GameMs);
      Number(output, frame.KnownModsMs);
      Number(output, frame.UnknownMs);
      Number(output, frame.GameMs + frame.KnownModsMs + frame.UnknownMs);
      Number(output, frame.ResidualMs);
      Number(output, frame.WorkerMs);
      Number(output, frame.WaitMs);
      Number(output, frame.RecorderMs);
      Number(output, frame.PanelMs);
      Number(output, frame.HookEstimateMs);
      output.Append(',').Append(frame.ProfilerWork ? '1' : '0')
          .Append(',').Append(frame.Focused ? '1' : '0')
          .Append(',').Append(frame.HookCount).Append(',').Append(frame.HotCount)
          .Append(',').Append(frame.Stutter?.TimingStatus.ToString().ToLowerInvariant() ?? "none")
          .Append(',').Append(Escape(frame.CaptureMode ?? "methods"))
          .Append(',').Append(Escape(frame.Incidents))
          .Append(',').Append(frame.BackgroundRunning ? '1' : '0')
          .Append(',').Append(frame.VSync).Append(',').Append(frame.TargetFps)
          .Append(',').Append(Escape(frame.Stutter?.Confidence ?? "none"))
          .AppendLine();
    }

    private static void Number(StringBuilder output, double value) =>
        output.Append(',').Append(value.ToString("F4", CultureInfo.InvariantCulture));

    public static string Escape(string value) {
      value ??= "";
      return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0
          ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }
  }
}
