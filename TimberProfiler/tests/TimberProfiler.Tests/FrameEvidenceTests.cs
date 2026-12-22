using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class FrameEvidenceTests {
  [Fact]
  public void SummaryKeepsWorkerAndWaitSeparateFromSignedResidual() {
    var summary = new FrameEvidenceSummary();
    summary.Add(new FrameEvidence {
      Interval = new FrameInterval(1, 2, 1, 0, 20, IntervalStatus.Accepted, 1, 3),
      FrameMs = 20, GameMs = 12, KnownModsMs = 4, UnknownMs = 1,
      ResidualMs = 3, WorkerMs = 30, WaitMs = 2, ProfilerWork = true, HookCount = 7
    });
    summary.Add(new FrameEvidence {
      Interval = new FrameInterval(1, 3, 2, 20, 40, IntervalStatus.Accepted, 1, 4),
      FrameMs = 20, GameMs = 22, ResidualMs = -2, WorkerMs = 50, HookCount = 5, HotCount = 2
    });
    Assert.Equal(2, summary.Frames);
    Assert.Equal(34, summary.GameMs);
    Assert.Equal(80, summary.WorkerMs);
    Assert.Equal(1, summary.ResidualMs);
    Assert.Equal(1, summary.NegativeResidualFrames);
    Assert.Single(summary.CoverageEvents);
    Assert.Contains("frame 2", summary.CoverageEvents[0]);
  }
}
