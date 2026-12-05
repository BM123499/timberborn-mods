using System;
using Timberborn.AssetSystem;
using Timberborn.CoreUI;
using Timberborn.InputSystemUI;
using Timberborn.KeyBindingSystemUI;
using Timberborn.SingletonSystem;
using Timberborn.TooltipSystem;
using Timberborn.UILayoutSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Top-right square toggle next to the game's water toggle (built like its WaterOpacityTogglePanel): hides and
  /// shows the smog visuals (haze and puffs; AirVisualsService.SmogHidden), key binding "ToggleSmogVisibility"
  /// (KeyBinding.ToggleSmogVisibility.blueprint.json). Not saved: smog shows again after a load, like the water.
  /// It borrows the water toggle's style class for the icon's size and frame, and puts its own icon over the water
  /// drop: the sprite Data/Sprites/BeaverBreeze/SmogToggleIcon (eye over a cloud), dimmed with a red slash while the
  /// smog is hidden.
  /// </summary>
  internal class SmogToggleButton : ILoadableSingleton, IUnloadableSingleton {

    private const string WaterToggleClass = "square-toggle--water-opacity";
    private const string BindingKey = "ToggleSmogVisibility";
    private const string ShowLocKey = "BeaverBreeze.SmogVisibility.Show";
    private const string HideLocKey = "BeaverBreeze.SmogVisibility.Hide";
    private const int Order = 2;  // right after the water toggle (1)
    private const string IconPath = "Sprites/BeaverBreeze/SmogToggleIcon";
    private static readonly Color HiddenTint = new(1f, 1f, 1f, 0.55f);
    private static readonly Color SlashColor = new(0.75f, 0.18f, 0.12f);

    private readonly AirVisualsService _airVisuals;
    private readonly VisualElementLoader _visualElementLoader;
    private readonly UILayout _uiLayout;
    private readonly ITooltipRegistrar _tooltipRegistrar;
    private readonly BindableToggleFactory _bindableToggleFactory;
    private readonly KeyBindingTooltipFactory _keyBindingTooltipFactory;
    private readonly EventBus _eventBus;
    private readonly IAssetLoader _assetLoader;

    private VisualElement _root;
    private Toggle _toggle;
    private VisualElement _icon;
    private VisualElement _slash;
    private Texture2D _slashTexture;

    public SmogToggleButton(AirVisualsService airVisuals, VisualElementLoader visualElementLoader, UILayout uiLayout,
                            ITooltipRegistrar tooltipRegistrar, BindableToggleFactory bindableToggleFactory,
                            KeyBindingTooltipFactory keyBindingTooltipFactory, EventBus eventBus,
                            IAssetLoader assetLoader) {
      _airVisuals = airVisuals;
      _visualElementLoader = visualElementLoader;
      _uiLayout = uiLayout;
      _tooltipRegistrar = tooltipRegistrar;
      _bindableToggleFactory = bindableToggleFactory;
      _keyBindingTooltipFactory = keyBindingTooltipFactory;
      _eventBus = eventBus;
      _assetLoader = assetLoader;
    }

    public void Load() {
      _root = _visualElementLoader.LoadVisualElement("Common/SquareToggle");
      _tooltipRegistrar.Register(_root, (Func<string>) GetTooltip);
      _toggle = _root.Q<Toggle>("Toggle");
      _toggle.AddToClassList(WaterToggleClass);
      var icon = _toggle.Q(className: "unity-toggle__checkmark");
      var sprite = _assetLoader.LoadSafe<Sprite>(IconPath);
      if (sprite != null && icon != null) {
        _icon = icon;
        _icon.style.backgroundImage = new StyleBackground(sprite);
        _slashTexture = Slash();
        _slash = new VisualElement { pickingMode = PickingMode.Ignore };
        _slash.style.position = Position.Absolute;
        _slash.style.left = _slash.style.top = _slash.style.right = _slash.style.bottom = 0f;
        _slash.style.backgroundImage = new StyleBackground(_slashTexture);
        _icon.Add(_slash);
      } else {
        Debug.LogWarning($"[BeaverBreeze] {IconPath} not found: the smog toggle keeps the water icon");
      }
      UpdateIcon();
      _eventBus.Register(this);
    }

    public void Unload() {
      if (_slashTexture != null) {
        UnityEngine.Object.Destroy(_slashTexture);
      }
    }

    [OnEvent]
    public void OnShowPrimaryUI(ShowPrimaryUIEvent showPrimaryUIEvent) {
      _bindableToggleFactory.CreateAndBind(_toggle, BindingKey, OnToggled, () => _airVisuals.SmogHidden);
      _uiLayout.AddTopRightButton(_root, Order);
    }

    private void OnToggled(bool hide) {
      _airVisuals.SmogHidden = hide;
      UpdateIcon();
    }

    private void UpdateIcon() {
      if (_icon == null) {
        return;
      }
      var hidden = _airVisuals.SmogHidden;
      _icon.style.unityBackgroundImageTintColor = hidden ? HiddenTint : Color.white;
      _slash.style.display = hidden ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private string GetTooltip() =>
        _keyBindingTooltipFactory.Create(_airVisuals.SmogHidden ? ShowLocKey : HideLocKey, BindingKey, null);

    /// <summary>A red slash from the top left to the bottom right, laid over the sprite while the smog is hidden.</summary>
    private static Texture2D Slash() {
      const int size = 64;
      return RenderObjects.MakeTexture("BeaverBreezeSmogSlash", size, size, (x, y) => {
        float px = x + 0.5f, py = y + 0.5f;  // y counts from the bottom
        var c = SlashColor;
        var line = Mathf.Abs(px + py - size) / Mathf.Sqrt(2f);  // distance to the diagonal
        c.a = px <= 12f || px >= size - 12f ? 0f : Mathf.Clamp01(3.5f - line);
        return c;
      });
    }
  }
}
