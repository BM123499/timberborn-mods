using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace TimberReload.Core
{
    public static class PatchRemover
    {
        /// <summary>Removes every Harmony patch whose method lives in <paramref name="owner"/>; returns how many.</summary>
        public static int RemoveAll(Assembly owner)
        {
            var removed = 0;
            foreach (var target in Harmony.GetAllPatchedMethods().ToList())
            {
                var info = Harmony.GetPatchInfo(target);
                if (info == null)
                {
                    continue;
                }

                var patches = info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
                    .Where(p => p.PatchMethod.DeclaringType?.Assembly == owner)
                    .ToList();
                foreach (var patch in patches)
                {
                    new Harmony(patch.owner).Unpatch(target, patch.PatchMethod);
                    removed++;
                }
            }

            return removed;
        }
    }
}
