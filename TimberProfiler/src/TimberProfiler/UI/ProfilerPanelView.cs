using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Timberborn.InputSystem;
using Timberborn.TooltipSystem;
using TimberProfiler.Settings;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberProfiler.UI {
  /// <summary>
  /// The profiler window, in UI Toolkit with the game's look (<see cref="GameSkin"/>): Compact (is the game OK?),
  /// Summary (game and mods) and Developer (methods, stutters, system, mod metrics). It floats in the game's
  /// absolute layer; drag it by its top row and resize Summary and Developer from the bottom-right corner.
  /// Structure is built once per view; <see cref="SetReadings"/> only updates it (once a second).
  /// </summary>
  internal sealed partial class ProfilerPanelView {
    private enum Mode { Compact, Summary, Developer }
    /// <summary>Numbers are saved in prefs: 2 was the Colony tab, now part of System.</summary>
    private enum Tab { Methods = 0, System = 1, ModMetrics = 3, Stutters = 4 }

    private const string Prefs = "TimberProfiler.Panel.";
    private const int GraphWidth = 300;
    private const int GraphHeight = 72;
    private static readonly Vector2[] DefaultSize = { new(CompactWidth, 0), new(470, 520), new(940, 620) };
    private static readonly Vector2[] MinSize = { new(CompactWidth, 0), new(440, 300), new(600, 380) };
    private const float SideBreakpoint = 860;
    private const float DetailsMinHeight = 470;
    /// <summary>Pixels a mouse-wheel step scrolls: one table row.</summary>
    private const float WheelStep = 22;

    private readonly GameSkin _skin;
    private readonly Recorder _recorder;
    private readonly InputBlocker _inputBlocker;
    private readonly DisplaySection _settings;
    private readonly ITooltipRegistrar _tooltips;
    private readonly VisualElement _content;
    private readonly VisualElement _grip;
    private readonly Vector2[] _size = new Vector2[3];
    private PanelSnapshot _data = new();
    private Mode _mode;
    private Tab _tab;
    private Vector2 _position;
    private bool _showTinyMods;
    private bool _hoverBlocked, _typingBlocked;
    private bool _dragging, _resizing;
    private Vector2 _dragOffset;
    private Texture2D _graph;
    private Color32[] _graphPixels;
    private bool _graphShowingRecording;
    private long _refreshTicks;
    private int _refreshCount;
    private double _refreshMs;

    // Elements of the current view (null when the view has none).
    private Label _status, _fps, _fpsNote, _rating, _modsShare, _low, _stutters, _p50, _p99, _footer, _cost;
    private Label _gameShare, _modShare, _restShare, _stutterNote, _barNote, _why;
    private readonly List<VisualElement> _frameBarOnly = new();
    /// <summary>The Compact layout the view was built with (a <see cref="DisplaySection.CompactLayouts"/> name).</summary>
    private string _compactLayout;
    private const string CompactGraph = "Graph", CompactBar = "Frame bar";
    /// <summary>The Compact strip's fixed width: small enough to leave at the side of the screen.</summary>
    private const float CompactWidth = 200;
    private string _whyTip = "";
    private VisualElement _frameBar, _sourceList, _diagList, _side, _methodsPage, _otherPage, _details;
    private ElementPool _sourcePool, _diagPool;
    private ScrollView _otherScroll;
    private int _tinyHidden;
    private readonly List<VisualElement> _graphs = new();
    private readonly List<VisualElement> _graphOnly = new();
    private readonly List<VisualElement> _sourcesOnly = new();
    private GameButton _rangeButton, _recordButton;
    private readonly Dictionary<Tab, GameButton> _tabButtons = new();

    public VisualElement Root { get; }
    public bool Failed { get; private set; }

    public ProfilerPanelView(GameSkin skin, Recorder recorder, InputBlocker inputBlocker, DisplaySection settings,
        ITooltipRegistrar tooltips) {
      _tooltips = tooltips;
      _skin = skin;
      _recorder = recorder;
      _inputBlocker = inputBlocker;
      _settings = settings;
      LoadPrefs();
      Root = new VisualElement { name = "TimberProfilerPanel" };
      skin.AddStyles(Root);
      skin.BrownBox(Root);
      Root.style.position = Position.Absolute;
      Root.style.flexDirection = FlexDirection.Column;
      Root.style.overflow = Overflow.Hidden;
      GameSkin.Padding(Root, 9, 12);
      Root.RegisterCallback<PointerEnterEvent>(_ => SetHoverBlock(true));
      Root.RegisterCallback<PointerLeaveEvent>(_ => SetHoverBlock(false));
      Root.RegisterCallback<AttachToPanelEvent>(_ => {
        Root.parent?.RegisterCallback<GeometryChangedEvent>(__ => ApplyLayout());
        // The window's own size changes too (the Compact strip's height, a new view): keep it on screen.
        Root.RegisterCallback<GeometryChangedEvent>(__ => ApplyLayout());
        ApplyLayout();
      });
      _content = new VisualElement();
      _content.style.flexGrow = 1;
      _content.style.minHeight = 0;
      _content.style.overflow = Overflow.Hidden;
      Root.Add(_content);
      _grip = ResizeGrip();
      Root.Add(_grip);
      Build();
    }


    internal void SetReadings(PanelSnapshot data) {
      if (Failed) return;
      var started = Stopwatch.GetTimestamp();
      try {
        _data = data;
        var graphShown = NeedsGraph;
        if (graphShown && (data.Recording || _graphShowingRecording)) UpdateGraph(data.Frames);
        _graphShowingRecording = graphShown && data.Recording;
        Refresh();
      } catch (Exception e) {
        Fail(e);
      }
      _refreshTicks += Stopwatch.GetTimestamp() - started;
      if (++_refreshCount >= 5) {
        _refreshMs = _refreshTicks * 1000.0 / Stopwatch.Frequency / _refreshCount;
        _refreshTicks = 0;
        _refreshCount = 0;
      }
    }

    /// <summary>Hidden while the game shows a blocking panel; unblocks the game's input when hidden.</summary>
    internal void SetShown(bool shown) {
      var display = shown ? DisplayStyle.Flex : DisplayStyle.None;
      if (Root.style.display == display) return;
      Root.style.display = display;
      if (!shown) ReleaseInput();
    }

    internal void Dispose() {
      SavePrefs();
      ReleaseInput();
      Root.RemoveFromHierarchy();
      if (_graph != null) UnityEngine.Object.Destroy(_graph);
      _graph = null;
    }


    private void Build() {
      _content.Clear();
      _graphs.Clear();
      _graphOnly.Clear();
      _sourcesOnly.Clear();
      _frameBarOnly.Clear();
      _tabButtons.Clear();
      _status = _fps = _fpsNote = _rating = _modsShare = _low = _stutters = _p50 = _p99 = _footer = _cost = null;
      _gameShare = _modShare = _restShare = _stutterNote = _barNote = _why = null;
      _compactLayout = null;
      _frameBar = _sourceList = _diagList = _side = _methodsPage = _otherPage = _details = null;
      _sourcePool = _diagPool = null;
      _otherScroll = null;
      _recordButton = null;
      _table = null;
      _tableWidth = 0;
      if (_mode == Mode.Compact) GameSkin.Padding(Root, 5, 8);
      else GameSkin.Padding(Root, 9, 12);
      if (_mode == Mode.Compact) BuildCompact();
      else if (_mode == Mode.Summary) BuildSummary();
      else BuildDeveloper();
      _grip.style.display = _mode == Mode.Compact ? DisplayStyle.None : DisplayStyle.Flex;
      _grip.BringToFront();
      ApplyLayout();
      Refresh();
    }

    /// <summary>
    /// A small strip to leave at the side of the screen: FPS, the rating, the record and expand buttons, the
    /// layout's graph or frame bar, and one line on the slowest frames, the mods' share and stutters.
    /// </summary>
    private void BuildCompact() {
      _compactLayout = _settings.CompactLayout.Value;
      // The whole strip drags (its buttons excepted): it has no title row.
      var strip = Add(_content, Column(null));
      Draggable(strip);
      var top = Row(strip, 0);
      _fps = Add(top, GameSkin.Text("—", 20, true));
      _fps.style.flexShrink = 0;
      _fpsNote = Add(top, GameSkin.Text("FPS", 10, false, GameSkin.Muted), 3);
      _fpsNote.style.alignSelf = Align.FlexEnd;
      _fpsNote.style.marginBottom = 4;
      _rating = Add(top, GameSkin.Text("", 11, true), 8);
      _rating.style.flexShrink = 1;
      _rating.style.minWidth = 0;
      _rating.style.overflow = Overflow.Hidden;
      _rating.style.textOverflow = TextOverflow.Ellipsis;
      Spacer(top);
      _recordButton = Add(top, SmallButton("●", _recorder.Toggle), 4);
      Tip(_recordButton, "Record a report file; press again to stop and save it");
      var expand = Add(top, SmallButton("▾", () => SetMode(Mode.Summary)), 3);
      Tip(expand, "Show game and mods");
      if (_compactLayout == CompactBar) {
        _frameBar = Add(strip, FrameBar(), 0, 4);
        _frameBar.style.height = 6;
        Tip(_frameBar, "Each frame: the game's timed code, mods, and the rest (graphics, Unity's own work, "
            + "and code called too often to time)");
      } else if (_compactLayout == CompactGraph) {
        _graphOnly.Add(Add(strip, Graph(26), 0, 4));
      }
      _why = Add(strip, GameSkin.Text("", 10, false, GameSkin.Muted), 0, 3);
      _why.style.overflow = Overflow.Hidden;
      _why.style.textOverflow = TextOverflow.Ellipsis;
      _tooltips.Register(_why, () => _whyTip);
    }

    private GameButton SmallButton(string text, Action onClick) {
      var button = _skin.Button(text, onClick);
      button.style.height = 20;
      GameSkin.Padding(button, 0, 6);
      return button;
    }

    /// <summary>The Compact strip's line under the FPS (short) and its hover text (the whole reason).</summary>
    private static (string Line, string Tip) Why(PanelSnapshot d, double modMs) {
      if (!d.Recording) {
        var idle = d.Starting ? "Starting…" : "Press ● to record a report";
        return (idle, d.Starting ? idle : "Not measuring. Turn on \"Measure live while the panel is open\" "
            + "in the settings, or press ● to record a report file.");
      }
      if (d.Fps <= 0) return ("Waiting for data", "Waiting for data");
      var mods = d.AverageFrameMs > 0 ? Percent(modMs / d.AverageFrameMs) : "—";
      var line = "Low " + FormatLowFps(d.LowFps) + " · Mods " + mods
          + (d.Stutters > 0 ? " · " + d.Stutters + (d.Stutters == 1 ? " stutter" : " stutters") : "");
      var tip = (d.Saving ? "Recording to a file" : "Live, nothing saved") + " · " + d.Status + "\n"
          + "Slowest 1% of frames: " + FormatLowFps(d.LowFps) + " FPS\n"
          + "Mods: " + mods + " of each frame (" + modMs.ToString("F2") + " ms)\n"
          + (d.Stutters > 0 ? d.Stutters + (d.Stutters == 1 ? " stutter" : " stutters")
              + (d.RecentStutterCause != null ? ", mostly " + ShortCause(d.RecentStutterCause) : "") : "No stutters");
      return (line, tip);
    }

    private void BuildSummary() {
      Header(("Compact", Mode.Compact), ("Detailed", Mode.Developer));
      var stats = Row(_content, 4, 8);
      stats.style.alignItems = Align.Stretch;
      _fps = StatCard(stats, "FPS", "average, recent");
      _low = StatCard(stats, "Slow moments", "FPS, slowest 1%");
      _stutters = StatCard(stats, "Stutters", "in recent frames");
      _stutterNote = (Label)_stutters.parent[2];
      _stutterNote.style.overflow = Overflow.Hidden;
      _stutterNote.style.textOverflow = TextOverflow.Ellipsis;
      Tip(_stutters.parent, "Frames over 33 ms and 2.5x the average. The note names their commonest cause;"
          + " the Detailed view's Stutters tab lists each one.");

      var ratingRow = Row(_content, 8, 9);
      _rating = Add(ratingRow, GameSkin.Text("", 14, true));
      Spacer(ratingRow);
      _graphOnly.Add(Add(ratingRow, GameSkin.Text("Last 300 frames · 60 and 30 FPS", 11, false, GameSkin.Muted)));
      var graph = Add(_content, Graph(90), 0, 5);
      graph.style.flexShrink = 0;
      _graphOnly.Add(graph);

      var whereTitle = Add(_content, GameSkin.Text("Where each frame goes", 13, true), 0, 10);
      _frameBarOnly.Add(whereTitle);
      _frameBar = Add(_content, FrameBar(), 0, 5);
      _frameBarOnly.Add(_frameBar);
      var legend = Row(_content, 14, 4);
      _frameBarOnly.Add(legend);
      _gameShare = Legend(legend, GameSkin.GameShare, "Game");
      _modShare = Legend(legend, GameSkin.Good, "Mods");
      _restShare = Legend(legend, GameSkin.Track, "Not timed");
      Tip(_restShare.parent, "Graphics, Unity's own work, and code called too often to time");

      var listTitle = Row(_content, 8, 10);
      _sourcesOnly.Add(listTitle);
      listTitle.Add(GameSkin.Text("Game and mods", 13, true));
      Spacer(listTitle);
      listTitle.Add(GameSkin.Text("ms per frame · share", 11, false, GameSkin.Muted));
      var scroll = Add(_content, new ScrollView(ScrollViewMode.Vertical), 0, 5);
      scroll.style.flexGrow = 1;
      scroll.style.minHeight = 0;
      GameSkin.ThinScroller(scroll, 8);
      scroll.mouseWheelScrollSize = WheelStep;
      _sourcesOnly.Add(scroll);
      _sourceList = scroll.contentContainer;
      _sourcePool = new ElementPool(_sourceList);

      var foot = Row(_content, 8, 8);
      _footer = Add(foot, GameSkin.Text("", 11, false, GameSkin.Muted));
      _footer.style.flexShrink = 1;
      _footer.RegisterCallback<ClickEvent>(_ => CopyReportPath());
    }

    private void BuildDeveloper() {
      Header(("Compact", Mode.Compact), ("Summary", Mode.Summary));
      var tabs = Row(_content, 4, 8);
      foreach (var (tab, text) in new[] { (Tab.Methods, "Methods"), (Tab.Stutters, "Stutters"),
          (Tab.System, "System"), (Tab.ModMetrics, "Mod metrics") }) {
        var button = Add(tabs, _skin.Button(text, () => SetTab(tab)), 4);
        _tabButtons[tab] = button;
      }

      var body = Row(_content, 12, 8);
      body.style.alignItems = Align.Stretch;
      body.style.flexGrow = 1;
      // Rows don't shrink by default (Row): this one must, or it grows to its content and nothing scrolls.
      body.style.flexShrink = 1;
      body.style.minHeight = 0;

      _side = Column(body);
      _side.style.width = 220;
      _side.style.flexShrink = 0;
      var grid = Row(_side, 4);
      grid.style.flexWrap = Wrap.Wrap;
      grid.style.alignItems = Align.Stretch;
      _fps = StatCard(grid, "FPS", "average", 108);
      _low = StatCard(grid, "1% low", "FPS", 108);
      _p50 = StatCard(grid, "p50", "ms", 108, 4);
      _p99 = StatCard(grid, "p99", "ms", 108, 4);
      var graphTitle = Row(_side, 8, 8);
      graphTitle.Add(GameSkin.Text("Frame time", 13, true));
      Spacer(graphTitle);
      graphTitle.Add(GameSkin.Text("recent 300", 11, false, GameSkin.Muted));
      _graphOnly.Add(graphTitle);
      var graph = Add(_side, Graph(80), 0, 4);
      _graphOnly.Add(graph);
      var sourcesTitle = Row(_side, 8, 10);
      sourcesTitle.Add(GameSkin.Text("By source", 13, true));
      Spacer(sourcesTitle);
      sourcesTitle.Add(GameSkin.Text("ms/frame", 11, false, GameSkin.Muted));
      _sourcesOnly.Add(sourcesTitle);
      var sources = Add(_side, new ScrollView(ScrollViewMode.Vertical), 0, 5);
      sources.style.flexGrow = 1;
      sources.style.minHeight = 0;
      GameSkin.ThinScroller(sources, 8);
      sources.mouseWheelScrollSize = WheelStep;
      _sourcesOnly.Add(sources);
      _sourceList = sources.contentContainer;
      _sourcePool = new ElementPool(_sourceList);

      var main = Add(body, Column(null), 12);
      main.style.flexGrow = 1;
      main.style.minWidth = 0;
      _methodsPage = Column(main);
      _methodsPage.style.flexGrow = 1;
      _methodsPage.style.minHeight = 0;
      BuildMethodsPage(_methodsPage);
      var other = Add(main, new ScrollView(ScrollViewMode.Vertical));
      other.style.flexGrow = 1;
      other.style.minHeight = 0;
      _skin.GreenBox(other);
      GameSkin.Padding(other, 8, 10);
      GameSkin.ThinScroller(other, 8);
      other.mouseWheelScrollSize = WheelStep;
      _otherPage = _otherScroll = other;
      _diagList = other.contentContainer;
      _diagPool = new ElementPool(_diagList);

      var foot = Row(_content, 8, 8);
      _footer = Add(foot, GameSkin.Text("", 11, false, GameSkin.Muted));
      _footer.style.flexShrink = 1;
      _footer.RegisterCallback<ClickEvent>(_ => CopyReportPath());
      Spacer(foot);
      _cost = Add(foot, GameSkin.Text("", 11, false, GameSkin.Muted));
      Tip(_cost, "Time this panel takes to update, once a second");
      ShowTab();
    }

    private void Header(params (string Text, Mode Mode)[] modes) {
      var top = Row(_content, 8);
      Draggable(top);
      Add(top, GameSkin.Text("Timber Profiler", 14, true)).style.flexShrink = 0;
      // The status gives way first: the buttons must stay whole at the narrowest window.
      _status = Add(top, GameSkin.Text("", 11, true), 10);
      _status.style.flexShrink = 1;
      _status.style.minWidth = 0;
      Spacer(top);
      _rangeButton = Add(top, _skin.Button(RangeText, () => {
        _settings.Range.SetValue(_settings.Range.Value == "Last minute" ? "Last 10 seconds" : "Last minute");
        ViewChanged?.Invoke();
      }), 4);
      Tip(_rangeButton, "Results over the last minute or the last 10 seconds. Click to switch.");
      foreach (var (text, mode) in modes) Add(top, _skin.Button(text, () => SetMode(mode)), 4);
      _recordButton = Add(top, _skin.Button("● Record", _recorder.Toggle), 8);
      Tip(_recordButton, "Record a report file; press again to stop and save it. "
          + "Without recording, the panel measures live and keeps nothing.");
    }

    private string RangeText => _settings.Range.Value == "Last minute" ? "1 min" : "10 s";

    private Label StatCard(VisualElement parent, string name, string note, float width = 0, float top = 0) {
      var card = Add(parent, Column(null), parent.childCount > 0 && width == 0 ? 4 : 0, top);
      if (width > 0) {
        card.style.width = width;
        if (parent.childCount % 2 == 0) card.style.marginLeft = 4;
      } else {
        card.style.flexGrow = 1;
        card.style.flexBasis = 0;
      }
      _skin.GreenBox(card);
      GameSkin.Padding(card, 5, 9);
      card.Add(GameSkin.Text(name, 11, false, GameSkin.Muted));
      var value = Add(card, GameSkin.Text("—", 22, true));
      card.Add(GameSkin.Text(note, 10, false, GameSkin.Muted));
      return value;
    }

    private Label Legend(VisualElement parent, Color color, string name) {
      var item = Add(parent, Row(null, 5), parent.childCount > 0 ? 14 : 0);
      var swatch = new VisualElement();
      swatch.style.width = swatch.style.height = 9;
      swatch.style.backgroundColor = color;
      GameSkin.Rimmed(swatch, GameSkin.Rim, color == GameSkin.Track ? 1 : 0, 2);
      item.Add(swatch);
      Add(item, GameSkin.Text(name, 11, false, GameSkin.Muted), 5);
      return Add(item, GameSkin.Text("", 11, true), 5);
    }

    private static VisualElement FrameBar() {
      var bar = new VisualElement();
      bar.style.flexDirection = FlexDirection.Row;
      bar.style.height = 12;
      bar.style.flexShrink = 0;
      bar.style.overflow = Overflow.Hidden;
      bar.style.backgroundColor = GameSkin.Track;
      return bar;
    }

    private VisualElement Graph(float height) {
      var graph = new VisualElement();
      graph.style.height = height;
      graph.style.backgroundColor = (Color)GameSkin.GraphBack;
      GameSkin.Rimmed(graph, GameSkin.Rim, 1, 3);
      graph.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Length) { x = Length.Percent(100), y = Length.Percent(100) };
      _graphs.Add(graph);
      return graph;
    }


    private void Refresh() {
      if (_mode == Mode.Compact && _compactLayout != _settings.CompactLayout.Value) {
        Build();
        return;
      }
      var d = _data;
      if (_rangeButton != null) _rangeButton.Text = RangeText;
      // The Compact view's graph is its layout's choice; the graph setting is for Summary and Developer.
      var showGraph = _mode == Mode.Compact || _settings.ShowFrameGraph.Value;
      var showSources = _settings.ShowSources.Value;
      foreach (var e in _graphOnly) Show(e, showGraph);
      foreach (var e in _sourcesOnly) Show(e, showSources);
      foreach (var e in _frameBarOnly) Show(e, _settings.ShowFrameBar.Value);
      foreach (var graph in _graphs) {
        graph.style.backgroundImage = _graph == null ? new StyleBackground() : new StyleBackground(_graph);
        graph.MarkDirtyRepaint();
      }

      if (_status != null) {
        _status.text = d.DeepMod == null ? d.Status : d.Status.Replace("REC", "DEEP");
        _status.style.color = d.Saving ? GameSkin.Highlight : d.Recording ? GameSkin.Good : GameSkin.Muted;
      }
      if (_recordButton != null) {
        var compact = _mode == Mode.Compact;
        _recordButton.Text = d.Saving ? compact ? "■" : "■ Save"
            : d.Starting ? compact ? "…" : "Cancel" : compact ? "●" : "● Record";
        _recordButton.Amber = d.Saving;
      }
      SetText(_fps, FormatFps(d.Fps));
      SetText(_low, FormatLowFps(d.LowFps));
      SetText(_stutters, d.Recording ? d.Stutters.ToString() : "—");
      SetText(_stutterNote, d.Recording && d.RecentStutterCause != null
          ? "mostly " + ShortCause(d.RecentStutterCause) : "in recent frames");
      SetText(_p50, FormatMs(d.P50Ms));
      SetText(_p99, FormatMs(d.P99Ms));
      if (_fpsNote != null) _fpsNote.text = d.Recording ? "FPS" : "Ready";
      if (_rating != null) {
        var (word, color) = Rating(d);
        if (_mode == Mode.Compact && d.Saving) word = "REC " + word.Substring(2);
        _rating.text = word;
        _rating.style.color = color;
      }
      var modMs = d.Mods.Where(mod => mod.Name != "Game").Sum(mod => mod.MainMsPerFrame);
      var gameMs = d.Mods.Where(mod => mod.Name == "Game").Sum(mod => mod.MainMsPerFrame);
      if (_modsShare != null) _modsShare.text = d.Recording && d.AverageFrameMs > 0
          ? "Mods " + Percent(modMs / d.AverageFrameMs) : "";
      if (_why != null) (_why.text, _whyTip) = Why(d, modMs);
      if (_frameBar != null) RefreshFrameBar(gameMs, modMs);
      if (_sourceList != null && showSources) RefreshSources();
      if (_footer != null) RefreshFooter();
      if (_cost != null) _cost.text = "Panel update " + _refreshMs.ToString("F2") + " ms/s";
      if (_mode == Mode.Developer) RefreshDeveloper();
    }

    private static (string, Color) Rating(PanelSnapshot d) {
      if (!d.Recording || d.Fps <= 0) return (d.Starting ? "Starting…" : d.Recording ? "Measuring…" : "Not measuring",
          GameSkin.Muted);
      if (d.Fps < 30) return ("■ Slow", GameSkin.Bad);
      if (d.Fps >= 50 && (d.LowFps <= 0 || d.LowFps >= 30)) return ("● Smooth", GameSkin.Good);
      return ("▲ Uneven", GameSkin.Highlight);
    }

    private void RefreshFrameBar(double gameMs, double modMs) {
      var average = _data.AverageFrameMs;
      var game = average > 0 ? Math.Min(1, gameMs / average) : 0;
      var mods = average > 0 ? Math.Min(1 - game, modMs / average) : 0;
      var rest = average > 0 ? 1 - game - mods : 0;
      _frameBar.Clear();
      foreach (var (share, color) in new[] { (game, GameSkin.GameShare), (mods, GameSkin.Good) }) {
        if (share <= 0) continue;
        var part = new VisualElement();
        part.style.width = Length.Percent((float)(share * 100));
        part.style.minWidth = 2;
        part.style.backgroundColor = color;
        _frameBar.Add(part);
      }
      SetText(_gameShare, average > 0 ? Percent(game) : "—");
      SetText(_modShare, average > 0 ? Percent(mods) : "—");
      SetText(_restShare, average > 0 ? Percent(rest) : "—");
      if (_barNote != null) {
        SetText(_barNote, average <= 0 ? _data.Recording ? "Waiting for data" : "Where each frame goes"
            : Colored("■", GameSkin.GameShare) + " Game " + Percent(game) + "  " + Colored("■", GameSkin.Good)
              + " Mods " + Percent(mods) + "  · not timed " + Percent(rest));
      }
    }

    private void RefreshSources() {
      _sourcePool.Begin();
      var mods = _data.Mods;
      if (mods.Length == 0) {
        Message(_sourcePool, _data.Recording ? "Waiting for data" : "Not measuring: press Record", 11);
        _sourcePool.End();
        return;
      }
      var visible = mods.Where(mod => mod.Name == "Game" || mod.MainMsPerFrame >= 0.001 || _showTinyMods).ToArray();
      _tinyHidden = mods.Length - visible.Length;
      var largest = mods.Max(mod => mod.MainMsPerFrame);
      var narrow = _mode == Mode.Developer;
      foreach (var mod in visible) {
        var row = _sourcePool.Take("source", MakeSourceRow);
        row.style.marginTop = _sourcePool.Count > 1 ? 8 : 0;
        var line = row[0];
        SetText((Label)line[0], mod.Name);
        var hot = (Label)line[1];
        Show(hot, mod.HotMethods > 0 || mod.Note != null);
        SetText(hot, mod.Note ?? mod.HotMethods + " too hot");
        hot.style.color = mod.Note != null ? GameSkin.Muted : GameSkin.Highlight;
        SetText((Label)line[3], mod.MainMsPerFrame.ToString("F3") + (narrow ? "" : " ms"));
        var share = (Label)line[4];
        Show(share, !narrow && _data.AverageFrameMs > 0);
        if (_data.AverageFrameMs > 0) SetText(share, Percent(mod.MainMsPerFrame / _data.AverageFrameMs));
        var fill = row[1][0];
        Show(fill, largest > 0 && mod.MainMsPerFrame > 0);
        fill.style.width = Length.Percent(largest > 0 ? (float)(mod.MainMsPerFrame / largest * 100) : 0);
        fill.style.backgroundColor = mod.Name == "Game" ? GameSkin.GameShare : GameSkin.Good;
      }
      var tiny = visible.Any(mod => mod.Name != "Game" && mod.MainMsPerFrame < 0.001);
      if (_tinyHidden > 0 || tiny) {
        var link = _sourcePool.Take("link", () => {
          var label = GameSkin.Text("", 11, false, GameSkin.Good);
          label.style.marginTop = 8;
          label.RegisterCallback<ClickEvent>(_ => { _showTinyMods = _tinyHidden > 0; RefreshSources(); });
          return label;
        });
        SetText(link, _tinyHidden > 0 ? _tinyHidden + " more mods use under 0.001 ms · show" : "Hide small values");
      }
      _sourcePool.End();
    }

    private static VisualElement MakeSourceRow() {
      var row = Column(null);
      var line = Row(row, 6);
      Add(line, GameSkin.Text("", 12)).style.flexShrink = 1;
      Add(line, GameSkin.Text("", 10, false, GameSkin.Highlight), 6);
      Spacer(line);
      Add(line, GameSkin.Text("", 12, true), 6);
      var share = Add(line, GameSkin.Text("", 11, false, GameSkin.Muted), 6);
      share.style.width = 42;
      share.style.unityTextAlign = TextAnchor.MiddleRight;
      var track = Add(row, new VisualElement(), 0, 3);
      track.style.height = 4;
      track.style.backgroundColor = GameSkin.Track;
      var fill = new VisualElement();
      fill.style.height = 4;
      fill.style.minWidth = 2;
      track.Add(fill);
      return row;
    }

    private static void Message(ElementPool pool, string text, float size) =>
        SetText(pool.Take("message", () => GameSkin.Text("", size, false, GameSkin.Muted)), text);

    private void RefreshFooter() {
      var d = _data;
      string text;
      if (!d.Saving && d.LastReportName != null) {
        text = "Saved " + d.LastReportName + " · click to copy its path";
        _footer.style.color = GameSkin.Good;
      } else {
        _footer.style.color = GameSkin.Muted;
        text = !d.Recording ? "Not measuring. Press Record to record a report."
            : d.DeepMod != null ? "DEEP " + d.DeepMod + " · frame times inflated by extra timing"
            : d.HotMethods > 0 ? d.HotMethods + " methods too hot to time every call"
            : (d.Saving ? "Recording · live results: " : "Live, nothing saved · ") + _settings.Range.Value;
      }
      _footer.text = text;
    }

    private void CopyReportPath() {
      if (_data.Saving || _recorder.LastReportPath == null) return;
      GUIUtility.systemCopyBuffer = _recorder.LastReportPath;
      _footer.text = "Path copied";
    }


    private void SetMode(Mode mode) {
      if (_mode == mode) return;
      _mode = mode;
      SavePrefs();
      Build();
      ViewChanged?.Invoke();
    }

    private void SetTab(Tab tab) {
      if (_tab != tab && _otherScroll != null) _otherScroll.scrollOffset = Vector2.zero;
      _tab = tab;
      ViewChanged?.Invoke();
      ShowTab();
      Refresh();
    }

    internal bool NeedsMethods => _mode == Mode.Developer && ActiveTab == Tab.Methods;
    internal bool NeedsSystem => _mode == Mode.Developer && ActiveTab == Tab.System;
    internal bool NeedsMetrics => _mode == Mode.Developer && ActiveTab == Tab.ModMetrics;
    internal bool NeedsStutters => _mode == Mode.Developer && ActiveTab == Tab.Stutters;
    internal bool NeedsGraph => _mode == Mode.Compact ? _settings.CompactLayout.Value == CompactGraph : _settings.ShowFrameGraph.Value && (_mode != Mode.Developer || Width >= SideBreakpoint);
    internal event Action ViewChanged;

    private Tab ActiveTab => _tab == Tab.System && !_settings.ShowSystemDiagnostics.Value ? Tab.Methods : _tab;

    private void ShowTab() {
      if (_methodsPage == null) return;
      var tab = ActiveTab;
      foreach (var pair in _tabButtons) pair.Value.Selected = pair.Key == tab;
      Show(_tabButtons[Tab.System], _settings.ShowSystemDiagnostics.Value);
      Show(_methodsPage, tab == Tab.Methods);
      Show(_otherPage, tab != Tab.Methods);
    }

    private void RefreshDeveloper() {
      ShowTab();
      var wide = Width >= SideBreakpoint;
      Show(_side, wide && (_settings.ShowFrameGraph.Value || _settings.ShowSources.Value));
      var tab = ActiveTab;
      if (tab == Tab.Methods) RefreshMethods();
      else {
        _diagPool.Begin();
        if (tab == Tab.System) DrawSystem();
        else if (tab == Tab.Stutters) DrawStutters();
        else DrawModMetrics();
        _diagPool.End();
      }
    }


    private VisualElement ResizeGrip() {
      var grip = GameSkin.Text("◢", 14, false, GameSkin.Rim);
      grip.style.position = Position.Absolute;
      grip.style.right = 3;
      grip.style.bottom = 1;
      grip.style.overflow = Overflow.Visible;
      Tip(grip, "Drag to resize");
      grip.RegisterCallback<PointerDownEvent>(e => {
        if (e.button != 0) return;
        _resizing = true;
        grip.CapturePointer(e.pointerId);
        e.StopPropagation();
      });
      grip.RegisterCallback<PointerMoveEvent>(e => {
        if (!_resizing || !grip.HasPointerCapture(e.pointerId)) return;
        var local = Local(e.position);
        _size[(int)_mode] = new Vector2(local.x - _position.x + 6, local.y - _position.y + 6);
        ApplyLayout();
      });
      grip.RegisterCallback<PointerUpEvent>(e => {
        if (!_resizing) return;
        _resizing = false;
        grip.ReleasePointer(e.pointerId);
        SavePrefs();
        Refresh();
      });
      grip.RegisterCallback<PointerCaptureOutEvent>(_ => _resizing = false);
      return grip;
    }

    private void Draggable(VisualElement handle) {
      handle.RegisterCallback<PointerDownEvent>(e => {
        if (e.button != 0 || IsControl(e.target as VisualElement, handle)) return;
        _dragOffset = Local(e.position) - _position;
        _dragging = true;
        handle.CapturePointer(e.pointerId);
        e.StopPropagation();
      });
      handle.RegisterCallback<PointerMoveEvent>(e => {
        if (!_dragging || !handle.HasPointerCapture(e.pointerId)) return;
        _position = Local(e.position) - _dragOffset;
        ApplyLayout();
      });
      handle.RegisterCallback<PointerUpEvent>(e => {
        if (!_dragging) return;
        _dragging = false;
        handle.ReleasePointer(e.pointerId);
        SavePrefs();
      });
      handle.RegisterCallback<PointerCaptureOutEvent>(_ => _dragging = false);
    }

    private void Tip(VisualElement element, string text) => _tooltips.Register(element, text);

    /// <summary>The window's width or height: laid out, else the size it is being given.</summary>
    private float Width => float.IsNaN(Root.resolvedStyle.width) ? _size[(int)_mode].x : Root.resolvedStyle.width;
    private float Height => float.IsNaN(Root.resolvedStyle.height) ? _size[(int)_mode].y : Root.resolvedStyle.height;

    private static bool IsControl(VisualElement element, VisualElement handle) {
      for (var e = element; e != null && e != handle; e = e.parent)
        if (e is GameButton || e is TextField) return true;
      return false;
    }

    private Vector2 Local(Vector3 position) => Root.parent == null ? position : Root.parent.WorldToLocal(position);

    /// <summary>Applies the saved position and the current view's size, kept on screen.</summary>
    private void ApplyLayout() {
      var parent = Root.parent;
      var width = parent?.resolvedStyle.width ?? float.NaN;
      var height = parent?.resolvedStyle.height ?? float.NaN;
      var known = !float.IsNaN(width) && width > 0 && !float.IsNaN(height) && height > 0;
      var mode = (int)_mode;
      var size = _size[mode];
      var w = Mathf.Max(size.x, MinSize[mode].x);
      var h = Mathf.Max(size.y, MinSize[mode].y);
      if (_mode == Mode.Compact) w = CompactWidth;
      if (known) {
        // The whole window stays on screen: no larger than the screen, then moved in from any edge it crosses.
        // While resizing, the window keeps its place and the size stops at the screen's edge instead.
        w = Mathf.Min(w, width);
        h = Mathf.Min(h, height);
        if (_resizing) {
          w = Mathf.Min(w, Mathf.Max(MinSize[mode].x, width - _position.x));
          h = Mathf.Min(h, Mathf.Max(MinSize[mode].y, height - _position.y));
        }
        // The Compact strip sizes its own height: use the laid-out one.
        var shownHeight = _mode == Mode.Compact
            ? float.IsNaN(Root.resolvedStyle.height) ? 0 : Root.resolvedStyle.height : h;
        _position.x = Mathf.Clamp(_position.x, 0, Mathf.Max(0, width - w));
        _position.y = Mathf.Clamp(_position.y, 0, Mathf.Max(0, height - shownHeight));
      }
      Root.style.width = w;
      if (_mode == Mode.Compact) Root.style.height = StyleKeyword.Auto;
      else Root.style.height = h;
      Root.style.left = _position.x;
      Root.style.top = _position.y;
    }

    private void SetHoverBlock(bool hovered) {
      if (hovered == _hoverBlocked) return;
      _hoverBlocked = hovered;
      if (hovered) _inputBlocker.Block();
      else _inputBlocker.Unblock();
    }

    private void SetTypingBlock(bool typing) {
      if (typing == _typingBlocked) return;
      _typingBlocked = typing;
      if (typing) _inputBlocker.Block();
      else _inputBlocker.Unblock();
    }

    private void ReleaseInput() {
      SetHoverBlock(false);
      SetTypingBlock(false);
      _dragging = _resizing = false;
    }

    private void LoadPrefs() {
      _position = new Vector2(PlayerPrefs.GetFloat(Prefs + "X", 40), PlayerPrefs.GetFloat(Prefs + "Y", 80));
      _mode = (Mode)Mathf.Clamp(PlayerPrefs.GetInt(Prefs + "Mode", 0), 0, 2);
      var tab = Mathf.Clamp(PlayerPrefs.GetInt(Prefs + "AnalystTab", 0), 0, 4);
      _tab = tab == 2 ? Tab.System : (Tab)tab;
      _showTinyMods = PlayerPrefs.GetInt(Prefs + "ShowTiny", 0) != 0;
      for (var i = 0; i < 3; i++)
        _size[i] = new Vector2(PlayerPrefs.GetFloat(Prefs + "W" + i, DefaultSize[i].x),
            PlayerPrefs.GetFloat(Prefs + "H" + i, DefaultSize[i].y));
      LoadMethodPrefs();
    }

    private void SavePrefs() {
      PlayerPrefs.SetFloat(Prefs + "X", _position.x);
      PlayerPrefs.SetFloat(Prefs + "Y", _position.y);
      PlayerPrefs.SetInt(Prefs + "Mode", (int)_mode);
      PlayerPrefs.SetInt(Prefs + "AnalystTab", (int)_tab);
      PlayerPrefs.SetInt(Prefs + "ShowTiny", _showTinyMods ? 1 : 0);
      for (var i = 0; i < 3; i++) {
        PlayerPrefs.SetFloat(Prefs + "W" + i, _size[i].x);
        PlayerPrefs.SetFloat(Prefs + "H" + i, _size[i].y);
      }
      SaveMethodPrefs();
      PlayerPrefs.Save();
    }

    private void Fail(Exception e) {
      if (Failed) return;
      Failed = true;
      UnityEngine.Debug.LogError("[TimberProfiler] Panel disabled: " + e);
      ReleaseInput();
    }


    private void UpdateGraph(float[] frames) {
      if (_graph == null) {
        _graph = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false) {
          filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
        };
        _graphPixels = new Color32[GraphWidth * GraphHeight];
      }
      for (var i = 0; i < _graphPixels.Length; i++) _graphPixels[i] = GameSkin.GraphBack;
      if (frames.Length > 0) {
        var sorted = (float[])frames.Clone();
        Array.Sort(sorted);
        var scale = Mathf.Max(33.3f, sorted[(int)((sorted.Length - 1) * 0.95f)] * 1.5f);
        foreach (var threshold in new[] { 16.7f, 33.3f }) {
          var row = Mathf.Min(GraphHeight - 1, Mathf.RoundToInt(threshold / scale * GraphHeight));
          for (var x = 0; x < GraphWidth; x += 5) _graphPixels[row * GraphWidth + x] = GameSkin.GraphLine;
        }
        Color32 good = GameSkin.Good, warn = GameSkin.Highlight, bad = GameSkin.Bad;
        for (var i = Math.Max(0, frames.Length - GraphWidth); i < frames.Length; i++) {
          var x = GraphWidth - frames.Length + i;
          if (x < 0) continue;
          var bar = Mathf.Clamp(Mathf.CeilToInt(frames[i] / scale * GraphHeight), 1, GraphHeight);
          var color = frames[i] > 33.3f ? bad : frames[i] > 16.7f ? warn : good;
          for (var y = 0; y < bar; y++) _graphPixels[y * GraphWidth + x] = color;
        }
      }
      _graph.SetPixels32(_graphPixels);
      _graph.Apply(false);
    }


    private static VisualElement Row(VisualElement parent, float gap = 6, float top = 0) {
      var row = new VisualElement();
      row.style.flexDirection = FlexDirection.Row;
      row.style.alignItems = Align.Center;
      row.style.flexShrink = 0;
      row.userData = gap;
      if (parent != null) Add(parent, row, 0, top);
      return row;
    }

    private static VisualElement Column(VisualElement parent) {
      var column = new VisualElement();
      column.style.flexDirection = FlexDirection.Column;
      parent?.Add(column);
      return column;
    }

    /// <summary>Adds a child with a left (rows) or top margin.</summary>
    private static T Add<T>(VisualElement parent, T child, float left = 0, float top = 0) where T : VisualElement {
      if (left > 0) child.style.marginLeft = left;
      if (top > 0) child.style.marginTop = top;
      parent.Add(child);
      return child;
    }

    private static void Spacer(VisualElement row) {
      var spacer = new VisualElement();
      spacer.style.flexGrow = 1;
      row.Add(spacer);
    }

    private static void Show(VisualElement element, bool shown) {
      if (element == null) return;
      var display = shown ? DisplayStyle.Flex : DisplayStyle.None;
      if (element.style.display != display) element.style.display = display;
    }

    private static void SetText(Label label, string text) {
      if (label != null && label.text != text) label.text = text;
    }

    private static string Colored(string text, Color color) =>
        "<color=#" + ColorUtility.ToHtmlStringRGB(color) + ">" + text + "</color>";

    private static string Percent(double share) => share <= 0 ? "0%"
        : share < 0.01 ? (share * 100).ToString("F1") + "%" : (share * 100).ToString("F0") + "%";
    private static string FormatFps(double value) => value <= 0 ? "—" : value.ToString("F0");
    private static string FormatMs(double value) => value <= 0 ? "—" : value.ToString("F1");
    private static string FormatLowFps(double value) => value > 0 && value < 0.1 ? "<0.1"
        : value <= 0 ? "—" : value < 10 ? value.ToString("F1") : value.ToString("F0");
  }
}
