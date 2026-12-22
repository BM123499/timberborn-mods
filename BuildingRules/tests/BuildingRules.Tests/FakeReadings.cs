using BuildingRules.Core.Blocks;

namespace BuildingRules.Tests {
  internal sealed class FakeReadings : IReadings {
    public readonly Dictionary<(Measure, string), float> Values = new();
    public bool? InputsAvailable { get; set; } = true;
    public Season Season { get; set; } = Season.Temperate;
    public float HoursToday { get; set; } = 10;
    public float WorkEndHours { get; set; } = 16;
    public WireState Wire { get; set; } = WireState.Disconnected;
    public readonly Dictionary<BuildingState, bool> States = new();

    public readonly Dictionary<string, bool> Signals = new();

    public bool? Signal(string id, string name) => Signals.TryGetValue(id, out var v) ? v : null;

    public bool? Is(BuildingState state) => States.TryGetValue(state, out var v) ? v : null;

    public readonly Dictionary<string, string> SettingStates = new();

    public string StateOf(string setting) => SettingStates.TryGetValue(setting, out var v) ? v : null;

    /// <summary>What the last <see cref="Read"/> asked for: which district, and how many days.</summary>
    public (DistrictScope District, int Days) LastAsked;

    public float? Read(Measure measure, string good, DistrictScope district = default, int days = 1) {
      LastAsked = (district, days);
      return Values.TryGetValue((measure, good ?? ""), out var v) ? v : null;
    }

    public readonly Dictionary<string, float> Locals = new();
    public readonly Dictionary<string, List<float>> Globals = new();

    public float? Variable(string name, bool global, Combine combine) {
      if (!global) {
        return Locals.TryGetValue(name, out var v) ? v : 0f;
      }
      return Combines.Of(combine, Globals.TryGetValue(name, out var values) ? values : new List<float>());
    }

    public FakeReadings Set(Measure measure, string good, float value) {
      Values[(measure, good)] = value;
      return this;
    }
  }
}
