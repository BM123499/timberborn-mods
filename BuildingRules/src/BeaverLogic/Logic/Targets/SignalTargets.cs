using System;
using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;
using Timberborn.Illumination;
using Timberborn.Localization;
using UnityEngine;

namespace BeaverLogic.Logic {

  internal sealed class SignalTarget : IStateTarget {
    private readonly Automator _automator;
    public SignalTarget(Automator automator, ILoc loc) {
      _automator = automator;
      Options = new[] { new StateOption("on", loc.T("BeaverLogic.State.LeverOn")),
          new StateOption("off", loc.T("BeaverLogic.State.LeverOff")) };
    }
    // Keep the saved lever identifier for all transmitter output actions.
    public string Setting => Settings.Lever;
    public string TitleLocKey => "BeaverLogic.Setting.lever";
    public IReadOnlyList<StateOption> Options { get; }
    public string Current => _automator.State == AutomatorState.On ? "on" : "off";
    public void Set(string state) => AutomationControl.Write(_automator, state == "on");
  }

  /// <summary>A lever on or off: drives the game's wires.</summary>
  internal sealed class LeverTarget : IStateTarget {
    public const string On = "on";
    public const string Off = "off";
    private readonly Lever _lever;
    private readonly StateOption[] _options;

    public LeverTarget(Lever lever, ILoc loc) {
      _lever = lever;
      _options = new[] {
          new StateOption(On, loc.T("BeaverLogic.State.LeverOn")),
          new StateOption(Off, loc.T("BeaverLogic.State.LeverOff")),
      };
    }

    public string Setting => Settings.Lever;
    public string TitleLocKey => "BeaverLogic.Setting.lever";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _lever.IsOn ? On : Off;
    public void Set(string id) => _lever.SwitchState(id == On);
  }

  /// <summary>
  /// The colour of a building's light (levers, indicators, lanterns…): the game's preset colours, or its default.
  /// Ids are the colour in hex ("d97d20"), so a colour typed by hand reads back as itself.
  /// </summary>
  internal sealed class ColorTarget : IStateTarget {
    public const string Default = "default";
    public const string CustomPrefix = "custom/";
    private readonly CustomizableIlluminator _light;
    private readonly ILoc _loc;
    private readonly StateOption[] _options;

    public ColorTarget(CustomizableIlluminator light, IlluminationService illumination, ILoc loc) {
      _light = light;
      _loc = loc;
      var colors = illumination.PresetColors.ToList();
      var names = colors.Select(NameOf).ToList();
      var options = new List<StateOption> { new(Default, loc.T("BeaverLogic.Color.Default")) };
      for (var i = 0; i < colors.Count; i++) {
        var hex = HexOf(colors[i]);
        // Never the hex code: a second colour with the same name is numbered.
        var same = names.Take(i).Count(n => n == names[i]);
        options.Add(new StateOption(hex, same > 0 ? names[i] + " " + (same + 1) : names[i]));
      }
      _options = options.ToArray();
    }

    public string Setting => Settings.Color;
    public string TitleLocKey => "BeaverLogic.Setting.color";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _light.IsCustomized ? HexOf(_light.CustomColor) : Default;

    public string Label(string state) {
      foreach (var option in _options) {
        if (option.Id == state) return option.Label;
      }
      return TryParse(state, out var color) ? "#" + HexOf(color).ToUpperInvariant() : state;
    }

    public void Set(string id) {
      if (_light.IsLocked) {
        return;
      }
      if (id == Default) {
        _light.SetIsCustomized(false);
      } else if (TryParse(id, out var color)) {
        _light.SetIsCustomized(true);
        _light.SetCustomColor(color);
      }
    }

    public static string HexOf(Color color) => ColorUtility.ToHtmlStringRGB(color).ToLowerInvariant();

    public static bool TryParse(string id, out Color color) => ColorUtility.TryParseHtmlString("#" +
        (id != null && id.StartsWith(CustomPrefix, StringComparison.Ordinal) ? id.Substring(CustomPrefix.Length) : id), out color);

    /// <summary>A plain name for a colour: its hue, or white / grey / black when it has little colour.</summary>
    private string NameOf(Color color) {
      Color.RGBToHSV(color, out var h, out var s, out var v);
      var key = v < 0.2f ? "Black" : s < 0.15f ? (v > 0.8f ? "White" : "Grey")
          : (h * 360f) switch {
            < 8f => "Red",
            < 25f => "DarkOrange",
            < 45f => "Orange",
            < 70f => "Yellow",
            < 165f => "Green",
            // The pale blues are "Light blue", the deeper ones "Blue".
            < 260f => s < 0.45f ? "Cyan" : "Blue",
            < 295f => "Purple",
            < 340f => "Pink",
            _ => "Red",
          };
      return _loc.T("BeaverLogic.Color." + key);
    }
  }

}
