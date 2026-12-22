using System.Collections.Generic;
using TimberProfiler.Metrics;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class PerfKitTests {
  [Fact]
  public void LateWorkerCannotPublishIntoNextRecording() {
    var received = new List<(string Name, long Session)>();
    PerfKit.Connect((name, kind, unit, value, session) => received.Add((name, session)), 1);
    var oldWorker = PerfKit.Measure("worker", true);
    PerfKit.Disconnect();
    PerfKit.Connect((name, kind, unit, value, session) => {
      if (session == 2) received.Add((name, session));
    }, 2);
    oldWorker.Count("old steps");
    oldWorker.Dispose();
    PerfKit.Count("new steps");
    PerfKit.Disconnect();
    Assert.Single(received);
    Assert.Equal(("new steps", 2L), received[0]);
  }
}
