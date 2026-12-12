using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using BeaverLogic.Core.Blocks;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;
using Timberborn.BaseComponentSystem;
using Timberborn.Localization;

namespace BeaverLogic.Logic {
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

  internal sealed class SignalTarget : IStateTarget {
    private readonly Automator _automator;
    public SignalTarget(Automator automator, ILoc loc) {
      _automator = automator;
      Options = new[] { new StateOption("on", loc.T("BeaverLogic.State.LeverOn")),
          new StateOption("off", loc.T("BeaverLogic.State.LeverOff")) };
    }
    // Keep the saved lever identifier for all transmitter output actions.
    public string Setting => Settings.Lever;
    public string TitleLocKey => "BeaverLogic.Setting.lever";
    public IReadOnlyList<StateOption> Options { get; }
    public string Current => _automator.State == AutomatorState.On ? "on" : "off";
    public void Set(string state) => AutomationControl.Write(_automator, state == "on");
  }

  [HarmonyPatch]
  internal static class NativeTransmitterEvaluationPatch {
    private static IEnumerable<MethodBase> TargetMethods() {
      foreach (var name in new[] { "Sample", "EvaluateCombinational", "EvaluateNext", "CommitTick" })
        yield return AccessTools.Method(typeof(Automator), name);
    }
    private static bool Prefix(Automator __instance) => !AutomationControl.Owns(__instance);
  }

  [HarmonyPatch(typeof(Automator), nameof(Automator.SetState))]
  internal static class NativeTransmitterWritePatch {
    private static bool Prefix(Automator __instance) => AutomationControl.CanWrite(__instance);
  }

  /// <summary>Anything else switching an owned lever (the HTTP API, say) is ignored, unless it was taken by hand.</summary>
  [HarmonyPatch(typeof(Lever), nameof(Lever.SwitchState))]
  internal static class NativeLeverSwitchPatch {
    private static bool Prefix(Lever __instance) => AutomationControl.CanWrite(__instance.GetComponent<Automator>());
  }

  [HarmonyPatch]
  internal static class NativeLeverInteractionPatch {
    // The player's clicks (the building's panel and the pinned levers): they take the lever over, like any setting
    // changed by hand, until "Resume logic".
    private static IEnumerable<MethodBase> TargetMethods() {
      foreach (var name in new[] { "Press", "Release" })
        yield return AccessTools.Method(typeof(Lever), name);
    }
    private static bool Prefix(Lever __instance) {
      var automator = __instance.GetComponent<Automator>();
      return AutomationControl.CanWrite(automator) || automator.GetComponent<LogicBuilding>().TakeLeverByHand();
    }
  }
}
