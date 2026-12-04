using System;
using System.Linq;
using Timberborn.CoreUI;
using Timberborn.InputSystemUI;
using Timberborn.KeyBindingSystem;
using Timberborn.KeyBindingSystemUI;
using Timberborn.Localization;
using Timberborn.SingletonSystem;
using Timberborn.TooltipSystem;
using Timberborn.UILayoutSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Top-right square toggle next to the game's water toggle (built like its WaterOpacityTogglePanel): hides and
  /// shows the smog visuals (haze and puffs; AirVisualsService.SmogHidden), key binding "ToggleSmogVisibility".
  /// Not saved: smog shows again after a load, like the water. It borrows the water toggle's style class for the
  /// icon's size and frame, and draws its own cloud icon over the water drop.
  /// </summary>
  internal class SmogToggleButton : ILoadableSingleton, IUnloadableSingleton {

    private const string WaterToggleClass = "square-toggle--water-opacity";
    private const string BindingKey = "ToggleSmogVisibility";
    private const string ShowLocKey = "BeaverBreeze.SmogVisibility.Show";
    private const string HideLocKey = "BeaverBreeze.SmogVisibility.Hide";
    private const int Order = 2;  // right after the water toggle (1)

    private readonly AirVisualsService _airVisuals;
    private readonly VisualElementLoader _visualElementLoader;
    private readonly UILayout _uiLayout;
    private readonly ITooltipRegistrar _tooltipRegistrar;
    private readonly BindableToggleFactory _bindableToggleFactory;
    private readonly KeyBindingTooltipFactory _keyBindingTooltipFactory;
    private readonly EventBus _eventBus;
    private readonly KeyBindingRegistry _keyBindingRegistry;
    private readonly ILoc _loc;

    private VisualElement _root;
    private bool _hasKeyBinding;
    private Toggle _toggle;
    private VisualElement _icon;
    private Texture2D _shown, _hidden;

    public SmogToggleButton(AirVisualsService airVisuals, VisualElementLoader visualElementLoader, UILayout uiLayout,
                            ITooltipRegistrar tooltipRegistrar, BindableToggleFactory bindableToggleFactory,
                            KeyBindingTooltipFactory keyBindingTooltipFactory, EventBus eventBus,
                            KeyBindingRegistry keyBindingRegistry, ILoc loc) {
      _airVisuals = airVisuals;
      _visualElementLoader = visualElementLoader;
      _uiLayout = uiLayout;
      _tooltipRegistrar = tooltipRegistrar;
      _bindableToggleFactory = bindableToggleFactory;
      _keyBindingTooltipFactory = keyBindingTooltipFactory;
      _eventBus = eventBus;
      _keyBindingRegistry = keyBindingRegistry;
      _loc = loc;
    }

    public void Load() {
      _root = _visualElementLoader.LoadVisualElement("Common/SquareToggle");
      _tooltipRegistrar.Register(_root, (Func<string>) GetTooltip);
      _toggle = _root.Q<Toggle>("Toggle");
      _toggle.AddToClassList(WaterToggleClass);
      _icon = _toggle.Q(className: "unity-toggle__checkmark");
      _shown = CloudIcon(false);
      _hidden = CloudIcon(true);
      UpdateIcon();
      _eventBus.Register(this);
    }

    public void Unload() {
      if (_shown != null) {
        UnityEngine.Object.Destroy(_shown);
      }
      if (_hidden != null) {
        UnityEngine.Object.Destroy(_hidden);
      }
    }

    [OnEvent]
    public void OnShowPrimaryUI(ShowPrimaryUIEvent showPrimaryUIEvent) {
      // An unknown binding id would throw on every input frame: without our key binding spec, click only.
      _hasKeyBinding = _keyBindingRegistry.KeyBindings.Any(k => k.Id == BindingKey);
      if (_hasKeyBinding) {
        _bindableToggleFactory.CreateAndBind(_toggle, BindingKey, OnToggled, () => _airVisuals.SmogHidden);
      } else {
        Debug.LogWarning($"[BeaverBreeze] Key binding {BindingKey} not found: the smog toggle has no hotkey");
        _toggle.SetValueWithoutNotify(_airVisuals.SmogHidden);
        _toggle.RegisterValueChangedCallback(e => OnToggled(e.newValue));
      }
      _uiLayout.AddTopRightButton(_root, Order);
    }

    private void OnToggled(bool hide) {
      _airVisuals.SmogHidden = hide;
      UpdateIcon();
    }

    private void UpdateIcon() {
      if (_icon != null) {
        _icon.style.backgroundImage = new StyleBackground(_airVisuals.SmogHidden ? _hidden : _shown);
      }
    }

    private string GetTooltip() {
      var locKey = _airVisuals.SmogHidden ? ShowLocKey : HideLocKey;
      return _hasKeyBinding ? _keyBindingTooltipFactory.Create(locKey, BindingKey, null) : _loc.T(locKey);
    }

    /// <summary>A light cloud of overlapping puffs; crossed out and dimmer when the smog is hidden.</summary>
    private static Texture2D CloudIcon(bool crossed) {
      const int size = 64;
      var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) {
          name = crossed ? "BeaverBreezeSmogHidden" : "BeaverBreezeSmogShown",
          wrapMode = TextureWrapMode.Clamp,
          filterMode = FilterMode.Bilinear,
      };
      // Puffs (centre x, y from the bottom, radius) and a flat base, in pixels.
      var puffs = new[] {
          new Vector3(20f, 27f, 10f), new Vector3(33f, 33f, 14f), new Vector3(46f, 27f, 10f),
          new Vector3(27f, 22f, 9f), new Vector3(40f, 22f, 9f),
      };
      var fill = new Color(0.93f, 0.89f, 0.80f);
      var outline = new Color(0.30f, 0.26f, 0.21f);
      var pixels = new Color[size * size];
      for (var y = 0; y < size; y++) {
        for (var x = 0; x < size; x++) {
          float px = x + 0.5f, py = y + 0.5f;
          // Signed distance to the cloud (negative inside), clipped flat at the bottom.
          var d = float.MaxValue;
          foreach (var p in puffs) {
            d = Mathf.Min(d, Vector2.Distance(new Vector2(px, py), new Vector2(p.x, p.y)) - p.z);
          }
          d = Mathf.Min(d, Mathf.Max(Mathf.Max(16f - px, px - 50f), Mathf.Max(14f - py, py - 26f)));  // flat base
          d = Mathf.Max(d, 14f - py);
          var a = Mathf.Clamp01(0.5f - d);                              // anti-aliased edge
          var c = Color.Lerp(outline, fill, Mathf.Clamp01(-d - 2.5f));  // 3 px dark outline inside the edge
          if (crossed) {
            c = Color.Lerp(c, outline, 0.35f);
            a *= 0.65f;
            // A red slash from the top left to the bottom right (y counts from the bottom).
            var line = Mathf.Abs(px + py - size) / Mathf.Sqrt(2f);
            if (px > 12f && px < size - 12f) {
              var s = Mathf.Clamp01(3.5f - line);
              c = Color.Lerp(c, new Color(0.75f, 0.18f, 0.12f), s);
              a = Mathf.Max(a, s);
            }
          }
          pixels[y * size + x] = new Color(c.r, c.g, c.b, a);
        }
      }
      texture.SetPixels(pixels);
      texture.Apply(false, true);
      return texture;
    }
  }
}
