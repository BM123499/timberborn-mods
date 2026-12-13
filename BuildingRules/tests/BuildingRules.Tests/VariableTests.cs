using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using Xunit;

namespace BuildingRules.Tests {
  public class VariableTests {

    private static MeasureCondition Local(string name) => new(Measure.Variable, name, Direction.Above, 0);

    private static MeasureCondition Global(string name, Combine combine) =>
        new(Measure.GlobalVariable, name, Direction.Above, 0) { Combine = combine };

    [Fact]
    public void ExpressionRoundTrip() {
      var exprs = new[] {
          ValueExpr.Of(2.5f),
          new ValueExpr(Operand.Of(Local("my count")), ValueOp.Add, Operand.Of(1)),
          new ValueExpr(Operand.Of(new MeasureCondition(Measure.DistrictStock, "Log", Direction.Below, 0)
              { District = DistrictScope.All }), ValueOp.Subtract, Operand.Of(100)),
          new ValueExpr(Operand.Of(Global("logs wanted", Combine.Highest)), ValueOp.Max, Operand.Of(Local("x"))),
          new ValueExpr(Operand.Of(-3), ValueOp.Divide, Operand.Of(0.25f)),
      };
      foreach (var expr in exprs) {
        var text = expr.ToString();
        Assert.True(ValueExpr.TryParse(text, out var read), text);
        Assert.Equal(text, read.ToString());
      }
      var global = (ValueExpr.TryParse(exprs[3].ToString(), out var g) ? g : null).A.Reading;
      Assert.Equal(Measure.GlobalVariable, global.Measure);
      Assert.Equal("logs wanted", global.Good);
      Assert.Equal(Combine.Highest, global.Combine);
    }

    [Fact]
    public void KeepAndBadTextAreNotExpressions() {
      Assert.False(ValueExpr.TryParse(ValueExpr.Keep, out _));
      Assert.False(ValueExpr.TryParse("", out _));
      Assert.False(ValueExpr.TryParse("1 +", out _));
      Assert.False(ValueExpr.TryParse("1 ^ 2", out _));
      Assert.False(ValueExpr.TryParse("M[Nope;;B;0;;1]", out _));
    }

    [Fact]
    public void Math() {
      var r = new FakeReadings().Set(Measure.DistrictStock, "Log", 250);
      r.Locals["x"] = 4;
      var stock = new MeasureCondition(Measure.DistrictStock, "Log", Direction.Below, 0);
      float? Eval(Operand a, ValueOp op, Operand b) => new ValueExpr(a, op, b).Evaluate(r);
      Assert.Equal(150f, Eval(Operand.Of(stock), ValueOp.Subtract, Operand.Of(100)));
      Assert.Equal(5f, Eval(Operand.Of(Local("x")), ValueOp.Add, Operand.Of(1)));
      Assert.Equal(1f, Eval(Operand.Of(Local("never set")), ValueOp.Add, Operand.Of(1)));
      Assert.Equal(2f, Eval(Operand.Of(Local("x")), ValueOp.Divide, Operand.Of(2)));
      Assert.Equal(4f, Eval(Operand.Of(Local("x")), ValueOp.Min, Operand.Of(9)));
      Assert.Equal(9f, Eval(Operand.Of(Local("x")), ValueOp.Max, Operand.Of(9)));
      Assert.Equal(12f, Eval(Operand.Of(Local("x")), ValueOp.Multiply, Operand.Of(3)));
      // ÷ 0 and a reading that can't be read: null (the variable keeps its value).
      Assert.Null(Eval(Operand.Of(Local("x")), ValueOp.Divide, Operand.Of(0)));
      Assert.Null(Eval(Operand.Of(new MeasureCondition(Measure.WaterDepth, "", Direction.Below, 0)), ValueOp.Add, Operand.Of(1)));
    }

    [Fact]
    public void CombineValues() {
      var values = new List<float> { 2, 8, 5 };
      Assert.Equal(15f, Combines.Of(Combine.Total, values));
      Assert.Equal(2f, Combines.Of(Combine.Lowest, values));
      Assert.Equal(8f, Combines.Of(Combine.Highest, values));
      Assert.Equal(5f, Combines.Of(Combine.Average, values));
      Assert.Equal(3f, Combines.Of(Combine.Count, values));
      var none = new List<float>();
      Assert.Equal(0f, Combines.Of(Combine.Total, none));
      Assert.Equal(0f, Combines.Of(Combine.Count, none));
      Assert.Null(Combines.Of(Combine.Highest, none));
      Assert.Null(Combines.Of(Combine.Average, none));
    }

    [Fact]
    public void VariableConditionsReadAndLatch() {
      var r = new FakeReadings();
      r.Globals["fire"] = new List<float> { 0, 1 };
      Assert.True(new MeasureCondition(Measure.GlobalVariable, "fire", Direction.Above, 0) { Combine = Combine.Highest }
          .Evaluate(r, out _));
      var count = new MeasureCondition(Measure.Variable, "n", Direction.Above, 10, 5);
      r.Locals["n"] = 11;
      Assert.True(count.Evaluate(r, out _));
      r.Locals["n"] = 7;
      Assert.False(count.Evaluate(r, out _));
      Assert.False(new MeasureCondition(Measure.GlobalVariable, "nobody", Direction.Below, 5) { Combine = Combine.Lowest }
          .Evaluate(r, out _));
    }

    [Fact]
    public void ConditionTextKeepsCombine() {
      var program = BlockProgram.WorksWhen(new Group(GroupKind.All, Global("logs wanted", Combine.Average),
          Global("total", Combine.Total), Local("n")));
      var text = ProgramText.Write(program);
      Assert.Equal(text, ProgramText.Write(ProgramText.Read(text)));
      var read = ProgramText.Read(text).AllNodes().OfType<MeasureCondition>().ToList();
      Assert.Equal(Combine.Average, read[0].Combine);
      Assert.Equal(Combine.Total, read[1].Combine);
      Assert.Equal(Measure.Variable, read[2].Measure);
    }

    [Fact]
    public void VariableActionsInRules() {
      var set = new RuleSet();
      var counter = Settings.VariableOf("fulls", false);
      var add = new ValueExpr(Operand.Of(Local("fulls")), ValueOp.Add, Operand.Of(1)).ToString();
      set.Rules.Add(new Rule(new BuildingStateCondition(BuildingState.OutputFull), new RuleAction(counter, add)));
      set.Tidy(s => Settings.IsVariable(s) ? ValueExpr.Keep : "");
      Assert.Equal(ValueExpr.Keep, set.Default(counter).State);
      var copy = RuleText.Read(RuleText.Write(set));
      Assert.Equal(add, copy.Rules[0].Actions[0].State);
      var r = new FakeReadings();
      r.States[BuildingState.OutputFull] = false;
      Assert.Equal(ValueExpr.Keep, RuleEvaluator.Evaluate(copy, r).Results[counter].State);
      r.States[BuildingState.OutputFull] = true;
      Assert.Equal(add, RuleEvaluator.Evaluate(copy, r).Results[counter].State);
      Assert.True(Settings.IsGlobal(Settings.VariableOf("x", true)));
      Assert.Equal("x", Settings.GoodOf(Settings.VariableOf("x", true)));
    }

    [Fact]
    public void NamesAreCleaned() {
      Assert.Equal("logs wanted", VariableNames.Clean("  logs wanted \n"));
      Assert.Equal(VariableNames.MaxLength, VariableNames.Clean(new string('a', 40)).Length);
      Assert.Equal("", VariableNames.Clean(" "));
    }
  }
}
