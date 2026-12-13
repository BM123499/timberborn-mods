using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using Timberborn.Localization;
using Timberborn.StatusSystem;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>
  /// A warning on the building: nothing, an icon (status and floating icon), or an icon and an alert, with the
  /// game's status icon and a text the player may choose (<see cref="NoticeState"/>). The game can't unregister a
  /// status, so there is one per icon / text / kind shown so far, made when first needed.
  /// </summary>
  internal sealed class NoticeTarget : IStateTarget {
    /// <summary>The game's status icons a warning can use (<c>Sprites/StatusIcons</c>); the first is the default.</summary>
    public static readonly string[] Sprites = {
        "GenericError", "NothingToDo", "LackOfResources", "NoStorage", "NotEnoughWater", "BuildingNeedsWater",
        "OutOfFuel", "Hunger", "Thirst", "Exhaustion", "BadwaterContamination", "UnreachableObject", "Empty", "Pause",
        "Death", "WellbeingHighscore",
    };

    private static readonly System.Reflection.FieldInfo IconLargeField = typeof(StatusInstance).GetField(
        "<IconLarge>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
    private static readonly System.Reflection.FieldInfo IconSmallField = typeof(StatusInstance).GetField(
        "<IconSmall>k__BackingField", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
    private static bool _warned;

    private readonly ILoc _loc;
    private readonly BadgeMaker _badges;
    private readonly NoticeSounds _sounds;
    /// <summary>The sound of the warning shown now, and when a sound was last played once.</summary>
    private NoticeSound _sound = NoticeSound.None;
    private float _lastOnce = float.MinValue;
    private readonly StateOption[] _options;
    private readonly Dictionary<string, StatusToggle> _toggles = new();
    private StatusSubject _subject;
    private StatusToggle _active;
    private string _current = NoticeState.None;

    public NoticeTarget(ILoc loc, BadgeMaker badges, NoticeSounds sounds) {
      _loc = loc;
      _badges = badges;
      _sounds = sounds;
      _options = new[] {
          new StateOption(NoticeState.None, loc.T("BuildingRules.State.NoticeNone")),
          new StateOption(NoticeState.Icon, loc.T("BuildingRules.State.NoticeIcon")),
          new StateOption(NoticeState.Alert, loc.T("BuildingRules.State.NoticeAlert")),
      };
    }

    public void Register(StatusSubject subject) => _subject = subject;

    public string Setting => Settings.Notice;
    public string TitleLocKey => "BuildingRules.Setting.notice";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _current;

    /// <summary>"Icon: Logs are low"; the kind alone with the default text.</summary>
    public string Label(string state) {
      var notice = NoticeState.Parse(state);
      var kind = _options.First(o => o.Id == notice.Kind).Label;
      var label = notice.Shown && notice.Text.Length > 0 ? _loc.T("BuildingRules.State.NoticeWithText", kind, notice.Text) : kind;
      label = notice.Shown && notice.Sound.Plays ? _loc.T("BuildingRules.State.NoticeWithSound", label) : label;
      return notice.Shown && notice.OnTop ? _loc.T("BuildingRules.State.NoticeOnTop", label) : label;
    }

    public static string SpriteOf(NoticeState notice) =>
        Array.IndexOf(Sprites, notice.Sprite) >= 0 ? notice.Sprite : Sprites[0];

    public void Set(string id) {
      var notice = NoticeState.Parse(id);
      _current = notice.ToString();
      PlaySound(notice.Shown ? notice.Sound : NoticeSound.None);
      var toggle = notice.Shown ? Toggle(notice) : null;
      if (toggle == _active) {
        return;
      }
      _active?.Deactivate();
      _active = toggle;
      _active?.Activate();
    }

    /// <summary>
    /// Plays a warning's sound when the warning starts (or its sound changes): once, at most every few seconds, or
    /// repeated until the warning ends or changes. Nothing just after a load.
    /// </summary>
    private void PlaySound(NoticeSound sound) {
      if (sound == _sound) {
        return;
      }
      var emitter = _subject ? _subject.GameObject : null;
      if (_sound.Repeat) {
        _sounds.Stop(emitter, _sound.Id);
      }
      _sound = sound;
      if (!sound.Plays) {
        return;
      }
      if (sound.Repeat) {
        _sounds.Start(emitter, sound);
      } else if (!_sounds.Quiet && Time.unscaledTime - _lastOnce >= NoticeSounds.OnceGap) {
        _lastOnce = Time.unscaledTime;
        _sounds.Start(emitter, sound);
      }
    }

    private StatusToggle Toggle(NoticeState notice) {
      if (!_subject) {
        return null;
      }
      var sprite = SpriteOf(notice);
      var badge = NoticeBadge.TryParse(notice.Sprite, out var b) ? b : (NoticeBadge?) null;
      var key = notice.Kind + (notice.OnTop ? "!" : "") + "|" + (badge?.ToString() ?? sprite) + "|" + notice.Text;
      if (!_toggles.TryGetValue(key, out var toggle)) {
        var text = notice.Text.Length > 0 ? notice.Text : _loc.T("BuildingRules.Status.Notice");
        var alert = notice.Text.Length > 0 ? notice.Text : _loc.T("BuildingRules.Status.NoticeAlert");
        // On top: the game's priority status, which hides every normal status of the building while it is shown;
        // else a normal one, shown alongside the building's own.
        toggle = (notice.Kind == NoticeState.Alert, notice.OnTop) switch {
          (true, true) => StatusToggle.CreatePriorityStatusWithAlertAndFloatingIcon(sprite, text, alert),
          (true, false) => StatusToggle.CreateNormalStatusWithAlertAndFloatingIcon(sprite, text, alert),
          (false, true) => StatusToggle.CreatePriorityStatusWithFloatingIcon(sprite, text),
          _ => StatusToggle.CreateNormalStatusWithFloatingIcon(sprite, text),
        };
        if (badge is { } made) {
          RegisterWithIcon(toggle, _badges.Sprite(made));
        } else {
          _subject.RegisterStatus(toggle);
        }
        _toggles[key] = toggle;
      }
      return toggle;
    }

    /// <summary>
    /// Registers a status showing a made icon. The game loads a status's icon by name from its own assets, so the
    /// status is made with the default icon and gets ours as soon as the game makes it (its <c>StatusToggled</c>,
    /// raised while registering), before it is ever shown. The alert list's icon is taken earlier and stays the default.
    /// </summary>
    private void RegisterWithIcon(StatusToggle toggle, Sprite icon) {
      StatusInstance made = null;
      void Catch(object sender, StatusInstance instance) => made ??= instance;
      _subject.StatusToggled += Catch;
      try {
        _subject.RegisterStatus(toggle);
      } finally {
        _subject.StatusToggled -= Catch;
      }
      if (made == null || icon == null) {
        return;
      }
      if (IconLargeField == null || IconSmallField == null) {
        if (!_warned) {
          _warned = true;
          Debug.LogWarning("[BuildingRules] The game's status icons changed: made warning icons show the default icon.");
        }
        return;
      }
      IconLargeField.SetValue(made, icon);
      IconSmallField.SetValue(made, icon);
    }
  }

}
