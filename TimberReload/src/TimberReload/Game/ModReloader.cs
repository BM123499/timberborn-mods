using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Timberborn.ModManagerScene;
using Timberborn.Modding;
using TimberReload.Core;
using UnityEngine;

namespace TimberReload.Game
{
    /// <summary>A mod's new DLLs, loaded but hidden from the game until committed.</summary>
    internal sealed class PreparedReload
    {
        public Mod Mod;
        public List<Assembly> Old = new List<Assembly>();
        public List<Assembly> New = new List<Assembly>();
    }

    internal static class ModReloader
    {
        private static ushort _revision = 61000;
        private static PreparedReload _pending;

        /// <summary>False when the game's scans couldn't be filtered: a reload would then load everything twice.</summary>
        public static bool Ready { get; set; }

        public static PreparedReload Prepare(Mod mod)
        {
            var reload = new PreparedReload { Mod = mod };
            foreach (var file in mod.ModDirectory.Directory.GetFiles("*.dll", SearchOption.AllDirectories))
            {
                var name = Path.GetFileNameWithoutExtension(file.Name);
                var old = Retired.LiveAssemblies(AppDomain.CurrentDomain).Where(a => a.GetName().Name == name).ToList();
                var copy = Assembly.Load(VersionStamp.Stamp(File.ReadAllBytes(file.FullName), ++_revision));
                Debug.Log($"{Log.Prefix} {name}: loaded {copy.GetName().Version}, replacing "
                    + $"{string.Join(", ", old.Select(a => a.GetName().Version))}; same assembly as a loaded one: "
                    + old.Any(a => ReferenceEquals(a, copy)));
                if (old.Contains(copy))
                {
                    throw new InvalidOperationException($"The runtime gave back the loaded {name} instead of the new one.");
                }

                Retired.Add(copy);
                copy.GetTypes();
                reload.Old.AddRange(old);
                reload.New.Add(copy);
            }

            return reload;
        }

        public static void SetPending(PreparedReload reload) => _pending = reload;

        /// <summary>Prefix of the game's configurator install: the old scene has stopped, the scan is next.</summary>
        public static void CommitPending()
        {
            var reload = _pending;
            if (reload == null)
            {
                return;
            }

            _pending = null;
            try
            {
                Commit(reload);
            }
            catch (Exception e)
            {
                Debug.LogError($"{Log.Prefix} {reload.Mod.Manifest.Id}: the reload failed partway, restart the game.\n{e}");
            }
        }

        private static void Commit(PreparedReload reload)
        {
            var removed = 0;
            foreach (var old in reload.Old)
            {
                Retired.Add(old);
                removed += PatchRemover.RemoveAll(old);
            }

            var environment = new Environment(reload.Mod);
            var started = 0;
            foreach (var copy in reload.New)
            {
                Retired.Restore(copy);
                foreach (var type in copy.GetTypes().Where(IsModStarter))
                {
                    ((IModStarter)Activator.CreateInstance(type)).StartMod(environment);
                    started++;
                }
            }

            Debug.Log($"{Log.Prefix} {reload.Mod.Manifest.Id}: committed, {removed} old patches removed, "
                + $"{started} starters run.");
            foreach (var name in reload.New.Select(a => a.GetName().Name))
            {
                // What the game's scans will see: more than one means the old copy still runs beside the new one.
                var live = Retired.LiveAssemblies(AppDomain.CurrentDomain).Count(a => a.GetName().Name == name);
                Debug.Log($"{Log.Prefix} {name}: {live} live copies (expected 1).");
            }
        }

        private static bool IsModStarter(Type type) =>
            typeof(IModStarter).IsAssignableFrom(type) && !type.IsAbstract
            && type.GetConstructor(Type.EmptyTypes) != null;

        // The game's own ModEnvironment is internal.
        private sealed class Environment : IModEnvironment
        {
            public Environment(Mod mod)
            {
                ModPath = mod.ModDirectory.Directory.FullName;
                OriginPath = mod.ModDirectory.OriginPath;
            }

            public string ModPath { get; }
            public string OriginPath { get; }
        }
    }
}
