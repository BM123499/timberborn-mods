using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TimberProfiler.Core {
  internal static class FrameCsv {
    public static void Header(StringBuilder output, IEnumerable<string> modColumns) {
      output.Append("frame,frame_ms,cumulative_ticks,tick_delta,stutter");
      foreach (var column in modColumns) output.Append(',').Append(column);
      output.AppendLine();
    }

    public static void FramePrefix(StringBuilder output, int frame, double frameMs,
        long cumulativeTicks, int tickDelta, bool stutter) {
      output.Append(frame).Append(',').Append(frameMs.ToString("F4", CultureInfo.InvariantCulture))
          .Append(',').Append(cumulativeTicks).Append(',').Append(tickDelta)
          .Append(',').Append(stutter ? '1' : '0');
    }
  }
}
