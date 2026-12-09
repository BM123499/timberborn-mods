"""Builds the "CurrentsShowcase" save for Beaver Currents: a scene for screenshots and for trying the mod.

Usage: python make_currents_showcase.py <base.timber> <out.timber> [preview.png]
(base = Saves/CurrentsLab/CurrentsLab.timber: Folktails, district centre at (101, 130), beavers, the mods list.)

256x256 map, ground top z = G. A river, west to east:
  - springs on a rolling highland (x 0-61, 6-8 above the lowland) feed a 4-wide river that runs to the
    highland's edge and falls 6 m into a lake (x 70-102);
  - out of the lake the river runs east past the town; a weir (dams across the river at x 165) backs it up and
    turns part of it into a mill race (2 wide, 2 deep, y 160-161, x 138-191) with a floodgate at its head and three
    water wheels; the race rejoins the river below the weir;
  - past the mill the river meanders to the east edge, where the game drains it. A badwater stream comes down a
    ravine from the north (x 212-213) and joins it; further down, a side bay on the north bank (x 228-239) where
    the current turns an eddy (contamination and momentum overlays).
Forests along the banks, a small town with lodges, a path to the mill. Stream gauges before and after the
wheels and the weir.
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
rnd = random.Random(1062)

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
water = {}        # (x, y) -> depth
occupied = set()
reserved = set()  # kept free of trees
entities = []
labels = []
marks = []


def reserve(x0, x1, y0, y1):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            reserved.add((x, y))


def channel(x0, x1, y0, y1, floor, depth):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            H[x][y] = floor
            water[(x, y)] = depth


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
    """A finished building with its footprint's corner at (x, y) on flat dry free ground (Cw180: the save stores
    the footprint's far corner, Blocks.Transform)."""
    tiles = {(x + i, y + j) for i in range(sx) for j in range(sy)}
    levels = {H[i][j] for i, j in tiles}
    assert len(levels) == 1 and not any(t in water for t in tiles) and not (tiles & occupied), ("site", template, x, y)
    occupied.update(tiles)
    assert orientation in (None, "Cw180"), orientation
    sx0, sy0 = (x + sx - 1, y + sy - 1) if orientation == "Cw180" else (x, y)
    c = cost(goods)
    c.update(extra or {})
    entity(template, sx0, sy0, levels.pop(), c, orientation)
    marks.extend((i, j, colour) for i, j in tiles)


def path(x, y):
    assert (x, y) not in water and (x, y) not in occupied, ("path site", x, y)
    occupied.add((x, y))
    entity("Path", x, y, H[x][y])
    marks.append((x, y, (230, 210, 150)))


def source(x, y, strength):
    assert (x, y) in water and (x, y) not in occupied, ("source site", x, y)
    occupied.add((x, y))
    entity("WaterSource", x, y, H[x][y], {
        "WaterSource": {"SpecifiedStrength": strength, "CurrentStrength": strength},
        "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                   "DaysUntilActivation": 10.0, "DaysPassed": 0.0}})
    marks.append((x, y, (255, 255, 255)))


def in_water(template, x, y, sx, sy, goods, extra=None, colour=(170, 110, 60), keep_water=True):
    """A structure standing on a channel floor (wheels keep their water; dams and gates start dry)."""
    tiles = {(x + i, y + j) for i in range(sx) for j in range(sy)}
    floors = {H[i][j] for i, j in tiles}
    assert len(floors) == 1 and all(t in water for t in tiles) and not (tiles & occupied), ("water site", template, x, y)
    occupied.update(tiles)
    if not keep_water:
        for t in tiles:
            water.pop(t)
    c = cost(goods)
    c.update(extra or {})
    entity(template, x, y, floors.pop(), c)
    marks.extend((i, j, colour) for i, j in tiles)


def gauge(x, y, name):
    assert (x, y) in water and (x, y) not in occupied, ("gauge site", x, y)
    occupied.add((x, y))
    entity("StreamGauge.Folktails", x, y, H[x][y],
           {"StreamGauge": {"HighestWaterLevel": 0.0}, **cost([("Log", 2), ("Plank", 4)])}, orientation="Cw90")
    marks.append((x, y, (255, 60, 200)))
    labels.append(f"  stream gauge {name}: ({x}, {y})")


# ---- Terrain ------------------------------------------------------------------------------------------------------
# Highland: 6 above the lowland, rolling up to 8, to x 61; a stepped edge x 62-66 down to the lowland.
for x in range(0, 67):
    for y in range(Y):
        roll = 1.0 + 0.8 * math.sin(x / 9.0 + y / 23.0) + 0.7 * math.sin(y / 11.0 - x / 17.0)
        top = G + 6 + max(0, round(roll))
        if x <= 61:  # full height along the highland river's banks, up to the fall
            H[x][y] = top
        else:
            H[x][y] = G + max(0, round(5 * (66 - x) / 4))


def hill(cx, cy, height, radius):
    for x in range(max(0, cx - radius), min(X, cx + radius + 1)):
        for y in range(max(0, cy - radius), min(Y, cy + radius + 1)):
            r = math.hypot(x - cx, (y - cy) * 1.2)
            if r < radius:
                H[x][y] = max(H[x][y], G + round(height * (1 - r / radius) ** 1.3))


for cx, cy, h, r in [(190, 70, 7, 26), (235, 110, 5, 18), (150, 35, 4, 16), (140, 225, 6, 20), (225, 225, 8, 22)]:
    hill(cx, cy, h, r)

RIVER = (168, 171)  # the river's rows from the lake to the meanders
# Highland river: 4 wide, 2 deep (floor G + 4), springs at x 4; falls off the highland's edge at x 62.
channel(4, 61, RIVER[0], RIVER[1], G + 4, 0.4)
for y in range(RIVER[0], RIVER[1] + 1):
    source(4, y, 1.2)
labels.append(f"Highland river: y {RIVER[0]}-{RIVER[1]}, x 4-61, floor {G + 4}, springs 4 x 1.2 at x 4")
# Below the fall, into the lake.
channel(62, 72, RIVER[0], RIVER[1], G - 2, 0.6)
labels.append("Waterfall: 6 m at x 62")
# Lake: ellipse, 3 deep.
for x in range(66, 106):
    for y in range(150, 192):
        if ((x - 86) / 16.5) ** 2 + ((y - 170) / 11.5) ** 2 <= 1:
            H[x][y] = G - 3
            water[(x, y)] = 2.5
labels.append("Lake: centre (86, 170), x 70-102, y 159-181, 3 deep")
# River below the lake: straight past the town and the mill to x 205, then meanders to the east edge.
channel(100, 205, RIVER[0], RIVER[1], G - 2, 0.5)
for x in range(206, X):
    yc = 169.5 + 8 * math.sin((x - 205) / 18.0)
    channel(x, x, round(yc) - 2, round(yc) + 1, G - 2, 0.5)
labels.append("River: y 168-171 from the lake to x 205, meanders to the east edge (drains there)")


def badwater_source(x, y, strength):
    assert (x, y) in water and (x, y) not in occupied, ("badwater source site", x, y)
    occupied.add((x, y))
    entity("BadwaterSource", x, y, H[x][y], {
        "WaterSource": {"SpecifiedStrength": strength, "CurrentStrength": strength},
        "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                   "DaysUntilActivation": 10.0, "DaysPassed": 0.0}})
    marks.append((x, y, (140, 90, 40)))


# Badwater stream: 2 wide, 1 deep, down a ravine through the north-east hill into the river's north bank, below
# the mill (its plume keeps to the north bank for a while: contamination overlay).
TRIB = (212, 213)
river_top = max(y for (x, y) in water if x == TRIB[0])
channel(TRIB[0], TRIB[1], river_top + 1, 232, G - 1, 0.3)
for x in TRIB:
    badwater_source(x, 232, 0.4)
labels.append(f"Badwater stream: x {TRIB[0]}-{TRIB[1]}, y {river_top + 1}-232, sources 2 x 0.4 at y 232")
# Side bay on the north bank of the meander, open to the river: the current drags its water round in an eddy
# (momentum overlay); its far end is still water that mixes (the contamination overlay's dots).
BAY = (228, 239)
bay_y0 = min(max(y for (x, y) in water if x == bx) for bx in range(BAY[0], BAY[1] + 1)) - 1
for bx in range(BAY[0], BAY[1] + 1):
    channel(bx, bx, bay_y0, 195, G - 2, 0.5)
reserve(BAY[0] - 2, BAY[1] + 2, bay_y0, 197)
labels.append(f"Side bay: x {BAY[0]}-{BAY[1]}, y {bay_y0}-195, open to the river")

# Mill race: head (x 138-139) and tail (x 190-191) cuts from the river's south bank, race along y 160-161.
RACE = (160, 161)
# Bed level with the river (G - 2): a wheel floods with water over 2 m above its base, and the weir holds the
# river ~0.65 m + the spill (~0.5 m) above its bed: a race one deeper (G - 3) had ~2.15 m over the wheels.
RACE_FLOOR = G - 2
channel(138, 139, RACE[0], RIVER[0] - 1, RACE_FLOOR, 0.5)
channel(138, 191, RACE[0], RACE[1], RACE_FLOOR, 0.5)
channel(190, 191, RACE[0], RIVER[0] - 1, RACE_FLOOR, 0.5)
labels.append("Mill race: y 160-161, x 138-191, 2 deep (bed level with the river); head cut x 138-139, tail cut x 190-191")
reserve(132, 197, 150, 167)

# ---- Water structures -------------------------------------------------------------------------------------------
# Weir: dams across the river (0.65 m) between the race's head and tail: the river backs up into the race.
for y in range(RIVER[0], RIVER[1] + 1):
    in_water("Dam.Folktails", 165, y, 1, 1, [("Log", 20)], keep_water=False)
labels.append("Weir: dams across the river at x 165")
# Floodgate at the race's head (1 m gate, open).
for x in (138, 139):
    in_water("Floodgate.Folktails", x, 164, 1, 1, [("Log", 10), ("Plank", 5)],
             {"Floodgate": {"Height": 0.0, "AutomationHeight": 1.0, "IsSynchronized": True}}, keep_water=False)
labels.append("Floodgate (open) at the race's head: (138-139, 164)")
# Water wheels in the race (3 x 2, water along +x through their middle column).
for x in (148, 160, 172):
    in_water("WaterWheel.Folktails", x, RACE[0], 3, 2, [("Log", 50)])
labels.append("Water wheels in the race: x 148, 160, 172")
gauge(143, RACE[0], "race, before the wheels")
gauge(184, RACE[0], "race, after the wheels")
gauge(158, RIVER[0], "river above the weir")
gauge(172, RIVER[0], "river below the weir")

# ---- Town --------------------------------------------------------------------------------------------------------
DC = (101, 130)  # from the base save, entrance (102, 129)
occupied.update((DC[0] + i, DC[1] + j) for i in range(3) for j in range(3))
marks.extend((DC[0] + i, DC[1] + j, (255, 120, 0)) for i in range(3) for j in range(3))
reserve(84, 132, 120, 142)
for x in range(86, 130):
    path(x, 129)
for y in range(130, 158):  # to the mill race's bank
    path(129, y)
reserve(127, 131, 130, 158)
for x in (86, 89, 92, 95, 105, 108, 111, 114):
    place("Lodge.Folktails", x, 130, 2, 2, [("Log", 12)], colour=(170, 110, 60))
for x in (88, 91, 94, 97, 105, 108, 111):
    place("Lodge.Folktails", x, 127, 2, 2, [("Log", 12)], orientation="Cw180", colour=(170, 110, 60))
labels.append("Town: street along y 129 (x 86-129), lodges, path north along x 129 to the mill race")

# ---- Trees -------------------------------------------------------------------------------------------------------
TREES = ["Pine", "Birch", "Oak"]
near = {}
for (wx, wy) in water:
    for dx in range(-7, 8):
        for dy in range(-7, 8):
            x, y = wx + dx, wy + dy
            if 0 <= x < X and 0 <= y < Y:
                near[(x, y)] = min(near.get((x, y), 99), math.hypot(dx, dy))
trees = 0
for (x, y), d in near.items():
    if (x, y) in water or (x, y) in occupied or (x, y) in reserved or d < 1.5 or d > 7:
        continue
    if 59 <= x <= 66 and RIVER[0] - 3 <= y <= RIVER[1] + 3:
        continue  # keep the waterfall in view
    if rnd.random() > 0.62 - 0.05 * d:
        continue
    template = "BlueberryBush" if rnd.random() < 0.07 else (
        TREES[(x // 9 + y // 11) % 3] if rnd.random() < 0.8 else rnd.choice(TREES))
    entity(template, x, y, H[x][y], {"CoordinatesOffsetter": {"Random": True}})
    occupied.add((x, y))
    marks.append((x, y, (30, 90, 30) if template != "BlueberryBush" else (90, 60, 140)))
    trees += 1
labels.append(f"Trees and bushes: {trees}, along the banks")

# ---- Settlement from the base save --------------------------------------------------------------------------------
TOWN_SPOTS = [(100.5, 127.5), (102.5, 127.5), (104.5, 128.5), (99.5, 128.5), (103.5, 128.5)]
for e in world["Entities"]:
    t, c = e["Template"], e["Components"]
    if t.startswith("DistrictCenter."):
        bx, by = c["BlockObject"]["Coordinates"]["X"], c["BlockObject"]["Coordinates"]["Y"]
        assert (bx, by) == DC and t == "DistrictCenter.Folktails", ("base save's district centre", t, bx, by)
        assert all(H[bx + i][by + j] == G for i in range(3) for j in range(3)), "DC area not flat"
        c["BlockObject"]["Coordinates"]["Z"] = G
        entities.append(e)
    elif t in ("BeaverAdult", "BeaverChild"):
        p = c["Character"]["Position"]
        p["Y"] = float(G)
        p["X"], p["Z"] = TOWN_SPOTS[len(entities) % len(TOWN_SPOTS)]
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
s["FactionService"]["Id"] = "Folktails"
s["BuildingUnlockingService"] = {"UnlockedBuildings": sorted({e["Template"] for e in entities if any(
    k in e["Template"] for k in ("Wheel", "Gauge", "Dam", "Floodgate"))})}
s["DayNightCycle"]["DayProgress"] = 0.4  # midday light

# One save per shot, each opening on its subject. Camera: Target (map x, height, map y); HorizontalAngle 0 looks
# toward +y, 90 toward +x, 270 toward -x; VerticalAngle is the tilt down; a lower ZoomLevel is closer.
SHOTS = [
    ("0 Overview", (160.0, G, 160.0), 6.0, 0.0, 56.0),
    ("1 Waterfall and lake (Shift+J depth, J flow)", (84.0, G, 170.0), 5.0, 270.0, 50.0),
    ("2 Mill race and wheels (J flow, Shift+J depth)", (160.0, G, 161.0), 4.0, 0.0, 45.0),
    ("3 Weir and floodgate", (152.0, G, 166.0), 4.5, 300.0, 50.0),
    # The overlay button cycles flow, depth, contamination, power, momentum (J shows it, Shift+J the next mode).
    ("4 Water power at the mill (overlay - power)", (165.0, G, 163.0), 4.0, 0.0, 60.0),
    ("5 Waterfall momentum (overlay - momentum)", (80.0, G, 170.0), 5.0, 90.0, 55.0),
    ("6 Badwater stream and side bay (overlay - contamination)", (222.0, G, 182.0), 5.0, 0.0, 55.0),
    ("7 Eddy in the side bay (overlay - momentum, flow)", (233.0, G, 184.0), 3.5, 0.0, 65.0),
]
import os
out_dir = os.path.dirname(out_path) or "."
os.makedirs(out_dir, exist_ok=True)
for name, (tx, ty, tz), zoom, hang, vang in SHOTS:
    s["CameraService"]["CameraState"] = {"Target": {"X": tx, "Y": float(ty), "Z": tz}, "ZoomLevel": zoom,
                                         "HorizontalAngle": hang, "VerticalAngle": vang}
    files["world.json"] = json.dumps(world, separators=(",", ":")).encode()
    meta = json.loads(files["save_metadata.json"])
    meta["Timestamp"] = datetime.now().strftime("%m/%d/%Y %H:%M:%S")
    files["save_metadata.json"] = json.dumps(meta, separators=(",", ":")).encode()
    with zipfile.ZipFile(os.path.join(out_dir, name + ".timber"), "w", zipfile.ZIP_DEFLATED) as z:
        for fname, data in files.items():
            z.writestr(fname, data)
    print("wrote", name)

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
                px[x, Y - 1 - y] = (40, 100, 200) if H[x][y] < G else (90, 150, 230)
            else:
                v = min(255, 70 + (H[x][y] - G + 3) * 14)
                px[x, Y - 1 - y] = (v // 2, v, v // 3)
    for x, y, colour in marks:
        px[x, Y - 1 - y] = colour
    img.resize((X * 3, Y * 3), Image.NEAREST).save(preview_path)
    print("preview:", preview_path, "(+y up)")
