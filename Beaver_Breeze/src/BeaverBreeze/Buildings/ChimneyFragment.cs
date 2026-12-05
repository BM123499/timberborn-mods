using System.Linq;
using BeaverBreeze.Wind;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using Timberborn.EntitySystem;
using Timberborn.Localization;
using UnityEngine.UIElements;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// Tall Chimney panel line: which industry buildings vent their smog through it. Built on the game's
  /// Deteriorable fragment box (its progress bar replaced by one text label).
  /// </summary>
  internal class ChimneyFragment : IEntityPanelFragment {

    private const string LocKey = "BeaverBreeze.Chimney.";

    private readonly VisualElementLoader _visualElementLoader;
    private readonly ILoc _loc;
    private VisualElement _root;
    private Label _label;
    private BlockObject _chimney;
    private int _shownLinks = -1;  // SmogService.LinksVersion of the text shown

    public ChimneyFragment(VisualElementLoader visualElementLoader, ILoc loc) {
      _visualElementLoader = visualElementLoader;
      _loc = loc;
    }

    public VisualElement InitializeFragment() {
      _root = _visualElementLoader.LoadVisualElement("Game/EntityPanel/DeteriorableFragment");
      var bar = _root.Q("ProgressBar");
      _label = new Label();
      _label.AddToClassList("entity-panel__text");
      if (bar != null) {
        bar.parent.Insert(bar.parent.IndexOf(bar), _label);
        bar.RemoveFromHierarchy();
      } else {
        _root.Add(_label);
      }
      _root.ToggleDisplayStyle(false);
      return _root;
    }

    public void ShowFragment(BaseComponent entity) {
      _chimney = entity.GetComponent<BreezeChimneySpec>() != null ? entity.GetComponent<BlockObject>() : null;
      _shownLinks = -1;
    }

    public void ClearFragment() {
      _chimney = null;
      _root.ToggleDisplayStyle(false);
    }

    public void UpdateFragment() {
      if (!_chimney || !_chimney.IsFinished || SmogService.Instance == null) {
        _root.ToggleDisplayStyle(false);
        return;
      }
      _root.ToggleDisplayStyle(true);
      if (SmogService.Instance.LinksVersion == _shownLinks) {
        return;
      }
      _shownLinks = SmogService.Instance.LinksVersion;
      var vented = SmogService.Instance.VentedThrough(_chimney);
      _label.text = vented.Count == 0
          ? _loc.T(LocKey + "None")
          : _loc.T(LocKey + "Connected", string.Join(", ", vented.Where(b => b).Select(Name)));
    }

    private static string Name(BlockObject blockObject) =>
        blockObject.TryGetComponent<LabeledEntity>(out var label) ? label.DisplayName : blockObject.Name;

  }
}
