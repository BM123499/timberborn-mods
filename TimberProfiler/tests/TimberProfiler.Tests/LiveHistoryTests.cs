using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public class LiveHistoryTests {
  [Fact]
  public void OldPeakExpiresAndNewMethodsHaveZeroBaseline() {
    var history = new LiveHistory();
    var first = new TimingCounters();
    var slots = new List<TimingCounters> { first };
    for (var second = 1; second <= 75; second++) {
      if (second == 70) slots.Add(new TimingCounters());
      foreach (var slot in slots) {
        slot.MainCalls++;
        slot.MainSelfTicks += 3;
        slot.WorkerPeak(second == 45 ? 80 : 2);
        slot.AcceptFrame();
      }
      history.Frame(1000, second, 2 * second, 0, 0, slots);
    }
    history.Select(10);
    Assert.Equal(65, history.StartFrame);
    Assert.Equal(2, history.Read(first, true).Peak);
    Assert.Equal(6, history.Read(slots[1]).Calls);
    history.Select(60);
    Assert.Equal(15, history.StartFrame);
    Assert.Equal(80, history.Read(first, true).Peak);
    Assert.Equal(180, history.Read(first).Main);
    Assert.Equal(80, first.WorstTicks);
  }
}
