using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace TimberReload.Core
{
    /// <summary>The copies a newer build has replaced, and hiding them from scans of all loaded assemblies.</summary>
    public static class Retired
    {
        private static readonly HashSet<Assembly> Copies = new HashSet<Assembly>();

        public static void Add(Assembly copy) => Copies.Add(copy);

        /// <summary>Shows a copy again: one that was hidden until its reload was committed.</summary>
        public static void Restore(Assembly copy) => Copies.Remove(copy);

        public static bool Contains(Assembly copy) => Copies.Contains(copy);

        public static Assembly[] LiveAssemblies(AppDomain domain) =>
            domain.GetAssemblies().Where(a => !Copies.Contains(a)).ToArray();

        /// <summary>Makes <paramref name="scan"/> see only the live assemblies.</summary>
        public static void FilterScan(Harmony harmony, MethodBase scan) =>
            harmony.Patch(scan, transpiler: new HarmonyMethod(typeof(Retired), nameof(UseLiveAssemblies)));

        private static IEnumerable<CodeInstruction> UseLiveAssemblies(IEnumerable<CodeInstruction> instructions)
        {
            var all = typeof(AppDomain).GetMethod(nameof(AppDomain.GetAssemblies), Type.EmptyTypes);
            var live = typeof(Retired).GetMethod(nameof(LiveAssemblies));
            var code = instructions.ToList();
            var replaced = 0;
            foreach (var instruction in code)
            {
                if (!instruction.Calls(all))
                {
                    continue;
                }

                instruction.opcode = OpCodes.Call;
                instruction.operand = live;
                replaced++;
            }

            if (replaced == 0)
            {
                throw new InvalidOperationException("No AppDomain.GetAssemblies call to filter: the game has changed.");
            }

            return code;
        }
    }
}
