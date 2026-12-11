using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class FrameHistoryTests {
  [Fact]
  public void SummarizesPercentilesAndSlowestFrames() {
    var frames = new FrameHistory();
    for (var i = 0; i < 99; i++) frames.Add(10, 0);
    frames.Add(100, 3);

    var summary = frames.Summarize();
    Assert.Equal(100, summary.Count);
    Assert.Equal(10.9, summary.AverageMs, 5);
    Assert.Equal(10, summary.P50Ms, 5);
    Assert.Equal(10, summary.P95Ms, 5);
    Assert.Equal(10.9, summary.P99Ms, 5);
    Assert.Equal(100, summary.MaxMs, 5);
    Assert.Equal(10, summary.OnePercentLowFps, 5);
    Assert.Equal(1, summary.Stutters);
    Assert.Equal(100, frames.Slowest(1)[0].Frame);
    Assert.Equal(3, frames.Slowest(1)[0].Ticks);
  }

  [Fact]
  public void TrimKeepsRecentFramesAndTheirIndices() {
    var frames = new FrameHistory();
    for (var i = 0; i < 20000; i++) {
      frames.Add(i, 0);
      frames.Trim(5000);
    }
    Assert.Equal(20000, frames.Count);
    Assert.True(frames.First > 0);
    Assert.True(frames.Count - frames.First >= 5000);
    Assert.True(frames.Count - frames.First < 5000 + 4096);
    Assert.Equal(19999, frames.Milliseconds(19999), 3);
    Assert.Equal(frames.First, frames.Milliseconds(frames.First), 3);
    Assert.Equal(100, frames.SummarizeRecent(100).Count);
    Assert.Equal(19950, frames.Recent(100)[50], 3);
    Assert.Equal(20000, frames.Slowest(1)[0].Frame);
    Assert.Equal(frames.Count - frames.First, frames.Summarize().Count);
  }

  [Fact]
  public void CrossesChunkBoundaryWithoutLosingSamples() {
    var frames = new FrameHistory();
    for (var i = 0; i < 4097; i++) frames.Add(16, i % 2);

    Assert.Equal(4097, frames.Count);
    Assert.Equal(16, frames.Milliseconds(4096), 5);
    Assert.Equal(0, frames.Ticks(4096));
    Assert.Equal(16, frames.Summarize().P99Ms, 5);
    Assert.Equal(0, frames.StutterCount);
    Assert.Equal(new float[] { 16, 16 }, frames.Recent(2));
  }

  [Fact]
  public void UsesRunningAverageAndAbsoluteFloorForStutters() {
    var frames = new FrameHistory();
    Assert.False(frames.Add(20, 0));
    Assert.False(frames.Add(40, 1)); // 40 ms is below 2.5 * the running 20 ms average.
    Assert.True(frames.Add(80, 2));
    Assert.True(frames.IsStutter(2));
    Assert.Equal(2, frames.Slowest(2)[1].Frame);
  }

  [Fact]
  public void RecentSummaryDoesNotIncludeAnEarlierHitch() {
    var frames = new FrameHistory();
    frames.Add(1000, 0);
    for (var i = 0; i < 300; i++) frames.Add(16, 1);

    Assert.True(frames.Summarize().OnePercentLowFps < 10);
    var recent = frames.SummarizeRecent(300);
    Assert.Equal(300, recent.Count);
    Assert.Equal(16, recent.P99Ms, 5);
    Assert.Equal(62.5, recent.OnePercentLowFps, 5);
    Assert.Equal(0, recent.Stutters);
  }
}
