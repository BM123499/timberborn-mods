using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class SimulationProgressTests {
  [Fact]
  public void NaturalBatchCountsFullWrapsEvenWhenCursorEndsWhereItStarted() {
    var progress = new SimulationProgress();
    progress.NaturalBatch(258, 0, 0, 129, true);
    progress.NaturalBatch(10, 125, 6, 129, true);
    Assert.Equal(3, progress.NaturalCycles);
    Assert.Equal(268, progress.NormalBuckets);
    Assert.Equal(3, progress.NormalSingletonBuckets);
    Assert.Equal(265, progress.NormalEntityBuckets);
  }

  [Fact]
  public void ForcedSingleStepCanCompletePartialAndNewCycle() {
    var progress = new SimulationProgress();
    progress.Forced(40, 0, 129, true, true);
    progress.Forced(0, 0, 129, false, true);
    Assert.Equal(2, progress.ForcedCycles);
    Assert.Equal(218, progress.ForcedBuckets);
    Assert.Equal(1, progress.ForcedSingletonBuckets);
    Assert.Equal(217, progress.ForcedEntityBuckets);
    Assert.Equal(1, progress.TickOnceCalls);
    Assert.Equal(1, progress.FinishFullTickCalls);
  }

  [Fact]
  public void FailedBatchDoesNotClaimCompletedCycles() {
    var progress = new SimulationProgress();
    progress.NaturalBatch(129, 0, 40, 129, false);
    Assert.Equal(1, progress.FailedBatches);
    Assert.Equal(129, progress.RequestedBuckets);
    Assert.Equal(0, progress.NaturalCycles);
  }
}
