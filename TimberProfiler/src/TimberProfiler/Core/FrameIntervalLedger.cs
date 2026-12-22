using System;

namespace TimberProfiler.Core {
  internal enum IntervalStatus { PartialStart, Accepted, Excluded, PartialEnd }

  internal readonly struct FrameInterval {
    public readonly long SessionId, IntervalId, FrameId, StartedAt, EndedAt;
    public readonly IntervalStatus Status;
    public readonly long SingletonVisits;
    public readonly int CoverageVersion;
    public FrameInterval(long sessionId, long intervalId, long frameId, long startedAt, long endedAt,
        IntervalStatus status, long singletonVisits, int coverageVersion) {
      SessionId = sessionId; IntervalId = intervalId; FrameId = frameId;
      StartedAt = startedAt; EndedAt = endedAt; Status = status;
      SingletonVisits = singletonVisits; CoverageVersion = coverageVersion;
    }
    public double Milliseconds(long frequency) => (EndedAt - StartedAt) * 1000.0 / frequency;
  }

  internal sealed class FrameIntervalLedger {
    private static long _nextSession;
    private readonly long _sessionId;
    private long _startedAt, _lastVisits, _intervals, _frames;
    private bool _primed;
    public long SessionId => _sessionId;
    public long AcceptedFrames => _frames;
    public long AcceptedVisits { get; private set; }
    public long PartialStartVisits { get; private set; }
    public long PartialEndVisits { get; private set; }
    public long ExcludedVisits { get; private set; }
    public double AcceptedMilliseconds { get; private set; }
    public double PartialStartMilliseconds { get; private set; }
    public double PartialEndMilliseconds { get; private set; }
    public double ExcludedMilliseconds { get; private set; }
    public int ExcludedIntervals { get; private set; }
    public int CoverageChanges { get; private set; }
    private int _lastCoverageVersion = -1;

    public FrameIntervalLedger(long startedAt) {
      _sessionId = System.Threading.Interlocked.Increment(ref _nextSession);
      _startedAt = startedAt;
    }

    public FrameInterval Boundary(long now, long visits, bool excluded, int coverageVersion, long frequency) {
      if (now < _startedAt) throw new ArgumentOutOfRangeException(nameof(now));
      var status = !_primed ? IntervalStatus.PartialStart
          : excluded ? IntervalStatus.Excluded : IntervalStatus.Accepted;
      var delta = Math.Max(0, visits - _lastVisits);
      var frameId = status == IntervalStatus.Accepted ? ++_frames : 0;
      var interval = new FrameInterval(_sessionId, ++_intervals, frameId, _startedAt, now,
          status, delta, coverageVersion);
      var ms = interval.Milliseconds(frequency);
      if (status == IntervalStatus.Accepted) {
        AcceptedMilliseconds += ms;
        AcceptedVisits += delta;
        if (_lastCoverageVersion >= 0 && coverageVersion != _lastCoverageVersion) CoverageChanges++;
        _lastCoverageVersion = coverageVersion;
      } else if (status == IntervalStatus.Excluded) {
        ExcludedMilliseconds += ms;
        ExcludedVisits += delta;
        ExcludedIntervals++;
      } else {
        PartialStartMilliseconds += ms;
        PartialStartVisits += delta;
      }
      _startedAt = now;
      _lastVisits = visits;
      _primed = true;
      return interval;
    }

    public FrameInterval Close(long now, long visits, int coverageVersion, long frequency) {
      if (now < _startedAt) throw new ArgumentOutOfRangeException(nameof(now));
      var interval = new FrameInterval(_sessionId, ++_intervals, 0, _startedAt, now,
          IntervalStatus.PartialEnd, Math.Max(0, visits - _lastVisits), coverageVersion);
      PartialEndMilliseconds += interval.Milliseconds(frequency);
      PartialEndVisits += interval.SingletonVisits;
      _startedAt = now;
      _lastVisits = visits;
      return interval;
    }
  }
}
