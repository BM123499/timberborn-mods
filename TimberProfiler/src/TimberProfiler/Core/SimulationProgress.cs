using System;

namespace TimberProfiler.Core {
  internal sealed class SimulationProgress {
    public long RequestedBuckets, NormalBuckets, NaturalCycles;
    public long NormalSingletonBuckets, NormalEntityBuckets;
    public long ForcedBuckets, ForcedCycles, TickOnceCalls, FinishFullTickCalls;
    public long ForcedSingletonBuckets, ForcedEntityBuckets;
    public long FailedBatches;
    public long UpdateCalls, UpdateTimeTicks;
    public double ScaledInputSeconds;

    public void CopyInto(SimulationProgress target) {
      target.RequestedBuckets = RequestedBuckets;
      target.NormalBuckets = NormalBuckets;
      target.NormalSingletonBuckets = NormalSingletonBuckets;
      target.NormalEntityBuckets = NormalEntityBuckets;
      target.NaturalCycles = NaturalCycles;
      target.ForcedBuckets = ForcedBuckets;
      target.ForcedSingletonBuckets = ForcedSingletonBuckets;
      target.ForcedEntityBuckets = ForcedEntityBuckets;
      target.ForcedCycles = ForcedCycles;
      target.TickOnceCalls = TickOnceCalls;
      target.FinishFullTickCalls = FinishFullTickCalls;
      target.FailedBatches = FailedBatches;
      target.UpdateCalls = UpdateCalls;
      target.UpdateTimeTicks = UpdateTimeTicks;
      target.ScaledInputSeconds = ScaledInputSeconds;
    }

    public void AddDelta(SimulationProgress current, SimulationProgress previous) {
      RequestedBuckets += Math.Max(0, current.RequestedBuckets - previous.RequestedBuckets);
      NormalBuckets += Math.Max(0, current.NormalBuckets - previous.NormalBuckets);
      NormalSingletonBuckets += Math.Max(0, current.NormalSingletonBuckets - previous.NormalSingletonBuckets);
      NormalEntityBuckets += Math.Max(0, current.NormalEntityBuckets - previous.NormalEntityBuckets);
      NaturalCycles += Math.Max(0, current.NaturalCycles - previous.NaturalCycles);
      ForcedBuckets += Math.Max(0, current.ForcedBuckets - previous.ForcedBuckets);
      ForcedSingletonBuckets += Math.Max(0, current.ForcedSingletonBuckets - previous.ForcedSingletonBuckets);
      ForcedEntityBuckets += Math.Max(0, current.ForcedEntityBuckets - previous.ForcedEntityBuckets);
      ForcedCycles += Math.Max(0, current.ForcedCycles - previous.ForcedCycles);
      TickOnceCalls += Math.Max(0, current.TickOnceCalls - previous.TickOnceCalls);
      FinishFullTickCalls += Math.Max(0, current.FinishFullTickCalls - previous.FinishFullTickCalls);
      FailedBatches += Math.Max(0, current.FailedBatches - previous.FailedBatches);
      UpdateCalls += Math.Max(0, current.UpdateCalls - previous.UpdateCalls);
      UpdateTimeTicks += Math.Max(0, current.UpdateTimeTicks - previous.UpdateTimeTicks);
      ScaledInputSeconds += Math.Max(0, current.ScaledInputSeconds - previous.ScaledInputSeconds);
    }

    public void NaturalBatch(int requested, int startCursor, int endCursor, int totalBuckets, bool succeeded) {
      if (requested > 0) RequestedBuckets += requested;
      if (!succeeded || totalBuckets <= 0 || startCursor < 0 || startCursor >= totalBuckets
          || endCursor < 0 || endCursor >= totalBuckets
          || (startCursor + (long)Math.Max(0, requested)) % totalBuckets != endCursor) {
        FailedBatches++;
        return;
      }
      var completed = Math.Max(0, requested);
      NormalBuckets += completed;
      NaturalCycles += (startCursor + (long)completed) / totalBuckets;
      var singletonVisits = completed == 0 ? 0
          : startCursor == 0 ? 1 + (completed - 1L) / totalBuckets
          : (startCursor + (long)completed - 1) / totalBuckets;
      NormalSingletonBuckets += singletonVisits;
      NormalEntityBuckets += completed - singletonVisits;
    }

    public void Forced(int startCursor, int endCursor, int totalBuckets, bool tickOnce, bool succeeded) {
      if (tickOnce) TickOnceCalls++; else FinishFullTickCalls++;
      if (!succeeded || totalBuckets <= 0 || startCursor < 0 || startCursor >= totalBuckets
          || endCursor != 0) {
        FailedBatches++;
        return;
      }
      if (tickOnce) {
        var buckets = totalBuckets + (startCursor == 0 ? 0 : totalBuckets - startCursor);
        ForcedBuckets += buckets;
        ForcedSingletonBuckets++;
        ForcedEntityBuckets += buckets - 1;
        ForcedCycles += startCursor == 0 ? 1 : 2;
      } else if (startCursor > 0) {
        var buckets = totalBuckets - startCursor;
        ForcedBuckets += buckets;
        ForcedEntityBuckets += buckets;
        ForcedCycles++;
      }
    }
  }
}
