namespace BeaverLogic.Core.Blocks {

  /// <summary>What a program can read about its building and the world. The game implements it; tests fake it.</summary>
  public interface IReadings {
    /// <summary>The value, or null when it can't be read for this building (no such good, no water here...).</summary>
    float? Read(Measure measure, string good);

    /// <summary>Null when the building has no recipe with ingredients.</summary>
    bool? InputsAvailable { get; }

    Season Season { get; }

    /// <summary>0..24.</summary>
    float HoursToday { get; }

    /// <summary>When the working hours end (they start at 0).</summary>
    float WorkEndHours { get; }

    WireState Wire { get; }

    /// <summary>Null when it doesn't apply to this building (no recipe, no power...).</summary>
    bool? Is(BuildingState state);

    /// <summary>The state one of the building's settings is in now (an option id), or null when it hasn't it.</summary>
    string StateOf(string setting);
  }
}
