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
}
