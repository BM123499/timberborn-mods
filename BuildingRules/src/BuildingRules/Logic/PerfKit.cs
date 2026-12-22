using System;
using System.Diagnostics;
using System.Threading;

namespace TimberProfiler.Metrics {
  // Copy into a mod and change only the namespace. No TimberProfiler assembly reference is needed.
  public static class PerfKit {
    public const int ContractVersion = 1;
    private static Action<string, string, string, double, long> _publish;
    private static long _session;

    public static void Connect(Action<string, string, string, double, long> publish, long session) {
      Interlocked.Exchange(ref _session, session);
      Volatile.Write(ref _publish, publish);
    }
    public static void Disconnect() {
      Volatile.Write(ref _publish, null);
      Interlocked.Exchange(ref _session, 0);
    }
    public static void Count(string name, double amount = 1) => Send(name, "counter", "count", amount);
    public static void Value(string name, string unit, double value) => Send(name, "value", unit, value);
    public static void Event(string name) => Send(name, "event", "count", 1);
    public static Scope Measure(string name, bool worker = false) =>
        new Scope(name, worker, Volatile.Read(ref _publish) == null ? 0 : Interlocked.Read(ref _session));

    private static void Send(string name, string kind, string unit, double value) {
      var publish = Volatile.Read(ref _publish);
      if (publish != null) publish(name, kind, unit, value, Interlocked.Read(ref _session));
    }

    public readonly struct Scope : IDisposable {
      private readonly string _name;
      private readonly bool _worker;
      private readonly long _session;
      private readonly long _start;
      internal Scope(string name, bool worker, long session) {
        _name = name;
        _worker = worker;
        _session = session;
        _start = session == 0 ? 0 : Stopwatch.GetTimestamp();
      }
      public void Dispose() {
        if (_start == 0) return;
        var publish = Volatile.Read(ref _publish);
        if (publish == null) return;
        publish(_name, _worker ? "worker" : "main", "ms",
            (Stopwatch.GetTimestamp() - _start) * 1000.0 / Stopwatch.Frequency, _session);
      }
      public void Count(string name, double amount = 1) {
        var publish = Volatile.Read(ref _publish);
        if (publish != null && _session != 0) publish(name, "counter", "count", amount, _session);
      }
      public void Value(string name, string unit, double value) {
        var publish = Volatile.Read(ref _publish);
        if (publish != null && _session != 0) publish(name, "value", unit, value, _session);
      }
      public void Event(string name) {
        var publish = Volatile.Read(ref _publish);
        if (publish != null && _session != 0) publish(name, "event", "count", 1, _session);
      }
    }
  }
}
