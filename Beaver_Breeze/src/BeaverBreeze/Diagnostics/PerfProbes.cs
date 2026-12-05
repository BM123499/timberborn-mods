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

namespace BeaverBreeze.Diagnostics {
  /// <summary>
  /// The timing hooks of a performance recording: a prefix/postfix (own Harmony id, removed when the recording stops)
  /// on every tick and update stage of the game and the mods (singletons, entity components), on the game's tick
  /// machinery, and on the game methods this mod patches. Each hooked method adds its time to its slot.
  /// </summary>
  internal static class PerfProbes {

    public const string HarmonyId = "BeaverBreeze.Perf";

    /// <summary>What a hooked method is; the kinds marked "top level" do not nest in each other.</summary>
    public enum Kind {
      TickSingleton,        // inside the game ticks
      ParallelTickStart,    // inside the game ticks: scheduling the game's parallel tasks
      ParallelTickWait,     // inside the game ticks: waiting for them
      TickComponent,        // inside the game ticks: entity components (per type)
      UpdateSingleton,      // top level
      LateUpdateSingleton,  // top level
      UpdateComponent,      // top level (per type)
      LateUpdateComponent,  // top level (per type)
      ModPatched,           // a game method this mod patches (nested in one of the above)
    }

    public sealed class Slot {
      public readonly string Name;
      public readonly Kind Kind;
      public readonly string Source;  // "game", "Beaver Breeze" or another mod's assembly
      public readonly bool PatchedByMod;
      public long Ticks;
      public long Calls;
      public long MaxTicks;
      /// <summary>Bytes allocated inside (BreezePerf.AllocatedBytes; nested calls included).</summary>
      public long Bytes;
      public long StartBytes;

      // Recorder state: totals at the previous frame / at the start.
      public long FrameTicks;
      public long StartTicks;
      public long StartCalls;
      public double MaxFrameMs;

      public Slot(string name, Kind kind, string source, bool patchedByMod) {
        Name = name;
        Kind = kind;
        Source = source;
        PatchedByMod = patchedByMod;
      }

      public bool IsMod => Source == ModSource;
    }

    public const string ModSource = "Beaver Breeze";
    public const string GameSource = "game";

    /// <summary>Patch targets that run on the game's worker threads: timed by sampling (BreezePerf.SampledCounter).</summary>
    private static readonly HashSet<string> WorkerMethods = new() {
        "GetContaminationCandidate", "GetContaminationDiffusionChange",
    };

    private static readonly Dictionary<MethodBase, Slot> SlotOf = new();
    public static readonly List<Slot> Slots = new();
    public static int Skipped { get; private set; }
    public static bool Active { get; private set; }

    /// <summary>Hooks everything (a hitch of a second or so); returns how many methods.</summary>
    public static int Install(ISingletonRepository singletons, IEnumerable<Type> excluded) {
      Uninstall();
      SlotOf.Clear();
      Slots.Clear();
      Skipped = 0;
      var skip = new HashSet<Type>(excluded);
      var modPatched = new HashSet<MethodBase>(Harmony.GetAllPatchedMethods()
          .Where(m => Harmony.GetPatchInfo(m)?.Owners.Contains(ModStarter.HarmonyId) == true));

      var targets = new List<(MethodBase Method, Kind Kind, string Name)>();
      void AddInterface<T>(Kind kind, string methodName) {
        foreach (var singleton in singletons.GetSingletons<T>()) {
          var type = singleton.GetType();
          if (!skip.Contains(type)) {
            targets.Add((Implementation(type, typeof(T), methodName), kind, type.Name));
          }
        }
      }
      AddInterface<ITickableSingleton>(Kind.TickSingleton, nameof(ITickableSingleton.Tick));
      AddInterface<IParallelTickableSingleton>(Kind.ParallelTickStart, "StartParallelTick");
      AddInterface<IUpdatableSingleton>(Kind.UpdateSingleton, nameof(IUpdatableSingleton.UpdateSingleton));
      AddInterface<ILateUpdatableSingleton>(Kind.LateUpdateSingleton,
                                            nameof(ILateUpdatableSingleton.LateUpdateSingleton));

      var serviceType = AccessTools.TypeByName("Timberborn.TickSystem.TickableSingletonService");
      targets.Add((serviceType == null ? null : AccessTools.Method(serviceType, "FinishParallelTick"),
                   Kind.ParallelTickWait, "(waiting for the game's parallel tasks)"));

      var updatable = AccessTools.TypeByName("Timberborn.BaseComponentSystem.IUpdatableComponent");
      var lateUpdatable = AccessTools.TypeByName("Timberborn.BaseComponentSystem.ILateUpdatableComponent");
      foreach (var type in ComponentTypes()) {
        // Per declaring type of the method that runs (a subclass without its own Tick shares its base's slot).
        if (typeof(TickableComponent).IsAssignableFrom(type)) {
          var tick = type.GetMethod(nameof(TickableComponent.Tick), BindingFlags.Public | BindingFlags.Instance,
                                    null, Type.EmptyTypes, null);
          targets.Add((tick, Kind.TickComponent, tick?.DeclaringType?.Name));
        }
        if (updatable != null && updatable.IsAssignableFrom(type)) {
          var update = Implementation(type, updatable, "Update");
          targets.Add((update, Kind.UpdateComponent, update?.DeclaringType?.Name + ".Update"));
        }
        if (lateUpdatable != null && lateUpdatable.IsAssignableFrom(type)) {
          var lateUpdate = Implementation(type, lateUpdatable, "LateUpdate");
          targets.Add((lateUpdate, Kind.LateUpdateComponent, lateUpdate?.DeclaringType?.Name + ".LateUpdate"));
        }
      }
      foreach (var method in modPatched) {
        if (!WorkerMethods.Contains(method.Name)) {
          targets.Add((method, Kind.ModPatched, $"{method.DeclaringType?.Name}.{method.Name}"));
        }
      }

      var harmony = new Harmony(HarmonyId);
      var prefix = new HarmonyMethod(AccessTools.Method(typeof(PerfProbes), nameof(Prefix))) {
          priority = Priority.First,
      };
      var postfix = new HarmonyMethod(AccessTools.Method(typeof(PerfProbes), nameof(Postfix))) {
          priority = Priority.Last,
      };
      foreach (var (method, kind, name) in targets) {
        if (method == null || method.IsAbstract || method.ContainsGenericParameters
            || method.DeclaringType == null || method.DeclaringType.ContainsGenericParameters) {
          Skipped++;
          continue;
        }
        if (SlotOf.ContainsKey(method)) {
          continue;  // several singletons of one type, or a component that is also patched by the mod
        }
        var slot = new Slot(name, kind, SourceOf(method.DeclaringType), modPatched.Contains(method));
        SlotOf[method] = slot;  // before patching: the hook may run as soon as it is in
        try {
          harmony.Patch(method, prefix, postfix);
          Slots.Add(slot);
        } catch (Exception e) {
          SlotOf.Remove(method);
          Skipped++;
          Debug.LogWarning($"[BeaverBreeze] Performance recording: cannot time {name}: {e.Message}");
        }
      }
      Active = true;
      return Slots.Count;
    }

    // ---- Suspending the mod (a baseline recording) ----

    public const string SuspendHarmonyId = "BeaverBreeze.Suspend";

    public static bool Suspended { get; private set; }

    /// <summary>
    /// Stops Beaver Breeze for a baseline recording: its game patches are removed (the game runs vanilla code), and
    /// its own tick / update methods (singletons and components, except `keep`) are skipped. Call only while the
    /// game's parallel tasks are finished (some patched methods run in them). Returns how many methods are skipped.
    /// </summary>
    public static int SuspendMod(ISingletonRepository singletons, IEnumerable<Type> keep) {
      if (Suspended) {
        return 0;
      }
      var skip = new HashSet<Type>(keep);
      var methods = new HashSet<MethodBase>();
      void AddInterface<T>(string methodName) {
        foreach (var singleton in singletons.GetSingletons<T>()) {
          var type = singleton.GetType();
          if (type.Assembly == typeof(PerfProbes).Assembly && !skip.Contains(type)) {
            var method = Implementation(type, typeof(T), methodName);
            if (method != null) {
              methods.Add(method);
            }
          }
        }
      }
      AddInterface<ITickableSingleton>(nameof(ITickableSingleton.Tick));
      AddInterface<IUpdatableSingleton>(nameof(IUpdatableSingleton.UpdateSingleton));
      AddInterface<ILateUpdatableSingleton>(nameof(ILateUpdatableSingleton.LateUpdateSingleton));
      var updatable = AccessTools.TypeByName("Timberborn.BaseComponentSystem.IUpdatableComponent");
      foreach (var type in AccessTools.GetTypesFromAssembly(typeof(PerfProbes).Assembly)) {
        if (updatable != null && type.IsClass && !type.IsAbstract && updatable.IsAssignableFrom(type)) {
          var method = Implementation(type, updatable, "Update");
          if (method != null) {
            methods.Add(method);
          }
        }
      }
      new Harmony(ModStarter.HarmonyId).UnpatchAll(ModStarter.HarmonyId);
      var harmony = new Harmony(SuspendHarmonyId);
      var prefix = new HarmonyMethod(AccessTools.Method(typeof(PerfProbes), nameof(SkipOriginal))) {
          priority = Priority.Last,
      };
      foreach (var method in methods) {
        harmony.Patch(method, prefix);
      }
      Suspended = true;
      Debug.Log($"[BeaverBreeze] Suspended for a baseline recording: game patches removed, {methods.Count} methods skipped");
      return methods.Count;
    }

    /// <summary>Undoes SuspendMod (same timing rule): the mod's methods run again and its game patches return.</summary>
    public static void ResumeMod() {
      if (!Suspended) {
        return;
      }
      new Harmony(SuspendHarmonyId).UnpatchAll(SuspendHarmonyId);
      new Harmony(ModStarter.HarmonyId).PatchAll(typeof(PerfProbes).Assembly);
      Suspended = false;
      Debug.Log("[BeaverBreeze] Resumed after a baseline recording");
    }

    private static bool SkipOriginal() => false;

    public static void Uninstall() {
      if (!Active) {
        return;
      }
      Active = false;
      new Harmony(HarmonyId).UnpatchAll(HarmonyId);
    }

    public struct State {
      public long Timestamp;
      public long Bytes;
    }

    private static void Prefix(out State __state) {
      __state.Bytes = BreezePerf.AllocatedBytes();
      __state.Timestamp = Stopwatch.GetTimestamp();
    }

    private static void Postfix(State __state, MethodBase __originalMethod) {
      var ticks = Stopwatch.GetTimestamp() - __state.Timestamp;
      var bytes = BreezePerf.AllocatedBytes() - __state.Bytes;
      if (SlotOf.TryGetValue(__originalMethod, out var slot)) {
        Interlocked.Add(ref slot.Ticks, ticks);
        if (bytes > 0) {
          Interlocked.Add(ref slot.Bytes, bytes);
        }
        Interlocked.Increment(ref slot.Calls);
        if (ticks > slot.MaxTicks) {
          slot.MaxTicks = ticks;
        }
      }
    }

    /// <summary>The cost of one hooked call's own timing (prefix + postfix + lookup), in ms; rough.</summary>
    public static double MeasureHookCostMs() {
      var method = (MethodBase) AccessTools.Method(typeof(PerfProbes), nameof(MeasureHookCostMs));
      var slot = new Slot("calibration", Kind.ModPatched, ModSource, false);
      SlotOf[method] = slot;
      const int n = 20000;
      var sw = Stopwatch.StartNew();
      for (var i = 0; i < n; i++) {
        Prefix(out var state);
        Postfix(state, method);
      }
      SlotOf.Remove(method);
      // Harmony's own wrapper roughly doubles it.
      return 2.0 * sw.Elapsed.TotalMilliseconds / n;
    }

    private static MethodBase Implementation(Type type, Type interfaceType, string methodName) {
      try {
        var map = type.GetInterfaceMap(interfaceType);
        for (var i = 0; i < map.InterfaceMethods.Length; i++) {
          if (map.InterfaceMethods[i].Name == methodName) {
            return map.TargetMethods[i];
          }
        }
      } catch (ArgumentException) {
        // Not an implementation of that interface after all.
      }
      return null;
    }

    /// <summary>Concrete classes of the game's and the mods' assemblies (not Unity's or the runtime's).</summary>
    private static IEnumerable<Type> ComponentTypes() {
      foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
        var name = assembly.GetName().Name;
        if (name.StartsWith("Unity") || name.StartsWith("System") || name.StartsWith("Mono")
            || name.StartsWith("mscorlib") || name.StartsWith("netstandard") || name.StartsWith("0Harmony")
            || name.StartsWith("Bindito") || name.StartsWith("HarmonySharedState") || assembly.IsDynamic) {
          continue;
        }
        foreach (var type in AccessTools.GetTypesFromAssembly(assembly)) {
          if (type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters) {
            yield return type;
          }
        }
      }
    }

    private static string SourceOf(Type type) {
      var assembly = type.Assembly;
      if (assembly == typeof(PerfProbes).Assembly) {
        return ModSource;
      }
      var name = assembly.GetName().Name;
      return name.StartsWith("Timberborn.") ? GameSource : name;
    }
  }
}
