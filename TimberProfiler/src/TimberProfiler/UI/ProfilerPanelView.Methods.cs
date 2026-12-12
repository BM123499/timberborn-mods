using System;
using System.Collections.Generic;
using System.Linq;
using TimberProfiler.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberProfiler.UI {
  /// <summary>The Developer view's method table (sort, search, group, filter, details) and its other tabs.</summary>
  internal sealed partial class ProfilerPanelView {
    private enum GroupMode { Category, Source, None }
    private enum RunFilter { All, EveryFrame, EveryTick, Patches }
    private enum SortKey { Name, Source, Ms, PerCall, Calls, Share, Total, Workers, Worst }

    private sealed class TableRow {
      public bool Heading;
      public string Key;
      public int Depth;
      public string Text;
      public double Total;
      public double Workers;
      /// <summary>The group's slowest single call.</summary>
      public double Worst;
      public int Hot;
      public MethodReading Method;
    }

    /// <summary>Columns: title, width (0 = the rest), sort key, shown from this table width.</summary>
    private static readonly (string Title, float Width, SortKey Key, float From)[] Columns = {
        ("Method", 0, SortKey.Name, 0), ("ms/frame", 70, SortKey.Ms, 0),
        ("ms/call", 66, SortKey.PerCall, 0), ("worst ms", 66, SortKey.Worst, 480), ("calls/frame", 76, SortKey.Calls, 0),
        ("workers", 62, SortKey.Workers, 630), ("share", 54, SortKey.Share, 710), ("total ms", 70, SortKey.Total, 800),
    };
    // Column indices, in the order above.
    private const int ColMs = 1, ColPerCall = 2, ColWorst = 3, ColCalls = 4, ColWorkers = 5, ColShare = 6, ColTotal = 7;
    private const float RowHeight = 22;

    private ListView _table;
    private ScrollView _tableScroll;
    private VisualElement _tableHeader;
    private TextField _search;
    private readonly List<TableRow> _rows = new();
    private readonly HashSet<string> _collapsed = new();
    private readonly Dictionary<GroupMode, GameButton> _groupButtons = new();
    private readonly Dictionary<RunFilter, GameButton> _filterButtons = new();
    private Label _detailName, _detailFull, _detailWarn, _detailMore;
    private readonly Label[] _detailValues = new Label[5];
    private GroupMode _groupMode = GroupMode.Category;
    private RunFilter _runFilter;
    private SortKey _sort = SortKey.Ms;
    private bool _ascending;
    private string _query = "";
    private string _selected;
    private float _tableWidth;

    private void LoadMethodPrefs() {
      _groupMode = (GroupMode)Mathf.Clamp(PlayerPrefs.GetInt(Prefs + "Group", 0), 0, 2);
      _sort = (SortKey)Mathf.Clamp(PlayerPrefs.GetInt(Prefs + "Sort", (int)SortKey.Ms), 0, (int)SortKey.Worst);
      _ascending = PlayerPrefs.GetInt(Prefs + "SortUp", 0) != 0;
      foreach (var key in PlayerPrefs.GetString(Prefs + "Collapsed", "")
          .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)) _collapsed.Add(key);
    }

    private void SaveMethodPrefs() {
      PlayerPrefs.SetInt(Prefs + "Group", (int)_groupMode);
      PlayerPrefs.SetInt(Prefs + "Sort", (int)_sort);
      PlayerPrefs.SetInt(Prefs + "SortUp", _ascending ? 1 : 0);
      PlayerPrefs.SetString(Prefs + "Collapsed", string.Join("\n", _collapsed));
    }


    private void BuildMethodsPage(VisualElement page) {
      _groupButtons.Clear();
      _filterButtons.Clear();
      var controls = Row(page, 6);
      controls.style.flexWrap = Wrap.Wrap;
      _search = new TextField { value = _query };
      _search.AddToClassList(GameSkin.Normal);
      _search.style.flexGrow = 1;
      _search.style.minWidth = 140;
      _search.style.height = 24;
      _search.style.marginLeft = _search.style.marginRight = _search.style.marginTop = _search.style.marginBottom = 0;
      _skin.Input(_search);
      GameSkin.Padding(_search, 0, 6);
      Tip(_search, "Search methods, sources and categories");
      var input = _search.Q(className: TextField.inputUssClassName);
      if (input != null) {
        input.style.backgroundColor = Color.clear;
        GameSkin.Rimmed(input, Color.clear, 0, 0);
        input.style.color = GameSkin.Ink;
        input.style.fontSize = 12;
        input.style.marginLeft = input.style.marginRight = input.style.marginTop = input.style.marginBottom = 0;
        input.style.paddingTop = input.style.paddingBottom = 0;
      }
      _search.RegisterCallback<FocusInEvent>(_ => SetTypingBlock(true));
      _search.RegisterCallback<FocusOutEvent>(_ => SetTypingBlock(false));
      _search.RegisterValueChangedCallback(e => {
        _query = e.newValue ?? "";
        RefreshMethods();
      });
      controls.Add(_search);
      var group = Add(controls, Row(null), 10);
      group.Add(GameSkin.Text("Group", 11, false, GameSkin.Muted));
      foreach (var (mode, text) in new[] { (GroupMode.Category, "Category"), (GroupMode.Source, "Source"),
          (GroupMode.None, "None") })
        _groupButtons[mode] = Add(group, _skin.Button(text, () => { _groupMode = mode; Rebuilt(); }).Small(), 4);
      var runs = Add(controls, Row(null), 10);
      runs.Add(GameSkin.Text("Runs", 11, false, GameSkin.Muted));
      foreach (var (filter, text, tip) in new[] {
          (RunFilter.All, "All", "Every method"),
          (RunFilter.EveryFrame, "Frame", "Called at least once in most frames"),
          (RunFilter.EveryTick, "Visit", "Called at least once in most singleton-bucket visits"),
          (RunFilter.Patches, "Patch", "Harmony patches and the methods they patch") }) {
        var button = Add(runs, _skin.Button(text, () => { _runFilter = filter; Rebuilt(); }).Small(), 4);
        Tip(button, tip);
        _filterButtons[filter] = button;
      }

      _tableHeader = Add(page, MakeRow(), 0, 7);
      _tableHeader.style.height = 18;
      for (var i = 0; i < Columns.Length; i++) {
        var column = i;
        var label = (Label)_tableHeader[i];
        label.style.color = GameSkin.Muted;
        label.style.fontSize = 11;
        Tip(label, i == 0 ? "Sort by name, then click again for source"
            : i == ColWorst ? "The slowest single call's own time: averages hide hitches. Click to sort."
            : "Sort by " + Columns[i].Title);
        label.RegisterCallback<ClickEvent>(_ => {
          _skin.ClickSound();
          SortBy(Columns[column].Key);
        });
      }

      _table = Add(page, new ListView(), 0, 2);
      _table.fixedItemHeight = RowHeight;
      _table.selectionType = SelectionType.None;
      _table.style.flexGrow = 1;
      _table.style.minHeight = 0;
      _table.itemsSource = _rows;
      _table.makeItem = () => {
        var row = MakeRow();
        row.RegisterCallback<ClickEvent>(_ => OnRowClicked(row.userData is int index ? index : -1));
        _tooltips.Register(row, () => row.userData is int i && i < _rows.Count
            ? _rows[i].Heading ? "Click to open or close" : _rows[i].Method.FullName : "");
        return row;
      };
      _table.bindItem = BindRow;
      // The game's stylesheets leave the list's scroll area unclipped: rows drew past the window.
      _table.style.overflow = Overflow.Hidden;
      var scroll = _table.Q<ScrollView>();
      if (scroll != null) {
        scroll.contentViewport.style.overflow = Overflow.Hidden;
        scroll.mouseWheelScrollSize = WheelStep;
      }
      _tableScroll = scroll;
      GameSkin.ThinScroller(scroll, 8);
      _table.RegisterCallback<GeometryChangedEvent>(e => {
        if (Mathf.Abs(e.newRect.width - _tableWidth) < 1) return;
        _tableWidth = e.newRect.width;
        ApplyColumns(_tableHeader);
        _table.RefreshItems();
      });

      _details = Add(page, Column(null), 0, 6);
      _details.style.flexShrink = 0;
      _skin.CardBox(_details);
      GameSkin.Padding(_details, 7, 10);
      var title = Row(_details, 8);
      _detailName = Add(title, GameSkin.Text("", 13, true));
      _detailName.style.flexShrink = 0;
      _detailFull = Add(title, GameSkin.Text("", 11, false, GameSkin.Muted), 8);
      _detailFull.style.flexShrink = 1;
      var values = Row(_details, 8, 6);
      var names = new[] { "Share of frame", "Per call", "Worst call", "Runs", "Worker time" };
      for (var i = 0; i < names.Length; i++) {
        var cell = Add(values, Column(null), i > 0 ? 8 : 0);
        cell.style.flexGrow = 1;
        cell.style.flexBasis = 0;
        cell.style.minWidth = 0;
        cell.Add(GameSkin.Text(names[i], 11, false, GameSkin.Muted));
        _detailValues[i] = Add(cell, GameSkin.Text("", 12, true));
      }
      _detailMore = Add(_details, GameSkin.Text("", 11, false, GameSkin.Muted), 0, 5);
      _detailWarn = Add(_details, GameSkin.Text("", 11, false, GameSkin.Highlight), 0, 2);
    }

    private static VisualElement MakeRow() {
      var row = new VisualElement();
      row.style.flexDirection = FlexDirection.Row;
      row.style.alignItems = Align.Center;
      row.style.height = RowHeight;
      row.style.flexShrink = 0;
      GameSkin.Padding(row, 0, 6);
      GameSkin.Rimmed(row, Color.clear, 1, 3);
      for (var i = 0; i < Columns.Length; i++) {
        var label = GameSkin.Text("", 12);
        if (Columns[i].Width <= 0) {
          label.style.flexGrow = 1;
          label.style.flexShrink = 1;
          label.style.minWidth = 0;
        } else {
          label.style.width = Columns[i].Width;
          label.style.flexShrink = 0;
          label.style.marginLeft = 6;
          label.style.unityTextAlign = TextAnchor.MiddleRight;
        }
        row.Add(label);
      }
      return row;
    }

    private void ApplyColumns(VisualElement row) {
      for (var i = 0; i < Columns.Length; i++) Show(row[i], _tableWidth <= 0 || _tableWidth >= Columns[i].From);
    }


    private void BindRow(VisualElement element, int index) {
      element.userData = index;
      ApplyColumns(element);
      if (index < 0 || index >= _rows.Count) return;
      var row = _rows[index];
      var labels = element.Children().Cast<Label>().ToArray();
      if (row.Heading) {
        labels[0].text = (_collapsed.Contains(row.Key) ? "▸ " : "▾ ") + row.Text
            + (row.Hot > 0 ? "  ·  " + row.Hot + " too hot" : "");
        labels[0].style.paddingLeft = row.Depth * 14;
        labels[0].EnableInClassList(GameSkin.Bold, true);
        labels[0].style.color = GameSkin.Ink;
        labels[ColMs].text = row.Total.ToString("F3");
        labels[ColPerCall].text = labels[ColCalls].text = labels[ColTotal].text = "";
        labels[ColWorst].text = row.Worst > 0 ? FormatSmall(row.Worst) : "";
        labels[ColWorkers].text = row.Workers > 0 ? row.Workers.ToString("F3") : "";
        labels[ColShare].text = _data.AverageFrameMs > 0 ? Percent(row.Total / _data.AverageFrameMs) : "";
        foreach (var label in labels) {
          label.EnableInClassList(GameSkin.Bold, true);
          label.style.color = GameSkin.Ink;
        }
        element.style.backgroundColor = GameSkin.GroupRow;
        SetRim(element, Color.clear);
        return;
      }
      var m = row.Method;
      foreach (var label in labels) label.EnableInClassList(GameSkin.Bold, false);
      // The source follows the name, small (cut first when the cell is narrow); left out for the game's own
      // methods and when the table is grouped by source.
      labels[0].text = m.Source == "Game" || _groupMode == GroupMode.Source ? m.Name
          : m.Name + "  <size=10><color=#" + SourceColor + ">" + m.Source + "</color></size>";
      labels[0].style.paddingLeft = row.Depth * 14;
      labels[0].style.color = m.Unmeasured ? GameSkin.Highlight : GameSkin.Ink;
      labels[ColMs].EnableInClassList(GameSkin.Bold, true);
      for (var i = 1; i < labels.Length; i++) labels[i].style.color = m.Unmeasured ? GameSkin.Highlight : GameSkin.Ink;
      if (m.Unmeasured && m.Estimated) {
        // Estimates from bursts, marked ≈.
        labels[ColMs].text = "≈" + m.EstMainMs.ToString("F3");
        labels[ColPerCall].text = "≈" + FormatSmall(m.EstMsPerCall);
        labels[ColCalls].text = "≈" + FormatSmall(m.EstCallsPerFrame);
        labels[ColWorkers].text = "≈" + m.EstWorkerMs.ToString("F3");
        labels[ColShare].text = _data.AverageFrameMs > 0 ? "≈" + Percent(m.EstMainMs / _data.AverageFrameMs) : "—";
        labels[ColWorst].text = labels[ColTotal].text = "—";
      } else if (m.Unmeasured) {
        labels[ColMs].text = "too hot";
        labels[ColPerCall].text = labels[ColWorst].text = labels[ColWorkers].text = labels[ColShare].text
            = labels[ColTotal].text = "—";
        labels[ColCalls].text = _data.HotMethodLimit.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + "+";
      } else {
        var frames = Math.Max(1, _data.FramesRecorded);
        var calls = m.Calls / (double)frames;
        labels[ColMs].text = m.MsPerFrame.ToString("F3");
        labels[ColPerCall].text = m.Calls == 0 ? "—" : FormatSmall((m.MsPerFrame + m.WorkerMsPerFrame) * frames / m.Calls);
        labels[ColWorst].text = m.WorstMs > 0 ? FormatSmall(m.WorstMs) : "—";
        // A single call over a 60 FPS frame stands out: it alone can cause a hitch.
        if (m.WorstMs >= 16.7) labels[ColWorst].style.color = m.WorstMs >= 33.3 ? GameSkin.Bad : GameSkin.Highlight;
        labels[ColCalls].text = FormatSmall(calls);
        labels[ColWorkers].text = m.WorkerMsPerFrame > 0 ? m.WorkerMsPerFrame.ToString("F3") : "—";
        labels[ColShare].text = _data.AverageFrameMs > 0 ? Percent(m.MsPerFrame / _data.AverageFrameMs) : "—";
        labels[ColTotal].text = (m.MsPerFrame * frames).ToString("F0");
      }
      element.style.backgroundColor = index % 2 == 0 ? GameSkin.StripeRow : Color.clear;
      SetRim(element, m.Key == _selected ? GameSkin.Highlight : Color.clear);
    }

    private static void SetRim(VisualElement e, Color color) =>
        e.style.borderTopColor = e.style.borderBottomColor = e.style.borderLeftColor = e.style.borderRightColor = color;

    private void OnRowClicked(int index) {
      if (index < 0 || index >= _rows.Count) return;
      var row = _rows[index];
      _skin.ClickSound();
      if (row.Heading) {
        if (!_collapsed.Add(row.Key)) _collapsed.Remove(row.Key);
        Rebuilt();
        return;
      }
      _selected = _selected == row.Method.Key ? null : row.Method.Key;
      _table.RefreshItems();
      RefreshDetails();
    }

    private static string SourceColor => ColorUtility.ToHtmlStringRGB(GameSkin.Good);

    private void SortBy(SortKey key) {
      if (key == SortKey.Name && (_sort == SortKey.Name || _sort == SortKey.Source)) {
        // The Method heading cycles: name A-Z, name Z-A, source A-Z, source Z-A.
        if (_ascending) _ascending = false;
        else {
          _sort = _sort == SortKey.Name ? SortKey.Source : SortKey.Name;
          _ascending = true;
        }
      } else if (_sort == key) _ascending = !_ascending;
      else {
        _sort = key;
        _ascending = key == SortKey.Name || key == SortKey.Source;
      }
      Rebuilt();
    }

    /// <summary>The table's choices changed: rebuild its rows now and remember the choices.</summary>
    private void Rebuilt() {
      SaveMethodPrefs();
      RefreshMethods();
    }

    private void RefreshMethods() {
      if (_table == null) return;
      foreach (var pair in _groupButtons) pair.Value.Selected = pair.Key == _groupMode;
      foreach (var pair in _filterButtons) pair.Value.Selected = pair.Key == _runFilter;
      for (var i = 0; i < Columns.Length; i++) {
        var label = (Label)_tableHeader[i];
        var sorted = _sort == Columns[i].Key || i == 0 && _sort == SortKey.Source;
        var title = i == 0 && _sort == SortKey.Source ? "Method · by source" : Columns[i].Title;
        label.text = title + (sorted ? _ascending ? " ▲" : " ▼" : "");
        label.style.color = sorted ? GameSkin.Ink : GameSkin.Muted;
      }
      ApplyColumns(_tableHeader);
      var offset = _tableScroll?.scrollOffset ?? Vector2.zero;
      BuildRows();
      _table.RefreshItems();
      // Kept across the once-a-second refresh, within the rows there are now.
      var viewport = _tableScroll?.contentViewport.layout.height ?? float.NaN;
      if (_tableScroll != null && !float.IsNaN(viewport) && !float.IsNaN(offset.y)) {
        offset.y = Mathf.Min(offset.y, Mathf.Max(0, _rows.Count * RowHeight - viewport));
        if (_tableScroll.scrollOffset != offset) _tableScroll.scrollOffset = offset;
      }
      RefreshDetails();
    }

    private void BuildRows() {
      _rows.Clear();
      var methods = _data.Methods.Where(Matches).ToArray();
      if (_groupMode == GroupMode.None) {
        foreach (var method in Sorted(methods)) _rows.Add(new TableRow { Method = method });
        return;
      }
      if (_groupMode == GroupMode.Source) {
        foreach (var group in Groups(methods, method => method.Source)) {
          var key = "source:" + group.Key;
          if (Heading(key, group.Key, 0, group)) foreach (var method in Sorted(group)) _rows.Add(new TableRow { Method = method, Depth = 1 });
        }
        return;
      }
      foreach (var category in Groups(methods, method => method.Category)) {
        var key = "category:" + category.Key;
        if (!Heading(key, category.Key, 0, category)) continue;
        foreach (var sub in Groups(category, method => method.Subcategory)) {
          var subKey = key + ":" + sub.Key;
          if (Heading(subKey, sub.Key, 1, sub)) foreach (var method in Sorted(sub)) _rows.Add(new TableRow { Method = method, Depth = 2 });
        }
      }
    }

    /// <summary>Adds a group's heading; true when the group is open.</summary>
    private bool Heading(string key, string text, int depth, IEnumerable<MethodReading> group) {
      var items = group as IList<MethodReading> ?? group.ToArray();
      _rows.Add(new TableRow {
        Heading = true, Key = key, Text = text, Depth = depth,
        Total = items.Sum(method => method.MsPerFrame), Workers = items.Sum(method => method.WorkerMsPerFrame),
        Worst = items.Count == 0 ? 0 : items.Max(method => method.WorstMs),
        Hot = items.Count(method => method.Unmeasured)
      });
      return !_collapsed.Contains(key);
    }

    private IEnumerable<IGrouping<string, MethodReading>> Groups(IEnumerable<MethodReading> methods,
        Func<MethodReading, string> key) {
      var groups = methods.GroupBy(key);
      return _sort == SortKey.Name || _sort == SortKey.Source
          ? _ascending ? groups.OrderBy(g => g.Key) : groups.OrderByDescending(g => g.Key)
          : _sort == SortKey.Worst ? groups.OrderByDescending(g => g.Max(method => method.WorstMs))
          : groups.OrderByDescending(g => g.Sum(method => method.MsPerFrame));
    }

    private IEnumerable<MethodReading> Sorted(IEnumerable<MethodReading> methods) {
      var frames = Math.Max(1, _data.FramesRecorded);
      Func<MethodReading, double> value = _sort switch {
        SortKey.PerCall => m => m.Unmeasured ? m.Estimated ? m.EstMsPerCall : -1
            : m.Calls == 0 ? -1 : (m.MsPerFrame + m.WorkerMsPerFrame) * frames / m.Calls,
        SortKey.Calls => m => m.Unmeasured ? m.Estimated ? m.EstCallsPerFrame : -1 : m.Calls / (double)frames,
        SortKey.Workers => m => m.Unmeasured ? m.Estimated ? m.EstWorkerMs : -1 : m.WorkerMsPerFrame,
        SortKey.Worst => m => m.Unmeasured ? -1 : m.WorstMs,
        _ => m => m.Unmeasured ? m.Estimated ? m.EstMainMs : -1 : m.MsPerFrame,
      };
      if (_sort == SortKey.Name) return _ascending ? methods.OrderBy(m => m.Name) : methods.OrderByDescending(m => m.Name);
      if (_sort == SortKey.Source)
        return (_ascending ? methods.OrderBy(m => m.Source) : methods.OrderByDescending(m => m.Source))
            .ThenByDescending(m => m.MsPerFrame);
      return _ascending ? methods.OrderBy(value) : methods.OrderByDescending(value);
    }

    private bool Matches(MethodReading method) {
      if (_query.Length > 0 && method.FullName.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0
          && method.Source.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0
          && method.Category.IndexOf(_query, StringComparison.OrdinalIgnoreCase) < 0) return false;
      if (_runFilter == RunFilter.Patches) return method.Patch;
      if (method.Unmeasured) return _runFilter == RunFilter.All;
      if (_runFilter == RunFilter.EveryFrame) return _data.FramesRecorded > 0 && method.Calls >= _data.FramesRecorded * 0.8;
      if (_runFilter == RunFilter.EveryTick) return _data.TicksRecorded > 0 && method.Calls >= _data.TicksRecorded * 0.8;
      return true;
    }

    private void RefreshDetails() {
      if (_details == null) return;
      var method = _data.Methods.FirstOrDefault(item => item.Key == _selected);
      var shown = method.Key != null && _settings.ShowMethodDetails.Value
          && Height >= DetailsMinHeight;
      Show(_details, shown);
      if (!shown) return;
      var frames = Math.Max(1, _data.FramesRecorded);
      _detailName.text = method.Name;
      _detailFull.text = method.FullName;
      var estimated = method.Unmeasured && method.Estimated;
      _detailValues[0].text = _data.AverageFrameMs <= 0 || method.Unmeasured && !estimated ? "unknown"
          : (estimated ? "≈" : "") + ((estimated ? method.EstMainMs : method.MsPerFrame) / _data.AverageFrameMs * 100)
              .ToString("F1") + "%";
      _detailValues[1].text = estimated ? "≈" + FormatSmall(method.EstMsPerCall) + " ms"
          : method.Unmeasured || method.Calls == 0 ? "unknown"
          : FormatSmall((method.MsPerFrame + method.WorkerMsPerFrame) * frames / method.Calls) + " ms";
      _detailValues[2].text = method.Unmeasured || method.WorstMs <= 0 ? "unknown" : FormatSmall(method.WorstMs) + " ms";
      _detailValues[3].text = method.Kind;
      _detailValues[4].text = estimated ? "≈" + method.EstWorkerMs.ToString("F3") + " ms/frame"
          : method.Unmeasured ? "unknown" : method.WorkerMs <= 0 ? "none seen"
          : method.WorkerMsPerFrame.ToString("F3") + " ms/frame";
      _detailMore.text = method.Category + " › " + method.Subcategory + "   ·   " + method.Source
          + "   ·   patches " + method.PatchTargets;
      string note = null;
      if (method.Unmeasured)
        note = (estimated ? "Too hot to time every call: estimated from " + method.Bursts
                + " bursts (one game tick timed every few seconds)."
                : "Too hot to time every call: no burst estimate for this recording.")
            + (method.CalledBy != null ? " Counted in its caller: " + method.CalledBy + "." : " No timed caller found.");
      else if (method.Includes != null) note = "Its own time includes too-hot methods: " + method.Includes + ".";
      _detailWarn.text = note ?? "";
      Show(_detailWarn, note != null);
    }

    private static string FormatSmall(double value) => value >= 100 ? value.ToString("F0")
        : value >= 1 ? value.ToString("F2") : value >= 0.01 ? value.ToString("F3") : value.ToString("F4");


    private void Section(string title, string note = null) {
      var heading = _diagPool.Take("section", () => GameSkin.Text("", 13, true));
      heading.style.marginTop = _diagPool.Count > 1 ? 12 : 0;
      SetText(heading, title);
      if (note == null) return;
      var label = _diagPool.Take("note", () => GameSkin.Text("", 11, false, GameSkin.Muted));
      label.style.marginTop = 2;
      SetText(label, note);
    }

    private void Line(string name, string value) {
      var row = _diagPool.Take("line", () => {
        var line = Row(null, 8);
        line.style.marginTop = 4;
        Add(line, GameSkin.Text("", 12)).style.flexShrink = 1;
        Spacer(line);
        Add(line, GameSkin.Text("", 12, true), 8);
        return line;
      });
      SetText((Label)row[0], name);
      SetText((Label)row[2], value);
    }

    private bool NotRecording(string what) {
      if (_data.Recording) return false;
      Message(_diagPool, "Not measuring: press Record to collect " + what, 12);
      return true;
    }

    private void DrawSystem() {
      if (NotRecording("system diagnostics")) return;
      var d = _data.Diagnostics;
      if (_data.PhaseMode) {
        Section("Shared phases", "Recording averages, exclusive elapsed. Includes game, mods and profiler callbacks; no mod attribution. Worker time overlaps frames.");
        Line("Worker batch timing", _data.PhaseWorkers ? "on · every scheduler batch" : "off · worker elapsed unavailable");
        foreach (var phase in _data.Phases) Line(phase.Name,
            (phase.MainMs / Math.Max(1, _data.SessionFrames)).ToString("F3") + " main ms/frame · "
            + (phase.WorkerMs / Math.Max(1, _data.SessionFrames)).ToString("F3") + " worker ms/frame · "
            + phase.Calls + " calls");
      }
      string Timing(bool available, double ms) => available ? ms.ToString("F2") + " ms" : "unavailable";
      Section("Colony", "The same mods cost more in a bigger colony and at a higher speed.");
      Line("Day " + d.Day + " · " + d.Beavers + " beavers · " + d.Bots + " bots",
          d.Speed.ToString("F1") + "x selected · " + _data.EffectiveSpeed.ToString("F1") + "x effective");
      Section("Simulation progress", "Singleton visits are one bucket in a 129-bucket cycle; forced completion is separate.");
      Line("Singleton visits in range", _data.TicksRecorded.ToString());
      Line("Singleton visits/s", _data.TicksPerSecond.ToString("F2"));
      Line("Completed natural cycles", _data.SimulationProgressAvailable ? _data.NaturalCycles.ToString() : "unavailable");
      Line("Forced completions", _data.SimulationProgressAvailable ? _data.ForcedCycles.ToString() : "unavailable");
      Section("Frame and thread timing", "Unity timings are recording averages. Observed frame time and main thread wait use the selected range.");
      Line("Observed frame average", FormatMs(_data.AverageFrameMs) + " ms");
      Line("Unity CPU frame (recording average)", Timing(d.FrameTimingAvailable, d.CpuFrameMs));
      Line("Unity main thread active", Timing(d.FrameTimingAvailable, d.CpuMainMs));
      Line("Unity render thread active", Timing(d.FrameTimingAvailable, d.CpuRenderMs));
      Line("Unity present wait", Timing(d.FrameTimingAvailable, d.CpuPresentWaitMs));
      Line("Unity GPU frame", Timing(d.GpuTimingAvailable, d.GpuFrameMs));
      Line(_data.PhaseMode ? "Exact Parallelizer.Wait" : "FinishParallelTick envelope (includes bookkeeping)", _data.ParallelWaitMsPerFrame.ToString("F2") + " ms/frame");
      Line("Latest parallel tick duration", d.ParallelTickMs.ToString("F2") + " ms");
      Section("Water timings", "Latest cached whole milliseconds. Publication age unknown; may be stale or disabled. Not a frame average.");
      Line("Mesh / texture update", d.WaterMeshMs < 0 ? "unavailable" : d.WaterMeshMs + " / " + d.WaterTexturesMs + " ms");
      Section("Memory and garbage collection");
      Line("Managed memory used", (d.MonoUsedBytes / 1048576.0).ToString("F1") + " MiB");
      Line("Managed heap size", (d.MonoHeapBytes / 1048576.0).ToString("F1") + " MiB");
      Line("Total allocated memory", (d.TotalAllocatedBytes / 1048576.0).ToString("F1") + " MiB");
      Line("Allocation rate", d.AllocationAvailable ? d.AllocationMiBPerSecond.ToString("F2") + " MiB/s" : "unavailable");
      Line("Collections since start (gen 0 / 1 / 2)", d.Gc0 + " / " + d.Gc1 + " / " + d.Gc2);
      Section("Game's behavior and workplace timers", d.GameTimersEnabled
          ? "Whole-millisecond changes; the game's counters stay intact."
          : "Unavailable. Launch the game with -metrics and turn on this mod setting.");
      foreach (var timer in d.GameTimers) Line(timer.Context + " / " + timer.Name, timer.Milliseconds + " ms total");
      Section("Code ownership", "Module identity matches enabled-mod DLLs. Unknown and ambiguous matches are not assigned to a mod. Receiver, scheduling and content ownership are separate and not measured.");
      Line("Incident observation", _data.IncidentCoverage);
      foreach (var item in _data.OwnershipEvidence) Line(item, "");
    }

    private void DrawStutters() {
      if (NotRecording("stutters")) return;
      if (_data.SustainedSlow)
        Section("Sustained slowdown", "Median frame " + _data.P50Ms.ToString("F0") + " ms (about "
            + (1000.0 / _data.P50Ms).ToString("F0") + " FPS) in the selected range."
            + " Measured methods cover only part of each frame.");
      if (_data.StutterTotal == 0) {
        Message(_diagPool, _data.SustainedSlow
            ? "No isolated stutters. A steady slowdown can stay below the spike threshold."
            : "No isolated stutter yet: no frame over 33 ms and 2.5x the running average.", 12);
        return;
      }
      Section("Causes", _data.StutterTotal + " stutters in the selected range. The likeliest cause of each, read from"
          + " what its frame measured.");
      foreach (var (cause, count, ms) in _data.StutterCauses)
        Line(cause, count + " · " + (ms / count).ToString("F0") + " ms average");
      Section("Recent stutters", "Newest first. Times are into the recording.");
      foreach (var stutter in _data.RecentStutters) {
        var entry = _diagPool.Take("stutter", MakeStutterEntry);
        var head = entry[0];
        SetText((Label)head[0], TimeSpan.FromSeconds(stutter.Seconds).ToString(@"m\:ss"));
        var ms = (Label)head[1];
        SetText(ms, stutter.FrameMs.ToString("F0") + " ms");
        ms.style.color = stutter.FrameMs >= 100 ? GameSkin.Bad : GameSkin.Highlight;
        SetText((Label)head[2], stutter.Cause);
        SetText((Label)entry[1], stutter.Detail);
        SetText((Label)entry[2], StutterCauses.Facts(stutter));
      }
    }

    private static VisualElement MakeStutterEntry() {
      var entry = Column(null);
      entry.style.marginTop = 8;
      var head = Row(entry, 8);
      var time = Add(head, GameSkin.Text("", 11, false, GameSkin.Muted));
      time.style.width = 36;
      var ms = Add(head, GameSkin.Text("", 12, true), 4);
      ms.style.width = 52;
      Add(head, GameSkin.Text("", 12, true), 4).style.flexShrink = 1;
      var detail = Add(entry, GameSkin.Text("", 11), 96, 1);
      detail.style.whiteSpace = WhiteSpace.Normal;
      var facts = Add(entry, GameSkin.Text("", 10, false, GameSkin.Muted), 96, 1);
      facts.style.whiteSpace = WhiteSpace.Normal;
      return entry;
    }

    private static string ShortCause(string cause) => cause switch {
      StutterCauses.Gc => "GC",
      StutterCauses.Profiler => "the profiler",
      StutterCauses.Catchup => "multiple visits",
      StutterCauses.Wait => "waiting for workers",
      StutterCauses.Gpu => "the GPU",
      StutterCauses.Outside => "untimed code",
      _ => cause.IndexOf('.') > 0 ? cause.Substring(0, cause.IndexOf('.')) : cause
    };

    private void DrawModMetrics() {
      if (NotRecording("mod metrics")) return;
      if (_data.ModMetrics.Length == 0) {
        Message(_diagPool, "No mod has sent metrics in this recording.", 12);
        return;
      }
      foreach (var group in _data.ModMetrics.GroupBy(m => m.Source)) {
        Section(group.Key, "Recording totals · gauges show latest value");
        foreach (var metric in group) {
          var value = metric.Kind == "value" ? metric.Latest : metric.Total;
          Line(metric.Name, value.ToString(metric.Unit == "count" ? "F0" : "F2") + " " + metric.Unit
              + (metric.Kind == "worker" || metric.Kind == "main" ? " · " + metric.Calls + " calls"
                  : metric.Kind == "event" ? " · last frame #" + metric.LastFrame : ""));
        }
      }
    }
  }
}
