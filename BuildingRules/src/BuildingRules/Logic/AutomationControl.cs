using System;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;

namespace BuildingRules.Logic {

  /// <summary>Exclusive ownership of an existing transmitter, retaining the game's wiring and notifications.</summary>
  internal static class AutomationControl {
    [ThreadStatic] private static Automator _writer;

    public static bool Owns(Automator automator) => automator
        && automator.GetComponent<LogicBuilding>() is { } logic && logic.UsesModOutput;
    public static bool CanWrite(Automator automator) => !Owns(automator) || _writer == automator
        || automator.GetComponent<LogicBuilding>().LeverByHand;

    public static void Write(Automator automator, bool on) {
      var previous = _writer;
      _writer = automator;
      try {
        if (automator.GetComponent<Lever>() is { } lever && lever) lever.SwitchState(on);
        automator.SetState(on);
      } finally {
        _writer = previous;
      }
    }

    public static void RestoreNative(Automator automator) {
      if (automator.GetComponent<ISequentialTransmitter>() is { } sequential) sequential.Reset();
      if (automator.GetComponent<ISamplingTransmitter>() is { } sampling) sampling.Sample();
      if (automator.GetComponent<ICombinationalTransmitter>() is { } combinational) combinational.Evaluate();
      if (automator.GetComponent<Lever>() is { } lever && lever) automator.SetState(lever.IsOn);
    }
  }

}
