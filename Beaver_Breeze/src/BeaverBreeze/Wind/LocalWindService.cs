using System.Runtime.CompilerServices;
using BeaverBreeze.Core;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.SingletonSystem;
using Timberborn.TerrainSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Local wind strength at a building. M2: height bonus only (no grid yet).
  /// Exposed statically because Harmony patches are static.
  /// </summary>
  public class LocalWindService : ILoadableSingleton, IUnloadableSingleton {

    /// <summary>Levels above the highest terrain at which wind reaches full free-stream strength.</summary>
    private const int SkyMargin = 3;

    public static LocalWindService Instance { get; private set; }

    private readonly WindService _windService;
    private readonly ITerrainService _terrainService;
    private readonly ConditionalWeakTable<BaseComponent, BlockObject> _blockObjects = new();

    public LocalWindService(WindService windService, ITerrainService terrainService) {
      _windService = windService;
      _terrainService = terrainService;
    }

    public void Load() {
      Instance = this;
      Debug.Log("[BeaverBreeze] LocalWindService loaded");
    }

    public void Unload() {
      if (Instance == this) {
        Instance = null;
      }
    }

    /// <summary>Local strength for a component on a building (windmill, rotor animator, ...).</summary>
    public float GetStrength(BaseComponent component) {
      var blockObject = _blockObjects.GetValue(component, c => c.GetComponent<BlockObject>());
      if (blockObject == null || !blockObject.Positioned) {
        return _windService.WindStrength;
      }
      return GetStrengthAtHeight(RotorHeight(blockObject));
    }

    public float GetStrengthAtHeight(float z) {
      var zMin = _terrainService.MinTerrainHeight;
      var zMax = _terrainService.MaxTerrainHeight + SkyMargin;
      return WindProfile.Target(_windService.WindStrength, z - zMin, zMax - zMin);
    }

    /// <summary>Top of the building = where the rotor is.</summary>
    public static float RotorHeight(BlockObject blockObject) {
      return blockObject.Coordinates.z + blockObject.Blocks.Size.z;
    }

  }
}
