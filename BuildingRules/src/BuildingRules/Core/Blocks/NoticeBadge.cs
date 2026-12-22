using System;

namespace BuildingRules.Core.Blocks {

  /// <summary>
  /// A warning icon the player makes: a badge (shape, ring colour, centre) with a symbol on it (a good's icon, the
  /// centre of one of the game's status icons, or nothing). Kept in <see cref="NoticeState.Sprite"/> as
  /// "@shape.ring.centre.symbol", symbol "g:Plank" (a good), "s:Hunger" (a status icon) or "" (none); a game sprite
  /// name never starts with "@".
  /// </summary>
  public readonly struct NoticeBadge : IEquatable<NoticeBadge> {
    public const char Prefix = '@';
    public const string GoodSymbol = "g:";
    public const string StatusSymbol = "s:";

    public static readonly string[] Shapes = { "circle", "square", "diamond" };
    public static readonly string[] Rings = { "red", "orange", "yellow", "green", "blue", "purple", "grey" };
    /// <summary>The centre under the symbol: light (the game's tan) or dark.</summary>
    public static readonly string[] Centres = { "light", "dark" };

    public static readonly NoticeBadge Default = new(Shapes[0], Rings[0], Centres[0], "");

    public readonly string Shape;
    public readonly string Ring;
    public readonly string Centre;
    public readonly string Symbol;

    public NoticeBadge(string shape, string ring, string centre, string symbol) {
      Shape = Array.IndexOf(Shapes, shape) >= 0 ? shape : Shapes[0];
      Ring = Array.IndexOf(Rings, ring) >= 0 ? ring : Rings[0];
      Centre = Array.IndexOf(Centres, centre) >= 0 ? centre : Centres[0];
      symbol ??= "";
      Symbol = symbol.StartsWith(GoodSymbol, StringComparison.Ordinal) && symbol.Length > GoodSymbol.Length
          || symbol.StartsWith(StatusSymbol, StringComparison.Ordinal) && symbol.Length > StatusSymbol.Length
          ? symbol.Replace("|", "") : "";
    }

    public static bool IsBadge(string sprite) => !string.IsNullOrEmpty(sprite) && sprite[0] == Prefix;

    /// <summary>The badge in a sprite field; false for a game sprite name or nothing.</summary>
    public static bool TryParse(string sprite, out NoticeBadge badge) {
      if (!IsBadge(sprite)) {
        badge = Default;
        return false;
      }
      var parts = sprite.Substring(1).Split(new[] { '.' }, 4);
      badge = new NoticeBadge(parts[0], parts.Length > 1 ? parts[1] : "", parts.Length > 2 ? parts[2] : "",
          parts.Length > 3 ? parts[3] : "");
      return true;
    }

    /// <summary>The good shown, or null.</summary>
    public string Good => Symbol.StartsWith(GoodSymbol, StringComparison.Ordinal) ? Symbol.Substring(GoodSymbol.Length) : null;

    /// <summary>The game status icon whose centre is shown, or null.</summary>
    public string Status => Symbol.StartsWith(StatusSymbol, StringComparison.Ordinal) ? Symbol.Substring(StatusSymbol.Length) : null;

    public NoticeBadge WithShape(string shape) => new(shape, Ring, Centre, Symbol);
    public NoticeBadge WithRing(string ring) => new(Shape, ring, Centre, Symbol);
    public NoticeBadge WithCentre(string centre) => new(Shape, Ring, centre, Symbol);
    public NoticeBadge WithSymbol(string symbol) => new(Shape, Ring, Centre, symbol);

    public override string ToString() => Prefix + Shape + "." + Ring + "." + Centre + "." + Symbol;

    public bool Equals(NoticeBadge other) => ToString() == other.ToString();
    public override bool Equals(object obj) => obj is NoticeBadge other && Equals(other);
    public override int GetHashCode() => ToString().GetHashCode();
  }
}
