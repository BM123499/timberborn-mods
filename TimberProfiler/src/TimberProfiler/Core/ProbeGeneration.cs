using System.Threading;

namespace TimberProfiler.Core {
  internal sealed class ProbeGeneration {
    private int _value;
    public int Capture() => Volatile.Read(ref _value);
    public bool Accepts(int captured) => captured == Volatile.Read(ref _value);
    public void Retire() => Interlocked.Increment(ref _value);
  }
}
