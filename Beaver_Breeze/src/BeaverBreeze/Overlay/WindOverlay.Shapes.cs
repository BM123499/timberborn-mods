using System.Collections.Generic;
using System.Threading.Tasks;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Visuals;
using BeaverBreeze.Wind;
using UnityEngine;

namespace BeaverBreeze.Overlay {
  // The overlay's shapes: wind arrows (both views) and the 3D view's pressure / smog puffs. They are built on a
  // worker thread (the arrow refinement reads every cell, ~1.4 M in 3D) into one mesh, a child of the slice.
  public partial class WindOverlay {

    /// <summary>Arrow blocks split twice at most: 2 x _spacing down to _spacing / 2.</summary>
    private const int ArrowLevels = 2;

    private static readonly Color32 ArrowColor = new(255, 255, 255, 230);
    private static readonly Color32 OutlineColor = new(0, 0, 0, 200);

    /// <summary>
    /// Fixed jets (live air flow off) are drawn apart from the wind: orange, one arrow per cell, since they are not
    /// part of the wind pattern. With the live air flow the fans are in the air itself, so the normal arrows show
    /// them and nothing extra is drawn.
    /// </summary>
    private static readonly Color32 FanColor = new(255, 140, 30, 240);

    private GameObject _shapesObject;
    private Mesh _shapesMesh;
    private Material _shapesMaterial;
    private readonly MeshBuilder _shapes = new();  // filled by the job, applied on the main thread

    private Task<(int Count, double Ms)> _shapesJob;
    private ShapesRequest _shapesJobRequest;
    private ShapesRequest _queuedShapes;
    private bool _logShapes;

    /// <summary>Everything a shapes job reads, taken on the main thread.</summary>
    private sealed class ShapesRequest {
      public OverlayView View;
      public bool Flat;
      public WindGrid Grid;
      public IAirCells Cells;       // wind arrows
      public SmogSimulation Smog;   // smog puffs
      public AirFlowSimulation Air; // pressure puffs
      public int Cz0, Cz1, FineXy, FineZ, Top, Spacing;
      public List<FanCell> Fans;
    }

    private readonly struct FanCell {
      public readonly int Cx, Cy, Cz;
      public readonly Vector2 Direction;
      public readonly float Speed;

      public FanCell(int cx, int cy, int cz, Vector2 direction, float speed) {
        Cx = cx;
        Cy = cy;
        Cz = cz;
        Direction = direction;
        Speed = speed;
      }
    }

    private void Redraw3D(WindField field, float angle) {
      if (_topLevel < 0) {
        _topLevel = field.SkyZ;
      }
      // Hide the slice; the shapes live in world space.
      _sliceRenderer.enabled = false;
      _slice.transform.position = Vector3.zero;
      if (!EnsureShapesObject()) {
        return;
      }
      _logShapes |= _drawn.View3D != _view3D || _drawn.Spacing != _spacing || _drawn.TopLevel != _topLevel
                    || _drawn.View != _view;
      var g = field.Grid;
      // Respect the game's layer cut: tiles at z <= MaxVisibleLevel are shown.
      var top = Mathf.Min(Mathf.Min(_topLevel, field.SkyZ), _levelVisibilityService.MaxVisibleLevel);
      var half = Mathf.Max(1, _spacing / 2);
      RequestShapes(new ShapesRequest {
          View = _view, Flat = false, Grid = g, Top = top, Spacing = _spacing,
          Cells = _view == OverlayView.Wind ? WindCells(field, angle) : null,
          Smog = SmogView ? _smogService.Simulation : null, Air = PressureView ? _airFlowService.Simulation : null,
          Cz0 = 0, Cz1 = top < g.BaseZ ? -1 : g.CellZ(top),
          FineXy = Mathf.Max(1, half / g.CellSize), FineZ = Mathf.Max(1, half / g.LayerHeight),
          Fans = FanCells(g, -1),
      });
    }

    /// <summary>
    /// Flat arrows on the slice showing where the air flows (horizontally), adaptive like the 3D ones: one per
    /// 2 x _spacing tiles where the air is uniform, down to _spacing / 2 where it turns or the pressure changes.
    /// Length grows with speed, and with the block they stand for.
    /// </summary>
    private void RequestFlatArrows(WindField field, float angle) {
      if (!EnsureShapesObject()) {
        return;
      }
      var g = field.Grid;
      var cz = g.CellZ(_level);
      RequestShapes(new ShapesRequest {
          View = _view, Flat = true, Grid = g, Cells = WindCells(field, angle), Cz0 = cz, Cz1 = cz, Spacing = _spacing,
          FineXy = Mathf.Max(1, Mathf.Max(1, _spacing / 2) / g.CellSize), FineZ = 1, Fans = FanCells(g, cz),
      });
    }

    /// <summary>Starts a job, or queues it (latest wins) while one runs.</summary>
    private void RequestShapes(ShapesRequest request) {
      if (_shapesJob != null) {
        _queuedShapes = request;
        return;
      }
      _shapesJobRequest = request;
      _shapesJob = Task.Run(() => {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var count = BuildShapes(request, _shapes);
        return (count, watch.Elapsed.TotalMilliseconds);
      });
    }

    /// <summary>Main thread, every frame: shows a finished job if it still fits the view, starts the next.</summary>
    private void PollShapes() {
      if (_shapesJob == null || !_shapesJob.IsCompleted) {
        return;
      }
      var job = _shapesJob;
      var request = _shapesJobRequest;
      _shapesJob = null;
      if (job.IsFaulted) {
        Debug.LogError("[BeaverBreeze] Wind overlay shapes failed: " + job.Exception);
      } else if (Visible && _shapesMesh != null && request.Flat == !_view3D && request.View == _view) {
        using var perf = BreezePerf.OverlayRedraw.Measure();
        _shapes.ApplyTo(_shapesMesh);
        if (_logShapes && !request.Flat) {
          _logShapes = false;
          var (count, ms) = job.Result;
          Debug.Log($"[BeaverBreeze] 3D {request.View} overlay: {count} items, {_shapes.Vertices.Count} vertices, "
                    + $"built in {ms:F0} ms on a worker");
        }
      }
      if (_queuedShapes != null) {
        var next = _queuedShapes;
        _queuedShapes = null;
        RequestShapes(next);
      }
    }

    private bool EnsureShapesObject() {
      if (_shapesObject != null) {
        return true;
      }
      if (_slice == null || _sliceMaterial == null) {
        return false;
      }
      _shapesMaterial = TransparentMaterial(_sliceMaterial.shader, 3001);
      _shapesMesh = new Mesh { name = "BeaverBreezeWindArrows", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
      _shapesObject = RenderObjects.CreateMeshObject("BeaverBreezeWindArrows", _slice.transform, _shapesMesh,
                                                     _shapesMaterial);
      _shapesObject.transform.localPosition = new Vector3(0f, 0.02f, 0f);
      return true;
    }

    /// <summary>
    /// Cells of the fixed jets (cell coordinates, horizontal direction, speed in average-wind units), on one cell
    /// level or all (level &lt; 0); null while the live air flow runs.
    /// </summary>
    private List<FanCell> FanCells(WindGrid g, int level) {
      var fans = _airFlowService.IsReady ? null : FanService.Instance?.Field;
      if (fans == null || !fans.Active) {
        return null;
      }
      var cells = new List<FanCell>();
      var fg = fans.Grid;
      foreach (var i in fans.Cells) {
        var cz = i / (fg.Nx * fg.Ny);
        if (level >= 0 && cz != level) {
          continue;
        }
        fans.Velocity(i, out var vx, out var vy);
        var speed = Mathf.Sqrt(vx * vx + vy * vy);
        if (speed >= 0.05f) {
          cells.Add(new FanCell(i % fg.Nx, i / fg.Nx % fg.Ny, cz, new Vector2(vx / speed, vy / speed), speed));
        }
      }
      return cells;
    }

    // ---- On the worker ----------------------------------------------------------------------------------

    /// <summary>Fills mesh with the request's shapes; returns how many items (arrows or puffs) it drew.</summary>
    private static int BuildShapes(ShapesRequest r, MeshBuilder mesh) {
      mesh.Clear();
      var count = 0;
      if (r.Flat || r.View == OverlayView.Wind) {
        var blocks = new List<ArrowBlock>();
        if (r.Cz1 >= r.Cz0) {
          ArrowRefinement.Build(r.Cells, r.Grid, r.Cz0, r.Cz1, r.FineXy, r.FineZ, ArrowLevels, r.Flat, blocks);
        }
        foreach (var a in blocks) {
          if (r.Flat) {
            DrawFlat(mesh, a, r.View);
          } else {
            Draw3D(mesh, a);
          }
        }
        count = blocks.Count;
      } else {
        count = AddPuffs(mesh, r);
      }
      AddFanArrows(mesh, r);
      return count;
    }

    /// <summary>A refined block's arrow on the slice.</summary>
    private static void DrawFlat(MeshBuilder mesh, ArrowBlock a, OverlayView view) {
      var flow = new Vector2(a.Vx, a.Vy);
      var speed = flow.magnitude;
      // Wind view: tinted by speed (outlined, so they read on a slice of the same colours); other views white.
      var tint = ArrowColor;
      if (view == OverlayView.Wind) {
        tint = OverlayColors.Wind(speed);
        tint.a = 255;
      }
      AddOutlinedArrow(mesh, new Vector2(a.X, a.Y), flow.normalized, a.Size * 0.9f * OverlayColors.ArrowScale(speed),
                       tint, 0.12f * Mathf.Sqrt(a.Size / 4f));
    }

    /// <summary>A refined block's arrow in the air, coloured by speed.</summary>
    private static void Draw3D(MeshBuilder mesh, ArrowBlock a) {
      var t = OverlayColors.ArrowScale(a.Speed);
      var color = OverlayColors.Wind(a.Speed);
      color.a = 235;
      // Grid (x, y, z-up) -> world (x, z-up, y).
      AddArrow3D(mesh, new Vector3(a.X, a.Z, a.Y), new Vector3(a.Vx, a.Vz, a.Vy).normalized,
                 a.Size * 0.4f * t, (0.025f + 0.05f * t) * Mathf.Sqrt(a.Size / 4f), color);
    }

    /// <summary>Smog or pressure puffs, one per block of spacing tiles in x, y and z, up to level Top.</summary>
    private static int AddPuffs(MeshBuilder mesh, ShapesRequest r) {
      var g = r.Grid;
      var d = r.Spacing;
      var count = 0;
      // Same spacing vertically as horizontally (blocks start at the lowest level).
      for (var z0 = g.BaseZ; z0 <= r.Top; z0 += d) {
        var midZ = Mathf.Min(z0 + d * 0.5f, r.Top + 0.5f);
        for (var y = d / 2; y < g.MapY; y += d) {
          for (var x = d / 2; x < g.MapX; x += d) {
            // A puff stands for the block of tiles [x - d/2, x + d/2) x [y - d/2, y + d/2) x [z0, z0 + d), centred on
            // it. It shows the block's extreme cell (densest smog, strongest pressure), so features thinner than the
            // spacing (a factory's plume, a wall's pressure layer) never fall between samples.
            var block = new CellBlock(g, x - d / 2, y - d / 2, z0, d, r.Top);
            var color = r.View == OverlayView.Smog
                ? OverlayColors.Smog(r.Smog == null ? 0f : block.MaxSmog(r.Smog), 0.6f)
                : OverlayColors.Pressure(r.Air == null ? 0f : block.StrongestPressure(r.Air), 0.6f);
            if (color.a > 0) {
              // Spanning the whole spacing, so neighbours merge into a continuous haze.
              AddPuff(mesh, new Vector3(x, midZ, y), d * 1.05f, color);
              count++;
            }
          }
        }
      }
      return count;
    }

    /// <summary>The cells under a block of tiles [x0, x0 + d) x [y0, y0 + d) x [z0, min(z0 + d - 1, zTop)].</summary>
    private readonly struct CellBlock {
      private readonly WindGrid _g;
      private readonly int _cx0, _cx1, _cy0, _cy1, _cz0, _cz1;

      public CellBlock(WindGrid g, int x0, int y0, int z0, int d, int zTop) {
        _g = g;
        _cx0 = g.CellX(Mathf.Max(x0, 0));
        _cx1 = g.CellX(Mathf.Min(x0 + d, g.MapX) - 1);
        _cy0 = g.CellY(Mathf.Max(y0, 0));
        _cy1 = g.CellY(Mathf.Min(y0 + d, g.MapY) - 1);
        _cz0 = g.CellZ(z0);
        _cz1 = g.CellZ(Mathf.Min(z0 + d - 1, zTop));
      }

      public float MaxSmog(SmogSimulation smog) {
        var max = 0f;
        for (var cz = _cz0; cz <= _cz1; cz++) {
          for (var cy = _cy0; cy <= _cy1; cy++) {
            for (var cx = _cx0; cx <= _cx1; cx++) {
              max = Mathf.Max(max, smog.Concentration(cx, cy, cz));
            }
          }
        }
        return max;
      }

      /// <summary>The open cell's pressure of largest magnitude (signed).</summary>
      public float StrongestPressure(AirFlowSimulation air) {
        var best = 0f;
        for (var cz = _cz0; cz <= _cz1; cz++) {
          for (var cy = _cy0; cy <= _cy1; cy++) {
            for (var cx = _cx0; cx <= _cx1; cx++) {
              if (air.IsSolid(_g.Index(cx, cy, cz))) {
                continue;
              }
              var p = air.Pressure(cx, cy, cz);
              if (Mathf.Abs(p) > Mathf.Abs(best)) {
                best = p;
              }
            }
          }
        }
        return best;
      }
    }

    private static void AddFanArrows(MeshBuilder mesh, ShapesRequest r) {
      if (r.Fans == null) {
        return;
      }
      var g = r.Grid;
      foreach (var f in r.Fans) {
        var t = Mathf.Sqrt(Mathf.Clamp01(f.Speed / OverlayColors.MaxRelative));
        var length = g.CellSize * 0.85f * Mathf.Max(0.4f, t);
        if (r.Flat) {
          AddOutlinedArrow(mesh, new Vector2((f.Cx + 0.5f) * g.CellSize, (f.Cy + 0.5f) * g.CellSize), f.Direction,
                           length, FanColor, 0.08f);
          continue;
        }
        var z = g.BaseZ + f.Cz * g.LayerHeight;
        if (z <= r.Top) {
          AddArrow3D(mesh, new Vector3((f.Cx + 0.5f) * g.CellSize, z + 0.5f, (f.Cy + 0.5f) * g.CellSize),
                     new Vector3(f.Direction.x, 0f, f.Direction.y), length, 0.03f + 0.04f * t, FanColor);
        }
      }
    }

    // ---- Shapes -------------------------------------------------------------------------------------------

    /// <summary>Puff: three crossed squares (two upright, one flat) so it reads from any angle.</summary>
    private static void AddPuff(MeshBuilder mesh, Vector3 center, float size, Color32 color) {
      var h = size * 0.5f;
      mesh.AddQuad(center, new Vector3(h, 0f, 0f), new Vector3(0f, h, 0f), color);
      mesh.AddQuad(center, new Vector3(0f, 0f, h), new Vector3(0f, h, 0f), color);
      mesh.AddQuad(center, new Vector3(h, 0f, 0f), new Vector3(0f, 0f, h), color);
    }

    /// <summary>Arrow made of two crossed flat arrows (horizontal + vertical plane) so it reads from any angle.</summary>
    private static void AddArrow3D(MeshBuilder mesh, Vector3 center, Vector3 direction, float length, float halfWidth,
                                   Color32 color) {
      var side = Vector3.Cross(direction, Vector3.up);
      side = side.sqrMagnitude < 1e-4f ? Vector3.right : side.normalized;
      var up = Vector3.Cross(side, direction).normalized;
      var headLength = Mathf.Min(length * 0.35f, Mathf.Max(0.5f, length * 0.2f));
      var tail = center - direction * (length * 0.5f);
      var tip = center + direction * (length * 0.5f);
      var neck = tip - direction * headLength;
      mesh.AddArrow(tail, neck, tip, side * halfWidth, 3f, color);
      mesh.AddArrow(tail, neck, tip, up * halfWidth, 3f, color);
    }

    /// <summary>A flat arrow on the slice over a dark, slightly larger one, so it stands out on any colour.</summary>
    private static void AddOutlinedArrow(MeshBuilder mesh, Vector2 center, Vector2 direction, float length,
                                         Color32 color, float halfWidth) {
      AddFlatArrow(mesh, center, direction, length + 0.25f, OutlineColor, halfWidth + 0.06f);
      AddFlatArrow(mesh, center, direction, length, color, halfWidth);
    }

    /// <summary>A flat arrow in the slice's plane (grid x, y -> local x, z).</summary>
    private static void AddFlatArrow(MeshBuilder mesh, Vector2 center, Vector2 direction, float length, Color32 color,
                                     float halfWidth) {
      static Vector3 Local(Vector2 p) => new(p.x, 0f, p.y);
      var headLength = Mathf.Min(length * 0.4f, Mathf.Max(1.2f, length * 0.25f));
      var tail = center - direction * (length * 0.5f);
      var tip = center + direction * (length * 0.5f);
      var neck = tip - direction * headLength;
      mesh.AddArrow(Local(tail), Local(neck), Local(tip), Local(new Vector2(-direction.y, direction.x) * halfWidth),
                    3.5f, color);
    }
  }
}
