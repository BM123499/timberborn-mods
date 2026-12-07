"""Builds the "LogicLab" test save for Beaver Logic from an existing Timberborn save.

Usage: python make_logic_lab.py <base.timber> <out.timber>
(base = Saves/BreezeLab/BreezeLab.timber: flat 256x256 Folktails map with a district centre at (101, 130) and
beavers; out = Saves/LogicLab/LogicLab.timber.)

Everything is placed finished, on flat ground (top z = G), Folktails:
  - Main road y 129 (x 60-150) past the district centre's entrance (102, 129). North of it, entrances on the road:
    two grills (3 recipes each: recipe states, inputs), an explosives factory (the old crash case), warehouses of
    logs, potatoes, chestnuts, spadderdock, planks and grilled potatoes (district stock conditions).
    A lever wired to grill 2 (the wired-signal condition + combining with the game's automation).
  - Side road y 119 (x 104-135), joined to the main road at x 104: a lumberjack flag by a pine wood (half marked
    for cutting), a gate on the road (states Open / Closed; closing it cuts the gatherer off), a gatherer flag by
    blueberry bushes.
  - Water channel y 100-101, 3 deep, sources at x 100 draining off the east edge, with a floodgate, a double and a
    triple floodgate across it (height states, water conditions).
Example rules are already set on most buildings (Beaver Logic's save text, `logic()` below; listed in the output).
Blueprint facts (from resources.assets): entrances are local (ex, -1) = the tile south of the building at
orientation 0, so every building sits at y = road + 1.
Packed array layout: index = level * X*Y + y * X + x.
"""
import json
import sys
import urllib.parse
import uuid
import zipfile
from datetime import datetime

G = 4
FLOOR = G - 3
ROAD = 129
ROAD2 = 119
CANAL = 100  # y 100-101

base_path, out_path = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(base_path) as z:
    world = json.loads(z.read("world.json"))
    files = {n: z.read(n) for n in z.namelist()}
s = world["Singletons"]
X, Y = s["MapSize"]["Size"]["X"], s["MapSize"]["Size"]["Y"]
N = X * Y
Z = len(s["TerrainMap"]["Voxels"]["Array"].split(" ")) // N
H = [[G] * Y for _ in range(X)]
water = {}
occupied = set()
entities = []
labels = []
cutting = []

# The district centre of the base save: 3 x 3 at (101, 130), entrance (102, 129).
for x in range(101, 104):
    for y in range(130, 133):
        occupied.add((x, y))


def new_id():
    return str(uuid.uuid4())


def entity(template, x, y, z, components=None, eid=None):
    c = {"BlockObject": {"Coordinates": {"X": x, "Y": y, "Z": z}}}
    c.update(components or {})
    e = {"Id": eid or new_id(), "Template": template, "Components": c}
    entities.append(e)
    return e


def cost(*goods):
    return {"Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": g, "Amount": n} for g, n in goods]}}}


def take(x, y, sx, sy, what):
    tiles = {(x + i, y + j) for i in range(sx) for j in range(sy)}
    assert not (tiles & occupied), ("site taken", what, sorted(tiles & occupied))
    occupied.update(tiles)


# Components the game requires when it loads (EntityLoader.GetComponent, not TryGetComponent): the workshops'
# productivity counter (copied from the base save's explosives factory), the gate's nav-mesh blocker.
PRODUCTIVITY = None
for _e in world["Entities"]:
    if "WorkshopProductivityCounter" in _e["Components"]:
        PRODUCTIVITY = _e["Components"]["WorkshopProductivityCounter"]
        break
assert PRODUCTIVITY, "the base save has no workshop to copy WorkshopProductivityCounter from"

WORKER = {"Workplace": {"DesiredWorkers": 1}, "WorkplaceWorkerType": {"WorkerType": "Beaver", "WasSet": True}}


def building(template, x, y, sx, sy, goods, extra=None, name=None, eid=None):
    take(x, y, sx, sy, template)
    c = cost(*goods)
    c.update(extra or {})
    e = entity(template, x, y, G, c, eid)
    labels.append(f"  {name or template}: x {x}-{x + sx - 1}, y {y}-{y + sy - 1}")
    return e


def stock(template, x, sx, sy, build_cost, good, amount, y=ROAD + 1):
    return building(template, x, y, sx, sy, build_cost, {
        "SingleGoodAllower": {"AllowedGood": good},
        "Inventory:Stockpile": {"Storage": {"Goods": [{"Good": good, "Amount": amount}] if amount else []}},
        "StockpileVisualizers": {"CurrentGood": good},
    }, name=f"{template.split('.')[0]} of {good} ({amount})")


def grill(x, recipe, name):
    c = dict(WORKER)
    c["Manufactory"] = {"ProductionProgress": 0.0, "IngredientsConsumed": False, "CurrentRecipe": recipe}
    c["Inventory:Manufactory"] = {"Storage": {"Goods": []}}
    c["WorkshopProductivityCounter"] = json.loads(json.dumps(PRODUCTIVITY))
    return building("Grill.Folktails", x, ROAD + 1, 2, 2, [("Log", 25)], c, name=f"{name} (recipe {recipe})")


# ---- Beaver Logic rules (the mod's save text: Core/Blocks/Rules.cs RuleText, blocks as in ProgramText.cs) ---------
def esc(text):
    return urllib.parse.quote(text, safe="")


def num(v):
    return f"{v:g}"


def ALL(*children):
    return "A(" + ",".join(children) + ")"


def ANY(*children):
    return "Y(" + ",".join(children) + ")"


def NONE(*children):
    return "N(" + ",".join(children) + ")"


def measure(what, good, below, threshold, restart=None):
    """District stock etc.: below/above a threshold; with restart, it switches back only past restart."""
    return f"M[{what};{esc(good)};{'B' if below else 'A'};{num(threshold)};{'' if restart is None else num(restart)};1]"


INPUTS = "I[]"
TEMPERATE, DROUGHT, BADTIDE = 1, 2, 4


def season(flags):
    return f"S[{flags}]"


def hours(start, end):
    return f"H[{num(start)};{num(end)}]"


def wire(on=True):
    return f"X[{1 if on else 0}]"


def logic(e, description, rules, otherwise):
    """Sets a building's Beaver Logic, turned on. rules: [(condition, {setting: state}[, inner rules])], checked
    from the top; for each setting the first true rule that names it wins (a true rule's inner rules before its own
    actions; a false rule's inner rules don't count), else otherwise[setting]."""
    def actions(d):
        return ",".join(f"{esc(k)}={esc(v)}" for k, v in d.items())

    def walk(rules, depth):
        for node, acts, *inner in rules:
            yield f"R{'>' * depth}|{actions(acts)}|{node}"
            yield from walk(inner[0] if inner else [], depth + 1)
    lines = ["v3"] + list(walk(rules, 0)) + [f"O|{actions(otherwise)}"]
    e["Components"]["BeaverLogic.Program"] = {"Program": "\n".join(lines), "Enabled": True}
    labels.append(f"    logic: {description}")
    return e


def path(x, y):
    if (x, y) in occupied:
        return
    occupied.add((x, y))
    entity("Path", x, y, G)


# ---- Main road and the buildings on it -------------------------------------------------------------------------
labels.append(f"Main road y {ROAD}, x 60-150 (district centre at x 101-103, y 130-132)")
logic(grill(64, "GrilledPotato", "Grill 1"),
      "1) no inputs -> pause + haulers prioritized; 2) district grilled potatoes < 50 -> recipe grilled potatoes + "
      "priority very high; 3) grilled chestnuts < 50 -> recipe grilled chestnuts; otherwise work, grilled potatoes, "
      "normal priority, haulers off",
      [(NONE(INPUTS), {"works": "pause", "haulers": "on"}),
       (measure("DistrictStock", "GrilledPotato", True, 50), {"recipe": "GrilledPotato", "priority": "VeryHigh"}),
       (measure("DistrictStock", "GrilledChestnut", True, 50), {"recipe": "GrilledChestnut"})],
      {"works": "work", "recipe": "GrilledPotato", "priority": "Normal", "haulers": "off"})
grill2 = grill(68, "GrilledChestnut", "Grill 2, wired to the lever")
logic(grill2, "works when the lever is On and it's not drought or badtide; haulers prioritized while inputs are missing",
      [(ALL(wire(True), NONE(season(DROUGHT | BADTIDE))), {"works": "work"}),
       (NONE(INPUTS), {"haulers": "on"})],
      {"works": "pause", "haulers": "off"})
lever_id = new_id()
take(71, ROAD + 1, 1, 1, "lever")
entity("Lever.Folktails", 71, ROAD + 1, G,
       {**cost(("Plank", 1), ("Gear", 2)), "Lever": {"IsOn": True, "IsSpringReturn": False, "IsPinned": False}},
       lever_id)
labels.append(f"  Lever (On) wired to grill 2: (71, {ROAD + 1})")
grill2["Components"]["Automatable"] = {"Input": lever_id}

factory = dict(WORKER)
factory["Manufactory"] = {"ProductionProgress": 0.0, "IngredientsConsumed": False, "CurrentRecipe": "Explosives"}
factory["Inventory:Manufactory"] = {"Storage": {"Goods": []}}
factory["WorkshopProductivityCounter"] = json.loads(json.dumps(PRODUCTIVITY))
factory["WorkshopRandomNeedApplier"] = {"ApplicationTriggerProgress": 0.0}
logic(building("ExplosivesFactory.Folktails", 74, ROAD + 1, 2, 4, [("Plank", 30), ("Gear", 30), ("MetalBlock", 30)],
               factory, name="Explosives factory (the IFinishedPausable crash case; powered, no power here)"),
      "works 6:00-18:00 only; work priority very high while district planks > 80, else low",
      [(hours(6, 18), {"works": "work"}),
       (measure("DistrictStock", "Plank", False, 80), {"priority": "VeryHigh"})],
      {"works": "pause", "priority": "Low"})

stock("MediumWarehouse.Folktails", 78, 3, 2, [("Log", 15)], "Log", 150)
stock("MediumWarehouse.Folktails", 82, 3, 2, [("Log", 15)], "Potato", 120)
logic(stock("MediumWarehouse.Folktails", 86, 3, 2, [("Log", 15)], "Plank", 100),
      "emptied while the district's plank storage is over 90% full (keeps goods again under 70%)",
      [(measure("DistrictFillRate", "Plank", False, 90, 70), {"emptying": "empty"})], {"emptying": "keep"})
stock("SmallWarehouse.Folktails", 90, 1, 1, [("Log", 3)], "Chestnut", 30)
stock("SmallWarehouse.Folktails", 91, 1, 1, [("Log", 3)], "Spadderdock", 30)
stock("MediumWarehouse.Folktails", 93, 3, 2, [("Log", 15)], "GrilledPotato", 0)
stock("MediumWarehouse.Folktails", 106, 3, 2, [("Log", 15)], "GrilledChestnut", 0)

# ---- Side road: wood, gate, bushes -----------------------------------------------------------------------------
labels.append(f"Side road y {ROAD2}, x 104-135, joined to the main road along x 104")
logic(building("LumberjackFlag.Folktails", 108, ROAD2 + 1, 1, 1, [("Log", 4)], dict(WORKER), name="Lumberjack flag"),
      "1) district logs < 200 (again under 160) -> work, 1 worker; inside it 1.1) logs < 100 -> 2 workers; "
      "otherwise pause, 1 worker (the workers control is dropped if the flag has only one place)",
      [(measure("DistrictStock", "Log", True, 200, 160), {"works": "work", "workers": "1"},
        [(measure("DistrictStock", "Log", True, 100), {"workers": "2"})])],
      {"works": "pause", "workers": "1"})
logic(building("GathererFlag.Folktails", 124, ROAD2 + 1, 1, 1, [("Log", 4)], dict(WORKER), name="Gatherer flag"),
      "works during working hours, not in badtide",
      [(ALL("K[1]", NONE(season(BADTIDE))), {"works": "work"})], {"works": "pause"})
take(116, ROAD2, 1, 1, "gate")
labels.append(f"  Gate on the side road: (116, {ROAD2}) (closed = the gatherer can't get home)")
logic(entity("Gate.Folktails", 116, ROAD2, G,
             {**cost(("Plank", 6), ("Gear", 4), ("ScrapMetal", 4)), "Gate": {"OpeningMode": "Open"},
              "GateNavMeshBlocker": {"NavMeshBlocked": False}}),
      "closed at night (21:00-5:00) and during badtide, else open",
      [(ANY(hours(21, 5), season(BADTIDE)), {"gate": "closed"})], {"gate": "open"})

# Pines south-west of the side road (half marked for cutting), bushes south-east; near the canal for moisture.
for x in range(104, 115, 2):
    for y in range(104, 117, 2):
        take(x, y, 1, 1, "pine")
        entity("Pine", x, y, G, {"CoordinatesOffsetter": {"Random": True},
                                 "WateredNaturalResource": {"DyingProgress": 0.0},
                                 "GatherableYieldGrower": {"GrowthProgress": 1.0}})
        if y <= 110:
            cutting.append({"X": x, "Y": y, "Z": G})
labels.append("  Pines: x 104-114, y 104-116 (rows y <= 110 marked for cutting)")
for x in range(120, 131, 2):
    for y in range(104, 117, 2):
        take(x, y, 1, 1, "bush")
        entity("BlueberryBush", x, y, G, {"CoordinatesOffsetter": {"Random": True},
                                          "WateredNaturalResource": {"DyingProgress": 0.0},
                                          "GatherableYieldGrower": {"GrowthProgress": 1.0}})
labels.append("  Blueberry bushes: x 120-130, y 104-116")

# Roads last (they skip taken tiles; the gate is part of the side road).
for x in range(60, 151):
    path(x, ROAD)
for y in range(ROAD2, ROAD):
    path(104, y)
for x in range(104, 136):
    path(x, ROAD2)

# ---- Water channel with floodgates -----------------------------------------------------------------------------
for x in range(100, X):
    for y in (CANAL, CANAL + 1):
        H[x][y] = FLOOR
        water[(x, y)] = 0.6
for y in (CANAL, CANAL + 1):
    occupied.add((100, y))
    entity("WaterSource", 100, y, FLOOR, {
        "WaterSource": {"SpecifiedStrength": 1.0, "CurrentStrength": 1.0},
        "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                   "DaysUntilActivation": 10.0, "DaysPassed": 0.0}})
labels.append(f"Canal y {CANAL}-{CANAL + 1}, 3 deep, sources at x 100 (2 x 1.0), drains off the east edge")
for x, kind, top, height in ((140, "Floodgate", 1, 0.5), (165, "DoubleFloodgate", 2, 1.0),
                             (190, "TripleFloodgate", 3, 1.5)):
    gates = []
    for y in (CANAL, CANAL + 1):
        take(x, y, 1, 1, kind)
        water.pop((x, y))
        gates.append(entity(f"{kind}.Folktails", x, y, FLOOR,
                            {**cost(("Log", 10 * top), ("Plank", 5 * top)),
                             "Floodgate": {"Height": height, "AutomationHeight": float(top), "IsSynchronized": False}}))
    labels.append(f"  {kind}: x {x}, y {CANAL}-{CANAL + 1}, up to {top} m, now {height} m")
    if kind == "Floodgate":
        for g in gates:
            logic(g, "up to 1.0 m in drought to hold the water back, 0.0 m (letting it flow) otherwise"
                  if g is gates[0] else "the same",
                  [(season(DROUGHT), {"floodgate": "1.0"})], {"floodgate": "0.0"})
    elif kind == "DoubleFloodgate":
        for g in gates:
            logic(g, "1.0 m (holding water) when the drought or badtide is less than 3 days away, else 0.0 m"
                  if g is gates[0] else "the same",
                  [(measure("DaysUntilHazard", "", True, 3), {"floodgate": "1.0"})], {"floodgate": "0.0"})

# ---- Keep the district centre and beavers ---------------------------------------------------------------------
for e in world["Entities"]:
    t, c = e["Template"], e["Components"]
    if t == "DistrictCenter.Folktails":
        assert c["BlockObject"]["Coordinates"]["X"] == 101 and c["BlockObject"]["Coordinates"]["Y"] == 130
        c["BlockObject"]["Coordinates"]["Z"] = G
        entities.append(e)
    elif t in ("BeaverAdult", "BeaverChild"):
        c["Character"]["Position"]["Y"] = float(G)
        entities.append(e)
world["Entities"] = entities

# ---- Terrain, water, singletons --------------------------------------------------------------------------------
voxels = ["0"] * (N * Z)
for x in range(X):
    for y in range(Y):
        for k in range(H[x][y]):
            voxels[k * N + y * X + x] = "1"
s["TerrainMap"]["Voxels"]["Array"] = " ".join(voxels)
levels = s["WaterMapNew"]["Levels"]
cols = ["0"] * (N * levels)
for (x, y), depth in water.items():
    cols[y * X + x] = f"{depth}:0:0:{H[x][y]}:{depth}"
s["WaterMapNew"]["WaterColumns"]["Array"] = " ".join(cols)
s["WaterMapNew"]["ColumnOutflows"]["Array"] = " ".join(["0"] * (N * levels))
ev = s["WaterEvaporationMap"]
ev["EvaporationModifiers"]["Array"] = " ".join(["1"] * (N * ev["Levels"]))
sm = s["SoilMoistureSimulator"]
sm["MoistureLevels"]["Array"] = " ".join(["0"] * (N * sm["Size"]))
sc = s["SoilContaminationSimulator"]
for key in ("ContaminationCandidates", "ContaminationLevels"):
    sc[key]["Array"] = " ".join(["0"] * (N * sc["Size"]))
s.pop("ExplosionService", None)
s["TreeCuttingArea"] = {"CuttingArea": cutting}
s["BuildEveryStructureAchievement"] = {"BuiltStructures": ["DistrictCenter.Folktails"]}
s["BuildingUnlockingService"] = {"UnlockedBuildings": sorted({
    e["Template"] for e in entities if "." in e["Template"] and not e["Template"].startswith("DistrictCenter")})}
s["CameraService"]["CameraState"]["Target"] = {"X": 100.0, "Y": float(G), "Z": 118.0}
s["CameraService"]["CameraState"]["ZoomLevel"] = 6.0

files["world.json"] = json.dumps(world, separators=(",", ":")).encode()
meta = json.loads(files["save_metadata.json"])
meta["Timestamp"] = datetime.now().strftime("%m/%d/%Y %H:%M:%S")
meta["Mods"] = [m for m in meta.get("Mods", []) if m.get("Id") not in ("BeaverCurrents", "BeaverBreeze", "Harmony",
                                                                       "eMka.ModSettings", "BeaverLogic")]
meta["Mods"].append({"Id": "BeaverLogic", "Name": "Beaver Logic", "Version": "0.1.0.0"})
files["save_metadata.json"] = json.dumps(meta, separators=(",", ":")).encode()
with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED) as z:
    for name, data in files.items():
        z.writestr(name, data)

print(f"Map {X}x{Y}x{Z}, ground {G}; {len(entities)} entities; {len(water)} water tiles")
for line in labels:
    print(line)
