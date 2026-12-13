using System;
using System.Collections.Generic;

namespace BuildingRules.Core.Blocks {

  public enum IssueKind {
    /// <summary>A state row with nothing in its slot: it never matches.</summary>
    EmptyRow,
    /// <summary>An ALL/ANY/NONE with nothing inside (ALL and NONE count as true, ANY as false).</summary>
    EmptyGroup,
    /// <summary>A good that doesn't exist (any more): e.g. from a mod that was removed. The block reads false.</summary>
    UnknownGood,
    /// <summary>A block this building can't read (no water here, no recipe...). It reads false.</summary>
    NotForThisBuilding,
  }

  public readonly struct Issue {
    public readonly IssueKind Kind;
    /// <summary>The block, or null for an empty row.</summary>
    public readonly Node Node;
    /// <summary>The row, for <see cref="IssueKind.EmptyRow"/>; else -1.</summary>
    public readonly int Row;

    public Issue(IssueKind kind, Node node, int row = -1) {
      Kind = kind;
      Node = node;
      Row = row;
    }
  }

  public static class Validation {

    /// <param name="goodExists">Whether a good id is known to the game.</param>
    /// <param name="applies">Whether this building can read the block.</param>
    public static List<Issue> Check(BlockProgram program, Func<string, bool> goodExists, Func<Condition, bool> applies) {
      var issues = new List<Issue>();
      if (program.Mode == ProgramMode.States) {
        for (var i = 0; i < program.Rows.Count; i++) {
          if (program.Rows[i].Condition == null) {
            issues.Add(new Issue(IssueKind.EmptyRow, null, i));
          }
        }
      }
      foreach (var node in program.AllNodes()) {
        switch (node) {
          case Group { Children.Count: 0 }:
            issues.Add(new Issue(IssueKind.EmptyGroup, node));
            break;
          case Condition condition:
            if (condition is MeasureCondition m && m.Measure != Measure.DistrictNeed && m.Good.Length > 0 && !goodExists(m.Good)) {
              issues.Add(new Issue(IssueKind.UnknownGood, node));
            } else if (!applies(condition)) {
              issues.Add(new Issue(IssueKind.NotForThisBuilding, node));
            }
            break;
        }
      }
      return issues;
    }
  }
}
