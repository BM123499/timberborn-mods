using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace TimberProfiler {
  public sealed class ProfilerPanel : IUpdatableSingleton, IUnloadableSingleton {
    private readonly Recorder _recorder;
    private GameObject _object;
    private ProfilerPanelView _view;
    private float _lastRefresh;
    private bool _visible;

    public ProfilerPanel(Recorder recorder) { _recorder = recorder; }

    public void UpdateSingleton() {
      var keyboard = Keyboard.current;
      if (keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)
          && !keyboard.leftShiftKey.isPressed && !keyboard.rightShiftKey.isPressed
          && keyboard.pKey.wasPressedThisFrame) SetVisible(!_visible);
      if (!_visible || Time.unscaledTime - _lastRefresh < 1f) return;
      _lastRefresh = Time.unscaledTime;
      var text = new StringBuilder();
      if (_recorder.IsRecording) {
        var frames = _recorder.CurrentFrames;
        text.AppendLine("Recording  " + _recorder.ElapsedSeconds.ToString("F1") + " s");
        text.AppendLine("Frames " + _recorder.Frames + "   Average " + _recorder.AverageFrameMs.ToString("F2") + " ms");
        text.AppendLine("P50 " + frames.P50Ms.ToString("F1") + "  P99 " + frames.P99Ms.ToString("F1")
            + " ms   1% low " + frames.OnePercentLowFps.ToString("F0") + " FPS");
        text.AppendLine("Ticks/s " + _recorder.TicksPerSecond.ToString("F1"));
        if (Probes.TooHot.Count > 0) text.AppendLine(Probes.TooHot.Count + " hot methods unmeasured");
        text.AppendLine("Observed main CPU self ms/frame");
        foreach (var slot in Probes.Slots.Where(s => !s.TooHot).OrderByDescending(s => s.MainSelfTicks).Take(8)) {
          text.AppendLine(slot.Source + "  " + slot.Method.DeclaringType.Name + "." + slot.Method.Name
              + "  " + (slot.MainSelfTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, _recorder.Frames)).ToString("F2") + " ms");
        }
      } else {
        text.AppendLine(_recorder.IsStarting ? "Starting at the next safe tick…" : "Ready to record");
      }
      _view.Text = text.ToString();
    }

    private void SetVisible(bool visible) {
      _visible = visible;
      if (visible && _object == null) {
        _object = new GameObject("TimberProfilerPanel");
        _view = _object.AddComponent<ProfilerPanelView>();
        _view.Recorder = _recorder;
      }
      if (_object != null) _object.SetActive(visible);
    }

    public void Unload() {
      if (_object != null) Object.Destroy(_object);
      _object = null;
      _view = null;
    }
  }

  public sealed class ProfilerPanelView : MonoBehaviour {
    public Recorder Recorder;
    public string Text = "Ready";
    private Rect _rect = new Rect(40, 80, 440, 110);
    private bool _collapsed;

    private void OnGUI() {
      _rect.height = _collapsed ? 30 : Recorder.IsRecording ? 330 : 110;
      try { _rect = GUI.Window(170629, _rect, DrawWindow, "Timber Profiler"); }
      catch (Exception e) {
        UnityEngine.Debug.LogError("[TimberProfiler] Panel disabled: " + e);
        enabled = false;
      }
    }

    private void DrawWindow(int id) {
      if (GUI.Button(new Rect(385, 2, 45, 22), _collapsed ? "+" : "−")) _collapsed = !_collapsed;
      if (!_collapsed) {
        GUI.Label(new Rect(12, 32, 415, _rect.height - 85), Text);
        if (GUI.Button(new Rect(12, _rect.height - 42, 170, 30),
            Recorder.IsRecording ? "Stop and save" : Recorder.IsStarting ? "Cancel start" : "Start recording")) Recorder.Toggle();
      }
      GUI.DragWindow(new Rect(0, 0, 380, 28));
    }
  }
}
