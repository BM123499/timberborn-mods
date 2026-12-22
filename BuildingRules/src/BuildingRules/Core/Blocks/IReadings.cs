namespace BuildingRules.Core.Blocks {

  /// <summary>What a program can read about its building and the world. The game implements it; tests fake it.</summary>
  public interface IReadings {
    /// <summary>
    /// The value, or null when it can't be read for this building (no such good, no water here...). District measures
    /// read the <paramref name="district"/> chosen (the building's own by default); daily ones average the last
    /// <paramref name="days"/> days.
    /// </summary>
    float? Read(Measure measure, string good, DistrictScope district = default, int days = 1);

    /// <summary>Null when the building has no recipe with ingredients.</summary>
    bool? InputsAvailable { get; }

    Season Season { get; }

    /// <summary>0..24.</summary>
    float HoursToday { get; }

    /// <summary>When the working hours end (they start at 0).</summary>
    float WorkEndHours { get; }

    WireState Wire { get; }

    /// <summary>Another building's signal; null: it's gone, in error, or none chosen.</summary>
    bool? Signal(string id, string name);

    /// <summary>Null when it doesn't apply to this building (no recipe, no power...).</summary>
    bool? Is(BuildingState state);

    /// <summary>The state one of the building's settings is in now (an option id), or null when it hasn't it.</summary>
    string StateOf(string setting);

    /// <summary>
    /// A variable: this building's own (never set: 0), or a global one, its buildings' values combined (none: see
    /// <see cref="Combines.Of"/>).
    /// </summary>
    float? Variable(string name, bool global, Combine combine);
  }
}
