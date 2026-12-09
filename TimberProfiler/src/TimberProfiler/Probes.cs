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
      public bool IsPatchCode;
      public List<MethodBase> PatchedMethods;
      public long Ticks;
      public long SelfTicks;
      public long MainSelfTicks;
      public long Calls;
      public bool TooHot;
    }

    private static readonly Dictionary<MethodBase, Slot> ByMethod = new Dictionary<MethodBase, Slot>();
    internal static readonly List<Slot> Slots = new List<Slot>();
    internal static readonly List<string> TooHot = new List<string>();
    private const string HarmonyId = "TimberProfiler.Probes";
    private static int _mainThreadId;
    [ThreadStatic] private static long[] _childTicks;
    [ThreadStatic] private static int _depth;
    private struct State {
      internal int Depth;
      internal long Started;
    }
    internal static int Failures { get; private set; }
    internal static bool Active { get; private set; }

    internal static void Install(ISingletonRepository singletons, SourceMap sources) {
      Uninstall();
      ByMethod.Clear();
      Slots.Clear();
      TooHot.Clear();
      Failures = 0;
      _mainThreadId = Thread.CurrentThread.ManagedThreadId;
      var targets = new HashSet<MethodBase>();
      var patchParents = new Dictionary<MethodBase, List<MethodBase>>();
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
          if (patch.PatchMethod == null) continue;
          targets.Add(patch.PatchMethod);
          if (!patchParents.TryGetValue(patch.PatchMethod, out var parents)) {
            parents = new List<MethodBase>();
            patchParents.Add(patch.PatchMethod, parents);
          }
          parents.Add(method);
        }
      }
      var harmony = new Harmony(HarmonyId);
      var prefix = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Prefix))) { priority = Priority.First };
      var finalizer = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Finalizer))) { priority = Priority.Last };
      foreach (var method in targets) {
        if (method == null || method.IsAbstract || method.ContainsGenericParameters || method.DeclaringType == null
            || method.DeclaringType.Assembly == typeof(Probes).Assembly) continue;
        if (method is MethodInfo info && info.GetMethodBody() == null) continue;
        patchParents.TryGetValue(method, out var patchedMethods);
        var slot = new Slot {
          Method = method,
          Source = sources.Of(method.DeclaringType.Assembly),
          IsPatchCode = patchedMethods != null,
          PatchedMethods = patchedMethods
        };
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

    private static void Prefix(out State __state) {
      if (_childTicks == null) _childTicks = new long[32];
      if (_depth == _childTicks.Length) Array.Resize(ref _childTicks, _childTicks.Length * 2);
      var depth = _depth++;
      _childTicks[depth] = 0;
      __state = new State { Depth = depth, Started = Stopwatch.GetTimestamp() };
    }

    private static Exception Finalizer(Exception __exception, State __state, MethodBase __originalMethod) {
      if (__state.Started != 0 && ByMethod.TryGetValue(__originalMethod, out var slot)) {
        var elapsed = Stopwatch.GetTimestamp() - __state.Started;
        var childTicks = _childTicks[__state.Depth];
        var self = Math.Max(0, elapsed - childTicks);
        _depth = __state.Depth;
        if (__state.Depth > 0) _childTicks[__state.Depth - 1] += elapsed;
        Interlocked.Add(ref slot.Ticks, elapsed);
        Interlocked.Add(ref slot.SelfTicks, self);
        if (Thread.CurrentThread.ManagedThreadId == _mainThreadId)
          slot.MainSelfTicks += self;
        Interlocked.Increment(ref slot.Calls);
      }
      return __exception;
    }

    internal static bool PatchHookNotMeasurable(Slot slot) {
      if (!slot.IsPatchCode || slot.Calls != 0 || slot.PatchedMethods == null) return false;
      return slot.PatchedMethods.Any(parent => ByMethod.TryGetValue(parent, out var parentSlot) && parentSlot.Calls > 0);
    }

    internal static void RemoveHotMethods(long frames) {
      if (!Active || frames < 3) return;
      var harmony = new Harmony(HarmonyId);
      foreach (var slot in Slots.ToArray()) {
        if (slot.TooHot || slot.Calls / frames <= 2000) continue;
        harmony.Unpatch(slot.Method, HarmonyPatchType.All, HarmonyId);
        slot.TooHot = true;
        TooHot.Add(slot.Method.DeclaringType.FullName + "." + slot.Method.Name);
      }
    }

    internal static void Uninstall() {
      if (!Active) return;
      Active = false;
      new Harmony(HarmonyId).UnpatchAll(HarmonyId);
    }
  }
}

