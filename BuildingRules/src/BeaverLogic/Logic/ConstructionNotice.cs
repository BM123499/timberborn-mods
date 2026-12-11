using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.EntitySystem;
using Timberborn.Localization;
using Timberborn.Persistence;
using Timberborn.StatusSystem;
using Timberborn.WorldPersistence;

namespace BeaverLogic.Logic {

  /// <summary>One optional alert when an unfinished construction site becomes finished.</summary>
  public sealed class ConstructionNotice : BaseComponent, IAwakableComponent, IInitializableEntity,
      IUnfinishedStateListener, IFinishedStateListener, IDeletableEntity, IPersistentEntity {
    private static readonly ComponentKey Key = new("BeaverLogic.ConstructionNotice");
    private static readonly PropertyKey<bool> EnabledKey = new("Enabled");
    private readonly ILoc _loc;
    private BlockObject _block;
    private StatusToggle _status;
    private bool _wasUnfinished;

    public bool NoticeEnabled { get; private set; }
    public bool IsUnfinished => _block && !_block.IsFinished;

    public ConstructionNotice(ILoc loc) => _loc = loc;

    public void Awake() {
      _block = GetComponent<BlockObject>();
      var text = _loc.T("BeaverLogic.Status.ConstructionComplete");
      _status = StatusToggle.CreateNormalStatusWithAlertAndFloatingIcon("WellbeingHighscore", text, text);
    }

    public void InitializeEntity() => GetComponent<StatusSubject>().RegisterStatus(_status);

    public void OnEnterUnfinishedState() => _wasUnfinished = true;
    public void OnExitUnfinishedState() { }

    public void OnEnterFinishedState() {
      if (_wasUnfinished && NoticeEnabled) {
        NoticeEnabled = false;
        _status.Activate();
      }
      _wasUnfinished = false;
    }

    public void OnExitFinishedState() => _status.Deactivate();
    public void DeleteEntity() => _status.Deactivate();

    public void SetEnabled(bool enabled) {
      if (IsUnfinished) NoticeEnabled = enabled;
    }

    public void Save(IEntitySaver entitySaver) => entitySaver.GetComponent(Key).Set(EnabledKey, NoticeEnabled);

    public void Load(IEntityLoader entityLoader) {
      NoticeEnabled = entityLoader.TryGetComponent(Key, out var loader) && loader.Has(EnabledKey) && loader.Get(EnabledKey);
    }
  }
}
