using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// Finds the game method a patch targets by name (most are internal or private), warning once in the log with
  /// what goes missing when the game changed it. Patches keep it in a static field and skip themselves if null:
  /// <c>Prepare() => Target != null</c>, <c>TargetMethod() => Target</c>.
  /// </summary>
  internal static class PatchTarget {

    public static MethodBase Find(string typeName, string method, string whenMissing, Type[] parameters = null) {
      var type = AccessTools.TypeByName(typeName);
      return Find(type, method, whenMissing, parameters, typeName);
    }

    public static MethodBase Find(Type type, string method, string whenMissing, Type[] parameters = null,
                                  string typeName = null) {
      var found = type == null ? null : AccessTools.Method(type, method, parameters);
      if (found == null) {
        Debug.LogWarning($"[BeaverBreeze] {typeName ?? type?.FullName}.{method} not found: {whenMissing}");
      }
      return found;
    }
  }

  /// <summary>Transpiler step shared by the wind getter patches.</summary>
  internal static class GetterReplacer {

    /// <summary>
    /// Replaces each call of <paramref name="getter"/> (an instance getter, the object on the stack) with
    /// <c>replacement(object, this)</c>: it pushes the patched method's `this` and calls the static replacement,
    /// keeping the call's labels. Logs how many reads were replaced.
    /// </summary>
    public static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> instructions, MethodBase original,
                                                       MethodInfo getter, MethodInfo replacement) {
      var replaced = 0;
      foreach (var instruction in instructions) {
        if (instruction.Calls(getter)) {
          yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
          yield return new CodeInstruction(OpCodes.Call, replacement);
          replaced++;
        } else {
          yield return instruction;
        }
      }
      Debug.Log($"[BeaverBreeze] Patched {original.DeclaringType?.Name}.{original.Name}: "
                + $"{replaced} {getter.Name.Replace("get_", "")} read(s) replaced");
    }
  }
}
