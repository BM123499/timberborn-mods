using System.Collections.Generic;
using System.Linq;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.BuildingsNavigation;
using Timberborn.EntitySystem;
using Timberborn.NaturalResourcesLifecycle;
using Timberborn.Yielding;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>
  /// What a gatherer's flag or a farmhouse could collect now: the goods ready on the plants in its range that it is
  /// allowed to collect, as the game finds them (<c>InRangeYielders</c>: its terrain range, the bottom object of each
  /// tile, its yielder retriever), counting the plants a beaver is already heading to too. Read once per frame.
  /// </summary>
  public sealed class YieldCounter {
    private readonly IBlockService _blocks;
    private readonly BuildingTerrainRange _range;
    private readonly IYielderRetriever _retriever;
    private readonly YieldRemovingBuilding _building;
    private readonly Dictionary<string, int> _ready = new();
    private int _readFrame = -1;
    private int _total;

    private YieldCounter(IBlockService blocks, BuildingTerrainRange range, IYielderRetriever retriever,
                         YieldRemovingBuilding building) {
      _blocks = blocks;
      _range = range;
      _retriever = retriever;
      _building = building;
    }

    /// <summary>Null for buildings that don't collect from plants in a range.</summary>
    public static YieldCounter For(BaseComponent building, IBlockService blocks) {
      var range = building.GetComponent<BuildingTerrainRange>();
      var retriever = building.GetComponent<IYielderRetriever>();
      var yieldRemoving = building.GetComponent<YieldRemovingBuilding>();
      return range && retriever != null && yieldRemoving && building.GetComponent<InRangeYielders>()
          ? new YieldCounter(blocks, range, retriever, yieldRemoving) : null;
    }

    /// <summary>The goods it may collect (a gatherer's berries, a farmhouse's crops).</summary>
    public IEnumerable<string> Goods => _building.GetAllowedGoods().Distinct();

    /// <summary>Units of a good ready in range; all of its goods together for "" .</summary>
    public int Ready(string good) {
      Count();
      if (string.IsNullOrEmpty(good)) {
        return _total;
      }
      return _ready.TryGetValue(good, out var n) ? n : 0;
    }

    private void Count() {
      if (_readFrame == Time.frameCount) {
        return;
      }
      _readFrame = Time.frameCount;
      _ready.Clear();
      _total = 0;
      foreach (var tile in _range.GetRange()) {
        var bottom = _blocks.GetBottomObjectAt(tile);
        if (!bottom) {
          continue;
        }
        var entity = bottom.GetComponent<EntityComponent>();
        if (entity == null || !entity.Initialized || !_retriever.TryGetYielder(entity, out var yielder) || !yielder
            || !yielder.IsYielding || !_building.IsAllowed(yielder.YielderSpec)) {
          continue;
        }
        // A dead bush keeps no yield the gatherer can take (the game checks the same).
        if (yielder.GetComponent<LivingNaturalResource>() is { } living && living && living.IsDead) {
          continue;
        }
        var yield = yielder.Yield;
        _total += yield.Amount;
        _ready[yield.GoodId] = (_ready.TryGetValue(yield.GoodId, out var n) ? n : 0) + yield.Amount;
      }
    }
  }
}
