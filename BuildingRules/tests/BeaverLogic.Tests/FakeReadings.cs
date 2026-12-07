using BeaverLogic.Core.Blocks;

namespace BeaverLogic.Tests {
  internal sealed class FakeReadings : IReadings {
    public readonly Dictionary<(Measure, string), float> Values = new();
    public bool? InputsAvailable { get; set; } = true;
    public Season Season { get; set; } = Season.Temperate;
    public float HoursToday { get; set; } = 10;
    public float WorkEndHours { get; set; } = 16;
    public WireState Wire { get; set; } = WireState.Disconnected;
    public readonly Dictionary<BuildingState, bool> States = new();

    public bool? Is(BuildingState state) => States.TryGetValue(state, out var v) ? v : null;

    public readonly Dictionary<string, string> SettingStates = new();

    public string StateOf(string setting) => SettingStates.TryGetValue(setting, out var v) ? v : null;

    public float? Read(Measure measure, string good) =>
        Values.TryGetValue((measure, good ?? ""), out var v) ? v : null;

    public FakeReadings Set(Measure measure, string good, float value) {
      Values[(measure, good)] = value;
      return this;
    }
  }
}
