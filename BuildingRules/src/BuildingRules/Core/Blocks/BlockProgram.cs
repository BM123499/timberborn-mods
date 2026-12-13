using System.Collections.Generic;

namespace BuildingRules.Core.Blocks {

  public enum ProgramMode {
    /// <summary>On/off buildings: the building works while the root slot is true.</summary>
    WorksWhen,
    /// <summary>Several-state buildings: the first row whose slot is true sets the state, else "otherwise".</summary>
    States,
  }

  /// <summary>One row of a several-state program: "1.5 m when ...".</summary>
  public sealed class StateRow {
    /// <summary>The building's own id for the state (a floodgate height, "open", a recipe id).</summary>
    public string State;
    /// <summary>Null = empty slot: the row never matches.</summary>
    public Node Condition;

    public StateRow(string state, Node condition) {
      State = state;
      Condition = condition;
    }
  }

  /// <summary>A building's program: one root block.</summary>
  public sealed class BlockProgram {
    public ProgramMode Mode;
    /// <summary><see cref="ProgramMode.WorksWhen"/>: the root slot (null = empty = always works).</summary>
    public Node Root;
    /// <summary><see cref="ProgramMode.States"/>: checked from the top.</summary>
    public readonly List<StateRow> Rows = new();
    /// <summary><see cref="ProgramMode.States"/>: the state when no row matches.</summary>
    public string Otherwise = "";

    public static BlockProgram WorksWhen(Node root) => new() { Mode = ProgramMode.WorksWhen, Root = root };

    public static BlockProgram States(string otherwise, params StateRow[] rows) {
      var program = new BlockProgram { Mode = ProgramMode.States, Otherwise = otherwise ?? "" };
      program.Rows.AddRange(rows);
      return program;
    }

    /// <summary>Every node of the program, depth first (rows in order).</summary>
    public IEnumerable<Node> AllNodes() {
      if (Mode == ProgramMode.WorksWhen) {
        foreach (var n in Walk(Root)) {
          yield return n;
        }
      } else {
        foreach (var row in Rows) {
          foreach (var n in Walk(row.Condition)) {
            yield return n;
          }
        }
      }
    }

    public static IEnumerable<Node> Walk(Node node) {
      if (node == null) {
        yield break;
      }
      yield return node;
      if (node is Group group) {
        foreach (var child in group.Children) {
          foreach (var n in Walk(child)) {
            yield return n;
          }
        }
      }
    }
  }
}
