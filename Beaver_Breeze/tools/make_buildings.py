"""Generates the Beaver Breeze building blueprints (mod/Data/Buildings/BeaverBreeze/...) and the faction
template collections that add them to the toolbar.

Models are vanilla Timbermesh models composed with TransformSpec (position / rotation / scale), so the mod
ships no art. Blocks are listed x fastest, then y, then z (BlockObjectSpec order). Model space: X = grid x,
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
        "Children": {"#Finished": {"Children": finished}, "#Unfinished": {"Children": unfinished}},
    }
    if navmesh:
        bp["BlockObjectNavMeshSettingsSpec"] = navmesh
    if extra:
        bp.update(extra)
    return bp


# ---- Fan (both): 1x1x2. Two copies of the small windmill model (3x3, 4 tall at scale 1), cut by FanModel:
# Base at scale 1 keeps only the windmill's box, which is exactly the fan's tile, so shafts plug into it like
# into a windmill; Head at HEAD_SCALE keeps the tower legs, platform and head without the tail vane, its legs
# standing on the box. Blows from the front (-y before rotation); the jet covers the fan's levels.
WINDMILL = "Buildings/Power/WindTurbine/WindTurbine.Folktails.Model"
WINDMILL_BOX_TOP = 1.0  # the box spans x/z 1-2 and height 0-1 in the windmill model


def fan_blueprint(name, faction, size, scale, jet_length, power, cost, science, order):
    sx, sy, sz = size
    assert (sx, sy) == (1, 1), "the windmill box is one tile"
    off = 0.5 - 1.5 * scale  # centres the shrunk 3x3 model on the tile
    head_y = WINDMILL_BOX_TOP - WINDMILL_BOX_TOP * scale  # windmill height 1 (top of the box) lands on the box
    finished = {
        "Base": model(WINDMILL, pos=(-1, 0, -1), boxes=[((1.5, 0.5, 1.5), (1, 1, 1))]),
        "Head": model(WINDMILL, pos=(off, head_y, off), scale=(scale, scale, scale),
                      boxes=[(((0.5 - off) / scale, ((1 + sz) / 2 - head_y) / scale, (0.5 - off) / scale),
                              (0.9 / scale, (sz - 1) / scale, 0.9 / scale))]),
    }
    blocks = []
    for z in range(sz):
        blocks.append(block(SOLID, "GroundOrStackable") if z == 0 else block("Middle"))
    # Shafts connect to the box on every side but the front (Down), and from below.
    transputs = [{"Coordinates": {"X": 0, "Y": 0, "Z": 0}, "Directions": "Left, Up, Right, Bottom",
                  "ReverseRotation": False}]
    extra = {
        "BreezeFanSpec": {"JetLength": jet_length, "JetSpeed": 2.5, "JetLevels": sz},
        "BreezeWindTransparentSpec": {},
        "MechanicalBuildingSpec": {},
        "MechanicalNodeSpec": {"PowerOutput": 0, "PowerInput": power, "IsShaft": False},
        "TransputProviderSpec": {"Transputs": transputs, "IgnoreRotation": False},
        "MechanicalConnectorTargetSpec": {},
    }
    return blueprint(name, faction, size, blocks, finished, "ConstructionBase1x1", cost, science, "Power", order,
                     "Buildings/BeaverBreeze/Fan/BreezeFanIcon", extra=extra,
                     stage0=model("Buildings/Power/WindTurbine/WindTurbine.Folktails.ConstructionStage0.Model",
                                  pos=(off, 0, off), scale=(scale, scale, scale)))


def fan(faction):
    return fan_blueprint("Fan", faction, (1, 1, 2), 0.4, 15, 200, [("Plank", 20), ("Gear", 6)], 400, 212)


# ---- Tall Chimney (both): 1x1x6; industry touching it vents from its top. --------------------------------
# The Bakery's chimney (Folktails only; Iron Teeth use it too, with FOLKTAILS_MATERIALS), cut out of the Bakery model by ChimneyModel and
# stretched to the chimney's height: in the Bakery model it is a hood 0.81 wide at y 1.28, a round pipe and a
# cap ending at y 3.26, centred on (1.0, 2.0).
CHIMNEY_HEIGHT = 6
BAKERY_CHIMNEY_BOTTOM, BAKERY_CHIMNEY_TOP, BAKERY_CHIMNEY_CENTRE = 1.28, 3.26, (1.0, 2.0)
CHIMNEY_WIDTH_SCALE = 1.1  # hood 0.9 wide


def chimney(faction):
    s = CHIMNEY_WIDTH_SCALE
    sy = CHIMNEY_HEIGHT / (BAKERY_CHIMNEY_TOP - BAKERY_CHIMNEY_BOTTOM)
    cx, cz = BAKERY_CHIMNEY_CENTRE
    pos = (0.5 - cx * s, -BAKERY_CHIMNEY_BOTTOM * sy, 0.5 - cz * s)
    # Collider in the model's (scaled) space: 0.9 x 6 x 0.9 on the tile.
    centre = ((0.5 - pos[0]) / s, (CHIMNEY_HEIGHT / 2 - pos[1]) / sy, (0.5 - pos[2]) / s)
    size = (0.9 / s, CHIMNEY_HEIGHT / sy, 0.9 / s)
    finished = {"Stack": model("Buildings/Food/Bakery/Bakery.Folktails.Model", pos=pos, scale=(s, sy, s),
                               boxes=[(centre, size)])}
    blocks = [block(SOLID, "GroundOrStackable")] + [block("Middle") for _ in range(5)]
    extra = {"BreezeChimneySpec": {}, "BreezeWindTransparentSpec": {}}
    return blueprint("Chimney", faction, (1, 1, 6), blocks, finished, "ConstructionBase1x1",
                     [("Plank", 12), ("MetalBlock", 6)], 320, "Metal", 200,
                     "Buildings/BeaverBreeze/Chimney/BreezeChimneyIcon", extra=extra,
                     stage0=model(f"Buildings/Power/ImpermeablePowerShaft/ImpermeablePowerShaft.{faction}"
                                  f".ConstructionStage0.Model.Folktails.Model"))


# A game loads only the Common materials and its faction's (MaterialCollection.<faction>), and the fan and chimney
# use Folktails models, so Iron Teeth games also load the Folktails building materials (UberAtlas, shared
# textures; the names end in .Folktails, so no clash). Without them: "Material Plaster_White.Folktails not found".
FOLKTAILS_MATERIALS = [f"Materials/UberAtlas/Materials/Folktails/{m}.Folktails" for m in (
    "BaseMetal", "BaseWood_Brown", "BaseWood_LightBrown", "BaseWood_White", "BaseWood_Yellow", "Details",
    "IrregularPlanks_Brown", "IrregularPlanks_LightBrown", "IrregularPlanks_Mossy", "IrregularPlanks_White",
    "IrregularPlanks_Yellow", "Moss", "PaintedMetal", "Paper", "Plaster_White", "PlasteredWood_White", "Sand",
    "ThatchedRoof", "WindowsAtlas")]
EXTRA_MATERIALS = {IRON_TEETH: FOLKTAILS_MATERIALS}

BUILDINGS = {
    FOLKTAILS: [("Fan", fan), ("Chimney", chimney)],
    IRON_TEETH: [("Fan", fan), ("Chimney", chimney)],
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
