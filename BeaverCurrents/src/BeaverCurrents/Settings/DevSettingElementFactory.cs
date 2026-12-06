using ModSettings.CommonUI;
using ModSettings.Core;
using ModSettings.CoreUI;
using Timberborn.Debugging;
using UnityEngine.UIElements;

namespace BeaverCurrents.Settings {
  /// <summary>
  /// Hides the settings for testing the mod (<see cref="CurrentsSection.IsDev"/>) unless the game is in dev mode
  /// (Alt+Shift+Z). Mod Settings builds a row from the first factory that takes it, highest priority first, each time
  /// the screen opens: this one takes a dev row outside dev mode and gives it an empty, hidden element.
  /// </summary>
  internal class DevSettingElementFactory : IModSettingElementFactory {

    private readonly DevModeManager _devMode;

    public DevSettingElementFactory(DevModeManager devMode) => _devMode = devMode;

    public int Priority => 1000;  // above every other factory, ours included (StepSliderElementFactory, 200)

    public bool TryCreateElement(ModSetting modSetting, out IModSettingElement element) {
      if (_devMode.Enabled || !CurrentsSection.IsDev(modSetting)) {
        element = null;
        return false;
      }
      var hidden = new VisualElement();
      hidden.style.display = DisplayStyle.None;
      element = new ModSettingElement(hidden, modSetting);
      return true;
    }
  }
}
