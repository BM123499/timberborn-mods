using System;
using System.Collections.Immutable;
using BeaverCurrents.Core;
using Timberborn.Persistence;
using Timberborn.SettingsSystem;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace BeaverCurrents.Settings {
  /// <summary>
  /// Where the gameplay settings (the water and water wheel sections) are kept: in the main menu the game's
  /// settings on this computer (the defaults for new games), in a game the save, in the map editor the map.
  /// </summary>
  public abstract class GameplaySettingsStore : ISettings {

    /// <summary>True in a game: the values belong to this save.</summary>
    public abstract bool PerGame { get; }

    /// <summary>What the settings screen's section headers add to say where the values are kept.</summary>
    public abstract string HeaderVariant { get; }

    public abstract int GetInt(string key, int defaultValue);
    public abstract void SetInt(string key, int value);
    public abstract bool GetBool(string key, bool defaultValue = false);
    public abstract void SetBool(string key, bool value);
    public abstract float GetFloat(string key, float defaultValue);
    public abstract void SetFloat(string key, float value);
    public abstract string GetString(string key, string defaultValue);
    public abstract void SetString(string key, string value);
    public abstract bool Has(string key);
    public abstract void Clear(string key);

    public int GetSafeInt(string key, int defaultValue) => GetInt(key, defaultValue);
    public bool GetSafeBool(string key, bool defaultValue = false) => GetBool(key, defaultValue);
    public float GetSafeFloat(string key, float defaultValue) => GetFloat(key, defaultValue);
    public string GetSafeString(string key, string defaultValue) => GetString(key, defaultValue);

    public virtual void ValidateInt(string key, ImmutableArray<int> validValues, int defaultValue) {
    }

    public virtual void ValidateString(string key, ImmutableArray<string> validValues, string defaultValue) {
    }
  }

  /// <summary>Main menu: the game's settings on this computer, the defaults for new games.</summary>
  internal sealed class GlobalGameplaySettings : GameplaySettingsStore {

    private readonly ISettings _settings;

    public GlobalGameplaySettings(ISettings settings) => _settings = settings;

    public override bool PerGame => false;
    public override string HeaderVariant => ".NewGames";
    public override int GetInt(string key, int defaultValue) => _settings.GetInt(key, defaultValue);
    public override void SetInt(string key, int value) => _settings.SetInt(key, value);
    public override bool GetBool(string key, bool defaultValue = false) => _settings.GetBool(key, defaultValue);
    public override void SetBool(string key, bool value) => _settings.SetBool(key, value);
    public override float GetFloat(string key, float defaultValue) => _settings.GetFloat(key, defaultValue);
    public override void SetFloat(string key, float value) => _settings.SetFloat(key, value);
    public override string GetString(string key, string defaultValue) => _settings.GetString(key, defaultValue);
    public override void SetString(string key, string value) => _settings.SetString(key, value);
    public override bool Has(string key) => _settings.Has(key);
    public override void Clear(string key) => _settings.Clear(key);
  }

  /// <summary>
  /// In a game: the values saved with it. A value the save does not have yet (a new game, a save from before
  /// settings were saved, a new setting) is taken from the main menu's and kept from then on, so later changes in
  /// the main menu do not change this game. Changes made in the game stay in the game.
  /// </summary>
  internal class SavedGameplaySettings : GameplaySettingsStore, ISaveableSingleton {

    private static readonly SingletonKey SettingsKey = new("BeaverCurrents.Settings");
    private static readonly ListKey<string> EntriesKey = new("Entries");

    private readonly ISettings _global;
    private readonly ISingletonLoader _singletonLoader;
    private SettingsSnapshot _snapshot;
    private bool _hadSettings;

    public SavedGameplaySettings(ISettings global, ISingletonLoader singletonLoader) {
      _global = global;
      _singletonLoader = singletonLoader;
    }

    public override bool PerGame => true;
    public override string HeaderVariant => ".ThisSave";

    /// <summary>Whether a value is written to the file.</summary>
    protected virtual bool Kept(string key) => true;

    /// <summary>Read from the save on first use (the setting owners load before or after us, whichever).</summary>
    private SettingsSnapshot Snapshot {
      get {
        if (_snapshot != null) {
          return _snapshot;
        }
        _snapshot = new SettingsSnapshot();
        try {
          if (_singletonLoader.TryGetSingleton(SettingsKey, out var loader) && loader.Has(EntriesKey)) {
            _snapshot = SettingsSnapshot.FromEntries(loader.Get(EntriesKey));
          }
        } catch (Exception e) {
          Debug.LogWarning($"[BeaverCurrents] Could not read the settings saved with this game, using the main "
                           + $"menu's: {e.Message}");
        }
        _hadSettings = _snapshot.Count > 0;
        Debug.Log($"[BeaverCurrents] Settings saved in this file: {_snapshot.Count}"
                  + (_snapshot.Count == 0 ? " (first load: starting from the main menu's)" : ""));
        return _snapshot;
      }
    }

    public void Save(ISingletonSaver singletonSaver) {
      var entries = Snapshot.ToEntries();
      // Keys hold no '=': an entry's key ends at the first one.
      entries.RemoveAll(e => !Kept(e.Substring(0, e.IndexOf('='))));
      singletonSaver.GetSingleton(SettingsKey).Set(EntriesKey, entries);
    }

    public override int GetInt(string key, int defaultValue) {
      if (!Snapshot.TryGetInt(key, out var value)) {
        value = _global.GetInt(key, defaultValue);
        Snapshot.SetInt(key, value);
      }
      return value;
    }

    public override bool GetBool(string key, bool defaultValue = false) {
      if (!Snapshot.TryGetBool(key, out var value)) {
        // A file that has settings but not this one is older than the setting: keep its water as it was. A new game
        // (no settings yet) takes the main menu's value, or the default (on).
        value = _hadSettings && key.EndsWith("." + WaterSection.SpillwaysId, StringComparison.Ordinal)
            ? false
            : _global.GetBool(key, defaultValue);
        Snapshot.SetBool(key, value);
      }
      return value;
    }

    public override float GetFloat(string key, float defaultValue) {
      if (!Snapshot.TryGetFloat(key, out var value)) {
        value = _global.GetFloat(key, defaultValue);
        Snapshot.SetFloat(key, value);
      }
      return value;
    }

    public override string GetString(string key, string defaultValue) {
      if (!Snapshot.TryGetString(key, out var value)) {
        value = _global.GetString(key, defaultValue);
        if (value != null) {
          Snapshot.SetString(key, value);
        }
      }
      return value;
    }

    public override void SetInt(string key, int value) => Snapshot.SetInt(key, value);
    public override void SetBool(string key, bool value) => Snapshot.SetBool(key, value);
    public override void SetFloat(string key, float value) => Snapshot.SetFloat(key, value);
    public override void SetString(string key, string value) => Snapshot.SetString(key, value);
    public override bool Has(string key) => Snapshot.Has(key) || _global.Has(key);
    public override void Clear(string key) => Snapshot.Remove(key);
  }

  /// <summary>
  /// In the map editor: the water settings saved with the map, so a new game on it starts with what its rivers were
  /// made for (the game reads them as it reads a save's). A map without them starts from the main menu's. The other
  /// settings (water wheels) are never written: they stay each player's own.
  /// </summary>
  internal sealed class MapGameplaySettings : SavedGameplaySettings {

    public MapGameplaySettings(ISettings global, ISingletonLoader singletonLoader)
        : base(global, singletonLoader) {
    }

    public override bool PerGame => false;
    public override string HeaderVariant => ".ThisMap";

    protected override bool Kept(string key) {
      foreach (var id in WaterSection.MapSettingIds) {
        if (key.EndsWith("." + id, StringComparison.Ordinal)) {
          return true;
        }
      }
      return false;
    }
  }
}
