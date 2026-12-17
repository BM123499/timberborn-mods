using System.Collections.Generic;
using Timberborn.GameFactionSystem;
using Timberborn.TemplateCollectionSystem;
using Timberborn.TimbermeshMaterials;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// The fan and chimney for factions other than Folktails and Iron Teeth (those two get their own through
  /// Data/TemplateCollections): the Folktails variants, with the Folktails materials their models use.
  /// </summary>
  public class OtherFactionBuildings : ITemplateCollectionIdProvider, IMaterialCollectionIdsProvider {

    private const string CollectionId = "BeaverBreeze.OtherFactions";

    private readonly FactionService _factionService;

    public OtherFactionBuildings(FactionService factionService) {
      _factionService = factionService;
    }

    public IEnumerable<string> GetTemplateCollectionIds() => Ids();

    public IEnumerable<string> GetMaterialCollectionIds() => Ids();

    private IEnumerable<string> Ids() {
      var lists = _factionService.Current.TemplateCollectionIds;
      // A faction that takes a whole base list has the buildings already: a second copy would fail to load.
      if (!lists.Contains("Buildings.Folktails") && !lists.Contains("Buildings.IronTeeth")) {
        yield return CollectionId;
      }
    }
  }
}
