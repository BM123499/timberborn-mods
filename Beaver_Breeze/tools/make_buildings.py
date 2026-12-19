"""Generates the Beaver Breeze building blueprints (mod/Data/Buildings/BeaverBreeze/...) and the faction
template collections that add them to the toolbar.

The finished models are the mod's own (tools/make_building_models.py); construction stages are vanilla
Timbermesh models placed with TransformSpec. Blocks are listed x fastest, then y, then z (BlockObjectSpec order). Model space: X = grid x,
Z = grid y, Y = up.

Run: python tools/make_buildings.py
"""
import json
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA = os.path.join(ROOT, "mod", "Data")
FOLKTAILS, IRON_TEETH = "Folktails", "IronTeeth"


def vec(x=0.0, y=0.0, z=0.0):
    return {"X": float(x), "Y": float(y), "Z": float(z)}


def model(path, pos=(0, 0, 0), rot=(0, 0, 0), scale=(1, 1, 1), boxes=()):
    node = {"TimbermeshSpec": {"Model": path},
            "TransformSpec": {"Position": vec(*pos), "Rotation": vec(*rot), "Scale": vec(*scale)}}
    if boxes:
        node["CollidersSpec"] = {"BoxColliders": [{"Center": vec(*c), "Size": vec(*s)} for c, s in boxes],
                                 "SphereColliders": [], "CapsuleColliders": []}
    return node


def block(occupations="None", matter_below="Any", stackable="None"):
    return {"MatterBelow": matter_below, "Occupations": occupations, "Stackable": stackable,
            "OccupyAllBelow": False, "Underground": False}


SOLID = "Bottom, Top, Corners, Path, Middle"


def blueprint(name, faction, size, blocks, finished, base, cost, science, group, order, icon,
              extra=None, navmesh=None, layout="Single", stage0=None):
    sx, sy, sz = size
    assert len(blocks) == sx * sy * sz, (name, len(blocks))
    unfinished = {"ConstructionBase#nested": {"BlueprintPath": f"ConstructionBases/{base}/{base}.blueprint"}}
    if stage0:
        unfinished["ConstructionStage0"] = stage0
    bp = {
        "BuildingSpec": {"SelectionSoundName": "Default", "LoopingSoundName": "",
                         "BuildingCost": [{"Id": good, "Amount": amount} for good, amount in cost],
                         "ScienceCost": science, "PlaceFinished": False, "FinishableWithBeaversOnSite": False,
                         "DrawRangeBoundsOnIt": False},
        "BuildingModelSpec": {"FinishedModelName": "#Finished", "UnfinishedModelName": "#Unfinished",
                              "FinishedUncoveredModelName": "", "UndergroundModelName": "",
                              "ConstructionModeModel": "Finished", "UndergroundModelDepth": 0},
        "TemplateSpec": {"TemplateName": f"Breeze{name}.{faction}", "BackwardCompatibleTemplateNames": [],
                         "RequiredFeatureToggle": "", "DisablingFeatureToggle": ""},
        "BlockObjectSpec": {"Size": {"X": sx, "Y": sy, "Z": sz}, "Blocks": blocks,
                            "Entrance": {"HasEntrance": False, "Coordinates": {"X": 0, "Y": 0, "Z": 0}},
                            "BaseZ": 0, "Overridable": False, "Flippable": False},
        "PlaceableBlockObjectSpec": {"ToolGroupId": group, "ToolOrder": order, "ToolShape": "Square",
                                     "Layout": layout,
                                     "CustomPivot": {"HasCustomPivot": False,
                                                     "Coordinates": {"X": 0.0, "Y": 0.0, "Z": 0.0}},
                                     "CanBeAttachedToTerrainSide": False, "DevModeTool": False},
        "LabeledEntitySpec": {"DisplayNameLocKey": f"Building.Breeze{name}.DisplayName",
                              "DescriptionLocKey": f"Building.Breeze{name}.Description",
                              "FlavorDescriptionLocKey": "", "Icon": icon},
        "ConstructionSiteProgressVisualizerSpec": {"ProgressThresholds": [0.0]},
        "Children": {"#Finished": finished, "#Unfinished": {"Children": unfinished}},
    }
    if navmesh:
        bp["BlockObjectNavMeshSettingsSpec"] = navmesh
    if extra:
        bp.update(extra)
    return bp


# Our own models (tools/make_building_models.py, from design/fan-chimney), in tile units from the tile's corner.
def own_model(name, faction, boxes):
    node = model(f"Buildings/BeaverBreeze/{name}/Breeze{name}.{faction}.Model", boxes=boxes)
    del node["TransformSpec"]
    return node


# ---- Fan (both): 1x1x2. A crate the shafts plug into, and a ducted drum on a turntable above it. Blows from the
# front (-y before rotation); the jet is one level, the upper one (the base is the solid crate), at 3.5x the average
# wind: a bit faster than before to make up some of the air the lower level used to carry.
def fan_blueprint(name, faction, size, jet_length, power, cost, science, order):
    sx, sy, sz = size
    finished = own_model("Fan", faction, [((0.5, 0.5, 0.5), (1, 1, 1)), ((0.5, (1 + sz) / 2, 0.5), (0.9, sz - 1, 0.9))])
    blocks = []
    for z in range(sz):
        blocks.append(block(SOLID, "GroundOrStackable") if z == 0 else block("Middle"))
    # Shafts connect to the box on all four sides and from below (the jet can leave by any side).
    transputs = [{"Coordinates": {"X": 0, "Y": 0, "Z": 0}, "Directions": "Down, Left, Up, Right, Bottom",
                  "ReverseRotation": False}]
    extra = {
        "BreezeFanSpec": {"JetLength": jet_length, "JetSpeed": 3.5, "JetLevels": 1},
        "BreezeWindTransparentSpec": {},
        "MechanicalBuildingSpec": {},
        "MechanicalNodeSpec": {"PowerOutput": 0, "PowerInput": power, "IsShaft": False},
        "TransputProviderSpec": {"Transputs": transputs, "IgnoreRotation": False},
        "MechanicalConnectorTargetSpec": {},
    }
    return blueprint(name, faction, size, blocks, finished, "ConstructionBase1x1", cost, science, "Power", order,
                     "Buildings/BeaverBreeze/Fan/BreezeFanIcon", extra=extra,
                     stage0=model("Buildings/Power/WindTurbine/WindTurbine.Folktails.ConstructionStage0.Model",
                                  pos=(-0.1, 0, -0.1), scale=(0.4, 0.4, 0.4)))


def fan(faction):
    return fan_blueprint("Fan", faction, (1, 1, 2), 15, 200, [("Plank", 20), ("Gear", 6)], 400, 212)


# ---- Tall Chimney (both): 1x1x6; industry touching it vents from its top. --------------------------------
def chimney(faction):
    finished = own_model("Chimney", faction, [((0.5, 3.0, 0.5), (0.9, 6.0, 0.9))])
    blocks = [block(SOLID, "GroundOrStackable")] + [block("Middle") for _ in range(5)]
    extra = {"BreezeChimneySpec": {}, "BreezeWindTransparentSpec": {}}
    return blueprint("Chimney", faction, (1, 1, 6), blocks, finished, "ConstructionBase1x1",
                     [("Plank", 12), ("MetalBlock", 6)], 320, "Metal", 200,
                     "Buildings/BeaverBreeze/Chimney/BreezeChimneyIcon", extra=extra,
                     stage0=model(f"Buildings/Power/ImpermeablePowerShaft/ImpermeablePowerShaft.{faction}"
                                  f".ConstructionStage0.Model.Folktails.Model"))


# ---- Air Scrubber (both): 1x1x2, powered. A filter bed behind louvres and a small rotor on top; it takes the smog
# out of the air it draws in through its open sides and blows out of its roof (Wind/FanService, Wind/SmogService).
def scrubber(faction):
    finished = own_model("Scrubber", faction, [((0.5, 0.5, 0.5), (1, 1, 1)), ((0.5, 1.5, 0.5), (0.9, 1.0, 0.9))])
    blocks = [block(SOLID, "GroundOrStackable"), block("Middle")]
    transputs = [{"Coordinates": {"X": 0, "Y": 0, "Z": 0}, "Directions": "Down, Left, Up, Right, Bottom",
                  "ReverseRotation": False}]
    extra = {
        "BreezeScrubberSpec": {"Draw": 0.8},
        "BreezeWindTransparentSpec": {},
        "MechanicalBuildingSpec": {},
        "MechanicalNodeSpec": {"PowerOutput": 0, "PowerInput": 100, "IsShaft": False},
        "TransputProviderSpec": {"Transputs": transputs, "IgnoreRotation": False},
        "MechanicalConnectorTargetSpec": {},
    }
    return blueprint("Scrubber", faction, (1, 1, 2), blocks, finished, "ConstructionBase1x1",
                     [("Plank", 12), ("Gear", 6), ("MetalBlock", 6)], 500, "Power", 213,
                     "Buildings/BeaverBreeze/Chimney/BreezeChimneyIcon", extra=extra,
                     stage0=model("Buildings/Power/WindTurbine/WindTurbine.Folktails.ConstructionStage0.Model",
                                  pos=(-0.1, 0, -0.1), scale=(0.4, 0.4, 0.4)))


# A game loads only the Common materials and its faction's (MaterialCollection.<faction>), and the construction
# stages are Folktails models, so Iron Teeth games also load the Folktails building materials (UberAtlas, shared
# textures; the names end in .Folktails, so no clash). Without them: "Material Plaster_White.Folktails not found".
FOLKTAILS_MATERIALS = [f"Materials/UberAtlas/Materials/Folktails/{m}.Folktails" for m in (
    "BaseMetal", "BaseWood_Brown", "BaseWood_LightBrown", "BaseWood_White", "BaseWood_Yellow", "Details",
    "IrregularPlanks_Brown", "IrregularPlanks_LightBrown", "IrregularPlanks_Mossy", "IrregularPlanks_White",
    "IrregularPlanks_Yellow", "Moss", "PaintedMetal", "Paper", "Plaster_White", "PlasteredWood_White", "Sand",
    "ThatchedRoof", "WindowsAtlas")]
EXTRA_MATERIALS = {IRON_TEETH: FOLKTAILS_MATERIALS}

BUILDINGS = {
    FOLKTAILS: [("Fan", fan), ("Chimney", chimney), ("Scrubber", scrubber)],
    IRON_TEETH: [("Fan", fan), ("Chimney", chimney), ("Scrubber", scrubber)],
}


def write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, indent=2)
        f.write("\n")


def main():
    for faction, buildings in BUILDINGS.items():
        paths = []
        for name, make in buildings:
            rel = f"Buildings/BeaverBreeze/{name}/Breeze{name}.{faction}.blueprint"
            write(os.path.join(DATA, rel + ".json"), make(faction))
            paths.append(rel)
        write(os.path.join(DATA, "TemplateCollections", f"TemplateCollection.Buildings.{faction}.blueprint.json"),
              {"TemplateCollectionSpec": {"CollectionId": f"Buildings.{faction}", "Blueprints#append": paths}})
        if faction in EXTRA_MATERIALS:
            write(os.path.join(DATA, "MaterialCollections", f"MaterialCollection.{faction}.blueprint.json"),
                  {"MaterialCollectionSpec": {"CollectionId": faction, "Materials#append": EXTRA_MATERIALS[faction]}})
        print(f"{faction}: {', '.join(n for n, _ in buildings)}")


if __name__ == "__main__":
    main()
