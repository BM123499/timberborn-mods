using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BeaverLogic.Core.Blocks {

  /// <summary>
  /// A program as compact text, for the save and for copy-settings. Grammar (strings percent-encoded):
  /// <code>
  /// program := "v1|W|" node?                         works when
  ///          | "v1|S|" otherwise ("|" state "=" node?)*   states
  /// node    := ("A" | "Y" | "N") "(" node ("," node)* ")"   all / any / none (or "()" when empty)
  ///          | "M[" measure ";" good ";" ("B"|"A") ";" threshold ";" restart? ";" ("1"|"0") (";" scope ";" days (";" combine)?)? "]"
  ///          | "I[]" | "S[" seasons "]" | "H[" from ";" to "]" | "K[" 1|0 "]" | "X[" 1|0 "]" | "B[" state "]"
  ///          | "T[" setting ";" state "]"   (both escaped)
  ///          | "T[" setting ";;" from ";" to "]"   (a number setting between from and to)
  /// scope   := "" (the building's own district) | "all" | "d:" id ":" name   (id and name escaped)
  /// </code>
  /// The latch of a measure is saved with it, so a load doesn't flip buildings.
  /// </summary>
  public static class ProgramText {

    public const string Version = "v1";

    public static string Write(BlockProgram program) {
      var sb = new StringBuilder(Version);
      if (program.Mode == ProgramMode.WorksWhen) {
        sb.Append("|W|");
        WriteNode(sb, program.Root);
      } else {
        sb.Append("|S|").Append(Escape(program.Otherwise));
        foreach (var row in program.Rows) {
          sb.Append('|').Append(Escape(row.State)).Append('=');
          WriteNode(sb, row.Condition);
        }
      }
      return sb.ToString();
    }

    /// <summary>Parses <see cref="Write"/>'s text; throws <see cref="FormatException"/> when it is not one.</summary>
    public static BlockProgram Read(string text) {
      if (text == null) {
        throw new FormatException("No program text");
      }
      var parts = text.Split('|');
      if (parts.Length < 3 || parts[0] != Version) {
        throw new FormatException($"Not a {Version} program: {text}");
      }
      if (parts[1] == "W") {
        if (parts.Length != 3) {
          throw new FormatException("A works-when program has one root");
        }
        return BlockProgram.WorksWhen(ReadNodeOrEmpty(parts[2]));
      }
      if (parts[1] != "S") {
        throw new FormatException($"Unknown program mode {parts[1]}");
      }
      var program = BlockProgram.States(Unescape(parts[2]));
      for (var i = 3; i < parts.Length; i++) {
        var eq = parts[i].IndexOf('=');
        if (eq < 0) {
          throw new FormatException($"State row without '=': {parts[i]}");
        }
        program.Rows.Add(new StateRow(Unescape(parts[i].Substring(0, eq)), ReadNodeOrEmpty(parts[i].Substring(eq + 1))));
      }
      return program;
    }

    public static bool TryRead(string text, out BlockProgram program) {
      try {
        program = Read(text);
        return true;
      } catch (FormatException) {
        program = null;
        return false;
      }
    }

    /// <summary>A deep copy (latches included).</summary>
    public static BlockProgram Copy(BlockProgram program) => Read(Write(program));

    /// <summary>A deep copy of one block (latches included).</summary>
    public static Node CopyNode(Node node) {
      if (node == null) {
        return null;
      }
      var sb = new StringBuilder();
      WriteNode(sb, node);
      return ReadNodeOrEmpty(sb.ToString());
    }

    /// <summary>The comparisons' letters, in <see cref="Direction"/>'s order.</summary>
    private const string DirectionTags = "BALGERNO";

    internal static void WriteNode(StringBuilder sb, Node node) {
      switch (node) {
        case null:
          return;
        case Group group:
          sb.Append(group.Kind switch {
            GroupKind.All => 'A', GroupKind.Any => 'Y', GroupKind.AtLeast => 'L', GroupKind.AtMost => 'U', _ => 'N'
          }).Append('(');
          // The counted kinds carry their number first: "L(2,…)".
          var counted = group.Kind is GroupKind.AtLeast or GroupKind.AtMost;
          if (counted) {
            sb.Append(group.Count.ToString(CultureInfo.InvariantCulture));
          }
          for (var i = 0; i < group.Children.Count; i++) {
            if (i > 0 || counted) {
              sb.Append(',');
            }
            WriteNode(sb, group.Children[i]);
          }
          sb.Append(')');
          return;
        case MeasureCondition m:
          sb.Append("M[").Append(m.Measure).Append(';').Append(Escape(m.Good)).Append(';')
              .Append(DirectionTags[(int) m.Direction]).Append(';').Append(Num(m.Threshold)).Append(';')
              // The ranges keep their second number where the others keep the restart value.
              .Append(MeasureCondition.Ranged(m.Direction) ? Num(m.Upper)
                  : m.Restart.HasValue ? Num(m.Restart.Value) : "").Append(';').Append(m.Latched ? '1' : '0');
          var global = m.Measure == Measure.GlobalVariable && m.Combine != Combine.Total;
          if (!m.District.IsOwn || m.Days != 1 || global) {
            // Only when set: older texts stay as they were.
            sb.Append(';').Append(Scope(m.District)).Append(';').Append(m.Days.ToString(CultureInfo.InvariantCulture));
          }
          if (global) {
            sb.Append(';').Append(m.Combine);
          }
          sb.Append(']');
          return;
        case InputsCondition:
          sb.Append("I[]");
          return;
        case SeasonCondition s:
          sb.Append("S[").Append((int) s.Seasons).Append(']');
          return;
        case HoursCondition h:
          sb.Append("H[").Append(Num(h.From)).Append(';').Append(Num(h.To)).Append(']');
          return;
        case WorkingHoursCondition w:
          sb.Append("K[").Append(w.Working ? '1' : '0').Append(']');
          return;
        case ConstantCondition c:
          sb.Append("C[").Append(c.Value ? '1' : '0').Append(']');
          return;
        case WireCondition x:
          sb.Append("X[").Append(x.NotWired ? '2' : x.On ? '1' : '0').Append(']');
          return;
        case SignalCondition g:
          sb.Append("G[").Append(Escape(g.Id)).Append(';').Append(Escape(g.Name)).Append(';').Append(g.On ? '1' : '0')
              .Append(']');
          return;
        case BuildingStateCondition b:
          sb.Append("B[").Append(b.State).Append(']');
          return;
        case SettingCondition t:
          sb.Append("T[").Append(Escape(t.Setting)).Append(';').Append(Escape(t.State));
          if (t.IsRange) {
            sb.Append(';').Append(Num(t.From.Value)).Append(';').Append(Num(t.To.Value));
          }
          sb.Append(']');
          return;
        default:
          throw new ArgumentException($"Unknown block {node.GetType().Name}");
      }
    }

    internal static Node ReadNodeOrEmpty(string text) {
      if (text.Length == 0) {
        return null;
      }
      var pos = 0;
      var node = ReadNode(text, ref pos);
      if (pos != text.Length) {
        throw new FormatException($"Unexpected text after a block at {pos}: {text}");
      }
      return node;
    }

    private static Node ReadNode(string text, ref int pos) {
      if (pos + 1 >= text.Length) {
        throw new FormatException($"Block cut short: {text}");
      }
      var tag = text[pos];
      var open = text[pos + 1];
      pos += 2;
      if (open == '(') {
        var kind = tag switch {
          'A' => GroupKind.All,
          'Y' => GroupKind.Any,
          'N' => GroupKind.None,
          'L' => GroupKind.AtLeast,
          'U' => GroupKind.AtMost,
          _ => throw new FormatException($"Unknown group {tag}"),
        };
        var group = new Group(kind);
        if (kind is GroupKind.AtLeast or GroupKind.AtMost) {
          var from = pos;
          while (pos < text.Length && char.IsDigit(text[pos])) {
            pos++;
          }
          if (!int.TryParse(text.Substring(from, pos - from), NumberStyles.None, CultureInfo.InvariantCulture, out var count)) {
            throw new FormatException($"Group without its number: {text}");
          }
          group.Count = count;
          if (pos < text.Length && text[pos] == ',') {
            pos++;
          }
        }
        if (pos < text.Length && text[pos] == ')') {
          pos++;
          return group;
        }
        while (true) {
          group.Children.Add(ReadNode(text, ref pos));
          if (pos >= text.Length) {
            throw new FormatException($"Group not closed: {text}");
          }
          var c = text[pos++];
          if (c == ')') {
            return group;
          }
          if (c != ',') {
            throw new FormatException($"Expected ',' or ')' at {pos - 1}: {text}");
          }
        }
      }
      if (open != '[') {
        throw new FormatException($"Expected '(' or '[' at {pos - 1}: {text}");
      }
      var end = text.IndexOf(']', pos);
      if (end < 0) {
        throw new FormatException($"Block not closed: {text}");
      }
      var args = text.Substring(pos, end - pos).Split(';');
      pos = end + 1;
      switch (tag) {
        case 'M': {
          if (args.Length != 8 && args.Length != 9) {
            Expect(args, 6, tag);
          }
          if (!Enum.TryParse<Measure>(args[0], out var measure) || !Enum.IsDefined(typeof(Measure), measure)) {
            throw new FormatException($"Unknown measure {args[0]}");
          }
          var tag2 = args[2].Length == 1 ? DirectionTags.IndexOf(args[2][0]) : -1;
          if (tag2 < 0) {
            throw new FormatException($"Unknown comparison {args[2]}");
          }
          var direction = (Direction) tag2;
          var second = args[4].Length == 0 ? (float?) null : ParseNum(args[4]);
          var m = new MeasureCondition(measure, Unescape(args[1]), direction, ParseNum(args[3]),
              MeasureCondition.Ordered(direction) ? second : null) { Latched = args[5] != "0" };
          if (MeasureCondition.Ranged(direction)) {
            m.Upper = second ?? m.Threshold;
          }
          if (args.Length == 9) {
            if (!Enum.TryParse<Combine>(args[8], out var combine) || !Enum.IsDefined(typeof(Combine), combine)) {
              throw new FormatException($"Unknown combine {args[8]}");
            }
            m.Combine = combine;
          }
          if (args.Length >= 8) {
            m.District = ReadScope(args[6]);
            if (!int.TryParse(args[7], NumberStyles.None, CultureInfo.InvariantCulture, out var days)
                || days < 1 || days > DistrictMeasures.MaxDays) {
              throw new FormatException($"Bad days {args[7]}");
            }
            m.Days = days;
          }
          return m;
        }
        case 'I':
          return new InputsCondition();
        case 'S':
          Expect(args, 1, tag);
          return new SeasonCondition((Season) int.Parse(args[0], CultureInfo.InvariantCulture));
        case 'H':
          Expect(args, 2, tag);
          return new HoursCondition(ParseNum(args[0]), ParseNum(args[1]));
        case 'K':
          Expect(args, 1, tag);
          return new WorkingHoursCondition(args[0] == "1");
        case 'C':
          Expect(args, 1, tag);
          return new ConstantCondition(args[0] == "1");
        case 'X':
          Expect(args, 1, tag);
          return new WireCondition(args[0] == "1", args[0] == "2");
        case 'G':
          Expect(args, 3, tag);
          return new SignalCondition { Id = Unescape(args[0]), Name = Unescape(args[1]), On = args[2] == "1" };
        case 'B':
          Expect(args, 1, tag);
          if (!Enum.TryParse<BuildingState>(args[0], out var state)) {
            throw new FormatException($"Unknown building state {args[0]}");
          }
          return new BuildingStateCondition(state);
        case 'T':
          if (args.Length == 4) {
            return SettingCondition.Range(Unescape(args[0]), ParseNum(args[2]), ParseNum(args[3]));
          }
          Expect(args, 2, tag);
          return new SettingCondition(Unescape(args[0]), Unescape(args[1]));
        default:
          throw new FormatException($"Unknown block {tag}");
      }
    }

    private static void Expect(string[] args, int count, char tag) {
      if (args.Length != count) {
        throw new FormatException($"Block {tag} needs {count} values, has {args.Length}");
      }
    }

    private static string Num(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static float ParseNum(string text) {
      if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) {
        throw new FormatException($"Not a number: {text}");
      }
      return value;
    }

    /// <summary>"" (the building's own district), "all", or "d:" id ":" name, both escaped.</summary>
    private static string Scope(DistrictScope scope) =>
        scope.IsAll ? "all" : scope.IsNamed ? "d:" + Escape(scope.Id) + ":" + Escape(scope.Name) : "";

    private static DistrictScope ReadScope(string text) {
      if (text.Length == 0) {
        return DistrictScope.Own;
      }
      if (text == "all") {
        return DistrictScope.All;
      }
      var parts = text.Split(':');
      if (parts.Length != 3 || parts[0] != "d" || parts[1].Length + parts[2].Length == 0) {
        throw new FormatException($"Bad district {text}");
      }
      return DistrictScope.Named(Unescape(parts[1]), Unescape(parts[2]));
    }

    private static string Escape(string text) => Uri.EscapeDataString(text ?? "");

    private static string Unescape(string text) => Uri.UnescapeDataString(text);
  }
}
