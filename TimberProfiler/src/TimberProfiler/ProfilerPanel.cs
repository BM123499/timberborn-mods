using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Timberborn.CoreUI;
using Timberborn.InputSystem;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace TimberProfiler {
  internal readonly struct MethodReading {
    public readonly string Source;
    public readonly string Name;
    public readonly string FullName;
    public readonly string MsText;
    public readonly string CallsText;
    public readonly double MsPerFrame;
    public readonly long Calls;

    public MethodReading(string source, string name, string fullName, double msPerFrame, long calls) {
      Source = source;
      Name = name;
      FullName = fullName;
      MsPerFrame = msPerFrame;
      Calls = calls;
      MsText = msPerFrame.ToString("F3");
      CallsText = calls.ToString();
    }
  }

  internal sealed class PanelSnapshot {
    public bool Recording;
    public bool Starting;
    public string Status = "Ready";
    public string LastReportName;
    public double Fps;
    public double RecentMs;
    public double P50Ms;
    public double P99Ms;
    public double LowFps;
    public double TicksPerSecond;
    public int Stutters;
    public int HotMethods;
    public float[] Frames = Array.Empty<float>();
    public ModReading[] Mods = Array.Empty<ModReading>();
    public MethodReading[] Methods = Array.Empty<MethodReading>();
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
      _view.SetReadings(Snapshot());
    }

    private PanelSnapshot Snapshot() {
      var snapshot = new PanelSnapshot {
        Recording = _recorder.IsRecording,
        Starting = _recorder.IsStarting,
        LastReportName = _recorder.LastReportPath == null ? null : Path.GetFileName(_recorder.LastReportPath)
      };
      if (!snapshot.Recording) {
        snapshot.Status = snapshot.Starting ? "Starting" : "Ready";
        return snapshot;
      }

      var recent = _recorder.RecentFrames(300);
      var stats = _recorder.RecentFrameSummary;
      var count = Math.Min(60, recent.Length);
      double total = 0;
      for (var i = recent.Length - count; i < recent.Length; i++) total += recent[i];
      var recentMs = count == 0 ? 0 : total / count;
      snapshot.Status = "REC " + TimeSpan.FromSeconds(_recorder.ElapsedSeconds).ToString(@"m\:ss");
      snapshot.Fps = recentMs == 0 ? 0 : 1000 / recentMs;
      snapshot.RecentMs = recentMs;
      snapshot.P50Ms = stats.P50Ms;
      snapshot.P99Ms = stats.P99Ms;
      snapshot.LowFps = stats.OnePercentLowFps;
      snapshot.TicksPerSecond = _recorder.TicksPerSecond;
      snapshot.Stutters = stats.Stutters;
      snapshot.HotMethods = Probes.TooHot.Count;
      snapshot.Frames = recent;
      snapshot.Mods = _recorder.ReadSources();
      snapshot.Methods = Probes.Slots.Where(slot => !slot.TooHot && slot.MainSelfTicks > 0)
          .OrderByDescending(slot => slot.MainSelfTicks)
          .Select(slot => new MethodReading(slot.Source,
              slot.Method.DeclaringType.Name + "." + slot.Method.Name,
              slot.Method.DeclaringType.FullName + "." + slot.Method.Name,
              slot.MainSelfTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, _recorder.Frames),
              slot.Calls)).ToArray();
      return snapshot;
    }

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
    private enum Mode { Compact, Expanded, Analyst }
    private const int GraphWidth = 300;
    private const int GraphHeight = 72;
    private static readonly Color32 Ink = new Color32(239, 248, 249, 255);
    private static readonly Color32 Muted = new Color32(164, 185, 190, 255);
    private static readonly Color32 Cyan = new Color32(89, 207, 224, 255);
    private static readonly Color32 Coral = new Color32(242, 112, 96, 255);
    private static readonly Color32 Amber = new Color32(235, 189, 76, 255);
    public Recorder Recorder;
    public InputBlocker InputBlocker;
    private PanelSnapshot _data = new PanelSnapshot();
    private Mode _mode = Mode.Compact;
    private Rect _rect = new Rect(40, 80, 440, 76);
    private Vector2 _expandedScroll;
    private Vector2 _modScroll;
    private Vector2 _methodScroll;
    private bool _groupBySource;
    private MethodReading[] _displayMethods = Array.Empty<MethodReading>();
    private string[] _sourceHeadings = Array.Empty<string>();
    private Texture2D _graph;
    private Color32[] _graphPixels;
    private GUIContent[] _methodContents = Array.Empty<GUIContent>();
    private readonly List<Texture2D> _textures = new List<Texture2D>();
    private GUIStyle _windowStyle;
    private GUIStyle _cardStyle;
    private GUIStyle _buttonStyle;
    private GUIStyle _dangerStyle;
    private GUIStyle _titleStyle;
    private GUIStyle _labelStyle;
    private GUIStyle _mutedStyle;
    private GUIStyle _valueStyle;
    private GUIStyle _rightStyle;
    private GUIStyle _cyanStyle;
    private bool _inputBlocked;
    private float _graphScale = 33.3f;
    public bool Failed { get; private set; }

    internal void SetReadings(PanelSnapshot data) {
      _data = data;
      RebuildMethodRows();
      try { UpdateGraph(data.Frames); }
      catch (Exception e) { Fail(e); }
    }

    private void Update() {
      var mouse = Mouse.current;
      if (mouse == null) { UnblockInput(); return; }
      var position = mouse.position.ReadValue();
      var hovered = _rect.Contains(new Vector2(position.x, Screen.height - position.y));
      if (hovered && !_inputBlocked && InputBlocker != null) {
        InputBlocker.Block();
        _inputBlocked = true;
      } else if (!hovered) UnblockInput();
    }

    private void OnDisable() => UnblockInput();

    private void UnblockInput() {
      if (!_inputBlocked) return;
      InputBlocker?.Unblock();
      _inputBlocked = false;
    }

    private void OnGUI() {
      try {
        if (_windowStyle == null) MakeStyles();
        _rect.width = Mathf.Min(_mode == Mode.Analyst ? 880 : 440, Screen.width - 16);
        _rect.height = Mathf.Min(_mode == Mode.Compact ? 76 : _mode == Mode.Expanded ? 455 : 550,
            Screen.height - 16);
        _rect.x = Mathf.Clamp(_rect.x, 0, Screen.width - _rect.width);
        _rect.y = Mathf.Clamp(_rect.y, 0, Screen.height - _rect.height);
        _rect = GUI.Window(170629, _rect, DrawWindow, "", _windowStyle);
      } catch (Exception e) { Fail(e); }
    }

    private void DrawWindow(int id) {
      if (_mode == Mode.Compact) DrawCompact();
      else if (_mode == Mode.Expanded) DrawExpanded();
      else DrawAnalyst();
      GUI.DragWindow(new Rect(0, 0, _rect.width - (_mode == Mode.Compact ? 200 : 255), 27));
    }

    private void DrawCompact() {
      Label(new Rect(13, 5, 190, 17), "Timber Profiler", _titleStyle);
      Label(new Rect(_rect.width - 190, 5, 105, 17), _data.Status, _data.Recording ? _cyanStyle : _mutedStyle);
      Label(new Rect(13, 27, 58, 28), FormatFps(_data.Fps), _valueStyle);
      Label(new Rect(13, 53, 52, 13), "FPS", _mutedStyle);
      Graph(new Rect(79, 29, _rect.width - 208, 31));
      Label(new Rect(_rect.width - 122, 26, 54, 18), FormatMs(_data.P99Ms), _rightStyle);
      Label(new Rect(_rect.width - 122, 45, 54, 13), "p99 ms", _mutedStyle);
      if (GUI.Button(new Rect(_rect.width - 62, 28, 27, 29), _data.Recording ? "■" : "●", _dangerStyle))
        Recorder.Toggle();
      if (GUI.Button(new Rect(_rect.width - 31, 28, 23, 29), "▾", _buttonStyle)) SetMode(Mode.Expanded);
    }

    private void DrawExpanded() {
      Header(Mode.Compact, Mode.Analyst);
      MetricCards(12, 45, (_rect.width - 33) / 4, 62);
      Label(new Rect(13, 118, 230, 18), "Frame time · recent 300 frames", _titleStyle);
      Graph(new Rect(13, 139, _rect.width - 26, 77));
      Label(new Rect(13, 221, _rect.width - 26, 16),
          "Recent " + FormatMs(_data.RecentMs) + " ms   ·   graph top " + _graphScale.ToString("F0") + " ms",
          _mutedStyle);
      Label(new Rect(13, 243, 300, 18), "Core and mods · measured ms per frame", _titleStyle);
      DrawExpandedMods(new Rect(13, 266, _rect.width - 26, _rect.height - 325));
      Label(new Rect(13, _rect.height - 54, _rect.width - 26, 18),
          !_data.Recording && _data.LastReportName != null ? "Saved: " + _data.LastReportName
              : _data.HotMethods + " hot methods unmeasured   ·   " + _data.Stutters + " recent stutters",
          _data.HotMethods > 0 ? _cyanStyle : _mutedStyle);
      ActionButtons(_rect.height - 34);
    }

    private void DrawAnalyst() {
      Header(Mode.Compact, Mode.Expanded);
      if (_rect.width < 720) {
        MetricCards(12, 45, (_rect.width - 33) / 4, 62);
        Label(new Rect(13, 120, _rect.width - 26, 18), "Frame time · recent 300", _titleStyle);
        Graph(new Rect(13, 141, _rect.width - 26, 72));
        MethodGroupButton(new Rect(_rect.width - 126, 118, 113, 23));
        DrawMethodTable(new Rect(13, 222, _rect.width - 26, _rect.height - 270));
        Label(new Rect(13, _rect.height - 42, _rect.width - 26, 17),
            _data.HotMethods + " hot methods unmeasured", _mutedStyle);
        return;
      }
      var left = Mathf.Min(250, _rect.width * 0.32f);
      var rightX = left + 25;
      var card = (left - 3) / 2;
      Metric(13, 47, card, 54, "FPS", FormatFps(_data.Fps));
      Metric(16 + card, 47, card, 54, "p50", FormatMs(_data.P50Ms));
      Metric(13, 104, card, 54, "p99", FormatMs(_data.P99Ms));
      Metric(16 + card, 104, card, 54, "1% low", FormatLowFps(_data.LowFps));
      Label(new Rect(13, 170, left, 18), "Frame time · recent 300", _titleStyle);
      Graph(new Rect(13, 193, left, 79));
      Label(new Rect(13, 276, left, 16), "Recent " + FormatMs(_data.RecentMs)
          + " ms   ·   top " + _graphScale.ToString("F0") + " ms", _mutedStyle);
      Label(new Rect(13, 304, left, 18), "By source · ms/frame measured", _titleStyle);
      DrawModBars(new Rect(13, 329, left, _rect.height - 383));
      Label(new Rect(rightX, 48, _rect.width - rightX - 14, 23), "Timed methods · main thread", _titleStyle);
      MethodGroupButton(new Rect(_rect.width - 128, 47, 114, 23));
      DrawMethodTable(new Rect(rightX, 77, _rect.width - rightX - 14, _rect.height - 122));
      Label(new Rect(13, _rect.height - 42, _rect.width - 26, 17),
          _data.Stutters + " recent stutters   ·   " + _data.HotMethods
              + " hot methods unmeasured   ·   " + FormatLowFps(_data.LowFps) + " FPS 1% low",
          _mutedStyle);
    }

    private void Header(Mode leftMode, Mode rightMode) {
      Label(new Rect(13, 12, 116, 19), "Timber Profiler", _titleStyle);
      Label(new Rect(130, 13, 60, 18), _data.Status, _data.Recording ? _cyanStyle : _mutedStyle);
      var controlsX = _rect.width - 250;
      if (GUI.Button(new Rect(controlsX, 8, 60, 25), leftMode.ToString(), _buttonStyle)) SetMode(leftMode);
      if (GUI.Button(new Rect(controlsX + 64, 8, 70, 25), rightMode.ToString(), _buttonStyle)) SetMode(rightMode);
      if (GUI.Button(new Rect(controlsX + 138, 8, 102, 25),
          _data.Recording ? "Stop + save" : "Start record", _dangerStyle)) Recorder.Toggle();
    }

    private void MetricCards(float x, float y, float width, float height) {
      Metric(x, y, width, height, "FPS", FormatFps(_data.Fps));
      Metric(x + width + 3, y, width, height, "p99", FormatMs(_data.P99Ms));
      Metric(x + 2 * (width + 3), y, width, height, "1% low", FormatLowFps(_data.LowFps));
      Metric(x + 3 * (width + 3), y, width, height, "Ticks/s", _data.TicksPerSecond.ToString("F1"));
    }

    private void Metric(float x, float y, float width, float height, string name, string value) {
      GUI.Box(new Rect(x, y, width, height), GUIContent.none, _cardStyle);
      Label(new Rect(x + 9, y + 6, width - 18, 16), name, _mutedStyle);
      Label(new Rect(x + 9, y + 24, width - 18, height - 26), value, _valueStyle);
    }

    private void DrawExpandedMods(Rect area) {
      var height = Math.Max(area.height, _data.Mods.Length * 38 + 5);
      _expandedScroll = GUI.BeginScrollView(area, _expandedScroll, new Rect(0, 0, area.width - 18, height));
      var largest = _data.Mods.Length == 0 ? 0 : _data.Mods[0].MainMsPerFrame;
      for (var i = 0; i < _data.Mods.Length; i++) {
        var mod = _data.Mods[i];
        var y = i * 38;
        GUI.Box(new Rect(0, y, area.width - 20, 34), GUIContent.none, _cardStyle);
        Label(new Rect(9, y + 3, area.width - 145, 18), mod.Name, _titleStyle);
        Label(new Rect(area.width - 126, y + 3, 106, 18), mod.MainMsPerFrame.ToString("F3"), _rightStyle);
        if (largest > 0) GUI.DrawTexture(new Rect(9, y + 27,
            (area.width - 38) * (float)(mod.MainMsPerFrame / largest), 3), _cyanTexture);
      }
      GUI.EndScrollView();
    }

    private void DrawModBars(Rect area) {
      var height = Math.Max(area.height, _data.Mods.Length * 34 + 5);
      _modScroll = GUI.BeginScrollView(area, _modScroll, new Rect(0, 0, area.width - 18, height));
      var largest = _data.Mods.Length == 0 ? 0 : _data.Mods[0].MainMsPerFrame;
      for (var i = 0; i < _data.Mods.Length; i++) {
        var mod = _data.Mods[i];
        var y = i * 34;
        Label(new Rect(0, y, area.width - 75, 17), mod.Name, _labelStyle);
        Label(new Rect(area.width - 76, y, 56, 17), mod.MainMsPerFrame.ToString("F3"), _rightStyle);
        GUI.Box(new Rect(0, y + 20, area.width - 20, 4), GUIContent.none, _cardStyle);
        if (largest > 0) GUI.DrawTexture(new Rect(0, y + 20,
            (area.width - 20) * (float)(mod.MainMsPerFrame / largest), 4), _cyanTexture);
      }
      GUI.EndScrollView();
    }

    private Texture2D _cyanTexture;

    private void MethodGroupButton(Rect area) {
      if (GUI.Button(area, _groupBySource ? "Grouped by source" : "Group by source", _buttonStyle)) {
        _groupBySource = !_groupBySource;
        _methodScroll = Vector2.zero;
        RebuildMethodRows();
      }
    }

    private void RebuildMethodRows() {
      if (!_groupBySource) {
        _displayMethods = _data.Methods;
        _sourceHeadings = new string[_displayMethods.Length];
      } else {
        var methods = new List<MethodReading>();
        var headings = new List<string>();
        foreach (var group in _data.Methods.GroupBy(method => method.Source)
            .OrderByDescending(group => group.Sum(method => method.MsPerFrame))) {
          methods.Add(default);
          headings.Add(group.Key + "  ·  " + group.Count() + " methods");
          foreach (var method in group) {
            methods.Add(method);
            headings.Add(null);
          }
        }
        _displayMethods = methods.ToArray();
        _sourceHeadings = headings.ToArray();
      }
      _methodContents = _displayMethods.Select(method =>
          new GUIContent(method.Name, method.FullName)).ToArray();
    }

    private void DrawMethodTable(Rect area) {
      var sourceWidth = 100f;
      var timeWidth = 82f;
      var callsWidth = 62f;
      var nameWidth = area.width - sourceWidth - timeWidth - callsWidth - 20;
      Label(new Rect(area.x, area.y, sourceWidth, 20), "SOURCE", _mutedStyle);
      Label(new Rect(area.x + sourceWidth, area.y, nameWidth, 20), "METHOD", _mutedStyle);
      Label(new Rect(area.x + sourceWidth + nameWidth, area.y, timeWidth, 20), "MS/FRAME", _mutedStyle);
      Label(new Rect(area.x + sourceWidth + nameWidth + timeWidth, area.y, callsWidth, 20), "CALLS", _mutedStyle);
      var listArea = new Rect(area.x, area.y + 24, area.width, area.height - 24);
      var contentHeight = Math.Max(listArea.height, _displayMethods.Length * 22 + 5);
      _methodScroll = GUI.BeginScrollView(listArea, _methodScroll, new Rect(0, 0, area.width - 18, contentHeight));
      var first = Math.Max(0, Mathf.FloorToInt(_methodScroll.y / 22) - 1);
      var last = Math.Min(_displayMethods.Length, Mathf.CeilToInt((_methodScroll.y + listArea.height) / 22) + 1);
      for (var i = first; i < last; i++) {
        var y = i * 22;
        if (_sourceHeadings[i] != null) {
          GUI.Box(new Rect(0, y, area.width - 20, 22), GUIContent.none, _cardStyle);
          Label(new Rect(5, y + 2, area.width - 30, 18), _sourceHeadings[i], _cyanStyle);
          continue;
        }
        var method = _displayMethods[i];
        if (i % 2 == 0) GUI.Box(new Rect(0, y, area.width - 20, 22), GUIContent.none, _cardStyle);
        Label(new Rect(5, y + 2, sourceWidth - 5, 18), _groupBySource ? "" : method.Source,
            method.Source == SourceMap.CoreSource ? _mutedStyle : _cyanStyle);
        GUI.Label(new Rect(sourceWidth, y + 2, nameWidth - 8, 18), _methodContents[i], _labelStyle);
        Label(new Rect(sourceWidth + nameWidth, y + 2, timeWidth - 4, 18),
            method.MsText, _rightStyle);
        Label(new Rect(sourceWidth + nameWidth + timeWidth, y + 2, callsWidth - 5, 18),
            method.CallsText, _rightStyle);
      }
      GUI.EndScrollView();
    }

    private void ActionButtons(float y) {
      if (GUI.Button(new Rect(13, y, _rect.width - 125, 29),
          _data.Recording ? "Stop and save" : _data.Starting ? "Cancel start" : "Start recording",
          _dangerStyle)) Recorder.Toggle();
      var canCopy = !_data.Recording && Recorder.LastReportPath != null;
      if (GUI.Button(new Rect(_rect.width - 106, y, 93, 29), canCopy ? "Copy path" : "Debug view", _buttonStyle)) {
        if (canCopy) GUIUtility.systemCopyBuffer = Recorder.LastReportPath;
        else SetMode(Mode.Analyst);
      }
    }

    private void SetMode(Mode mode) {
      _mode = mode;
      _expandedScroll = _modScroll = _methodScroll = Vector2.zero;
    }

    private void Graph(Rect area) {
      GUI.Box(area, GUIContent.none, _cardStyle);
      if (_graph != null) GUI.DrawTexture(new Rect(area.x + 3, area.y + 3,
          area.width - 6, area.height - 6), _graph);
    }

    private static string FormatFps(double value) => value <= 0 ? "—" : value.ToString("F0");
    private static string FormatMs(double value) => value <= 0 ? "—" : value.ToString("F1");
    private static string FormatLowFps(double value) => value > 0 && value < 0.1 ? "<0.1"
        : value <= 0 ? "—" : value < 10 ? value.ToString("F1") : value.ToString("F0");

    private void Label(Rect rect, string value, GUIStyle style) => GUI.Label(rect, value, style);

    private void UpdateGraph(float[] frames) {
      if (_graph == null) {
        _graph = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false);
        _graph.filterMode = FilterMode.Point;
        _graphPixels = new Color32[GraphWidth * GraphHeight];
      }
      var background = new Color32(20, 27, 29, 255);
      for (var i = 0; i < _graphPixels.Length; i++) _graphPixels[i] = background;
      if (frames.Length > 0) {
        var sorted = (float[])frames.Clone();
        Array.Sort(sorted);
        _graphScale = Mathf.Max(33.3f, sorted[(int)((sorted.Length - 1) * 0.95f)] * 1.5f);
        for (var i = 0; i < frames.Length; i++) {
          var x = GraphWidth - frames.Length + i;
          var bar = Mathf.Clamp(Mathf.CeilToInt(frames[i] / _graphScale * GraphHeight), 1, GraphHeight);
          var color = frames[i] > 33.3f ? Coral : frames[i] > 16.7f ? Amber : Cyan;
          for (var y = 0; y < bar; y++) _graphPixels[y * GraphWidth + x] = color;
        }
      }
      _graph.SetPixels32(_graphPixels);
      _graph.Apply(false);
    }

    private void MakeStyles() {
      _windowStyle = Surface(new Color32(23, 29, 32, 244));
      _cardStyle = Surface(new Color32(35, 45, 49, 255));
      _buttonStyle = Button(new Color32(52, 65, 69, 255), new Color32(68, 85, 88, 255), Ink);
      _dangerStyle = Button(Coral, new Color32(255, 139, 120, 255), new Color32(22, 29, 31, 255));
      _titleStyle = TextStyle(13, FontStyle.Bold, Ink);
      _labelStyle = TextStyle(12, FontStyle.Normal, Ink);
      _mutedStyle = TextStyle(11, FontStyle.Normal, Muted);
      _valueStyle = TextStyle(22, FontStyle.Bold, Ink);
      _rightStyle = TextStyle(12, FontStyle.Bold, Ink);
      _rightStyle.alignment = TextAnchor.MiddleRight;
      _cyanStyle = TextStyle(11, FontStyle.Bold, Cyan);
      _cyanTexture = Solid(Cyan);
    }

    private GUIStyle Surface(Color32 color) {
      var style = new GUIStyle(GUI.skin.box) { border = new RectOffset(7, 7, 7, 7), padding = new RectOffset() };
      style.normal.background = Rounded(color);
      return style;
    }

    private GUIStyle Button(Color32 color, Color32 hover, Color32 textColor) {
      var style = new GUIStyle(GUI.skin.button) {
        border = new RectOffset(4, 4, 4, 4), alignment = TextAnchor.MiddleCenter,
        fontSize = 11, fontStyle = FontStyle.Bold
      };
      style.normal.background = Rounded(color, 3);
      style.hover.background = Rounded(hover, 3);
      style.active.background = Rounded(hover, 3);
      style.normal.textColor = textColor;
      style.hover.textColor = textColor;
      style.active.textColor = textColor;
      return style;
    }

    private static GUIStyle TextStyle(int size, FontStyle weight, Color32 color) {
      var style = new GUIStyle(GUI.skin.label) {
        fontSize = size, fontStyle = weight, wordWrap = false,
        clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft
      };
      style.normal.textColor = color;
      return style;
    }

    private Texture2D Solid(Color32 color) {
      var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
      texture.SetPixel(0, 0, color);
      texture.Apply(false);
      _textures.Add(texture);
      return texture;
    }

    private Texture2D Rounded(Color32 color, int radius = 5) {
      const int size = 16;
      var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
      var pixels = new Color32[size * size];
      for (var y = 0; y < size; y++) {
        for (var x = 0; x < size; x++) {
          var cx = x < radius ? radius - x : x >= size - radius ? x - (size - radius - 1) : 0;
          var cy = y < radius ? radius - y : y >= size - radius ? y - (size - radius - 1) : 0;
          pixels[y * size + x] = cx * cx + cy * cy > radius * radius
              ? new Color32(0, 0, 0, 0) : color;
        }
      }
      texture.SetPixels32(pixels);
      texture.Apply(false);
      texture.filterMode = FilterMode.Point;
      _textures.Add(texture);
      return texture;
    }

    private void Fail(Exception e) {
      if (Failed) return;
      Failed = true;
      UnityEngine.Debug.LogError("[TimberProfiler] Panel disabled: " + e);
      enabled = false;
      UnblockInput();
    }

    private void OnDestroy() {
      UnblockInput();
      if (_graph != null) Destroy(_graph);
      foreach (var texture in _textures) if (texture != null) Destroy(texture);
    }
  }
}
