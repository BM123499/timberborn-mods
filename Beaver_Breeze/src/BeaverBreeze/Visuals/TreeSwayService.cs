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
using Timberborn.TerrainSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Plants (trees, bushes, crops) sway with the local wind instead of all the same. The game's vegetation shader
  /// sways every plant by its material's _WindModifier, boosted up to x1.5 by the global _WindStrength in strong
  /// weather. Here each plant samples the air at its crown and gets a copy of its material with _WindModifier
  /// times its sway level (Core/TreeSway: 11 steps), shared by every plant on that level, so the draw batching
  /// stays as it is; the global boost is set to 0 (TreeSwayPatches), the levels include it.
  /// A plant the game has shaken (cut, harvested: TreeShaker reads renderer.material) has its own material instance
  /// for good; there is no batching left to keep, so its sway is set on that instance directly (_instanceBase).
  /// The game also swaps plant materials (highlight, grey when dead) through its ColoredMaterialCache: our copies
  /// are registered there as colourings of the game's original material, so the game recolours from the
  /// original (no endless copies of copies), and we then put the plant's level back on top.
  /// Main thread, a slice of the plants per frame (a full round every RoundSeconds). Cheap per plant: plants off
  /// screen are skipped (updated within a round once they show), and a plant's materials are only touched when its
  /// level changed or the game put another material on it.
  /// </summary>
  public class TreeSwayService : IUpdatableSingleton, IUnloadableSingleton {

    /// <summary>Plants sway with the local wind (the global boost is off).</summary>
    public static bool Active { get; private set; }

    private const string VegetationShader = "Shader Graphs/VegetationURP";
    private const string VariantTag = " [breeze sway ";
    private static readonly int WindModifierId = Shader.PropertyToID("_WindModifier");
    private static readonly int WindStrengthId = Shader.PropertyToID("_WindStrength");

    /// <summary>Seconds for a full round over every plant (the air it reads refreshes about twice a second).</summary>
    private const float RoundSeconds = 2f;
    private const int MaxPerFrame = 4000;
    /// <summary>
    /// Longest frame counted toward the slice: after a hitch (a garbage collection, a load) the round just runs late
    /// instead of catching up in one frame (a 1.2 s freeze made the next frame visit 4000 plants: 15 ms).
    /// </summary>
    private const float MaxFrameSeconds = 0.1f;

    /// <summary>Tiles around the screen's ground rectangle still counted as visible (tall trees, hills).</summary>
    private const float ViewMargin = 12f;

    /// <summary>Rounds between checks for removed plants among those off screen.</summary>
    private const int CleanupRounds = 30;

    /// <summary>Height of the sampled air above the plant's block (tiles): about a tree's crown.</summary>
    private const float CrownHeight = 1.5f;

    /// <summary>Plants initialised before this service was ready, or between frames (TreeSwayPatches).</summary>
    private static readonly List<BaseComponent> Pending = new();

    private readonly BeaverBreezeSettings _settings;
    private readonly AirFlowService _airFlowService;
    private readonly WindService _windService;
    private readonly ITerrainService _terrainService;
    private readonly Dictionary<Material, Material> _coloredToInitial;

    private sealed class Plant {
      public BaseComponent Model;
      public Vector3 Point;
      public MeshRenderer[] Renderers;
      /// <summary>Per renderer, the first material it had after our last change (null = check it next visit).</summary>
      public Material[] Applied;
      public int Level = -1;
      public int AppliedLevel = -1;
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
    private float _budget;
    private int _rounds;
    private Rect _view;
    private bool _viewKnown;

    /// <summary>Our copies: copy -> the material it was made from and its level.</summary>
    private readonly Dictionary<Material, Variant> _ours = new();
    private readonly Dictionary<(Material, int), Material> _variants = new();
    private readonly Dictionary<Shader, bool> _vegetationShaders = new();
    // The game's materials, checked once: true = ours to change (vegetation, shared, not a copy). A game colouring
    // of one of our copies gets its original's sway back when first checked.
    private readonly Dictionary<Material, bool> _checked = new();
    private readonly List<Material> _materials = new();
    /// <summary>Per-plant instances (see the class summary) -> their unscaled _WindModifier.</summary>
    private readonly Dictionary<Material, float> _instanceBase = new();
    /// <summary>A few materials left alone (diagnostics: the performance report).</summary>
    private readonly List<string> _refused = new();
    private bool _active;
    private bool _logged;

    public TreeSwayService(BeaverBreezeSettings settings, AirFlowService airFlowService, WindService windService,
                           ColoredMaterialCache coloredMaterialCache, ITerrainService terrainService) {
      _terrainService = terrainService;
      _settings = settings;
      _airFlowService = airFlowService;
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

    public void Unload() {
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
      _viewKnown = TryUpdateView();
      var seconds = Mathf.Min(Time.unscaledDeltaTime, MaxFrameSeconds);
      _budget = Mathf.Min(_budget + _plants.Count * seconds / RoundSeconds, MaxPerFrame);
      var count = (int) _budget;
      _budget -= count;
      for (var n = 0; n < count && _plants.Count > 0; n++) {
        if (_cursor >= _plants.Count) {
          _cursor = 0;
          _rounds++;
          if (!_logged) {
            _logged = true;
            Debug.Log($"[BeaverBreeze] Tree sway: {_plants.Count} plants, {_ours.Count} sway materials");
          }
        }
        var plant = _plants[_cursor];
        var onScreen = OnScreen(plant.Point);
        if ((onScreen || _rounds % CleanupRounds == 0) && !plant.Model) {
          // Removed from the map: swap the last one in.
          _plants[_cursor] = _plants[_plants.Count - 1];
          _plants.RemoveAt(_plants.Count - 1);
          continue;
        }
        _cursor++;
        if (onScreen) {
          Visit(plant);
        }
      }
    }

    /// <summary>
    /// Whether a plant (grid point) is near the screen: inside the screen's ground rectangle plus ViewMargin. True for
    /// every plant when the view isn't known (no camera, looking at the horizon).
    /// </summary>
    private bool OnScreen(Vector3 point) =>
        !_viewKnown || (point.x >= _view.xMin && point.x <= _view.xMax && point.y >= _view.yMin && point.y <= _view.yMax);

    /// <summary>Ground rectangle (tiles) under the screen: its corners cast onto mid-terrain height, plus ViewMargin.</summary>
    private bool TryUpdateView() {
      var camera = Camera.main;
      if (camera == null) {
        return false;
      }
      var plane = (_terrainService.MinTerrainHeight + _terrainService.MaxTerrainHeight) * 0.5f;
      float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
      for (var i = 0; i < 4; i++) {
        var ray = camera.ViewportPointToRay(new Vector3(i % 2 == 0 ? -0.05f : 1.05f, i < 2 ? -0.05f : 1.05f));
        if (ray.direction.y > -0.05f) {
          return false;  // a corner sees the horizon: everything may be in view
        }
        var hit = ray.origin + ray.direction * ((plane - ray.origin.y) / ray.direction.y);
        minX = Mathf.Min(minX, hit.x);
        maxX = Mathf.Max(maxX, hit.x);
        minY = Mathf.Min(minY, hit.z);
        maxY = Mathf.Max(maxY, hit.z);
      }
      var margin = ViewMargin + (_terrainService.MaxTerrainHeight - _terrainService.MinTerrainHeight) * 0.5f;
      _view = Rect.MinMaxRect(minX - margin, minY - margin, maxX + margin, maxY + margin);
      return true;
    }

    /// <summary>Plants tracked, plants swaying with a level of their own, and sway materials (performance report).</summary>
    public string Describe() {
      var swaying = 0;
      foreach (var plant in _plants) {
        if (plant.AppliedLevel >= 0) {
          swaying++;
        }
      }
      return $"tree sway {(_active ? "on" : "off")}: {_plants.Count} plants, {swaying} with a sway level, "
             + $"{_ours.Count} sway materials, {_instanceBase.Count} plant-own materials swaying"
             + (_refused.Count > 0 ? $"; materials left alone, e.g. {string.Join("; ", _refused)}" : "");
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
          Model = model, Renderers = kept.ToArray(), Applied = new Material[kept.Count],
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

    /// <summary>
    /// Updates a plant's level; touches a renderer's materials only when the level changed or its first material is
    /// no longer the one left there last time (the game swapped it: highlight, dead, new growth stage).
    /// </summary>
    private void Visit(Plant plant) {
      plant.Level = TreeSway.Level(TreeSway.Amplitude(LocalSpeed(plant.Point)), plant.Level);
      var levelChanged = plant.Level != plant.AppliedLevel;
      var renderers = plant.Renderers;
      for (var r = 0; r < renderers.Length; r++) {
        var renderer = renderers[r];
        if (!renderer) {
          continue;
        }
        var first = renderer.sharedMaterial;
        if (!levelChanged && first == plant.Applied[r] && first != null) {
          continue;
        }
        if (!renderer.gameObject.activeInHierarchy) {
          plant.Applied[r] = null;  // a hidden growth stage: done when it shows
          continue;
        }
        Apply(renderer, plant.Level);
        plant.Applied[r] = renderer.sharedMaterial;
      }
      plant.AppliedLevel = plant.Level;
    }

    /// <summary>Local wind speed at a grid point (average-wind units); the weather's before any wind field exists.</summary>
    private float LocalSpeed(Vector3 point) =>
        _airFlowService.SampleWindSpeed(point) ?? _windService.WindStrength / WindUnits.AverageStrength;

    /// <summary>Puts the level's copy of every vegetation material on the renderer (-1 = the originals).</summary>
    private void Apply(MeshRenderer renderer, int level) {
      renderer.GetSharedMaterials(_materials);
      var changed = false;
      for (var i = 0; i < _materials.Count; i++) {
        var material = _materials[i];
        if (!material) {
          continue;
        }
        if (_instanceBase.TryGetValue(material, out var unscaled) || TryInstance(material, out unscaled)) {
          material.SetFloat(WindModifierId, level < 0 ? unscaled : unscaled * TreeSway.Levels[level]);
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
      if (!_checked.TryGetValue(material, out var changeable)) {
        var name = material.name;  // allocates: read once per material
        changeable = IsVegetation(material) && !name.EndsWith("(Instance)") && !name.Contains(VariantTag);
        _checked[material] = changeable;
        if (!changeable && _refused.Count < 8) {
          _refused.Add($"{name} (vegetation {IsVegetation(material)})");
        }
        if (changeable && _coloredToInitial.TryGetValue(material, out var initial) && initial) {
          // A colouring made by the game, perhaps from one of our copies: give it back the original's sway.
          material.SetFloat(WindModifierId, initial.GetFloat(WindModifierId));
        }
      }
      return changeable ? material : null;
    }

    /// <summary>
    /// A vegetation material instance of one plant (name ends with "(Instance)"): remembers its unscaled sway. An
    /// instance made from one of our level copies gets its original's sway, not the copy's.
    /// </summary>
    private bool TryInstance(Material material, out float unscaled) {
      unscaled = 0f;
      if (_checked.ContainsKey(material) || _ours.ContainsKey(material)) {
        return false;  // known already: a shared material or our copy (Origin's case), or neither
      }
      var name = material.name;  // allocates: once per material
      if (!IsVegetation(material) || !name.EndsWith("(Instance)")) {
        return false;
      }
      unscaled = material.GetFloat(WindModifierId);
      foreach (var pair in _ours) {
        if (pair.Key && name.StartsWith(pair.Key.name)) {
          var initial = _coloredToInitial.TryGetValue(pair.Value.Origin, out var found) && found ? found
              : pair.Value.Origin;
          unscaled = initial.GetFloat(WindModifierId);
          break;
        }
      }
      _instanceBase[material] = unscaled;
      _checked[material] = false;
      return true;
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
      foreach (var pair in _instanceBase) {
        if (pair.Key) {
          pair.Key.SetFloat(WindModifierId, pair.Value);
        }
      }
      foreach (var plant in _plants) {
        if (!plant.Model) {
          continue;
        }
        plant.Level = -1;
        plant.AppliedLevel = -1;
        for (var r = 0; r < plant.Renderers.Length; r++) {
          var renderer = plant.Renderers[r];
          plant.Applied[r] = null;
          if (renderer) {
            Apply(renderer, -1);
          }
        }
      }
    }
  }
}
