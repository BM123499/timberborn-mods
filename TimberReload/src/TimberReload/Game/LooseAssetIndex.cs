using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Timberborn.AssetSystem;
using Timberborn.BlueprintSystem;
using Timberborn.SingletonSystem;
using UnityEngine;

namespace TimberReload.Game
{
    /// <summary>The loose-file providers keep their path indexes when the game resets its asset cache.</summary>
    internal sealed class LooseAssetIndex
    {
        private const string ProviderType = "Timberborn.ModdingAssets.ModSystemFileProvider`1";
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly List<(IAssetProvider provider, ILoadableSingleton scanner, IDictionary paths)> _providers;

        private LooseAssetIndex(List<(IAssetProvider, ILoadableSingleton, IDictionary)> providers, bool indexesLocales)
        {
            _providers = providers;
            IndexesLocales = indexesLocales;
        }

        public bool IndexesLocales { get; }

        public static LooseAssetIndex TryCreate(IAssetLoader loader)
        {
            if (!(loader is AssetLoader) || !(typeof(AssetLoader).GetField("_assetProviders", PrivateInstance)
                    ?.GetValue(loader) is IEnumerable<IAssetProvider> providers))
            {
                return null;
            }

            var loose = new List<(IAssetProvider, ILoadableSingleton, IDictionary)>();
            var requiredTypes = new HashSet<Type> { typeof(BlueprintAsset), typeof(Sprite), typeof(Texture2D), typeof(BinaryData) };
            var indexesLocales = false;
            foreach (var provider in providers)
            {
                var type = provider.GetType();
                if (!type.IsGenericType || type.GetGenericTypeDefinition().FullName != ProviderType)
                {
                    continue;
                }

                if (!(provider is ILoadableSingleton scanner) || !(type.GetField("_filePaths", PrivateInstance)
                        ?.GetValue(provider) is IDictionary paths) || paths.IsReadOnly || paths.IsFixedSize)
                {
                    return null;
                }

                loose.Add((provider, scanner, paths));
                var assetType = type.GetGenericArguments()[0];
                requiredTypes.Remove(assetType);
                indexesLocales |= assetType == typeof(TextAsset);
            }

            return requiredTypes.Count == 0 ? new LooseAssetIndex(loose, indexesLocales) : null;
        }

        public void Refresh()
        {
            var backups = new List<(IDictionary paths, List<DictionaryEntry> entries)>();
            foreach (var (_, _, paths) in _providers)
            {
                var entries = new List<DictionaryEntry>(paths.Count);
                foreach (DictionaryEntry entry in paths)
                {
                    entries.Add(entry);
                }

                backups.Add((paths, entries));
            }

            try
            {
                foreach (var (provider, scanner, paths) in _providers)
                {
                    paths.Clear();
                    // The stock scanner respects the enabled mod order and each asset converter's file rules.
                    scanner.Load();
                    provider.Reset();
                }
            }
            catch
            {
                foreach (var (paths, entries) in backups)
                {
                    paths.Clear();
                    foreach (var entry in entries)
                    {
                        paths.Add(entry.Key, entry.Value);
                    }
                }

                throw;
            }
        }
    }
}
