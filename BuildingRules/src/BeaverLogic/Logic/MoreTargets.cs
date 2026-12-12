using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BeaverLogic.Core.Blocks;
using Timberborn.AutomationBuildings;
using Timberborn.Illumination;
using Timberborn.EntitySystem;
using Timberborn.Gathering;
using Timberborn.Goods;
using Timberborn.Localization;
using Timberborn.Planting;
using Timberborn.PowerManagement;
using Timberborn.StatusSystem;
using Timberborn.TemplateSystem;
using Timberborn.WaterBuildings;
using UnityEngine;

namespace BeaverLogic.Logic {

  /// <summary>
  /// A stream gauge's "Reset" button: reset while a rule says so (the greatest depth then follows the depth). It
  /// always reads "keep", so it is never taken as changed by hand.
  /// </summary>
  internal sealed class DepthResetTarget : IStateTarget {
    public const string Keep = "keep";
    public const string Reset = "reset";
    private readonly StreamGauge _gauge;

    public DepthResetTarget(StreamGauge gauge, ILoc loc) {
      _gauge = gauge;
      Options = new[] { new StateOption(Keep, loc.T("BeaverLogic.State.KeepDepth")),
          new StateOption(Reset, loc.T("BeaverLogic.State.ResetDepth")) };
    }

    public string Setting => Settings.ResetDepth;
    public string TitleLocKey => "BeaverLogic.Setting." + Settings.ResetDepth;
    public IReadOnlyList<StateOption> Options { get; }
    public string Current => Keep;

    public void Set(string state) {
      if (state == Reset) _gauge.ResetHighestWaterLevel();
    }
  }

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
          new StateOption(NoticeState.None, loc.T("BeaverLogic.State.NoticeNone")),
          new StateOption(NoticeState.Icon, loc.T("BeaverLogic.State.NoticeIcon")),
          new StateOption(NoticeState.Alert, loc.T("BeaverLogic.State.NoticeAlert")),
      };
    }

    public void Register(StatusSubject subject) => _subject = subject;

    public string Setting => Settings.Notice;
    public string TitleLocKey => "BeaverLogic.Setting.notice";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _current;

    /// <summary>"Icon: Logs are low"; the kind alone with the default text.</summary>
    public string Label(string state) {
      var notice = NoticeState.Parse(state);
      var kind = _options.First(o => o.Id == notice.Kind).Label;
      var label = notice.Shown && notice.Text.Length > 0 ? _loc.T("BeaverLogic.State.NoticeWithText", kind, notice.Text) : kind;
      label = notice.Shown && notice.Sound.Plays ? _loc.T("BeaverLogic.State.NoticeWithSound", label) : label;
      return notice.Shown && notice.OnTop ? _loc.T("BeaverLogic.State.NoticeOnTop", label) : label;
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
        var text = notice.Text.Length > 0 ? notice.Text : _loc.T("BeaverLogic.Status.Notice");
        var alert = notice.Text.Length > 0 ? notice.Text : _loc.T("BeaverLogic.Status.NoticeAlert");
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
          Debug.LogWarning("[BeaverLogic] The game's status icons changed: made warning icons show the default icon.");
        }
        return;
      }
      IconLargeField.SetValue(made, icon);
      IconSmallField.SetValue(made, icon);
    }
  }

  /// <summary>A clutch engaged or not (the game's "automated" mode is neither: the logic sets one).</summary>
  internal sealed class ClutchTarget : IStateTarget {
    public const string Engaged = "engaged";
    public const string Disengaged = "disengaged";
    private readonly Clutch _clutch;
    private readonly StateOption[] _options;

    public ClutchTarget(Clutch clutch, ILoc loc) {
      _clutch = clutch;
      _options = new[] {
          new StateOption(Engaged, loc.T("BeaverLogic.State.Engaged")),
          new StateOption(Disengaged, loc.T("BeaverLogic.State.Disengaged")),
      };
    }

    public string Setting => Settings.Clutch;
    public string TitleLocKey => "BeaverLogic.Setting.clutch";
    public IReadOnlyList<StateOption> Options => _options;

    public string Current => _clutch.Mode switch {
      ClutchMode.Engaged => Engaged,
      ClutchMode.Disengaged => Disengaged,
      _ => null,
    };

    public void Set(string id) {
      if (id == Engaged) {
        _clutch.SetMode(ClutchMode.Engaged);
      } else if (id == Disengaged) {
        _clutch.SetMode(ClutchMode.Disengaged);
      }
    }
  }

  /// <summary>
  /// The colour of a building's light (levers, indicators, lanterns…): the game's preset colours, or its default.
  /// Ids are the colour in hex ("d97d20"), so a colour typed by hand reads back as itself.
  /// </summary>
  internal sealed class ColorTarget : IStateTarget {
    public const string Default = "default";
    public const string CustomPrefix = "custom/";
    private readonly CustomizableIlluminator _light;
    private readonly ILoc _loc;
    private readonly StateOption[] _options;

    public ColorTarget(CustomizableIlluminator light, IlluminationService illumination, ILoc loc) {
      _light = light;
      _loc = loc;
      var colors = illumination.PresetColors.ToList();
      var names = colors.Select(NameOf).ToList();
      var options = new List<StateOption> { new(Default, loc.T("BeaverLogic.Color.Default")) };
      for (var i = 0; i < colors.Count; i++) {
        var hex = HexOf(colors[i]);
        // Never the hex code: a second colour with the same name is numbered.
        var same = names.Take(i).Count(n => n == names[i]);
        options.Add(new StateOption(hex, same > 0 ? names[i] + " " + (same + 1) : names[i]));
      }
      _options = options.ToArray();
    }

    public string Setting => Settings.Color;
    public string TitleLocKey => "BeaverLogic.Setting.color";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _light.IsCustomized ? HexOf(_light.CustomColor) : Default;

    public string Label(string state) {
      foreach (var option in _options) {
        if (option.Id == state) return option.Label;
      }
      return TryParse(state, out var color) ? "#" + HexOf(color).ToUpperInvariant() : state;
    }

    public void Set(string id) {
      if (_light.IsLocked) {
        return;
      }
      if (id == Default) {
        _light.SetIsCustomized(false);
      } else if (TryParse(id, out var color)) {
        _light.SetIsCustomized(true);
        _light.SetCustomColor(color);
      }
    }

    public static string HexOf(Color color) => ColorUtility.ToHtmlStringRGB(color).ToLowerInvariant();

    public static bool TryParse(string id, out Color color) => ColorUtility.TryParseHtmlString("#" +
        (id != null && id.StartsWith(CustomPrefix, StringComparison.Ordinal) ? id.Substring(CustomPrefix.Length) : id), out color);

    /// <summary>A plain name for a colour: its hue, or white / grey / black when it has little colour.</summary>
    private string NameOf(Color color) {
      Color.RGBToHSV(color, out var h, out var s, out var v);
      var key = v < 0.2f ? "Black" : s < 0.15f ? (v > 0.8f ? "White" : "Grey")
          : (h * 360f) switch {
            < 8f => "Red",
            < 25f => "DarkOrange",
            < 45f => "Orange",
            < 70f => "Yellow",
            < 165f => "Green",
            // The pale blues are "Light blue", the deeper ones "Blue".
            < 260f => s < 0.45f ? "Cyan" : "Blue",
            < 295f => "Purple",
            < 340f => "Pink",
            _ => "Red",
          };
      return _loc.T("BeaverLogic.Color." + key);
    }
  }

  /// <summary>A lever on or off: drives the game's wires.</summary>
  internal sealed class LeverTarget : IStateTarget {
    public const string On = "on";
    public const string Off = "off";
    private readonly Lever _lever;
    private readonly StateOption[] _options;

    public LeverTarget(Lever lever, ILoc loc) {
      _lever = lever;
      _options = new[] {
          new StateOption(On, loc.T("BeaverLogic.State.LeverOn")),
          new StateOption(Off, loc.T("BeaverLogic.State.LeverOff")),
      };
    }

    public string Setting => Settings.Lever;
    public string TitleLocKey => "BeaverLogic.Setting.lever";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _lever.IsOn ? On : Off;
    public void Set(string id) => _lever.SwitchState(id == On);
  }

  /// <summary>
  /// A fill valve's target: no limit, or a depth over the floor of its output (the game's manual setting; a wired
  /// signal with the game's automation settings still overrides it).
  /// </summary>
  internal sealed class FillValveTarget : IStateTarget, INumberTarget {
    public const string NoLimit = "none";
    /// <summary>Presets for the pickers (any depth can be typed).</summary>
    public const float PresetStep = 0.25f;
    private readonly FillValve _valve;
    private readonly ILoc _loc;
    private StateOption[] _options = Array.Empty<StateOption>();
    private int _optionsFor = -1;

    public FillValveTarget(FillValve valve, ILoc loc) {
      _valve = valve;
      _loc = loc;
    }

    public string Setting => Settings.FillValve;
    public string TitleLocKey => "BeaverLogic.Setting.fillvalve";

    /// <summary>The depths reachable from the output's floor (which the water map gives once the game runs).</summary>
    public IReadOnlyList<StateOption> Options {
      get {
        var range = _valve.MaxTargetHeight - _valve.MinTargetHeight;
        if (range != _optionsFor) {
          _optionsFor = range;
          var steps = Mathf.RoundToInt(Mathf.Max(0, range) / PresetStep);
          _options = new[] { new StateOption(NoLimit, Label(NoLimit)) }
              .Concat(Enumerable.Range(0, steps + 1).Select(i => IdOf(i * PresetStep)).Select(id => new StateOption(id, Label(id))))
              .ToArray();
        }
        return _options;
      }
    }

    public string Current => _valve.TargetHeightEnabled ? IdOf(_valve.TargetDepth) : NoLimit;

    public void Set(string id) {
      if (id == NoLimit) {
        _valve.SetTargetHeightEnabled(false);
      } else if (ValueOf(id) is { } depth) {
        // Not ...AndSynchronize: synchronized neighbours have logic of their own.
        _valve.SetTargetHeightEnabled(true);
        _valve.SetTargetHeight(_valve.MinTargetHeight + Mathf.Clamp(depth, 0f, Max));
      }
    }

    public float Min => 0f;
    public float Max => Mathf.Max(0, _valve.MaxTargetHeight - _valve.MinTargetHeight);
    /// <summary>The game's own step in the fill valve panel.</summary>
    public float Step => 0.05f;
    public string Unit => "m";
    public string Other => NoLimit;
    public float? ValueOf(string id) => id == NoLimit ? null : NumberIds.Parse(id);
    public string IdOf(float depth) => NumberIds.Round(depth).ToString("0.00", CultureInfo.InvariantCulture);

    public string Label(string id) => ValueOf(id) is { } d
        ? _loc.T("BeaverLogic.State.FillTo", d.ToString("0.00", CultureInfo.CurrentCulture))
        : _loc.T("BeaverLogic.State.NoLimit");
  }

  /// <summary>A throttling valve's outflow limit: none, or a limit (0 closes it).</summary>
  internal sealed class ValveTarget : IStateTarget, INumberTarget {
    public const string NoLimit = "none";
    private readonly ThrottlingValve _valve;
    private readonly ILoc _loc;
    private StateOption[] _options;

    public ValveTarget(ThrottlingValve valve, ILoc loc) {
      _valve = valve;
      _loc = loc;
    }

    public string Setting => Settings.Valve;
    public string TitleLocKey => "BeaverLogic.Setting.valve";

    /// <summary>Presets for the pickers, built on first use (the valve reads its spec in its own Awake).</summary>
    public IReadOnlyList<StateOption> Options {
      get {
        if (_options == null) {
          var steps = Mathf.RoundToInt(_valve.MaxOutflowLimit / Step);
          _options = new[] { new StateOption(NoLimit, Label(NoLimit)) }
              .Concat(Enumerable.Range(0, steps + 1).Select(i => IdOf(i * Step)).Select(id => new StateOption(id, Label(id))))
              .ToArray();
        }
        return _options;
      }
    }

    public string Current => _valve.OutflowLimitEnabled ? IdOf(_valve.OutflowLimit) : NoLimit;

    public void Set(string id) {
      if (id == NoLimit) {
        _valve.SetOutflowLimitEnabled(false);
      } else if (ValueOf(id) is { } limit) {
        _valve.SetOutflowLimitEnabled(true);
        _valve.SetOutflowLimit(Mathf.Clamp(limit, 0f, Max));
      }
    }

    public float Min => 0f;
    public float Max => _valve.MaxOutflowLimit;
    /// <summary>The game's step (0.01) is too fine for − / +: at least 0.1 (any value can be typed).</summary>
    public float Step => Mathf.Max(_valve.OutflowLimitStep, 0.1f);
    public string Unit => "m³/s";
    public string Other => NoLimit;
    public float? ValueOf(string id) => id == NoLimit ? null : NumberIds.Parse(id);
    public string IdOf(float limit) => NumberIds.Round(limit).ToString("0.00", CultureInfo.InvariantCulture);

    public string Label(string id) => ValueOf(id) switch {
      null => _loc.T("BeaverLogic.State.NoLimit"),
      <= 0f => _loc.T("BeaverLogic.State.ValveClosed"),
      { } f => _loc.T("BeaverLogic.State.FlowLimit", f.ToString("0.00", CultureInfo.CurrentCulture)),
    };
  }

  /// <summary>What a farmhouse or forester plants first: nothing in particular, or one plant.</summary>
  internal sealed class PlantingTarget : IStateTarget {
    public const string Nothing = "none";
    private readonly PlantablePrioritizer _prioritizer;
    private readonly PlanterBuilding _planter;
    private readonly ILoc _loc;
    private StateOption[] _options;

    public PlantingTarget(PlantablePrioritizer prioritizer, PlanterBuilding planter, ILoc loc) {
      _prioritizer = prioritizer;
      _planter = planter;
      _loc = loc;
    }

    public string Setting => Settings.Planting;
    public string TitleLocKey => "BeaverLogic.Setting.planting";

    public IReadOnlyList<StateOption> Options => _options ??= new[] { new StateOption(Nothing, _loc.T("BeaverLogic.State.NoPriority")) }
        .Concat(_planter.AllowedPlantables.Select(p => new StateOption(p.TemplateName,
            _loc.T(p.GetSpec<LabeledEntitySpec>().DisplayNameLocKey))))
        .ToArray();

    /// <summary>The plant's good (its icon), or null.</summary>
    public string GoodOf(string id) =>
        _planter.AllowedPlantables.FirstOrDefault(p => p.TemplateName == id)?.GetSpec<IPlantableGoodIdProvider>()?.GetGoodId();

    /// <summary>The plant's own picture (the planting tool's), for a plant without a good.</summary>
    public UnityEngine.Sprite IconOf(string id) =>
        _planter.AllowedPlantables.FirstOrDefault(p => p.TemplateName == id)?.GetSpec<LabeledEntitySpec>()?.Icon?.Asset;

    public string Current => _prioritizer.PrioritizedPlantableSpec?.TemplateName ?? Nothing;

    public void Set(string id) {
      var plantable = _planter.AllowedPlantables.FirstOrDefault(p => p.TemplateName == id);
      if (plantable != null || id == Nothing) {
        _prioritizer.PrioritizePlantable(plantable);
      }
    }
  }

  /// <summary>What a gatherer flag gathers first: nothing in particular, or one plant.</summary>
  internal sealed class GatheringTarget : IStateTarget {
    public const string Nothing = "none";
    private readonly GatherablePrioritizer _prioritizer;
    private readonly GathererFlag _flag;
    private readonly ILoc _loc;
    private readonly IGoodService _goods;
    private StateOption[] _options;

    public GatheringTarget(GatherablePrioritizer prioritizer, GathererFlag flag, ILoc loc, IGoodService goods) {
      _prioritizer = prioritizer;
      _flag = flag;
      _loc = loc;
      _goods = goods;
    }

    public string Setting => Settings.Gathering;
    public string TitleLocKey => "BeaverLogic.Setting.gathering";

    /// <summary>Built on first use: the flag knows its plants only once the entity is initialized.</summary>
    public IReadOnlyList<StateOption> Options {
      get {
        if (_options == null && !_flag.AllowedGatherables.IsDefault) {
          _options = new[] { new StateOption(Nothing, _loc.T("BeaverLogic.State.NoPriority")) }
              .Concat(_flag.AllowedGatherables.Select(g => new StateOption(Name(g), GoodName(g))))
              .ToArray();
        }
        return _options ?? Array.Empty<StateOption>();
      }
    }

    public string GoodOf(string id) => Find(id)?.Yielder.Yield.Id;

    public string Current => _prioritizer.PrioritizedGatherable is { } g ? Name(g) : Nothing;

    public void Set(string id) {
      var gatherable = Find(id);
      if (gatherable != null || id == Nothing) {
        _prioritizer.PrioritizeGatherable(gatherable);
      }
    }

    private GatherableSpec Find(string id) =>
        _flag.AllowedGatherables.IsDefault ? null : _flag.AllowedGatherables.FirstOrDefault(g => Name(g) == id);

    private static string Name(GatherableSpec gatherable) => gatherable.GetSpec<TemplateSpec>().TemplateName;

    private string GoodName(GatherableSpec gatherable) {
      var good = _goods.GetGoodOrNull(gatherable.Yielder.Yield.Id);
      return good != null ? good.PluralDisplayName.Value : Name(gatherable);
    }
  }
}
