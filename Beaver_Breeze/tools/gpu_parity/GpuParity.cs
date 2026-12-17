using System;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Gpu;
using UnityEditor;
using UnityEngine;

namespace BeaverBreeze.Editor {
  /// <summary>
  /// GPU vs CPU parity check, run by tools/gpu_parity.sh inside the Unity editor (batch mode with a real
  /// graphics device). Same small scene on both backends: walls, a block, a gap, a porous hedge, diagonal
  /// wind; pipe-only warm-up, then live steps with advection and wall friction, smog, then fans (pinned
  /// faces) in a stronger weather wind (reference scale), and smog again. Compares every face flow and
  /// every smog cell; exits with 0 on success, 1 on failure.
  /// </summary>
  public static class GpuParity {

    private const float Tolerance = 2e-3f;  // relative to the largest value (float rounding on the GPU)

    public static void Run() {
      var ok = false;
      try {
        ok = Check();
      } catch (Exception e) {
        Debug.LogError("[Parity] " + e);
      }
      Debug.Log(ok ? "[Parity] PASS" : "[Parity] FAIL");
      EditorApplication.Exit(ok ? 0 : 1);
    }

    private static bool Check() {
      var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/BeaverBreeze/AirFlow.compute");
      if (shader == null || !SystemInfo.supportsComputeShaders) {
        Debug.LogError($"[Parity] no compute shader / support ({SystemInfo.graphicsDeviceType})");
        return false;
      }
      Debug.Log($"[Parity] device: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})");

      var grid = new WindGrid(48, 36, 12, 1, 1, 0);
      void Solid(int x0, int x1, int y0, int y1, int z0, int z1) {
        for (var z = z0; z <= z1; z++) {
          for (var y = y0; y <= y1; y++) {
            for (var x = x0; x <= x1; x++) {
              grid.Solidity[grid.Index(x, y, z)] = 255;
            }
          }
        }
      }
      Solid(0, 47, 0, 35, 0, 0);       // ground layer
      Solid(14, 18, 10, 20, 1, 6);     // block
      Solid(30, 31, 2, 33, 1, 8);      // wall...
      Solid(30, 31, 16, 18, 1, 8);
      for (var y = 16; y <= 18; y++) {  // ...with a gap
        for (var z = 1; z <= 8; z++) {
          grid.Solidity[grid.Index(30, y, z)] = 0;
          grid.Solidity[grid.Index(31, y, z)] = 0;
        }
      }
      grid.Solidity[grid.Index(5, 5, 3)] = 100;  // partly solid: below the threshold, stays air
      for (var y = 2; y <= 12; y++) {            // a porous hedge (2 high), plus one denser porous cell
        for (var z = 1; z <= 2; z++) {
          grid.Drag[grid.Index(24, y, z)] = 153;
        }
      }
      grid.Drag[grid.Index(8, 25, 4)] = 255;

      const float angle = 0.35f;
      float Speed(int cx, int cy, int cz) => 0.45f + 0.05f * cz + 0.01f * (cx % 5);

      var cpu = new AirFlowSimulation(grid, AirFlowParams.PipeOnly);
      cpu.SetReference(Speed, angle, parallel: false);
      cpu.ResetToReference();

      var host = new AirFlowSimulation(grid, AirFlowParams.PipeOnly, buildFaceData: false);
      host.SetReference(Speed, angle, parallel: false);
      using var gpu = new GpuAirFlow(shader, host);
      gpu.UploadSolidity();
      gpu.UploadReference();
      gpu.BuildFaces();
      gpu.ResetToReference(1f);

      var ok = true;
      gpu.ReadFlowsBlocking();
      ok &= Compare("reset", cpu, host);

      for (var s = 0; s < 40; s++) {
        cpu.Step(parallel: false);
      }
      gpu.Step(40, AirFlowParams.PipeOnly);
      gpu.ReadFlowsBlocking();
      ok &= Compare("40 pipe-only steps", cpu, host);

      var live = AirFlowParams.Default;
      live.WallFriction = 0.05f;
      cpu.Params = live;
      for (var s = 0; s < 120; s++) {
        cpu.Step(parallel: false);
      }
      gpu.Step(120, live);
      gpu.ReadFlowsBlocking();
      ok &= Compare("+120 steps with advection and wall friction", cpu, host);

      // Smog on the (matching) flows: two sources upwind of the block and the wall.
      // Round 1: emission, settling (depending on the local speed), weak vertical mixing.
      var smogParams = SmogParams.Default;
      smogParams.SourceRate = 0.4f;
      smogParams.Settling = 0.1f;
      smogParams.SettlingInvCalm2 = 1f / (0.3f * 0.3f);
      smogParams.VerticalMixing = 0.25f;
      var smog = new SmogSimulation(cpu, smogParams);
      int a = grid.Index(6, 14, 1), b = grid.Index(22, 17, 2), c = grid.Index(40, 8, 3);
      smog.Sources[a] = 1f;
      smog.Sources[b] = 0.6f;
      gpu.BeginSourceChanges();
      gpu.AddSourceChange(a, 1f);
      gpu.AddSourceChange(b, 0.6f);
      gpu.UploadSourceChanges();
      for (var s = 0; s < 50; s++) {
        smog.Step(parallel: false);
      }
      gpu.SmogStep(50, smogParams);
      // Round 2, sparse: b stops, c starts, a changes; faster emission, settling everywhere.
      smogParams.SourceRate = 0.9f;
      smogParams.SettlingInvCalm2 = 0f;
      smog.Params = smogParams;
      smog.Sources[b] = 0f;
      smog.Sources[c] = 0.8f;
      smog.Sources[a] = 0.7f;
      gpu.BeginSourceChanges();
      gpu.AddSourceChange(b, 0f);
      gpu.AddSourceChange(a, 0.7f);
      gpu.AddSourceChange(c, 0.8f);
      gpu.UploadSourceChanges();
      for (var s = 0; s < 40; s++) {
        smog.Step(parallel: false);
      }
      gpu.SmogStep(40, smogParams);
      // Fans in the wind: two fans (one slanted, wide and deep) pinned in the same flow, the weather's wind
      // scaled up (reference scale 1.6).
      var jets = new[] {
          FanJet.Axis(24, 14, 2, 0, -1, 10, 1.5f),
          new FanJet {
              Ox = 8f, Oy = 20.5f, Cz = 2, Dx = 0.866f, Dy = 0.5f, Width = 2, Levels = 3, Length = 10, Speed = 1.2f,
              NormalX = 1, Depth = 2,
          },
      };
      var pins = FanPins.Build(grid, jets);
      var windy = live;
      windy.ReferenceScale = 1.6f;
      cpu.Params = windy;
      cpu.SetPins(pins);
      host.SetPins(pins);
      gpu.UploadPins(host.Pins);
      for (var s = 0; s < 150; s++) {
        cpu.Step(parallel: false);
      }
      gpu.Step(150, windy);
      gpu.ReadFlowsBlocking();
      ok &= Compare($"+150 steps with fans ({pins.Count} pinned faces) in a x1.6 wind", cpu, host);
      // Round 3, on the flows with the fans: a smog wind scale, emission again, and a pond: water cells that give
      // off smog (two evaporation factors, one capped at 1) and take in the plume above their balance level, one of
      // them also an industry source.
      smogParams.SourceRate = 0.4f;
      smogParams.SettlingInvCalm2 = 1f / (0.3f * 0.3f);
      smogParams.WindScale = 0.5f;
      smogParams.WaterEmit = 0.12f;
      smogParams.WaterAbsorb = 0.05f;
      smog.Params = smogParams;
      gpu.BeginSourceChanges();
      for (var wy = 12; wy < 18; wy++) {
        for (var wx = 30; wx < 36; wx++) {
          var w = grid.Index(wx, wy, 1);
          if (cpu.IsSolid(w)) {
            continue;
          }
          float target = wx < 33 ? 0.4f : 0.05f, evaporation = wy < 15 ? 1f : 10f;
          smog.WaterTargets[w] = target;
          smog.WaterEvaporation[w] = evaporation;
          gpu.AddSourceChange(w, smog.Sources[w], target, evaporation);
        }
      }
      // A pond in a pit: water surface cells on the layer above, the cells below them under water (no smog).
      for (var wy = 12; wy < 18; wy++) {
        for (var wx = 36; wx < 40; wx++) {
          var under = grid.Index(wx, wy, 1);
          var surface = grid.Index(wx, wy, 2);
          if (cpu.IsSolid(under) || cpu.IsSolid(surface)) {
            continue;
          }
          smog.WaterEvaporation[under] = SmogSimulation.Underwater;
          gpu.AddSourceChange(under, smog.Sources[under], 0f, SmogSimulation.Underwater);
          smog.WaterTargets[surface] = 0.1f;
          smog.WaterEvaporation[surface] = 1f;
          gpu.AddSourceChange(surface, smog.Sources[surface], 0.1f, 1f);
        }
      }
      var both = grid.Index(31, 13, 1);
      if (!cpu.IsSolid(both)) {
        smog.Sources[both] = 0.5f;
        gpu.AddSourceChange(both, 0.5f, smog.WaterTargets[both], smog.WaterEvaporation[both]);
      }
      // A grove in the plume: plant cells (negative source = cover) that take in smog.
      smogParams.PlantUptake = 0.04f;
      smog.Params = smogParams;
      for (var py = 4; py < 12; py++) {
        for (var px = 30; px < 36; px++) {
          for (var pz = 1; pz <= 2; pz++) {
            var plant = grid.Index(px, py, pz);
            if (cpu.IsSolid(plant) || smog.Sources[plant] != 0f || smog.WaterEvaporation[plant] != 0f) {
              continue;
            }
            var cover = pz == 2 ? 1f : 0.5f;
            smog.Sources[plant] = -cover;
            gpu.AddSourceChange(plant, -cover);
          }
        }
      }
      gpu.UploadSourceChanges();
      for (var s = 0; s < 30; s++) {
        smog.Step(parallel: false);
      }
      gpu.SmogStep(30, smogParams);
      var gpuSmog = new float[grid.CellCount];
      gpu.ReadSmogBlocking(gpuSmog);
      ok &= CompareArrays("smog after 120 steps (sparse source changes, porous hedge, fans, pond, plants)", smog.Concentrations,
                          gpuSmog);
      // Fast drift: backtraces over one cell, shortened at blocked cells.
      smogParams.Advection = 4f;
      smogParams.WindScale = 1f;
      smog.Params = smogParams;
      for (var s = 0; s < 30; s++) {
        smog.Step(parallel: false);
      }
      gpu.SmogStep(30, smogParams);
      gpu.ReadSmogBlocking(gpuSmog);
      ok &= CompareArrays("smog after 30 fast steps (backtraces over one cell, by walls)", smog.Concentrations, gpuSmog);
      // Round 4: full strength wind (100% = x3.4 in game units) for a long run: the GPU must stay finite
      // and keep matching (oscillations near the sky were reported at 60%+).
      var storm = live;
      storm.ReferenceScale = 3.4f;
      cpu.Params = storm;
      for (var s = 0; s < 1500; s++) {
        cpu.Step(parallel: false);
      }
      gpu.Step(1500, storm);
      gpu.ReadFlowsBlocking();
      ok &= Compare("+1500 steps with fans in a x3.4 wind", cpu, host);
      Benchmark(shader);
      return ok;
    }

    /// <summary>Times GPU steps on a BreezeLab-sized grid (256 x 256 x 22 cells, full momentum).</summary>
    private static void Benchmark(ComputeShader shader) {
      var grid = new WindGrid(256, 256, 26, 1, 1, 4);
      for (var y = 0; y < 256; y++) {
        for (var x = 0; x < 256; x++) {
          var h = (x / 32 + y / 32) % 3 == 0 ? 6 : 0;  // a field of blocks
          for (var z = 0; z < h; z++) {
            grid.Solidity[grid.Index(x, y, z)] = 255;
          }
        }
      }
      var host = new AirFlowSimulation(grid, AirFlowParams.Default, buildFaceData: false);
      host.SetReference((cx, cy, cz) => 0.6f + 0.02f * cz, 0.4f, parallel: false);
      using var gpu = new GpuAirFlow(shader, host);
      gpu.UploadSolidity();
      gpu.UploadReference();
      gpu.BuildFaces();
      gpu.ResetToReference(1f);
      gpu.Step(10, AirFlowParams.Default);
      gpu.ReadFlowsBlocking();  // warm caches / pipeline
      const int steps = 200;
      var watch = System.Diagnostics.Stopwatch.StartNew();
      gpu.Step(steps, AirFlowParams.Default);
      var benchSmog = SmogParams.Default;
      benchSmog.SourceRate = 0.4f;
      benchSmog.Settling = 0.1f;
      benchSmog.SettlingInvCalm2 = 10f;
      benchSmog.VerticalMixing = 0.25f;
      gpu.SmogStep(steps / 4, benchSmog);
      gpu.ReadFlowsBlocking();
      var ms = watch.Elapsed.TotalMilliseconds;
      Debug.Log($"[Parity] benchmark {grid.Nx}x{grid.Ny}x{grid.Nz} = {grid.CellCount:N0} cells: {steps} air steps "
                + $"+ {steps / 4} smog steps in {ms:F0} ms = {ms / steps:F2} ms per air step (incl. readback)");
    }

    private static bool Compare(string label, AirFlowSimulation cpu, AirFlowSimulation host) =>
        CompareArrays(label + " / x faces", cpu.FlowsX, host.FlowsX)
        & CompareArrays(label + " / y faces", cpu.FlowsY, host.FlowsY)
        & CompareArrays(label + " / z faces", cpu.FlowsZ, host.FlowsZ);

    private static bool CompareArrays(string label, float[] expected, float[] actual) {
      float maxDiff = 0f, maxValue = 0f;
      var worst = -1;
      var nans = 0;
      for (var i = 0; i < expected.Length; i++) {
        if (float.IsNaN(actual[i])) {
          nans++;
          continue;
        }
        var diff = Math.Abs(expected[i] - actual[i]);
        if (diff > maxDiff) {
          maxDiff = diff;
          worst = i;
        }
        maxValue = Math.Max(maxValue, Math.Abs(expected[i]));
      }
      var pass = nans == 0 && maxDiff <= Tolerance * Math.Max(maxValue, 1e-3f);
      Debug.Log($"[Parity] {(pass ? "ok  " : "FAIL")} {label}: max |diff| {maxDiff:E2} (largest value {maxValue:F3}"
                + (worst >= 0 ? $", worst at {worst}: cpu {expected[worst]:F5} gpu {actual[worst]:F5}" : "")
                + (nans > 0 ? $", {nans} NaN" : "") + ")");
      return pass;
    }

  }
}
