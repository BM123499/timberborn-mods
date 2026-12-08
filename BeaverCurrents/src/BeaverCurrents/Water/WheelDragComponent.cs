using System;
using System.Collections.Generic;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.EntitySystem;
using Timberborn.MechanicalSystem;
using Timberborn.PowerGeneration;
using Timberborn.TickSystem;
using Timberborn.WaterBuildings;
using Timberborn.WaterObjects;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverCurrents.Water {
  /// <summary>
  /// Added to every water wheel (decorator on the game's WaterPoweredGenerator); makes the wheel hold the water back.
  /// Each tick, while the wheel is built:
  /// 1. reads the water on the wheel's tiles (the game's own list, so it follows orientation and moves);
  /// 2. turns its speed into the wheel's Betz head loss (<see cref="WheelBetz.HeadLoss"/>) at the "Loading"
  ///    setting, on the share of the water the paddles reach (half the building's height);
  /// 3. scales it by <see cref="LoadShare"/> (at the torque limit the wheel takes less, and holds back less) and by
  ///    <see cref="DemandShare"/> (it takes only the power its network uses);
  /// 4. writes it, split over the faces along the wheel's water, onto its 3-tile footprint in
  ///    <see cref="WheelDragMap"/>.
  /// A flooded wheel, or one with drag off, holds nothing back.
  /// After the game's generator update it also cuts the wheel's power output to its network's demand
  /// (<see cref="FollowDemand"/>, called by WheelOutputPatch).
  /// </summary>
  internal class WheelDragComponent : TickableComponent, IAwakableComponent, IFinishedStateListener,
                                      IDeletableEntity {

    private readonly WheelDragMap _map;
    private readonly CurrentsSettings _settings;
    private readonly IThreadSafeWaterMap _waterMap;
    private readonly WheelDemandService _demand;
    private readonly List<Vector3Int> _grounded = new();
    private readonly List<Vector3Int> _footprint = new();
    private Vector2 _direction;
    private WaterPoweredGenerator _generator;
    private MechanicalNode _node;
    private WheelMinTorque _minTorque;
    private int _nominalOutput;
    private FloodableObject _floodable;
    private float _paddleHeight = WheelBetz.DefaultPaddleHeight;
    private float _radius = WheelBetz.RadiusFor(3);

    /// <summary>Speed of the water on the wheel's tiles (m/s), last tick.</summary>
    public float Speed { get; private set; }

    /// <summary>Height of water on the paddles (m, average over the wheel's tiles), last tick.</summary>
    public float WetHeight { get; private set; }

    /// <summary>The paddles' share of the water column (0..1), last tick.</summary>
    public float WetShare { get; private set; }

    /// <summary>
    /// The power the wheel gives under the torque limit, as a share of its power at the set loading at the same water
    /// (0..1, 1 below the limit), last tick.
    /// </summary>
    public float LoadShare { get; private set; } = 1f;

    /// <summary>
    /// The share of what its water gives that the wheel's network uses (0..1; 1 with "Follow demand" off), last
    /// generator update.
    /// </summary>
    public float DemandShare { get; private set; } = 1f;

    /// <summary>The game's output multiplier for the wheel before the demand cut: what its water gives.</summary>
    public float AvailableMultiplier { get; private set; }

    /// <summary>What the wheel's water gives (hp), before the demand cut.</summary>
    public float AvailableOutput => _nominalOutput * AvailableMultiplier;

    /// <summary>
    /// The least share the wheel gives, used or not: the higher of the "Minimum output" setting and its own
    /// "Minimum output" in its panel (<see cref="WheelMinTorque"/>).
    /// </summary>
    public float MinimumShare => Math.Max(_settings.WheelMinOutput, _minTorque != null ? _minTorque.Share : 0f);

    /// <summary>
    /// The wheel's induction a (the set loading, less at the torque limit and when the network uses less), last tick.
    /// </summary>
    public float Induction => WheelBetz.InductionForShare(LoadShare * DemandShare, _settings.WheelInduction);

    /// <summary>How fast the wheel turns (rpm, average over its tiles), last tick.</summary>
    public float Rpm { get; private set; }

    /// <summary>The wheel's head loss now (m, all faces together).</summary>
    public float HeadLoss { get; private set; }

    public WheelDragComponent(WheelDragMap map, CurrentsSettings settings, IThreadSafeWaterMap waterMap,
                              WheelDemandService demand) {
      _map = map;
      _settings = settings;
      _waterMap = waterMap;
      _demand = demand;
    }

    public void Awake() {
      _generator = GetComponent<WaterPoweredGenerator>();
      _node = GetComponent<MechanicalNode>();
      _minTorque = GetComponent<WheelMinTorque>();
      var nodeSpec = GetComponent<MechanicalNodeSpec>();
      _nominalOutput = nodeSpec != null ? nodeSpec.PowerOutput : 0;
      _floodable = GetComponent<FloodableObject>();
      var spec = GetComponent<BlockObjectSpec>();
      if (spec != null) {
        _paddleHeight = WheelBetz.PaddleHeightFor(spec.Size.z);
        _radius = WheelBetz.RadiusFor(spec.Size.z);
      }
      DisableComponent();
    }

    public void OnEnterFinishedState() => EnableComponent();

    public void OnExitFinishedState() {
      ClearCells();
      DisableComponent();
    }

    public void DeleteEntity() => ClearCells();

    public override void Tick() {
      var cells = _generator != null ? WaterWheelFields.GroundedCoordinates(_generator) : null;
      if (cells == null || cells.Count == 0) {
        return;
      }
      var direction = WaterWheelFields.ExpectedWaterDirection(_generator);
      if (!SameCells(cells) || direction != _direction) {
        ClearCells();
        _grounded.AddRange(cells);
        _direction = direction;
        BuildFootprint();
      }
      MeasureWater();
      var target = _settings.WheelDragOn && !(_floodable != null && _floodable.IsFlooded)
          ? WheelBetz.HeadLoss(_settings.WheelInduction, Speed, WetShare) * LoadShare * DemandShare
          : 0f;
      HeadLoss = target > 0f ? WheelBetz.Smooth(HeadLoss, target) : 0f;
      var axis = _direction.x != 0f ? WheelDragMap.AxisX : WheelDragMap.AxisY;
      var perFace = HeadLoss / WheelBetz.Faces;
      foreach (var cell in _footprint) {
        _map.Set(cell, perFace, axis);
      }
    }

    /// <summary>
    /// Right after the game set the wheel's output multiplier to what its water gives (|GeneratorRotation|): keeps
    /// that as <see cref="AvailableMultiplier"/> and, with "Follow demand" on, cuts the output to the share its
    /// network uses. The rotation itself, which drives the animation, stays as the water turns the wheel.
    /// </summary>
    internal void FollowDemand() {
      AvailableMultiplier = Math.Abs(_generator.GeneratorRotation);
      if (!_settings.WheelFollowDemandOn || _node == null) {
        DemandShare = 1f;
        return;
      }
      DemandShare = WheelDemand.WheelShare(_demand.ShareFor(_node.Graph), MinimumShare);
      _node.SetOutputMultiplier(AvailableMultiplier * DemandShare);
    }

    /// <summary>The wheel's water tiles and the tile before and after each along its water direction.</summary>
    private void BuildFootprint() {
      var step = _direction.x != 0f
          ? new Vector3Int(1, 0, 0)
          : new Vector3Int(0, 1, 0);
      foreach (var cell in _grounded) {
        _footprint.Add(cell - step);
        _footprint.Add(cell);
        _footprint.Add(cell + step);
      }
    }

    /// <summary>
    /// Averages over the wheel's water tiles (dry tiles count as 0): the speed along its axis (m/s), the water on
    /// its paddles (m) and the paddles' share of the column.
    /// </summary>
    private void MeasureWater() {
      float speed = 0f, wet = 0f, share = 0f, full = 0f, capped = 0f, rate = 0f;
      foreach (var cell in _grounded) {
        if (!_waterMap.CellIsUnderwater(cell) || !_waterMap.TryGetColumnFloor(cell, out var floor)) {
          continue;
        }
        var flow = _waterMap.WaterFlowDirection(cell);
        var depth = _waterMap.WaterDepth(cell);
        var cellWet = WheelBetz.PaddleWetHeight(floor, depth, cell.z, _paddleHeight);
        var cellSpeed = WheelBetz.Speed(_direction.x != 0f ? flow.x : flow.y, depth);
        var cellMiddle = WheelBetz.PaddleWetMiddle(floor, depth, cell.z, _paddleHeight);
        WheelBetz.TilePower(cellSpeed, cellWet, cellMiddle, _radius, _settings.FullPowerCurrent, _settings.TorqueLimit,
                            heldBack: true, out var cellFull, out var cellCapped, _settings.WheelInduction);
        speed += cellSpeed;
        wet += cellWet;
        full += cellFull;
        capped += cellCapped;
        rate += WheelBetz.TurningRate(cellSpeed, cellMiddle, _radius);
        share += WheelBetz.WetShare(cellWet, depth);
      }
      Speed = speed / _grounded.Count;
      WetHeight = wet / _grounded.Count;
      WetShare = share / _grounded.Count;
      LoadShare = full > 0f ? Math.Min(1f, capped / full) : 1f;
      Rpm = rate / _grounded.Count * 60f / (2f * (float)Math.PI);
    }

    private bool SameCells(List<Vector3Int> cells) {
      if (cells.Count != _grounded.Count) {
        return false;
      }
      for (var i = 0; i < cells.Count; i++) {
        if (cells[i] != _grounded[i]) {
          return false;
        }
      }
      return true;
    }

    private void ClearCells() {
      foreach (var cell in _footprint) {
        _map.Clear(cell);
      }
      _grounded.Clear();
      _footprint.Clear();
      HeadLoss = 0f;
      Speed = 0f;
      WetHeight = 0f;
      WetShare = 0f;
    }
  }
}
