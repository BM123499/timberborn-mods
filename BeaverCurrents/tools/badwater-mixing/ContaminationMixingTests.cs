using System;
using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class ContaminationMixingTests {

    private const int W = 12, H = 12;
    private const float Dt = 0.3f, N = 0.025f;

    /// <summary>A W x H grid: x and y face flows, depths, contamination; cells marked closed are cut off.</summary>
    private sealed class Grid : IMixingCells {
      public readonly float[] Qx = new float[W * H], Qy = new float[W * H], Depths = new float[W * H],
                              C = new float[W * H];
      public readonly bool[] Closed = new bool[W * H];

      public Grid(float depth, float qx = 0f) {
        for (var i = 0; i < W * H; i++) {
          Depths[i] = depth;
          Qx[i] = qx;
        }
      }

      private static float At(float[] a, int cell) => cell >= 0 && cell < a.Length ? a[cell] : 0f;
      public float FlowX(int cell) => At(Qx, cell);
      public float FlowY(int cell) => At(Qy, cell);
      public float Depth(int cell) => At(Depths, cell);
      public float Contamination(int cell) => At(C, cell);
      public bool Connected(int cell, int neighbour) =>
          neighbour >= 0 && neighbour < W * H && !Closed[cell] && !Closed[neighbour];
    }

    private static int Cell(int i, int j) => i + j * W;

    private static float Change(Grid g, int cell, float roughness = N) =>
        ContaminationMixing.CellChange(g, cell, W, roughness, Dt);

    [Fact]
    public void StillWaterIsLeftToTheGame() {
      var g = new Grid(1f);
      g.C[Cell(5, 5)] = 1f;
      Assert.Equal(0f, Change(g, Cell(5, 5)));
      Assert.Equal(0f, Change(g, Cell(6, 5)));
    }

    [Fact]
    public void RunningWaterMixesAcrossAtTheBedsRate() {
      // A uniform 0.5 m/s current in 1 m of water: no shear, only the bed's 0.6 u* h.
      var g = new Grid(1f, 0.5f);
      g.C[Cell(5, 5)] = 1f;
      var d = ContaminationMixing.BedCoefficient * (float) Math.Sqrt(WaterMomentum.Gravity) * N * 0.5f;
      Assert.Equal(d * Dt, Change(g, Cell(5, 6)), 5);
      Assert.Equal(-4f * d * Dt, Change(g, Cell(5, 5)), 5);
      Assert.Equal(0f, Change(g, Cell(5, 5), 0f));
    }

    [Fact]
    public void ShearMixesFasterAndIsCapped() {
      // A jet row along x at 2 m/s beside still water: the edge mixes at C² x 2 / 0.7 (capped at 0.125 per step).
      var g = new Grid(1f);
      for (var i = 0; i < W; i++) {
        g.Qx[Cell(i, 5)] = 2f;
      }
      g.C[Cell(5, 6)] = 1f;
      var d = ContaminationMixing.Diffusivity(2f, 1f, 1f, N);
      Assert.True(d > WaterMomentum.MixingConstant * WaterMomentum.MixingConstant * 2f / 0.7f);
      var k = Math.Min(ContaminationMixing.MaxPerFace, d * Dt);
      Assert.Equal(k, Change(g, Cell(5, 5)), 4);
      Assert.Equal(ContaminationMixing.MaxPerFace, k);
    }

    [Fact]
    public void WhatOneCellGainsTheOtherLoses() {
      // Different depths and a shear: the contamination (x depth) moved stays the same in total.
      var g = new Grid(1f, 0.8f);
      g.Depths[Cell(5, 6)] = 0.4f;
      g.Qx[Cell(5, 6)] = 0.1f;
      g.C[Cell(5, 5)] = 0.9f;
      g.C[Cell(5, 6)] = 0.2f;
      var total = 0f;
      for (var j = 0; j < H; j++) {
        for (var i = 0; i < W; i++) {
          total += Change(g, Cell(i, j)) * g.Depths[Cell(i, j)];
        }
      }
      Assert.Equal(0f, total, 5);
    }

    [Fact]
    public void ClosedOrShallowNeighboursTakeNothing() {
      var g = new Grid(1f, 0.5f);
      g.C[Cell(5, 6)] = 1f;
      g.Closed[Cell(5, 6)] = true;
      Assert.Equal(0f, Change(g, Cell(5, 5)));
      var shallow = new Grid(1f, 0.5f);
      shallow.C[Cell(5, 6)] = 1f;
      shallow.Depths[Cell(5, 6)] = 0.05f;
      Assert.Equal(0f, Change(shallow, Cell(5, 5)));
    }

    [Fact]
    public void OverlayBandsReadAsTenPercentSteps() {
      Assert.Equal(-1, ContaminationScale.Band(0f));
      Assert.Equal(-1, ContaminationScale.Band(0.009f));
      Assert.Equal(0, ContaminationScale.Band(0.05f));
      Assert.Equal(3, ContaminationScale.Band(0.35f));
      Assert.Equal(9, ContaminationScale.Band(0.95f));
      Assert.Equal(9, ContaminationScale.Band(1f));
      Assert.Equal(0f, ContaminationScale.Position(0f));
      Assert.Equal(1f, ContaminationScale.Position(1f));
    }
  }
}
