using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TimberProfiler.Core {
  internal static class FrameCsv {
    public static void Header(StringBuilder output, IEnumerable<string> modColumns) {
      output.Append("frame,frame_ms,cumulative_ticks,tick_delta,stutter");
      foreach (var column in modColumns) output.Append(',').Append(Escape(column));
      output.AppendLine(",mod_metrics,stutter_cause");
    }

    public static void FramePrefix(StringBuilder output, int frame, double frameMs,
        long cumulativeTicks, int tickDelta, bool stutter) {
      output.Append(frame.ToString(CultureInfo.InvariantCulture)).Append(',')
          .Append(frameMs.ToString("F4", CultureInfo.InvariantCulture))
          .Append(',').Append(cumulativeTicks.ToString(CultureInfo.InvariantCulture))
          .Append(',').Append(tickDelta.ToString(CultureInfo.InvariantCulture))
          .Append(',').Append(stutter ? '1' : '0');
    }

    public static string Escape(string value) {
      value ??= "";
      return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0
          ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }
  }
}
