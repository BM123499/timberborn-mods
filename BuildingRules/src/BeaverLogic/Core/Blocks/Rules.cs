using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace BeaverLogic.Core.Blocks {

  /// <summary>The ids of the settings a rule can set, and the states of "works".</summary>
  public static class Settings {
    public const string Works = "works";
    public const string Recipe = "recipe";
    public const string Gate = "gate";
    public const string Floodgate = "floodgate";
    public const string Workers = "workers";
    /// <summary>Who works there: beavers or bots.</summary>
    public const string WorkerType = "workertype";
    public const string Priority = "priority";
    public const string Haulers = "haulers";
    /// <summary>A storage's mode (accept / empty / obtain / supply); "emptying" from when it was only that.</summary>
    public const string Emptying = "emptying";
    public const string Clutch = "clutch";
    public const string FillValve = "fillvalve";
    public const string Valve = "valve";
    /// <summary>A pump's fluid (both / water / badwater), flow rate and pipe depth limit.</summary>
    public const string PumpFluid = "pumpfluid";
    public const string PumpFlow = "pumpflow";
    public const string PumpDepth = "pumpdepth";
    public const string Lever = "lever";
    /// <summary>The colour of a building's light (a lever, an indicator, a lantern…): a hex colour, or "default".</summary>
    public const string Color = "color";
    public const string Planting = "planting";
    public const string Gathering = "gathering";
    /// <summary>A farmhouse: planting first or harvesting first.</summary>
    public const string FarmWork = "farmwork";
    /// <summary>A district centre's default worker type (beavers or bots) for the workplaces built in it.</summary>
    public const string DistrictWorkerType = "districtworkertype";
    /// <summary>A water source regulator: open or closed.</summary>
    public const string Regulator = "regulator";
    /// <summary>A water source's strength (dev mode only, as in the game).</summary>
    public const string WaterStrength = "waterstrength";
    /// <summary>A stream gauge's greatest depth: keep it, or reset it.</summary>
    public const string ResetDepth = "resetdepth";
    /// <summary>A warning on the building: none, an icon, or an icon and an alert.</summary>
    public const string Notice = "notice";
    /// <summary>A powered workshop's power use, 0..100 % (it works at most that fast); ours alone, like the warning.</summary>
    public const string PowerUse = "poweruse";
    /// <summary>A district's import of a good (off / auto / forced): "import/Water", one setting per good.</summary>
    public const string Import = "import";
    /// <summary>A district's export of a good: the fill rate over which it exports, or none; "export/Water".</summary>
    public const string Export = "export";
    /// <summary>The good a single-good storage accepts (a tank, a pile, a warehouse).</summary>
    public const string StoredGood = "storedgood";
    /// <summary>A firework launcher's firework, how it fires (once per signal / continuously) and its aim.</summary>
    public const string Firework = "firework";
    public const string FireworkMode = "fireworkmode";
    public const string FireworkHeading = "fireworkheading";
    public const string FireworkPitch = "fireworkpitch";
    public const string FireworkDistance = "fireworkdistance";
    /// <summary>Dynamite or an unstable core: wait, or detonate.</summary>
    public const string Detonate = "detonate";
    /// <summary>An unstable core's explosion radius.</summary>
    public const string CoreRadius = "coreradius";
    /// <summary>A variable of this building, "var/Name"; its state is a <see cref="ValueExpr"/> (or "keep").</summary>
    public const string Local = "var";
    /// <summary>A global variable, "global/Name": each building that sets it keeps its own value.</summary>
    public const string Global = "global";

    public static bool IsVariable(string setting) => HasBase(setting, Local) || HasBase(setting, Global);

    public static bool IsGlobal(string setting) => HasBase(setting, Global);

    /// <summary>
    /// Base(setting) == @base (which has no separator), without making the substring: it runs every evaluation.
    /// </summary>
    private static bool HasBase(string setting, string @base) =>
        setting != null && setting.Length >= @base.Length
        && (setting.Length == @base.Length || setting[@base.Length] == GoodSeparator)
        && string.CompareOrdinal(setting, 0, @base, 0, @base.Length) == 0;

    public static string VariableOf(string name, bool global) => ForGood(global ? Global : Local, name);

    public const string Work = "work";
    public const string Pause = "pause";

    /// <summary>The order settings are listed in.</summary>
    public static readonly string[] Order = {
        Works, Recipe, PowerUse, Gate, Floodgate, FillValve, Valve, Regulator, WaterStrength, ResetDepth, PumpFluid, PumpFlow, PumpDepth, Clutch, Lever, Color, FarmWork, Planting, Gathering, StoredGood, Firework, FireworkMode,
        FireworkHeading, FireworkPitch, FireworkDistance, Detonate, CoreRadius, Import, Export, DistrictWorkerType, WorkerType, Workers, Priority,
        Haulers, Emptying, Local, Global, Notice,
    };

    /// <summary>Between a setting and its good: "import/Water".</summary>
    public const char GoodSeparator = '/';

    public static string ForGood(string setting, string good) => setting + GoodSeparator + good;

    /// <summary>The setting without its good: "import" for "import/Water".</summary>
    public static string Base(string setting) {
      var index = setting.IndexOf(GoodSeparator);
      return index < 0 ? setting : setting.Substring(0, index);
    }

    /// <summary>The good of a setting that has one ("Water" for "import/Water"), else null.</summary>
    public static string GoodOf(string setting) {
      var index = setting.IndexOf(GoodSeparator);
      return index < 0 ? null : setting.Substring(index + 1);
    }

    public static int Rank(string setting) {
      var index = Array.IndexOf(Order, Base(setting));
      return index < 0 ? Order.Length : index;
    }

    /// <summary>In <see cref="Order"/>; the settings of one kind by their good.</summary>
    public static int Compare(string a, string b) {
      var rank = Rank(a).CompareTo(Rank(b));
      return rank != 0 ? rank : string.CompareOrdinal(a, b);
    }
  }

  /// <summary>"Recipe: Grilled potatoes": a setting and the state to put it in.</summary>
  public sealed class RuleAction {
    public string Setting;
    public string State;

    public RuleAction(string setting, string state) {
      Setting = setting;
      State = state ?? "";
    }
  }

  /// <summary>
  /// "When &lt;condition&gt; → actions", with rules inside it. An empty condition never matches. The rules inside
  /// count only while this one is true, and win over its own actions (the more precise rule wins).
  /// </summary>
  public sealed class Rule {
    public Node Condition;
    public bool Enabled = true;
    /// <summary>The name the player gave it (empty: it is shown by its number).</summary>
    public string Name = "";
    public readonly List<RuleAction> Actions = new();
    public readonly List<Rule> Children = new();

    public Rule(Node condition, params RuleAction[] actions) {
      Condition = condition;
      Actions.AddRange(actions);
    }

    public RuleAction Find(string setting) {
      foreach (var action in Actions) {
        if (action.Setting == setting) return action;
      }
      return null;
    }

    /// <summary>Adds the action, or changes the state of this rule's action for the same setting.</summary>
    public void Put(RuleAction action) {
      var existing = Find(action.Setting);
      if (existing != null) {
        existing.State = action.State;
      } else {
        Actions.Add(action);
        Actions.Sort((a, b) => Settings.Compare(a.Setting, b.Setting));
      }
    }
  }

  /// <summary>A rule in <see cref="RuleSet.Walk"/>'s order: its index there, its number ("2.1"), its depth.</summary>
  public readonly struct RuleEntry {
    public readonly Rule Rule;
    public readonly int Index;
    public readonly int Parent;
    public readonly int Depth;
    public readonly string Number;

    public RuleEntry(Rule rule, int index, int parent, int depth, string number) {
      Rule = rule;
      Index = index;
      Parent = parent;
      Depth = depth;
      Number = number;
    }
  }

  /// <summary>
  /// A building's logic: rules checked from the top, rules inside rules, and a default per setting. For each
  /// setting the rules name, the first true rule that names it sets it, where a true rule's inner rules come
  /// before its own actions and the inner rules of a false rule don't count; when no rule sets it, its default
  /// ("otherwise") does. Every setting always has a value, so nothing depends on what an earlier evaluation did.
  /// </summary>
  public sealed class RuleSet {
    public readonly List<Rule> Rules = new();
    /// <summary>One default per setting the rules name (<see cref="Tidy"/> keeps it so).</summary>
    public readonly List<RuleAction> Otherwise = new();

    /// <summary>The settings the rules set, in <see cref="Settings.Order"/>.</summary>
    public List<string> UsedSettings() => Walk().SelectMany(e => e.Rule.Actions).Select(a => a.Setting).Distinct()
        .OrderBy(Settings.Rank).ThenBy(x => x, StringComparer.Ordinal).ToList();

    public RuleAction Default(string setting) {
      foreach (var action in Otherwise) {
        if (action.Setting == setting) return action;
      }
      return null;
    }

    /// <summary>
    /// Gives every setting the rules name a default (<paramref name="current"/>: the state it has now) and drops
    /// the defaults of settings no rule names any more.
    /// </summary>
    public void Tidy(Func<string, string> current) {
      var used = UsedSettings();
      Otherwise.RemoveAll(a => !used.Contains(a.Setting));
      foreach (var setting in used) {
        if (Default(setting) == null) {
          Otherwise.Add(new RuleAction(setting, current(setting)));
        }
      }
      Otherwise.Sort((a, b) => Settings.Compare(a.Setting, b.Setting));
    }

    public IEnumerable<Node> AllNodes() => Walk().SelectMany(e => BlockProgram.Walk(e.Rule.Condition));

    /// <summary>Every rule, a rule before the rules inside it (the index of the lights and results).</summary>
    public List<RuleEntry> Walk() {
      var entries = new List<RuleEntry>();
      Add(entries, Rules, -1, 0, "");
      return entries;
    }

    private static void Add(List<RuleEntry> entries, List<Rule> rules, int parent, int depth, string prefix) {
      for (var i = 0; i < rules.Count; i++) {
        var index = entries.Count;
        var number = prefix + (i + 1);
        entries.Add(new RuleEntry(rules[i], index, parent, depth, number));
        Add(entries, rules[i].Children, index, depth + 1, number + ".");
      }
    }

    /// <summary>The list that holds <paramref name="rule"/> (the top rules or a rule's inner rules).</summary>
    public List<Rule> ListOf(Rule rule) =>
        Rules.Contains(rule) ? Rules : Walk().Select(e => e.Rule.Children).FirstOrDefault(c => c.Contains(rule));

    public bool IsEmpty => Rules.Count == 0;

    /// <summary>Rules equivalent to a first-version program for one setting (the first saves).</summary>
    public void AddProgram(string setting, BlockProgram program) {
      if (program.Mode == ProgramMode.WorksWhen) {
        if (program.Root == null) {
          return;
        }
        Rules.Add(new Rule(program.Root, new RuleAction(setting, Settings.Work)));
        Otherwise.Add(new RuleAction(setting, Settings.Pause));
        return;
      }
      foreach (var row in program.Rows) {
        Rules.Add(new Rule(row.Condition, new RuleAction(setting, row.State)));
      }
      Otherwise.Add(new RuleAction(setting, program.Otherwise));
    }
  }

  /// <summary>What a setting is now and why.</summary>
  public sealed class SettingResult {
    public string State;
    /// <summary>The rule that set it (its <see cref="RuleSet.Walk"/> index), -1 for its default.</summary>
    public int Rule = -1;
    /// <summary>That rule's number ("2.1"), null for the default.</summary>
    public string Number;
    /// <summary>The block that made that rule true (null for the default).</summary>
    public Node Reason;
  }

  /// <summary>One evaluation of a <see cref="RuleSet"/>: every block's light, every rule's, every setting's state.</summary>
  public sealed class RuleEvaluation : Evaluation {
    /// <summary>Each rule's own condition, in <see cref="RuleSet.Walk"/>'s order.</summary>
    public readonly List<bool> RuleValues = new();
    /// <summary>Whether each rule counts: its condition and every outer rule's are true.</summary>
    public readonly List<bool> Active = new();
    public readonly Dictionary<string, SettingResult> Results = new();

    // Kept between evaluations filled into this one, so that evaluating again allocates nothing.
    internal readonly Dictionary<string, int> Winners = new();
    private readonly Dictionary<string, SettingResult> _resultPool = new();

    internal SettingResult ResultFor(string setting) {
      if (!_resultPool.TryGetValue(setting, out var result)) {
        _resultPool[setting] = result = new SettingResult();
      }
      result.State = null;
      result.Rule = -1;
      result.Number = null;
      result.Reason = null;
      return result;
    }

    internal void Reset() {
      Values.Clear();
      Readings.Clear();
      Works = true;
      State = "";
      Row = -1;
      Reason = null;
      RuleValues.Clear();
      Active.Clear();
      Results.Clear();
      Winners.Clear();
    }
  }

  /// <summary>Stable rule order and settings for a committed program. Rebuild after editing the rules.</summary>
  public sealed class PreparedRules {
    public RuleSet Source { get; }
    public List<RuleEntry> Entries { get; }
    public List<string> Settings { get; }
    public List<string> Variables { get; }
    /// <summary>For each of <see cref="Variables"/>: its name, and whether it is a global one.</summary>
    public List<(string Setting, string Name, bool Global)> VariableNames { get; }

    public PreparedRules(RuleSet source) {
      Source = source;
      Entries = source.Walk();
      Settings = Entries.SelectMany(e => e.Rule.Actions).Select(a => a.Setting).Distinct()
          .OrderBy(SettingsRank).ThenBy(x => x, StringComparer.Ordinal).ToList();
      Variables = Entries.SelectMany(e => e.Rule.Actions).Concat(source.Otherwise)
          .Select(a => a.Setting).Where(SettingsIsVariable).Distinct().ToList();
      VariableNames = Variables.Select(v => (v, BeaverLogic.Core.Blocks.Settings.GoodOf(v),
          BeaverLogic.Core.Blocks.Settings.IsGlobal(v))).ToList();
    }

    private static int SettingsRank(string setting) => BeaverLogic.Core.Blocks.Settings.Rank(setting);
    private static bool SettingsIsVariable(string setting) => BeaverLogic.Core.Blocks.Settings.IsVariable(setting);
  }

  public static class RuleEvaluator {

    /// <summary>Evaluates every rule (no short-cut: every latch and light stays current) and picks each setting's state.</summary>
    public static RuleEvaluation Evaluate(RuleSet set, IReadings readings) => Evaluate(new PreparedRules(set), readings);

    /// <summary>
    /// Fills <paramref name="into"/> when given (emptied first, its objects reused: nothing allocated once it has
    /// seen the program's settings), else a new evaluation.
    /// </summary>
    public static RuleEvaluation Evaluate(PreparedRules prepared, IReadings readings, RuleEvaluation into = null) {
      var result = into ?? new RuleEvaluation();
      result.Reset();
      var entries = prepared.Entries;
      foreach (var entry in entries) {
        var value = entry.Rule.Condition != null && Evaluator.Eval(entry.Rule.Condition, readings, result);
        result.RuleValues.Add(value);
        result.Active.Add(entry.Rule.Enabled && value && (entry.Parent < 0 || result.Active[entry.Parent]));
      }
      var winners = result.Winners;
      var cursor = 0;
      PickAll(entries, result, -1, ref cursor, winners);
      foreach (var setting in prepared.Settings) {
        var picked = result.ResultFor(setting);
        picked.State = prepared.Source.Default(setting)?.State;
        if (winners.TryGetValue(setting, out var index)) {
          var rule = entries[index].Rule;
          picked.State = rule.Find(setting).State;
          picked.Rule = index;
          picked.Number = entries[index].Number;
          picked.Reason = Evaluator.Decider(rule.Condition, result);
        }
        if (picked.State != null) {
          result.Results[setting] = picked;
        }
      }
      return result;
    }

    /// <summary>
    /// Visits each rule once in decision order: children before their parent, earlier siblings before later ones.
    /// The first active action for each setting wins.
    /// </summary>
    private static void PickAll(List<RuleEntry> entries, RuleEvaluation result, int parent, ref int cursor,
                                Dictionary<string, int> winners) {
      while (cursor < entries.Count && entries[cursor].Parent == parent) {
        var entry = entries[cursor++];
        PickAll(entries, result, entry.Index, ref cursor, winners);
        if (result.Active[entry.Index]) {
          foreach (var action in entry.Rule.Actions) {
            winners.TryAdd(action.Setting, entry.Index);
          }
        }
      }
    }
  }

  /// <summary>
  /// A <see cref="RuleSet"/> as text, for the save and copy-settings (strings percent-encoded):
  /// <code>
  /// "v3" ("\n" "R" "&gt;"* "|" actions "|" node?)* ("\n" "O|" actions)?      actions := (setting "=" state ("," …)*)?
  /// </code>
  /// node is <see cref="ProgramText"/>'s block grammar (latches included); each "&gt;" puts a rule one level inside
  /// the rule above it.
  /// </summary>
  public static class RuleText {

    public const string Version = "v3";

    public static string Write(RuleSet set) {
      var sb = new StringBuilder(Version);
      foreach (var entry in set.Walk()) {
        sb.Append("\nR").Append('>', entry.Depth);
        if (!entry.Rule.Enabled) sb.Append('!');
        if (!string.IsNullOrEmpty(entry.Rule.Name)) sb.Append('=').Append(Uri.EscapeDataString(entry.Rule.Name));
        sb.Append('|');
        WriteActions(sb, entry.Rule.Actions);
        sb.Append('|');
        ProgramText.WriteNode(sb, entry.Rule.Condition);
      }
      if (set.Otherwise.Count > 0) {
        sb.Append("\nO|");
        WriteActions(sb, set.Otherwise);
      }
      return sb.ToString();
    }

    /// <summary>Reads <see cref="Write"/>'s text. A lone "v1|…" program (the first saves) needs its setting.</summary>
    public static RuleSet Read(string text, Func<BlockProgram, string> firstSaveSetting = null) {
      if (text == null) {
        throw new FormatException("No rules text");
      }
      var set = new RuleSet();
      if (text.StartsWith(ProgramText.Version + "|", StringComparison.Ordinal)) {
        var program = ProgramText.Read(text);
        var setting = firstSaveSetting?.Invoke(program);
        if (setting != null) {
          set.AddProgram(setting, program);
        }
        return set;
      }
      var lines = text.Split('\n');
      if (lines[0] != Version) {
        throw new FormatException($"Not {Version} rules: {text}");
      }
      // The open rules, outermost first: a rule at depth d goes inside open[d - 1].
      var open = new List<Rule>();
      for (var i = 1; i < lines.Length; i++) {
        var parts = lines[i].Split(new[] { '|' }, 3);
        // "R>>" then "!" when disabled, then "=name" (escaped) when it has a name.
        var head = parts[0];
        var name = "";
        var equals = head.IndexOf('=');
        if (equals >= 0) {
          name = Uri.UnescapeDataString(head.Substring(equals + 1));
          head = head.Substring(0, equals);
        }
        var disabled = head.EndsWith("!", StringComparison.Ordinal);
        var depth = head.Length - 1 - (disabled ? 1 : 0);
        if (depth >= 0 && head[0] == 'R' && head.Skip(1).Take(depth).All(c => c == '>') && parts.Length == 3) {
          if (depth > open.Count) {
            throw new FormatException($"Rule inside no rule: {lines[i]}");
          }
          var rule = new Rule(ProgramText.ReadNodeOrEmpty(parts[2]));
          rule.Enabled = !disabled;
          rule.Name = name;
          rule.Actions.AddRange(ReadActions(parts[1]));
          (depth == 0 ? set.Rules : open[depth - 1].Children).Add(rule);
          open.RemoveRange(depth, open.Count - depth);
          open.Add(rule);
        } else if (parts[0] == "O" && parts.Length == 2) {
          set.Otherwise.AddRange(ReadActions(parts[1]));
        } else {
          throw new FormatException($"Unknown rules line: {lines[i]}");
        }
      }
      return set;
    }

    public static bool TryRead(string text, out RuleSet set, Func<BlockProgram, string> firstSaveSetting = null) {
      try {
        set = Read(text, firstSaveSetting);
        return true;
      } catch (FormatException) {
        set = null;
        return false;
      }
    }

    /// <summary>A deep copy (latches included).</summary>
    public static RuleSet Copy(RuleSet set) => Read(Write(set));

    /// <summary>Starts a comment line in shared text (<see cref="Share"/>): skipped by <see cref="TryReadShared"/>.</summary>
    public const char Comment = '#';

    /// <summary>The rules to copy to the clipboard: comment lines (the building's name…), then <see cref="Write"/>'s text.</summary>
    public static string Share(RuleSet set, params string[] comments) {
      var sb = new StringBuilder();
      foreach (var comment in comments) {
        sb.Append(Comment).Append(' ').Append(comment.Replace('\r', ' ').Replace('\n', ' ')).Append('\n');
      }
      return sb.Append(Write(set)).ToString();
    }

    /// <summary>
    /// Reads rules pasted from the clipboard, forgiving what chats and editors do to text: Windows line ends, spaces
    /// around lines, blank lines and comment lines are dropped. False when it isn't rules.
    /// </summary>
    public static bool TryReadShared(string text, out RuleSet set) {
      set = null;
      if (string.IsNullOrWhiteSpace(text)) {
        return false;
      }
      var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
          .Select(l => l.Trim())
          .Where(l => l.Length > 0 && l[0] != Comment);
      var clean = string.Join("\n", lines);
      // A lone first-save program has no setting to put it in: not shared text.
      return clean.StartsWith(Version, StringComparison.Ordinal) && TryRead(clean, out set);
    }

    private static void WriteActions(StringBuilder sb, List<RuleAction> actions) {
      for (var i = 0; i < actions.Count; i++) {
        if (i > 0) {
          sb.Append(',');
        }
        sb.Append(Uri.EscapeDataString(actions[i].Setting)).Append('=').Append(Uri.EscapeDataString(actions[i].State));
      }
    }

    private static IEnumerable<RuleAction> ReadActions(string text) {
      if (text.Length == 0) {
        yield break;
      }
      foreach (var part in text.Split(',')) {
        var eq = part.IndexOf('=');
        if (eq < 0) {
          throw new FormatException($"Action without '=': {part}");
        }
        yield return new RuleAction(Uri.UnescapeDataString(part.Substring(0, eq)), Uri.UnescapeDataString(part.Substring(eq + 1)));
      }
    }
  }
}
