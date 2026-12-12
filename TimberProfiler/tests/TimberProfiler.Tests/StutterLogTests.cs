using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class StutterLogTests {
  private static Stutter Frame(double ms, int ticks = 1, int gc = 0, double wait = 0, double topMs = 0,
      double measured = -1, bool profiler = false) => new Stutter {
    FrameMs = ms, Ticks = ticks, Collections = gc, WaitMs = wait, ProfilerWork = profiler,
    MeasuredMs = measured >= 0 ? measured : wait + topMs,
    Top = topMs > 0 ? new[] { new StutterMethod("BehaviorManager.Tick", "Game", topMs) } : new StutterMethod[0]
  };

  [Fact]
  public void NamesTheLikeliestCause() {
    var log = new StutterLog();
    var gc = Frame(80, gc: 1, topMs: 60);
    var method = Frame(50, topMs: 40);
    var catchup = Frame(60, ticks: 3, topMs: 45);
    var wait = Frame(45, wait: 30, topMs: 5);
    var outside = Frame(70, topMs: 10);
    var profiler = Frame(90, gc: 1, profiler: true);
    foreach (var s in new[] { gc, method, catchup, wait, outside, profiler }) log.Add(s);

    Assert.Equal(StutterCauses.Gc, gc.Cause);
    Assert.Contains("during BehaviorManager.Tick", gc.Detail);
    Assert.Equal("BehaviorManager.Tick", method.Cause);
    Assert.Equal(StutterCauses.Catchup, catchup.Cause);
    Assert.Equal(StutterCauses.Wait, wait.Cause);
    Assert.Equal(StutterCauses.Outside, outside.Cause);
    Assert.Equal(StutterCauses.Profiler, profiler.Cause);
    Assert.Equal(6, log.Total);
  }

  [Fact]
  public void LateGpuTimingRecountsTheCause() {
    var log = new StutterLog();
    var s = Frame(70, topMs: 10);
    log.Add(s);
    Assert.Equal(StutterCauses.Outside, s.Cause);
    s.GpuMs = 66;
    s.CpuMainMs = 20;
    log.Reclassify(s);
    Assert.Equal(StutterCauses.Gpu, s.Cause);
    var causes = log.Causes();
    Assert.Single(causes);
    Assert.Equal((StutterCauses.Gpu, 1, 70.0), causes[0]);
    Assert.Same(s, log.Find(s.Frame));
    Assert.Contains("GPU 66 ms", StutterCauses.Facts(s));
  }

  [Fact]
  public void FrameOnlyDoesNotClaimTimeWasOutsideTimedCode() {
    var s = Frame(49, ticks: 0);
    s.MethodTimingAvailable = false;
    StutterCauses.Classify(s);
    Assert.Equal(StutterCauses.FrameOnly, s.Cause);
    Assert.Contains("method timing off", StutterCauses.Facts(s));
    Assert.DoesNotContain("not timed", StutterCauses.Facts(s));
  }
}
