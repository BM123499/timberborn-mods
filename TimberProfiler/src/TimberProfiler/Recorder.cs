using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Timberborn.Modding;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

namespace TimberProfiler {
  public sealed class Recorder : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton,
      IUpdatableSingleton, ILateUpdatableSingleton {
    private readonly ISingletonRepository _singletons;
    private readonly ModRepository _mods;
    private ITickableSingletonService _tickService;
    private long _start;
    private long _last;
    private long _focusLostAt;
    private long _unfocusedTicks;
    private long _unfocusedFrames;
    private GameObject _focusWatcher;
    private long _ticks;
    private long _frames;
    private double _frameMs;
    private bool _pendingStart;
    private bool _pendingStop;
    private readonly StringBuilder _csv = new StringBuilder();
    private readonly List<ModColumn> _modColumns = new List<ModColumn>();
    private sealed class ModColumn {
      public string Name;
      public string CsvName;
      public Probes.Slot[] Slots;
      public long LastMainTicks;
    }
    public static Recorder Instance { get; private set; }
    public bool IsRecording { get; private set; }
    public bool IsStarting => _pendingStart;
    public bool IsStopping => _pendingStop;
    public long Frames => _frames;
    public double AverageFrameMs => _frames == 0 ? 0 : _frameMs / _frames;
    public double ElapsedSeconds => IsRecording ? ActiveSeconds(Stopwatch.GetTimestamp()) : 0;
    public double TicksPerSecond => ElapsedSeconds <= 0 ? 0 : _ticks / ElapsedSeconds;

    public Recorder(ISingletonRepository singletons, ModRepository mods) {
      _singletons = singletons;
      _mods = mods;
    }

    public void Load() {
      Instance = this;
      _focusWatcher = new GameObject("TimberProfilerFocusWatcher");
      _focusWatcher.AddComponent<ProfilerFocusWatcher>().Recorder = this;
      _tickService = _singletons.GetSingletons<ILoadableSingleton>()
          .OfType<ITickableSingletonService>().FirstOrDefault();
    }

    public void Unload() {
      if (IsRecording) Stop();
      Probes.Uninstall();
      if (_focusWatcher != null) UnityEngine.Object.Destroy(_focusWatcher);
      Instance = null;
    }

    public void Tick() {
      ApplyPending(insideTick: true);
      Probes.RemoveHotMethods(_frames);
      if (IsRecording) _ticks++;
    }

    public void UpdateSingleton() {
      if (IsRecording) SetFocus(Application.isFocused);
      var keyboard = Keyboard.current;
      if (keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)
          && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed)
          && keyboard.pKey.wasPressedThisFrame) Toggle();
      if (keyboard != null && keyboard.f9Key.wasPressedThisFrame) Toggle();
      if (IsRecording && ElapsedSeconds > 600) _pendingStop = true;
      ApplyPending(insideTick: false);
    }

    public void LateUpdateSingleton() {
      if (!IsRecording) return;
      var now = Stopwatch.GetTimestamp();
      if (_focusLostAt != 0) _unfocusedFrames++;
      if (_last == 0) {
        _last = now;
        return;
      }
      var ms = (now - _last) * 1000.0 / Stopwatch.Frequency;
      _last = now;
      _frames++;
      _frameMs += ms;
      _csv.Append(_frames).Append(',').Append(ms.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
          .Append(',').Append(_ticks);
      foreach (var mod in _modColumns) {
        long total = 0;
        foreach (var slot in mod.Slots) if (!slot.TooHot) total += slot.MainSelfTicks;
        _csv.Append(',').Append((Math.Max(0, total - mod.LastMainTicks) * 1000.0 / Stopwatch.Frequency)
            .ToString("F4", CultureInfo.InvariantCulture));
        mod.LastMainTicks = total;
      }
      _csv.AppendLine();
    }

    public void Toggle() {
      if (IsRecording) _pendingStop = true;
      else _pendingStart = !_pendingStart;
    }

    internal void SetFocus(bool focused) {
      if (!IsRecording) return;
      var now = Stopwatch.GetTimestamp();
      if (!focused && _focusLostAt == 0) {
        _focusLostAt = now;
        _unfocusedFrames = 0;
      } else if (focused && _focusLostAt != 0) {
        if (_unfocusedFrames == 0) {
          _unfocusedTicks += now - _focusLostAt;
          _last = 0;
        }
        _focusLostAt = 0;
      }
    }

    private double ActiveSeconds(long now) {
      var inactive = _unfocusedTicks + (_focusLostAt != 0 && _unfocusedFrames == 0 ? now - _focusLostAt : 0);
      return Math.Max(0, (now - _start - inactive) / (double)Stopwatch.Frequency);
    }

    private void ApplyPending(bool insideTick) {
      if (!_pendingStart && !_pendingStop) return;
      if (!insideTick && _tickService != null && !_tickService.ParalleTicklIsFinished) return;
      if (_pendingStop) {
        _pendingStop = false;
        Stop();
      } else {
        _pendingStart = false;
        Start();
      }
    }

    private void Start() {
      _ticks = _frames = 0;
      _frameMs = 0;
      _modColumns.Clear();
      try {
        Probes.Install(_singletons, new SourceMap(_mods));
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in _mods.EnabledMods) {
          var baseName = "mod_" + new string(mod.DisplayName.ToLowerInvariant()
              .Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_') + "_ms";
          var csvName = baseName;
          for (var suffix = 2; !usedNames.Add(csvName); suffix++) csvName = baseName + "_" + suffix;
          _modColumns.Add(new ModColumn {
            Name = mod.DisplayName,
            CsvName = csvName,
            Slots = Probes.Slots.Where(s => s.Source == mod.DisplayName).ToArray()
          });
        }
        _csv.Clear().Append("frame,frame_ms,cumulative_ticks");
        foreach (var mod in _modColumns) _csv.Append(',').Append(mod.CsvName);
        _csv.AppendLine();
        _start = _last = Stopwatch.GetTimestamp();
        _unfocusedTicks = 0;
        _focusLostAt = Application.isFocused ? 0 : _start;
        _unfocusedFrames = 0;
        IsRecording = true;
        Debug.Log("[TimberProfiler] Recording started, " + Probes.Slots.Count + " methods hooked");
      } catch (Exception e) {
        Probes.Uninstall();
        Debug.LogError("[TimberProfiler] Recording could not start: " + e);
      }
    }

    private void Stop() {
      var seconds = ActiveSeconds(Stopwatch.GetTimestamp());
      IsRecording = false;
      Probes.Uninstall();
      var report = new StringBuilder();
      report.AppendLine("TIMBER PROFILER");
      report.AppendLine("Recorded duration: " + seconds.ToString("F1") + " s (unfocused pauses excluded)");
      report.AppendLine("Frames: " + _frames + ", average: " + (_frames == 0 ? 0 : _frameMs / _frames).ToString("F3") + " ms");
      report.AppendLine("Ticks: " + _ticks + ", actual ticks/s: " + (seconds == 0 ? 0 : _ticks / seconds).ToString("F2"));
      report.AppendLine("Enabled mods:");
      foreach (var mod in _mods.EnabledMods) report.AppendLine("  " + mod.DisplayName + " " + mod.Manifest.Version.Full);
      report.AppendLine("INITIAL HOOK COVERAGE (hot methods may have been removed during recording)");
      foreach (var kind in Probes.Slots.GroupBy(s => s.MethodKind).OrderBy(g => g.Key))
        report.AppendLine("  " + kind.Key + ": " + kind.Count() + " methods");
      report.AppendLine("PER MOD (observed main-thread self time only; hot methods omitted; patch code is part of the total)");
      report.AppendLine("  Game methods patched by mods remain under Game; time inside transpilers cannot be separated.");
      foreach (var mod in _modColumns.OrderByDescending(m => m.Slots.Where(s => !s.TooHot).Sum(s => s.MainSelfTicks))) {
        var measured = mod.Slots.Where(s => !s.TooHot).ToArray();
        var total = measured.Sum(s => s.MainSelfTicks);
        var patches = measured.Where(s => s.IsPatchCode).Sum(s => s.MainSelfTicks);
        report.AppendLine("  " + mod.Name + ": " + Ms(total).ToString("F3") + " ms total, "
            + (_frames == 0 ? 0 : Ms(total) / _frames).ToString("F3") + " ms/frame; patch code "
            + Ms(patches).ToString("F3") + " ms total");
        foreach (var slot in measured.OrderByDescending(s => s.MainSelfTicks).Take(10)) {
          report.AppendLine("    " + slot.MethodKind + " "
              + slot.Method.DeclaringType.FullName + "." + slot.Method.Name + " | "
              + Ms(slot.MainSelfTicks).ToString("F3") + " ms main-thread self | " + slot.Calls + " calls (all threads)");
        }
      }
      report.AppendLine("TIMED METHODS (self and inclusive time across all threads; game methods patched by mods belong to Game)");
      foreach (var slot in Probes.Slots.OrderByDescending(s => s.SelfTicks).Take(100)) {
        report.AppendLine("  " + slot.Source + " | " + slot.MethodKind + " | "
            + slot.Method.DeclaringType.FullName + "." + slot.Method.Name
            + " | self " + Ms(slot.SelfTicks).ToString("F3")
            + " ms | total " + Ms(slot.Ticks).ToString("F3")
            + " ms | " + slot.Calls + " calls");
      }
      report.AppendLine("PATCH HOOKS WITH NO OBSERVED CALLS (may be inlined or conditionally skipped)");
      foreach (var slot in Probes.Slots.Where(Probes.PatchHookNotMeasurable))
        report.AppendLine("  " + slot.Source + " | " + slot.Method.DeclaringType.FullName + "." + slot.Method.Name);
      report.AppendLine("Hook failures: " + Probes.Failures);
      report.AppendLine("TOO HOT TO TIME (over 2,000 calls per frame)");
      foreach (var name in Probes.TooHot) report.AppendLine("  " + name);
      var folder = Path.Combine(Application.persistentDataPath, "TimberProfiler");
      Directory.CreateDirectory(folder);
      var stem = Path.Combine(folder, "TimberProfiler_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
      File.WriteAllText(stem + ".txt", report.ToString());
      File.WriteAllText(stem + ".csv", _csv.ToString());
      Debug.Log("[TimberProfiler] Report written to " + stem + ".txt");
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
  }

  public sealed class ProfilerFocusWatcher : MonoBehaviour {
    public Recorder Recorder;

    private void OnApplicationFocus(bool focused) {
      Recorder?.SetFocus(focused);
    }
  }
}

