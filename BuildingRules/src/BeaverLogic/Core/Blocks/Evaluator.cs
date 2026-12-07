using System.Collections.Generic;

namespace BeaverLogic.Core.Blocks {

  /// <summary>The result of one evaluation, with what each block said (for the lights in the editor).</summary>
  public sealed class Evaluation {
    public readonly Dictionary<Node, bool> Values = new();
    public readonly Dictionary<Condition, float?> Readings = new();

    /// <summary><see cref="ProgramMode.WorksWhen"/>: whether the building should work.</summary>
    public bool Works = true;

    /// <summary><see cref="ProgramMode.States"/>: the chosen state.</summary>
    public string State = "";

    /// <summary><see cref="ProgramMode.States"/>: the matching row, -1 for "otherwise".</summary>
    public int Row = -1;

    /// <summary>The block that decided "off" (or, for states, the row's deciding block); null when on.</summary>
    public Node Reason;
  }

  public static class Evaluator {

    /// <summary>
    /// Evaluates every block (no short-cut, so every latch and light is up to date) and returns the result.
    /// Updates the latches of <see cref="MeasureCondition"/>s.
    /// </summary>
    public static Evaluation Evaluate(BlockProgram program, IReadings readings) {
      var result = new Evaluation();
      if (program.Mode == ProgramMode.WorksWhen) {
        result.Works = program.Root == null || Eval(program.Root, readings, result);
        result.Reason = result.Works ? null : Explain(program.Root, result);
        return result;
      }
      result.State = program.Otherwise;
      for (var i = 0; i < program.Rows.Count; i++) {
        var row = program.Rows[i];
        var matches = row.Condition != null && Eval(row.Condition, readings, result);
        if (matches && result.Row < 0) {
          result.Row = i;
          result.State = row.State;
          result.Reason = Decider(row.Condition, result);
        }
      }
      return result;
    }

    private static bool Eval(Node node, IReadings readings, Evaluation result) {
      bool value;
      if (node is Group group) {
        var trues = 0;
        foreach (var child in group.Children) {
          if (Eval(child, readings, result)) {
            trues++;
          }
        }
        value = group.Kind switch {
          GroupKind.All => trues == group.Children.Count,
          GroupKind.Any => trues > 0,
          _ => trues == 0,
        };
      } else {
        var condition = (Condition) node;
        value = condition.Evaluate(readings, out var reading);
        result.Readings[condition] = reading;
      }
      result.Values[node] = value;
      return value;
    }

    /// <summary>Why <paramref name="node"/> is false: the deepest block that makes it so.</summary>
    private static Node Explain(Node node, Evaluation result) {
      if (node is not Group group) {
        return node;
      }
      switch (group.Kind) {
        case GroupKind.All:
          foreach (var child in group.Children) {
            if (!result.Values[child]) {
              return Explain(child, result);
            }
          }
          return group;
        case GroupKind.None:
          foreach (var child in group.Children) {
            if (result.Values[child]) {
              return Decider(child, result);
            }
          }
          return group;
        default:
          return group;
      }
    }

    /// <summary>Why <paramref name="node"/> is true: the deepest block that makes it so.</summary>
    private static Node Decider(Node node, Evaluation result) {
      if (node is not Group group) {
        return node;
      }
      switch (group.Kind) {
        case GroupKind.Any:
          foreach (var child in group.Children) {
            if (result.Values[child]) {
              return Decider(child, result);
            }
          }
          return group;
        default:
          return group;
      }
    }
  }
}
