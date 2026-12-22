namespace BuildingRules.Core.Blocks {

  /// <summary>
  /// The state of a warning action (<see cref="Settings.Notice"/>): its kind ("none", "icon", "alert") and, when
  /// the player chose them, the icon (a game status icon, or a made one: <see cref="NoticeBadge"/>), a sound
  /// (<see cref="NoticeSound"/>) and the text. Saved as "kind" or "kind|icon~sound|text" ("~sound" only with a sound;
  /// the text last, so it may hold any character); "!" after the kind: on top (<see cref="OnTop"/>).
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
    /// <summary>
    /// Shown on top of the building's own warnings, which are hidden while it lasts (the game's priority status);
    /// else alongside them.
    /// </summary>
    public readonly bool OnTop;

    public const char OnTopMark = '!';

    public NoticeState(string kind, string sprite = "", string text = "", NoticeSound sound = default, bool onTop = false) {
      Kind = kind == Icon || kind == Alert ? kind : None;
      OnTop = onTop && Kind != None;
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
      var kind = parts[0];
      var onTop = kind.Length > 0 && kind[kind.Length - 1] == OnTopMark;
      return new NoticeState(onTop ? kind.Substring(0, kind.Length - 1) : kind, sprite, parts.Length > 2 ? parts[2] : "",
          sound, onTop);
    }

    public NoticeState WithKind(string kind) => new(kind, Sprite, Text, Sound, OnTop);
    public NoticeState WithSprite(string sprite) => new(Kind, sprite, Text, Sound, OnTop);
    public NoticeState WithText(string text) => new(Kind, Sprite, text, Sound, OnTop);
    public NoticeState WithSound(NoticeSound sound) => new(Kind, Sprite, Text, sound, OnTop);
    public NoticeState WithOnTop(bool onTop) => new(Kind, Sprite, Text, Sound, onTop);

    public override string ToString() {
      var middle = Sound.Plays ? Sprite + NoticeSound.Separator + Sound : Sprite;
      var kind = OnTop ? Kind + OnTopMark : Kind;
      return middle.Length == 0 && Text.Length == 0 ? kind : kind + "|" + middle + "|" + Text;
    }
  }
}
