using System;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace BeaverBreeze.Gpu {
  /// <summary>
  /// GPU version of AirFlowSimulation (+ smog), running unity/Assets/BeaverBreeze/AirFlow.compute.
  /// The CPU AirFlowSimulation stays the "host": it keeps solidity and the reference speeds (uploaded
  /// here; the GPU builds open / wall flags and reference face flows itself) and receives the face flows
  /// back by asynchronous readback, so everything that samples the wind works unchanged.
  /// Main thread only (Unity graphics API).
  /// </summary>
  public sealed class GpuAirFlow : IDisposable {

    private const int Group = 256;
    private const int MaxGroupsX = 65535;

    public AirFlowSimulation Host { get; }

    private readonly ComputeShader _shader;
    private readonly int _nx, _ny, _nz, _cells, _countX, _countY, _countZ;

    private readonly ComputeBuffer _solidity, _drag, _refSpeed, _pressure;
    private ComputeBuffer _pins;
    private int _pinCount;
    private readonly ComputeBuffer _flagsX, _flagsY, _flagsZ, _refFx, _refFy;
    private readonly ComputeBuffer[] _fx = new ComputeBuffer[2], _fy = new ComputeBuffer[2], _fz = new ComputeBuffer[2];
    private readonly ComputeBuffer[] _smog = new ComputeBuffer[2];
    private readonly ComputeBuffer _smogSources;
    private readonly ComputeBuffer _smogWater;  // float2 per cell: water balance level, evaporation factor
    private ComputeBuffer _sourceChangesBuffer;
    private SourceChange[] _sourceChanges = new SourceChange[256];
    private int _sourceChangeCount;

    private struct SourceChange {
      public uint Index;
      public float Value;
      public float Target;
      public float Evaporation;
    }
    private int _current;  // which _fx/_fy/_fz holds the current flow (transport writes the other one)
    private int _smogCurrent;
    private uint[] _solidityUpload, _dragUpload;
    private bool _disposed;
    private int _flowReadbacksLeft;
    private bool _smogReadbackPending;

    private readonly int _kBuildX, _kBuildY, _kBuildZ, _kReset, _kTransportX, _kTransportY, _kTransportZ,
                         _kFlowsX, _kFlowsY, _kFlowsZ, _kPressure, _kSmog, _kScatter, _kPins;
    private readonly int[] _kTransport;

    /// <summary>
    /// The instance whose buffers are bound to the shader. Bindings stay on the shader between dispatches, so the
    /// buffers that never change are bound once (Use), and again only if another instance used the shader.
    /// </summary>
    private static GpuAirFlow _boundTo;

    private static readonly int NxId = Shader.PropertyToID("_Nx"), NyId = Shader.PropertyToID("_Ny"),
                                NzId = Shader.PropertyToID("_Nz"), CountId = Shader.PropertyToID("_Count"),
                                RowThreadsId = Shader.PropertyToID("_RowThreads"),
                                DirXId = Shader.PropertyToID("_DirX"), DirYId = Shader.PropertyToID("_DirY"),
                                AlphaId = Shader.PropertyToID("_Alpha"), BetaId = Shader.PropertyToID("_Beta"),
                                KeepId = Shader.PropertyToID("_Keep"), TowardId = Shader.PropertyToID("_Toward"),
                                DtId = Shader.PropertyToID("_Dt"),
                                RefScaleId = Shader.PropertyToID("_RefScale"),
                                KeepWallId = Shader.PropertyToID("_KeepWall"),
                                PorousRateId = Shader.PropertyToID("_PorousRate"),
                                DragId = Shader.PropertyToID("_Drag"),
                                SmogWindScaleId = Shader.PropertyToID("_SmogWindScale"),
                                PinsId = Shader.PropertyToID("_Pins"),
                                CountXId = Shader.PropertyToID("_CountX"), CountYId = Shader.PropertyToID("_CountY"),
                                CountZId = Shader.PropertyToID("_CountZ"),
                                CountCellsId = Shader.PropertyToID("_CountCells"),
                                SmogAdvectionId = Shader.PropertyToID("_SmogAdvection"),
                                SmogVerticalAdvectionScaleId = Shader.PropertyToID("_SmogVerticalAdvectionScale"),
                                SmogDiffusionId = Shader.PropertyToID("_SmogDiffusion"),
                                SmogKeepId = Shader.PropertyToID("_SmogKeep"),
                                SmogSourceRateId = Shader.PropertyToID("_SmogSourceRate"),
                                SmogSettlingId = Shader.PropertyToID("_SmogSettling"),
                                SmogInvCalm2Id = Shader.PropertyToID("_SmogInvCalm2"),
                                SmogVerticalId = Shader.PropertyToID("_SmogVertical"),
                                SmogWaterEmitId = Shader.PropertyToID("_SmogWaterEmit"),
                                SmogWaterAbsorbId = Shader.PropertyToID("_SmogWaterAbsorb"),
                                SmogPlantUptakeId = Shader.PropertyToID("_SmogPlantUptake"),
                                SmogWaterId = Shader.PropertyToID("_SmogWater"),
                                SmogWaterWId = Shader.PropertyToID("_SmogWaterW"),
                                SolidityId = Shader.PropertyToID("_Solidity"),
                                RefSpeedId = Shader.PropertyToID("_RefSpeed"),
                                FlagsXWId = Shader.PropertyToID("_FlagsXW"), FlagsYWId = Shader.PropertyToID("_FlagsYW"),
                                FlagsZWId = Shader.PropertyToID("_FlagsZW"),
                                RefFxWId = Shader.PropertyToID("_RefFxW"), RefFyWId = Shader.PropertyToID("_RefFyW"),
                                FlagsXId = Shader.PropertyToID("_FlagsX"), FlagsYId = Shader.PropertyToID("_FlagsY"),
                                FlagsZId = Shader.PropertyToID("_FlagsZ"),
                                RefFxId = Shader.PropertyToID("_RefFx"), RefFyId = Shader.PropertyToID("_RefFy"),
                                PrevXId = Shader.PropertyToID("_PrevX"), PrevYId = Shader.PropertyToID("_PrevY"),
                                PrevZId = Shader.PropertyToID("_PrevZ"),
                                FxId = Shader.PropertyToID("_Fx"), FyId = Shader.PropertyToID("_Fy"),
                                FzId = Shader.PropertyToID("_Fz"), PressureId = Shader.PropertyToID("_Pressure"),
                                AirXId = Shader.PropertyToID("_AirX"), AirYId = Shader.PropertyToID("_AirY"),
                                AirZId = Shader.PropertyToID("_AirZ"),
                                SmogPrevId = Shader.PropertyToID("_SmogPrev"),
                                SmogNextId = Shader.PropertyToID("_SmogNext"),
                                SmogSourcesId = Shader.PropertyToID("_SmogSources"),
                                SourceChangesId = Shader.PropertyToID("_SourceChanges"),
                                SmogSourcesWId = Shader.PropertyToID("_SmogSourcesW");

    public GpuAirFlow(ComputeShader shader, AirFlowSimulation host) {
      _shader = shader;
      Host = host;
      var g = host.Grid;
      _nx = g.Nx;
      _ny = g.Ny;
      _nz = g.Nz;
      _cells = g.CellCount;
      _countX = (_nx + 1) * _ny * _nz;
      _countY = _nx * (_ny + 1) * _nz;
      _countZ = _nx * _ny * (_nz + 1);

      _solidity = new ComputeBuffer((_cells + 3) / 4, 4);
      _drag = new ComputeBuffer((_cells + 3) / 4, 4);
      _refSpeed = new ComputeBuffer(_cells, 4);
      _pressure = new ComputeBuffer(_cells, 4);
      _flagsX = new ComputeBuffer(_countX, 4);
      _flagsY = new ComputeBuffer(_countY, 4);
      _flagsZ = new ComputeBuffer(_countZ, 4);
      _refFx = new ComputeBuffer(_countX, 4);
      _refFy = new ComputeBuffer(_countY, 4);
      for (var i = 0; i < 2; i++) {
        _fx[i] = new ComputeBuffer(_countX, 4);
        _fy[i] = new ComputeBuffer(_countY, 4);
        _fz[i] = new ComputeBuffer(_countZ, 4);
        _smog[i] = new ComputeBuffer(_cells, 4);
      }
      _smogSources = new ComputeBuffer(_cells, 4);
      _smogWater = new ComputeBuffer(_cells, 8);
      ClearSmog();

      _kBuildX = shader.FindKernel("BuildFacesX");
      _kBuildY = shader.FindKernel("BuildFacesY");
      _kBuildZ = shader.FindKernel("BuildFacesZ");
      _kReset = shader.FindKernel("ResetFlows");
      _kTransportX = shader.FindKernel("TransportX");
      _kTransportY = shader.FindKernel("TransportY");
      _kTransportZ = shader.FindKernel("TransportZ");
      _kFlowsX = shader.FindKernel("FlowsX");
      _kFlowsY = shader.FindKernel("FlowsY");
      _kFlowsZ = shader.FindKernel("FlowsZ");
      _kPressure = shader.FindKernel("UpdatePressure");
      _kSmog = shader.FindKernel("SmogStep");
      _kScatter = shader.FindKernel("ScatterSources");
      _kPins = shader.FindKernel("ApplyPins");
      _kTransport = new[] { _kTransportX, _kTransportY, _kTransportZ };
    }

    /// <summary>Approximate GPU memory used, in MB.</summary>
    public float MemoryMb => ((_cells + 3) / 2 + _cells * 7 + (_countX + _countY + _countZ) * 3
                              + _countX + _countY) * 4f / (1024f * 1024f);

    public bool FlowReadbackPending => _flowReadbacksLeft > 0;
    public bool SmogReadbackPending => _smogReadbackPending;

    // ---- Inputs ----------------------------------------------------------------------------------------

    /// <summary>Uploads the grid's solidity (call after the grid changed, then BuildFaces).</summary>
    public void UploadSolidity() {
      var bytes = Host.Grid.Solidity;
      _solidityUpload ??= new uint[(bytes.Length + 3) / 4];
      Buffer.BlockCopy(bytes, 0, _solidityUpload, 0, bytes.Length);
      _solidity.SetData(_solidityUpload);
      var drag = Host.Grid.Drag;
      _dragUpload ??= new uint[(drag.Length + 3) / 4];
      Buffer.BlockCopy(drag, 0, _dragUpload, 0, drag.Length);
      _drag.SetData(_dragUpload);
    }

    /// <summary>Uploads the pinned face flows (the fans), applied after every flow update.</summary>
    public void UploadPins(FacePin[] pins) {
      _pinCount = pins.Length;
      if (_pinCount == 0) {
        return;
      }
      if (_pins == null || _pins.count < _pinCount) {
        _pins?.Release();
        _pins = new ComputeBuffer(Math.Max(_pinCount, 64), 12);
      }
      _pins.SetData(pins, 0, 0, _pinCount);
      if (_boundTo == this) {
        _shader.SetBuffer(_kPins, PinsId, _pins);  // else Use binds it
      }
    }

    /// <summary>Uploads the host's reference speeds (call after SetReference, then BuildFaces).</summary>
    public void UploadReference() => _refSpeed.SetData(Host.ReferenceSpeeds);

    /// <summary>Rebuilds open / wall flags and reference face flows on the GPU.</summary>
    public void BuildFaces() {
      Use();
      _shader.SetFloat(DirXId, Host.DirectionX);
      _shader.SetFloat(DirYId, Host.DirectionY);
      Dispatch(_kBuildX, _countX);
      Dispatch(_kBuildY, _countY);
      Dispatch(_kBuildZ, _countZ);
    }

    /// <summary>Starts from the reference flow (times referenceScale) with zero pressure (after BuildFaces).</summary>
    public void ResetToReference(float referenceScale) {
      Use();
      _shader.SetFloat(RefScaleId, referenceScale);
      SetFlows(_kReset);
      Dispatch(_kReset, Math.Max(Math.Max(_countX, _countY), Math.Max(_countZ, _cells)));
    }

    // ---- Steps -----------------------------------------------------------------------------------------

    /// <summary>Queues `count` air steps (same phases as AirFlowSimulation.Step) and counts them on the host.</summary>
    public void Step(int count, AirFlowParams p) {
      Use();
      _shader.SetFloat(AlphaId, p.PressureToFlow);
      _shader.SetFloat(BetaId, p.FlowToPressure);
      _shader.SetFloat(KeepId, 1f - p.Relaxation);
      _shader.SetFloat(TowardId, p.Relaxation * p.ReferenceScale);
      var keepWall = 1f - Mathf.Clamp01(p.WallFriction);
      _shader.SetFloat(KeepWallId, keepWall);
      _shader.SetFloat(PorousRateId, p.PorousDrag / 255f);
      var dt = p.AdvectionStep();
      for (var s = 0; s < count; s++) {
        if (dt > 0f || keepWall < 1f) {
          Transport(dt);
        }
        Flows();
        ApplyPins();
        Pressure();
      }
      Host.AddSteps(count);
    }

    /// <summary>Transport reads the current flows and writes the other buffers, which become current.</summary>
    private void Transport(float dt) {
      var prev = _current;
      _current = 1 - _current;
      _shader.SetFloat(DtId, dt);
      foreach (var kernel in _kTransport) {
        _shader.SetBuffer(kernel, PrevXId, _fx[prev]);
        _shader.SetBuffer(kernel, PrevYId, _fy[prev]);
        _shader.SetBuffer(kernel, PrevZId, _fz[prev]);
      }
      _shader.SetBuffer(_kTransportX, FxId, _fx[_current]);
      Dispatch(_kTransportX, _countX);
      _shader.SetBuffer(_kTransportY, FyId, _fy[_current]);
      Dispatch(_kTransportY, _countY);
      _shader.SetBuffer(_kTransportZ, FzId, _fz[_current]);
      Dispatch(_kTransportZ, _countZ);
    }

    private void Flows() {
      _shader.SetBuffer(_kFlowsX, FxId, _fx[_current]);
      Dispatch(_kFlowsX, _countX);
      _shader.SetBuffer(_kFlowsY, FyId, _fy[_current]);
      Dispatch(_kFlowsY, _countY);
      _shader.SetBuffer(_kFlowsZ, FzId, _fz[_current]);
      Dispatch(_kFlowsZ, _countZ);
    }

    private void ApplyPins() {
      if (_pinCount == 0) {
        return;
      }
      SetFlows(_kPins);
      Dispatch(_kPins, _pinCount);
    }

    private void Pressure() {
      SetFlows(_kPressure);
      Dispatch(_kPressure, _cells);
    }

    /// <summary>Binds the current flow buffers to a kernel.</summary>
    private void SetFlows(int kernel) {
      _shader.SetBuffer(kernel, FxId, _fx[_current]);
      _shader.SetBuffer(kernel, FyId, _fy[_current]);
      _shader.SetBuffer(kernel, FzId, _fz[_current]);
    }

    // ---- Smog ------------------------------------------------------------------------------------------

    public void ClearSmog() {
      var zeros = new float[_cells];
      _smog[0].SetData(zeros);
      _smog[1].SetData(zeros);
      _smogSources.SetData(zeros);
      _smogWater.SetData(new Vector2[_cells]);
    }

    /// <summary>Sets the smog concentration (cell order), e.g. restored from a save.</summary>
    public void SetSmog(float[] concentrations) {
      _smog[0].SetData(concentrations);
      _smog[1].SetData(concentrations);
    }

    // Sparse source updates: Begin, Add each changed cell once, Upload (a few KB instead of the whole grid).

    public void BeginSourceChanges() => _sourceChangeCount = 0;

    /// <summary>A cell's new source strength and water exchange (target 0, evaporation 0 = not water).</summary>
    public void AddSourceChange(int cell, float value, float waterTarget = 0f, float waterEvaporation = 0f) {
      if (_sourceChangeCount == _sourceChanges.Length) {
        Array.Resize(ref _sourceChanges, _sourceChanges.Length * 2);
      }
      _sourceChanges[_sourceChangeCount++] = new SourceChange {
          Index = (uint) cell, Value = value, Target = waterTarget, Evaporation = waterEvaporation,
      };
    }

    public void UploadSourceChanges() {
      var count = _sourceChangeCount;
      if (count == 0) {
        return;
      }
      if (_sourceChangesBuffer == null || _sourceChangesBuffer.count < count) {
        _sourceChangesBuffer?.Release();
        _sourceChangesBuffer = new ComputeBuffer(Math.Max(count, _sourceChanges.Length), 16);
      }
      _sourceChangesBuffer.SetData(_sourceChanges, 0, 0, count);
      Use();
      _shader.SetBuffer(_kScatter, SourceChangesId, _sourceChangesBuffer);
      Dispatch(_kScatter, count);
    }

    /// <summary>Queues `count` smog steps on the current air flow (same as SmogSimulation.Step).</summary>
    public void SmogStep(int count, SmogParams p) {
      Use();
      _shader.SetFloat(SmogAdvectionId, p.Advection);
      _shader.SetFloat(SmogVerticalAdvectionScaleId, p.VerticalAdvectionScale);
      _shader.SetFloat(SmogDiffusionId, p.Diffusion);
      _shader.SetFloat(SmogKeepId, 1f - p.Decay);
      _shader.SetFloat(SmogSourceRateId, p.SourceRate);
      _shader.SetFloat(SmogSettlingId, p.Settling);
      _shader.SetFloat(SmogInvCalm2Id, p.SettlingInvCalm2);
      _shader.SetFloat(SmogVerticalId, p.VerticalMixing);
      _shader.SetFloat(SmogWindScaleId, p.WindScale);
      _shader.SetFloat(SmogWaterEmitId, p.WaterEmit);
      _shader.SetFloat(SmogWaterAbsorbId, p.WaterAbsorb);
      _shader.SetFloat(SmogPlantUptakeId, p.PlantUptake);
      _shader.SetBuffer(_kSmog, AirXId, _fx[_current]);
      _shader.SetBuffer(_kSmog, AirYId, _fy[_current]);
      _shader.SetBuffer(_kSmog, AirZId, _fz[_current]);
      for (var s = 0; s < count; s++) {
        _shader.SetBuffer(_kSmog, SmogPrevId, _smog[_smogCurrent]);
        _shader.SetBuffer(_kSmog, SmogNextId, _smog[1 - _smogCurrent]);
        Dispatch(_kSmog, _cells);
        _smogCurrent = 1 - _smogCurrent;
      }
    }

    // ---- Readback --------------------------------------------------------------------------------------

    /// <summary>
    /// Copies the current face flows into the host (asynchronously, a few frames later), and the pressure
    /// too when asked (only the overlay's pressure view needs it).
    /// </summary>
    public void RequestFlowReadback(Action done, bool withPressure = false) {
      if (_disposed || _flowReadbacksLeft > 0) {
        return;
      }
      _flowReadbacksLeft = withPressure ? 4 : 3;
      void Finished() {
        if (--_flowReadbacksLeft == 0) {
          done?.Invoke();
        }
      }
      Readback(_fx[_current], Host.FlowsX, Finished);
      Readback(_fy[_current], Host.FlowsY, Finished);
      Readback(_fz[_current], Host.FlowsZ, Finished);
      if (withPressure) {
        Readback(_pressure, Host.PressureValues, Finished);
      }
    }

    /// <summary>Copies the current smog concentration into `target` (cell order).</summary>
    public void RequestSmogReadback(float[] target, Action done) {
      if (_disposed || _smogReadbackPending) {
        return;
      }
      _smogReadbackPending = true;
      Readback(_smog[_smogCurrent], target, () => {
        _smogReadbackPending = false;
        done?.Invoke();
      });
    }

    private void Readback(ComputeBuffer buffer, float[] target, Action finished) {
      AsyncGPUReadback.Request(buffer, request => {
        if (_disposed) {
          return;
        }
        if (request.hasError) {
          Debug.LogWarning("[BeaverBreeze] GPU readback failed");
        } else {
          using var perf = BreezePerf.GpuReadback.Measure();
          var data = request.GetData<float>();
          if (data.Length == target.Length) {
            data.CopyTo(target);
          }
        }
        finished();
      });
    }

    /// <summary>Blocking readback of the flows into the host (stalls the GPU; for tests only).</summary>
    internal void ReadFlowsBlocking() {
      _fx[_current].GetData(Host.FlowsX);
      _fy[_current].GetData(Host.FlowsY);
      _fz[_current].GetData(Host.FlowsZ);
    }

    /// <summary>Blocking readback of the smog (for tests only).</summary>
    internal void ReadSmogBlocking(float[] target) => _smog[_smogCurrent].GetData(target);

    // ---- Helpers ---------------------------------------------------------------------------------------

    /// <summary>The grid's sizes and the buffers that never change, unless already set by this instance.</summary>
    private void Use() {
      if (_boundTo == this) {
        return;
      }
      _boundTo = this;
      _shader.SetInt(NxId, _nx);
      _shader.SetInt(NyId, _ny);
      _shader.SetInt(NzId, _nz);
      _shader.SetInt(CountXId, _countX);
      _shader.SetInt(CountYId, _countY);
      _shader.SetInt(CountZId, _countZ);
      _shader.SetInt(CountCellsId, _cells);
      foreach (var kernel in new[] { _kBuildX, _kBuildY, _kBuildZ }) {
        _shader.SetBuffer(kernel, SolidityId, _solidity);
        _shader.SetBuffer(kernel, DragId, _drag);
      }
      _shader.SetBuffer(_kBuildX, RefSpeedId, _refSpeed);
      _shader.SetBuffer(_kBuildY, RefSpeedId, _refSpeed);
      _shader.SetBuffer(_kBuildX, FlagsXWId, _flagsX);
      _shader.SetBuffer(_kBuildY, FlagsYWId, _flagsY);
      _shader.SetBuffer(_kBuildZ, FlagsZWId, _flagsZ);
      _shader.SetBuffer(_kBuildX, RefFxWId, _refFx);
      _shader.SetBuffer(_kBuildY, RefFyWId, _refFy);
      _shader.SetBuffer(_kReset, RefFxId, _refFx);
      _shader.SetBuffer(_kReset, RefFyId, _refFy);
      _shader.SetBuffer(_kReset, PressureId, _pressure);
      _shader.SetBuffer(_kTransportX, FlagsXId, _flagsX);
      _shader.SetBuffer(_kTransportY, FlagsYId, _flagsY);
      _shader.SetBuffer(_kTransportZ, FlagsZId, _flagsZ);
      _shader.SetBuffer(_kFlowsX, FlagsXId, _flagsX);
      _shader.SetBuffer(_kFlowsY, FlagsYId, _flagsY);
      _shader.SetBuffer(_kFlowsZ, FlagsZId, _flagsZ);
      _shader.SetBuffer(_kFlowsX, RefFxId, _refFx);
      _shader.SetBuffer(_kFlowsY, RefFyId, _refFy);
      foreach (var kernel in new[] { _kFlowsX, _kFlowsY, _kFlowsZ, _kPressure }) {
        _shader.SetBuffer(kernel, PressureId, _pressure);
      }
      _shader.SetBuffer(_kPressure, SolidityId, _solidity);
      if (_pins != null) {
        _shader.SetBuffer(_kPins, PinsId, _pins);
      }
      _shader.SetBuffer(_kSmog, SolidityId, _solidity);
      _shader.SetBuffer(_kSmog, SmogSourcesId, _smogSources);
      _shader.SetBuffer(_kSmog, SmogWaterId, _smogWater);
      _shader.SetBuffer(_kScatter, SmogSourcesWId, _smogSources);
      _shader.SetBuffer(_kScatter, SmogWaterWId, _smogWater);
    }

    private void Dispatch(int kernel, int count) {
      var groups = (count + Group - 1) / Group;
      var groupsX = Math.Min(groups, MaxGroupsX);
      var groupsY = (groups + groupsX - 1) / groupsX;
      _shader.SetInt(CountId, count);
      _shader.SetInt(RowThreadsId, groupsX * Group);
      _shader.Dispatch(kernel, groupsX, groupsY, 1);
    }

    public void Dispose() {
      if (_disposed) {
        return;
      }
      _disposed = true;
      if (_boundTo == this) {
        _boundTo = null;
      }
      _solidity.Release();
      _drag.Release();
      _pins?.Release();
      _refSpeed.Release();
      _pressure.Release();
      _flagsX.Release();
      _flagsY.Release();
      _flagsZ.Release();
      _refFx.Release();
      _refFy.Release();
      for (var i = 0; i < 2; i++) {
        _fx[i].Release();
        _fy[i].Release();
        _fz[i].Release();
        _smog[i].Release();
      }
      _smogSources.Release();
      _smogWater.Release();
      _sourceChangesBuffer?.Release();
    }

  }
}
