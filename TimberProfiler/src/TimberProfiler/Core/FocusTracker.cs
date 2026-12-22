using System;

namespace TimberProfiler.Core {
  // Counts regular background frames, but excludes a long period with no frames while unfocused.
  internal sealed class FocusTracker {
    private readonly long _pauseThreshold;
    private long _focusLostAt;
    private long _excludedTicks;
    private long _backgroundFrames;

    public FocusTracker(long timerFrequency) {
      if (timerFrequency <= 0) throw new ArgumentOutOfRangeException(nameof(timerFrequency));
      _pauseThreshold = timerFrequency * 5;
    }

    public void Reset(bool focused, long start) {
      _focusLostAt = focused ? 0 : start;
      _excludedTicks = 0;
      _backgroundFrames = 0;
    }

    // Returns true when the recorder should reset its frame timer.
    public bool SetFocus(bool focused, long now, long lastFrameAt, long ticksSinceLastFrame) {
      if (!focused && _focusLostAt == 0) {
        _focusLostAt = now;
        _backgroundFrames = 0;
        return false;
      }
      if (!focused || _focusLostAt == 0) return false;
      var gapStart = _backgroundFrames == 0 ? _focusLostAt : lastFrameAt;
      var paused = ticksSinceLastFrame == 0
          && (_backgroundFrames == 0 || (gapStart != 0 && now - gapStart > _pauseThreshold));
      if (paused && gapStart != 0) _excludedTicks += Math.Max(0, now - gapStart);
      _focusLostAt = 0;
      _backgroundFrames = 0;
      return paused;
    }

    // Returns true when this frame follows an unfocused pause and must be discarded.
    public bool BeforeFrame(long now, long lastFrameAt, long ticksSinceLastFrame) {
      if (_focusLostAt == 0) return false;
      var gapStart = _backgroundFrames == 0 ? _focusLostAt : lastFrameAt;
      var paused = ticksSinceLastFrame == 0 && gapStart != 0 && now - gapStart > _pauseThreshold;
      if (paused) _excludedTicks += now - gapStart;
      _backgroundFrames++;
      return paused;
    }

    public long ActiveTicks(long start, long now, long lastFrameAt, long ticksSinceLastFrame) {
      return Math.Max(0, now - start - ExcludedTicks(now, lastFrameAt, ticksSinceLastFrame));
    }

    public long ExcludedTicks(long now, long lastFrameAt, long ticksSinceLastFrame) {
      var ongoing = 0L;
      if (_focusLostAt != 0) {
        var gapStart = _backgroundFrames == 0 ? _focusLostAt : lastFrameAt;
        if (ticksSinceLastFrame == 0 && gapStart != 0
            && (_backgroundFrames == 0 || now - gapStart > _pauseThreshold))
          ongoing = Math.Max(0, now - gapStart);
      }
      return _excludedTicks + ongoing;
    }
  }
}
