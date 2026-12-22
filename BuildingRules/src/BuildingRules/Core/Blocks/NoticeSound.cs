using System;

namespace BuildingRules.Core.Blocks {

  /// <summary>
  /// A warning's sound, from the game's speaker sounds (built in, or the player's own files): played once each time
  /// the warning starts, or repeated while it lasts; heard everywhere, or near the building. Kept after the warning's
  /// icon as "~once.all.Id" (the id escaped: the player's file names may hold any character); none: nothing.
  /// </summary>
  public readonly struct NoticeSound : IEquatable<NoticeSound> {
    public const char Separator = '~';
    public static readonly NoticeSound None = new("", false, false);

    /// <summary>The game's sound id; empty: no sound.</summary>
    public readonly string Id;
    public readonly bool Repeat;
    /// <summary>Heard near the building (3D) rather than everywhere.</summary>
    public readonly bool Near;

    public NoticeSound(string id, bool repeat, bool near) {
      Id = id ?? "";
      Repeat = repeat;
      Near = near;
    }

    public bool Plays => Id.Length > 0;

    public NoticeSound WithId(string id) => new(id, Repeat, Near);
    public NoticeSound WithRepeat(bool repeat) => new(Id, repeat, Near);
    public NoticeSound WithNear(bool near) => new(Id, Repeat, near);

    public static NoticeSound Parse(string text) {
      if (string.IsNullOrEmpty(text)) {
        return None;
      }
      var parts = text.Split(new[] { '.' }, 3);
      if (parts.Length < 3) {
        return None;
      }
      string id;
      try {
        id = Uri.UnescapeDataString(parts[2]);
      } catch (Exception) {
        return None;
      }
      return new NoticeSound(id, parts[0] == "repeat", parts[1] == "near");
    }

    public override string ToString() =>
        Plays ? (Repeat ? "repeat" : "once") + "." + (Near ? "near" : "all") + "." + Uri.EscapeDataString(Id) : "";

    public bool Equals(NoticeSound other) => Id == other.Id && Repeat == other.Repeat && Near == other.Near;
    public override bool Equals(object obj) => obj is NoticeSound other && Equals(other);
    public override int GetHashCode() => ToString().GetHashCode();
    public static bool operator ==(NoticeSound a, NoticeSound b) => a.Equals(b);
    public static bool operator !=(NoticeSound a, NoticeSound b) => !a.Equals(b);
  }
}
