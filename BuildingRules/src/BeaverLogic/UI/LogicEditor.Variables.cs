using System;
using System.Collections.Generic;
using BeaverLogic.Core;
using BeaverLogic.Core.Blocks;
using UnityEngine.UIElements;

namespace BeaverLogic.UI {

  public partial class LogicEditor {
    // ---------------------------------------------------------------- variable values

    /// <summary>The value being edited for a variable action (parsed once, then changed in place); null for "keep".</summary>
    private ValueExpr ValueOf(RuleAction action) {
      if (_values.TryGetValue(action, out var expr)) {
        return expr;
      }
      if (!ValueExpr.TryParse(action.State, out expr)) {
        return null;
      }
      _values[action] = expr;
      return expr;
    }

    /// <summary>Puts a new state on a variable action ("keep", or a value), dropping the one being edited.</summary>
    private void SetValueState(RuleAction action, string state) {
      _values.Remove(action);
      action.State = state;
    }

    /// <summary>Writes the values being edited back into their actions' states.</summary>
    private void FlushValues() {
      foreach (var pair in _values) {
        pair.Key.State = pair.Value.ToString();
      }
    }

    /// <summary>"= [A ▾] [+ ▾] [B ▾]", or "= keep its value ▾".</summary>
    private void VariableAction(VisualElement line, RuleAction action) {
      Layout.Add(line, Skin.Text("=", Skin.Normal, Skin.Bold, Skin.Yellow));
      var expr = ValueOf(action);
      if (expr == null) {
        Layout.Add(line, Choice(_text.T("Var.Keep"), SettingName(action.Setting), () => new (string, VisualElement, Action)[] {
            (_text.T("Var.Keep"), null, () => SetValueState(action, ValueExpr.Keep)),
            (_text.T("Var.SetValue"), null, () => SetValueState(action, "0")),
        }, amber: true));
        return;
      }
      OperandField(line, expr.A, o => expr.A = o);
      Layout.Add(line, Choice(expr.Op == ValueOp.None ? _text.T("Op.Pick") : _text.T("Op." + expr.Op), _text.T("Picker.Op"),
          () => OpChoices(action, expr)));
      if (expr.Op != ValueOp.None) {
        OperandField(line, expr.B, o => expr.B = o);
      }
    }

    private IEnumerable<(string, VisualElement, Action)> OpChoices(RuleAction action, ValueExpr expr) {
      foreach (ValueOp op in Enum.GetValues(typeof(ValueOp))) {
        var o = op;
        yield return (_text.T("Op." + op + ".Choice"), null, () => {
          expr.Op = o;
          expr.B = o == ValueOp.None ? null : expr.B ?? Operand.Of(o is ValueOp.Multiply or ValueOp.Divide ? 1 : 0);
        });
      }
      yield return ("", null, null);
      yield return (_text.T("Var.Keep"), null, () => SetValueState(action, ValueExpr.Keep));
    }

    /// <summary>
    /// One side of a value: a typed number with a ▾ to read something instead, or a reading's chips (what it reads,
    /// its good, district, days; a variable's name and how a global one combines).
    /// </summary>
    private void OperandField(VisualElement line, Operand operand, Action<Operand> replace) {
      if (operand.IsNumber) {
        Layout.Add(line, NumberField(BlockText.VariableNumber(operand.Number), typed => {
          if (NumberInput.TryParse(typed, false, out var v)) {
            operand.Number = v;
          }
        }));
        Layout.Add(line, Choice("", _text.T("Picker.Operand"), () => OperandChoices(replace)));
        return;
      }
      var m = operand.Reading;
      Layout.Add(line, Choice(VariableMeasures.IsVariable(m.Measure) ? _text.MeasureName(m.Measure)
          : _text.MeasureName(m.Measure, _building.Readings.WaterNaming), _text.T("Picker.Operand"), () => OperandChoices(replace),
          amber: true));
      ReadingChips(line, m);
    }

    /// <summary>A number, then everything a condition can read here, under the same captions.</summary>
    private IEnumerable<(string, VisualElement, Action)> OperandChoices(Action<Operand> replace) {
      yield return (_text.T("Picker.Number"), null, null);
      yield return (_text.T("Picker.ANumber"), null, () => replace(Operand.Of(0)));
      string caption = null;
      foreach (var (label, make) in ConditionFactories()) {
        if (make == null) {
          caption = label;
          continue;
        }
        if (make() is not MeasureCondition) {
          continue;
        }
        if (caption != null) {
          yield return (caption, null, null);
          caption = null;
        }
        var f = make;
        yield return (label, null, () => replace(Operand.Of((MeasureCondition) f())));
      }
    }
  }

}
