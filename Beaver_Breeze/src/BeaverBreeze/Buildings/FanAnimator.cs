using BeaverBreeze.Wind;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using Timberborn.TimeSystem;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// The fan's moving parts. Spins the rotor and the drive shaft of the reused windmill head while the fan
  /// blows, at a speed that follows its power, spinning up and down smoothly, and turns the head to the fan's
  /// angle (the vanilla WindRotationAnimator follows the weather's wind instead). The blades spin faster
  /// than a windmill's, so a running fan reads as driven. The parts are looked up in the Head copy of the
  /// model (FanModel); the Base copy only shows the box.
  /// </summary>
  internal class FanAnimator : BaseComponent, IAwakableComponent, IUpdatableComponent, IFinishedStateListener {

    private const string RotorName = "#SmallRotorMIsc";
    private const string TowerName = "#SmallBaseMIsc";
    private const string DriveShaftName = "#SmallShaftMIsc";
    private const float TurnDegreesPerSecond = 60f;
    private const float FullSpeedDegrees = 360f;  // 1 turn a second; a small windmill turns 110 deg/s in the strongest wind
    private const float SpinUpPerSecond = 0.5f;

    private readonly NonlinearAnimationManager _nonlinearAnimationManager;
    private BlockObject _blockObject;
    private FanAngle _angle;
    private Transform _rotor;
    private Transform _tower;
    private Transform _driveShaft;
    private bool _searched;
    private float _speed;  // 0..1 of full speed

    public FanAnimator(NonlinearAnimationManager nonlinearAnimationManager) {
      _nonlinearAnimationManager = nonlinearAnimationManager;
    }

    public void Awake() {
      _blockObject = GetComponent<BlockObject>();
      _angle = GetComponent<FanAngle>();
      DisableComponent();
    }

    public void OnEnterFinishedState() {
      FindTransforms();
      if (_tower != null) {
        _tower.rotation = TargetTowerRotation();
      }
      EnableComponent();
    }

    public void OnExitFinishedState() {
      DisableComponent();
    }

    public void Update() {
      FindTransforms();
      var dt = Time.deltaTime * _nonlinearAnimationManager.SpeedMultiplier;
      if (_tower != null) {
        _tower.rotation = Quaternion.RotateTowards(_tower.rotation, TargetTowerRotation(),
                                                   TurnDegreesPerSecond * Time.deltaTime);
      }
      var target = FanService.Instance?.BlowingFraction(_blockObject) ?? 0f;
      _speed = Mathf.MoveTowards(_speed, target, SpinUpPerSecond * dt);
      if (_speed > 0f) {
        // Backward compared with a windmill: the blades are pitched to be turned by wind on their side, so
        // spinning them the windmill's way pushes air toward the tower; the other way pushes it out the
        // blade side, into the jet (the blades face the jet).
        var degrees = -_speed * FullSpeedDegrees * dt;
        _rotor?.Rotate(Vector3.forward, degrees);
        _driveShaft?.Rotate(Vector3.up, degrees);
      }
    }

    private void FindTransforms() {
      if (_searched) {
        return;
      }
      _searched = true;
      var head = GetComponent<FanModel>()?.Head;
      if (head == null) {
        return;
      }
      foreach (var t in head.GetComponentsInChildren<Transform>(true)) {
        if (t.name == RotorName) {
          _rotor = t;
        } else if (t.name == TowerName) {
          _tower = t;
        } else if (t.name == DriveShaftName) {
          _driveShaft = t;
        }
      }
    }

    /// <summary>
    /// The blades face the jet's side. A vanilla windmill turns its blades toward where the wind comes from
    /// (same formula as WindRotationAnimator, with the grid direction turned back into the game's wind
    /// direction), so the head is turned as for a wind blowing against the jet.
    /// </summary>
    private Quaternion TargetTowerRotation() {
      var jet = _angle != null ? _angle.Direction : FanAngle.DirectionOf(_blockObject, 0f);
      // Grid direction -> the game's WindDirection (divide by DirectionToFlow, whose parts are +-1), negated: the
      // wind blows against the jet.
      var toFlow = WindFieldService.DirectionToFlow;
      var windDirection = -new Vector2(jet.x / toFlow.x, jet.y / toFlow.y);
      return Quaternion.Euler(0f, Vector2.SignedAngle(Vector2.down, windDirection), 0f);
    }

  }
}
