using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class FocusTrackerTests {
  [Fact]
  public void CountsRegularFramesWhileUnfocused() {
    var focus = new FocusTracker(1000);
    focus.Reset(true, 1);
    focus.SetFocus(false, 1000, 900, 0);
    Assert.False(focus.BeforeFrame(2000, 900, 0));
    Assert.False(focus.BeforeFrame(3000, 2000, 0));
    Assert.False(focus.SetFocus(true, 4000, 3000, 0));
    Assert.Equal(3999, focus.ActiveTicks(1, 4000, 3000, 0));
  }

  [Fact]
  public void ExcludesLongGapAfterEarlierBackgroundFrames() {
    var focus = new FocusTracker(1000);
    focus.Reset(true, 1);
    focus.SetFocus(false, 1000, 900, 0);
    Assert.False(focus.BeforeFrame(2000, 900, 0));
    Assert.Equal(1999, focus.ActiveTicks(1, 404000, 2000, 0)); // The gap is still ongoing.
    Assert.True(focus.SetFocus(true, 404000, 2000, 0));
    Assert.Equal(1999, focus.ActiveTicks(1, 404000, 0, 0));
  }

  [Fact]
  public void DiscardsFirstFrameAfterAnUnfocusedPause() {
    var focus = new FocusTracker(1000);
    focus.Reset(true, 1);
    focus.SetFocus(false, 1000, 900, 0);
    Assert.False(focus.BeforeFrame(2000, 900, 0));
    Assert.True(focus.BeforeFrame(404000, 2000, 0));
    Assert.False(focus.SetFocus(true, 405000, 404000, 0));
    Assert.Equal(2999, focus.ActiveTicks(1, 405000, 404000, 0));
  }

  [Fact]
  public void ExcludesUnfocusedIntervalWithNoFrames() {
    var focus = new FocusTracker(1000);
    focus.Reset(true, 1);
    focus.SetFocus(false, 1000, 900, 0);
    Assert.True(focus.SetFocus(true, 404000, 900, 0));
    Assert.Equal(999, focus.ActiveTicks(1, 404000, 0, 0));
  }

  [Fact]
  public void KeepsSlowBackgroundFrameWhenTicksContinued() {
    var focus = new FocusTracker(1000);
    focus.Reset(true, 1);
    focus.SetFocus(false, 1000, 900, 0);
    Assert.False(focus.BeforeFrame(2000, 900, 0));
    Assert.False(focus.BeforeFrame(10000, 2000, 1));
    Assert.False(focus.SetFocus(true, 11000, 10000, 0));
    Assert.Equal(10999, focus.ActiveTicks(1, 11000, 10000, 0));
  }
}
