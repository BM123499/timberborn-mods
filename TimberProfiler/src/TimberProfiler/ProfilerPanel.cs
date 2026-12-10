using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Timberborn.CoreUI;
using Timberborn.InputSystem;
using Timberborn.SingletonSystem;
using TimberProfiler.Settings;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace TimberProfiler {
  internal readonly struct MethodReading {
    public readonly string Source;
    public readonly string Name;
    public readonly string FullName;
    public readonly string Key;
    public readonly string Category;
    public readonly string Subcategory;
    public readonly string Kind;
    public readonly string PatchTargets;
    public readonly string MsText;
    public readonly string CallsText;
    public readonly double MsPerFrame;
    public readonly long Calls;
    public readonly bool Unmeasured;
    public readonly bool Patch;
    public readonly double WorkerMs;

    public MethodReading(Probes.Slot slot, long frames) {
      var method = slot.Method;
      var source = slot.Source;
      var name = method.DeclaringType.Name + "." + method.Name;
      var fullName = method.DeclaringType.FullName + "." + method.Name;
      var msPerFrame = slot.TooHot ? 0
          : slot.MainSelfTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, frames);
      var calls = slot.Calls;
      Source = source;
      Name = name;
      FullName = fullName;
      Key = method.Module.ModuleVersionId.ToString("N") + ":" + method.MetadataToken.ToString("X8");
      Category = CategoryFor(source, fullName);
      Subcategory = SubcategoryFor(source, fullName);
      Kind = slot.MethodKind.ToString();
      PatchTargets = slot.PatchedMethods == null ? "—" : string.Join(", ", slot.PatchedMethods
          .Take(2).Select(target => target.DeclaringType?.Name + "." + target.Name));
      MsPerFrame = msPerFrame;
      Calls = calls;
      Unmeasured = slot.TooHot;
      Patch = slot.IsPatchCode || slot.MethodKind == Probes.Kind.PatchedMethod;
      WorkerMs = Math.Max(0, slot.SelfTicks - slot.MainSelfTicks) * 1000.0 / Stopwatch.Frequency;
      MsText = slot.TooHot ? "—" : msPerFrame.ToString("F3");
      CallsText = calls.ToString();
    }

    private static string CategoryFor(string source, string name) {
      if (source != "Game") return "Mod systems";
      if (name.IndexOf("Beaver", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Animator", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Walker", StringComparison.OrdinalIgnoreCase) >= 0) return "Beavers";
      if (name.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Soil", StringComparison.OrdinalIgnoreCase) >= 0) return "Water and soil";
      if (name.IndexOf("Sound", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Camera", StringComparison.OrdinalIgnoreCase) >= 0) return "Sound and camera";
      if (name.IndexOf("Panel", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("UISystem", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Input", StringComparison.OrdinalIgnoreCase) >= 0) return "Interface";
      return "Game systems";
    }

    private static string SubcategoryFor(string source, string name) {
      if (source != "Game") return name.IndexOf("Visual", StringComparison.OrdinalIgnoreCase) >= 0
          ? source + " · Visuals" : source;
      if (name.IndexOf("Move", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Walk", StringComparison.OrdinalIgnoreCase) >= 0) return "Movement";
      if (name.IndexOf("Animat", StringComparison.OrdinalIgnoreCase) >= 0) return "Animation";
      if (name.IndexOf("Behav", StringComparison.OrdinalIgnoreCase) >= 0) return "Behavior";
      return "Other";
    }
  }

  internal sealed class PanelSnapshot {
    public bool Recording;
    public string DeepMod;
    public bool Starting;
    public string Status = "Ready";
    public string LastReportName;
    public double Fps;
    public double RecentMs;
    public double P50Ms;
    public double P99Ms;
    public double LowFps;
    public double TicksPerSecond;
    public long FramesRecorded;
    public long TicksRecorded;
    public double AverageFrameMs;
    public int Stutters;
    public int HotMethods;
    public double ParallelWaitMsPerFrame;
    public DiagnosticsSnapshot Diagnostics = new DiagnosticsSnapshot();
    public float[] Frames = Array.Empty<float>();
    public ModReading[] Mods = Array.Empty<ModReading>();
    public MethodReading[] Methods = Array.Empty<MethodReading>();
    public ModMetric[] ModMetrics = Array.Empty<ModMetric>();
  }

  public sealed class ProfilerPanel : IUpdatableSingleton, IUnloadableSingleton {
    private readonly Recorder _recorder;
    private readonly PanelStack _panels;
    private readonly InputBlocker _inputBlocker;
    private readonly RecordingSection _settings;
    private GameObject _object;
    private ProfilerPanelView _view;
    private float _lastRefresh;
    private bool _visible;
    private bool _checkShowAtStart = true;

    public ProfilerPanel(Recorder recorder, PanelStack panels, InputBlocker inputBlocker,
        RecordingSection settings) {
      _recorder = recorder;
      _panels = panels;
      _inputBlocker = inputBlocker;
      _settings = settings;
    }

    public void UpdateSingleton() {
      if (_checkShowAtStart) {
        _checkShowAtStart = false;
        if (_settings.ShowPanelAtStart.Value) SetVisible(true);
      }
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
        DeepMod = _recorder.IsRecording ? _recorder.DeepMod : null,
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
      snapshot.FramesRecorded = _recorder.Frames;
      snapshot.TicksRecorded = _recorder.TicksRecorded;
      snapshot.AverageFrameMs = _recorder.AverageFrameMs;
      snapshot.Stutters = stats.Stutters;
      snapshot.HotMethods = Probes.TooHot.Count;
      snapshot.ParallelWaitMsPerFrame = _recorder.ParallelWaitMsPerFrame;
      snapshot.Diagnostics = _recorder.ReadDiagnostics();
      snapshot.Frames = recent;
      snapshot.Mods = _recorder.ReadSources();
      snapshot.Methods = Probes.Slots.Where(slot => slot.TooHot || slot.MainSelfTicks > 0)
          .OrderByDescending(slot => slot.MainSelfTicks)
          .Select(slot => new MethodReading(slot, _recorder.Frames)).ToArray();
      snapshot.ModMetrics = _recorder.ReadModMetrics();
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
        _view.Settings = _settings;
      }
      if (_object != null) _object.SetActive(visible);
      if (visible) _lastRefresh = -1000f;
    }

    public void ToggleVisible() { SetVisible(!_visible); }

    public void Unload() {
      if (_object != null) Object.Destroy(_object);
      _object = null;
      _view = null;
      _visible = false;
    }
  }

  public sealed class ProfilerPanelView : MonoBehaviour {
    private enum Mode { Compact, Expanded, Analyst }
    private enum AnalystTab { Methods, System, Colony, ModMetrics }
    private enum GroupMode { Category, Source, None }
    private enum RunFilter { All, EveryFrame, EveryTick, Patches }
    private const int GraphWidth = 300;
    private const int GraphHeight = 72;
    private static readonly Color32 Ink = new Color32(239, 248, 249, 255);
    private static readonly Color32 Muted = new Color32(164, 185, 190, 255);
    private static readonly Color32 Cyan = new Color32(89, 207, 224, 255);
    private static readonly Color32 Coral = new Color32(242, 112, 96, 255);
    private static readonly Color32 Amber = new Color32(235, 189, 76, 255);
    public Recorder Recorder;
    public InputBlocker InputBlocker;
    public RecordingSection Settings;
    private PanelSnapshot _data = new PanelSnapshot();
    private Mode _mode = Mode.Compact;
    private Rect _rect = new Rect(40, 80, 440, 76);
    private Vector2 _expandedScroll;
    private Vector2 _modScroll;
    private Vector2 _methodScroll;
    private Vector2 _diagnosticsScroll;
    private GroupMode _groupMode = GroupMode.Category;
    private AnalystTab _analystTab;
    private RunFilter _runFilter;
    private bool _showTinyMods;
    private string _selectedMethod;
    private bool _hasSelection;
    private readonly HashSet<string> _collapsedGroups = new HashSet<string>();
    private MethodReading[] _displayMethods = Array.Empty<MethodReading>();
    private string[] _groupHeadings = Array.Empty<string>();
    private int[] _rowDepth = Array.Empty<int>();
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
    private bool _graphShowingRecording;
    private float _panelSampleStart;
    private int _panelFrames;
    private long _panelDrawTicks;
    private double _panelDrawMsPerFrame;
    private double _observedFps;
    public bool Failed { get; private set; }

    private void Awake() {
      _rect.x = PlayerPrefs.GetFloat("TimberProfiler.Panel.X", 40);
      _rect.y = PlayerPrefs.GetFloat("TimberProfiler.Panel.Y", 80);
      _mode = (Mode)Mathf.Clamp(PlayerPrefs.GetInt("TimberProfiler.Panel.Mode", 0), 0, 2);
      _groupMode = (GroupMode)Mathf.Clamp(PlayerPrefs.GetInt("TimberProfiler.Panel.Group", 0), 0, 2);
      _analystTab = (AnalystTab)Mathf.Clamp(PlayerPrefs.GetInt("TimberProfiler.Panel.AnalystTab", 0), 0, 3);
      _showTinyMods = PlayerPrefs.GetInt("TimberProfiler.Panel.ShowTiny", 0) != 0;
      foreach (var key in PlayerPrefs.GetString("TimberProfiler.Panel.Collapsed", "")
          .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)) _collapsedGroups.Add(key);
    }

    internal void SetReadings(PanelSnapshot data) {
      _data = data;
      _hasSelection = _selectedMethod != null
          && data.Methods.Any(method => method.Key == _selectedMethod);
      RebuildMethodRows();
      try {
        if (Settings.ShowFrameGraph.Value && (data.Recording || _graphShowingRecording))
          UpdateGraph(data.Frames);
        _graphShowingRecording = Settings.ShowFrameGraph.Value && data.Recording;
      }
      catch (Exception e) { Fail(e); }
    }

    private void Update() {
      if (_panelSampleStart <= 0) _panelSampleStart = Time.unscaledTime;
      _panelFrames++;
      var elapsed = Time.unscaledTime - _panelSampleStart;
      if (elapsed >= 3f) {
        _panelDrawMsPerFrame = _panelFrames == 0 ? 0
            : _panelDrawTicks * 1000.0 / Stopwatch.Frequency / _panelFrames;
        _observedFps = _panelFrames / elapsed;
        _panelFrames = 0;
        _panelDrawTicks = 0;
        _panelSampleStart = Time.unscaledTime;
      }
      var mouse = Mouse.current;
      if (mouse == null) { UnblockInput(); return; }
      var position = mouse.position.ReadValue();
      var hovered = _rect.Contains(new Vector2(position.x, Screen.height - position.y));
      if (hovered && !_inputBlocked && InputBlocker != null) {
        InputBlocker.Block();
        _inputBlocked = true;
      } else if (!hovered) UnblockInput();
    }

    private void OnDisable() {
      SaveLayout();
      UnblockInput();
    }

    private void SaveLayout() {
      var collapsed = string.Join("\n", _collapsedGroups);
      if (Mathf.Abs(PlayerPrefs.GetFloat("TimberProfiler.Panel.X", 40) - _rect.x) < 0.5f
          && Mathf.Abs(PlayerPrefs.GetFloat("TimberProfiler.Panel.Y", 80) - _rect.y) < 0.5f
          && PlayerPrefs.GetInt("TimberProfiler.Panel.Mode", 0) == (int)_mode
          && PlayerPrefs.GetInt("TimberProfiler.Panel.Group", 0) == (int)_groupMode
          && PlayerPrefs.GetInt("TimberProfiler.Panel.AnalystTab", 0) == (int)_analystTab
          && PlayerPrefs.GetInt("TimberProfiler.Panel.ShowTiny", 0) == (_showTinyMods ? 1 : 0)
          && PlayerPrefs.GetString("TimberProfiler.Panel.Collapsed", "") == collapsed) return;
      PlayerPrefs.SetFloat("TimberProfiler.Panel.X", _rect.x);
      PlayerPrefs.SetFloat("TimberProfiler.Panel.Y", _rect.y);
      PlayerPrefs.SetInt("TimberProfiler.Panel.Mode", (int)_mode);
      PlayerPrefs.SetInt("TimberProfiler.Panel.Group", (int)_groupMode);
      PlayerPrefs.SetInt("TimberProfiler.Panel.AnalystTab", (int)_analystTab);
      PlayerPrefs.SetInt("TimberProfiler.Panel.ShowTiny", _showTinyMods ? 1 : 0);
      PlayerPrefs.SetString("TimberProfiler.Panel.Collapsed", collapsed);
      PlayerPrefs.Save();
    }

    private void UnblockInput() {
      if (!_inputBlocked) return;
      InputBlocker?.Unblock();
      _inputBlocked = false;
    }

    private void OnGUI() {
      var started = Stopwatch.GetTimestamp();
      try {
        if (_windowStyle == null) MakeStyles();
        _rect.width = Mathf.Min(_mode == Mode.Analyst ? 880 : _mode == Mode.Expanded ? 540 : 440,
            Screen.width - 16);
        var expandedHeight = !Settings.ShowFrameGraph.Value && !Settings.ShowSources.Value ? 180
            : !Settings.ShowSources.Value ? 300 : !Settings.ShowFrameGraph.Value ? 420 : 545;
        _rect.height = Mathf.Min(_mode == Mode.Compact ? 76 : _mode == Mode.Expanded ? expandedHeight : 600,
            Screen.height - 16);
        _rect.x = Mathf.Clamp(_rect.x, 0, Screen.width - _rect.width);
        _rect.y = Mathf.Clamp(_rect.y, 0, Screen.height - _rect.height);
        _rect = GUI.Window(170629, _rect, DrawWindow, "", _windowStyle);
      } catch (Exception e) { Fail(e); }
      finally { _panelDrawTicks += Stopwatch.GetTimestamp() - started; }
    }

    private void DrawWindow(int id) {
      if (_mode == Mode.Compact) DrawCompact();
      else if (_mode == Mode.Expanded) DrawExpanded();
      else DrawAnalyst();
      GUI.DragWindow(new Rect(0, 0, _rect.width - (_mode == Mode.Compact ? 200 : 255), 27));
    }

    private void DrawCompact() {
      Label(new Rect(13, 5, 190, 17), "Timber Profiler", _titleStyle);
      Label(new Rect(_rect.width - 190, 5, 105, 17),
          _data.DeepMod == null ? _data.Status : _data.Status.Replace("REC", "DEEP"),
          _data.Recording ? _cyanStyle : _mutedStyle);
      Label(new Rect(13, 27, 58, 28), FormatFps(_data.Fps), _valueStyle);
      Label(new Rect(13, 53, 52, 13), "FPS", _mutedStyle);
      if (Settings.ShowFrameGraph.Value) Graph(new Rect(79, 29, _rect.width - 208, 31));
      else Label(new Rect(79, 29, _rect.width - 208, 31),
          "Recent " + FormatMs(_data.RecentMs) + " ms", _mutedStyle);
      Label(new Rect(_rect.width - 122, 26, 54, 18), FormatMs(_data.P99Ms), _rightStyle);
      Label(new Rect(_rect.width - 122, 45, 54, 13), "p99 ms", _mutedStyle);
      if (GUI.Button(new Rect(_rect.width - 62, 28, 27, 29), _data.Recording ? "■" : "●", _dangerStyle))
        Recorder.Toggle();
      if (GUI.Button(new Rect(_rect.width - 31, 28, 23, 29), "▾", _buttonStyle)) SetMode(Mode.Expanded);
    }

    private void DrawExpanded() {
      Header(Mode.Compact, Mode.Analyst);
      MetricCards(12, 45, (_rect.width - 33) / 4, 62);
      if (Settings.ShowFrameGraph.Value) {
        Label(new Rect(13, 118, 230, 18), "Frame time", _titleStyle);
        Label(new Rect(_rect.width - 170, 118, 157, 18), "lines: 60 and 30 FPS", _mutedStyle);
        Graph(new Rect(13, 140, _rect.width - 26, 96));
      }
      if (Settings.ShowSources.Value) {
        var sourceY = Settings.ShowFrameGraph.Value ? 247 : 121;
        Label(new Rect(13, sourceY, 230, 18), "Game and mods", _titleStyle);
        Label(new Rect(_rect.width - 184, sourceY, 171, 18), "measured ms per frame", _mutedStyle);
        DrawExpandedMods(new Rect(13, sourceY + 23, _rect.width - 26,
            _rect.height - sourceY - 68));
      }
      if (!_data.Recording && _data.LastReportName != null) {
        if (GUI.Button(new Rect(13, _rect.height - 35, _rect.width - 26, 18),
            "Saved: " + _data.LastReportName + " · copy path", _linkStyle))
          GUIUtility.systemCopyBuffer = Recorder.LastReportPath;
      } else Label(new Rect(13, _rect.height - 35, _rect.width - 26, 18),
          !_data.Recording ? "Start recording to see measured sources"
              : (_data.DeepMod == null ? "" : "DEEP " + _data.DeepMod + " · ")
                  + _data.Stutters + " recent stutters"
                  + (_data.HotMethods > 0 ? " · unmeasured methods make totals too low" : ""), _mutedStyle);
    }

    private void DrawAnalyst() {
      Header(Mode.Compact, Mode.Expanded);
      var tab = ActiveAnalystTab;
      var hasSelection = _hasSelection && Settings.ShowMethodDetails.Value;
      if (_rect.width < 720) {
        MetricCards(12, 45, (_rect.width - 33) / 4, 62);
        if (Settings.ShowFrameGraph.Value) {
          Label(new Rect(13, 120, _rect.width - 26, 18), "Frame time · recent 300", _titleStyle);
          Graph(new Rect(13, 141, _rect.width - 26, 72));
        }
        var controlsY = Settings.ShowFrameGraph.Value ? 217 : 120;
        DrawAnalystTabs(13, controlsY);
        if (tab != AnalystTab.Methods) {
          var content = new Rect(13, controlsY + 30, _rect.width - 26,
              _rect.height - controlsY - 78);
          if (tab == AnalystTab.System) DrawSystemDiagnostics(content);
          else if (tab == AnalystTab.Colony) DrawColonyDiagnostics(content);
          else DrawModMetrics(content);
          return;
        }
        controlsY += 27;
        var filterY = controlsY + 27;
        var tableY = filterY + 29;
        Choice(new Rect(13, controlsY, 75, 23), "Category", _groupMode == GroupMode.Category,
            () => { _groupMode = GroupMode.Category; RebuildMethodRows(); });
        Choice(new Rect(92, controlsY, 61, 23), "Source", _groupMode == GroupMode.Source,
            () => { _groupMode = GroupMode.Source; RebuildMethodRows(); });
        Choice(new Rect(157, controlsY, 52, 23), "None", _groupMode == GroupMode.None,
            () => { _groupMode = GroupMode.None; RebuildMethodRows(); });
        Choice(new Rect(13, filterY, 40, 23), "All", _runFilter == RunFilter.All,
            () => { _runFilter = RunFilter.All; RebuildMethodRows(); });
        Choice(new Rect(57, filterY, 72, 23), "Every frame", _runFilter == RunFilter.EveryFrame,
            () => { _runFilter = RunFilter.EveryFrame; RebuildMethodRows(); });
        Choice(new Rect(133, filterY, 68, 23), "Every tick", _runFilter == RunFilter.EveryTick,
            () => { _runFilter = RunFilter.EveryTick; RebuildMethodRows(); });
        Choice(new Rect(205, filterY, 60, 23), "Patches", _runFilter == RunFilter.Patches,
            () => { _runFilter = RunFilter.Patches; RebuildMethodRows(); });
        DrawMethodTable(new Rect(13, tableY, _rect.width - 26,
            _rect.height - tableY - (hasSelection ? 145 : 50)));
        if (hasSelection) DrawMethodDetails(new Rect(13, _rect.height - 137,
            _rect.width - 26, 112));
        Label(new Rect(13, _rect.height - 42, _rect.width - 26, 17),
            _data.DeepMod == null ? _data.HotMethods + " hot methods unmeasured"
                : "DEEP " + _data.DeepMod + " · frame times inflated", _mutedStyle);
        return;
      }
      var left = Mathf.Min(230, _rect.width * 0.29f);
      var rightX = left + 25;
      var card = (left - 3) / 2;
      Metric(13, 47, card, 54, "FPS", FormatFps(_data.Fps));
      Metric(16 + card, 47, card, 54, "p50", FormatMs(_data.P50Ms));
      Metric(13, 104, card, 54, "p99", FormatMs(_data.P99Ms));
      Metric(16 + card, 104, card, 54, "1% low", FormatLowFps(_data.LowFps));
      if (Settings.ShowFrameGraph.Value) {
        Label(new Rect(13, 170, 110, 18), "Frame time", _titleStyle);
        Label(new Rect(left - 70, 170, 83, 18), "recent 300", _mutedStyle);
        Graph(new Rect(13, 193, left, 102));
      }
      if (Settings.ShowSources.Value) {
        var sourceY = Settings.ShowFrameGraph.Value ? 305 : 170;
        Label(new Rect(13, sourceY, 110, 18), "By source", _titleStyle);
        Label(new Rect(left - 88, sourceY, 101, 18), "ms/frame", _mutedStyle);
        DrawModBars(new Rect(13, sourceY + 24, left, _rect.height - sourceY - 85));
      }
      if (tab == AnalystTab.Methods) DrawAnalystControls(rightX, _rect.width - rightX - 14);
      else Label(new Rect(rightX, 51, _rect.width - rightX - 14, 20),
          tab == AnalystTab.System ? "System diagnostics" : tab == AnalystTab.Colony
              ? "Colony diagnostics" : "Mod metrics", _titleStyle);
      DrawAnalystTabs(rightX, 82);
      if (tab == AnalystTab.Methods) {
        DrawMethodTable(new Rect(rightX, 133, _rect.width - rightX - 14,
            _rect.height - (hasSelection ? 278 : 158)));
        if (hasSelection) DrawMethodDetails(new Rect(rightX, _rect.height - 137,
            _rect.width - rightX - 14, 112));
      } else {
        var content = new Rect(rightX, 133, _rect.width - rightX - 14, _rect.height - 158);
        if (tab == AnalystTab.System) DrawSystemDiagnostics(content);
        else if (tab == AnalystTab.Colony) DrawColonyDiagnostics(content);
        else DrawModMetrics(content);
      }
      Label(new Rect(13, _rect.height - 25, left, 17),
          _data.DeepMod == null
              ? _data.HotMethods + " hot methods unmeasured · " + _data.Stutters + " stutters"
              : "DEEP " + _data.DeepMod + " · inflated frames", _mutedStyle);
      Label(new Rect(_rect.width - 226, _rect.height - 25, 212, 17),
          "Panel draw CPU " + _panelDrawMsPerFrame.ToString("F2") + " ms/frame · "
              + _observedFps.ToString("F0") + " FPS", _mutedStyle);
    }

    private AnalystTab ActiveAnalystTab =>
        _analystTab == AnalystTab.System && !Settings.ShowSystemDiagnostics.Value
        || _analystTab == AnalystTab.Colony && !Settings.ShowColonyDiagnostics.Value
            ? AnalystTab.Methods : _analystTab;

    private void DrawAnalystTabs(float x, float y) {
      Choice(new Rect(x, y, 70, 23), "Methods", ActiveAnalystTab == AnalystTab.Methods,
          () => _analystTab = AnalystTab.Methods);
      if (Settings.ShowSystemDiagnostics.Value)
        Choice(new Rect(x + 74, y, 65, 23), "System", ActiveAnalystTab == AnalystTab.System,
            () => _analystTab = AnalystTab.System);
      if (Settings.ShowColonyDiagnostics.Value)
        Choice(new Rect(x + 143, y, 65, 23), "Colony", ActiveAnalystTab == AnalystTab.Colony,
            () => _analystTab = AnalystTab.Colony);
      Choice(new Rect(x + 212, y, 88, 23), "Mod metrics", ActiveAnalystTab == AnalystTab.ModMetrics,
          () => _analystTab = AnalystTab.ModMetrics);
    }

    private void DrawModMetrics(Rect area) {
      GUI.Box(area, GUIContent.none, _cardStyle);
      if (!_data.Recording) return;
      var body = new Rect(area.x + 9, area.y + 8, area.width - 18, area.height - 16);
      var metrics = _data.ModMetrics;
      var height = Mathf.Max(body.height, metrics.Length * 22
          + metrics.Select(m => m.Source).Distinct().Count() * 32 + 8);
      _diagnosticsScroll = GUI.BeginScrollView(body, _diagnosticsScroll,
          new Rect(0, 0, body.width - 18, height));
      var y = 2;
      foreach (var group in metrics.GroupBy(m => m.Source)) {
        Label(new Rect(0, y, body.width - 20, 20), group.Key, _titleStyle);
        y += 25;
        foreach (var metric in group) {
          var value = metric.Kind == "value" ? metric.Latest : metric.Total;
          DiagnosticRow(y, body.width, metric.Name,
              value.ToString(metric.Unit == "count" ? "F0" : "F2") + " " + metric.Unit
              + (metric.Kind == "worker" || metric.Kind == "main"
                  ? " · " + metric.Calls + " calls" : metric.Kind == "event"
                      ? " · last frame #" + metric.LastFrame : ""));
          y += 22;
        }
        y += 7;
      }
      GUI.EndScrollView();
    }

    private void DrawSystemDiagnostics(Rect area) {
      GUI.Box(area, GUIContent.none, _cardStyle);
      if (!_data.Recording) {
        Label(new Rect(area.x + 12, area.y + 12, area.width - 24, 20),
            "Start recording to collect system diagnostics", _mutedStyle);
        return;
      }
      var d = _data.Diagnostics;
      var body = new Rect(area.x + 9, area.y + 8, area.width - 18, area.height - 16);
      var height = Mathf.Max(body.height, 440 + d.GameTimers.Length * 18);
      _diagnosticsScroll = GUI.BeginScrollView(body, _diagnosticsScroll,
          new Rect(0, 0, body.width - 18, height));
      Label(new Rect(0, 0, body.width - 22, 20), "Frame and thread timing", _titleStyle);
      DiagnosticRow(24, body.width, "Observed frame average", FormatMs(_data.AverageFrameMs) + " ms");
      DiagnosticRow(44, body.width, "Unity CPU frame", d.FrameTimingAvailable
          ? d.CpuFrameMs.ToString("F2") + " ms" : "unavailable");
      DiagnosticRow(64, body.width, "Unity main thread active", d.FrameTimingAvailable
          ? d.CpuMainMs.ToString("F2") + " ms" : "unavailable");
      DiagnosticRow(84, body.width, "Unity render thread active", d.FrameTimingAvailable
          ? d.CpuRenderMs.ToString("F2") + " ms" : "unavailable");
      DiagnosticRow(104, body.width, "Unity present wait", d.FrameTimingAvailable
          ? d.CpuPresentWaitMs.ToString("F2") + " ms" : "unavailable");
      DiagnosticRow(124, body.width, "Unity GPU frame", d.GpuTimingAvailable
          ? d.GpuFrameMs.ToString("F2") + " ms" : "unavailable");
      Label(new Rect(0, 147, body.width - 22, 20),
          "Unity timings are sampled and may be unavailable in this build.", _mutedStyle);
      DiagnosticRow(172, body.width, "Main thread waiting for parallel tick",
          _data.ParallelWaitMsPerFrame.ToString("F2") + " ms/frame (method probe)");
      DiagnosticRow(192, body.width, "Latest parallel tick duration",
          d.ParallelTickMs.ToString("F2") + " ms (game counter)");
      Label(new Rect(0, 224, body.width - 22, 20), "Memory and GC", _titleStyle);
      DiagnosticRow(248, body.width, "Managed memory used", (d.MonoUsedBytes / 1048576.0).ToString("F1") + " MiB");
      DiagnosticRow(268, body.width, "Managed heap size", (d.MonoHeapBytes / 1048576.0).ToString("F1") + " MiB");
      DiagnosticRow(288, body.width, "Total allocated memory", (d.TotalAllocatedBytes / 1048576.0).ToString("F1") + " MiB");
      DiagnosticRow(308, body.width, "GC allocation rate", d.AllocationAvailable
          ? d.AllocationMiBPerSecond.ToString("F2") + " MiB/s" : "unavailable");
      DiagnosticRow(328, body.width, "GC collections since start", d.Gc0 + " / " + d.Gc1 + " / " + d.Gc2
          + " (gen 0 / 1 / 2)");
      Label(new Rect(0, 362, body.width - 22, 20), "Built-in behavior and workplace timers", _titleStyle);
      Label(new Rect(0, 382, body.width - 22, 18), d.GameTimersEnabled
          ? "Whole-millisecond changes; the game's counters stay intact."
          : "Unavailable. Enable -metrics at game launch and this Mod Setting.", _mutedStyle);
      for (var i = 0; i < d.GameTimers.Length; i++) {
        var timer = d.GameTimers[i];
        DiagnosticRow(406 + i * 18, body.width, timer.Context + " / " + timer.Name,
            timer.Milliseconds + " ms total");
      }
      GUI.EndScrollView();
    }

    private void DrawColonyDiagnostics(Rect area) {
      GUI.Box(area, GUIContent.none, _cardStyle);
      if (!_data.Recording) {
        Label(new Rect(area.x + 12, area.y + 12, area.width - 24, 20),
            "Start recording to collect colony diagnostics", _mutedStyle);
        return;
      }
      var d = _data.Diagnostics;
      Label(new Rect(area.x + 12, area.y + 11, area.width - 24, 20), "Colony context", _titleStyle);
      Label(new Rect(area.x + 12, area.y + 40, area.width - 24, 19),
          "Day " + d.Day + "   ·   speed " + d.Speed.ToString("F1") + "x   ·   "
              + d.Beavers + " beavers   ·   " + d.Bots + " bots", _labelStyle);
      Label(new Rect(area.x + 12, area.y + 79, area.width - 24, 20),
          "Beaver activity sample", _titleStyle);
      Label(new Rect(area.x + 12, area.y + 103, area.width - 24, 18),
          d.SampledBeavers + " of " + d.Beavers + " beavers, rotating sample up to 64 every 5 seconds",
          _mutedStyle);
      for (var i = 0; i < d.Activities.Length; i++)
        Label(new Rect(area.x + 12, area.y + 134 + i * 23, area.width - 24, 19),
            d.Activities[i], _labelStyle);
      Label(new Rect(area.x + 12, area.y + area.height - 31, area.width - 24, 18),
          "Activity is a snapshot of behavior names, not time spent.", _mutedStyle);
    }

    private void DiagnosticRow(float y, float width, string name, string value) {
      Label(new Rect(0, y, width * 0.65f, 18), name, _labelStyle);
      Label(new Rect(width * 0.65f, y, width * 0.31f, 18), value, _rightStyle);
    }

    private void Header(Mode leftMode, Mode rightMode) {
      Label(new Rect(13, 12, 116, 19), "Timber Profiler", _titleStyle);
      Label(new Rect(130, 13, 60, 18),
          _data.DeepMod == null ? _data.Status : _data.Status.Replace("REC", "D"),
          _data.Recording ? _cyanStyle : _mutedStyle);
      var controlsX = _rect.width - 250;
      if (GUI.Button(new Rect(controlsX, 8, 60, 25), leftMode.ToString(), _buttonStyle)) SetMode(leftMode);
      if (GUI.Button(new Rect(controlsX + 64, 8, 70, 25), rightMode.ToString(), _buttonStyle)) SetMode(rightMode);
      if (GUI.Button(new Rect(controlsX + 138, 8, 102, 25),
          _data.Recording ? "Stop + save" : _data.Starting ? "Cancel start" : "Start record",
          _dangerStyle)) Recorder.Toggle();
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
      if (_data.Mods.Length == 0) return;
      var visible = _data.Mods.Where(mod => mod.Name == "Game" || mod.MainMsPerFrame >= 0.001
          || _showTinyMods).ToArray();
      var hidden = _data.Mods.Length - visible.Length;
      var height = Math.Max(area.height, visible.Length * 42 + (hidden > 0 || _showTinyMods ? 24 : 0) + 5);
      _expandedScroll = GUI.BeginScrollView(area, _expandedScroll, new Rect(0, 0, area.width - 18, height));
      var largest = _data.Mods.Length == 0 ? 0 : _data.Mods[0].MainMsPerFrame;
      for (var i = 0; i < visible.Length; i++) {
        var mod = visible[i];
        var y = i * 42;
        Label(new Rect(0, y, area.width - 155, 19), mod.Name, _titleStyle);
        if (mod.HotMethods > 0) Label(new Rect(110, y, area.width - 250, 19),
            mod.HotMethods + " unmeasured", _amberStyle);
        Label(new Rect(area.width - 95, y, 75, 19), mod.MainMsPerFrame.ToString("F3"), _rightStyle);
        GUI.DrawTexture(new Rect(0, y + 23, area.width - 20, 4), _trackTexture);
        if (largest > 0 && mod.MainMsPerFrame > 0) GUI.DrawTexture(new Rect(0, y + 23,
            Math.Max(2, (area.width - 20) * (float)(mod.MainMsPerFrame / largest)), 4), _cyanTexture);
      }
      if (hidden > 0 && GUI.Button(new Rect(0, visible.Length * 42, area.width - 20, 21),
          hidden + " mods under 0.001 ms · show", _linkStyle)) _showTinyMods = true;
      if (_showTinyMods && visible.Any(mod => mod.Name != "Game" && mod.MainMsPerFrame < 0.001)
          && GUI.Button(new Rect(0, visible.Length * 42, area.width - 20, 21),
          "Hide small values", _linkStyle)) _showTinyMods = false;
      GUI.EndScrollView();
    }

    private void DrawModBars(Rect area) {
      if (_data.Mods.Length == 0) return;
      var visible = _data.Mods.Where(mod => mod.Name == "Game" || mod.MainMsPerFrame >= 0.001
          || _showTinyMods).ToArray();
      var hidden = _data.Mods.Length - visible.Length;
      var height = Math.Max(area.height, visible.Length * 37 + (hidden > 0 || _showTinyMods ? 22 : 0) + 5);
      _modScroll = GUI.BeginScrollView(area, _modScroll, new Rect(0, 0, area.width - 18, height));
      var largest = _data.Mods.Length == 0 ? 0 : _data.Mods[0].MainMsPerFrame;
      for (var i = 0; i < visible.Length; i++) {
        var mod = visible[i];
        var y = i * 37;
        Label(new Rect(0, y, area.width - 75, 17), mod.Name, _labelStyle);
        Label(new Rect(area.width - 76, y, 56, 17), mod.MainMsPerFrame.ToString("F3"), _rightStyle);
        GUI.DrawTexture(new Rect(0, y + 20, area.width - 20, 4), _trackTexture);
        if (largest > 0 && mod.MainMsPerFrame > 0) GUI.DrawTexture(new Rect(0, y + 20,
            Math.Max(2, (area.width - 20) * (float)(mod.MainMsPerFrame / largest)), 4), _cyanTexture);
      }
      if (hidden > 0 && GUI.Button(new Rect(0, visible.Length * 37, area.width - 20, 21),
          hidden + " mods under 0.001 ms · show", _linkStyle)) _showTinyMods = true;
      if (_showTinyMods && visible.Any(mod => mod.Name != "Game" && mod.MainMsPerFrame < 0.001)
          && GUI.Button(new Rect(0, visible.Length * 37, area.width - 20, 21),
          "Hide small values", _linkStyle)) _showTinyMods = false;
      GUI.EndScrollView();
    }

    private Texture2D _cyanTexture;
    private Texture2D _trackTexture;
    private GUIStyle _amberStyle;
    private GUIStyle _linkStyle;
    private GUIStyle _selectedStyle;
    private GUIStyle _selectedRowStyle;

    private void DrawAnalystControls(float x, float width) {
      Label(new Rect(x, 51, 55, 20), "Group by", _mutedStyle);
      Choice(new Rect(x + 56, 49, 70, 23), "Category", _groupMode == GroupMode.Category,
          () => { _groupMode = GroupMode.Category; RebuildMethodRows(); });
      Choice(new Rect(x + 130, 49, 58, 23), "Source", _groupMode == GroupMode.Source,
          () => { _groupMode = GroupMode.Source; RebuildMethodRows(); });
      Choice(new Rect(x + 192, 49, 50, 23), "None", _groupMode == GroupMode.None,
          () => { _groupMode = GroupMode.None; RebuildMethodRows(); });
      Label(new Rect(x + width - 277, 51, 34, 20), "Runs", _mutedStyle);
      Choice(new Rect(x + width - 241, 49, 39, 23), "All", _runFilter == RunFilter.All,
          () => { _runFilter = RunFilter.All; RebuildMethodRows(); });
      Choice(new Rect(x + width - 198, 49, 69, 23), "Every frame", _runFilter == RunFilter.EveryFrame,
          () => { _runFilter = RunFilter.EveryFrame; RebuildMethodRows(); });
      Choice(new Rect(x + width - 125, 49, 66, 23), "Every tick", _runFilter == RunFilter.EveryTick,
          () => { _runFilter = RunFilter.EveryTick; RebuildMethodRows(); });
      Choice(new Rect(x + width - 55, 49, 55, 23), "Patches", _runFilter == RunFilter.Patches,
          () => { _runFilter = RunFilter.Patches; RebuildMethodRows(); });
    }

    private void Choice(Rect rect, string text, bool selected, Action action) {
      if (GUI.Button(rect, text, selected ? _selectedStyle : _buttonStyle) && !selected) {
        _methodScroll = Vector2.zero;
        action();
      }
    }

    private bool MatchesRunFilter(MethodReading method) {
      if (_runFilter == RunFilter.Patches) return method.Patch;
      if (method.Unmeasured) return _runFilter == RunFilter.All;
      if (_runFilter == RunFilter.EveryFrame) return _data.FramesRecorded > 0
          && method.Calls >= _data.FramesRecorded * 0.8;
      if (_runFilter == RunFilter.EveryTick) return _data.TicksRecorded > 0
          && method.Calls >= _data.TicksRecorded * 0.8;
      return true;
    }

    private void RebuildMethodRows() {
      var methods = new List<MethodReading>();
      var headings = new List<string>();
      var depths = new List<int>();
      void AddMethod(MethodReading method, int depth) {
        methods.Add(method); headings.Add(null); depths.Add(depth);
      }
      void AddHeading(string text, string key, int depth, IEnumerable<MethodReading> group) {
        methods.Add(default);
        var total = group.Sum(method => method.MsPerFrame);
        var hot = group.Count(method => method.Unmeasured);
        headings.Add((_collapsedGroups.Contains(key) ? "▸ " : "▾ ") + text
            + (hot > 0 ? "  ·  " + hot + " unmeasured" : "") + "|" + total.ToString("F3") + "|" + key);
        depths.Add(depth);
      }
      var filtered = _data.Methods.Where(MatchesRunFilter).ToArray();
      if (_groupMode == GroupMode.None) {
        foreach (var method in filtered) AddMethod(method, 0);
      } else if (_groupMode == GroupMode.Source) {
        foreach (var group in filtered.GroupBy(method => method.Source)
            .OrderByDescending(group => group.Sum(method => method.MsPerFrame))) {
          var key = "source:" + group.Key;
          AddHeading(group.Key, key, 0, group);
          if (!_collapsedGroups.Contains(key)) foreach (var method in group) AddMethod(method, 1);
        }
      } else {
        foreach (var category in filtered.GroupBy(method => method.Category)
            .OrderByDescending(group => group.Sum(method => method.MsPerFrame))) {
          var categoryKey = "category:" + category.Key;
          AddHeading(category.Key, categoryKey, 0, category);
          if (_collapsedGroups.Contains(categoryKey)) continue;
          foreach (var sub in category.GroupBy(method => method.Subcategory)
              .OrderByDescending(group => group.Sum(method => method.MsPerFrame))) {
            var subKey = categoryKey + ":" + sub.Key;
            AddHeading(sub.Key, subKey, 1, sub);
            if (!_collapsedGroups.Contains(subKey)) foreach (var method in sub) AddMethod(method, 2);
          }
        }
      }
      _displayMethods = methods.ToArray();
      _groupHeadings = headings.ToArray();
      _rowDepth = depths.ToArray();
      _methodContents = _displayMethods.Select(method =>
          new GUIContent(method.Name, method.FullName)).ToArray();
    }

    private void DrawMethodTable(Rect area) {
      var methodWidth = area.width * 0.55f;
      var sourceWidth = area.width * 0.20f;
      var timeWidth = area.width * 0.14f;
      var callsWidth = area.width - methodWidth - sourceWidth - timeWidth - 20;
      Label(new Rect(area.x, area.y, methodWidth, 18), "METHOD", _mutedStyle);
      Label(new Rect(area.x + methodWidth, area.y, sourceWidth, 18), "SOURCE", _mutedStyle);
      Label(new Rect(area.x + methodWidth + sourceWidth, area.y, timeWidth, 18), "MS/FRAME", _mutedStyle);
      Label(new Rect(area.x + methodWidth + sourceWidth + timeWidth, area.y, callsWidth, 18),
          "CALLS", _mutedStyle);
      if (_displayMethods.Length == 0) return;
      var listArea = new Rect(area.x, area.y + 21, area.width, area.height - 21);
      var contentHeight = Math.Max(listArea.height, _displayMethods.Length * 22 + 5);
      _methodScroll = GUI.BeginScrollView(listArea, _methodScroll, new Rect(0, 0, area.width - 18, contentHeight));
      var first = Math.Max(0, Mathf.FloorToInt(_methodScroll.y / 22) - 1);
      var last = Math.Min(_displayMethods.Length, Mathf.CeilToInt((_methodScroll.y + listArea.height) / 22) + 1);
      string toggleGroup = null;
      for (var i = first; i < last; i++) {
        var y = i * 22;
        if (_groupHeadings[i] != null) {
          var parts = _groupHeadings[i].Split('|');
          GUI.Box(new Rect(0, y, area.width - 20, 21), GUIContent.none, _cardStyle);
          Label(new Rect(5 + _rowDepth[i] * 17, y + 1, methodWidth - 10, 18), parts[0], _titleStyle);
          Label(new Rect(methodWidth + sourceWidth, y + 1, timeWidth - 4, 18), parts[1], _rightStyle);
          if (GUI.Button(new Rect(0, y, area.width - 20, 21), GUIContent.none, GUIStyle.none)) {
            toggleGroup = parts[2];
          }
          continue;
        }
        var method = _displayMethods[i];
        if (method.Key == _selectedMethod)
          GUI.Box(new Rect(0, y, area.width - 20, 21), GUIContent.none, _selectedRowStyle);
        else if (i % 2 == 0)
          GUI.Box(new Rect(0, y, area.width - 20, 21), GUIContent.none, _cardStyle);
        GUI.Label(new Rect(8 + _rowDepth[i] * 17, y + 1, methodWidth - 12 - _rowDepth[i] * 17, 18),
            _methodContents[i], method.Unmeasured ? _amberStyle : _labelStyle);
        Label(new Rect(methodWidth, y + 1, sourceWidth - 4, 18), method.Source,
            method.Source == "Game" ? _mutedStyle : _cyanStyle);
        Label(new Rect(methodWidth + sourceWidth, y + 1, timeWidth - 4, 18), method.MsText, _rightStyle);
        Label(new Rect(methodWidth + sourceWidth + timeWidth, y + 1, callsWidth - 2, 18),
            method.CallsText, _rightStyle);
        if (GUI.Button(new Rect(0, y, area.width - 20, 21), GUIContent.none, GUIStyle.none)) {
          _selectedMethod = method.Key;
          _hasSelection = true;
        }
      }
      GUI.EndScrollView();
      if (toggleGroup != null) {
        if (!_collapsedGroups.Add(toggleGroup)) _collapsedGroups.Remove(toggleGroup);
        RebuildMethodRows();
      }
    }

    private void DrawMethodDetails(Rect area) {
      var method = _data.Methods.FirstOrDefault(item => item.Key == _selectedMethod);
      if (method.Key == null) return;
      GUI.Box(area, GUIContent.none, _cardStyle);
      Label(new Rect(area.x + 10, area.y + 7, area.width - 20, 19), method.FullName, _titleStyle);
      var col = (area.width - 20) / 4;
      Detail(area.x + 10, area.y + 31, col, "Share of frame",
          method.Unmeasured || _data.AverageFrameMs <= 0 ? "unknown"
              : (method.MsPerFrame / _data.AverageFrameMs * 100).ToString("F1") + "%");
      Detail(area.x + 10 + col, area.y + 31, col, "Per call",
          method.Unmeasured || method.Calls == 0 ? "unknown"
              : (method.MsPerFrame * _data.FramesRecorded / method.Calls).ToString("F4") + " ms");
      Detail(area.x + 10 + col * 2, area.y + 31, col, "Runs", method.Kind);
      Detail(area.x + 10 + col * 3, area.y + 31, col, "Worker time",
          method.Unmeasured ? "unknown" : method.WorkerMs <= 0 ? "none seen"
              : method.WorkerMs.ToString("F1") + " ms");
      Label(new Rect(area.x + 10, area.y + 74, 175, 16),
          "Category: " + method.Category, _mutedStyle);
      Label(new Rect(area.x + 188, area.y + 74, 150, 16),
          "Source: " + method.Source, _mutedStyle);
      Label(new Rect(area.x + 341, area.y + 74, area.width - 351, 16),
          "Patches: " + method.PatchTargets, _mutedStyle);
      if (method.Unmeasured) Label(new Rect(area.x + 10, area.y + 92, area.width - 20, 16),
          "Not measured: called too often, so timing was removed. Its source total is too low.", _amberStyle);
    }

    private void Detail(float x, float y, float width, string label, string value) {
      Label(new Rect(x, y, width - 5, 16), label, _mutedStyle);
      Label(new Rect(x, y + 15, width - 5, 18), value, _titleStyle);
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
        foreach (var threshold in new[] { 16.7f, 33.3f }) {
          var row = Mathf.Min(GraphHeight - 1, Mathf.RoundToInt(threshold / _graphScale * GraphHeight));
          for (var x = 0; x < GraphWidth; x += 5)
            _graphPixels[row * GraphWidth + x] = new Color32(87, 105, 110, 255);
        }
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
      _amberStyle = TextStyle(11, FontStyle.Bold, Amber);
      _linkStyle = new GUIStyle(GUI.skin.button) {
        alignment = TextAnchor.MiddleLeft, fontSize = 11,
        clipping = TextClipping.Clip
      };
      _linkStyle.normal.background = null;
      _linkStyle.hover.background = null;
      _linkStyle.active.background = null;
      _linkStyle.normal.textColor = Cyan;
      _linkStyle.hover.textColor = Ink;
      _linkStyle.active.textColor = Ink;
      _selectedStyle = Button(Cyan, new Color32(122, 225, 237, 255),
          new Color32(22, 29, 31, 255));
      _selectedRowStyle = Surface(new Color32(39, 88, 101, 255));
      _cyanTexture = Solid(Cyan);
      _trackTexture = Solid(new Color32(44, 60, 65, 255));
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
      SaveLayout();
      UnblockInput();
      if (_graph != null) Destroy(_graph);
      foreach (var texture in _textures) if (texture != null) Destroy(texture);
    }
  }
}
