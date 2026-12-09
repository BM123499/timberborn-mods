using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Debug = UnityEngine.Debug;

namespace TimberProfiler {
  internal static class Probes {
    internal sealed class Slot {
      public MethodBase Method;
      public string Source;
      public long Ticks;
      public long SelfTicks;
      public long Calls;
    }

    private static readonly Dictionary<MethodBase, Slot> ByMethod = new Dictionary<MethodBase, Slot>();
    internal static readonly List<Slot> Slots = new List<Slot>();
    private const string HarmonyId = "TimberProfiler.Probes";
    [ThreadStatic] private static State _current;
    private sealed class State {
      internal State Parent;
      internal long Started;
      internal long ChildTicks;
    }
    internal static int Failures { get; private set; }
    internal static bool Active { get; private set; }

    internal static void Install(ISingletonRepository singletons, SourceMap sources) {
      Uninstall();
      ByMethod.Clear();
      Slots.Clear();
      Failures = 0;
      var targets = new HashSet<MethodBase>();
      void Add<T>(string name) {
        foreach (var singleton in singletons.GetSingletons<T>()) {
          var type = singleton.GetType();
          if (type.Assembly == typeof(Probes).Assembly) continue;
          try {
            var map = type.GetInterfaceMap(typeof(T));
            for (var i = 0; i < map.InterfaceMethods.Length; i++) {
              if (map.InterfaceMethods[i].Name == name) targets.Add(map.TargetMethods[i]);
            }
          } catch (ArgumentException) { }
        }
      }
      Add<ITickableSingleton>("Tick");
      Add<IParallelTickableSingleton>("StartParallelTick");
      Add<IUpdatableSingleton>("UpdateSingleton");
      Add<ILateUpdatableSingleton>("LateUpdateSingleton");
      var service = AccessTools.TypeByName("Timberborn.TickSystem.TickableSingletonService");
      var wait = service == null ? null : AccessTools.Method(service, "FinishParallelTick");
      if (wait != null) targets.Add(wait);
      foreach (var method in Harmony.GetAllPatchedMethods()) {
        targets.Add(method);
        var patchInfo = Harmony.GetPatchInfo(method);
        foreach (var patch in patchInfo.Prefixes.Concat(patchInfo.Postfixes).Concat(patchInfo.Finalizers)) {
          if (patch.PatchMethod != null) targets.Add(patch.PatchMethod);
        }
      }
      var harmony = new Harmony(HarmonyId);
      var prefix = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Prefix))) { priority = Priority.First };
      var finalizer = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Finalizer))) { priority = Priority.Last };
      foreach (var method in targets) {
        if (method == null || method.IsAbstract || method.ContainsGenericParameters || method.DeclaringType == null
            || method.DeclaringType.Assembly == typeof(Probes).Assembly) continue;
        var slot = new Slot { Method = method, Source = sources.Of(method.DeclaringType.Assembly) };
        ByMethod[method] = slot;
        try {
          harmony.Patch(method, prefix: prefix, finalizer: finalizer);
          Slots.Add(slot);
        } catch (Exception e) {
          ByMethod.Remove(method);
          Failures++;
          Debug.LogWarning("[TimberProfiler] Cannot time " + method + ": " + e.Message);
        }
      }
      Active = true;
    }

    private static void Prefix(out object __state) {
      var state = new State { Parent = _current, Started = Stopwatch.GetTimestamp() };
      _current = state;
      __state = state;
    }

    private static Exception Finalizer(Exception __exception, object __state, MethodBase __originalMethod) {
      if (__state is State state && ByMethod.TryGetValue(__originalMethod, out var slot)) {
        var elapsed = Stopwatch.GetTimestamp() - state.Started;
        _current = state.Parent;
        if (state.Parent != null) state.Parent.ChildTicks += elapsed;
        Interlocked.Add(ref slot.Ticks, elapsed);
        Interlocked.Add(ref slot.SelfTicks, Math.Max(0, elapsed - state.ChildTicks));
        Interlocked.Increment(ref slot.Calls);
      }
      return __exception;
    }

    internal static void Uninstall() {
      if (!Active) return;
      Active = false;
      new Harmony(HarmonyId).UnpatchAll(HarmonyId);
    }
  }
}

