using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using BuildingRules.Logic;
using Timberborn.CoreUI;
using Timberborn.Workshops;
using UnityEngine;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  // The action lines under a rule, with their pickers and icons.
  public partial class LogicEditor {
    /// <summary>
    /// An action as a line, like a condition: [icon] Setting [state ▾] ✕. The state button picks another state
    /// (or removes it); faded with a tooltip while another rule sets the setting.
    /// </summary>
    private VisualElement ActionLine(RuleAction action, Action remove, string overruledBy) {
      var line = Layout.Row(6);
      line.style.flexWrap = Wrap.NoWrap;
      line.style.alignSelf = Align.FlexStart;
      line.style.maxWidth = Length.Percent(100);
      Skin.Padding(line, 1, 4);
      var icon = ActionIcon(action, 18);
      if (icon != null) {
        icon.style.flexShrink = 0;
        if (action.Setting == Settings.Notice && NoticeBadge.IsBadge(NoticeState.Parse(action.State).Sprite)) {
          _skin.Tip(icon, _text.T("Picker.MakeIcon"));
          icon.RegisterCallback<ClickEvent>(_ => {
            _skin.ClickSound();
            OpenBadgePicker(action);
          });
        }
        Layout.Add(line, icon);
      }
      Layout.Add(line, Skin.Text(SettingName(action.Setting), Skin.Normal, Skin.Bold)).style.flexShrink = 0;
      if (_building.Locked(action.Setting)) {
        // Dev mode only: shown, not changed (it can still be removed).
        var state = Layout.Add(line, Skin.Text(_building.StateLabel(action.Setting, action.State), Skin.Normal, Skin.Yellow));
        _skin.Tip(state, _text.T(action.Setting == Settings.Color && _building.ColorLocked
            ? "Editor.ColorLocked" : "Editor.DevOnly"));
      } else if (Settings.IsVariable(action.Setting)) {
        VariableAction(line, action);
      } else if (_building.Target(action.Setting) is INumberTarget number) {
        NumberAction(line, action, number);
      } else {
        // A warning's button names only its kind (Icon, Icon and alert, None): its text has a field of its own.
        var stateText = action.Setting == Settings.Notice ? NoticeKindLabel(action.State)
            : _building.StateLabel(action.Setting, action.State);
        var state = Layout.Add(line, Choice(stateText, SettingName(action.Setting),
            () => StateChoices(action), amber: true));
        state.style.flexShrink = 1;
        if (action.Setting == Settings.Notice && NoticeState.Parse(action.State).Shown) {
          NoticeTextField(line, action);
        }
      }
      if (overruledBy != null) {
        line.style.opacity = 0.55f;
        _skin.Tip(line, overruledBy);
      }
      if (remove != null) {
        Layout.Add(line, Spacer());
        var cross = Layout.Add(line, _skin.Cross(16, remove));
        _skin.Tip(cross, _text.T("Picker.RemoveAction"));
      }
      EvenAll(line);
      return line;
    }

    /// <summary>
    /// A number action (floodgate height, fill depth, outflow limit): [No limit] toggle when the setting has one, and
    /// − value + (typed or stepped, any value from 0 to the building's maximum) while it is a number.
    /// </summary>
    private void NumberAction(VisualElement line, RuleAction action, INumberTarget number) {
      if (action.Setting == Settings.Floodgate) {
        var globals = KnownVariables(true);
        var name = action.State.StartsWith(LogicBuilding.GlobalHeightPrefix, StringComparison.Ordinal)
            ? action.State.Substring(LogicBuilding.GlobalHeightPrefix.Length) : null;
        if (name != null) {
          Layout.Add(line, Skin.Text(_text.T("State.GlobalHeight", name), Skin.Small));
          Layout.Add(line, _skin.Button(_text.T("State.FixedHeight"), () => {
            action.State = number.IdOf(number.ValueOf(_building.Observed(action.Setting)) ?? 0f);
            Render();
          }));
          return;
        }
        if (globals.Count > 0) {
          Layout.Add(line, Choice(_text.T("State.UseGlobal"), _text.T("State.UseGlobal"),
              () => globals.Select(n => (n, (VisualElement) null,
                  (Action) (() => action.State = LogicBuilding.GlobalHeightPrefix + n))), amber: true));
        }
      }
      var value = number.ValueOf(action.State);
      if (number.Other != null) {
        Layout.Add(line, _skin.Button(number.Label(number.Other), () => {
          action.State = value.HasValue
              ? number.Other
              : number.IdOf(number.ValueOf(_building.Current(action.Setting)) ?? Mathf.Clamp(1f, number.Min, number.Max));
          Render();
        }, selected: !value.HasValue));
      }
      if (!value.HasValue) {
        return;
      }
      var current = value.Value;
      Layout.Add(line, SettingStepper(number, () => current, v => action.State = number.IdOf(v)));
      // "Closed" for a valve at 0, beside the number.
      var label = number.Label(action.State);
      if (current <= 0f && number.Other != null) {
        Layout.Add(line, Skin.Text(label, Skin.Small, Skin.Yellow));
      }
    }

    /// <summary>The states of an action's setting.</summary>
    private IEnumerable<(string, VisualElement, Action)> StateChoices(RuleAction action) =>
        action.Setting == Settings.Notice ? NoticeChoices(action) : StateOptionChoices(action);

    /// <summary>
    /// A warning: its kind (none, icon, icon and alert), then the game's status icons, then its text (the game's
    /// input box); each keeps the other two.
    /// </summary>
    private IEnumerable<(string, VisualElement, Action)> NoticeChoices(RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      foreach (var option in _building.Options(Settings.Notice)) {
        var kind = option.Id;
        var state = notice.WithKind(kind).ToString();
        yield return (option.Label, ActionIcon(new RuleAction(Settings.Notice, state), 24), () => action.State = state);
      }
      yield return (_text.T("Picker.OwnIcon"), null, null);
      var made = NoticeBadge.TryParse(notice.Sprite, out var current) ? current : NoticeBadge.Default;
      yield return (_text.T("Picker.MakeIconButton"), BadgeIcon(made), () => Later(() => OpenBadgePicker(action)));
      yield return (_text.T("Picker.NoticeIcon"), null, null);
      foreach (var name in NoticeTarget.Sprites) {
        var sprite = StatusSprite(name);
        if (sprite == null) {
          continue;
        }
        var n = name;
        var shown = notice.Shown ? notice : notice.WithKind(NoticeState.Icon);
        yield return (_text.T("Sprite." + name), Icon(sprite), () => action.State = shown.WithSprite(n).ToString());
      }
      if (notice.Shown) {
        (string, VisualElement, Action) Shown(string label, bool onTop) =>
            ((notice.OnTop == onTop ? SelectedMark.ToString() : "") + label, null, () => {
              action.State = notice.WithOnTop(onTop).ToString();
              Later(() => OpenPicker(SettingName(Settings.Notice), NoticeChoices(action)));
            });
        yield return (_text.T("Picker.NoticeShown"), null, null);
        yield return Shown(_text.T("Picker.NoticeAlongside"), false);
        yield return Shown(_text.T("Picker.NoticeOnTop"), true);
      }
      foreach (var choice in SoundChoices(action)) {
        yield return choice;
      }
      yield return (_text.T("Picker.NoticeText"), null, null);
      yield return (_text.T("Picker.EditText"), null, () => EditNoticeText(action));
      if (notice.Text.Length > 0) {
        yield return (_text.T("Picker.DefaultText"), null, () => action.State = notice.WithText("").ToString());
      }
    }

    /// <summary>
    /// The warning's sound: none, the game's speaker sounds, the player's own; then once / repeat and everywhere /
    /// near the building. The current ones are marked; a pick plays the sound and keeps the picker open.
    /// </summary>
    private IEnumerable<(string, VisualElement, Action)> SoundChoices(RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      var shown = notice.Shown ? notice : notice.WithKind(NoticeState.Icon);
      var sound = notice.Sound;
      (string, VisualElement, Action) Choice(string label, bool selected, NoticeSound next) =>
          ((selected ? SelectedMark.ToString() : "") + label, null, () => {
            action.State = (next.Plays ? shown : notice).WithSound(next).ToString();
            if (next.Plays && next.Id != sound.Id) {
              _sounds.Start(_building.GameObject, next.WithRepeat(false).WithNear(false));
            }
            Later(() => OpenPicker(SettingName(Settings.Notice), NoticeChoices(action)));
          });
      yield return (_text.T("Picker.NoticeSound"), null, null);
      var playing = sound.Plays ? sound : new NoticeSound("", false, false);
      yield return Choice(_text.T("Picker.NoSound"), !sound.Plays, NoticeSound.None);
      foreach (var id in _sounds.BuiltIn) {
        yield return Choice(_sounds.Name(id), sound.Id == id, playing.WithId(id));
      }
      var own = _sounds.Custom.ToList();
      if (own.Count > 0) {
        yield return (_text.T("Picker.OwnSounds"), null, null);
        foreach (var id in own) {
          yield return Choice(_sounds.Name(id), sound.Id == id, playing.WithId(id));
        }
      }
      if (!sound.Plays) {
        yield break;
      }
      yield return (_text.T("Picker.SoundPlays"), null, null);
      yield return Choice(_text.T("Picker.SoundOnce"), !sound.Repeat, sound.WithRepeat(false));
      yield return Choice(_text.T("Picker.SoundRepeat"), sound.Repeat, sound.WithRepeat(true));
      yield return Choice(_text.T("Picker.SoundEverywhere"), !sound.Near, sound.WithNear(false));
      yield return Choice(_text.T("Picker.SoundNear"), sound.Near, sound.WithNear(true));
    }

    /// <summary>A choice label starting with this is drawn selected (the mark is not shown).</summary>
    private const char SelectedMark = '\u0001';

    /// <summary>A shown warning's text, typed on its line (empty or the default text: the default).</summary>
    private void NoticeTextField(VisualElement line, RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      var fallback = _text.T("Status.Notice");
      var field = Layout.Add(line, InputField(notice.Text.Length > 0 ? notice.Text : fallback, text => {
        text = (text ?? "").Trim();
        action.State = NoticeState.Parse(action.State).WithText(text == fallback ? "" : text).ToString();
      }, NoticeTextLimit, 140, false));
      field.style.flexGrow = 1;
      field.style.flexShrink = 1;
      _skin.Tip(field, _text.T("Picker.NoticeTextMessage"));
    }

    /// <summary>Runs after the current click is handled (the picker that sent it closed, the editor redrawn).</summary>
    private void Later(Action action) => _root.schedule.Execute(action);

    private VisualElement BadgeIcon(NoticeBadge badge) => Icon(_badges.Sprite(badge, BadgeMaker.Preview));

    /// <summary>
    /// Making a warning icon: shape, ring colour, centre, then the symbol (none, a game status icon's centre, a good),
    /// each shown as the icon it would make. A pick keeps the picker open on the new icon; Accept closes it.
    /// </summary>
    private void OpenBadgePicker(RuleAction action) =>
        OpenPicker(_text.T("Picker.MakeIcon"), BadgeChoices(action), _text.T("Picker.Accept"));

    private IEnumerable<(string, VisualElement, Action)> BadgeChoices(RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      var shown = notice.Shown ? notice : notice.WithKind(NoticeState.Icon);
      var badge = NoticeBadge.TryParse(notice.Sprite, out var b) ? b : NoticeBadge.Default;
      (string, VisualElement, Action) Choice(string label, NoticeBadge next) => (label, BadgeIcon(next), () => {
        action.State = shown.WithSprite(next.ToString()).ToString();
        Later(() => OpenBadgePicker(action));
      });
      yield return (_text.T("Badge.Shape"), null, null);
      foreach (var shape in NoticeBadge.Shapes) {
        yield return Choice(_text.T("Badge." + shape), badge.WithShape(shape));
      }
      yield return (_text.T("Badge.Ring"), null, null);
      foreach (var ring in NoticeBadge.Rings) {
        yield return Choice(_text.T("Badge." + ring), badge.WithRing(ring));
      }
      yield return (_text.T("Badge.Centre"), null, null);
      foreach (var centre in NoticeBadge.Centres) {
        yield return Choice(_text.T("Badge." + centre), badge.WithCentre(centre));
      }
      yield return (_text.T("Badge.Symbol"), null, null);
      yield return Choice(_text.T("Badge.NoSymbol"), badge.WithSymbol(""));
      foreach (var name in NoticeTarget.Sprites) {
        if (StatusSprite(name) != null) {
          yield return Choice(_text.T("Sprite." + name), badge.WithSymbol(NoticeBadge.StatusSymbol + name));
        }
      }
      var listed = new HashSet<string>();
      foreach (var group in _goodGroups.GoodGroupSpecs) {
        var goods = _goods.GetGoodsForGroup(group.Id).Select(id => _goods.GetGood(id)).OrderBy(g => g.GoodOrder).ToList();
        if (goods.Count == 0) {
          continue;
        }
        yield return (group.DisplayName.Value, null, null);
        foreach (var good in goods) {
          listed.Add(good.Id);
          yield return Choice(good.PluralDisplayName.Value, badge.WithSymbol(NoticeBadge.GoodSymbol + good.Id));
        }
      }
      var rest = _goods.Goods.Where(id => !listed.Contains(id)).ToList();
      if (rest.Count > 0) {
        yield return (_text.T("Picker.OtherGoods"), null, null);
      }
      foreach (var id in rest) {
        yield return Choice(_goods.GetGood(id).PluralDisplayName.Value, badge.WithSymbol(NoticeBadge.GoodSymbol + id));
      }
    }

    /// <summary>The game's text box, over the editor; Enter keeps the text, Escape drops it.</summary>
    private void EditNoticeText(RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      var builder = _inputBox.Create()
          .SetLocalizedMessage(BlockText.Prefix + "Picker.NoticeTextMessage")
          .SetDefaultValue(notice.Text.Length > 0 ? notice.Text : _text.T("Status.Notice"))
          .SetConfirmButton(text => {
            text = (text ?? "").Trim();
            var changed = notice.Shown ? notice : notice.WithKind(NoticeState.Icon);
            action.State = changed.WithText(text == _text.T("Status.Notice") ? "" : text).ToString();
            Render();
          });
      builder.Show();
      // The game's box stops at 24 characters (it is made for names): allow a sentence.
      if (typeof(InputBoxShower.Builder).GetField("_input",
              System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
          ?.GetValue(builder) is TextField field) {
        field.maxLength = NoticeTextLimit;
      }
    }

    private Sprite StatusSprite(string name) {
      if (!_statusSpriteCache.TryGetValue(name, out var sprite)) {
        try {
          sprite = _statusSprites.LoadSprite(name);
        } catch (Exception) {
          sprite = null;
        }
        _statusSpriteCache[name] = sprite;
      }
      return sprite;
    }

    private IEnumerable<(string, VisualElement, Action)> StateOptionChoices(RuleAction action) {
      foreach (var option in _building.Options(action.Setting)) {
        var id = option.Id;
        yield return (option.Label, ActionIcon(new RuleAction(action.Setting, id), 24), () => action.State = id);
      }
      if (action.Setting == Settings.Color) {
        yield return (_text.T("Color.Custom"), ColorSwatch(action.State, 24), () => Later(() => EditCustomColor(action)));
      }
    }

    private void EditCustomColor(RuleAction action, Action accepted = null) {
      _inputBox.Create()
          .SetLocalizedMessage(BlockText.Prefix + "Color.EnterHex")
          .SetDefaultValue(ColorTarget.TryParse(action.State, out var color) ? "#" + ColorTarget.HexOf(color).ToUpperInvariant() : "#FFFFFF")
          .SetConfirmButton(text => {
            if (BuildingRules.Core.HexColor.TryNormalize(text, out var hex)) {
              action.State = ColorTarget.CustomPrefix + hex;
              accepted?.Invoke();
            } else {
              _messageText = _text.T("Color.InvalidHex");
            }
            Render();
          }).Show();
    }

    /// <summary>
    /// The game's picture for an action: the recipe's icon, the work / pause / gate / workers / hauling / emptying
    /// icons, beaver / bot, the plant (faded icons for "not prioritized", "keep" and "no priority"), bars for a priority; null for floodgate heights.
    /// </summary>
    /// <summary>The icon of a setting's state for the building panel (the editor is closed: borrow its helpers).</summary>
    internal VisualElement PanelIcon(LogicBuilding building, RuleAction action, float size) {
      var previous = _building;
      _building = building;
      try {
        return ActionIcon(action, size);
      } finally {
        _building = previous;
      }
    }

    /// <summary>A square of the light's colour (the default one: a grey outline).</summary>
    private static VisualElement ColorSwatch(string state, float size) {
      var swatch = new VisualElement();
      swatch.style.width = swatch.style.height = size - 2;
      swatch.style.flexShrink = 0;
      Skin.Rimmed(swatch, Skin.Rim, 1, 3);
      if (ColorTarget.TryParse(state ?? "", out var color)) {
        swatch.style.backgroundColor = color;
      }
      return swatch;
    }

    /// <summary>A variable's icon: an italic x in a small rimmed box.</summary>
    private static VisualElement VariableIcon(float size) {
      var box = new VisualElement();
      box.style.width = box.style.height = size - 2;
      box.style.flexShrink = 0;
      box.style.justifyContent = Justify.Center;
      box.style.alignItems = Align.Center;
      Skin.Rimmed(box, Skin.Rim, 1, 3);
      var x = Skin.Text("x", Skin.Small, Skin.Bold);
      x.style.unityFontStyleAndWeight = FontStyle.BoldAndItalic;
      x.style.color = Skin.Highlight;
      x.style.top = -2;  // a lowercase x sits on the baseline: lift it into the middle of the box
      x.style.position = Position.Relative;
      box.Add(x);
      return box;
    }

    private VisualElement ActionIcon(RuleAction action, float size) {
      if (action.Setting == Settings.Lever) {
        return _skin.Light(action.State == "on", size);
      }
      if (action.Setting == Settings.Color) {
        return ColorSwatch(action.State, size);
      }
      if (Settings.IsVariable(action.Setting)) {
        return VariableIcon(size);  // its name isn't a good, even when it reads like one
      }
      if (action.Setting == Settings.Recipe) {
        var manufactory = _building.GetComponent<Manufactory>();
        var sprite = manufactory ? manufactory.ProductionRecipes.FirstOrDefault(r => r.Id == action.State)?.UIIcon?.Value : null;
        if (sprite == null) {
          return null;
        }
        var recipe = new Image { sprite = sprite };
        recipe.style.width = recipe.style.height = size;
        return recipe;
      }
      if (action.Setting == Settings.Priority) {
        return PriorityBars(Array.IndexOf(PriorityTarget.Ids, action.State) + 1, size);
      }
      if (action.Setting == Settings.Notice) {
        var notice = NoticeState.Parse(action.State);
        var sprite = NoticeBadge.TryParse(notice.Sprite, out var badge)
            ? _badges.Sprite(badge, BadgeMaker.Preview)
            : StatusSprite(NoticeTarget.SpriteOf(notice));
        if (sprite == null) {
          return null;
        }
        var sign = new Image { sprite = sprite };
        sign.style.width = sign.style.height = size;
        if (!notice.Shown) {
          sign.tintColor = new Color(1f, 1f, 1f, 0.3f);
        }
        return sign;
      }
      if (Settings.GoodOf(action.Setting) is { } settingGood) {
        return GoodIcon(settingGood, size);
      }
      if (action.Setting == Settings.StoredGood) {
        return GoodIcon(action.State, size);
      }
      if (action.Setting is Settings.Planting or Settings.Gathering) {
        var good = _building.Target(action.Setting) switch {
          PlantingTarget p => p.GoodOf(action.State),
          GatheringTarget g => g.GoodOf(action.State),
          _ => null,
        };
        var plantSprite = !string.IsNullOrEmpty(good) && _goods.HasGood(good)
            ? _goodDescriber.GetIcon(good)
            : (_building.Target(action.Setting) as PlantingTarget)?.IconOf(action.State);
        if (plantSprite != null) {
          var plant = new Image { sprite = plantSprite };
          plant.style.width = plant.style.height = size;
          return plant;
        }
        // "No priority": the game's planting / gathering icon, faded.
        var none = _skin.Image("UI/Images/Game/" + (action.Setting == Settings.Planting ? "ico-planting" : "ico-harvesting"));
        if (none == null) {
          return null;
        }
        var noneImage = new Image { image = none, tintColor = new Color(1f, 1f, 1f, 0.3f) };
        noneImage.style.width = noneImage.style.height = size;
        return noneImage;
      }
      var (path, faded) = action.Setting switch {
        Settings.Works => ("pause-button-unpaused-bare", false),
        Settings.Gate or Settings.Regulator =>
            (action.State == GateTarget.Open ? "ico-gate-open" : "ico-gate-closed", false),
        Settings.FarmWork => (action.State == FarmWorkTarget.Planting ? "ico-planting" : "ico-harvesting", false),
        Settings.DistrictWorkerType => (action.State == WorkerTypeTarget.Bot ? "ico-bot" : "ico-beavers", false),
        Settings.Workers => ("ico-workers", false),
        Settings.WorkerType => (action.State == WorkerTypeTarget.Bot ? "ico-bot" : "ico-beavers", false),
        Settings.Haulers => ("prioritize-hauling", action.State != HaulersTarget.On),
        // The storage's own mode icons; a building that can only be marked for emptying: the empty icon, faded for "keep".
        Settings.Emptying when _building.Target(Settings.Emptying) is EmptyingTarget { HasModes: true } => (action.State switch {
            EmptyingTarget.Empty => "empty-icon",
            EmptyingTarget.Obtain => "obtain-icon",
            EmptyingTarget.Supply => "supply-icon",
            _ => "accept-icon",
        }, false),
        Settings.Emptying => ("empty-icon", action.State != EmptyingTarget.Empty),
        _ => (null, false),
      };
      var texture = path == null ? null : _skin.Image("UI/Images/Game/" + path);
      if (texture == null) {
        return null;
      }
      var image = new Image { image = texture };
      image.style.width = image.style.height = size;
      if (path == "pause-button-unpaused-bare") {
        // The game's pause toggle shows "‖ ▷": its left half (the bars) for Pause, its right half (play) for Work.
        image.uv = new Rect(action.State == Settings.Work ? 0.5f : 0f, 0f, 0.5f, 1f);
        image.style.width = size / 2f;
      }
      if (faded) {
        image.tintColor = new Color(1f, 1f, 1f, 0.3f);
      }
      return image;
    }

    /// <summary>Five rising bars, <paramref name="level"/> of them lit: a work priority.</summary>
    private static VisualElement PriorityBars(int level, float size) {
      var bars = new VisualElement();
      bars.style.flexDirection = FlexDirection.Row;
      bars.style.alignItems = Align.FlexEnd;
      bars.style.width = bars.style.height = size;
      bars.style.justifyContent = Justify.SpaceBetween;
      for (var i = 1; i <= 5; i++) {
        var bar = new VisualElement();
        bar.style.width = size / 6.5f;
        bar.style.height = size * (0.2f + 0.16f * i);
        bar.style.backgroundColor = i <= level ? Skin.Highlight : new Color(0, 0, 0, 0.45f);
        bars.Add(bar);
      }
      return bars;
    }
  }

}
