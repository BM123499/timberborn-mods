namespace BeaverLogic.Core.Blocks {

  /// <summary>
  /// The state of a warning action (<see cref="Settings.Notice"/>): its kind ("none", "icon", "alert") and, when
  /// the player chose them, the icon (a game status icon, or a made one: <see cref="NoticeBadge"/>), a sound
  /// (<see cref="NoticeSound"/>) and the text. Saved as "kind" or "kind|icon~sound|text" ("~sound" only with a sound;
  /// the text last, so it may hold any character).
  /// </summary>
  public readonly struct NoticeState {
    public const string None = "none";
    public const string Icon = "icon";
    public const string Alert = "alert";

    public readonly string Kind;
    /// <summary>The game's status sprite name or a made icon; empty: the default one.</summary>
    public readonly string Sprite;
    public readonly NoticeSound Sound;
    /// <summary>Empty: the default text.</summary>
    public readonly string Text;

    public NoticeState(string kind, string sprite = "", string text = "", NoticeSound sound = default) {
      Kind = kind == Icon || kind == Alert ? kind : None;
      Sprite = (sprite ?? "").Replace("|", "").Replace(NoticeSound.Separator.ToString(), "");
      Sound = sound.Id == null ? NoticeSound.None : sound;
      Text = text ?? "";
    }

    public bool Shown => Kind != None;

    public static NoticeState Parse(string state) {
      var parts = (state ?? "").Split(new[] { '|' }, 3);
      var middle = parts.Length > 1 ? parts[1] : "";
      var cut = middle.IndexOf(NoticeSound.Separator);
      var sprite = cut < 0 ? middle : middle.Substring(0, cut);
      var sound = cut < 0 ? NoticeSound.None : NoticeSound.Parse(middle.Substring(cut + 1));
      return new NoticeState(parts[0], sprite, parts.Length > 2 ? parts[2] : "", sound);
    }

    public NoticeState WithKind(string kind) => new(kind, Sprite, Text, Sound);
    public NoticeState WithSprite(string sprite) => new(Kind, sprite, Text, Sound);
    public NoticeState WithText(string text) => new(Kind, Sprite, text, Sound);
    public NoticeState WithSound(NoticeSound sound) => new(Kind, Sprite, Text, sound);

    public override string ToString() {
      var middle = Sound.Plays ? Sprite + NoticeSound.Separator + Sound : Sprite;
      return middle.Length == 0 && Text.Length == 0 ? Kind : Kind + "|" + middle + "|" + Text;
    }
  }
}
