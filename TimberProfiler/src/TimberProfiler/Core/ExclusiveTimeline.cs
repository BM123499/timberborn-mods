using System;

namespace TimberProfiler.Core {
  /// <summary>Main-thread scopes split at recorder boundaries, without waiting for the scope to return.</summary>
  internal sealed class ExclusiveTimeline<T> where T : class {
    private readonly Action<T, long> _add;
    private T[] _stack = new T[16];
    private int _depth;
    private long _last;
    private bool _retired;

    public ExclusiveTimeline(Action<T, long> add) { _add = add; }

    public int Enter(T owner, long now) {
      Advance(now);
      if (_retired) return -1;
      if (_depth == _stack.Length) Array.Resize(ref _stack, _stack.Length * 2);
      var depth = _depth++;
      _stack[depth] = owner;
      return depth;
    }

    public void Exit(int depth, long now) {
      if (_retired || depth < 0) return;
      Advance(now);
      for (var i = depth; i < _depth; i++) _stack[i] = null;
      _depth = depth;
    }

    public void Advance(long now) {
      if (_retired) return;
      // Each segment belongs only to the innermost scope. A boundary cuts the segment in place,
      // so later finalization cannot charge the previous frame's work to the new frame.
      if (_depth > 0 && now > _last) _add(_stack[_depth - 1], now - _last);
      _last = now;
    }

    public void Retire() {
      _retired = true;
      Array.Clear(_stack, 0, _depth);
      _depth = 0;
    }
  }
}
