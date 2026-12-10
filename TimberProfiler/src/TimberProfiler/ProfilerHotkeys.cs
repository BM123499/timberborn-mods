using Timberborn.InputSystem;
using Timberborn.InputSystemUI;
using Timberborn.SingletonSystem;
using Timberborn.UILayoutSystem;

namespace TimberProfiler {
  /// <summary>Game key bindings, registered when the primary UI is ready.</summary>
  public sealed class ProfilerHotkeys : ILoadableSingleton, IUnloadableSingleton, IInputProcessor {
    private readonly InputService _input;
    private readonly EventBus _events;
    private readonly Recorder _recorder;
    private readonly ProfilerPanel _panel;
    private bool _registered;

    public ProfilerHotkeys(InputService input, EventBus events, Recorder recorder, ProfilerPanel panel) {
      _input = input;
      _events = events;
      _recorder = recorder;
      _panel = panel;
    }

    public void Load() { _events.Register(this); }

    public void Unload() {
      if (_registered) _input.RemoveInputProcessor(this);
      _events.Unregister(this);
    }

    [OnEvent]
    public void OnShowPrimaryUI(ShowPrimaryUIEvent _) {
      if (_registered) return;
      _input.AddInputProcessor(this);
      _registered = true;
    }

    public bool ProcessInput() {
      if (_input.IsKeyDown("ToggleTimberProfilerPanel")) {
        _panel.ToggleVisible();
        return true;
      }
      if (_input.IsKeyDown("ToggleTimberProfilerRecording")) {
        _recorder.Toggle();
        return true;
      }
      return false;
    }
  }
}
