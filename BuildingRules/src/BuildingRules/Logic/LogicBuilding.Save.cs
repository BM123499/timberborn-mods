using System;
using System.Linq;
using BuildingRules.Core.Blocks;
using Timberborn.Persistence;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace BuildingRules.Logic {

  // Saving, loading (with the first saves' format) and copy-settings.
  public partial class LogicBuilding {
    private static readonly ComponentKey Key = new("BuildingRules.Program");
    private static readonly PropertyKey<string> ProgramKey = new("Program");
    private static readonly PropertyKey<bool> EnabledKey = new("Enabled");
    private static readonly PropertyKey<bool> ModOutputKey = new("ModOutput");
    private static readonly PropertyKey<string> LastSetKey = new("LastSet");
    private static readonly PropertyKey<string> SettingsKey = new("Settings");
    private static readonly PropertyKey<string> VariablesKey = new("Variables");
    private static readonly PropertyKey<int> FinishedBatchesKey = new("FinishedBatches");

    /// <summary>The "paused" state of the first saves' recipe programs (now a "works" action).</summary>
    private const string OldPausedState = "paused";

    public void Save(IEntitySaver entitySaver) {
      // Every path and levee has one of these: save nothing until there is something to keep.
      if (_bare && Rules.IsEmpty && _unreadableProgram == null) return;
      var saver = entitySaver.GetComponent(Key);
      if (IsSignalProducer) saver.Set(ModOutputKey, UsesModOutput);
      if (_unreadableProgram != null) {
        saver.Set(ProgramKey, _unreadableProgram);
        saver.Set(EnabledKey, _unreadableEnabled);
        if (_unreadableSettings != null) saver.Set(SettingsKey, _unreadableSettings);
        if (_unreadableVariables != null) saver.Set(VariablesKey, _unreadableVariables);
        if (_unreadableLastSet != null) saver.Set(LastSetKey, _unreadableLastSet);
        return;
      }
      saver.Set(ProgramKey, RuleText.Write(Rules));
      saver.Set(EnabledKey, LogicOn);
      saver.Set(FinishedBatchesKey, _finishedBatches);
      var runs = _runs.Where(p => p.Value.LastSet != null || p.Value.Stopped)
          .Select(p => $"{Uri.EscapeDataString(p.Key)}|{(p.Value.LastSet == null ? "" : "=" + Uri.EscapeDataString(p.Value.LastSet))}|{(p.Value.Stopped ? 1 : 0)}");
      saver.Set(SettingsKey, string.Join("\n", runs));
      // Variables: "v|name|value" (this building's) and "g|name|value" (what it gives a global one).
      var variables = _locals.Select(p => ("v", p.Key, p.Value))
          .Concat(_services.Globals.NamesOf(this).Select(n => ("g", n, _services.Globals.TryGet(n, this, out var v) ? v : 0f)))
          .Select(t => $"{t.Item1}|{Uri.EscapeDataString(t.Item2)}|{t.Item3.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}");
      saver.Set(VariablesKey, string.Join("\n", variables));
    }

    public void Load(IEntityLoader entityLoader) {
      if (!entityLoader.TryGetComponent(Key, out var loader)) {
        return;
      }
      UsesModOutput = IsSignalProducer && loader.Has(ModOutputKey) && loader.Get(ModOutputKey);
      _finishedBatches = loader.Has(FinishedBatchesKey) ? loader.Get(FinishedBatchesKey) : 0;
      if (loader.Has(ProgramKey)) {
        var text = loader.Get(ProgramKey);
        if (!RuleText.TryRead(text, out var rules, FirstSaveSetting)) {
          _unreadableProgram = text;
          _unreadableSettings = loader.Has(SettingsKey) ? loader.Get(SettingsKey) : null;
          _unreadableVariables = loader.Has(VariablesKey) ? loader.Get(VariablesKey) : null;
          _unreadableLastSet = loader.Has(LastSetKey) ? loader.Get(LastSetKey) : null;
          _unreadableEnabled = loader.Has(EnabledKey) && loader.Get(EnabledKey);
          LogicOn = false;
          UpdateSchedule();
          Debug.LogWarning($"[BuildingRules] {DisplayName} has logic this version can't read; its saved program is preserved.");
          return;
        }
        Rules = Supported(rules);
        Prepare();
      }
      LogicOn = loader.Has(EnabledKey) && loader.Get(EnabledKey);
      if (IsSignalProducer) {
        UsesModOutput &= LogicOn;
        LogicOn = UsesModOutput;
      }
      UpdateSchedule();
      _runs.Clear();
      if (loader.Has(SettingsKey)) {
        foreach (var line in loader.Get(SettingsKey).Split('\n')) {
          var parts = line.Split('|');
          if (parts.Length == 3) {
            _runs[Uri.UnescapeDataString(parts[0])] = new SettingRun {
                LastSet = parts[1].Length == 0 ? null : Uri.UnescapeDataString(parts[1].Substring(1)),
                Stopped = parts[2] == "1",
            };
          }
        }
      } else if (loader.Has(LastSetKey) && Rules.UsedSettings().FirstOrDefault(s => s != Settings.Works) is { } setting) {
        var lastSet = loader.Get(LastSetKey);
        _runs[setting] = new SettingRun { LastSet = lastSet == OldPausedState ? null : lastSet };
      }
      _locals.Clear();
      if (loader.Has(VariablesKey)) {
        foreach (var line in loader.Get(VariablesKey).Split('\n')) {
          var parts = line.Split('|');
          if (parts.Length != 3 || !float.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                  System.Globalization.CultureInfo.InvariantCulture, out var value)) {
            continue;
          }
          var name = Uri.UnescapeDataString(parts[1]);
          if (parts[0] == "g") {
            _services.Globals.Set(name, this, value);
          } else if (parts[0] == "v") {
            _locals[name] = value;
          }
        }
      }
    }

    /// <summary>
    /// The first saves had one program: "works when…", or the building's one several-state setting, whose
    /// "paused" rows are dropped ("works" does that now).
    /// </summary>
    private string FirstSaveSetting(BlockProgram program) {
      if (program.Mode == ProgramMode.WorksWhen) {
        return CanPause ? Settings.Works : null;
      }
      program.Rows.RemoveAll(r => r.State == OldPausedState);
      var setting = _targets.Keys.FirstOrDefault(s => s is Settings.Recipe or Settings.Gate or Settings.Floodgate);
      if (setting != null && program.Otherwise == OldPausedState) {
        program.Otherwise = Current(setting);
      }
      return setting;
    }

    public void DuplicateFrom(LogicBuilding source) {
      UsesModOutput = IsSignalProducer && source.UsesModOutput;
      // The rules, not the values: its variables start again.
      _locals.Clear();
      _finishedBatches = 0;
      _services.Globals.RemoveAll(this);
      SetProgram(RuleText.Copy(source.Rules), source.LogicOn);
      if (IsSignalProducer && !UsesModOutput && !IsSite) AutomationControl.RestoreNative(_output);
    }
  }

}
