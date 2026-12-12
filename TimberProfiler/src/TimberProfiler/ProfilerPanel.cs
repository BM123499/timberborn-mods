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
  public sealed class ProfilerPanel : IUpdatableSingleton, IUnloadableSingleton {
    private readonly Recorder _recorder;
    private readonly PanelStack _panels;
    private readonly InputBlocker _inputBlocker;
    private readonly DisplaySection _settings;
    private readonly RecordingSection _recording;
    private readonly UILayout _layout;
    private readonly GameSkin _skin;
    private readonly ITooltipRegistrar _tooltips;
    private ProfilerPanelView _view;
    private float _lastRefresh;
    private bool _visible;
    private bool _checkShowAtStart = true;

    public ProfilerPanel(Recorder recorder, PanelStack panels, InputBlocker inputBlocker,
        DisplaySection settings, RecordingSection recording, UILayout layout, GameSkin skin,
        ITooltipRegistrar tooltips) {
      _recording = recording;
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
      if (_view != null && _view.Failed) SetVisible(false);
      // Live measuring runs while the panel is open (hidden behind a game menu counts as open).
      _recorder.SetLive(_visible && _recording.LiveWhileOpen.Value);
      if (!_visible || _view == null) return;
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
        PhaseMode = _recorder.PhaseMode,
        IncidentCoverage = _recorder.IncidentCoverage,
        OwnershipEvidence = _recorder.SourceEvidence,
        PhaseWorkers = _recorder.PhaseWorkers,
        Phases = _recorder.ReadPhases(),
        SessionFrames = _recorder.Frames,
        Saving = _recorder.SavesReport,
        FrameOnly = _recorder.FrameOnly,
        DeepMod = _recorder.SavesReport ? _recorder.DeepMod : null,
        Starting = _recorder.IsStarting,
        LastReportName = _recorder.LastReportPath == null ? null : Path.GetFileName(_recorder.LastReportPath)
      };
      if (!snapshot.Recording) {
        snapshot.Status = snapshot.Starting || _recorder.IsStartingLive ? "Starting" : "Ready";
        var idle = _recorder.IdleFrameSummary;
        snapshot.Fps = idle.AverageMs > 0 ? 1000 / idle.AverageMs : 0;
        snapshot.RecentMs = snapshot.AverageFrameMs = idle.AverageMs;
        snapshot.P50Ms = idle.P50Ms;
        snapshot.P99Ms = idle.P99Ms;
        snapshot.LowFps = idle.OnePercentLowFps;
        snapshot.Stutters = idle.Stutters;
        if (_view.NeedsGraph) snapshot.Frames = _recorder.IdleFrames;
        return snapshot;
      }

      var seconds = _settings.Range.Value == "Last minute" ? 60 : 10;
      var live = _recorder.Live;
      live.Select(seconds);
      var stats = _recorder.RecentFrameSummary;
      snapshot.Status = (snapshot.Saving ? "REC " + TimeSpan.FromSeconds(_recorder.ElapsedSeconds).ToString(@"m\:ss")
          : "LIVE") + " · " + Math.Min(seconds, (int)live.Duration) + "s"
          + (snapshot.FrameOnly ? " · frame only" : snapshot.PhaseMode ? " · phases (trial)" : "");
      snapshot.RecentMs = snapshot.AverageFrameMs = stats.AverageMs;
      snapshot.Fps = stats.AverageMs > 0 ? 1000 / stats.AverageMs : 0;
      snapshot.P50Ms = stats.P50Ms;
      snapshot.P99Ms = stats.P99Ms;
      snapshot.LowFps = stats.OnePercentLowFps;
      snapshot.FramesRecorded = stats.Count;
      snapshot.TicksRecorded = _recorder.TicksRecorded - live.StartTicks;
      snapshot.TicksPerSecond = live.Duration > 0 ? snapshot.TicksRecorded / live.Duration : 0;
      snapshot.SimulationProgressAvailable = _recorder.SimulationProgressAvailable;
      snapshot.NaturalCycles = _recorder.AcceptedProgress.NaturalCycles - live.StartNaturalCycles;
      snapshot.ForcedCycles = _recorder.AcceptedProgress.ForcedCycles - live.StartForcedCycles;
      snapshot.RequestedBuckets = _recorder.AcceptedProgress.RequestedBuckets;
      snapshot.EffectiveSpeed = Time.timeScale;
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
      snapshot.HotMethodLimit = _recorder.HotMethodLimit;
      if (_view.NeedsSystem && stats.Count > 0) snapshot.ParallelWaitMsPerFrame = Probes.Slots
          .Where(s => s.MethodKind == Probes.Kind.ParallelTickWait).Sum(s => live.Read(s).Main)
          * 1000.0 / Stopwatch.Frequency / stats.Count;
      if (_view.NeedsSystem) snapshot.Diagnostics = _recorder.ReadDiagnostics();
      if (_view.NeedsGraph) snapshot.Frames = _recorder.RecentFrames(300);
      snapshot.Mods = _recorder.ReadSources();
      if (_view.NeedsMetrics) snapshot.ModMetrics = _recorder.ReadModMetrics();
      if (!_view.NeedsMethods) return snapshot;
      RefreshDescriptors();
      snapshot.Methods = Probes.Slots.Select(slot => (slot, reading: live.Read(slot, true)))
          .Where(item => item.slot.TooHot || item.reading.Calls > 0)
          .Select(item => new MethodReading(item.slot, stats.Count, item.reading, _descriptors[item.slot])).ToArray();
      return snapshot;
    }

    private readonly Dictionary<Probes.Slot, MethodDescriptor> _descriptors = new();
    private int _descriptorVersion = -1;

    private void RefreshDescriptors() {
      if (_descriptorVersion == Probes.MetadataVersion && _descriptors.Count == Probes.Slots.Count) return;
      _descriptorVersion = Probes.MetadataVersion;
      _descriptors.Clear();
      var callers = new Dictionary<string, List<string>>();
      foreach (var slot in Probes.Slots) {
        if (slot.Includes == null || slot.TooHot) continue;
        foreach (var name in slot.Includes) {
          if (!callers.TryGetValue(name, out var list)) callers[name] = list = new List<string>();
          list.Add(slot.Method.DeclaringType?.Name + "." + slot.Method.Name);
        }
      }
      foreach (var slot in Probes.Slots) {
        callers.TryGetValue(slot.Method.DeclaringType?.FullName + "." + slot.Method.Name, out var names);
        _descriptors[slot] = new MethodDescriptor(slot, names == null ? null : string.Join(", ", names));
      }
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
