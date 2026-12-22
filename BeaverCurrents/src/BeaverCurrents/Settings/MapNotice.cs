using Timberborn.CoreUI;
using Timberborn.Localization;
using Timberborn.SettingsSystem;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverCurrents.Settings {
  /// <summary>
  /// A message the first time a save is played with the mod (a new game, or an older save loaded with it): maps were
  /// made for the game's own water, so some may need the mod's settings changed. Shown once per save (a flag in the
  /// save's settings, kept once the game is saved), and never again on this computer after "Don't show again".
  /// Shown on the first frame after loading, when the game's UI is up.
  /// </summary>
  internal class MapNotice : IUpdatableSingleton {

    private const string LocKey = "BeaverCurrents.MapNotice.";
    private const string ShownKey = "BeaverCurrents.MapNoticeShown";
    private const string NeverKey = "BeaverCurrents.MapNoticeNever";

    private readonly GameplaySettingsStore _store;
    private readonly ISettings _global;
    private readonly DialogBoxShower _dialogBoxShower;
    private readonly ILoc _loc;
    private bool _done;

    public MapNotice(GameplaySettingsStore store, ISettings global, DialogBoxShower dialogBoxShower, ILoc loc) {
      _store = store;
      _global = global;
      _dialogBoxShower = dialogBoxShower;
      _loc = loc;
    }

    public void UpdateSingleton() {
      if (_done) {
        return;
      }
      _done = true;
      if (_global.GetBool(NeverKey, false) || _store.GetBool(ShownKey, false)) {
        return;
      }
      _store.SetBool(ShownKey, true);
      var box = _dialogBoxShower.Create()
          .SetMessage(_loc.T(LocKey + "Message"))
          .SetConfirmButton(() => { }, _loc.T(LocKey + "Ok"))
          .SetCancelButton(() => _global.SetBool(NeverKey, true), _loc.T(LocKey + "Never"))
          .Show();
      AddTitle(box.GetPanel(), _loc.T(LocKey + "Title"));
    }

    /// <summary>
    /// The game's dialog box has no title: a label above the message, with the message's style classes (the game's
    /// font and colour), bold, larger and centred.
    /// </summary>
    private static void AddTitle(VisualElement panel, string text) {
      var message = panel?.Q<Label>("Message");
      if (message?.parent == null) {
        return;
      }
      var title = new Label(text);
      foreach (var c in message.GetClasses()) {
        title.AddToClassList(c);
      }
      title.style.unityTextAlign = TextAnchor.MiddleCenter;
      title.style.unityFontStyleAndWeight = FontStyle.Bold;
      title.style.fontSize = 22;
      title.style.marginBottom = 12;
      message.parent.Insert(message.parent.IndexOf(message), title);
    }
  }
}
