using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using TimberProfiler.Settings;
using UnityEngine;

namespace TimberProfiler {
  /// <summary>Starts timing hooks, then ticks a newly loaded colony once, even while paused.</summary>
  public sealed class LoadTick : IUpdatableSingleton {
    /// <summary>Stop waiting if hook installation or automatic recording fails.</summary>
    private const int MaxWaitFrames = 600;

    private readonly Ticker _ticker;
    private readonly RecordingSection _recordingSettings;
    private readonly AdvancedTimingSection _timingSettings;
    private readonly Recorder _recorder;
    private bool _done;
    private bool _requested;
    private bool _ticked;
    private int _waited;
    private long _tickFrame;

    public LoadTick(Ticker ticker, RecordingSection recordingSettings,
        AdvancedTimingSection timingSettings, Recorder recorder) {
      _ticker = ticker;
      _recordingSettings = recordingSettings;
      _timingSettings = timingSettings;
      _recorder = recorder;
    }

    public void UpdateSingleton() {
      if (_done) return;
      if (_ticked) {
        // Keep the hooks until LateUpdate samples the frame containing TickOnce.
        if (_recorder.IsRecording && _recorder.Frames <= _tickFrame) return;
        _recorder.ReleaseLoadHook();
        _done = true;
        return;
      }
      if (_recordingSettings.CaptureMode.Value == "Frame only" || !_timingSettings.HookOnLoad.Value) {
        _recorder.ReleaseLoadHook();
        _done = true;
        return;
      }
      if (!_recordingSettings.AutoRecordOnLoad.Value && !_requested) {
        _recorder.RequestLoadHook();
        _requested = true;
      }
      var ready = _recordingSettings.AutoRecordOnLoad.Value ? _recorder.SavesReport : _recorder.IsRecording;
      if (!ready) {
        if (++_waited < MaxWaitFrames) return;
        _recorder.ReleaseLoadHook();
        _done = true;
        Debug.LogWarning("[TimberProfiler] Skipped load tick because timing hooks did not start");
        return;
      }
      _tickFrame = _recorder.Frames;
      try {
        _ticker.TickOnce();
        _ticked = true;
        Debug.Log("[TimberProfiler] Ran one measured tick after save load"
            + (_recorder.SavesReport ? " (recorded)" : ""));
      } catch {
        _recorder.ReleaseLoadHook();
        _done = true;
        throw;
      }
    }
  }
}
