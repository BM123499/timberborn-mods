using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class IncidentLedgerTests {
  [Fact]
  public void OverlapUsesTheRecordedWindowAndKeepsConcurrentClues() {
    var ledger = new IncidentLedger();
    var save = ledger.Begin("Save", 5);
    var shot = ledger.Begin("Screenshot request", 8);
    ledger.End(shot, 9, false);
    var first = ledger.ReadWindow(0, 10);
    Assert.Contains("Save (active)", first);
    Assert.Contains("Screenshot request (managed scope completed)", first);
    ledger.End(save, 15, true);
    Assert.Contains("Save (exception observed)", ledger.ReadWindow(10, 20));
    Assert.Empty(ledger.ReadWindow(20, 30));
  }

  [Fact]
  public void ZeroLengthIncidentAtBoundaryBelongsToNextInterval() {
    var ledger = new IncidentLedger();
    var span = ledger.Begin("request", 10);
    ledger.End(span, 10, false);
    Assert.Empty(ledger.ReadWindow(0, 10));
    Assert.Contains("request", ledger.ReadWindow(10, 20));
    Assert.Empty(ledger.ReadWindow(20, 30));
  }

  [Fact]
  public void RetiredLedgerIgnoresLateCompletionAndDoesNotAffectNextSession() {
    var old = new IncidentLedger();
    var span = old.Begin("old save", 1);
    old.Retire();
    var fresh = new IncidentLedger();
    fresh.Begin("new save", 10);
    old.End(span, 12, false);
    Assert.Null(old.Begin("late", 13));
    Assert.Empty(old.ReadWindow(0, 20));
    Assert.Contains("new save", fresh.ReadWindow(0, 20));
  }

  [Fact]
  public void BrokenScopesAreBoundedAndDroppedEventsAreCounted() {
    var ledger = new IncidentLedger();
    for (var i = 0; i < 200; i++) ledger.Begin("event" + i, i);
    Assert.Equal(72, ledger.Dropped);
    Assert.DoesNotContain("event0 (", ledger.ReadWindow(0, 250));
    Assert.Contains("event199 (", ledger.ReadWindow(0, 250));
  }
}
