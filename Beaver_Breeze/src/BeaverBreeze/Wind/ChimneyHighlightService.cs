using System.Collections.Generic;
using BeaverBreeze.Buildings;
using Timberborn.BlockSystem;
using Timberborn.SelectionSystem;
using Timberborn.SingletonSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Shows which buildings use a Tall Chimney, as the game does for a power network: selecting a chimney
  /// highlights the industry venting through it (selecting the industry itself highlights nothing). Uses its
  /// own Highlighter (the game binds it per user), so it does not clear or get cleared by the power-network
  /// highlight. Links come from SmogService (rebuilt with the
  /// smog sources), so the highlight follows building or demolishing next to the selection.
  /// </summary>
  internal class ChimneyHighlightService : ILoadableSingleton, ILateUpdatableSingleton {

    private static readonly Color HighlightColor = new(0.85f, 0.62f, 0.4f);  // warm smoke brown

    private readonly Highlighter _highlighter;
    private readonly EventBus _eventBus;
    private readonly EntitySelectionService _entitySelectionService;
    private readonly SmogService _smogService;
    private BlockObject _selected;
    private int _shownVersion = -1;
    private bool _anyShown;

    public ChimneyHighlightService(Highlighter highlighter, EventBus eventBus,
                                   EntitySelectionService entitySelectionService, SmogService smogService) {
      _highlighter = highlighter;
      _eventBus = eventBus;
      _entitySelectionService = entitySelectionService;
      _smogService = smogService;
    }

    public void Load() {
      _eventBus.Register(this);
    }

    [OnEvent]
    public void OnSelectableObjectSelected(SelectableObjectSelectedEvent e) {
      var selected = _entitySelectionService.SelectedObject;
      _selected = selected ? selected.GetComponent<BlockObject>() : null;
      _shownVersion = -1;
    }

    [OnEvent]
    public void OnSelectableObjectUnselected(SelectableObjectUnselectedEvent e) {
      _selected = null;
      Clear();
    }

    public void LateUpdateSingleton() {
      if (!_selected) {
        _selected = null;
        Clear();
        return;
      }
      if (_shownVersion == _smogService.LinksVersion) {
        return;
      }
      _shownVersion = _smogService.LinksVersion;
      Clear();
      foreach (var building in Linked(_selected)) {
        if (building && building != _selected) {
          _highlighter.HighlightSecondary(building, HighlightColor);
          _anyShown = true;
        }
      }
    }

    /// <summary>The industry venting through the selected chimney (nothing if a chimney is not selected).</summary>
    private IEnumerable<BlockObject> Linked(BlockObject selected) {
      if (selected.GetComponent<BreezeChimneySpec>() == null) {
        yield break;
      }
      foreach (var emitter in _smogService.VentedThrough(selected)) {
        yield return emitter;
      }
    }

    private void Clear() {
      if (_anyShown) {
        _highlighter.UnhighlightAllSecondary();
        _anyShown = false;
      }
    }
  }
}
