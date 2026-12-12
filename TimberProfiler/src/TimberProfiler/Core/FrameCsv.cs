using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TimberProfiler.Core {
  internal static class FrameCsv {
    public static void Header(StringBuilder output, IEnumerable<string> modColumns) {
      output.Append("frame,frame_ms,cumulative_singleton_visits,singleton_visit_delta,stutter");
      foreach (var column in modColumns) output.Append(',').Append(Escape(column));
      output.AppendLine(",mod_metrics,stutter_cause,session_id,interval_id,start_timestamp,end_timestamp,interval_status,coverage_version,natural_cycles,forced_cycles,selected_speed,effective_speed,excluded_total_ms");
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

    public static string Escape(string value) {
      value ??= "";
      return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0
          ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }
  }
}
