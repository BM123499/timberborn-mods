using System;
using System.IO;
using System.Text;
using Timberborn.CoreUI;
using Timberborn.InputSystem;
using Timberborn.InputSystemUI;
using Timberborn.KeyBindingSystemUI;
using Timberborn.Localization;
using Timberborn.SingletonSystem;
using Timberborn.TooltipSystem;
using Timberborn.UILayoutSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverCurrents.Overlay {
  /// <summary>
  /// The one top-right square toggle of the <see cref="WaterFlowOverlay"/>, next to the game's water toggle (built
  /// like its WaterOpacityTogglePanel). Click or "ToggleWaterOverlay" (J) shows / hides the overlay in the last mode
  /// shown (Flow at first); right-click or "NextWaterOverlay" (Shift+J) goes to the next mode, "PreviousWaterOverlay"
  /// (Ctrl+J) to the one before, showing the overlay if it was hidden. Modes in <see cref="Cycle"/> order, wrapping.
  /// The icon is the current (or last) mode's, dimmed while hidden. Off after each load. It borrows the water
  /// toggle's style for its size and frame and puts its icons (Overlay/Icons, embedded in the DLL) over the drop.
  /// </summary>
  internal class OverlayModeButton : ILoadableSingleton, IUnloadableSingleton, IInputProcessor {

    private const string WaterToggleClass = "square-toggle--water-opacity";
    private const string ToggleKey = "ToggleWaterOverlay";
    private const string NextKey = "NextWaterOverlay";
    private const string PreviousKey = "PreviousWaterOverlay";
    private const int Order = 3;

    /// <summary>The modes the button cycles through, in order.</summary>
    internal static readonly WaterOverlayMode[] Cycle = {
        WaterOverlayMode.Flow, WaterOverlayMode.Depth, WaterOverlayMode.Contamination, WaterOverlayMode.Power,
        WaterOverlayMode.Momentum,
    };

    /// <summary>For the diagnostic dump: buttons put on screen, and how often the overlay was toggled or cycled.</summary>
    internal static int Shown;
    internal static int Toggles;

    private readonly WaterFlowOverlay _overlay;
    private readonly VisualElementLoader _visualElementLoader;
    private readonly UILayout _uiLayout;
    private readonly ITooltipRegistrar _tooltipRegistrar;
    private readonly BindableToggleFactory _bindableToggleFactory;
    private readonly KeyBindingDescriber _keyBindingDescriber;
    private readonly InputService _inputService;
    private readonly ILoc _loc;
    private readonly EventBus _eventBus;

    private readonly Texture2D[] _icons = new Texture2D[Cycle.Length];
    private VisualElement _root;
    private Toggle _toggle;
    private BindableToggle _bindable;
    private VisualElement _icon;
    private bool _processing;

    /// <summary>The mode the button shows (or would show): the last mode shown.</summary>
    private WaterOverlayMode _last = WaterOverlayMode.Flow;

    public OverlayModeButton(WaterFlowOverlay overlay, VisualElementLoader visualElementLoader, UILayout uiLayout,
                             ITooltipRegistrar tooltipRegistrar, BindableToggleFactory bindableToggleFactory,
                             KeyBindingDescriber keyBindingDescriber, InputService inputService, ILoc loc,
                             EventBus eventBus) {
      _overlay = overlay;
      _visualElementLoader = visualElementLoader;
      _uiLayout = uiLayout;
      _tooltipRegistrar = tooltipRegistrar;
      _bindableToggleFactory = bindableToggleFactory;
      _keyBindingDescriber = keyBindingDescriber;
      _inputService = inputService;
      _loc = loc;
      _eventBus = eventBus;
    }

    private bool Showing => _overlay.Visible;

    public void Load() {
      Shown = 0;
      Toggles = 0;
      _root = _visualElementLoader.LoadVisualElement("Common/SquareToggle");
      _tooltipRegistrar.Register(_root, (Func<string>) GetTooltip);
      _toggle = _root.Q<Toggle>("Toggle");
      _toggle.AddToClassList(WaterToggleClass);
      _icon = _toggle.Q(className: "unity-toggle__checkmark");
      for (var i = 0; i < Cycle.Length; i++) {
        _icons[i] = LoadIcon(Cycle[i]);
      }
      // Right-click: the next mode (the toggle itself only reacts to the left button).
      _root.RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
      _overlay.ModeChanged += OnModeChanged;
      UpdateIcon();
      _eventBus.Register(this);
    }

    public void Unload() {
      _overlay.ModeChanged -= OnModeChanged;
      if (_processing) {
        _inputService.RemoveInputProcessor(this);
        _processing = false;
      }
      foreach (var icon in _icons) {
        if (icon != null) {
          UnityEngine.Object.Destroy(icon);
        }
      }
    }

    [OnEvent]
    public void OnShowPrimaryUI(ShowPrimaryUIEvent showPrimaryUIEvent) {
      _bindable = _bindableToggleFactory.CreateAndBind(_toggle, ToggleKey, OnToggled, () => Showing);
      if (!_processing) {
        _inputService.AddInputProcessor(this);
        _processing = true;
      }
      _uiLayout.AddTopRightButton(_root, Order);
      Shown++;
    }

    /// <summary>Shift+J / Ctrl+J: the next / previous mode.</summary>
    public bool ProcessInput() {
      if (_toggle == null || !_toggle.enabledInHierarchy) {
        return false;
      }
      if (_inputService.IsKeyDown(NextKey)) {
        Step(1);
        return true;
      }
      if (_inputService.IsKeyDown(PreviousKey)) {
        Step(-1);
        return true;
      }
      return false;
    }

    private void OnPointerDown(PointerDownEvent evt) {
      if (evt.button == 1) {
        Step(1);
        evt.StopPropagation();
      }
    }

    private void OnToggled(bool show) {
      Toggles++;
      _overlay.Mode = show ? _last : WaterOverlayMode.Off;
    }

    /// <summary>Shows the mode <paramref name="step"/> places after the current (or last) one, wrapping.</summary>
    private void Step(int step) {
      Toggles++;
      var i = Array.IndexOf(Cycle, _last);
      var next = Cycle[((i < 0 ? 0 : i) + step + Cycle.Length) % Cycle.Length];
      _last = next;
      _overlay.Mode = next;
      // The mode may not have changed (one mode only): refresh anyway.
      OnModeChanged();
    }

    private void OnModeChanged() {
      if (_overlay.Mode != WaterOverlayMode.Off && Array.IndexOf(Cycle, _overlay.Mode) >= 0) {
        _last = _overlay.Mode;
      }
      _bindable?.Update();
      UpdateIcon();
    }

    private void UpdateIcon() {
      if (_icon == null) {
        return;
      }
      var texture = _icons[Math.Max(0, Array.IndexOf(Cycle, _last))];
      if (texture != null) {
        _icon.style.backgroundImage = new StyleBackground(texture);
      }
      _icon.style.unityBackgroundImageTintColor = Showing ? Color.white : new Color(1f, 1f, 1f, 0.55f);
    }

    private string GetTooltip() {
      var sb = new StringBuilder();
      sb.AppendLine(_loc.T(Showing ? "BeaverCurrents.Overlay.Showing" : "BeaverCurrents.Overlay.Hidden",
                           _loc.T(ModeLocKey(_last))));
      if (_last == WaterOverlayMode.Contamination || _last == WaterOverlayMode.Momentum) {
        sb.AppendLine(_loc.T("BeaverCurrents.Overlay.Legend." + _last));
      }
      var i = Array.IndexOf(Cycle, _last);
      var next = Cycle[(i + 1) % Cycle.Length];
      var previous = Cycle[(i - 1 + Cycle.Length) % Cycle.Length];
      sb.AppendLine(Line("BeaverCurrents.Overlay.ShowHide", ToggleKey));
      sb.AppendLine(Line("BeaverCurrents.Overlay.Next", NextKey, _loc.T(ModeLocKey(next))));
      sb.Append(Line("BeaverCurrents.Overlay.Previous", PreviousKey, _loc.T(ModeLocKey(previous))));
      return sb.ToString();
    }

    /// <summary>A tooltip line, with its key binding's text when it has one.</summary>
    private string Line(string locKey, string bindingKey, string mode = null) {
      var text = mode == null ? _loc.T(locKey) : _loc.T(locKey, mode);
      return _keyBindingDescriber.TryGetKeyBindingText(bindingKey, out var keys) ? $"{text}: {keys}" : text;
    }

    private static string ModeLocKey(WaterOverlayMode mode) => "BeaverCurrents.Overlay.Mode." + mode;

    private static Texture2D LoadIcon(WaterOverlayMode mode) {
      var name = "BeaverCurrents.Icons." + mode + "Overlay.png";
      using var stream = typeof(OverlayModeButton).Assembly.GetManifestResourceStream(name);
      if (stream == null) {
        Debug.LogWarning($"[BeaverCurrents] Icon not found: {name}");
        return null;
      }
      using var bytes = new MemoryStream();
      stream.CopyTo(bytes);
      var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
          name = "BeaverCurrents" + mode + "Icon", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
      };
      texture.LoadImage(bytes.ToArray(), true);
      return texture;
    }
  }
}
