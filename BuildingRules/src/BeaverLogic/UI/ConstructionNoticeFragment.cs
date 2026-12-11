using System.Linq;
using BeaverLogic.Logic;
using Timberborn.BaseComponentSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using UnityEngine.UIElements;

namespace BeaverLogic.UI {

  /// <summary>Completion notice switch on an unfinished construction site's panel.</summary>
  internal sealed class ConstructionNoticeFragment : IEntityPanelFragment {
    private readonly VisualElementLoader _loader;
    private readonly Skin _skin;
    private readonly BlockText _text;
    private VisualElement _root;
    private GameButton _toggle;
    private ConstructionNotice _notice;

    public ConstructionNoticeFragment(VisualElementLoader loader, Skin skin, BlockText text) {
      _loader = loader;
      _skin = skin;
      _text = text;
    }

    public VisualElement InitializeFragment() {
      _root = _loader.LoadVisualElement("Game/EntityPanel/PowerMeterFragment");
      foreach (var child in _root.Children().ToList()) child.ToggleDisplayStyle(false);
      var content = Layout.Add(_root, Layout.Column());
      Layout.Add(content, Skin.Text(_text.T("Construction.Title"), Skin.Heading, Skin.Bold));
      _toggle = Layout.Add(content, _skin.Button("", () => {
        if (_notice) {
          _notice.SetEnabled(!_notice.NoticeEnabled);
          UpdateFragment();
        }
      }));
      _root.ToggleDisplayStyle(false);
      return _root;
    }

    public void ShowFragment(BaseComponent entity) => _notice = entity.GetComponent<ConstructionNotice>();

    public void ClearFragment() {
      _notice = null;
      _root.ToggleDisplayStyle(false);
    }

    public void UpdateFragment() {
      var show = _notice && _notice.IsUnfinished;
      _root.ToggleDisplayStyle(show);
      if (show) _toggle.Text = _text.T(_notice.NoticeEnabled ? "Construction.TurnOff" : "Construction.TurnOn");
    }
  }
}
