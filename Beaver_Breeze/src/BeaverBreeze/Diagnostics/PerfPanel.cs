using System;
using System.Text;
using BeaverBreeze.Settings;
using BeaverBreeze.Wind;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace BeaverBreeze.Diagnostics {
  /// <summary>
  /// Alt+P (dev mode only): on-screen performance panel. Once per second it shows FPS, the mod's main-thread cost
  /// (what can lower FPS) and its background jobs (air flow, smog: what uses extra CPU cores, and
  /// whether they keep up with the game ticks).
  /// </summary>
  public class PerfPanel : IUpdatableSingleton, ITickableSingleton, IUnloadableSingleton {

    private const float RefreshSeconds = 1f;

    private readonly BeaverBreezeSettings _settings;
    private readonly WindGridService _windGridService;
    private readonly AirFlowService _airFlowService;
    private readonly SmogService _smogService;

    private GameObject _gameObject;
    private PerfPanelView _view;
    private bool _visible;

    private float _windowStart;
    private int _frames;
    private int _ticks;
    private Snapshot _previous;

    public PerfPanel(BeaverBreezeSettings settings, WindGridService windGridService, AirFlowService airFlowService,
                     SmogService smogService) {
      _settings = settings;
      _windGridService = windGridService;
      _airFlowService = airFlowService;
      _smogService = smogService;
    }

    public void Tick() => _ticks++;

    public void UpdateSingleton() {
      if (!_settings.DevMode) {  // a debug tool: only in the game's dev mode
        if (_visible) {
          SetVisible(false);
        }
        return;
      }
      var keyboard = Keyboard.current;
      if (keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)
          && !keyboard.leftShiftKey.isPressed && !keyboard.rightShiftKey.isPressed  // Alt+Shift+P: recording
          && keyboard.pKey.wasPressedThisFrame) {
        SetVisible(!_visible);
      }
      if (!_visible) {
        return;
      }
      _frames++;
      var elapsed = Time.unscaledTime - _windowStart;
      if (elapsed < RefreshSeconds) {
        return;
      }
      var now = Snapshot.Take();
      _view.Text = Format(now, elapsed);
      _previous = now;
      _windowStart = Time.unscaledTime;
      _frames = 0;
      _ticks = 0;
    }

    public void Unload() {
      if (_gameObject != null) {
        Object.Destroy(_gameObject);
      }
    }

    private void SetVisible(bool visible) {
      _visible = visible;
      if (visible && _gameObject == null) {
        _gameObject = new GameObject("BeaverBreezePerfPanel");
        _view = _gameObject.AddComponent<PerfPanelView>();
      }
      if (_gameObject != null) {
        _gameObject.SetActive(visible);
      }
      if (visible) {
        _previous = Snapshot.Take();
        _windowStart = Time.unscaledTime;
        _frames = 0;
        _ticks = 0;
        _view.Text = "Beaver Breeze performance: measuring...";
      }
    }

    private string Format(Snapshot now, float seconds) {
      var sb = new StringBuilder();
      var fps = _frames / seconds;
      sb.AppendLine("BEAVER BREEZE PERFORMANCE          (Alt+P to close)");
      var recorder = PerfRecorder.Instance;
      if (recorder != null && recorder.IsRecording) {
        var t = (int) recorder.ElapsedSeconds;
        sb.AppendLine($"RECORDING {t / 60:00}:{t % 60:00}   (Alt+Shift+P to stop and write the report)");
      } else {
        sb.AppendLine("Alt+Shift+P: record a detailed report to a file");
      }
      sb.AppendLine($"FPS {fps,5:F1} ({1000f / Mathf.Max(fps, 0.01f),5:F1} ms/frame)   game ticks {_ticks / seconds:F1}/s");
      var grid = _windGridService.Grid;
      if (grid != null) {
        sb.AppendLine($"Air grid {grid.Nx}x{grid.Ny}x{grid.Nz} = {grid.Nx * grid.Ny * grid.Nz:N0} cells "
                      + $"(cell size {_settings.CellSize.Value})");
      }
      sb.AppendLine();

      sb.AppendLine("MAIN THREAD (this is what can lower FPS)");
      sb.AppendLine("                         ms/s   ms/frame   max ms");
      double mainMsPerSecond = 0;
      for (var i = 0; i < BreezePerf.MainThread.Length; i++) {
        var reading = now.Main[i];
        var max = reading.MaxMs;
        var perSecond = (reading.TotalMs - _previous.Main[i].TotalMs) / seconds;
        mainMsPerSecond += perSecond;
        sb.AppendLine($"  {BreezePerf.MainThread[i].Name,-21} {perSecond,6:F2} {perSecond / Mathf.Max(fps, 0.01f),10:F3} {max,8:F2}");
      }
      var frameShare = mainMsPerSecond / 10.0;  // ms per 1000 ms, in %
      sb.AppendLine($"  {"TOTAL",-21} {mainMsPerSecond,6:F2} {mainMsPerSecond / Mathf.Max(fps, 0.01f),10:F3}"
                    + $"   = {frameShare:F1}% of the time");
      var shapes = BreezePerf.AirShapes.Read();
      sb.AppendLine($"  building air shapes: {shapes.Calls} building types measured,");
      sb.AppendLine($"    {shapes.TotalMs:F0} ms in total since the game started (part of the wind grid rebuild)");
      sb.AppendLine();

      sb.AppendLine("AIR FLOW BACKEND: " + _airFlowService.Backend);
      var gpu = _airFlowService.Gpu;
      if (gpu != null) {
        var stepsPerSecond = (now.AirSteps - _previous.AirSteps) / seconds;
        sb.AppendLine($"  air flow: {stepsPerSecond:F0} steps/s = {stepsPerSecond / Mathf.Max(_ticks / seconds, 0.01f):F1} "
                      + $"steps/tick (setting {_settings.AirStepsPerTick.Value}), "
                      + $"momentum {(_settings.AirAdvection.Value ? "on" : "off")}");
        sb.AppendLine($"  smog: {(_settings.SmogEnabled.Value ? $"on the GPU, {_smogService.SmogSubsteps(true)} steps/tick, speed {_settings.SmogSpeedPercent.Value}%" : "off (Smog setting)")}");
        AppendSoil(sb, now, seconds);
        sb.AppendLine($"  {gpu.MemoryMb:F0} MB of GPU memory; results copied back every {_settings.AirReadbackInterval:0.##} s");
        sb.AppendLine("  (GPU time is not measured here: compare FPS with the setting on and off)");
        if (BreezePerf.WarmupMs >= 0) {
          sb.AppendLine($"  last warm-up {BreezePerf.WarmupMs:F0} ms (on load and after grid rebuilds)");
        }
        return sb.ToString();
      }
      sb.AppendLine("BACKGROUND THREADS (extra CPU cores, not FPS)");
      if (!_settings.LiveAirFlow.Value) {
        sb.AppendLine("  air flow: off (Live air flow setting)");
      } else {
        var airDropped = now.AirDropped - _previous.AirDropped;
        var steps = (now.AirSteps - _previous.AirSteps) / (double) Math.Max(1, _ticks);
        AppendJob(sb, "air flow", now.Air, _previous.Air, seconds,
                  $"{steps:F1} steps/tick, up to {Cores(2)} cores, "
                  + $"momentum {(_settings.AirAdvection.Value ? "on" : "off")}", airDropped);
        if (BreezePerf.WarmupMs >= 0) {
          sb.AppendLine($"    last warm-up {BreezePerf.WarmupMs:F0} ms (on load and after grid rebuilds)");
        }
      }
      if (!_settings.SmogEnabled.Value) {
        sb.AppendLine("  smog: off (Smog setting)");
      } else {
        AppendJob(sb, "smog", now.Smog, _previous.Smog, seconds, $"{_smogService.SmogSubsteps(false)} steps/tick, up to {Cores(4)} cores",
                  now.SmogDropped - _previous.SmogDropped);
      }
      AppendSoil(sb, now, seconds);
      return sb.ToString();
    }

    private static void AppendJob(StringBuilder sb, string name, BreezePerf.Reading now,
                                  BreezePerf.Reading previous, float seconds,
                                  string detail, long dropped) {
      var calls = now.Calls - previous.Calls;
      var total = now.TotalMs - previous.TotalMs;
      if (calls == 0) {
        sb.AppendLine($"  {name}: {(dropped > 0 ? "a job is still running" : "idle (not running yet)")}");
      } else {
        var busy = total / (seconds * 10.0);  // % of wall time a job was running
        sb.AppendLine($"  {name}: {total / calls:F1} ms/job (max {now.MaxMs:F1}), {calls / seconds:F1} jobs/s, "
                      + $"busy {busy:F0}% of the time");
        sb.AppendLine($"    {detail}");
      }
      sb.AppendLine(dropped > 0
          ? $"    FALLING BEHIND: {dropped} tick(s) skipped in the last second"
          : "    keeping up with the game");
    }

    private void AppendSoil(StringBuilder sb, Snapshot now, float seconds) {
      var calls = now.Soil.Calls - _previous.Soil.Calls;
      if (calls > 0) {
        var total = now.Soil.TotalMs - _previous.Soil.TotalMs;
        sb.AppendLine($"  soil smog (background thread): {total / calls:F1} ms per update "
                      + $"(max {now.Soil.MaxMs:F1}), {calls / seconds:F1} updates/s");
      }
    }

    private static int Cores(int divisor) => Math.Max(1, Environment.ProcessorCount / divisor);

    private readonly struct Snapshot {
      public readonly BreezePerf.Reading[] Main;
      public readonly BreezePerf.Reading Air;
      public readonly BreezePerf.Reading Smog;
      public readonly BreezePerf.Reading Soil;
      public readonly long AirSteps;
      public readonly long AirDropped;
      public readonly long SmogDropped;

      private Snapshot(BreezePerf.Reading[] main, BreezePerf.Reading air, BreezePerf.Reading smog,
                       BreezePerf.Reading soil, long airSteps, long airDropped, long smogDropped) {
        Main = main;
        Air = air;
        Smog = smog;
        Soil = soil;
        AirSteps = airSteps;
        AirDropped = airDropped;
        SmogDropped = smogDropped;
      }

      public static Snapshot Take() {
        var main = new BreezePerf.Reading[BreezePerf.MainThread.Length];
        for (var i = 0; i < main.Length; i++) {
          main[i] = BreezePerf.MainThread[i].Read();
        }
        return new Snapshot(main, BreezePerf.AirJob.Read(), BreezePerf.SmogJob.Read(), BreezePerf.SoilJob.Read(),
                            BreezePerf.AirSteps, BreezePerf.AirDroppedTicks, BreezePerf.SmogDroppedTicks);
      }
    }

  }

  /// <summary>Draws the panel text with IMGUI (debug only), top right of the screen.</summary>
  public class PerfPanelView : MonoBehaviour {

    public string Text = "";
    private GUIStyle _style;
    private Texture2D _background;

    private void OnGUI() {
      if (_style == null) {
        _background = new Texture2D(1, 1);
        _background.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.75f));
        _background.Apply();
        _style = new GUIStyle(GUI.skin.label) {
            fontSize = 14, alignment = TextAnchor.UpperLeft, wordWrap = false,
            padding = new RectOffset(10, 10, 8, 8),
            normal = { textColor = Color.white, background = _background },
        };
        try {
          _style.font = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Courier New" }, 14);
        } catch (Exception) {
          // Keep the default font.
        }
      }
      var size = _style.CalcSize(new GUIContent(Text));
      GUI.Label(new Rect(Screen.width - size.x - 20, 120, size.x, size.y), Text, _style);
    }

    private void OnDestroy() {
      if (_background != null) {
        Destroy(_background);
      }
    }

  }
}
