using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using TimberProfiler.Core;
using Timberborn.BaseComponentSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TimberProfiler {
  internal static class Probes {
    internal enum Kind {
      TickSingleton, ParallelTickStart, ParallelTickWait, TickComponent,
      UpdateSingleton, LateUpdateSingleton, UpdateComponent, LateUpdateComponent,
      MonoBehaviourUpdate, PatchedMethod, PatchCode, DeepMethod
    }
    internal sealed class Slot {
      public MethodBase Method;
      public string Source;
      public Kind MethodKind;
      public bool IsPatchCode;
      public List<MethodBase> PatchedMethods;
      public long Ticks;
      public long SelfTicks;
      public long MainSelfTicks;
      public long Calls;
      public bool TooHot;
      public bool CachedHot;
    }

    private static readonly Dictionary<MethodBase, Slot> ByMethod = new Dictionary<MethodBase, Slot>();
    internal static readonly List<Slot> Slots = new List<Slot>();
    internal static readonly List<string> TooHot = new List<string>();
    private static HotMethodCache _hotCache;
    internal static int CachedHotCount { get; private set; }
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
    internal static double HookCostMs { get; private set; }
    internal static string DeepMod { get; private set; }
    internal static int DeepCandidates { get; private set; }
    internal static int DeepLimitSkipped { get; private set; }
    internal static readonly List<string> DeepSkipped = new List<string>();
    private static int _calibrationCounter;

    internal static void Install(ISingletonRepository singletons, SourceMap sources, HotMethodCache hotCache,
        bool probeComponents, bool probePatches, string deepMod = null, int deepHookLimit = 500) {
      Uninstall();
      _hotCache = hotCache;
      ByMethod.Clear();
      Slots.Clear();
      TooHot.Clear();
      CachedHotCount = 0;
      Failures = 0;
      HookCostMs = 0;
      DeepMod = string.IsNullOrWhiteSpace(deepMod) || deepMod == "Off" ? null : deepMod;
      DeepCandidates = DeepLimitSkipped = 0;
      DeepSkipped.Clear();
      _mainThreadId = Thread.CurrentThread.ManagedThreadId;
      var targets = new Dictionary<MethodBase, Kind>();
      var patchParents = new Dictionary<MethodBase, List<MethodBase>>();
      void AddTarget(MethodBase method, Kind kind) {
        if (method != null && !targets.ContainsKey(method)) targets.Add(method, kind);
      }
      MethodBase Implementation(Type type, Type interfaceType, string methodName) {
        try {
          var map = type.GetInterfaceMap(interfaceType);
          for (var i = 0; i < map.InterfaceMethods.Length; i++) {
            if (map.InterfaceMethods[i].Name == methodName) {
              var target = map.TargetMethods[i];
              if (target.ReflectedType == target.DeclaringType) return target;
              // Interface maps on derived singletons may return a reflected inherited method.
              // Harmony needs the MethodInfo obtained from the declaring type itself.
              return target.DeclaringType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                  | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                  .FirstOrDefault(method => method.MetadataToken == target.MetadataToken) ?? target;
            }
          }
        } catch (ArgumentException) { }
        return null;
      }
      void Add<T>(string name, Kind kind) {
        foreach (var singleton in singletons.GetSingletons<T>()) {
          var type = singleton.GetType();
          if (type.Assembly == typeof(Probes).Assembly) continue;
          AddTarget(Implementation(type, typeof(T), name), kind);
        }
      }
      Add<ITickableSingleton>("Tick", Kind.TickSingleton);
      Add<IParallelTickableSingleton>("StartParallelTick", Kind.ParallelTickStart);
      Add<IUpdatableSingleton>("UpdateSingleton", Kind.UpdateSingleton);
      Add<ILateUpdatableSingleton>("LateUpdateSingleton", Kind.LateUpdateSingleton);
      var service = AccessTools.TypeByName("Timberborn.TickSystem.TickableSingletonService");
      var wait = service == null ? null : AccessTools.Method(service, "FinishParallelTick");
      AddTarget(wait, Kind.ParallelTickWait);
      if (probeComponents) foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
        if (assembly.IsDynamic || !sources.IsGameOrModAssembly(assembly)
            || assembly == typeof(Probes).Assembly) continue;
        IEnumerable<Type> types;
        try { types = AccessTools.GetTypesFromAssembly(assembly); }
        catch (Exception e) {
          Failures++;
          Debug.LogWarning("[TimberProfiler] Cannot scan " + assembly.GetName().Name + ": " + e.Message);
          continue;
        }
        foreach (var type in types) {
          if (type == null || !type.IsClass || type.IsAbstract || type.ContainsGenericParameters) continue;
          if (typeof(TickableComponent).IsAssignableFrom(type)) {
            AddTarget(type.GetMethod(nameof(TickableComponent.Tick),
                BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null), Kind.TickComponent);
          }
          if (typeof(IUpdatableComponent).IsAssignableFrom(type))
            AddTarget(Implementation(type, typeof(IUpdatableComponent), "Update"), Kind.UpdateComponent);
          if (typeof(ILateUpdatableComponent).IsAssignableFrom(type))
            AddTarget(Implementation(type, typeof(ILateUpdatableComponent), "LateUpdate"), Kind.LateUpdateComponent);
          if (sources.IsModAssembly(assembly) && typeof(MonoBehaviour).IsAssignableFrom(type)) {
            foreach (var methodName in new[] { "Update", "LateUpdate", "FixedUpdate" }) {
              var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                  null, Type.EmptyTypes, null);
              if (method?.DeclaringType?.Assembly == assembly)
                AddTarget(method, Kind.MonoBehaviourUpdate);
            }
          }
        }
      }
      if (probePatches) foreach (var method in Harmony.GetAllPatchedMethods()) {
        AddTarget(method, Kind.PatchedMethod);
        var patchInfo = Harmony.GetPatchInfo(method);
        foreach (var patch in patchInfo.Prefixes.Concat(patchInfo.Postfixes).Concat(patchInfo.Finalizers)) {
          if (patch.PatchMethod == null) continue;
          AddTarget(patch.PatchMethod, Kind.PatchCode);
          if (!patchParents.TryGetValue(patch.PatchMethod, out var parents)) {
            parents = new List<MethodBase>();
            patchParents.Add(patch.PatchMethod, parents);
          }
          parents.Add(method);
        }
      }
      if (DeepMod != null) {
        var candidates = new List<MethodInfo>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => sources.IsModAssembly(assembly) && sources.Of(assembly) == DeepMod)) {
          try {
            foreach (var type in AccessTools.GetTypesFromAssembly(assembly)) {
              if (type == null || type.FullName == "TimberProfiler.Metrics.PerfKit"
                  || type.FullName.StartsWith("TimberProfiler.Metrics.PerfKit+", StringComparison.Ordinal)) continue;
              foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                  | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)) {
                if (targets.ContainsKey(method) || method.IsSpecialName) continue;
                DeepCandidates++;
                if (method.IsAbstract || method.ContainsGenericParameters || type.ContainsGenericParameters) {
                  DeepSkipped.Add(method.DeclaringType.FullName + "." + method.Name + " (generic or abstract)");
                  continue;
                }
                try {
                  if (method.GetMethodBody() == null) {
                    DeepSkipped.Add(method.DeclaringType.FullName + "." + method.Name + " (no managed body)");
                    continue;
                  }
                  if (method.GetCustomAttributesData().Any(attribute =>
                      attribute.AttributeType.Name.Contains("BurstCompile"))
                      || type.GetCustomAttributesData().Any(attribute =>
                          attribute.AttributeType.Name.Contains("BurstCompile"))) {
                    DeepSkipped.Add(method.DeclaringType.FullName + "." + method.Name + " (Burst compiled)");
                    continue;
                  }
                } catch {
                  DeepSkipped.Add(method.DeclaringType.FullName + "." + method.Name + " (metadata unavailable)");
                  continue;
                }
                candidates.Add(method);
              }
            }
          } catch (Exception e) {
            DeepSkipped.Add(assembly.GetName().Name + " (scan failed: " + e.Message + ")");
          }
        }
        var limit = Math.Max(1, deepHookLimit);
        var ordered = candidates.OrderByDescending(DeepPriority)
            .ThenBy(method => method.DeclaringType.FullName).ThenBy(method => method.Name).ToArray();
        DeepLimitSkipped = Math.Max(0, ordered.Length - limit);
        foreach (var method in ordered.Take(limit)) AddTarget(method, Kind.DeepMethod);
      }
      var harmony = new Harmony(HarmonyId);
      var prefix = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Prefix))) { priority = Priority.First };
      var finalizer = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Finalizer))) { priority = Priority.Last };
      Active = true;
      foreach (var target in targets) {
        var method = target.Key;
        if (method == null || method.IsAbstract || method.ContainsGenericParameters || method.DeclaringType == null
            || method.DeclaringType.IsGenericType
            || method.DeclaringType.Assembly == typeof(Probes).Assembly) continue;
        if (method is MethodInfo info && info.GetMethodBody() == null) continue;
        patchParents.TryGetValue(method, out var patchedMethods);
        var slot = new Slot {
          Method = method,
          Source = sources.Of(method.DeclaringType.Assembly),
          MethodKind = target.Value,
          IsPatchCode = patchedMethods != null,
          PatchedMethods = patchedMethods
        };
        if (_hotCache != null && _hotCache.Contains(method)) {
          slot.TooHot = true;
          slot.CachedHot = true;
          Slots.Add(slot);
          TooHot.Add(method.DeclaringType.FullName + "." + method.Name);
          CachedHotCount++;
          continue;
        }
        ByMethod[method] = slot;
        try {
          harmony.Patch(method, prefix: prefix, finalizer: finalizer);
          Slots.Add(slot);
        } catch (Exception e) {
          ByMethod.Remove(method);
          Failures++;
          if (target.Value == Kind.DeepMethod)
            DeepSkipped.Add(method.DeclaringType.FullName + "." + method.Name
                + " (hook failed: " + e.Message + ")");
          Debug.LogWarning("[TimberProfiler] Cannot time " + method + ": " + e.Message);
        }
      }
      CalibrateHookCost();
    }

    private static int DeepPriority(MethodInfo method) {
      var name = method.Name;
      if (name.IndexOf("Tick", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Run", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Execute", StringComparison.OrdinalIgnoreCase) >= 0) return 3;
      if (name.IndexOf("Calculate", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Compute", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Process", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Apply", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Simulate", StringComparison.OrdinalIgnoreCase) >= 0) return 2;
      return name.Contains("<") ? 1 : 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CalibrationMethod() { _calibrationCounter++; }

    private static void CalibrateHookCost() {
      const int samples = 10000;
      const string calibrationId = "TimberProfiler.Calibration";
      var method = AccessTools.Method(typeof(Probes), nameof(CalibrationMethod));
      var harmony = new Harmony(calibrationId);
      var prefix = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Prefix))) { priority = Priority.First };
      var finalizer = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Finalizer))) { priority = Priority.Last };
      try {
        for (var i = 0; i < 100; i++) CalibrationMethod();
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < samples; i++) CalibrationMethod();
        var bareTicks = Stopwatch.GetTimestamp() - start;
        ByMethod[method] = new Slot { Method = method };
        harmony.Patch(method, prefix: prefix, finalizer: finalizer);
        for (var i = 0; i < 100; i++) CalibrationMethod();
        start = Stopwatch.GetTimestamp();
        for (var i = 0; i < samples; i++) CalibrationMethod();
        var hookedTicks = Stopwatch.GetTimestamp() - start;
        HookCostMs = Math.Max(0, hookedTicks - bareTicks) * 1000.0 / Stopwatch.Frequency / samples;
      } catch (Exception e) {
        Debug.LogWarning("[TimberProfiler] Cannot calibrate hook cost: " + e.Message);
      } finally {
        harmony.Unpatch(method, HarmonyPatchType.All, calibrationId);
        ByMethod.Remove(method);
      }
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

    internal static void RemoveHotMethods(long frames, int callsPerFrameLimit) {
      if (!Active || frames < 3) return;
      Harmony harmony = null;
      foreach (var slot in Slots) {
        if (slot.TooHot || slot.Calls / frames <= callsPerFrameLimit) continue;
        harmony ??= new Harmony(HarmonyId);
        harmony.Unpatch(slot.Method, HarmonyPatchType.All, HarmonyId);
        slot.TooHot = true;
        _hotCache?.Add(slot.Method);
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

