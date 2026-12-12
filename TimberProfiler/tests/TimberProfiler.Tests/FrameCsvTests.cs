using System.Globalization;
using System.Text;
using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class FrameCsvTests {
  [Fact]
  public void HeaderAndFrameUseStableColumnsAndInvariantDecimal() {
    var previousCulture = CultureInfo.CurrentCulture;
    try {
      CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
      var output = new StringBuilder();
      FrameCsv.Header(output, new[] { "mod_beaver_currents_ms", "mod_other_ms" });
      FrameCsv.FramePrefix(output, 3, 16.25, 42, 2, true);
      output.Append(",0.5000,0.0000,Beaver Breeze/counter/Air ticks dropped=1.0000,Garbage collection: 1 collection");
      var interval = new FrameInterval(7, 4, 3, 100, 116, IntervalStatus.Accepted, 2, 9);
      FrameCsv.IntervalSuffix(output, interval, 1, 0, 3, 2.5f, 12);
      output.AppendLine();

      var rows = output.ToString().Trim().Split('\n');
      Assert.Equal("frame,frame_ms,cumulative_singleton_visits,singleton_visit_delta,stutter,mod_beaver_currents_ms,mod_other_ms,mod_metrics,"
          + "stutter_cause,session_id,interval_id,start_timestamp,end_timestamp,interval_status,coverage_version,natural_cycles,forced_cycles,selected_speed,effective_speed,excluded_total_ms", rows[0].TrimEnd('\r'));
      Assert.Equal("3,16.2500,42,2,1,0.5000,0.0000,Beaver Breeze/counter/Air ticks dropped=1.0000,"
          + "Garbage collection: 1 collection,7,4,100,116,accepted,9,1,0,3.000,2.500,12.000", rows[1].TrimEnd('\r'));
    } finally {
      CultureInfo.CurrentCulture = previousCulture;
    }
  }
}
