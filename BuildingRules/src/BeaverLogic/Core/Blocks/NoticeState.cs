namespace BeaverLogic.Core.Blocks {

  /// <summary>
  /// The state of a warning action (<see cref="Settings.Notice"/>): its kind ("none", "icon", "alert") and, when
  /// the player chose them, the game's status icon and the text. Saved as "kind" or "kind|icon|text" (the text
  /// last, so it may hold any character).
  /// </summary>
  public readonly struct NoticeState {
    public const string None = "none";
    public const string Icon = "icon";
    public const string Alert = "alert";

    public readonly string Kind;
    /// <summary>The game's status sprite name; empty: the default one.</summary>
    public readonly string Sprite;
    /// <summary>Empty: the default text.</summary>
    public readonly string Text;

    public NoticeState(string kind, string sprite = "", string text = "") {
      Kind = kind == Icon || kind == Alert ? kind : None;
      Sprite = (sprite ?? "").Replace("|", "");
      Text = text ?? "";
    }

    public bool Shown => Kind != None;

    public static NoticeState Parse(string state) {
      var parts = (state ?? "").Split(new[] { '|' }, 3);
      return new NoticeState(parts[0], parts.Length > 1 ? parts[1] : "", parts.Length > 2 ? parts[2] : "");
    }

    public NoticeState WithKind(string kind) => new(kind, Sprite, Text);
    public NoticeState WithSprite(string sprite) => new(Kind, sprite, Text);
    public NoticeState WithText(string text) => new(Kind, Sprite, text);

    public override string ToString() =>
        Sprite.Length == 0 && Text.Length == 0 ? Kind : Kind + "|" + Sprite + "|" + Text;
  }
}
