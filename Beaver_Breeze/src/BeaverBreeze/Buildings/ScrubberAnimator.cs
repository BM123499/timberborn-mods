using BeaverBreeze.Wind;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using Timberborn.TimeSystem;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// The air scrubber's rotor (node #ScrubberRotor of its model, tools/make_building_models.py): turns while the
  /// scrubber cleans, at a speed that follows its power, spinning up and down smoothly.
  /// </summary>
  internal class ScrubberAnimator : BaseComponent, IAwakableComponent, IUpdatableComponent, IFinishedStateListener {

    private const float FullSpeedDegrees = 540f;
    private const float SpinUpPerSecond = 0.5f;

    private readonly NonlinearAnimationManager _nonlinearAnimationManager;
    private BlockObject _blockObject;
    private Transform _rotor;
    private bool _searched;
    private float _speed;  // 0..1 of full speed

    public ScrubberAnimator(NonlinearAnimationManager nonlinearAnimationManager) {
      _nonlinearAnimationManager = nonlinearAnimationManager;
    }

    public void Awake() {
      _blockObject = GetComponent<BlockObject>();
      DisableComponent();
    }

    public void OnEnterFinishedState() {
      if (!_searched) {
        _searched = true;
        _rotor = ModelParts.Find(GameObject.transform, "#ScrubberRotor");
        if (_rotor == null) {
          Debug.LogWarning("[BeaverBreeze] Scrubber model: rotor not found");
        }
      }
      EnableComponent();
    }

    public void OnExitFinishedState() {
      DisableComponent();
    }

    public void Update() {
      var dt = Time.deltaTime * _nonlinearAnimationManager.SpeedMultiplier;
      var target = SmogService.Instance?.ScrubbingFraction(_blockObject) ?? 0f;
      _speed = Mathf.MoveTowards(_speed, target, SpinUpPerSecond * dt);
      if (_speed > 0f && _rotor != null) {
        _rotor.Rotate(Vector3.up, -_speed * FullSpeedDegrees * dt);
      }
    }

  }
}
