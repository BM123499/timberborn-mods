using System.Collections.Generic;
using ModSettings.Common;
using ModSettings.CommonUI;
using ModSettings.Core;
using ModSettings.CoreUI;
using Timberborn.CoreUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverCurrents.Settings {
  /// <summary>
  /// A slider over a fixed list of choices, spaced as the mod likes (not one apart): stored as the position in the
  /// list (0..n-1), shown with the choice's label. Drawn by <see cref="StepSliderElementFactory"/>; Mod Settings'
  /// own int slider would show the bare position.
  /// </summary>
  public class StepSliderModSetting : RangeIntModSetting {

    public IReadOnlyList<string> Labels { get; }

    public StepSliderModSetting(int defaultIndex, string[] labels, ModSettingDescriptor descriptor)
        : base(defaultIndex, 0, labels.Length - 1, descriptor) {
      Labels = labels;
    }

    public string Label => Labels[Mathf.Clamp(Value, 0, Labels.Count - 1)];
  }

  /// <summary>
  /// Draws <see cref="StepSliderModSetting"/>: Mod Settings' slider element (same look), snapping to whole positions
  /// and labelled with the choice. Ranked above Mod Settings' slider factory (priority 100), which would claim it too.
  /// </summary>
  internal class StepSliderElementFactory : IModSettingElementFactory {

    private readonly VisualElementLoader _visualElementLoader;
    private readonly ModSettingDescriptorInitializer _descriptorInitializer;

    public StepSliderElementFactory(VisualElementLoader visualElementLoader,
                                    ModSettingDescriptorInitializer descriptorInitializer) {
      _visualElementLoader = visualElementLoader;
      _descriptorInitializer = descriptorInitializer;
    }

    public int Priority => 200;

    public bool TryCreateElement(ModSetting modSetting, out IModSettingElement element) {
      if (modSetting is not StepSliderModSetting setting) {
        element = null;
        return false;
      }
      var root = _visualElementLoader.LoadVisualElement("ModSettings/SliderIntModSettingElement");
      _descriptorInitializer.Initialize(root.Q<VisualElement>("Descriptor"), setting);
      var label = root.Q<Label>("Value");
      var slider = root.Q<Slider>("Slider");
      slider.lowValue = setting.MinValue;
      slider.highValue = setting.MaxValue;
      slider.value = setting.Value;
      slider.RegisterValueChangedCallback(change => {
        setting.SetValue(Mathf.RoundToInt(change.newValue));
        slider.SetValueWithoutNotify(setting.Value);
        label.text = setting.Label;
      });
      label.text = setting.Label;
      setting.ValueChanged += (_, value) => {
        slider.SetValueWithoutNotify(value);
        label.text = setting.Label;
      };
      element = new ModSettingElement(root, setting);
      return true;
    }
  }
}
