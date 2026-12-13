using System.Collections.Generic;

namespace BuildingRules.Core.Blocks {

  /// <summary>The result of one evaluation, with what each block said (for the lights in the editor).</summary>
  public class Evaluation {
    public readonly Dictionary<Node, bool> Values = new();
    public readonly Dictionary<Condition, float?> Readings = new();
  }

  public static class Evaluator {

    /// <summary>
    /// Nothing filled in: null, or a container holding only empty containers. An empty container has no value
    /// (no light): its container skips it, and a rule whose condition is empty never matches.
    /// </summary>
    public static bool IsEmpty(Node node) {
      if (node == null) return true;
      if (node is not Group g) return false;
      foreach (var child in g.Children) {
        if (!IsEmpty(child)) return false;
      }
      return true;
    }

    /// <summary>The value of a block (false for an empty one, which gets no light).</summary>
    internal static bool Eval(Node node, IReadings readings, Evaluation result) {
      bool value;
      if (node is Group group) {
        var trues = 0;
        var filled = 0;
        foreach (var child in group.Children) {
          var holds = Eval(child, readings, result);
          // An empty container gets no value: left out of the count.
          if (child is Group && !result.Values.ContainsKey(child)) {
            continue;
          }
          filled++;
          if (holds) {
            trues++;
          }
        }
        if (filled == 0) {
          return false;
        }
        value = group.Kind switch {
          GroupKind.All => trues == filled,
          GroupKind.Any => trues > 0,
          GroupKind.AtLeast => trues >= group.Count,
          GroupKind.AtMost => trues <= group.Count,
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

    /// <summary>Why <paramref name="node"/> is true: the deepest block that makes it so.</summary>
    internal static Node Decider(Node node, Evaluation result) {
      if (node is not Group group) {
        return node;
      }
      switch (group.Kind) {
        case GroupKind.Any:
          foreach (var child in group.Children) {
            if (result.Values.TryGetValue(child, out var value) && value) {
              return Decider(child, result);
            }
          }
          return group;
        case GroupKind.All:
          // "All of" one block (a rule's container around a lone condition): that block.
          Node only = null;
          var filled = 0;
          foreach (var child in group.Children) {
            if (!IsEmpty(child)) {
              only = child;
              filled++;
            }
          }
          return filled == 1 ? Decider(only, result) : group;
        default:
          return group;
      }
    }
  }
}
