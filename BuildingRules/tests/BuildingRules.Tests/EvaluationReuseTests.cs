using System;
using System.Linq;
using BuildingRules.Core.Blocks;
using Xunit;

namespace BuildingRules.Tests {
  /// <summary>An evaluation filled again (as buildings do every round) says the same as a new one, and allocates nothing.</summary>
  public class EvaluationReuseTests {

    private static RuleSet Program() {
      var set = new RuleSet();
      var outer = new Rule(new Group(GroupKind.Any, new SeasonCondition(Season.Drought),
              new MeasureCondition(Measure.DistrictStock, "Log", Direction.Below, 20, 40)),
          new RuleAction(Settings.Works, Settings.Pause), new RuleAction(Settings.VariableOf("low", false), "1"));
      outer.Children.Add(new Rule(new Group(GroupKind.All, new HoursCondition(6, 18)),
          new RuleAction(Settings.Works, Settings.Work)));
      set.Rules.Add(outer);
      set.Rules.Add(new Rule(new Group(GroupKind.None, new InputsCondition()),
          new RuleAction(Settings.Recipe, "GrilledChestnut"), new RuleAction(Settings.VariableOf("all", true), "keep")));
      set.Otherwise.Add(new RuleAction(Settings.Works, Settings.Work));
      set.Otherwise.Add(new RuleAction(Settings.Recipe, "GrilledPotato"));
      set.Otherwise.Add(new RuleAction(Settings.VariableOf("low", false), "0"));
      set.Otherwise.Add(new RuleAction(Settings.VariableOf("all", true), "keep"));
      return set;
    }

    private static FakeReadings Readings(int i) => new FakeReadings {
      Season = i % 3 == 0 ? Season.Drought : Season.Temperate,
      HoursToday = i * 5 % 24,
      InputsAvailable = i % 2 == 0,
    }.Set(Measure.DistrictStock, "Log", i * 7 % 60);

    private static string Describe(RuleEvaluation e) =>
        string.Join(";", e.RuleValues) + "|" + string.Join(";", e.Active) + "|"
        + string.Join(";", e.Results.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}={p.Value.State}@{p.Value.Rule}/{p.Value.Number}/{p.Value.Reason?.GetType().Name}"))
        + "|" + string.Join(";", e.Readings.Values.Select(v => v?.ToString() ?? "-"));

    [Fact]
    public void AReusedEvaluationSaysTheSameAsANewOne() {
      // Two copies, so each keeps its own latches.
      var fresh = new PreparedRules(Program());
      var reused = new PreparedRules(Program());
      var into = new RuleEvaluation();
      for (var i = 0; i < 40; i++) {
        var readings = Readings(i);
        var expected = RuleEvaluator.Evaluate(fresh, readings);
        var actual = RuleEvaluator.Evaluate(reused, readings, into);
        Assert.Same(into, actual);
        Assert.Equal(Describe(expected), Describe(actual));
      }
    }

    [Fact]
    public void EvaluatingAgainAllocatesNothing() {
      var prepared = new PreparedRules(Program());
      var readings = Readings(3);
      var into = new RuleEvaluation();
      // The first rounds size the dictionaries and lists and make the settings' result objects.
      RuleEvaluator.Evaluate(prepared, readings, into);
      RuleEvaluator.Evaluate(prepared, Readings(4), into);
      RuleEvaluator.Evaluate(prepared, readings, into);
      var before = GC.GetAllocatedBytesForCurrentThread();
      for (var i = 0; i < 100; i++) {
        RuleEvaluator.Evaluate(prepared, readings, into);
      }
      Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Theory]
    [InlineData("var/level", true, false)]
    [InlineData("global/stress 1", true, true)]
    [InlineData("var", true, false)]
    [InlineData("global", true, true)]
    [InlineData("variable/x", false, false)]
    [InlineData("globals/x", false, false)]
    [InlineData("import/Water", false, false)]
    [InlineData("works", false, false)]
    public void VariableSettingsAreKnownWithoutTheirBase(string setting, bool variable, bool global) {
      Assert.Equal(variable, Settings.IsVariable(setting));
      Assert.Equal(global, Settings.IsGlobal(setting));
      // The same as the plain definition.
      Assert.Equal(Settings.Base(setting) is Settings.Local or Settings.Global, Settings.IsVariable(setting));
    }
  }
}
