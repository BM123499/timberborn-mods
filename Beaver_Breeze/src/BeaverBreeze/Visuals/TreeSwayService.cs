using System.Collections.Generic;
using System.Reflection;
using BeaverBreeze.Core;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Settings;
using BeaverBreeze.Wind;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Rendering;
using Timberborn.SingletonSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Plants (trees, bushes, crops) sway with the local wind instead of all the same. The game's vegetation shader
  /// sways every plant by its material's _WindModifier, boosted up to x1.5 by the global _WindStrength in strong
  /// weather. Here each plant samples the air at its crown and gets a copy of its material with _WindModifier
  /// times its sway level (Core/TreeSway: 11 steps), shared by every plant on that level, so the draw batching
  /// stays as it is; the global boost is set to 0 (TreeSwayPatches), the levels include it.
  /// The game also swaps plant materials (highlight, grey when dead) through its ColoredMaterialCache: our copies
  /// are registered there as colourings of the game's original material, so the game recolours from the
  /// original (no endless copies of copies), and we then put the plant's level back on top.
  /// Main thread, a slice of the plants per frame (a full round about twice a second).
  /// </summary>
  public class TreeSwayService : ILoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    public static TreeSwayService Instance { get; private set; }

    /// <summary>Plants sway with the local wind (the global boost is off).</summary>
    public static bool Active { get; private set; }

    private const string VegetationShader = "Shader Graphs/VegetationURP";
    private const string VariantTag = " [breeze sway ";
    private static readonly int WindModifierId = Shader.PropertyToID("_WindModifier");
    private static readonly int WindStrengthId = Shader.PropertyToID("_WindStrength");

    /// <summary>Frames for a full round over every plant.</summary>
    private const int FramesPerRound = 30;
    private const int MinPerFrame = 100;
    private const int MaxPerFrame = 2000;

    /// <summary>Height of the sampled air above the plant's block (tiles): about a tree's crown.</summary>
    private const float CrownHeight = 1.5f;

    /// <summary>Plants initialised before this service was ready, or between frames (TreeSwayPatches).</summary>
    private static readonly List<BaseComponent> Pending = new();

    private readonly BeaverBreezeSettings _settings;
    private readonly AirFlowService _airFlowService;
    private readonly WindFieldService _windFieldService;
    private readonly WindService _windService;
    private readonly Dictionary<Material, Material> _coloredToInitial;

    private sealed class Plant {
      public BaseComponent Model;
      public Vector3 Point;
      public MeshRenderer[] Renderers;
      public int Level = -1;
    }

    private readonly struct Variant {
      public readonly Material Origin;
      public readonly int Level;

      public Variant(Material origin, int level) {
        Origin = origin;
        Level = level;
      }
    }

    private readonly List<Plant> _plants = new();
    private int _cursor;

    /// <summary>Our copies: copy -> the material it was made from and its level.</summary>
    private readonly Dictionary<Material, Variant> _ours = new();
    private readonly Dictionary<(Material, int), Material> _variants = new();
    private readonly Dictionary<Shader, bool> _vegetationShaders = new();
    /// <summary>The game's colourings whose sway was reset to their original's.</summary>
    private readonly HashSet<Material> _checkedColorings = new();
    private readonly List<Material> _materials = new();
    private bool _active;
    private bool _logged;

    public TreeSwayService(BeaverBreezeSettings settings, AirFlowService airFlowService,
                           WindFieldService windFieldService, WindService windService,
                           ColoredMaterialCache coloredMaterialCache) {
      _settings = settings;
      _airFlowService = airFlowService;
      _windFieldService = windFieldService;
      _windService = windService;
      _coloredToInitial = typeof(ColoredMaterialCache)
          .GetField("_coloredToInitial", BindingFlags.NonPublic | BindingFlags.Instance)
          ?.GetValue(coloredMaterialCache) as Dictionary<Material, Material>;
      if (_coloredToInitial == null) {
        Debug.LogWarning("[BeaverBreeze] ColoredMaterialCache not readable: plants keep the game's sway");
      }
    }

    /// <summary>Called for every plant model once it is initialised (TreeSwayPatches).</summary>
    public static void Register(BaseComponent model) {
      lock (Pending) {
        Pending.Add(model);
      }
    }

    public int PlantCount => _plants.Count;
    public int MaterialCount => _ours.Count;

    public void Load() {
      Instance = this;
    }

    public void Unload() {
      if (Instance == this) {
        Instance = null;
      }
      Active = false;
      lock (Pending) {
        Pending.Clear();
      }
      // The game's ColoredMaterialCache destroys its colourings on unload, ours included.
      foreach (var material in _ours.Keys) {
        if (material) {
          Object.Destroy(material);
        }
      }
      _ours.Clear();
      _variants.Clear();
      _plants.Clear();
    }

    public void UpdateSingleton() {
      using var perf = BreezePerf.TreeSway.Measure();
      var wanted = _settings.TreeSway.Value && _coloredToInitial != null;
      if (wanted != _active) {
        _active = wanted;
        Active = wanted;
        if (!wanted) {
          RestoreAll();
          Shader.SetGlobalFloat(WindStrengthId, _windService.WindStrength);
        }
      }
      TakePending();
      if (!_active || _plants.Count == 0) {
        return;
      }
      var count = Mathf.Clamp(_plants.Count / FramesPerRound, MinPerFrame, MaxPerFrame);
      for (var n = 0; n < count && _plants.Count > 0; n++) {
        if (_cursor >= _plants.Count) {
          _cursor = 0;
          if (!_logged) {
            _logged = true;
            Debug.Log($"[BeaverBreeze] Tree sway: {_plants.Count} plants, {_ours.Count} sway materials");
          }
        }
        var plant = _plants[_cursor];
        if (!plant.Model) {
          // Removed from the map: swap the last one in.
          _plants[_cursor] = _plants[_plants.Count - 1];
          _plants.RemoveAt(_plants.Count - 1);
          continue;
        }
        _cursor++;
        Visit(plant);
      }
    }

    private void TakePending() {
      lock (Pending) {
        foreach (var model in Pending) {
          if (model) {
            Add(model);
          }
        }
        Pending.Clear();
      }
    }

    private void Add(BaseComponent model) {
      var renderers = model.GameObject.GetComponentsInChildren<MeshRenderer>(true);
      var kept = new List<MeshRenderer>(renderers.Length);
      foreach (var renderer in renderers) {
        renderer.GetSharedMaterials(_materials);
        foreach (var material in _materials) {
          if (material && IsVegetation(material)) {
            kept.Add(renderer);
            break;
          }
        }
      }
      _materials.Clear();
      if (kept.Count == 0) {
        return;
      }
      var block = model.GetComponent<BlockObject>();
      var c = block != null ? block.Coordinates : Vector3Int.RoundToInt(model.Transform.position);
      _plants.Add(new Plant {
          Model = model, Renderers = kept.ToArray(),
          Point = new Vector3(c.x + 0.5f, c.y + 0.5f, c.z + CrownHeight),
      });
    }

    private bool IsVegetation(Material material) {
      var shader = material.shader;
      if (shader == null) {
        return false;
      }
      if (!_vegetationShaders.TryGetValue(shader, out var vegetation)) {
        vegetation = shader.name == VegetationShader && material.HasProperty(WindModifierId);
        _vegetationShaders[shader] = vegetation;
      }
      return vegetation;
    }

    private void Visit(Plant plant) {
      plant.Level = TreeSway.Level(TreeSway.Amplitude(LocalSpeed(plant.Point)), plant.Level);
      foreach (var renderer in plant.Renderers) {
        if (!renderer || !renderer.gameObject.activeInHierarchy) {
          continue;  // a hidden growth stage: done when it shows
        }
        Apply(renderer, plant.Level);
      }
    }

    /// <summary>Local wind speed at a grid point (average-wind units): the live air, else the sweep x the weather.</summary>
    private float LocalSpeed(Vector3 point) {
      var live = _airFlowService.SampleAirSpeed(point);
      if (live.HasValue) {
        return live.Value;
      }
      var weather = _windService.WindStrength / FanService.AverageWindStrength;
      var pattern = _windFieldService.SampleNormalized(point);
      return pattern.HasValue ? pattern.Value * _windFieldService.Gain * weather : weather;
    }

    /// <summary>Puts the level's copy of every vegetation material on the renderer (-1 = the originals).</summary>
    private void Apply(MeshRenderer renderer, int level) {
      renderer.GetSharedMaterials(_materials);
      var changed = false;
      for (var i = 0; i < _materials.Count; i++) {
        var material = _materials[i];
        if (!material) {
          continue;
        }
        var origin = Origin(material);
        if (origin == null) {
          continue;
        }
        var target = level < 0 ? origin : VariantOf(origin, level);
        if (target != material) {
          _materials[i] = target;
          changed = true;
        }
      }
      if (changed) {
        renderer.SetSharedMaterials(_materials);
      }
      _materials.Clear();
    }

    /// <summary>
    /// The game's material behind a renderer's material: itself, or the one our copy was made from. Null when it
    /// isn't ours to change: not a vegetation material, or a per-renderer instance (a tree being cut shakes its own
    /// instance) or a copy of ours made by someone else.
    /// </summary>
    private Material Origin(Material material) {
      if (_ours.TryGetValue(material, out var variant)) {
        return variant.Origin;
      }
      if (!IsVegetation(material)) {
        return null;
      }
      var name = material.name;
      if (name.EndsWith("(Instance)") || name.Contains(VariantTag)) {
        return null;
      }
      if (_checkedColorings.Add(material) && _coloredToInitial.TryGetValue(material, out var initial) && initial) {
        // A colouring made by the game, perhaps from one of our copies: give it back the original's sway.
        material.SetFloat(WindModifierId, initial.GetFloat(WindModifierId));
      }
      return material;
    }

    private Material VariantOf(Material origin, int level) {
      if (_variants.TryGetValue((origin, level), out var variant) && variant) {
        return variant;
      }
      var initial = _coloredToInitial.TryGetValue(origin, out var found) && found ? found : origin;
      variant = new Material(origin) { name = origin.name + VariantTag + level + "]" };
      variant.SetFloat(WindModifierId, initial.GetFloat(WindModifierId) * TreeSway.Levels[level]);
      _variants[(origin, level)] = variant;
      _ours[variant] = new Variant(origin, level);
      // The game recolours our copy from the original (highlight, grey): see the class summary.
      _coloredToInitial[variant] = initial;
      return variant;
    }

    /// <summary>The game's materials back on every plant (setting turned off).</summary>
    private void RestoreAll() {
      foreach (var plant in _plants) {
        if (!plant.Model) {
          continue;
        }
        plant.Level = -1;
        foreach (var renderer in plant.Renderers) {
          if (renderer) {
            Apply(renderer, -1);
          }
        }
      }
    }
  }
}
