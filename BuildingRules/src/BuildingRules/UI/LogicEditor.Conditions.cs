using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core;
using BuildingRules.Core.Blocks;
using BuildingRules.Logic;
using Timberborn.EntitySystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  // The blocks of a condition: groups, condition lines, and their fields.
  public partial class LogicEditor {
    /// <summary>Keeps the chosen sources' saved names (and ids, for rules from another game) as they are now.</summary>
    private void RefreshSignals() {
      foreach (var signal in _edit.AllNodes().OfType<SignalCondition>()) {
        var source = _signals.Find(signal.Id, signal.Name);
        if (source) {
          signal.Id = source.AutomatorId;
          signal.Name = source.AutomatorName;
        }
      }
    }

    private IEnumerable<(string, VisualElement, Action)> SignalChoices(SignalCondition signal) {
      foreach (var source in SignalSources().OrderBy(s => s.SortingKey)) {
        var chosen = source;
        var image = source.GetComponent<LabeledEntity>() is { } labeled ? Icon(labeled.Image) : null;
        yield return (source.AutomatorName, image, () => {
          signal.Id = chosen.AutomatorId;
          signal.Name = chosen.AutomatorName;
        });
      }
    }

    /// <summary>The chips after a reading's name: its good or need, district and days; a variable's name and combine.</summary>
    private void ReadingChips(VisualElement tile, MeasureCondition m) {
      if (VariableMeasures.IsVariable(m.Measure)) {
        if (m.Measure == Measure.GlobalVariable) {
          Layout.Add(tile, Choice(_text.CombineName(m.Combine), _text.T("Picker.Combine"), () => CombineChoices(m)));
        }
        Layout.Add(tile, Choice(m.Good, _text.T("Picker.VariableName"), () => VariableNameChoices(m)));
        return;
      }
      if (BlockText.HasGood(m.Measure)) {
        Layout.Add(tile, GoodChip(m));
      }
      if (m.Measure == Measure.DistrictNeed) {
        Layout.Add(tile, Choice(_text.NeedName(m.Good), _text.T("Picker.Need"), () => NeedChoices(m)));
      }
      if (DistrictMeasures.IsDistrict(m.Measure)) {
        Layout.Add(tile, Skin.Text(_text.T("Field.In"), Skin.Normal, Skin.Bold));
        Layout.Add(tile, Choice(_text.DistrictName(m.District), null, () => DistrictChoices(m)));
      }
      if (DistrictMeasures.IsDaily(m.Measure)) {
        Layout.Add(tile, Skin.Text(_text.T("Field.AverageOf"), Skin.Normal, Skin.Bold));
        Layout.Add(tile, DaysStepper(m));
      }
    }

    private IEnumerable<(string, VisualElement, Action)> CombineChoices(MeasureCondition m) {
      foreach (Combine combine in Enum.GetValues(typeof(Combine))) {
        var c = combine;
        yield return (_text.CombineName(c), null, () => m.Combine = c);
      }
    }

    /// <summary>The variables of the same kind, to read another one.</summary>
    private IEnumerable<(string, VisualElement, Action)> VariableNameChoices(MeasureCondition m) {
      foreach (var name in KnownVariables(m.Measure == Measure.GlobalVariable)) {
        var n = name;
        yield return (n, null, () => m.Good = n);
      }
    }

    private VisualElement RenderNode(Node node) =>
        node is Group g ? RenderGroup(g) : RenderCondition((Condition) node);

    /// <summary>
    /// A container: a coloured edge down its side (ALL green, ANY blue, NONE red), its kind as a small tag with a
    /// light and "1 of 2", the blocks inside it, and the "+" slots. A rule's own one (<paramref name="root"/>) can't
    /// be removed, only change kind.
    /// </summary>
    private VisualElement RenderGroup(Group group, bool root = false, Action<VisualElement> headEnd = null) {
      var box = Layout.Column();
      box.userData = 0f;
      var color = KindColor(group.Kind);
      box.style.borderLeftWidth = 4;
      box.style.borderLeftColor = color;

      var head = Band(Layout.Row(6));
      head.style.flexWrap = Wrap.NoWrap;
      Layout.Add(box, head);
      Layout.Add(head, KindTitle(group));
      if (group.Kind is GroupKind.AtLeast or GroupKind.AtMost) {
        Layout.Add(head, StepperOf(group.Count.ToString(), delta => {
          group.Count = Mathf.Clamp(group.Count + delta, 0, 99);
          Render();
        }, typed => {
          if (NumberInput.TryParse(typed, true, out var count)) {
            group.Count = Mathf.Clamp(Mathf.RoundToInt(count), 0, 99);
          }
        }));
        Layout.Add(head, Skin.Text(_text.T("Group.OfN", group.Children.Count(c => !Evaluator.IsEmpty(c))), Skin.Small));
      }
      if (_evaluation.Values.TryGetValue(group, out var value)) {
        var filled = group.Children.Where(c => !Evaluator.IsEmpty(c)).ToList();
        var trues = filled.Count(c => _evaluation.Values.TryGetValue(c, out var v) && v);
        Layout.Add(head, _skin.Light(value, 12));
        Layout.Add(head, Skin.Text(_text.T(value ? "Value.True" : "Value.False", trues, filled.Count), Skin.Small));
      } else {
        Layout.Add(head, Skin.Text(_text.T("Group.Empty"), Skin.Small, Skin.Yellow));
      }
      // "+ condition" / "+ logic" at the right of the title's band, so a container takes no line of its own for them.
      var push = Layout.Add(head, Spacer());
      var slots = Layout.Add(head, NodeSlots(n => group.Children.Add(n)));
      slots.style.flexWrap = Wrap.NoWrap;
      foreach (var slot in slots.Children()) {
        slot.style.alignSelf = Align.Center;
      }
      foreach (var part in head.Children()) {
        part.style.flexShrink = 0;
      }
      push.style.flexShrink = 1;
      if (!root) {
        Layout.Add(head, _skin.Cross(16, () => Remove(group)));
      }
      headEnd?.Invoke(head);

      foreach (var child in group.Children) {
        var line = Layout.Add(box, Lined(RenderNode(child), box));
        if (child is Group) {
          // A group inside a group: inset, so its own edge and band stand apart.
          line.style.marginLeft = line.style.marginRight = 10;
          line.style.marginTop = line.style.marginBottom = 6;
        }
      }
      return box;
    }

    /// <summary>One box at <see cref="BoxHeight"/>.</summary>
    private static void Even(VisualElement box) {
      box.style.height = box.style.minHeight = BoxHeight;
      box.style.paddingTop = box.style.paddingBottom = 0;
    }

    /// <summary>Every button in a block at the same height (the − + icons and number fields keep theirs).</summary>
    private static void EvenAll(VisualElement block) {
      block.Query<GameButton>().ForEach(Even);
    }

    /// <summary>A faint line between the rows of a group or a Then.</summary>
    private static readonly Color RowLine = new(0.95f, 0.9f, 0.8f, 0.09f);

    /// <summary>A group's or a Then's header: a darker band across it.</summary>
    private static VisualElement Band(VisualElement row) {
      row.style.backgroundColor = new Color(0f, 0f, 0f, 0.2f);
      Skin.Padding(row, 4, 10);
      return row;
    }

    /// <summary>Grows to push what follows to the right end of a row.</summary>
    private static VisualElement Spacer() {
      var spacer = new VisualElement();
      spacer.style.flexGrow = 1;
      spacer.style.flexShrink = 1;
      return spacer;
    }

    /// <summary>A row of <paramref name="parent"/>: a faint line above it, but under the header band.</summary>
    private static VisualElement Lined(VisualElement row, VisualElement parent) {
      if (parent.childCount > 1) {
        row.style.borderTopWidth = 1;
        row.style.borderTopColor = RowLine;
      }
      return row;
    }

    private static Color KindColor(GroupKind kind) => kind switch {
      GroupKind.All => new Color(0.5f, 0.68f, 0.35f),
      GroupKind.Any or GroupKind.AtLeast => new Color(0.36f, 0.56f, 0.69f),
      _ => new Color(0.75f, 0.38f, 0.31f),
    };

    /// <summary>"All of these ▾": the container's title; a click picks another kind.</summary>
    private VisualElement KindTitle(Group group) {
      var title = Choice(_text.GroupTitle(group.Kind), _text.T("Picker.Kind"), () => KindChoices(group));
      title.Tint = KindColor(group.Kind) * 0.75f;
      title.HoverTint = KindColor(group.Kind);
      title.Label.RemoveFromClassList(Skin.Normal);
      title.Label.AddToClassList(Skin.Small);
      Skin.Padding(title, 0, 8);
      Even(title);
      _skin.Tip(title, _text.T("Group.Cycle"));
      return title;
    }

    private IEnumerable<(string, VisualElement, Action)> KindChoices(Group group) {
      foreach (var kind in new[] { GroupKind.All, GroupKind.Any, GroupKind.None, GroupKind.AtLeast, GroupKind.AtMost }) {
        var k = kind;
        var counted = k is GroupKind.AtLeast or GroupKind.AtMost;
        yield return (_text.GroupTitle(kind) + (counted ? " …" : ""), null, () => group.Kind = k);
      }
    }

    private VisualElement RenderCondition(Condition condition) {
      // [light] [handle] [fields, wrapping onto more lines] [✕]: only the fields wrap; nothing shrinks or overlaps.
      var tile = Layout.Row(6);
      tile.style.flexWrap = Wrap.NoWrap;
      tile.style.alignSelf = Align.Stretch;
      Skin.Padding(tile, 5, 10);

      tile.Add(_skin.Light(_evaluation.Values.TryGetValue(condition, out var value) ? value : null, 12));

      var fields = Layout.Add(tile, Layout.Row(5));
      fields.style.flexShrink = 1;
      fields.style.flexGrow = 1;
      Fields(fields, condition);
      _evaluation.Readings.TryGetValue(condition, out var reading);
      foreach (var field in fields.Children()) {
        field.style.flexShrink = 0;
        field.style.marginTop = field.style.marginBottom = 1;
      }
      // The reading and ✕ at the right end, in a column down the group.
      var readingText = _text.Reading(condition, reading, _building.Readings, _building.StateLabel);
      if (readingText != null) {
        Layout.Add(tile, Skin.Text(readingText, Skin.Small, Skin.Yellow)).style.flexShrink = 0;
      }

      Layout.Add(tile, _skin.Cross(StepIcon, () => Remove(condition)));
      EvenAll(tile);
      return tile;
    }

    private void Fields(VisualElement tile, Condition condition) {
      switch (condition) {
        case MeasureCondition m:
          Layout.Add(tile, Choice(_text.MeasureName(m.Measure, _building.Readings.WaterNaming), null, () => MeasureChoices(m)));
          ReadingChips(tile, m);
          Layout.Add(tile, Choice(_text.T("Field." + m.Direction), null, () => DirectionChoices(m), columns: 2));
          Layout.Add(tile, Stepper(m.Measure, () => m.Threshold, v => SetThreshold(m, v)));
          if (MeasureCondition.Ranged(m.Direction)) {
            Layout.Add(tile, Skin.Text(_text.T("Field.And"), Skin.Normal, Skin.Bold));
            Layout.Add(tile, Stepper(m.Measure, () => m.Upper, v => m.Upper = v));
          } else if (!MeasureCondition.Ordered(m.Direction)) {
            // No side to restart from.
          } else if (m.Restart.HasValue) {
            Layout.Add(tile, Skin.Text(_text.T("Field.Again"), Skin.Normal, Skin.Bold));
            Layout.Add(tile, Stepper(m.Measure, () => m.Restart.Value, v => SetRestart(m, v)));
            Layout.Add(tile, _skin.Cross(14, () => {
              m.Restart = null;
              Render();
            }));
          } else {
            Layout.Add(tile, _skin.Button(_text.T("Field.AddAgain"), () => {
              m.Restart = DefaultRestart(m);
              m.Latched = true;
              Render();
            }));
          }
          break;
        case InputsCondition:
          Layout.Add(tile, Skin.Text(_text.T("Leaf.Inputs"), Skin.Normal, Skin.Bold));
          break;
        case SeasonCondition s:
          Layout.Add(tile, Skin.Text(_text.T("Field.SeasonIs"), Skin.Normal, Skin.Bold));
          foreach (var season in new[] { Season.Temperate, Season.Drought, Season.Badtide }) {
            var se = season;
            Layout.Add(tile, _skin.Button(_text.T("Season." + season), () => {
              s.Seasons ^= se;
              Render();
            }, (s.Seasons & season) != 0));
          }
          break;
        case HoursCondition h:
          Layout.Add(tile, Skin.Text(_text.T("Field.From"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, HourStepper(() => h.From, v => h.From = v));
          Layout.Add(tile, Skin.Text(_text.T("Field.To"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, HourStepper(() => h.To, v => h.To = v));
          break;
        case WorkingHoursCondition w:
          Layout.Add(tile, Choice(_text.T(w.Working ? "Leaf.WorkingHours" : "Leaf.NonWorkingHours"), null,
              () => new (string, VisualElement, Action)[] {
                (_text.T("Leaf.WorkingHours"), null, () => w.Working = true),
                (_text.T("Leaf.NonWorkingHours"), null, () => w.Working = false),
              }));
          break;
        case ConstantCondition c:
          Layout.Add(tile, Choice(_text.T(c.Value ? "Leaf.True" : "Leaf.False"), null,
              () => new (string, VisualElement, Action)[] {
                (_text.T("Leaf.True"), null, () => c.Value = true),
                (_text.T("Leaf.False"), null, () => c.Value = false),
              }));
          break;
        case BuildingStateCondition b:
          Layout.Add(tile, Skin.Text(_text.T("Field.ThisBuilding"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, Choice(_text.T("State." + b.State), _text.T("Picker.BuildingState"), () => BuildingStateChoices(b)));
          break;
        case SettingCondition t when _building.Target(t.Setting) is INumberTarget number
                                     && (t.IsRange || number.ValueOf(t.State).HasValue):
          if (!t.IsRange) {
            // An exact value from before ranges: the range of that one value. ("No limit" stays as it was.)
            t.From = t.To = number.ValueOf(t.State);
            t.State = "";
          }
          Layout.Add(tile, Skin.Text(_text.T("Field.SettingBetween", SettingName(t.Setting)), Skin.Normal, Skin.Bold));
          Layout.Add(tile, SettingStepper(number, () => t.From.Value, v => {
            t.From = v;
            t.To = Mathf.Max(t.To.Value, v);
          }));
          Layout.Add(tile, Skin.Text(_text.T("Field.And"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, SettingStepper(number, () => t.To.Value, v => {
            t.To = v;
            t.From = Mathf.Min(t.From.Value, v);
          }));
          break;
        case SettingCondition t:
          Layout.Add(tile, Skin.Text(_text.T("Field.SettingIs", SettingName(t.Setting)), Skin.Normal, Skin.Bold));
          Layout.Add(tile, Choice(_building.StateLabel(t.Setting, t.State), SettingName(t.Setting), () => SettingStateChoices(t)));
          break;
        case SignalCondition g:
          Layout.Add(tile, Skin.Text(_text.T("Field.Signal"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, Choice(_text.SignalName(g), _text.T("Picker.Signal"), () => SignalChoices(g)));
          Layout.Add(tile, Choice(_text.T(g.On ? "Field.SignalOn" : "Field.SignalOff"), null,
              () => new (string, VisualElement, Action)[] {
                (_text.T("Field.SignalOn"), null, () => g.On = true),
                (_text.T("Field.SignalOff"), null, () => g.On = false),
              }));
          break;
        case WireCondition x:
          Layout.Add(tile, Skin.Text(_text.T("Field.Wire"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, Choice(_text.T(x.NotWired ? "Wire.Disconnected" : x.On ? "Wire.On" : "Wire.Off"), null, () => new (string, VisualElement, Action)[] {
            (_text.T("Wire.On"), null, () => { x.On = true; x.NotWired = false; }),
            (_text.T("Wire.Off"), null, () => { x.On = false; x.NotWired = false; }),
            (_text.T("Wire.Disconnected"), null, () => x.NotWired = true),
          }));
          break;
      }
    }

    /// <summary>
    /// The measures of the condition's picker section ("District": stock, fill rate, made per day…), to switch it in
    /// place. A district good stays when the new measure is about a district good too; the rest is the new one's default.
    /// </summary>
    private IEnumerable<(string, VisualElement, Action)> MeasureChoices(MeasureCondition m) {
      var sections = new List<List<(string Label, MeasureCondition Made)>>();
      List<(string, MeasureCondition)> section = null;
      foreach (var (label, make) in ConditionFactories()) {
        if (make == null) {
          section = new List<(string, MeasureCondition)>();
          sections.Add(section);
        } else if (section != null && make() is MeasureCondition made) {
          section.Add((label, made));
        }
      }
      var mine = sections.FirstOrDefault(list => list.Any(c => c.Made.Measure == m.Measure));
      if (mine == null) {
        yield return (_text.MeasureName(m.Measure, _building.Readings.WaterNaming), null, () => { });
        yield break;
      }
      foreach (var (label, made) in mine) {
        var n = made;
        yield return (label, null, () => SwitchMeasure(m, n));
      }
    }

    /// <summary>This district (with a doorway), all districts, then each district by name (and a chosen one that's gone).</summary>
    private IEnumerable<(string, VisualElement, Action)> DistrictChoices(MeasureCondition m) {
      if (_building.Readings.HasDistrict) {
        yield return (_text.DistrictName(DistrictScope.Own), null, () => m.District = DistrictScope.Own);
      }
      yield return (_text.DistrictName(DistrictScope.All), null, () => m.District = DistrictScope.All);
      var found = false;
      foreach (var district in _districtFinder.Districts) {
        var scope = DistrictFinder.ScopeOf(district);
        found |= m.District.IsNamed && _districtFinder.Find(m.District) == district;
        yield return (_text.DistrictName(scope), null, () => m.District = scope);
      }
      if (m.District.IsNamed && !found) {
        yield return (_text.DistrictName(m.District), null, () => { });
      }
    }

    private static void SwitchMeasure(MeasureCondition m, MeasureCondition n) {
      if (m.Measure == n.Measure && (!VariableMeasures.IsVariable(m.Measure) || m.Good == n.Good)) {
        return;
      }
      m.Combine = n.Combine;
      static bool DistrictGood(Measure x) => DistrictMeasures.IsDistrict(x) && BlockText.HasGood(x);
      var keepGood = DistrictGood(m.Measure) && DistrictGood(n.Measure) && m.Good.Length > 0;
      m.Measure = n.Measure;
      m.Good = keepGood ? m.Good : n.Good;
      m.Direction = n.Direction;
      m.Threshold = n.Threshold;
      m.Restart = n.Restart;
      m.Latched = true;
      m.Days = n.Days;
      if (!DistrictMeasures.IsDistrict(n.Measure)) {
        m.District = DistrictScope.Own;
      }
    }

    /// <summary>"3 days": the days a daily measure averages, 1 to <see cref="DistrictMeasures.MaxDays"/>.</summary>
    private VisualElement DaysStepper(MeasureCondition m) =>
        StepperOf(_text.T(m.Days == 1 ? "Field.Day" : "Field.Days", m.Days), delta => {
          m.Days = Mathf.Clamp(m.Days + delta, 1, DistrictMeasures.MaxDays);
          Render();
        }, typed => {
          if (NumberInput.TryParse(typed, true, out var days)) {
            m.Days = Mathf.Clamp(Mathf.RoundToInt(days), 1, DistrictMeasures.MaxDays);
          }
        });

    /// <summary>The comparisons, two to a row; a restart value moves to the new side, or goes with the sides.</summary>
    private IEnumerable<(string, VisualElement, Action)> DirectionChoices(MeasureCondition m) {
      foreach (var (direction, symbol) in new[] {
          (Direction.Below, "<"), (Direction.Above, ">"), (Direction.AtMost, "\u2264"), (Direction.AtLeast, "\u2265"),
          (Direction.Exactly, "="), (Direction.Different, "\u2260"),
          (Direction.Between, "[ ]"), (Direction.Outside, "] [") }) {
        var d = direction;
        // The symbol in a slot of its own, so the words line up whatever its width.
        var mark = Skin.Text(symbol, Skin.Normal, Skin.Bold);
        mark.style.width = 20;
        mark.style.unityTextAlign = TextAnchor.MiddleCenter;
        yield return (_text.T("Field." + d), mark, () => {
          if (m.Direction == d) {
            return;
          }
          var turned = MeasureCondition.Downward(m.Direction) != MeasureCondition.Downward(d);
          if (MeasureCondition.Ranged(d) && !MeasureCondition.Ranged(m.Direction)) {
            m.Upper = m.Threshold + Step(m.Measure) * 5f;
          }
          m.Direction = d;
          if (!MeasureCondition.Ordered(d)) {
            m.Restart = null;
          } else if (turned && m.Restart.HasValue) {
            m.Restart = DefaultRestart(m);
          }
          m.Latched = true;
        });
      }
    }

    /// <summary>The states a setting can be in, for a "this building's … is …" block.</summary>
    private IEnumerable<(string, VisualElement, Action)> SettingStateChoices(SettingCondition t) {
      foreach (var option in _building.Options(t.Setting)) {
        var id = option.Id;
        yield return (option.Label, ActionIcon(new RuleAction(t.Setting, id), 24), () => t.State = id);
      }
    }

    /// <summary>The states this building has, to switch a "this building" block to another.</summary>
    private IEnumerable<(string, VisualElement, Action)> BuildingStateChoices(BuildingStateCondition b) {
      var readings = _building.Readings;
      foreach (BuildingState state in Enum.GetValues(typeof(BuildingState))) {
        var applies = state == BuildingState.NoPower ? readings.UsesPower : readings.HasRecipes;
        if (applies || state == b.State) {
          var st = state;
          yield return (_text.T("State." + state), null, () => b.State = st);
        }
      }
    }

    /// <summary>A threshold moved past the restart value takes it along, to the usual distance.</summary>
    private static void SetThreshold(MeasureCondition m, float value) {
      var latched = m.Latches;
      m.Threshold = value;
      if (latched && !m.Latches) {
        m.Restart = DefaultRestart(m);
      }
    }

    /// <summary>The restart value stops at the threshold: past it, it would do nothing.</summary>
    private static void SetRestart(MeasureCondition m, float value) =>
        m.Restart = MeasureCondition.Downward(m.Direction) ? Mathf.Min(value, m.Threshold) : Mathf.Max(value, m.Threshold);

    private static float DefaultRestart(MeasureCondition m) {
      var step = Step(m.Measure) * 5f;
      return MeasureCondition.Downward(m.Direction) ? Mathf.Max(Min(m.Measure), m.Threshold - step) : m.Threshold + step;
    }

    private static float Step(Measure measure) => WaterMeasures.Base(measure) switch {
      Measure.DistrictStock => 10f,
      Measure.DistrictProduced or Measure.DistrictConsumed or Measure.DistrictNet => 1f,
      Measure.OutputStock or Measure.InputStock or Measure.ReadyToCollect or Measure.FinishedBatches => 1f,
      Measure.DistrictFillRate or Measure.WaterContamination or Measure.DistrictNeed => 5f,
      Measure.WaterDepth or Measure.GreatestWaterDepth => 0.1f,
      Measure.WaterFlow => 0.1f,
      Measure.BatteryCharge or Measure.PowerMet or Measure.Productivity or Measure.ProductionProgress
          or Measure.ConstructionProgress or Measure.BreedingProgress => 5f,
      Measure.PowerSupply or Measure.PowerDemand or Measure.OwnPowerOutput or Measure.PowerSurplus
          or Measure.BatteryStored or Measure.BatteryCapacity or Measure.DistrictCapacity => 10f,
      Measure.HazardDuration => 1f,
      Measure.SciencePoints => 100f,
      Measure.DistrictBeavers or Measure.DistrictBots or Measure.DistrictBeds or Measure.DistrictHomeless
          or Measure.DistrictUnemployed or Measure.Workers or Measure.Visitors or Measure.DistrictWellbeing => 1f,
      Measure.SupplyHours or Measure.Residents or Measure.FreeBedsHere or Measure.SpotsToPlant or Measure.DayNumber
          or Measure.CycleNumber => 1f,
      _ when DistrictMeasures.IsPopulation(measure) => 1f,
      Measure.Variable or Measure.GlobalVariable => 1f,
      _ => 0.5f,
    };

    /// <summary>The lowest value: 0, but a daily surplus can be below 0 (a deficit).</summary>
    private static float Min(Measure measure) =>
        measure is Measure.DistrictNet or Measure.PowerSurplus || VariableMeasures.IsVariable(measure) ? -Max(measure) : 0f;

    private static float Max(Measure measure) => WaterMeasures.Base(measure) switch {
      Measure.DistrictFillRate or Measure.WaterContamination or Measure.BatteryCharge or Measure.DistrictNeed
          or Measure.PowerMet or Measure.Productivity or Measure.ProductionProgress
          or Measure.ConstructionProgress or Measure.BreedingProgress => 100f,
      Measure.Workers => 20f,
      Measure.Visitors => 50f,
      Measure.DistrictWellbeing => 100f,
      Measure.SupplyHours => 240f,
      Measure.WaterDepth or Measure.GreatestWaterDepth => 30f,
      Measure.WaterFlow => 10f,
      Measure.DaysUntilHazard or Measure.DaysUntilTemperate or Measure.HazardDuration => 60f,
      _ => 100000f,
    };

    private VisualElement Stepper(Measure measure, Func<float> get, Action<float> set) {
      var step = Step(measure);
      var min = Min(measure);
      var max = Max(measure);
      var whole = BlockText.Number(measure, 1.5f).IndexOfAny(new[] { '.', ',' }) < 0;
      var decimals = whole ? 0 : 2;
      return StepperOf(BlockText.Number(measure, get()) + _text.Unit(measure), delta => {
        // From a typed 0.25, − / + go 0.15 / 0.35 (no snapping to the step); Tidy drops float noise.
        set(NumberInput.Tidy(get() + delta * step, min, max, decimals));
        Render();
      }, typed => {
        if (NumberInput.TryParse(typed, whole, out var value)) {
          set(NumberInput.Tidy(value, min, max, decimals));
        }
      });
    }

    /// <summary>
    /// − value + for a number setting, kept to its range; whole numbers when its step and minimum are ("4 m", not
    /// "4.0 m").
    /// </summary>
    private VisualElement SettingStepper(INumberTarget number, Func<float> get, Action<float> set) {
      var whole = number.Step % 1f == 0f && number.Min % 1f == 0f;
      var decimals = whole ? 0 : 2;
      var text = get().ToString(whole ? "0" : "0.0#", System.Globalization.CultureInfo.CurrentCulture)
                 + (number.Unit == "°" ? "" : " ") + number.Unit;
      return StepperOf(text, delta => {
        set(NumberInput.Tidy(get() + delta * number.Step, number.Min, number.Max, decimals));
        Render();
      }, typed => {
        if (NumberInput.TryParse(typed, false, out var v)) {
          set(NumberInput.Tidy(v, number.Min, number.Max, decimals));
        }
      });
    }

    private VisualElement HourStepper(Func<float> get, Action<float> set) =>
        StepperOf(BlockText.Hours(get()), delta => {
          set(Mathf.Repeat(get() + delta * 0.5f, 24f));
          Render();
        }, typed => {
          if (NumberInput.TryParseHours(typed, out var hours)) {
            set(Mathf.Round(hours * 60f) / 60f);
          }
        });

    /// <summary>
    /// [−] value [+], the game's buttons and number field; shift-click moves 10 steps. The value can be typed:
    /// Enter or clicking elsewhere keeps it (<paramref name="typed"/>; a value it can't read is dropped).
    /// </summary>
    private VisualElement StepperOf(string value, Action<int> change, Action<string> typed) {
      var row = Layout.Row(3);
      row.style.flexWrap = Wrap.NoWrap;
      Layout.Add(row, _skin.Minus(StepIcon, shift => change(shift ? -10 : -1)));
      Layout.Add(row, NumberField(value, typed));
      Layout.Add(row, _skin.Plus(StepIcon, shift => change(shift ? 10 : 1)));
      return row;
    }

    private TextField NumberField(string value, Action<string> typed) => InputField(value, typed, 16, 56, true);

    /// <summary>A typed value in the game's input box: applied on Enter or when it loses focus, then redrawn.</summary>
    private TextField InputField(string value, Action<string> typed, int maxLength, float minWidth, bool centred) {
      var field = new TextField { value = value, isDelayed = true, maxLength = maxLength };
      field.AddToClassList(Skin.Normal);
      field.AddToClassList(Skin.Bold);
      field.style.marginLeft = field.style.marginRight = field.style.marginTop = field.style.marginBottom = 0;
      field.style.minWidth = minWidth;
      _skin.Input(field);
      Skin.Padding(field, 2, 6);
      var input = field.Q(className: TextField.inputUssClassName);
      if (input != null) {
        // The game's input background is on the field; the inner box is see-through, with white centred text.
        input.style.backgroundColor = Color.clear;
        input.style.borderLeftWidth = input.style.borderRightWidth = 0;
        input.style.borderTopWidth = input.style.borderBottomWidth = 0;
        input.style.color = Color.white;
        input.style.unityTextAlign = centred ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
        input.style.paddingLeft = input.style.paddingRight = 0;
        input.style.paddingTop = input.style.paddingBottom = 0;
        input.style.marginLeft = input.style.marginRight = input.style.marginTop = input.style.marginBottom = 0;
      }
      field.RegisterCallback<FocusInEvent>(_ => {
        if (!_typing) {
          _typing = true;
          _inputBlocker.Block();
        }
        // Select it all: typing replaces the value.
        field.schedule.Execute(() => field.SelectAll());
      });
      field.RegisterCallback<FocusOutEvent>(_ => StopTyping());
      field.RegisterValueChangedCallback(evt => {
        if (evt.newValue == value) {
          return;
        }
        typed(evt.newValue);
        // Redraw after the event: the field that sent it is still being handled.
        field.schedule.Execute(Render);
      });
      return field;
    }

    private void StopTyping() {
      if (_typing) {
        _typing = false;
        _inputBlocker.Unblock();
      }
    }

    /// <summary>A good's icon, or null when there's no such good.</summary>
    private VisualElement GoodIcon(string good, float size) {
      if (string.IsNullOrEmpty(good) || !_goods.HasGood(good)) {
        return null;
      }
      var image = new Image { sprite = _goodDescriber.GetIcon(good) };
      image.style.width = image.style.height = size;
      return image;
    }

    /// <summary>The beavers' needs under their groups, as the wellbeing window lists them.</summary>
    private IEnumerable<(string, VisualElement, Action)> NeedChoices(MeasureCondition m) {
      foreach (var (title, needs) in _text.NeedGroups) {
        yield return (title, null, null);
        foreach (var need in needs) {
          var id = need.Id;
          yield return (need.DisplayName.Value, null, () => m.Good = id);
        }
      }
    }

    private VisualElement GoodChip(MeasureCondition m) {
      var chip = _skin.Button(_text.GoodName(m.Good, m.Measure), () => OpenPicker(_text.T("Picker.Good"), GoodChoices(m)));
      if (!string.IsNullOrEmpty(m.Good) && _goods.HasGood(m.Good)) {
        chip.SetIcon(_goodDescriber.GetIcon(m.Good), 18);
      }
      return chip;
    }

    /// <summary>
    /// The goods to pick from: this building's own goods first (its recipes' ingredients and products, the ones
    /// that matter for its input and output conditions), then every other good. A null action is a caption.
    /// </summary>
    private IEnumerable<(string, VisualElement, Action)> GoodChoices(MeasureCondition m) {
      if (m.Measure == Measure.ReadyToCollect && _building.Readings.Yields is { } yields) {
        // Only what this building collects: everything together, then each good.
        yield return (_text.T("Picker.ThisBuilding"), null, null);
        yield return (_text.T("Good.AllReady"), null, () => m.Good = "");
        foreach (var id in yields.Goods.Where(g => _goods.HasGood(g))) {
          var good = id;
          yield return (_goods.GetGood(id).PluralDisplayName.Value, Icon(_goodDescriber.GetIcon(id)), () => m.Good = good);
        }
        yield break;
      }
      var holder = _building.Readings;
      if (m.Measure is Measure.InputStock or Measure.OutputStock && !holder.HasRecipes) {
        // Only what it holds: a pod's nutrients, an engine's fuel, what a flag gathered.
        var output = m.Measure == Measure.OutputStock;
        yield return (_text.T("Picker.ThisBuilding"), null, null);
        if (output) {
          yield return (_text.T("Good.Products"), null, () => m.Good = "");
        }
        foreach (var id in holder.HeldGoods(!output)) {
          var good = id;
          yield return (_text.GoodName(id), GoodIcon(id, 24), () => {
            // A wonder's full amount follows the good, unless another number was typed.
            if (WonderNeeds(m.Good) is { } before && m.Threshold == before && WonderNeeds(good) is { } after) {
              m.Threshold = after;
            }
            m.Good = good;
          });
        }
        yield break;
      }
      var own = new List<string>();
      var manufactory = _building.GetComponent<Timberborn.Workshops.Manufactory>();
      if (manufactory) {
        foreach (var recipe in manufactory.ProductionRecipes) {
          var goods = m.Measure == Measure.InputStock ? recipe.Ingredients
              : m.Measure == Measure.OutputStock ? recipe.Products
              : recipe.Ingredients.Concat(recipe.Products);
          foreach (var good in goods) {
            if (_goods.HasGood(good.Id) && !own.Contains(good.Id)) {
              own.Add(good.Id);
            }
          }
        }
      }
      if (m.Measure == Measure.OutputStock || own.Count > 0) {
        yield return (_text.T("Picker.ThisBuilding"), null, null);
      }
      if (m.Measure == Measure.OutputStock) {
        yield return (_text.T("Good.Products"), null, () => m.Good = "");
      }
      foreach (var id in own) {
        var good = id;
        yield return (_goods.GetGood(id).PluralDisplayName.Value, Icon(_goodDescriber.GetIcon(id)), () => m.Good = good);
      }
      // Every other good under the game's good groups (as its stock windows list them); goods of a group the
      // game doesn't list (a mod's) last, under "Other goods".
      var listed = new HashSet<string>(own);
      foreach (var group in _goodGroups.GoodGroupSpecs) {
        var goods = _goods.GetGoodsForGroup(group.Id)
            .Where(id => !listed.Contains(id))
            .Select(id => _goods.GetGood(id))
            .OrderBy(g => g.GoodOrder).ToList();
        if (goods.Count == 0) {
          continue;
        }
        yield return (group.DisplayName.Value, null, null);
        foreach (var good in goods) {
          var id = good.Id;
          listed.Add(id);
          yield return (good.PluralDisplayName.Value, Icon(_goodDescriber.GetIcon(id)), () => m.Good = id);
        }
      }
      var rest = _goods.Goods.Where(id => !listed.Contains(id)).Select(id => _goods.GetGood(id))
          .OrderBy(g => g.GoodGroupId).ThenBy(g => g.GoodOrder).ToList();
      if (rest.Count > 0) {
        yield return (_text.T("Picker.OtherGoods"), null, null);
      }
      foreach (var good in rest) {
        var id = good.Id;
        yield return (good.PluralDisplayName.Value, Icon(_goodDescriber.GetIcon(id)), () => m.Good = id);
      }
    }


    /// <summary>A "+" slot: a click opens <paramref name="pick"/> (a picker that puts the choice there).</summary>
    private VisualElement Slot(string text, Action pick) {
      var slot = new VisualElement();
      slot.style.alignSelf = Align.FlexStart;
      _skin.Frame(slot);
      Skin.Padding(slot, 0, 10);
      Even(slot);
      slot.style.justifyContent = Justify.Center;
      slot.Add(Skin.Text(text, Skin.Small, Skin.Yellow, Skin.Bold));
      slot.style.opacity = 0.8f;
      slot.RegisterCallback<PointerEnterEvent>(_ => slot.style.opacity = 1f);
      slot.RegisterCallback<PointerLeaveEvent>(_ => slot.style.opacity = 0.8f);
      slot.RegisterCallback<ClickEvent>(_ => {
        _skin.ClickSound();
        pick();
      });
      return slot;
    }

    private void Remove(Node node) {
      foreach (var entry in _edit.Walk()) {
        if (entry.Rule.Condition == node) {
          entry.Rule.Condition = null;
          Render();
          return;
        }
      }
      foreach (var group in _edit.AllNodes().OfType<Group>()) {
        if (group.Children.Remove(node)) {
          Render();
          return;
        }
      }
    }
  }

}
