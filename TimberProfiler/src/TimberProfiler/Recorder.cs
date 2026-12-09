using System;
using System.Diagnostics;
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
          .Append(',').Append(_ticks).AppendLine();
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
      _csv.Clear().AppendLine("frame,frame_ms,cumulative_ticks");
      try {
        Probes.Install(_singletons, new SourceMap(_mods));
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
      report.AppendLine("TIMED METHODS (self and inclusive time; game methods patched by mods belong to Game)");
      foreach (var slot in Probes.Slots.OrderByDescending(s => s.SelfTicks).Take(100)) {
        report.AppendLine("  " + slot.Source + " | " + slot.Method.DeclaringType.FullName + "." + slot.Method.Name
            + " | self " + (slot.SelfTicks * 1000.0 / Stopwatch.Frequency).ToString("F3")
            + " ms | total " + (slot.Ticks * 1000.0 / Stopwatch.Frequency).ToString("F3")
            + " ms | " + slot.Calls + " calls");
      }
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
  }

  public sealed class ProfilerFocusWatcher : MonoBehaviour {
    public Recorder Recorder;

    private void OnApplicationFocus(bool focused) {
      Recorder?.SetFocus(focused);
    }
  }
}

