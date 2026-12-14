using System;
using System.Collections.Generic;
using System.Linq;

namespace TimberReload.Core
{
    public static class Selection
    {
        /// <summary>
        /// What a Load applies: every change a load can apply, also one put off with "Later". Leaving it out would leave
        /// that mod on old code with nothing on screen saying so.
        /// </summary>
        public static List<T> ToApply<T>(IEnumerable<T> changes, Func<T, ReloadLevel> level) =>
            changes.Where(c => level(c) == ReloadLevel.Load).ToList();
    }
}
