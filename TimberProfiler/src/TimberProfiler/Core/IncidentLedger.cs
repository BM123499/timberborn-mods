using System.Collections.Generic;

namespace TimberProfiler.Core {
  internal sealed class IncidentSpan {
    public string Kind;
    public long Start, End = long.MaxValue;
    public bool Failed;
  }

  /// <summary>Main-thread interval overlap evidence. Bounded even if callbacks fail to finish.</summary>
  internal sealed class IncidentLedger {
    private const int Capacity = 128;
    private readonly List<IncidentSpan> _spans = new(Capacity);
    private bool _retired;
    public int Dropped { get; private set; }
    public IncidentSpan Begin(string kind, long now) {
      if (_retired) return null;
      if (_spans.Count == Capacity) { _spans.RemoveAt(0); Dropped++; }
      var span = new IncidentSpan { Kind = kind, Start = now };
      _spans.Add(span);
      return span;
    }
    public void End(IncidentSpan span, long now, bool failed) {
      if (_retired || span == null) return;
      span.End = now;
      span.Failed = failed;
    }
    public string ReadWindow(long start, long end) {
      if (end <= start) return "";
      List<string> clues = null;
      for (var i = _spans.Count - 1; i >= 0; i--) {
        var span = _spans[i];
        var point = span.Start == span.End;
        if (span.Start < end && (point ? span.Start >= start : span.End > start)) {
          clues ??= new List<string>();
          clues.Add(span.Kind + (span.Failed ? " (exception observed)" : span.End == long.MaxValue ? " (active)" : " (managed scope completed)"));
        }
        // Point incidents at exactly the boundary belong to the next interval.
        if (point ? span.End < end : span.End <= end) _spans.RemoveAt(i);
      }
      return clues == null ? "" : string.Join("; ", clues);
    }
    public void Retire() { _retired = true; _spans.Clear(); }
  }
}
