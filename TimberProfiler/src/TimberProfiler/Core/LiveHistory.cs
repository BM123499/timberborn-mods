using System;
using System.Collections.Generic;
using System.Threading;

namespace TimberProfiler.Core {
  internal class TimingCounters {
    public long MainCalls;
    public long WorkerSelfTicks, WorkerCalls;
    public long SelfTicks => MainSelfTicks + Interlocked.Read(ref WorkerSelfTicks);
    public long MainSelfTicks;
    public long Calls => MainCalls + Interlocked.Read(ref WorkerCalls);
    public int Index = -1;
    private long _mainPeak, _workerPeak, _recordPeak;
    public long IntervalPeak => Math.Max(_mainPeak, Interlocked.Read(ref _workerPeak));
    public long WorstTicks => Math.Max(_recordPeak, IntervalPeak);

    /// <summary>Back to zero for a new session (at a safe moment: no worker is running a hooked method).</summary>
    public void ResetCounters() {
      MainCalls = MainSelfTicks = 0;
      Interlocked.Exchange(ref WorkerSelfTicks, 0);
      Interlocked.Exchange(ref WorkerCalls, 0);
      _mainPeak = _recordPeak = 0;
      Interlocked.Exchange(ref _workerPeak, 0);
      Index = -1;
    }

    public void MainPeak(long ticks) { if (ticks > _mainPeak) _mainPeak = ticks; }
    public void WorkerPeak(long ticks) {
      var previous = Interlocked.Read(ref _workerPeak);
      while (previous < ticks) {
        var observed = Interlocked.CompareExchange(ref _workerPeak, ticks, previous);
        if (observed == previous) break;
        previous = observed;
      }
    }
    public long CloseInterval() {
      var peak = Math.Max(_mainPeak, Interlocked.Exchange(ref _workerPeak, 0));
      _mainPeak = 0;
      _recordPeak = Math.Max(_recordPeak, peak);
      return peak;
    }
  }

  // Each checkpoint closes one interval. Its counters are cumulative, its peak belongs
  // only to that interval. Workers finishing at a boundary can appear in either sample.
  internal sealed class LiveHistory {
    private const int Capacity = 62;
    private sealed class Checkpoint {
      public double Seconds;
      public int Frames;
      public long Ticks, Recorder, Panel, MainCalls;
      public Reading[] Slots = Array.Empty<Reading>();
      public int Count;
    }

    internal struct Reading {
      public long Main, Worker, Calls, Peak;
    }
    private readonly Checkpoint[] _points = new Checkpoint[Capacity];
    private int _head, _count = 1, _windowBack;
    private double _seconds;
    private Checkpoint Back(int n) => _points[(_head - n + Capacity) % Capacity];
    public LiveHistory() { _points[0] = new Checkpoint(); }

    public void Frame(double ms, int frames, long ticks, long recorder, long panel, IReadOnlyList<TimingCounters> slots) {
      _seconds += ms / 1000;
      if (_seconds - Back(0).Seconds < 1) return;
      _head = (_head + 1) % Capacity;
      _count = Math.Min(Capacity, _count + 1);
      var point = _points[_head] ??= new Checkpoint();
      point.Seconds = _seconds;
      point.Frames = frames;
      point.Ticks = ticks;
      point.Recorder = recorder;
      point.Panel = panel;
      point.MainCalls = 0;
      point.Count = slots.Count;
      if (point.Slots.Length < point.Count) Array.Resize(ref point.Slots, point.Count);
      for (var i = 0; i < point.Count; i++) {
        var slot = slots[i];
        slot.Index = i;
        point.MainCalls += slot.MainCalls;
        point.Slots[i] = new Reading { Main = slot.MainSelfTicks, Worker = Interlocked.Read(ref slot.WorkerSelfTicks),
            Calls = slot.Calls, Peak = slot.CloseInterval() };
      }
    }

    public void Select(int seconds) {
      _windowBack = 0;
      while (_windowBack + 1 < _count && Back(_windowBack).Seconds > _seconds - seconds) _windowBack++;
    }
    private Checkpoint Start => Back(_windowBack);
    public int StartFrame => Start.Frames;
    public double Duration => _seconds - Start.Seconds;
    public long StartTicks => Start.Ticks;
    public long StartRecorder => Start.Recorder;
    public long StartPanel => Start.Panel;
    public long StartCalls => Start.MainCalls;

    public Reading Read(TimingCounters slot, bool includePeak = false) {
      var i = slot.Index;
      var before = i >= 0 && i < Start.Count ? Start.Slots[i] : default;
      long peak = 0;
      if (includePeak) {
        peak = slot.IntervalPeak;
        for (var n = 0; n < _windowBack; n++) {
          var point = Back(n);
          if (i >= 0 && i < point.Count) peak = Math.Max(peak, point.Slots[i].Peak);
        }
      }
      return new Reading { Main = slot.MainSelfTicks - before.Main,
          Worker = Interlocked.Read(ref slot.WorkerSelfTicks) - before.Worker,
          Calls = slot.Calls - before.Calls, Peak = peak };
    }
  }
}
