using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class ExclusiveTimelineTests {
  private static ExclusiveTimeline<TimingCounters> Timeline() => new((slot, ticks) => slot.MainSelfTicks += ticks);

  [Fact]
  public void NestedScopeCrossingBoundaryDoesNotMoveItsWholeCallToNextFrame() {
    var parent = new TimingCounters();
    var child = new TimingCounters();
    var timeline = Timeline();
    var outer = timeline.Enter(parent, 0);
    var inner = timeline.Enter(child, 8);
    timeline.Advance(10);
    parent.AcceptFrame(); child.AcceptFrame();
    Assert.Equal(8, parent.AcceptedMainTicks);
    Assert.Equal(2, child.AcceptedMainTicks);
    timeline.Exit(inner, 17);
    timeline.Exit(outer, 20);
    parent.AcceptFrame(); child.AcceptFrame();
    Assert.Equal(11, parent.AcceptedMainTicks);
    Assert.Equal(9, child.AcceptedMainTicks);
    // Ten ticks in each interval, even though neither call had returned at the first boundary.
    Assert.Equal(20, parent.AcceptedMainTicks + child.AcceptedMainTicks);
    timeline.Advance(30);
    Assert.Equal(20, parent.MainSelfTicks + child.MainSelfTicks);
  }

  [Fact]
  public void PartialStartAndExcludedSpanDoNotLeakIntoAcceptedFrames() {
    var slot = new TimingCounters();
    var timeline = Timeline();
    var depth = timeline.Enter(slot, 0);
    timeline.Advance(5);
    slot.BeginFrames();
    timeline.Advance(15);
    slot.AcceptFrame();
    Assert.Equal(10, slot.AcceptedMainTicks);
    timeline.Advance(100);
    slot.SkipInterval();
    timeline.Advance(110);
    slot.AcceptFrame();
    Assert.Equal(20, slot.AcceptedMainTicks);
    timeline.Exit(depth, 120);
    // The unaccepted tail is raw history, not accepted frame time.
    Assert.Equal(20, slot.AcceptedMainTicks);
    Assert.Equal(120, slot.MainSelfTicks);
  }

  [Fact]
  public void RetiredSessionIgnoresLateUnwindingAndCannotWriteToReplacement() {
    var oldSlot = new TimingCounters();
    var old = Timeline();
    var depth = old.Enter(oldSlot, 1);
    old.Advance(5);
    old.Retire();
    var freshSlot = new TimingCounters();
    var fresh = Timeline();
    fresh.Enter(freshSlot, 5);
    old.Exit(depth, 15);
    old.Enter(oldSlot, 20);
    old.Advance(30);
    fresh.Advance(15);
    Assert.Equal(4, oldSlot.MainSelfTicks);
    Assert.Equal(10, freshSlot.MainSelfTicks);
  }

  [Fact]
  public void RecursiveScopesAndStackGrowthRemainExclusive() {
    var slot = new TimingCounters();
    var timeline = Timeline();
    for (var i = 0; i <= 20; i++) timeline.Enter(slot, i);
    timeline.Advance(30);
    for (var i = 20; i >= 0; i--) timeline.Exit(i, 50 - i);
    Assert.Equal(50, slot.MainSelfTicks);
  }
}
