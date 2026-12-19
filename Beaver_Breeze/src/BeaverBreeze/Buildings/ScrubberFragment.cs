using BeaverBreeze.Wind;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using Timberborn.Localization;
using UnityEngine.UIElements;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// Air Scrubber panel line: whether it cleans the air and at what share of its power. Built on the game's
  /// Deteriorable fragment box (its progress bar replaced by one text label), like the chimney's.
  /// </summary>
  internal class ScrubberFragment : IEntityPanelFragment {

    private const string LocKey = "BeaverBreeze.Scrubber.";

    private readonly VisualElementLoader _visualElementLoader;
    private readonly ILoc _loc;
    private VisualElement _root;
    private Label _label;
    private BlockObject _scrubber;

    public ScrubberFragment(VisualElementLoader visualElementLoader, ILoc loc) {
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
      _scrubber = entity.GetComponent<BreezeScrubberSpec>() != null ? entity.GetComponent<BlockObject>() : null;
    }

    public void ClearFragment() {
      _scrubber = null;
      _root.ToggleDisplayStyle(false);
    }

    public void UpdateFragment() {
      if (!_scrubber || !_scrubber.IsFinished || SmogService.Instance == null) {
        _root.ToggleDisplayStyle(false);
        return;
      }
      _root.ToggleDisplayStyle(true);
      var working = SmogService.Instance.ScrubbingFraction(_scrubber);
      var (sides, intake, rate) = SmogService.Instance.ScrubbingOf(_scrubber);
      _label.text = working <= 0f ? _loc.T(LocKey + "Off")
          : sides == 0 ? _loc.T(LocKey + "Blocked")
          : string.Format(_loc.T(LocKey + "Cleaning"), sides, (working * 100f).ToString("0") + "%",
                        intake.ToString("0"), rate.ToString("0"));
    }

  }
}
