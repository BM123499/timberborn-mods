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
      output.Append(",0.5000,0.0000,Beaver Breeze/counter/Air ticks dropped=1.0000,Garbage collection: 1 collection")
          .AppendLine();

      var rows = output.ToString().Trim().Split('\n');
      Assert.Equal("frame,frame_ms,cumulative_ticks,tick_delta,stutter,mod_beaver_currents_ms,mod_other_ms,mod_metrics,"
          + "stutter_cause", rows[0].TrimEnd('\r'));
      Assert.Equal("3,16.2500,42,2,1,0.5000,0.0000,Beaver Breeze/counter/Air ticks dropped=1.0000,"
          + "Garbage collection: 1 collection", rows[1].TrimEnd('\r'));
    } finally {
      CultureInfo.CurrentCulture = previousCulture;
    }
  }
}
