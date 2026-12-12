using System;

namespace TimberProfiler.Core {
  internal static class ProbeAccounting {
    // A hot burst remains included in its caller, but its measured descendants must not be counted twice.
    public static long ParentChildTicks(long elapsed, long measuredChildren, bool hotBurst) =>
        hotBurst ? Math.Min(elapsed, measuredChildren) : elapsed;

    public static long Delta(long cumulative, long previous) => Math.Max(0, cumulative - previous);
  }
}
