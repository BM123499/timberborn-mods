using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// Finds the game method a patch targets by name (most are internal or private), warning once in the log with
  /// what goes missing when the game changed it. Patches keep it in a static field and skip themselves if null:
  /// <c>Prepare() => Target != null</c>, <c>TargetMethod() => Target</c>.
  /// </summary>
  internal static class PatchTarget {

    public static MethodBase Find(string typeName, string method, string whenMissing, Type[] parameters = null) {
      var type = AccessTools.TypeByName(typeName);
      var found = type == null ? null : AccessTools.Method(type, method, parameters);
      if (found == null) {
        Debug.LogWarning($"[BeaverCurrents] {typeName}.{method} not found: {whenMissing}");
      }
      return found;
    }
  }
}
