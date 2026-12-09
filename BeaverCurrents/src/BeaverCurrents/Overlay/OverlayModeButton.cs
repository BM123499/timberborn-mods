using System;
using System.IO;
using Timberborn.CoreUI;
using Timberborn.InputSystemUI;
using Timberborn.KeyBindingSystemUI;
using Timberborn.SingletonSystem;
using Timberborn.TooltipSystem;
using Timberborn.UILayoutSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverCurrents.Overlay {
  /// <summary>
  /// A top-right square toggle next to the game's water toggle (built like its WaterOpacityTogglePanel) that shows
  /// and hides one mode of the <see cref="WaterFlowOverlay"/>, with its key binding. Showing one mode hides the
  /// other, so every button refreshes when the mode changes. Off after each load. It borrows the water toggle's
  /// style for its size and frame and puts its own icon (Overlay/Icons, embedded in the DLL) over the water drop.
  /// </summary>
  internal abstract class OverlayModeButton : ILoadableSingleton, IUnloadableSingleton {

    private const string WaterToggleClass = "square-toggle--water-opacity";

    /// <summary>For the diagnostic dump: buttons put on screen, and how often they were toggled.</summary>
    internal static int Shown;
    internal static int Toggles;

    private readonly WaterFlowOverlay _overlay;
    private readonly VisualElementLoader _visualElementLoader;
    private readonly UILayout _uiLayout;
    private readonly ITooltipRegistrar _tooltipRegistrar;
    private readonly BindableToggleFactory _bindableToggleFactory;
    private readonly KeyBindingTooltipFactory _keyBindingTooltipFactory;
    private readonly EventBus _eventBus;

    private VisualElement _root;
    private Toggle _toggle;
    private BindableToggle _bindable;
    private VisualElement _icon;
    private Texture2D _iconTexture;

    protected OverlayModeButton(WaterFlowOverlay overlay, VisualElementLoader visualElementLoader, UILayout uiLayout,
                                ITooltipRegistrar tooltipRegistrar, BindableToggleFactory bindableToggleFactory,
                                KeyBindingTooltipFactory keyBindingTooltipFactory, EventBus eventBus) {
      _overlay = overlay;
      _visualElementLoader = visualElementLoader;
      _uiLayout = uiLayout;
      _tooltipRegistrar = tooltipRegistrar;
      _bindableToggleFactory = bindableToggleFactory;
      _keyBindingTooltipFactory = keyBindingTooltipFactory;
      _eventBus = eventBus;
    }

    protected abstract WaterOverlayMode Mode { get; }
    protected abstract string BindingKey { get; }
    protected abstract string ShowLocKey { get; }
    protected abstract string HideLocKey { get; }
    protected abstract int Order { get; }

    /// <summary>The icon's file in Overlay/Icons.</summary>
    protected abstract string IconFile { get; }

    private bool Showing => _overlay.Mode == Mode;

    public void Load() {
      Shown = 0;
      Toggles = 0;
      _root = _visualElementLoader.LoadVisualElement("Common/SquareToggle");
      _tooltipRegistrar.Register(_root, (Func<string>) GetTooltip);
      _toggle = _root.Q<Toggle>("Toggle");
      _toggle.AddToClassList(WaterToggleClass);
      _icon = _toggle.Q(className: "unity-toggle__checkmark");
      if (_icon != null) {
        _iconTexture = LoadIcon();
        if (_iconTexture != null) {
          _icon.style.backgroundImage = new StyleBackground(_iconTexture);
        }
      }
      _overlay.ModeChanged += OnModeChanged;
      UpdateIcon();
      _eventBus.Register(this);
    }

    public void Unload() {
      _overlay.ModeChanged -= OnModeChanged;
      if (_iconTexture != null) {
        UnityEngine.Object.Destroy(_iconTexture);
      }
    }

    [OnEvent]
    public void OnShowPrimaryUI(ShowPrimaryUIEvent showPrimaryUIEvent) {
      _bindable = _bindableToggleFactory.CreateAndBind(_toggle, BindingKey, OnToggled, () => Showing);
      _uiLayout.AddTopRightButton(_root, Order);
      Shown++;
    }

    private void OnToggled(bool show) {
      Toggles++;
      _overlay.Toggle(Mode, show);
    }

    private void OnModeChanged() {
      _bindable?.Update();
      UpdateIcon();
    }

    private void UpdateIcon() {
      if (_icon != null) {
        _icon.style.unityBackgroundImageTintColor = Showing ? Color.white : new Color(1f, 1f, 1f, 0.55f);
      }
    }

    private string GetTooltip() => _keyBindingTooltipFactory.Create(Showing ? HideLocKey : ShowLocKey, BindingKey, null);

    private Texture2D LoadIcon() {
      var name = "BeaverCurrents.Icons." + IconFile;
      using var stream = typeof(OverlayModeButton).Assembly.GetManifestResourceStream(name);
      if (stream == null) {
        Debug.LogWarning($"[BeaverCurrents] Icon not found: {name}");
        return null;
      }
      using var bytes = new MemoryStream();
      stream.CopyTo(bytes);
      var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
          name = "BeaverCurrents" + Mode + "Icon", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
      };
      texture.LoadImage(bytes.ToArray(), true);
      return texture;
    }
  }

  /// <summary>The flow overlay's toggle: an eye over waves with arrows; key "ToggleWaterFlowOverlay".</summary>
  internal class FlowOverlayButton : OverlayModeButton {

    public FlowOverlayButton(WaterFlowOverlay overlay, VisualElementLoader visualElementLoader, UILayout uiLayout,
                             ITooltipRegistrar tooltipRegistrar, BindableToggleFactory bindableToggleFactory,
                             KeyBindingTooltipFactory keyBindingTooltipFactory, EventBus eventBus)
        : base(overlay, visualElementLoader, uiLayout, tooltipRegistrar, bindableToggleFactory,
               keyBindingTooltipFactory, eventBus) {
    }

    protected override WaterOverlayMode Mode => WaterOverlayMode.Flow;
    protected override string BindingKey => "ToggleWaterFlowOverlay";
    protected override string ShowLocKey => "BeaverCurrents.FlowOverlay.Show";
    protected override string HideLocKey => "BeaverCurrents.FlowOverlay.Hide";
    protected override int Order => 3;  // after the water toggle (1) and Beaver Breeze's smog toggle (2)

    protected override string IconFile => "FlowOverlay.png";
  }

  /// <summary>The depth overlay's toggle: an eye, a water surface and a depth gauge; key "ToggleWaterDepthOverlay".</summary>
  internal class DepthOverlayButton : OverlayModeButton {

    public DepthOverlayButton(WaterFlowOverlay overlay, VisualElementLoader visualElementLoader, UILayout uiLayout,
                              ITooltipRegistrar tooltipRegistrar, BindableToggleFactory bindableToggleFactory,
                              KeyBindingTooltipFactory keyBindingTooltipFactory, EventBus eventBus)
        : base(overlay, visualElementLoader, uiLayout, tooltipRegistrar, bindableToggleFactory,
               keyBindingTooltipFactory, eventBus) {
    }

    protected override WaterOverlayMode Mode => WaterOverlayMode.Depth;
    protected override string BindingKey => "ToggleWaterDepthOverlay";
    protected override string ShowLocKey => "BeaverCurrents.DepthOverlay.Show";
    protected override string HideLocKey => "BeaverCurrents.DepthOverlay.Hide";
    protected override int Order => 4;

    protected override string IconFile => "DepthOverlay.png";
  }

  /// <summary>
  /// The contamination overlay's toggle: an eye, waves and a drop with specks; key "ToggleWaterContaminationOverlay".
  /// </summary>
  internal class ContaminationOverlayButton : OverlayModeButton {

    public ContaminationOverlayButton(WaterFlowOverlay overlay, VisualElementLoader visualElementLoader,
                                      UILayout uiLayout, ITooltipRegistrar tooltipRegistrar,
                                      BindableToggleFactory bindableToggleFactory,
                                      KeyBindingTooltipFactory keyBindingTooltipFactory, EventBus eventBus)
        : base(overlay, visualElementLoader, uiLayout, tooltipRegistrar, bindableToggleFactory,
               keyBindingTooltipFactory, eventBus) {
    }

    protected override WaterOverlayMode Mode => WaterOverlayMode.Contamination;
    protected override string BindingKey => "ToggleWaterContaminationOverlay";
    protected override string ShowLocKey => "BeaverCurrents.ContaminationOverlay.Show";
    protected override string HideLocKey => "BeaverCurrents.ContaminationOverlay.Hide";
    protected override int Order => 5;

    protected override string IconFile => "ContaminationOverlay.png";
  }

  /// <summary>The water power overlay's toggle: an eye, waves and a lightning bolt; key "ToggleWaterPowerOverlay".</summary>
  internal class PowerOverlayButton : OverlayModeButton {

    public PowerOverlayButton(WaterFlowOverlay overlay, VisualElementLoader visualElementLoader, UILayout uiLayout,
                              ITooltipRegistrar tooltipRegistrar, BindableToggleFactory bindableToggleFactory,
                              KeyBindingTooltipFactory keyBindingTooltipFactory, EventBus eventBus)
        : base(overlay, visualElementLoader, uiLayout, tooltipRegistrar, bindableToggleFactory,
               keyBindingTooltipFactory, eventBus) {
    }

    protected override WaterOverlayMode Mode => WaterOverlayMode.Power;
    protected override string BindingKey => "ToggleWaterPowerOverlay";
    protected override string ShowLocKey => "BeaverCurrents.PowerOverlay.Show";
    protected override string HideLocKey => "BeaverCurrents.PowerOverlay.Hide";
    protected override int Order => 6;

    protected override string IconFile => "PowerOverlay.png";
  }

  /// <summary>The momentum overlay's toggle: an eye, a swirl and waves; key "ToggleWaterMomentumOverlay".</summary>
  internal class MomentumOverlayButton : OverlayModeButton {

    public MomentumOverlayButton(WaterFlowOverlay overlay, VisualElementLoader visualElementLoader, UILayout uiLayout,
                                 ITooltipRegistrar tooltipRegistrar, BindableToggleFactory bindableToggleFactory,
                                 KeyBindingTooltipFactory keyBindingTooltipFactory, EventBus eventBus)
        : base(overlay, visualElementLoader, uiLayout, tooltipRegistrar, bindableToggleFactory,
               keyBindingTooltipFactory, eventBus) {
    }

    protected override WaterOverlayMode Mode => WaterOverlayMode.Momentum;
    protected override string BindingKey => "ToggleWaterMomentumOverlay";
    protected override string ShowLocKey => "BeaverCurrents.MomentumOverlay.Show";
    protected override string HideLocKey => "BeaverCurrents.MomentumOverlay.Hide";
    protected override int Order => 7;

    protected override string IconFile => "MomentumOverlay.png";
  }
}
