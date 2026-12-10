using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Timberborn.CoreUI;
using Timberborn.InputSystem;
using Timberborn.SingletonSystem;
using Timberborn.TooltipSystem;
using Timberborn.UILayoutSystem;
using TimberProfiler.Core;
using TimberProfiler.Settings;
using TimberProfiler.UI;
using UnityEngine;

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
    /// <summary>The slowest single call's own time, ms (0 for a too-hot method).</summary>
    public readonly double WorstMs;
    /// <summary>Measured time on worker threads, per frame.</summary>
    public readonly double WorkerMsPerFrame;
    /// <summary>A too-hot method with an estimate from bursts (the Est* values).</summary>
    public readonly bool Estimated;
    public readonly double EstMainMs, EstWorkerMs, EstMsPerCall, EstCallsPerFrame;
    public readonly int Bursts;
    /// <summary>For a caller: the too-hot methods its time includes. For a too-hot method: its timed callers.</summary>
    public readonly string Includes, CalledBy;

    public MethodReading(Probes.Slot slot, long frames, LiveHistory.Reading reading, string calledBy = null) {
      var method = slot.Method;
      var source = slot.Source;
      var name = method.DeclaringType.Name + "." + method.Name;
      var fullName = method.DeclaringType.FullName + "." + method.Name;
      var msPerFrame = slot.TooHot ? 0
          : reading.Main * 1000.0 / Stopwatch.Frequency / Math.Max(1, frames);
      var calls = reading.Calls;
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
      WorkerMs = reading.Worker * 1000.0 / Stopwatch.Frequency;
      WorkerMsPerFrame = slot.TooHot ? 0 : WorkerMs / Math.Max(1, frames);
      WorstMs = slot.TooHot ? 0 : reading.Peak * 1000.0 / Stopwatch.Frequency;
      var estimate = default(Probes.Estimate);
      Estimated = slot.TooHot && Probes.TryEstimate(slot, out estimate);
      EstMainMs = Estimated ? estimate.MainMsPerFrame : 0;
      EstWorkerMs = Estimated ? estimate.WorkerMsPerFrame : 0;
      EstMsPerCall = Estimated ? estimate.MsPerCall : 0;
      EstCallsPerFrame = Estimated ? estimate.CallsPerFrame : 0;
      Bursts = Estimated ? estimate.Bursts : 0;
      Includes = slot.Includes == null || slot.Includes.Count == 0 ? null
          : string.Join(", ", slot.Includes.Select(ShortName));
      CalledBy = calledBy;
      MsText = slot.TooHot ? "—" : msPerFrame.ToString("F3");
      CallsText = calls.ToString();
    }

    internal static string ShortName(string fullName) {
      var method = fullName.LastIndexOf('.');
      var type = method <= 0 ? -1 : fullName.LastIndexOf('.', method - 1);
      return type < 0 ? fullName : fullName.Substring(type + 1);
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
    /// <summary>The commonest cause among the stutters of the recent frames (null when none).</summary>
    public string RecentStutterCause;
    public int StutterTotal;
    public Stutter[] RecentStutters = Array.Empty<Stutter>();
    public (string Cause, int Count, double Ms)[] StutterCauses = Array.Empty<(string, int, double)>();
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
    private readonly DisplaySection _settings;
    private readonly UILayout _layout;
    private readonly GameSkin _skin;
    private readonly ITooltipRegistrar _tooltips;
    private ProfilerPanelView _view;
    private float _lastRefresh;
    private bool _visible;
    private bool _checkShowAtStart = true;

    public ProfilerPanel(Recorder recorder, PanelStack panels, InputBlocker inputBlocker,
        DisplaySection settings, UILayout layout, GameSkin skin, ITooltipRegistrar tooltips) {
      _tooltips = tooltips;
      _recorder = recorder;
      _panels = panels;
      _inputBlocker = inputBlocker;
      _settings = settings;
      _layout = layout;
      _skin = skin;
    }

    public void UpdateSingleton() {
      if (_checkShowAtStart) {
        _checkShowAtStart = false;
        if (_settings.ShowPanelAtStart.Value) SetVisible(true);
      }
      if (!_visible || _view == null) return;
      if (_view.Failed) { SetVisible(false); return; }
      if (_settings.PanelTheme.Value != GameSkin.Theme) {
        // A new theme: the window is rebuilt in it, keeping its place, view and table choices (saved prefs).
        _view.Dispose();
        _view = null;
        SetVisible(true);
      }
      var canShow = !_panels.ContainsPanelBlocker();
      _view.SetShown(canShow);
      if (!canShow || Time.unscaledTime - _lastRefresh < 1f) return;
      _lastRefresh = Time.unscaledTime;
      var started = Stopwatch.GetTimestamp();
      _view.SetReadings(Snapshot());
      _recorder.AddPanelTicks(Stopwatch.GetTimestamp() - started);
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

      var seconds = _settings.Range.Value == "Last minute" ? 60 : 10;
      var live = _recorder.Live;
      live.Select(seconds);
      var stats = _recorder.RecentFrameSummary;
      snapshot.Status = "REC " + TimeSpan.FromSeconds(_recorder.ElapsedSeconds).ToString(@"m\:ss")
          + " · " + Math.Min(seconds, (int)live.Duration) + "s";
      snapshot.RecentMs = snapshot.AverageFrameMs = stats.AverageMs;
      snapshot.Fps = stats.AverageMs > 0 ? 1000 / stats.AverageMs : 0;
      snapshot.P50Ms = stats.P50Ms;
      snapshot.P99Ms = stats.P99Ms;
      snapshot.LowFps = stats.OnePercentLowFps;
      snapshot.FramesRecorded = stats.Count;
      snapshot.TicksRecorded = _recorder.TicksRecorded - live.StartTicks;
      snapshot.TicksPerSecond = live.Duration > 0 ? snapshot.TicksRecorded / live.Duration : 0;
      snapshot.Stutters = snapshot.StutterTotal = stats.Stutters;
      if (stats.Stutters > 0) {
        var recent = _recorder.Stutters.Recent(stats.Stutters).Where(s => s.Frame > live.StartFrame).ToArray();
        var causes = recent.GroupBy(s => s.Cause).OrderByDescending(g => g.Count()).ToArray();
        snapshot.RecentStutterCause = causes.FirstOrDefault()?.Key;
        if (_view.NeedsStutters) {
          snapshot.RecentStutters = recent.Take(100).ToArray();
          snapshot.StutterCauses = causes.Select(g => (g.Key, g.Count(), g.Sum(s => s.FrameMs))).ToArray();
        }
      }
      snapshot.HotMethods = Probes.TooHot.Count;
      if (_view.NeedsSystem && stats.Count > 0) snapshot.ParallelWaitMsPerFrame = Probes.Slots
          .Where(s => s.MethodKind == Probes.Kind.ParallelTickWait).Sum(s => live.Read(s).Main)
          * 1000.0 / Stopwatch.Frequency / stats.Count;
      if (_view.NeedsSystem) snapshot.Diagnostics = _recorder.ReadDiagnostics();
      if (_view.NeedsGraph) snapshot.Frames = _recorder.RecentFrames(300);
      snapshot.Mods = _recorder.ReadSources();
      if (_view.NeedsMetrics) snapshot.ModMetrics = _recorder.ReadModMetrics();
      if (!_view.NeedsMethods) return snapshot;
      var callers = new Dictionary<string, List<string>>();
      foreach (var slot in Probes.Slots) {
        if (slot.Includes == null || slot.TooHot) continue;
        foreach (var name in slot.Includes) {
          if (!callers.TryGetValue(name, out var list)) callers[name] = list = new List<string>();
          list.Add(slot.Method.DeclaringType?.Name + "." + slot.Method.Name);
        }
      }
      snapshot.Methods = Probes.Slots.Where(slot => slot.TooHot || slot.SelfTicks > 0)
          .OrderByDescending(slot => slot.MainSelfTicks)
          .Select(slot => new MethodReading(slot, stats.Count, live.Read(slot, true),
              callers.TryGetValue(slot.Method.DeclaringType?.FullName + "." + slot.Method.Name, out var by)
                  ? string.Join(", ", by) : null)).ToArray();
      return snapshot;
    }

    private void SetVisible(bool visible) {
      if (visible && _view != null && _view.Failed) return;
      _visible = visible;
      if (visible && _view == null) {
        GameSkin.Use(_settings.PanelTheme.Value);
        _view = new ProfilerPanelView(_skin, _recorder, _inputBlocker, _settings, _tooltips);
        _view.ViewChanged += () => _lastRefresh = -1000f;
        _layout.AddAbsoluteItem(_view.Root);
      }
      _view?.SetShown(visible);
      if (visible) _lastRefresh = -1000f;
    }

    public void ToggleVisible() { SetVisible(!_visible); }

    public void Unload() {
      _view?.Dispose();
      _view = null;
      _visible = false;
    }
  }
}
