using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Timberborn.Localization;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>One state a several-state building can take: its id in the program and its label.</summary>
  public readonly struct StateOption {
    public readonly string Id;
    public readonly string Label;

    public StateOption(string id, string label) {
      Id = id;
      Label = label;
    }
  }

  /// <summary>A building with several states the program can set: a gate, a floodgate, a workshop's recipe.</summary>
  public interface IStateTarget {
    /// <summary>The setting it drives (<see cref="BuildingRules.Core.Blocks.Settings"/>).</summary>
    string Setting { get; }
    /// <summary>The root block's title: "Floodgate height is…".</summary>
    string TitleLocKey { get; }
    IReadOnlyList<StateOption> Options { get; }
    /// <summary>The state the building is in now (as an option id), or null when it's in none of them.</summary>
    string Current { get; }
    void Set(string id);
  }

  /// <summary>
  /// A two-state setting of a building that also has the game's "Automatic" mode (gate, clutch, water source
  /// regulator). While the rules set it the building is left on Automatic, and follows the rules in place of its wire
  /// (Patches/AutomaticModePatches). The player leaving that mode is how they take it over.
  /// </summary>
  internal interface IAutomaticTarget : IStateTarget {
    /// <summary>The building is on the game's "Automatic".</summary>
    bool Automatic { get; }
    /// <summary>Back to a plain mode, as the rules last had it: they stop setting it.</summary>
    void Release(string state);
  }

  /// <summary>
  /// A setting that is a number (floodgate height, fill depth, outflow limit): an action takes any value in
  /// [0, <see cref="Max"/>], typed or stepped, not only one of <see cref="IStateTarget.Options"/> (presets for the
  /// pickers). Ids are the value in invariant culture; <see cref="Other"/> is a state that isn't a number ("no limit").
  /// </summary>
  public interface INumberTarget {
    /// <summary>The lowest value (0 for most; a firework's heading goes down to -180).</summary>
    float Min { get; }
    float Max { get; }
    /// <summary>One − / + step.</summary>
    float Step { get; }
    /// <summary>"m": after the number in the editor.</summary>
    string Unit { get; }
    /// <summary>The state that isn't a number, or null.</summary>
    string Other { get; }
    /// <summary>The value of a state; null for <see cref="Other"/> or an id that isn't a number.</summary>
    float? ValueOf(string id);
    string IdOf(float value);
    string Label(string id);
  }

  /// <summary>Ids and labels of number states.</summary>
  internal static class NumberIds {
    /// <summary>Values are kept to two decimals (the game's own steps are 0.05 and 0.01).</summary>
    public static float Round(float value) => Mathf.Round(value * 100f) / 100f;

    public static float? Parse(string id) =>
        float.TryParse(id, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
  }

  /// <summary>
  /// The id of a value, made again only when the value changed: a setting's current state is asked on every check.
  /// </summary>
  internal struct LastId<T> where T : struct, IEquatable<T> {
    private T _value;
    private string _id;

    public bool Has(T value, out string id) {
      id = _id;
      return id != null && _value.Equals(value);
    }

    public string Keep(T value, string id) {
      _value = value;
      return _id = id;
    }
  }

  /// <summary>A whole-number setting (a firework's heading, pitch or distance, an unstable core's radius).</summary>
  internal sealed class WholeNumberTarget : IStateTarget, INumberTarget {
    private readonly Func<int> _get;
    private readonly Action<int> _set;
    private readonly string _labelKey;
    private readonly ILoc _loc;
    private readonly StateOption[] _options;

    public WholeNumberTarget(string setting, int min, int max, int step, string unit, string labelKey, Func<int> get,
                             Action<int> set, ILoc loc, params int[] presets) {
      Setting = setting;
      Min = min;
      Max = max;
      Step = step;
      Unit = unit;
      _labelKey = labelKey;
      _get = get;
      _set = set;
      _loc = loc;
      _options = presets.Select(p => IdOf(p)).Select(id => new StateOption(id, Label(id))).ToArray();
    }

    public string Setting { get; }
    public string TitleLocKey => "BuildingRules.Setting." + Setting;
    public IReadOnlyList<StateOption> Options => _options;
    private LastId<int> _last;
    public string Current => _get() is var v && _last.Has(v, out var id) ? id : _last.Keep(v, IdOf(v));

    public void Set(string id) {
      if (ValueOf(id) is { } value) {
        _set(Mathf.Clamp(Mathf.RoundToInt(value), (int) Min, (int) Max));
      }
    }

    public float Min { get; }
    public float Max { get; }
    public float Step { get; }
    public string Unit { get; }
    public string Other => null;
    public float? ValueOf(string id) => NumberIds.Parse(id);
    public string IdOf(float value) => Mathf.RoundToInt(value).ToString(CultureInfo.InvariantCulture);

    public string Label(string id) =>
        ValueOf(id) is { } v ? _loc.T(_labelKey, Mathf.RoundToInt(v).ToString(CultureInfo.CurrentCulture)) : id;
  }

}
