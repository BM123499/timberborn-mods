using System;
using System.Collections.Generic;

namespace TimberProfiler.Core {
  internal readonly struct FrameSummary {
    public readonly int Count;
    public readonly double AverageMs;
    public readonly double P50Ms;
    public readonly double P95Ms;
    public readonly double P99Ms;
    public readonly double MaxMs;
    // FPS calculated from the mean frame time of the slowest 1% of frames.
    public readonly double OnePercentLowFps;
    public readonly int Stutters;

    public FrameSummary(int count, double averageMs, double p50Ms, double p95Ms,
        double p99Ms, double maxMs, double onePercentLowFps, int stutters) {
      Count = count;
      AverageMs = averageMs;
      P50Ms = p50Ms;
      P95Ms = p95Ms;
      P99Ms = p99Ms;
      MaxMs = maxMs;
      OnePercentLowFps = onePercentLowFps;
      Stutters = stutters;
    }
  }

  internal readonly struct SlowFrame {
    public readonly int Frame;
    public readonly double Milliseconds;
    public readonly int Ticks;

    public SlowFrame(int frame, double milliseconds, int ticks) {
      Frame = frame;
      Milliseconds = milliseconds;
      Ticks = ticks;
    }
  }

  // Chunked storage avoids resizing one large array during a long recording.
  internal sealed class FrameHistory {
    private const int ChunkSize = 4096;
    private readonly List<float[]> _milliseconds = new List<float[]>();
    private readonly List<int[]> _ticks = new List<int[]>();
    private readonly List<byte[]> _stutters = new List<byte[]>();
    private double[] _sortBuffer = Array.Empty<double>();
    private double _sumMs;
    private int _stutterCount;

    /// <summary>Chunks dropped from the front by <see cref="Trim"/>: indices stay counted from the first frame.</summary>
    private int _droppedChunks;

    public int Count { get; private set; }
    /// <summary>The oldest frame still kept.</summary>
    public int First => _droppedChunks * ChunkSize;
    public double AverageMs => Count == 0 ? 0 : _sumMs / Count;
    public int StutterCount => _stutterCount;

    public bool Add(double milliseconds, int ticks) {
      if (double.IsNaN(milliseconds) || double.IsInfinity(milliseconds) || milliseconds < 0)
        throw new ArgumentOutOfRangeException(nameof(milliseconds));
      if (ticks < 0) throw new ArgumentOutOfRangeException(nameof(ticks));
      if (Count % ChunkSize == 0) {
        _milliseconds.Add(new float[ChunkSize]);
        _ticks.Add(new int[ChunkSize]);
        _stutters.Add(new byte[ChunkSize]);
      }
      var stutter = milliseconds > Math.Max(33.0, 2.5 * AverageMs);
      var chunk = Count / ChunkSize - _droppedChunks;
      var offset = Count % ChunkSize;
      _milliseconds[chunk][offset] = (float)milliseconds;
      _ticks[chunk][offset] = ticks;
      _stutters[chunk][offset] = (byte)(stutter ? 1 : 0);
      _sumMs += milliseconds;
      Count++;
      if (stutter) _stutterCount++;
      return stutter;
    }

    /// <summary>
    /// Drops the oldest whole chunks while more than <paramref name="keep"/> frames would remain: a live session
    /// keeps its memory bounded however long it runs. The average and stutter count still cover every frame.
    /// </summary>
    public void Trim(int keep) {
      while (Count - (First + ChunkSize) >= keep && _milliseconds.Count > 1) {
        _milliseconds.RemoveAt(0);
        _ticks.RemoveAt(0);
        _stutters.RemoveAt(0);
        _droppedChunks++;
      }
    }

    public double Milliseconds(int index) {
      CheckIndex(index);
      return _milliseconds[index / ChunkSize - _droppedChunks][index % ChunkSize];
    }

    public int Ticks(int index) {
      CheckIndex(index);
      return _ticks[index / ChunkSize - _droppedChunks][index % ChunkSize];
    }

    public bool IsStutter(int index) {
      CheckIndex(index);
      return _stutters[index / ChunkSize - _droppedChunks][index % ChunkSize] != 0;
    }

    public FrameSummary Summarize() {
      return SummarizeRange(First);
    }

    public FrameSummary SummarizeRecent(int maximum) {
      return SummarizeRange(Math.Max(First, Count - Math.Max(0, maximum)));
    }

    private FrameSummary SummarizeRange(int start) {
      var count = Count - start;
      if (count == 0) return new FrameSummary(0, 0, 0, 0, 0, 0, 0, 0);
      if (_sortBuffer.Length < count) Array.Resize(ref _sortBuffer, Math.Max(count, _sortBuffer.Length * 2));
      var sorted = _sortBuffer;
      double sum = 0;
      var stutters = 0;
      for (var i = 0; i < count; i++) {
        sorted[i] = Milliseconds(start + i);
        sum += sorted[i];
        if (IsStutter(start + i)) stutters++;
      }
      Array.Sort(sorted, 0, count);
      var slowCount = Math.Max(1, (int)Math.Ceiling(count * 0.01));
      double slowSum = 0;
      for (var i = count - slowCount; i < count; i++) slowSum += sorted[i];
      return new FrameSummary(count, sum / count, Percentile(sorted, count, 0.50), Percentile(sorted, count, 0.95),
          Percentile(sorted, count, 0.99), sorted[count - 1], slowSum == 0 ? 0 : 1000.0 * slowCount / slowSum,
          stutters);
    }

    public SlowFrame[] Slowest(int maximum) {
      if (maximum <= 0) return Array.Empty<SlowFrame>();
      var top = new List<SlowFrame>(Math.Min(maximum, Count));
      for (var i = First; i < Count; i++) {
        var value = Milliseconds(i);
        if (top.Count == maximum && value <= top[top.Count - 1].Milliseconds) continue;
        var insert = 0;
        while (insert < top.Count && top[insert].Milliseconds >= value) insert++;
        top.Insert(insert, new SlowFrame(i + 1, value, Ticks(i)));
        if (top.Count > maximum) top.RemoveAt(maximum);
      }
      return top.ToArray();
    }

    public float[] Recent(int maximum) {
      var count = Math.Max(0, Math.Min(maximum, Count - First));
      var recent = new float[count];
      for (var i = 0; i < count; i++) recent[i] = (float)Milliseconds(Count - count + i);
      return recent;
    }

    private static double Percentile(double[] sorted, int count, double fraction) {
      var position = (count - 1) * fraction;
      var lower = (int)position;
      var upper = Math.Min(count - 1, lower + 1);
      return sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower);
    }

    private void CheckIndex(int index) {
      if (index < First || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
    }
  }
}
