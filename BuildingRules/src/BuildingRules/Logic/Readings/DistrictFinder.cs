using System;
using System.Collections.Generic;
using BuildingRules.Core.Blocks;
using Timberborn.EntitySystem;
using Timberborn.GameDistricts;

namespace BuildingRules.Logic {

  /// <summary>The settlement's districts, for conditions that read one district by name.</summary>
  public class DistrictFinder {
    private readonly DistrictCenterRegistry _registry;

    public DistrictFinder(DistrictCenterRegistry registry) {
      _registry = registry;
    }

    public IEnumerable<DistrictCenter> Districts => _registry.FinishedDistrictCenters;

    public static string IdOf(DistrictCenter district) => district.GetComponent<EntityComponent>().EntityId.ToString();

    public static DistrictScope ScopeOf(DistrictCenter district) => DistrictScope.Named(IdOf(district), district.DistrictName);

    /// <summary>The chosen district: by its id (renamed: still found), else by its name (rules from another game).</summary>
    public DistrictCenter Find(DistrictScope scope) {
      if (!scope.IsNamed) {
        return null;
      }
      // Compared as ids, not as text: making every district's id text on each read would cost.
      var known = Guid.TryParseExact(scope.Id, "D", out var id);
      DistrictCenter byName = null;
      foreach (var district in _registry.FinishedDistrictCenters) {
        if (known && district.GetComponent<EntityComponent>().EntityId == id) {
          return district;
        }
        if (byName == null && district.DistrictName == scope.Name) {
          byName = district;
        }
      }
      return byName;
    }

    /// <summary>The chosen district's name now (renamed: the new name; gone: the saved name).</summary>
    public string NameOf(DistrictScope scope) {
      var district = Find(scope);
      return district ? district.DistrictName : scope.Name;
    }
  }
}
