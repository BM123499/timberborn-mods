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
  /// 2. computes Betz head loss for each water lane from its own speed and paddle immersion;
  /// 3. scales each lane's loss by its torque limit and by <see cref="DemandShare"/>;
  /// 4. adds it, split over the faces into, through and out of its 3-tile footprint along the wheel's water, to
  ///    <see cref="WheelDragMap"/>, on top of other wheels' shares (it changes only its own share, and takes it back
  ///    when it moves or goes).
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
    private readonly List<Lane> _lanes = new();
    private byte _axis;

    private sealed class Lane {
      public readonly List<Vector3Int> Samples = new();
      public readonly List<Vector3Int> Footprint = new();
      public readonly List<Vector3Int> Faces = new();
      public float Applied;
      public bool Joined;
    }
    private Vector2 _direction;
    private WaterPoweredGenerator _generator;
    private MechanicalNode _node;
    private WheelMinTorque _minTorque;
    private int _nominalOutput;
    private FloodableObject _floodable;
    private float _paddleHeight = WheelBetz.DefaultPaddleHeight;
    private float _radius = WheelBetz.RadiusFor(3);
    private float _minOutflow;
    private bool _minOutflowKnown;

    /// <summary>How high the paddles reach above the wheel's base (m), from the building's height.</summary>
    internal float PaddleHeight => _paddleHeight;

    /// <summary>The wheel's radius (m), from the building's height.</summary>
    internal float Radius => _radius;

    /// <summary>The game's minimum flow for a wheel tile (m³/s per metre), read once (by reflection) and kept.</summary>
    internal float MinRequiredOutflow {
      get {
        if (!_minOutflowKnown && _generator != null) {
          _minOutflowKnown = WaterWheelFields.TryGetMinRequiredOutflow(_generator, out _minOutflow);
        }
        return _minOutflow;
      }
    }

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
        ClearCells();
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
    }

    /// <summary>Updates the loss for one lane on its footprint and the faces along it.</summary>
    private void Apply(Lane lane, float delta, int joins) {
      if (joins == 0 && delta == 0f) {
        return;
      }
      foreach (var face in lane.Faces) {
        _map.AddFace(face, _axis, delta, joins);
      }
      foreach (var cell in lane.Footprint) {
        _map.AddTile(cell, delta, joins);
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

    /// <summary>
    /// The wheel's water tiles and the tile before and after each along its water direction, and the faces into, out
    /// of and between them (each named by its lower tile, see <see cref="WheelDragMap"/>), each once.
    /// </summary>
    private void BuildFootprint() {
      _axis = _direction.x != 0f ? WheelDragMap.AxisX : WheelDragMap.AxisY;
      var step = _axis == WheelDragMap.AxisX
          ? new Vector3Int(1, 0, 0)
          : new Vector3Int(0, 1, 0);
      foreach (var cell in _grounded) {
        var lane = _lanes.Find(l => l.Samples[0].z == cell.z &&
                                    (_axis == WheelDragMap.AxisX ? l.Samples[0].y == cell.y : l.Samples[0].x == cell.x));
        if (lane == null) {
          lane = new Lane();
          _lanes.Add(lane);
        }
        lane.Samples.Add(cell);
        AddOnce(lane.Footprint, cell - step);
        AddOnce(lane.Footprint, cell);
        AddOnce(lane.Footprint, cell + step);
      }
      foreach (var lane in _lanes) {
        foreach (var tile in lane.Footprint) {
          AddOnce(lane.Faces, tile - step);
          AddOnce(lane.Faces, tile);
        }
      }
    }

    private static void AddOnce(List<Vector3Int> cells, Vector3Int cell) {
      if (!cells.Contains(cell)) {
        cells.Add(cell);
      }
    }

    /// <summary>
    /// Averages over the wheel's water tiles (dry tiles count as 0): the speed along its axis (m/s), the water on
    /// its paddles (m) and the paddles' share of the column.
    /// </summary>
    private void MeasureWater() {
      float speed = 0f, wet = 0f, share = 0f, full = 0f, capped = 0f, rate = 0f;
      var fullPowerCurrent = _settings.FullPowerCurrent;
      var torqueLimit = _settings.TorqueLimit;
      var induction = _settings.WheelInduction;
      var alongX = _axis == WheelDragMap.AxisX;
      var realistic = _settings.RealisticPowerOn;
      var dragOn = _settings.WheelDragOn && !(_floodable != null && _floodable.IsFlooded);
      var minFlow = MinRequiredOutflow;
      var totalLoss = 0f;
      foreach (var lane in _lanes) {
        var laneLoss = 0f;
        foreach (var cell in lane.Samples) {
          if (!_waterMap.CellIsUnderwater(cell) || !_waterMap.TryGetColumnFloor(cell, out var floor)) {
            continue;
          }
          var vector = _waterMap.WaterFlowDirection(cell);
          var flow = alongX ? vector.x : vector.y;
          var depth = _waterMap.WaterDepth(cell);
          var cellWet = WheelBetz.PaddleWetHeight(floor, depth, cell.z, _paddleHeight);
          var cellSpeed = WheelBetz.Speed(flow, depth);
          var cellMiddle = WheelBetz.PaddleWetMiddle(floor, depth, cell.z, _paddleHeight);
          var wetShare = WheelBetz.WetShare(cellWet, depth);
          speed += cellSpeed;
          wet += cellWet;
          share += wetShare;
          rate += WheelBetz.TurningRate(cellSpeed, cellMiddle, _radius);
          if (Math.Abs(flow) <= minFlow) {
            continue;
          }
          var loadShare = 1f;
          if (realistic) {
            WheelBetz.TilePower(cellSpeed, cellWet, cellMiddle, _radius, fullPowerCurrent, torqueLimit,
                                dragOn, out var cellFull, out var cellCapped, induction);
            full += cellFull;
            capped += cellCapped;
            if (cellFull > 0f) {
              loadShare = cellCapped / cellFull;
            }
          }
          if (dragOn) {
            laneLoss += WheelBetz.HeadLoss(induction, cellSpeed, wetShare) * loadShare * DemandShare;
          }
        }
        var target = laneLoss > 0f ? laneLoss / lane.Samples.Count / lane.Faces.Count : 0f;
        var perFace = target > 0f ? WheelBetz.Smooth(lane.Applied, target) : 0f;
        Apply(lane, perFace - lane.Applied, lane.Joined ? 0 : 1);
        lane.Applied = perFace;
        lane.Joined = true;
        totalLoss += perFace * lane.Faces.Count * lane.Samples.Count;
      }
      HeadLoss = totalLoss / _grounded.Count;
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
      foreach (var lane in _lanes) {
        if (lane.Joined) {
          Apply(lane, -lane.Applied, -1);
        }
      }
      _lanes.Clear();
      _grounded.Clear();
      HeadLoss = 0f;
      Speed = 0f;
      WetHeight = 0f;
      WetShare = 0f;
    }
  }
}
