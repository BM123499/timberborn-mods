using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class ProbeCorrectnessTests {
  [Fact]
  public void RetiredInvocationCannotJoinNextSession() {
    var generation = new ProbeGeneration();
    var old = generation.Capture();
    Assert.True(generation.Accepts(old));
    generation.Retire();
    Assert.False(generation.Accepts(old));
    Assert.True(generation.Accepts(generation.Capture()));
  }

  [Fact]
  public void HotBurstKeepsItsExclusiveTimeInCallerWithoutCountingNestedMethodTwice() {
    // A -> hot B (100 ticks) -> timed C (30 ticks). A keeps 70 from B; C owns 30.
    Assert.Equal(30, ProbeAccounting.ParentChildTicks(100, 30, true));
    Assert.Equal(100, ProbeAccounting.ParentChildTicks(100, 30, false));
  }

  [Fact]
  public void RetiringHotMethodCannotErasePreviouslyMeasuredTime() {
    var previous = 40L;
    var afterRemoval = 75L;
    Assert.Equal(35, ProbeAccounting.Delta(afterRemoval, previous));
    Assert.Equal(0, ProbeAccounting.Delta(afterRemoval, afterRemoval));
  }

  [Fact]
  public void FrameMetricsDrainExactlyOnceIncludingFirstFrame() {
    var ledger = new FrameMetricLedger();
    ledger.Add("mod/steps", 2);
    ledger.Add("mod/steps", 3);
    var first = ledger.Drain();
    Assert.Single(first);
    Assert.Equal(5, first[0].Value);
    Assert.Empty(ledger.Drain());
    ledger.Add("mod/steps", 7);
    Assert.Equal(7, ledger.Drain()[0].Value);
  }

  [Fact]
  public void AcceptedCountersExcludePartialAndFocusGapWithoutLosingEarlierFrames() {
    var slot = new TimingCounters { MainSelfTicks = 10, MainCalls = 1 };
    slot.BeginFrames();
    slot.MainSelfTicks += 20;
    slot.MainCalls++;
    slot.AcceptFrame();
    Assert.Equal(20, slot.AcceptedMainTicks);
    slot.MainSelfTicks += 100;
    slot.MainCalls += 3;
    slot.SkipInterval();
    slot.MainSelfTicks += 30;
    slot.MainCalls++;
    slot.AcceptFrame();
    Assert.Equal(50, slot.AcceptedMainTicks);
    Assert.Equal(2, slot.AcceptedCalls);
  }
}
