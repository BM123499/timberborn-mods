using BeaverLogic.Core.Blocks;
using Xunit;

namespace BeaverLogic.Tests {
  public class EvaluatorTests {

    private static MeasureCondition DistrictPlanksBelow(float threshold, float? restart = null) =>
        new(Measure.DistrictStock, "Plank", Direction.Below, threshold, restart);

    [Fact]
    public void EmptyProgramWorks() {
      var result = Evaluator.Evaluate(BlockProgram.WorksWhen(null), new FakeReadings());
      Assert.True(result.Works);
      Assert.Null(result.Reason);
    }

    [Theory]
    [InlineData(GroupKind.All)]
    [InlineData(GroupKind.Any)]
    [InlineData(GroupKind.None)]
    public void EmptyGroupsAreSkipped(GroupKind kind) {
      // Alone: nothing filled in, like no program (it works) and no light.
      var empty = new Group(kind, new Group(GroupKind.Any));
      var alone = Evaluator.Evaluate(BlockProgram.WorksWhen(empty), new FakeReadings());
      Assert.True(alone.Works);
      Assert.False(alone.Values.ContainsKey(empty));
      // Inside a container: left out of the count.
      var planks = DistrictPlanksBelow(300);
      var readings = new FakeReadings().Set(Measure.DistrictStock, "Plank", 100);
      foreach (var outer in new[] { GroupKind.All, GroupKind.Any }) {
        var program = BlockProgram.WorksWhen(new Group(outer, planks, new Group(kind)));
        Assert.True(Evaluator.Evaluate(program, readings).Works);
      }
      var none = BlockProgram.WorksWhen(new Group(GroupKind.None, planks, new Group(kind)));
      Assert.False(Evaluator.Evaluate(none, readings).Works);
    }

    [Fact]
    public void NestedGroupsFromTheCanvas() {
      // ALL( inputs, NONE(badtide, drought), ANY( planks below 300 again under 200, ALL( wire on, NONE(logs below 100) ) ) )
      var planks = DistrictPlanksBelow(300, 200);
      var wire = new WireCondition(true);
      var lowLogs = new MeasureCondition(Measure.DistrictStock, "Log", Direction.Below, 100);
      var any = new Group(GroupKind.Any, planks, new Group(GroupKind.All, wire, new Group(GroupKind.None, lowLogs)));
      var program = BlockProgram.WorksWhen(new Group(GroupKind.All,
          new InputsCondition(),
          new Group(GroupKind.None, new SeasonCondition(Season.Badtide), new SeasonCondition(Season.Drought)),
          any));
      var readings = new FakeReadings().Set(Measure.DistrictStock, "Plank", 412).Set(Measure.DistrictStock, "Log", 840);

      var off = Evaluator.Evaluate(program, readings);
      Assert.False(off.Works);
      Assert.Same(any, off.Reason);
      Assert.Equal(412f, off.Readings[planks]);

      readings.Wire = WireState.On;
      Assert.True(Evaluator.Evaluate(program, readings).Works);

      readings.Set(Measure.DistrictStock, "Log", 50);
      var lowOnLogs = Evaluator.Evaluate(program, readings);
      Assert.False(lowOnLogs.Works);
      Assert.Same(any, lowOnLogs.Reason);

      readings.Season = Season.Badtide;
      var badtide = Evaluator.Evaluate(program, readings);
      Assert.False(badtide.Works);
      Assert.IsType<SeasonCondition>(badtide.Reason);
    }

    [Fact]
    public void LatchStopsAtThresholdAndRestartsUnderRestart() {
      var planks = DistrictPlanksBelow(300, 200);
      var program = BlockProgram.WorksWhen(planks);
      var readings = new FakeReadings();
      bool At(float v) => Evaluator.Evaluate(program, readings.Set(Measure.DistrictStock, "Plank", v)).Works;

      Assert.True(At(100));
      Assert.True(At(299));
      Assert.False(At(300));
      Assert.False(At(250));
      Assert.False(At(201));
      Assert.True(At(200));
      Assert.True(At(299));
      Assert.False(At(310));
    }

    [Fact]
    public void AboveLatch() {
      var program = BlockProgram.WorksWhen(new MeasureCondition(Measure.WaterDepth, "", Direction.Above, 1, 1.5f));
      var readings = new FakeReadings();
      bool At(float v) => Evaluator.Evaluate(program, readings.Set(Measure.WaterDepth, "", v)).Works;

      Assert.True(At(2));
      Assert.True(At(1.1f));
      Assert.False(At(1));
      Assert.False(At(1.4f));
      Assert.True(At(1.5f));
    }

    [Fact]
    public void UnreadableMeasureIsFalseAndKeepsItsLatch() {
      var planks = DistrictPlanksBelow(300, 200);
      planks.Latched = false;
      var result = Evaluator.Evaluate(BlockProgram.WorksWhen(planks), new FakeReadings());
      Assert.False(result.Works);
      Assert.Null(result.Readings[planks]);
      Assert.False(planks.Latched);
    }

    [Fact]
    public void HoursWrapPastMidnight() {
      var night = BlockProgram.WorksWhen(new HoursCondition(20, 6));
      Assert.True(Evaluator.Evaluate(night, new FakeReadings { HoursToday = 23 }).Works);
      Assert.True(Evaluator.Evaluate(night, new FakeReadings { HoursToday = 3 }).Works);
      Assert.False(Evaluator.Evaluate(night, new FakeReadings { HoursToday = 12 }).Works);
    }

    [Fact]
    public void WorkingHours() {
      var working = BlockProgram.WorksWhen(new WorkingHoursCondition(true));
      Assert.True(Evaluator.Evaluate(working, new FakeReadings { HoursToday = 10, WorkEndHours = 16 }).Works);
      Assert.False(Evaluator.Evaluate(working, new FakeReadings { HoursToday = 17, WorkEndHours = 16 }).Works);
    }

    [Fact]
    public void WireNotConnectedMatchesOnlyDisconnected() {
      var none = BlockProgram.WorksWhen(new WireCondition(false, notWired: true));
      Assert.True(Evaluator.Evaluate(none, new FakeReadings { Wire = WireState.Disconnected }).Works);
      Assert.False(Evaluator.Evaluate(none, new FakeReadings { Wire = WireState.Off }).Works);
      Assert.False(Evaluator.Evaluate(none, new FakeReadings { Wire = WireState.On }).Works);
    }

    [Fact]
    public void WireOffIsNotDisconnected() {
      var off = BlockProgram.WorksWhen(new WireCondition(false));
      Assert.False(Evaluator.Evaluate(off, new FakeReadings { Wire = WireState.Disconnected }).Works);
      Assert.True(Evaluator.Evaluate(off, new FakeReadings { Wire = WireState.Off }).Works);
    }

    [Fact]
    public void InputsUnknownIsFalse() {
      var inputs = BlockProgram.WorksWhen(new InputsCondition());
      Assert.False(Evaluator.Evaluate(inputs, new FakeReadings { InputsAvailable = null }).Works);
    }

    [Fact]
    public void StatesFirstMatchWinsElseOtherwise() {
      var drought = new SeasonCondition(Season.Drought);
      var program = BlockProgram.States("0.5",
          new StateRow("0", new Group(GroupKind.Any, drought, new MeasureCondition(Measure.WaterDepth, "", Direction.Below, 0.5f))),
          new StateRow("1.5", new SeasonCondition(Season.Temperate | Season.Drought)),
          new StateRow("2.5", null));

      var dry = Evaluator.Evaluate(program, new FakeReadings { Season = Season.Drought }.Set(Measure.WaterDepth, "", 1));
      Assert.Equal("0", dry.State);
      Assert.Equal(0, dry.Row);
      Assert.Same(drought, dry.Reason);

      var temperate = Evaluator.Evaluate(program, new FakeReadings { Season = Season.Temperate }.Set(Measure.WaterDepth, "", 1));
      Assert.Equal("1.5", temperate.State);
      Assert.Equal(1, temperate.Row);

      var badtide = Evaluator.Evaluate(program, new FakeReadings { Season = Season.Badtide }.Set(Measure.WaterDepth, "", 1));
      Assert.Equal("0.5", badtide.State);
      Assert.Equal(-1, badtide.Row);
    }
  }
}
