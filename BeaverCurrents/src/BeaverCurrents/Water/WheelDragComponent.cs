using System;
using System.Collections.Generic;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.EntitySystem;
using Timberborn.PowerGeneration;
using Timberborn.TickSystem;
using Timberborn.WaterBuildings;
using Timberborn.WaterObjects;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverCurrents.Water {
  /// <summary>
  /// Added to every water wheel (decorator on the game's WaterPoweredGenerator). Each tick it reads the speed of
  /// the water on the wheel's tiles (the game's own list, so it follows orientation and moves), turns it into the
  /// wheel's Betz head loss (<see cref="WheelBetz.HeadLoss"/> at the loading set by "Loading" (water wheels): a = 1/3 at
  /// 100%, on the share of the water its paddles reach: half the building's height; scaled by the share of that power
  /// it gives under the torque limit, <see cref="LoadShare"/>: a lighter-loaded wheel holds back less) and writes that, split over
  /// the faces along the wheel's water, onto its 3-tile footprint in <see cref="WheelDragMap"/>. A flooded wheel,
  /// or one with drag off, holds nothing back.
  /// </summary>
  internal class WheelDragComponent : TickableComponent, IAwakableComponent, IFinishedStateListener,
                                      IDeletableEntity {

    private static readonly AccessTools.FieldRef<WaterPoweredGenerator, List<Vector3Int>> GroundedCoordinates =
        AccessTools.FieldRefAccess<WaterPoweredGenerator, List<Vector3Int>>("_groundedCoordinates");

    private static readonly AccessTools.FieldRef<WaterPoweredGenerator, Vector2> ExpectedWaterDirection =
        AccessTools.FieldRefAccess<WaterPoweredGenerator, Vector2>("_expectedWaterDirection");

    private readonly WheelDragMap _map;
    private readonly CurrentsSettings _settings;
    private readonly IThreadSafeWaterMap _waterMap;
    private readonly List<Vector3Int> _grounded = new();
    private readonly List<Vector3Int> _footprint = new();
    private Vector2 _direction;
    private WaterPoweredGenerator _generator;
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

    /// <summary>The wheel's induction a (the set loading, less at the torque limit), last tick.</summary>
    public float Induction => WheelBetz.InductionForShare(LoadShare, _settings.WheelInduction);

    /// <summary>How fast the wheel turns (rpm, average over its tiles), last tick.</summary>
    public float Rpm { get; private set; }

    /// <summary>The wheel's head loss now (m, all faces together).</summary>
    public float HeadLoss { get; private set; }

    public WheelDragComponent(WheelDragMap map, CurrentsSettings settings, IThreadSafeWaterMap waterMap) {
      _map = map;
      _settings = settings;
      _waterMap = waterMap;
    }

    public void Awake() {
      _generator = GetComponent<WaterPoweredGenerator>();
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
      var cells = _generator != null ? GroundedCoordinates(_generator) : null;
      if (cells == null || cells.Count == 0) {
        return;
      }
      var direction = ExpectedWaterDirection(_generator);
      if (!SameCells(cells) || direction != _direction) {
        ClearCells();
        _grounded.AddRange(cells);
        _direction = direction;
        BuildFootprint();
      }
      MeasureWater();
      var target = _settings.WheelDragOn && !(_floodable != null && _floodable.IsFlooded)
          ? WheelBetz.HeadLoss(_settings.WheelInduction, Speed, WetShare) * LoadShare
          : 0f;
      HeadLoss = target > 0f ? WheelBetz.Smooth(HeadLoss, target) : 0f;
      var axis = _direction.x != 0f ? WheelDragMap.AxisX : WheelDragMap.AxisY;
      var perFace = HeadLoss / WheelBetz.Faces;
      foreach (var cell in _footprint) {
        _map.Set(cell, perFace, axis);
      }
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
