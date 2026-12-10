using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Timberborn.CoreUI;
using Timberborn.InputSystem;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace TimberProfiler {
  public readonly struct MethodReading {
    public readonly string Label;
    public readonly string Value;

    public MethodReading(string label, string value) {
      Label = label;
      Value = value;
    }
  }

  public sealed class ProfilerPanel : IUpdatableSingleton, IUnloadableSingleton {
    private readonly Recorder _recorder;
    private readonly PanelStack _panels;
    private readonly InputBlocker _inputBlocker;
    private GameObject _object;
    private ProfilerPanelView _view;
    private float _lastRefresh;
    private bool _visible;

    public ProfilerPanel(Recorder recorder, PanelStack panels, InputBlocker inputBlocker) {
      _recorder = recorder;
      _panels = panels;
      _inputBlocker = inputBlocker;
    }

    public void UpdateSingleton() {
      var keyboard = Keyboard.current;
      if (keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)
          && !keyboard.leftShiftKey.isPressed && !keyboard.rightShiftKey.isPressed
          && keyboard.pKey.wasPressedThisFrame) SetVisible(!_visible);
      if (!_visible || _object == null) return;
      if (_view.Failed) { SetVisible(false); return; }
      var canShow = !_panels.ContainsPanelBlocker();
      if (_object.activeSelf != canShow) _object.SetActive(canShow);
      if (!canShow || Time.unscaledTime - _lastRefresh < 1f) return;
      _lastRefresh = Time.unscaledTime;

      if (!_recorder.IsRecording) {
        var message = _recorder.IsStarting ? "Starting at the next safe tick…" : "Ready to record";
        if (_recorder.LastReportPath != null)
          message += "\nSaved: " + Path.GetFileName(_recorder.LastReportPath);
        _view.SetReadings(message, "", Array.Empty<MethodReading>(), _recorder.RecentFrames(300));
        return;
      }

      var frames = _recorder.RecentFrameSummary;
      var recent = _recorder.RecentFrames(300);
      var recentCount = Math.Min(60, recent.Length);
      double recentTotal = 0;
      for (var i = recent.Length - recentCount; i < recent.Length; i++) recentTotal += recent[i];
      var recentMs = recentCount == 0 ? 0 : recentTotal / recentCount;
      var summary = new StringBuilder();
      summary.Append("Recording ").Append(_recorder.ElapsedSeconds.ToString("F1")).Append(" s   ")
          .Append(_recorder.Frames).AppendLine(" frames");
      summary.Append("Recent ").Append(recentMs.ToString("F1")).Append(" ms / ")
          .Append((recentMs == 0 ? 0 : 1000 / recentMs).ToString("F0"))
          .Append(" FPS   Ticks/s ").AppendLine(_recorder.TicksPerSecond.ToString("F1"));
      summary.Append("Last ").Append(frames.Count).Append("f  P50 ")
          .Append(frames.P50Ms.ToString("F1")).Append("  P99 ")
          .Append(frames.P99Ms.ToString("F1")).Append(" ms   1% low ")
          .Append(FormatLowFps(frames.OnePercentLowFps)).AppendLine(" FPS");
      summary.Append("Recent stutters ").Append(frames.Stutters);
      if (Probes.TooHot.Count > 0) summary.Append("   ").Append(Probes.TooHot.Count).Append(" hot methods skipped");

      var mods = new StringBuilder();
      foreach (var mod in _recorder.ReadMods()) {
        mods.Append(mod.Name).Append("  ").Append(mod.MainMsPerFrame.ToString("F3"))
            .Append(" ms/frame measured");
        if (mod.HotMethods > 0) mods.Append("  (").Append(mod.HotMethods).Append(" unmeasured)");
        mods.AppendLine();
      }
      var methods = Probes.Slots.Where(s => !s.TooHot).OrderByDescending(s => s.MainSelfTicks).Take(20)
          .Select(slot => new MethodReading(slot.Source + "  " + slot.Method.DeclaringType.Name + "." + slot.Method.Name,
              (slot.MainSelfTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, _recorder.Frames))
                  .ToString("F3") + " ms"))
          .ToArray();
      _view.SetReadings(summary.ToString(), mods.ToString(), methods, recent);
    }

    private static string FormatLowFps(double fps) => fps > 0 && fps < 0.1
        ? "<0.1" : fps < 10 ? fps.ToString("F1") : fps.ToString("F0");

    private void SetVisible(bool visible) {
      if (visible && _view != null && _view.Failed) return;
      _visible = visible;
      if (visible && _object == null) {
        _object = new GameObject("TimberProfilerPanel");
        _view = _object.AddComponent<ProfilerPanelView>();
        _view.Recorder = _recorder;
        _view.InputBlocker = _inputBlocker;
      }
      if (_object != null) _object.SetActive(visible);
      if (visible) _lastRefresh = -1000f;
    }

    public void Unload() {
      if (_object != null) Object.Destroy(_object);
      _object = null;
      _view = null;
      _visible = false;
    }
  }

  public sealed class ProfilerPanelView : MonoBehaviour {
    private const int GraphWidth = 300;
    private const int GraphHeight = 72;
    public Recorder Recorder;
    public InputBlocker InputBlocker;
    private string _summary = "Ready to record";
    private string _mods = "";
    private MethodReading[] _methods = Array.Empty<MethodReading>();
    private GUIContent[] _methodNames = Array.Empty<GUIContent>();
    private int _modLines;
    private GUIStyle _methodNameStyle;
    private GUIStyle _methodValueStyle;
    private GUIStyle _methodTooltipStyle;
    private Texture2D _graph;
    private Color32[] _pixels;
    private Rect _rect = new Rect(40, 80, 440, 130);
    private Vector2 _scroll;
    private bool _collapsed;
    private bool _showMethods;
    private bool _inputBlocked;
    private float _graphScale = 33.3f;
    public bool Failed { get; private set; }

    public void SetReadings(string summary, string mods, MethodReading[] methods, float[] frames) {
      _summary = summary;
      _mods = mods;
      _methods = methods;
      _modLines = mods.Count(c => c == '\n');
      _methodNames = methods.Select(method => new GUIContent(method.Label, method.Label)).ToArray();
      try { UpdateGraph(frames); }
      catch (Exception e) { Fail(e); }
    }

    private void Update() {
      var mouse = Mouse.current;
      if (mouse == null) { UnblockInput(); return; }
      var position = mouse.position.ReadValue();
      var overWindow = _rect.Contains(new Vector2(position.x, Screen.height - position.y));
      if (overWindow && !_inputBlocked && InputBlocker != null) {
        InputBlocker.Block();
        _inputBlocked = true;
      } else if (!overWindow) UnblockInput();
    }

    private void OnDisable() => UnblockInput();

    private void UnblockInput() {
      if (!_inputBlocked) return;
      InputBlocker?.Unblock();
      _inputBlocked = false;
    }

    private void OnGUI() {
      _rect.height = _collapsed ? 30 : Recorder.IsRecording ? 420 : 130;
      try {
        if (_methodNameStyle == null) {
          _methodNameStyle = new GUIStyle(GUI.skin.label) { wordWrap = false, clipping = TextClipping.Clip };
          _methodValueStyle = new GUIStyle(_methodNameStyle) { alignment = TextAnchor.MiddleRight };
          _methodTooltipStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 11 };
        }
        _rect = GUI.Window(170629, _rect, DrawWindow, "Timber Profiler");
      }
      catch (Exception e) { Fail(e); }
    }

    private void Fail(Exception e) {
      if (Failed) return;
      Failed = true;
      UnityEngine.Debug.LogError("[TimberProfiler] Panel disabled: " + e);
      enabled = false;
      UnblockInput();
    }

    private void DrawWindow(int id) {
      if (GUI.Button(new Rect(385, 2, 45, 22), _collapsed ? "+" : "−")) _collapsed = !_collapsed;
      if (!_collapsed) {
        if (Recorder.IsRecording) {
          GUI.Label(new Rect(12, 30, 416, 68), _summary);
          if (GUI.Button(new Rect(12, 100, 105, 25), "Overview")) { _showMethods = false; _scroll = Vector2.zero; }
          if (GUI.Button(new Rect(122, 100, 105, 25), "Methods")) { _showMethods = true; _scroll = Vector2.zero; }
          if (_showMethods) {
            DrawMethods(new Rect(12, 132, 416, 198));
            GUI.Label(new Rect(12, 334, 416, 38), GUI.tooltip, _methodTooltipStyle);
          } else {
            GUI.Label(new Rect(12, 130, 416, 20), "Frame time (recent 300 frames)");
            if (_graph != null) GUI.DrawTexture(new Rect(12, 151, 416, 75), _graph);
            GUI.Label(new Rect(12, 229, 416, 18), "Green <16.7  Yellow <33  Red >33 ms   Top "
                + _graphScale.ToString("F0") + " ms");
            GUI.Label(new Rect(12, 248, 416, 20), "Mods — measured main-thread time");
            DrawScroll(_mods, _modLines, new Rect(12, 270, 416, 99));
          }
        } else {
          GUI.Label(new Rect(12, 32, 416, 53), _summary);
        }
        if (GUI.Button(new Rect(12, _rect.height - 42, 170, 30),
            Recorder.IsRecording ? "Stop and save" : Recorder.IsStarting ? "Cancel start" : "Start recording"))
          Recorder.Toggle();
        if (!Recorder.IsRecording && Recorder.LastReportPath != null
            && GUI.Button(new Rect(190, _rect.height - 42, 160, 30), "Copy report path"))
          GUIUtility.systemCopyBuffer = Recorder.LastReportPath;
      }
      GUI.DragWindow(new Rect(0, 0, 380, 28));
    }

    private void DrawScroll(string content, int lines, Rect area) {
      var contentHeight = Math.Max(area.height - 2, lines * 17 + 6);
      _scroll = GUI.BeginScrollView(area, _scroll, new Rect(0, 0, area.width - 18, contentHeight));
      GUI.Label(new Rect(0, 0, area.width - 20, contentHeight), content);
      GUI.EndScrollView();
    }

    private void DrawMethods(Rect area) {
      var contentHeight = Math.Max(area.height - 2, _methods.Length * 19 + 6);
      _scroll = GUI.BeginScrollView(area, _scroll, new Rect(0, 0, area.width - 18, contentHeight));
      for (var i = 0; i < _methods.Length; i++) {
        var y = i * 19;
        GUI.Label(new Rect(0, y, area.width - 105, 18), _methodNames[i], _methodNameStyle);
        GUI.Label(new Rect(area.width - 106, y, 84, 18), _methods[i].Value, _methodValueStyle);
      }
      GUI.EndScrollView();
    }

    private void UpdateGraph(float[] frames) {
      if (_graph == null) {
        _graph = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false);
        _graph.filterMode = FilterMode.Point;
        _pixels = new Color32[GraphWidth * GraphHeight];
      }
      var background = new Color32(28, 32, 36, 255);
      for (var i = 0; i < _pixels.Length; i++) _pixels[i] = background;
      if (frames.Length > 0) {
        var sorted = (float[])frames.Clone();
        Array.Sort(sorted);
        var scale = Mathf.Max(33.3f, sorted[(int)((sorted.Length - 1) * 0.95f)] * 1.5f);
        _graphScale = scale;
        for (var i = 0; i < frames.Length; i++) {
          var x = GraphWidth - frames.Length + i;
          var bar = Mathf.Clamp(Mathf.CeilToInt(frames[i] / scale * GraphHeight), 1, GraphHeight);
          var color = frames[i] > 33.3f ? new Color32(232, 92, 75, 255)
              : frames[i] > 16.7f ? new Color32(230, 190, 82, 255)
              : new Color32(99, 196, 136, 255);
          for (var y = 0; y < bar; y++) _pixels[y * GraphWidth + x] = color;
        }
      }
      _graph.SetPixels32(_pixels);
      _graph.Apply(false);
    }

    private void OnDestroy() {
      UnblockInput();
      if (_graph != null) Destroy(_graph);
    }
  }
}
