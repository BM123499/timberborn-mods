"""Builds the "BreezeShowcase" save for Beaver Breeze: a scene for screenshots and for trying the mod.

Usage: python make_breeze_showcase.py <base.timber> <out.timber> [preview.png]
(Air scrubbers 102-106, 114 added for 1.2; the chimney costs scrap metal.)
(base = Saves/BreezeLab/BreezeLab.timber: it has the district centre at (101, 130), beavers and the mods list.)

256x256 map, ground top z = G. The scene, west to east:
  - a ridge (x 38-64, y 60-150, 10 high) with a row of six large windmills on its flat crest and a weather
    station reading the local wind there; one windmill upwind of the ridge, one in its lee (with stations too);
  - a small town around the district centre: lodges along a path, two working refineries with a chimney
    between them (industry smog), a badwater pool south of the town (smog), two fans between the pool and
    the town blowing the smog south, powered by three large windmills through a shaft line;
  - a river along the north (sources at the west edge, drains off the east edge), forests along it and around
    a few clean ponds (plants take in smog and slow the wind), rolling hills in the south-east.
Packed array layout (MapIndexService.Pack): index = level * X*Y + y * X + x.
"""
import json
import math
import random
import sys
import uuid
import zipfile
from datetime import datetime

G = 4
rnd = random.Random(2026)

base_path, out_path = sys.argv[1], sys.argv[2]
preview_path = sys.argv[3] if len(sys.argv) > 3 else None
with zipfile.ZipFile(base_path) as z:
    world = json.loads(z.read("world.json"))
    files = {n: z.read(n) for n in z.namelist()}
s = world["Singletons"]
X, Y = s["MapSize"]["Size"]["X"], s["MapSize"]["Size"]["Y"]
N = X * Y
Z = len(s["TerrainMap"]["Voxels"]["Array"].split(" ")) // N
H = [[G] * Y for _ in range(X)]
water = {}        # (x, y) -> (depth, contamination)
occupied = set()  # tiles taken on the ground (buildings, paths, shafts, sources)
reserved = set()  # tiles kept free of trees (town, yards)
entities = []
labels = []
marks = []        # (x, y, colour) for the preview


def rect(x0, x1, y0, y1, h):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            H[x][y] = h


def reserve(x0, x1, y0, y1):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            reserved.add((x, y))


def pond(x0, x1, y0, y1, floor, depth, contamination, name, round_corners=True):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            if round_corners and (x in (x0, x1)) and (y in (y0, y1)):
                continue
            H[x][y] = floor
            water[(x, y)] = (depth, contamination)
    labels.append(f"{name}: x {x0}-{x1}, y {y0}-{y1}")


def entity(template, x, y, z, components=None, orientation=None):
    block = {"Coordinates": {"X": x, "Y": y, "Z": z}}
    if orientation:
        block["Orientation"] = orientation
    c = {"BlockObject": block}
    c.update(components or {})
    entities.append({"Id": str(uuid.uuid4()), "Template": template, "Components": c})


def cost(goods):
    return {"Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": g, "Amount": a} for g, a in goods]}}}


def place(template, x, y, sx, sy, goods, extra=None, orientation=None, colour=(200, 60, 60)):
    """A finished building on flat dry free ground; returns its base level."""
    tiles = {(x + i, y + j) for i in range(sx) for j in range(sy)}
    levels = {H[i][j] for i, j in tiles}
    assert len(levels) == 1, ("site not flat", template, x, y)
    assert not any(t in water for t in tiles), ("site wet", template, x, y)
    assert not (tiles & occupied), ("overlap", template, x, y)
    occupied.update(tiles)
    z = levels.pop()
    c = cost(goods)
    c.update(extra or {})
    entity(template, x, y, z, c, orientation)
    marks.extend((i, j, colour) for i, j in tiles)
    return z


def path(x, y):
    assert (x, y) not in water and (x, y) not in occupied, ("path site", x, y)
    occupied.add((x, y))
    entity("Path", x, y, H[x][y])
    marks.append((x, y, (230, 210, 150)))


def shaft(x, y, z):
    """A power shaft on the ground or under a windmill's rotor (those tiles are free at its base level)."""
    entity("PowerShaft.Folktails", x, y, z, cost([("Log", 1)]))
    marks.append((x, y, (120, 80, 40)))


# ---- Terrain ------------------------------------------------------------------------------------------------------
# Ridge: 10 high, flat crest x 49-53 (5 wide), stepped flanks, rounded ends.
RIDGE_TOP = G + 10
for x in range(36, 67):
    for y in range(56, 156):
        dx = max(0, abs(x - 51) - 2)            # 0 on the crest
        dy = max(0, 62 - y, y - 148)            # rounded ends past y 62 / 148
        r = math.hypot(dx, dy)
        h = round(10 * max(0.0, 1 - r / 13) ** 0.8)
        H[x][y] = max(H[x][y], G + h)
labels.append(f"Ridge: x 38-64, y 56-155, crest x 49-53 at level {RIDGE_TOP}")


def hill(cx, cy, height, radius):
    for x in range(max(0, cx - radius), min(X, cx + radius + 1)):
        for y in range(max(0, cy - radius), min(Y, cy + radius + 1)):
            r = math.hypot(x - cx, (y - cy) * 1.2)
            if r < radius:
                H[x][y] = max(H[x][y], G + round(height * (1 - r / radius) ** 1.3))


# Rolling hills away from the scene (south-east, far north-west, south-west).
for cx, cy, h, r in [(200, 60, 7, 26), (230, 95, 5, 18), (170, 30, 4, 16), (20, 30, 6, 20), (15, 225, 8, 22),
                     (240, 235, 6, 18)]:
    hill(cx, cy, h, r)

# River along the north: 4 wide, 2 deep, meandering; sources at the west end, drains off the east edge.
river_tiles = []
for x in range(0, X):
    yc = 180 + 9 * math.sin(x / 34.0) + 4 * math.sin(x / 13.0 + 1.0)
    for y in range(round(yc) - 2, round(yc) + 2):
        H[x][y] = G - 2
        water[(x, y)] = (0.5, 0.0)
        river_tiles.append((x, y))
river_sources = [(2, y) for (x, y) in river_tiles if x == 2]
labels.append("River: along y ~180, 4 wide, 2 deep, sources at x 2, drains off the east edge")

# Clean ponds in the forests (keep the trees watered).
pond(146, 152, 128, 134, G - 2, 2.0, 0.0, "Forest pond (east)")
pond(170, 175, 150, 155, G - 2, 2.0, 0.0, "Forest pond (north-east)")
pond(78, 83, 150, 155, G - 2, 2.0, 0.0, "Pond behind the ridge")

# ---- Ridge windmills ------------------------------------------------------------------------------------------------
LARGE = [("Paper", 30), ("Gear", 20), ("Plank", 40)]
for y in (66, 77, 88, 99, 110, 121, 132):
    place("LargeWindTurbine.Folktails", 50, y, 3, 3, LARGE, colour=(240, 240, 240))
labels.append("Ridge crest: seven large windmills at x 50-52, y 66-134 (11 apart)")
reserve(46, 56, 60, 145)

LOCAL_SIGNALS = {"wind": 0, "smog": 1}


def station(name, x, y, signal, threshold):
    extra = {"BeaverBreeze.LocalAirStation": {
        "UseLocalAir": True, "Signal": LOCAL_SIGNALS[signal], "Mode": 0,
        "WindThreshold": threshold if signal == "wind" else 0.5,
        "SmogThreshold": threshold if signal == "smog" else 0.2}}
    place("WeatherStation.Folktails", x, y, 3, 1, [("Gear", 10), ("TreatedPlank", 8)], extra,
          colour=(80, 160, 255))
    labels.append(f"Weather station ({name}): ({x}, {y}), local {signal}")


station("ridge crest", 50, 143, "wind", 0.5)
# Upwind of the ridge (west) and in its lee (east), on the lowland.
place("LargeWindTurbine.Folktails", 24, 99, 3, 3, LARGE, colour=(240, 240, 240))
station("upwind of the ridge", 24, 96, "wind", 0.5)
place("LargeWindTurbine.Folktails", 70, 99, 3, 3, LARGE, colour=(240, 240, 240))
station("lee of the ridge", 70, 96, "wind", 0.5)
labels.append("Lowland windmills: upwind (24, 99) and in the ridge's lee (70, 99)")
reserve(20, 30, 92, 106)
reserve(66, 76, 92, 106)

# ---- Town --------------------------------------------------------------------------------------------------------
# District centre (from the base save) at (101, 130) 3x3, entrance (102, 129). Main street along y = 129.
DC = (101, 130)
occupied.update((DC[0] + i, DC[1] + j) for i in range(3) for j in range(3))
marks.extend((DC[0] + i, DC[1] + j, (255, 120, 0)) for i in range(3) for j in range(3))
reserve(84, 140, 106, 142)
for x in range(86, 136):
    path(x, 129)
labels.append("Main street: y 129, x 86-135")

# Lodges north of the street (entrance at local (1, -1) = on the street) and south of it (rotated 180: entrance
# at local (1, -1) rotated = the tile north of the lodge).
for x in (86, 89, 92, 95, 105, 108, 111):
    place("Lodge.Folktails", x, 130, 2, 2, [("Log", 12)], colour=(170, 110, 60))
for x in (88, 91, 94, 97, 105, 108):
    place("Lodge.Folktails", x, 127, 2, 2, [("Log", 12)], orientation="Cw180", colour=(170, 110, 60))
labels.append("Lodges along the street")


def workshop(workers, recipe=None, goods=()):
    idle_hour = {"MaxWorkPotential": 0, "ActualWorkPerformed": 0, "WasWorkingHour": False}
    manufactory = {"ProductionProgress": 0.0, "IngredientsConsumed": False}
    if recipe:
        manufactory["CurrentRecipe"] = recipe
    return {
        "Workplace": {"DesiredWorkers": workers},
        "Manufactory": manufactory,
        "WorkshopRandomNeedApplier": {"ApplicationTriggerProgress": 0.0},
        "WorkplaceWorkerType": {"WorkerType": "Beaver", "WasSet": True},
        "Inventory:Manufactory": {"Storage": {"Goods": [{"Good": g, "Amount": a} for g, a in goods]}},
        "WorkshopProductivityCounter": {"DailyProductivity": {
            "HourlyProductivities": [dict(idle_hour) for _ in range(24)],
            "CurrentProductivity": dict(idle_hour)}},
    }


# Industry at the east end of the street: two working refineries (entrance local (2, -1)) with the chimney
# between them, touching both (it vents their smog high up).
REFINERY = [("Plank", 30), ("Gear", 10), ("MetalBlock", 10)]
for x in (122, 126):
    place("Refinery.Folktails", x, 130, 3, 2, REFINERY,
          workshop(2, "Biofuel.Carrot", [("Carrot", 50), ("Water", 50)]), colour=(110, 110, 110))
place("BreezeChimney.Folktails", 125, 130, 1, 1, [("Plank", 12), ("ScrapMetal", 6)], colour=(60, 60, 60))
labels.append("Industry: refineries (122, 130) and (126, 130) working (carrots + water preloaded), chimney (125, 130)")
station("downwind of the industry", 131, 131, "smog", 0.1)

# Badwater pool south of the town (static), and the fans between it and the town blowing south (no rotation: a
# fan blows toward -y), powered by three large windmills east of them through a shaft line along y = 113.
pond(94, 104, 99, 106, G - 3, 3.0, 1.0, "Badwater pool (smog)")
FAN = [("Plank", 20), ("Gear", 6)]
for x in (98, 99, 100):
    place("BreezeFan.Folktails", x, 113, 1, 1, FAN, colour=(0, 200, 200))
labels.append("Fans (98-100, 113) blowing south over the badwater pool, away from the town")
WM = [(108, 112), (111, 112), (114, 112), (117, 112)]  # corners; centres (x + 1, 113)
for x, y in WM:
    place("LargeWindTurbine.Folktails", x, y, 3, 3, LARGE, colour=(240, 240, 240))
for x in range(101, 119):
    if x in (109, 112, 115, 118):  # windmill centres (their towers)
        continue
    if x < 108:
        assert (x, 113) not in occupied
        occupied.add((x, 113))
    shaft(x, 113, G)
labels.append("Fan and scrubber power: four large windmills (108-119, 112-114), shafts along y = 113 from x 101 into them")
SCRUBBER = [("Plank", 12), ("Gear", 6), ("MetalBlock", 6)]
for x in (102, 104, 106):
    place("BreezeScrubber.Folktails", x, 114, 1, 1, SCRUBBER, colour=(0, 160, 120))
labels.append("Air scrubbers (102, 104, 106; 114) beside the shaft line, between the fans and the town")
station("smog at the fans", 93, 110, "smog", 0.1)
station("smog behind the scrubbers", 102, 117, "smog", 0.1)

# ---- Trees -------------------------------------------------------------------------------------------------------
TREES = ["Pine", "Birch", "Oak"]
near_water = {}
for (wx, wy) in water:
    if water[(wx, wy)][1] > 0:
        continue
    for dx in range(-7, 8):
        for dy in range(-7, 8):
            x, y = wx + dx, wy + dy
            if 0 <= x < X and 0 <= y < Y:
                d = math.hypot(dx, dy)
                near_water[(x, y)] = min(near_water.get((x, y), 99), d)
trees = 0
for (x, y), d in near_water.items():
    if (x, y) in water or (x, y) in occupied or (x, y) in reserved or d < 1.5 or d > 7:
        continue
    if rnd.random() > 0.62 - 0.05 * d:
        continue
    if rnd.random() < 0.07:
        template = "BlueberryBush"
    else:
        # Clumps: species by position, a few mixed in.
        template = TREES[int((x // 9 + y // 11)) % 3] if rnd.random() < 0.8 else rnd.choice(TREES)
    entity(template, x, y, H[x][y], {"CoordinatesOffsetter": {"Random": True}})
    occupied.add((x, y))
    marks.append((x, y, (30, 90, 30) if template != "BlueberryBush" else (90, 60, 140)))
    trees += 1
labels.append(f"Trees and bushes: {trees}, along the river and around the clean ponds")

# ---- Water sources -----------------------------------------------------------------------------------------------
for x, y in river_sources:
    occupied.add((x, y))
    entity("WaterSource", x, y, H[x][y], {
        "WaterSource": {"SpecifiedStrength": 1.2, "CurrentStrength": 1.2},
        "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                   "DaysUntilActivation": 10.0, "DaysPassed": 0.0}})

# ---- Settlement from the base save --------------------------------------------------------------------------------
TOWN_SPOTS = [(100.5, 127.5), (102.5, 127.5), (104.5, 128.5), (99.5, 128.5), (103.5, 128.5)]
for e in world["Entities"]:
    t, c = e["Template"], e["Components"]
    if t.startswith("DistrictCenter."):
        bx, by = c["BlockObject"]["Coordinates"]["X"], c["BlockObject"]["Coordinates"]["Y"]
        assert (bx, by) == DC, ("district centre moved in the base save", bx, by)
        assert all(H[bx + i][by + j] == G for i in range(3) for j in range(3)), "DC area not flat"
        c["BlockObject"]["Coordinates"]["Z"] = G
        entities.append(e)
    elif t in ("BeaverAdult", "BeaverChild"):
        p = c["Character"]["Position"]
        p["Y"] = float(G)
        px, pz = TOWN_SPOTS[len(entities) % len(TOWN_SPOTS)]
        p["X"], p["Z"] = px, pz
        entities.append(e)
world["Entities"] = entities

# ---- Write -------------------------------------------------------------------------------------------------------
assert max(max(col) for col in H) < Z
voxels = ["0"] * (N * Z)
for x in range(X):
    for y in range(Y):
        for k in range(H[x][y]):
            voxels[k * N + y * X + x] = "1"
s["TerrainMap"]["Voxels"]["Array"] = " ".join(voxels)
levels = s["WaterMapNew"]["Levels"]
cols = ["0"] * (N * levels)
for (x, y), (depth, contamination) in water.items():
    cols[y * X + x] = f"{depth}:{contamination}:0:{H[x][y]}:{depth}"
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
s["CameraService"]["CameraState"]["Target"] = {"X": 103.0, "Y": float(G), "Z": 112.0}
s["CameraService"]["CameraState"]["ZoomLevel"] = 4.0

files["world.json"] = json.dumps(world, separators=(",", ":")).encode()
meta = json.loads(files["save_metadata.json"])
meta["Timestamp"] = datetime.now().strftime("%m/%d/%Y %H:%M:%S")
files["save_metadata.json"] = json.dumps(meta, separators=(",", ":")).encode()
files.pop("save_thumbnail.jpg", None)
with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED) as z:
    for name, data in files.items():
        z.writestr(name, data)

print(f"Map {X}x{Y}x{Z}, ground {G}; {len(entities)} entities; {len(water)} water tiles")
for line in labels:
    print("  " + line)

if preview_path:
    from PIL import Image
    img = Image.new("RGB", (X, Y))
    px = img.load()
    for x in range(X):
        for y in range(Y):
            if (x, y) in water:
                d, c = water[(x, y)]
                px[x, Y - 1 - y] = (110, 90, 60) if c > 0 else (40, 100, 200)
            else:
                v = min(255, 70 + (H[x][y] - G + 3) * 14)
                px[x, Y - 1 - y] = (v // 2, v, v // 3)
    for x, y, colour in marks:
        px[x, Y - 1 - y] = colour
    img.resize((X * 3, Y * 3), Image.NEAREST).save(preview_path)
    print("preview:", preview_path, "(north = up: y grows upward)")
