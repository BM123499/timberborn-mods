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
      MonoBehaviourUpdate, PatchedMethod, PatchCode, DeepMethod,
      /// <summary>Timed because it calls a method too hot to time: its own time includes that method.</summary>
      Caller, Phase, WorkerBatch
    }
    internal sealed class Slot : TimingCounters {
      public MethodBase Method;
      public string Source;
      public Kind MethodKind;
      public bool IsPatchCode;
      public List<MethodBase> PatchedMethods;
      public bool TooHot;
      public volatile bool BurstActive;
      public bool CachedHot;
      // Bursts: a too-hot method timed again for one game tick now and then (main thread and workers apart).
      public long BurstMainTicks, BurstWorkerTicks, BurstMainCalls, BurstWorkerCalls, BurstFrames;
      public int Bursts;
      // Totals of finished bursts only (a burst in progress is not counted yet).
      public long DoneMainTicks, DoneWorkerTicks, DoneMainCalls, DoneWorkerCalls;
      public bool BurstFailed;
      /// <summary>For a caller: the too-hot methods its own time includes.</summary>
      public List<string> Includes;
      /// <summary>Main-thread self time in the frame <see cref="FrameStamp"/> (older stamps mean none).</summary>
      public long FrameTicks, FrameStamp;
      public long LastEvidenceMainTicks, LastEvidenceWorkerTicks;


    }

    /// <summary>The current frame, for the per-frame self time read when a frame stutters.</summary>
    internal static long FrameStamp { get; private set; } = 1;
    private static long _profilerWorkStamp;
    /// <summary>The profiler patched or unpatched methods (a slow step: Harmony rebuilds them) in the current frame.</summary>
    internal static bool ProfilerWorkThisFrame => _profilerWorkStamp == FrameStamp;

    /// <summary>Called at the frame boundary the recorder measures frames between.</summary>
    internal static void NextFrame() { FrameStamp++; }

    internal static void BeginFrames() { foreach (var slot in Slots) slot.BeginFrames(); }
    internal static void SkipInterval() { foreach (var slot in Slots) slot.SkipInterval(); }
    internal static void AcceptFrame() { foreach (var slot in Slots) slot.AcceptFrame(); }

    internal static string WorkDetail { get; private set; }
    private static void MarkProfilerWork(string detail) {
      WorkDetail = ProfilerWorkThisFrame ? WorkDetail + ", " + detail : detail;
      _profilerWorkStamp = FrameStamp;
    }

    private static readonly Dictionary<MethodBase, Slot> ByMethod = new Dictionary<MethodBase, Slot>();
    private static Dictionary<MethodBase, Slot> _published = new Dictionary<MethodBase, Slot>();
    private static readonly ProbeGeneration Generation = new ProbeGeneration();
    private static int _collecting;
    private static void PublishRegistry() =>
        Volatile.Write(ref _published, new Dictionary<MethodBase, Slot>(ByMethod));
    internal static readonly List<Slot> Slots = new List<Slot>();
    internal static readonly List<string> TooHot = new List<string>();
    private static HotMethodCache _hotCache;
    internal static int MetadataVersion { get; private set; }
    internal static int CachedHotCount { get; private set; }
    private const string HarmonyId = "TimberProfiler.Probes";
    private static int _mainThreadId;
    private static ExclusiveTimeline<Slot> _phaseTimeline;
    internal static void SplitPhaseFrame(long now) => _phaseTimeline?.Advance(now);
    private static void AddPhaseSegment(Slot slot, long ticks) {
      slot.MainSelfTicks += ticks;
      if (slot.FrameStamp != FrameStamp) { slot.FrameStamp = FrameStamp; slot.FrameTicks = 0; }
      slot.FrameTicks += ticks;
    }
    [ThreadStatic] private static long[] _childTicks;
    [ThreadStatic] private static int _depth;
    private struct State {
      internal int Depth;
      internal long Started;
      internal int Generation;
      internal Slot Slot;
      internal bool Burst;
      internal ExclusiveTimeline<Slot> Timeline;
      internal int TimelineDepth;
    }
    internal static int Failures { get; private set; }
    internal static bool Active { get; private set; }
    internal static double HookCostMs { get; private set; }
    internal static string DeepMod { get; private set; }
    internal static int DeepCandidates { get; private set; }
    internal static int DeepLimitSkipped { get; private set; }
    /// <summary>Deep candidates left out as short methods without loops (timed inside their callers).</summary>
    internal static int DeepShortSkipped { get; private set; }
    internal static readonly List<string> DeepSkipped = new List<string>();
    private static int _calibrationCounter;
    private static HarmonyMethod _prefix, _finalizer;
    private static SourceMap _sources;
    /// <summary>Hook time counted inside a timed call (ticks per call), taken off burst estimates.</summary>
    internal static double InsideCostTicks { get; private set; }
    private const double BurstIntervalSeconds = 5;
    private static Slot _burstSlot;
    private static long _burstStartFrame, _nextBurst;
    private static int _burstCursor;
    internal static int BurstCount { get; private set; }
    internal static int CallerHooks { get; private set; }
    internal static readonly List<string> CallersNotFound = new List<string>();

    internal static void Install(ISingletonRepository singletons, SourceMap sources, HotMethodCache hotCache,
        bool probeComponents, bool probePatches, string deepMod = null, int deepHookLimit = 500,
        bool phases = false, bool phaseWorkers = false) {
      Uninstall();
      _hotCache = hotCache;
      MetadataVersion++;
      ByMethod.Clear();
      PublishRegistry();
      Slots.Clear();
      TooHot.Clear();
      CachedHotCount = 0;
      Failures = 0;
      HookCostMs = 0;
      DeepMod = string.IsNullOrWhiteSpace(deepMod) || deepMod == "Off" ? null : deepMod;
      DeepCandidates = DeepLimitSkipped = DeepShortSkipped = 0;
      DeepSkipped.Clear();
      _sources = sources;
      _burstSlot = null;
      _burstCursor = BurstCount = CallerHooks = 0;
      CallersNotFound.Clear();
      InsideCostTicks = 0;
      _nextBurst = Stopwatch.GetTimestamp() + 3 * Stopwatch.Frequency;
      _mainThreadId = Thread.CurrentThread.ManagedThreadId;
      _phaseTimeline = phases ? new ExclusiveTimeline<Slot>(AddPhaseSegment) : null;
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
      if (!phases) {
        Add<ITickableSingleton>("Tick", Kind.TickSingleton);
        Add<IParallelTickableSingleton>("StartParallelTick", Kind.ParallelTickStart);
        Add<IUpdatableSingleton>("UpdateSingleton", Kind.UpdateSingleton);
        Add<ILateUpdatableSingleton>("LateUpdateSingleton", Kind.LateUpdateSingleton);
        var service = AccessTools.TypeByName("Timberborn.TickSystem.TickableSingletonService");
        var wait = service == null ? null : AccessTools.Method(service, "FinishParallelTick");
        AddTarget(wait, Kind.ParallelTickWait);
      } else {
        void Boundary(string type, string method, Kind kind = Kind.Phase) {
          var targetType = AccessTools.TypeByName(type);
          var target = targetType == null ? null : AccessTools.Method(targetType, method);
          if (target != null) AddTarget(target, kind);
          else { Failures++; Debug.LogWarning("[TimberProfiler] Phase boundary unavailable: " + type + "." + method); }
        }
        Boundary("Timberborn.SingletonSystem.SingletonLifecycleService", "UpdateAll");
        Boundary("Timberborn.SingletonSystem.SingletonLifecycleService", "LateUpdateAll");
        Boundary("Timberborn.TickSystem.TickableSingletonService", "TickSingletons");
        Boundary("Timberborn.TickSystem.TickableSingletonService", "StartParallelTick");
        Boundary("Timberborn.TickSystem.TickableBucketService", "TickBuckets");
        Boundary("Timberborn.Multithreading.Parallelizer", "Wait", Kind.ParallelTickWait);
        if (phaseWorkers) Boundary("Timberborn.Multithreading.Parallelizer", "ExecuteTask", Kind.WorkerBatch);
      }
      if (!phases && probeComponents) foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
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
      if (!phases && probePatches) foreach (var method in Harmony.GetAllPatchedMethods()) {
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
      if (DeepMod != null)
        foreach (var method in CollectDeep(sources, targets.ContainsKey, deepHookLimit)) AddTarget(method, Kind.DeepMethod);
      _prefix = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Prefix))) { priority = Priority.First };
      _finalizer = new HarmonyMethod(AccessTools.Method(typeof(Probes), nameof(Finalizer))) { priority = Priority.Last };
      Active = true;
      Volatile.Write(ref _collecting, 1);
      PatchTargets(targets, patchParents, sources);
      // A dispatch scope includes all its receivers, regardless of their assembly.
      if (phases) foreach (var slot in Slots) slot.Source = "Shared phases (game + mods)";
      CalibrateHookCost();
      foreach (var slot in Slots.Where(slot => slot.TooHot).ToArray()) HookCallers(slot);
      PublishRegistry();
    }

    /// <summary>
    /// Adds the extra hooks of a deep recording on top of the hooks already installed, so starting a recording from
    /// live measuring does not unhook and hook again every method (Harmony rewrites a method's entry each time, and a
    /// mod's own background thread may be running it: rewriting it under that thread can crash the game).
    /// </summary>
    internal static void AddDeep(SourceMap sources, string deepMod, int deepHookLimit) {
      if (!Active) return;
      DeepMod = string.IsNullOrWhiteSpace(deepMod) || deepMod == "Off" ? null : deepMod;
      DeepCandidates = DeepLimitSkipped = DeepShortSkipped = 0;
      DeepSkipped.Clear();
      if (DeepMod == null) return;
      var known = new HashSet<MethodBase>(Slots.Select(slot => slot.Method));
      var targets = new Dictionary<MethodBase, Kind>();
      foreach (var method in CollectDeep(sources, known.Contains, deepHookLimit)) targets[method] = Kind.DeepMethod;
      var first = Slots.Count;
      MetadataVersion++;
      PatchTargets(targets, new Dictionary<MethodBase, List<MethodBase>>(), sources);
      var added = Slots.Count;
      for (var i = first; i < added; i++) if (Slots[i].TooHot) HookCallers(Slots[i]);
      PublishRegistry();
    }

    /// <summary>
    /// The deep mod's methods worth timing, highest priority first, up to the limit. Short methods without loops are
    /// left out: a hook costs more than they do, their time is inside their caller's, and they are the methods called
    /// millions of times, often from a mod's own threads, where hooking is the most dangerous.
    /// </summary>
    private static List<MethodInfo> CollectDeep(SourceMap sources, Func<MethodBase, bool> taken, int deepHookLimit) {
      var candidates = new List<MethodInfo>();
      foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()
          .Where(assembly => sources.IsModAssembly(assembly) && sources.Of(assembly) == DeepMod)) {
        try {
          foreach (var type in AccessTools.GetTypesFromAssembly(assembly)) {
            if (type == null || type.FullName == "TimberProfiler.Metrics.PerfKit"
                || type.FullName.StartsWith("TimberProfiler.Metrics.PerfKit+", StringComparison.Ordinal)) continue;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)) {
              if (taken(method) || method.IsSpecialName) continue;
              DeepCandidates++;
              if (method.IsAbstract || method.ContainsGenericParameters || type.ContainsGenericParameters) {
                DeepSkipped.Add(method.DeclaringType.FullName + "." + method.Name + " (generic or abstract)");
                continue;
              }
              try {
                var body = method.GetMethodBody();
                if (body == null) {
                  DeepSkipped.Add(method.DeclaringType.FullName + "." + method.Name + " (no managed body)");
                  continue;
                }
                if (IlShape.IsShortWithoutLoops(body.GetILAsByteArray())) {
                  DeepShortSkipped++;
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
          .ThenBy(method => method.DeclaringType.FullName).ThenBy(method => method.Name).ToList();
      DeepLimitSkipped = Math.Max(0, ordered.Count - limit);
      return ordered.Take(limit).ToList();
    }

    /// <summary>Hooks each target (a method in the hot cache gets a slot but no hook) and adds its slot.</summary>
    private static void PatchTargets(Dictionary<MethodBase, Kind> targets,
        Dictionary<MethodBase, List<MethodBase>> patchParents, SourceMap sources) {
      var harmony = new Harmony(HarmonyId);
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
          MetadataVersion++;
        slot.TooHot = true;
          slot.CachedHot = true;
          Slots.Add(slot);
          TooHot.Add(method.DeclaringType.FullName + "." + method.Name);
          CachedHotCount++;
          continue;
        }
        ByMethod[method] = slot;
        PublishRegistry();
        try {
          harmony.Patch(method, prefix: _prefix, finalizer: _finalizer);
          Slots.Add(slot);
        } catch (Exception e) {
          ByMethod.Remove(method);
          PublishRegistry();
          Failures++;
          if (target.Value == Kind.DeepMethod)
            DeepSkipped.Add(method.DeclaringType.FullName + "." + method.Name
                + " (hook failed: " + e.Message + ")");
          Debug.LogWarning("[TimberProfiler] Cannot time " + method + ": " + e.Message);
        }
      }
    }

    // ------------------------------------------------------------------ callers of too-hot methods

    /// <summary>
    /// Times what calls a too-hot method, so its time is still counted (inside the caller's own time). Callers are
    /// found in the method's IL among its type's, nested types' and outer type's methods. A caller already timed
    /// needs nothing; a caller itself too hot passes the search one level up; patch code is looked up through the
    /// methods it patches.
    /// </summary>
    private static void HookCallers(Slot hot) {
      var name = MethodName(hot.Method);
      var names = new List<string> { name };
      if (hot.Includes != null) names.AddRange(hot.Includes);
      var targets = hot.IsPatchCode && hot.PatchedMethods != null ? hot.PatchedMethods : new List<MethodBase> { hot.Method };
      var found = false;
      foreach (var target in targets) found |= HookCallers(target, names, 0);
      if (!found) CallersNotFound.Add(name);
    }

    private static bool HookCallers(MethodBase target, List<string> hotNames, int level) {
      if (level > 3) return false;
      var found = false;
      foreach (var caller in FindCallers(target)) {
        found = true;
        var slot = ByMethod.TryGetValue(caller, out var known) ? known : Slots.FirstOrDefault(s => s.Method == caller);
        if (slot != null) {
          AddIncludes(slot, hotNames);
          if (slot.TooHot) HookCallers(caller, new List<string>(slot.Includes) { MethodName(caller) }, level + 1);
          continue;
        }
        if (caller.DeclaringType == null || caller.DeclaringType.IsGenericType || caller.ContainsGenericParameters) continue;
        slot = new Slot { Method = caller, Source = _sources.Of(caller.DeclaringType.Assembly), MethodKind = Kind.Caller };
        AddIncludes(slot, hotNames);
        if (_hotCache != null && _hotCache.Contains(caller)) {
          slot.TooHot = slot.CachedHot = true;
          Slots.Add(slot);
          TooHot.Add(MethodName(caller));
          HookCallers(caller, new List<string>(slot.Includes) { MethodName(caller) }, level + 1);
          continue;
        }
        ByMethod[caller] = slot;
        PublishRegistry();
        try {
          new Harmony(HarmonyId).Patch(caller, prefix: _prefix, finalizer: _finalizer);
          Slots.Add(slot);
          CallerHooks++;
        } catch (Exception e) {
          ByMethod.Remove(caller);
          PublishRegistry();
          Failures++;
          Debug.LogWarning("[TimberProfiler] Cannot time caller " + caller + ": " + e.Message);
        }
      }
      return found;
    }

    private static void AddIncludes(Slot slot, List<string> hotNames) {
      slot.Includes ??= new List<string>();
      foreach (var name in hotNames) {
        if (slot.Includes.Contains(name)) continue;
        slot.Includes.Add(name);
        MetadataVersion++;
      }
    }

    private static IEnumerable<MethodBase> FindCallers(MethodBase target) {
      var type = target.DeclaringType;
      if (type == null) yield break;
      var types = new List<Type> { type };
      types.AddRange(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
      if (type.DeclaringType != null) types.Add(type.DeclaringType);
      foreach (var candidateType in types) {
        foreach (var method in candidateType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)) {
          if (method == target || method.IsAbstract || method.ContainsGenericParameters) continue;
          var calls = false;
          try {
            foreach (var instruction in PatchProcessor.ReadMethodBody(method)) {
              if (instruction.Value is MethodBase called && Same(called, target)) { calls = true; break; }
            }
          } catch { continue; }
          if (calls) yield return method;
        }
      }
    }

    private static bool Same(MethodBase called, MethodBase target) =>
        called == target || called.MetadataToken == target.MetadataToken && called.Module == target.Module;

    // ------------------------------------------------------------------ bursts

    /// <summary>
    /// Called at each game tick (the parallel tick is finished then). Every few seconds one too-hot method, in turn,
    /// is timed again from this tick to the next: one round of its work. Estimates come from these bursts.
    /// </summary>
    internal static void StepBursts(long frames) {
      if (!Active) return;
      var now = Stopwatch.GetTimestamp();
      if (_burstSlot != null) {
        var slot = _burstSlot;
        _burstSlot = null;
        slot.BurstActive = false;
        ByMethod.Remove(slot.Method);
        PublishRegistry();
        MarkProfilerWork("burst stop");
        try { new Harmony(HarmonyId).Unpatch(slot.Method, HarmonyPatchType.All, HarmonyId); }
        catch (Exception e) {
          slot.BurstFailed = true;
          Debug.LogWarning("[TimberProfiler] Cannot end burst on " + MethodName(slot.Method) + ": " + e.Message);
        }
        slot.BurstFrames += Math.Max(1, frames - _burstStartFrame);
        slot.Bursts++;
        slot.DoneMainTicks = slot.BurstMainTicks;
        slot.DoneWorkerTicks = Interlocked.Read(ref slot.BurstWorkerTicks);
        slot.DoneMainCalls = slot.BurstMainCalls;
        slot.DoneWorkerCalls = Interlocked.Read(ref slot.BurstWorkerCalls);
        _nextBurst = now + (long)(BurstIntervalSeconds * Stopwatch.Frequency);
        return;
      }
      if (now < _nextBurst) return;
      _nextBurst = now + (long)(BurstIntervalSeconds * Stopwatch.Frequency);
      var hot = Slots.Where(slot => slot.TooHot && !slot.BurstFailed).ToArray();
      if (hot.Length == 0) return;
      var next = hot[_burstCursor++ % hot.Length];
      ByMethod[next.Method] = next;
      PublishRegistry();
      MarkProfilerWork("burst start");
      try {
        new Harmony(HarmonyId).Patch(next.Method, prefix: _prefix, finalizer: _finalizer);
        _burstSlot = next;
        next.BurstActive = true;
        _burstStartFrame = frames;
        BurstCount++;
      } catch (Exception e) {
        ByMethod.Remove(next.Method);
        PublishRegistry();
        next.BurstFailed = true;
        Debug.LogWarning("[TimberProfiler] Cannot time a burst of " + MethodName(next.Method) + ": " + e.Message);
      }
    }

    internal readonly struct Estimate {
      public readonly double MainMsPerFrame, WorkerMsPerFrame, MsPerCall, CallsPerFrame;
      public readonly int Bursts;
      public Estimate(double main, double worker, double perCall, double calls, int bursts) {
        MainMsPerFrame = main; WorkerMsPerFrame = worker; MsPerCall = perCall; CallsPerFrame = calls; Bursts = bursts;
      }
    }

    /// <summary>A too-hot method's cost from its finished bursts, hook time inside each call taken off.</summary>
    internal static bool TryEstimate(Slot slot, out Estimate estimate) {
      estimate = default;
      if (slot.Bursts == 0 || slot.BurstFrames <= 0) return false;
      var main = Math.Max(0, slot.DoneMainTicks - slot.DoneMainCalls * InsideCostTicks);
      var worker = Math.Max(0, slot.DoneWorkerTicks - slot.DoneWorkerCalls * InsideCostTicks);
      var calls = slot.DoneMainCalls + slot.DoneWorkerCalls;
      var toMs = 1000.0 / Stopwatch.Frequency;
      estimate = new Estimate(main * toMs / slot.BurstFrames, worker * toMs / slot.BurstFrames,
          calls == 0 ? 0 : (main + worker) * toMs / calls, calls / (double)slot.BurstFrames, slot.Bursts);
      return true;
    }

    private static string MethodName(MethodBase method) => method.DeclaringType?.FullName + "." + method.Name;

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
        PublishRegistry();
        harmony.Patch(method, prefix: prefix, finalizer: finalizer);
        for (var i = 0; i < 100; i++) CalibrationMethod();
        start = Stopwatch.GetTimestamp();
        for (var i = 0; i < samples; i++) CalibrationMethod();
        var hookedTicks = Stopwatch.GetTimestamp() - start;
        HookCostMs = Math.Max(0, hookedTicks - bareTicks) * 1000.0 / Stopwatch.Frequency / samples;
        var calibration = ByMethod[method];
        InsideCostTicks = calibration.Calls == 0 ? 0 : calibration.SelfTicks / (double)calibration.Calls;
      } catch (Exception e) {
        Debug.LogWarning("[TimberProfiler] Cannot calibrate hook cost: " + e.Message);
      } finally {
        harmony.Unpatch(method, HarmonyPatchType.All, calibrationId);
        ByMethod.Remove(method);
        PublishRegistry();
      }
    }

    private static void Prefix(MethodBase __originalMethod, out State __state) {
      if (Volatile.Read(ref _collecting) == 0) { __state = default; return; }
      if (_childTicks == null) _childTicks = new long[32];
      if (_depth == _childTicks.Length) Array.Resize(ref _childTicks, _childTicks.Length * 2);
      var depth = _depth++;
      _childTicks[depth] = 0;
      var registry = Volatile.Read(ref _published);
      registry.TryGetValue(__originalMethod, out var slot);
      __state = new State { Depth = depth, Started = Stopwatch.GetTimestamp(),
          Generation = Generation.Capture(), Slot = slot,
          Burst = slot != null && slot.BurstActive };
      if (_phaseTimeline != null && slot != null && Thread.CurrentThread.ManagedThreadId == _mainThreadId) {
        __state.Timeline = _phaseTimeline;
        __state.TimelineDepth = _phaseTimeline.Enter(slot, __state.Started);
      }
    }

    private static Exception Finalizer(Exception __exception, State __state) {
      if (__state.Started != 0) {
        _depth = __state.Depth;
        var slot = __state.Slot;
        if (slot == null || !Generation.Accepts(__state.Generation)) return __exception;
        var now = Stopwatch.GetTimestamp();
        __state.Timeline?.Exit(__state.TimelineDepth, now);
        var elapsed = now - __state.Started;
        var childTicks = _childTicks[__state.Depth];
        var self = Math.Max(0, elapsed - childTicks);
        if (__state.Depth > 0) _childTicks[__state.Depth - 1] +=
            ProbeAccounting.ParentChildTicks(elapsed, childTicks, __state.Burst);
        if (__state.Burst) {
          if (!slot.BurstActive) return __exception;
          // A burst: kept apart, and left inside the caller's own time, which always includes this method.
          if (Thread.CurrentThread.ManagedThreadId == _mainThreadId) {
            slot.BurstMainTicks += self;
            slot.BurstMainCalls++;
          } else {
            Interlocked.Add(ref slot.BurstWorkerTicks, self);
            Interlocked.Increment(ref slot.BurstWorkerCalls);
          }
          return __exception;
        }
        if (Thread.CurrentThread.ManagedThreadId == _mainThreadId) {
          slot.MainPeak(self);
          if (__state.Timeline == null) slot.MainSelfTicks += self;
          slot.MainCalls++;
          if (slot.FrameStamp != FrameStamp) {
            slot.FrameStamp = FrameStamp;
            slot.FrameTicks = 0;
          }
          if (__state.Timeline == null) slot.FrameTicks += self;
        } else {
          slot.WorkerPeak(self);
          Interlocked.Add(ref slot.WorkerSelfTicks, self);
          Interlocked.Increment(ref slot.WorkerCalls);
        }
      }
      return __exception;
    }

    internal static bool PatchHookNotMeasurable(Slot slot) {
      if (!slot.IsPatchCode || slot.AcceptedCalls != 0 || slot.PatchedMethods == null) return false;
      return slot.PatchedMethods.Any(parent => ByMethod.TryGetValue(parent, out var parentSlot)
          && parentSlot.AcceptedCalls > 0);
    }

    internal static void RemoveHotMethods(long frames, int callsPerFrameLimit) {
      if (!Active || frames < 3) return;
      Harmony harmony = null;
      // Caller discovery can append slots. Process those on the next tick.
      var count = Slots.Count;
      for (var i = 0; i < count; i++) {
        var slot = Slots[i];
        if (slot.TooHot || slot.Calls / frames <= callsPerFrameLimit) continue;
        harmony ??= new Harmony(HarmonyId);
        MarkProfilerWork("hot method removal");
        harmony.Unpatch(slot.Method, HarmonyPatchType.All, HarmonyId);
        ByMethod.Remove(slot.Method);
        PublishRegistry();
        MetadataVersion++;
        slot.TooHot = true;
        _hotCache?.Add(slot.Method);
        TooHot.Add(slot.Method.DeclaringType.FullName + "." + slot.Method.Name);
        HookCallers(slot);
      }
    }

    /// <summary>Reuses detours with fresh counters; in-flight workers retain their retired slots.</summary>
    internal static void ResetCounters() {
      if (_phaseTimeline != null) {
        _phaseTimeline.Retire();
        _phaseTimeline = new ExclusiveTimeline<Slot>(AddPhaseSegment);
      }
      Generation.Retire();
      EndBurst();
      var fresh = Slots.Select(slot => new Slot {
        Method = slot.Method, Source = slot.Source, MethodKind = slot.MethodKind,
        IsPatchCode = slot.IsPatchCode, PatchedMethods = slot.PatchedMethods,
        TooHot = slot.TooHot, CachedHot = slot.CachedHot, Includes = slot.Includes,
        BurstFailed = slot.BurstFailed
      }).ToArray();
      Slots.Clear();
      Slots.AddRange(fresh);
      ByMethod.Clear();
      foreach (var slot in fresh) if (!slot.TooHot) ByMethod[slot.Method] = slot;
      PublishRegistry();
      MetadataVersion++;
      BurstCount = 0;
      _burstCursor = 0;
      _nextBurst = Stopwatch.GetTimestamp() + 3 * Stopwatch.Frequency;
      Volatile.Write(ref _collecting, 1);
    }

    internal static void Uninstall() {
      if (!Active) return;
      _phaseTimeline?.Retire();
      Volatile.Write(ref _collecting, 0);
      Generation.Retire();
      EndBurst();
      new Harmony(HarmonyId).UnpatchAll(HarmonyId);
      Active = false;
    }

    internal static void PrepareFrameOnly() {
      Uninstall();
      ByMethod.Clear();
      PublishRegistry();
      Slots.Clear();
      TooHot.Clear();
      CachedHotCount = Failures = BurstCount = CallerHooks = 0;
      HookCostMs = 0;
      MetadataVersion++;
    }

    internal static void Retire(bool canUnpatch = true) {
      _phaseTimeline?.Retire();
      Volatile.Write(ref _collecting, 0);
      Generation.Retire();
      if (canUnpatch) EndBurst();
      else if (_burstSlot != null) _burstSlot.BurstActive = false;
    }

    private static void EndBurst() {
      var slot = _burstSlot;
      if (slot == null) return;
      _burstSlot = null;
      slot.BurstActive = false;
      ByMethod.Remove(slot.Method);
      PublishRegistry();
      try { new Harmony(HarmonyId).Unpatch(slot.Method, HarmonyPatchType.All, HarmonyId); }
      catch (Exception e) {
        slot.BurstFailed = true;
        Debug.LogWarning("[TimberProfiler] Cannot retire burst on " + MethodName(slot.Method) + ": " + e.Message);
      }
    }
  }
}

