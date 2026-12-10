using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using TimberProfiler.Settings;
using UnityEngine;

namespace TimberProfiler {
  /// <summary>
  /// "Run one tick after loading": one full game tick (the game's <see cref="Ticker.TickOnce"/>, paused or not) once
  /// the save has loaded; with "Record when a save loads" it waits for the recording, so the tick is measured.
  /// </summary>
  public sealed class LoadTick : IUpdatableSingleton {
    /// <summary>Frames to wait for an automatic recording before ticking anyway (its start can fail).</summary>
    private const int MaxWaitFrames = 600;

    private readonly Ticker _ticker;
    private readonly RecordingSection _settings;
    private readonly Recorder _recorder;
    private bool _done;
    private int _waited;

    public LoadTick(Ticker ticker, RecordingSection settings, Recorder recorder) {
      _ticker = ticker;
      _settings = settings;
      _recorder = recorder;
    }

    public void UpdateSingleton() {
      if (_done) return;
      if (!_settings.TickOnLoad.Value) {
        _done = true;
        return;
      }
      if (_settings.AutoRecordOnLoad.Value && !_recorder.IsRecording && ++_waited < MaxWaitFrames) return;
      _done = true;
      _ticker.TickOnce();
      Debug.Log("[TimberProfiler] Ran one tick after loading" + (_recorder.IsRecording ? " (recorded)" : ""));
    }
  }
}
