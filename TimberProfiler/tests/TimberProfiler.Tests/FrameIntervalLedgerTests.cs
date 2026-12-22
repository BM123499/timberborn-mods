using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class FrameIntervalLedgerTests {
  [Fact]
  public void PartialFocusAndTrailingIntervalsDoNotEnterFrameDenominator() {
    var ledger = new FrameIntervalLedger(100);
    var partial = ledger.Boundary(110, 1, false, 2, 1000);
    var first = ledger.Boundary(126, 3, false, 2, 1000);
    var excluded = ledger.Boundary(2126, 3, true, 2, 1000);
    var second = ledger.Boundary(2146, 4, false, 3, 1000);
    var tail = ledger.Close(2150, 5, 3, 1000);
    Assert.Equal(IntervalStatus.PartialStart, partial.Status);
    Assert.Equal(0, partial.FrameId);
    Assert.Equal(IntervalStatus.Excluded, excluded.Status);
    Assert.Equal(0, excluded.FrameId);
    Assert.Equal((1L, 2L), (first.FrameId, second.FrameId));
    Assert.Equal(first.SessionId, second.SessionId);
    Assert.Equal(2, ledger.AcceptedFrames);
    Assert.Equal(3, ledger.AcceptedVisits);
    Assert.Equal(1, ledger.PartialStartVisits);
    Assert.Equal(0, ledger.ExcludedVisits);
    Assert.Equal(1, ledger.PartialEndVisits);
    Assert.Equal(36, ledger.AcceptedMilliseconds);
    Assert.Equal(1, ledger.CoverageChanges);
    Assert.Equal(10, ledger.PartialStartMilliseconds);
    Assert.Equal(2000, ledger.ExcludedMilliseconds);
    Assert.Equal(4, ledger.PartialEndMilliseconds);
    Assert.Equal(1, tail.SingletonVisits);
  }
}
