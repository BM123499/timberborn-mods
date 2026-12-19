using BeaverBreeze.Wind;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using Timberborn.TimeSystem;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// The fan's moving parts (nodes of its model, tools/make_building_models.py). The head turns on its
  /// turntable to the fan's angle, the pinion on the box rolling along its teeth; while the fan blows, the
  /// rotor and the gears that drive it spin at a speed that follows its power, spinning up and down smoothly.
  /// </summary>
  internal class FanAnimator : BaseComponent, IAwakableComponent, IUpdatableComponent, IFinishedStateListener {

    private const float TurnDegreesPerSecond = 60f;
    private const float FullSpeedDegrees = 360f;  // 1 turn a second; a small windmill turns 110 deg/s in the strongest wind
    private const float SpinUpPerSecond = 0.5f;
    private const float PinionRatio = 24f / 7f;   // teeth of the turntable over the pinion's

    private readonly NonlinearAnimationManager _nonlinearAnimationManager;
    private BlockObject _blockObject;
    private FanAngle _angle;
    private Transform _head;
    private Transform _rotor;
    private Transform _gear;
    private Transform _crown;
    private Transform _pinion;
    private bool _searched;
    private float _speed;  // 0..1 of full speed
    private float _yaw;    // the head's turn from the front, degrees clockwise seen from above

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
      Turn(TargetYaw);
      EnableComponent();
    }

    public void OnExitFinishedState() {
      DisableComponent();
    }

    public void Update() {
      Turn(Mathf.MoveTowardsAngle(_yaw, TargetYaw, TurnDegreesPerSecond * Time.deltaTime));
      var dt = Time.deltaTime * _nonlinearAnimationManager.SpeedMultiplier;
      var target = FanService.Instance?.BlowingFraction(_blockObject) ?? 0f;
      _speed = Mathf.MoveTowards(_speed, target, SpinUpPerSecond * dt);
      if (_speed > 0f && _rotor != null) {
        // Clockwise seen from the front: the blades' leading edges are toward the front, so this blows forward.
        var degrees = -_speed * FullSpeedDegrees * dt;
        _rotor.Rotate(Vector3.forward, degrees);
        _gear?.Rotate(Vector3.forward, degrees);
        _crown?.Rotate(Vector3.up, degrees);
      }
    }

    // FanAngle counts counter-clockwise seen from above, Unity's yaw clockwise.
    private float TargetYaw => _angle != null ? -_angle.Angle : 0f;

    private void Turn(float yaw) {
      _yaw = yaw;
      if (_head != null) {
        _head.localRotation = Quaternion.Euler(0f, yaw, 0f);
      }
      if (_pinion != null) {
        _pinion.localRotation = Quaternion.Euler(0f, -yaw * PinionRatio, 0f);
      }
    }

    private void FindTransforms() {
      if (_searched) {
        return;
      }
      _searched = true;
      var root = GameObject.transform;
      _head = ModelParts.Find(root, "#FanHead");
      _rotor = ModelParts.Find(root, "#FanRotor");
      _gear = ModelParts.Find(root, "#FanGear");
      _crown = ModelParts.Find(root, "#FanCrown");
      _pinion = ModelParts.Find(root, "#FanPinion");
      if (_head == null || _rotor == null) {
        Debug.LogWarning("[BeaverBreeze] Fan model: head or rotor not found");
      }
    }

  }
}
