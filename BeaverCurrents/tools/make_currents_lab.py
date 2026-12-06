"""Builds the "CurrentsLab" test save for Beaver Currents from an existing Timberborn save.

Usage: python make_currents_lab.py <base.timber> <out.timber>
(e.g. base = Saves/BreezeLab/BreezeLab.timber, out = Saves/CurrentsLab/CurrentsLab.timber)

Flat 256x256 map (ground top z = G). Water lanes run west -> east from water sources at x = 150 and drain off the
east edge (the game removes water there), so they settle into steady currents:
  - five 2-wide test channels, 3 deep (floor G - 3), side by side (north part of the map, y 150-190):
    reference (no wheel), one wheel, four wheels in a row, a wheel with a bypass around it, and a strong
    current where the backed-up water can flood the wheel (it floods when the water is over 2 m above its base);
  - an overlay showcase (south, y 60-125): a river with a 2 m waterfall, a lake with an inlet and an outlet,
    and a still pond.
Stream gauges sit before and after the wheels. Water wheels: WaterWheel.Folktails (3 x 2 x 3, water tiles = its
middle column, water expected along x), placed finished on the channel floor. Keeps the district centre and
beavers of the base save; everything else is rebuilt.
Packed array layout (MapIndexService.Pack): index = level * X*Y + y * X + x.
"""
import json
import sys
import uuid
import zipfile
from datetime import datetime

G = 4          # ground top (voxels z < G are solid)
FLOOR = G - 3  # test channels: 3 deep
X0 = 150       # lanes start here (sources) and run to the east edge

base_path, out_path = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(base_path) as z:
    world = json.loads(z.read("world.json"))
    files = {n: z.read(n) for n in z.namelist()}
s = world["Singletons"]
X, Y = s["MapSize"]["Size"]["X"], s["MapSize"]["Size"]["Y"]
N = X * Y
Z = len(s["TerrainMap"]["Voxels"]["Array"].split(" ")) // N
H = [[G] * Y for _ in range(X)]   # H[x][y] = terrain top
water = {}                         # (x, y) -> depth
occupied = set()                   # (x, y) tiles taken by buildings/sources on the floor
entities = []
labels = []


def rect(x0, x1, y0, y1, h):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            H[x][y] = h


def fill(x0, x1, y0, y1, depth):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            water[(x, y)] = depth


def channel(x0, x1, y0, y1, floor, depth=0.4):
    rect(x0, x1, y0, y1, floor)
    fill(x0, x1, y0, y1, depth)


def entity(template, x, y, z, components=None, orientation=None):
    block = {"Coordinates": {"X": x, "Y": y, "Z": z}}
    if orientation:
        block["Orientation"] = orientation
    c = {"BlockObject": block}
    c.update(components or {})
    entities.append({"Id": str(uuid.uuid4()), "Template": template, "Components": c})


def source(x, y, strength):
    assert (x, y) in water and (x, y) not in occupied, ("source site", x, y)
    occupied.add((x, y))
    entity("WaterSource", x, y, H[x][y], {
        "WaterSource": {"SpecifiedStrength": strength, "CurrentStrength": strength},
        # Disabled countdown = always on (as in the game's maps).
        "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                   "DaysUntilActivation": 10.0, "DaysPassed": 0.0}})


def wheel(x, y, name):
    """WaterWheel.Folktails at corner (x, y): x..x+2 along the channel, y..y+1 across it (no rotation:
    the water runs along +x through its middle column x+1)."""
    tiles = {(x + i, y + j) for i in range(3) for j in range(2)}
    floors = {H[i][j] for i, j in tiles}
    assert len(floors) == 1 and all(t in water for t in tiles) and not (tiles & occupied), ("wheel site", name)
    occupied.update(tiles)
    entity("WaterWheel.Folktails", x, y, floors.pop(),
           {"Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": "Log", "Amount": 50}]}}})
    labels.append(f"  wheel {name}: x {x}-{x + 2}, y {y}-{y + 1}")


def gauge(x, y, name):
    assert (x, y) in water and (x, y) not in occupied, ("gauge site", x, y)
    occupied.add((x, y))
    entity("StreamGauge.Folktails", x, y, H[x][y],
           {"StreamGauge": {"HighestWaterLevel": 0.0},
            "Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": "Log", "Amount": 2},
                                                                 {"Good": "Plank", "Amount": 4}]}}},
           orientation="Cw90")
    labels.append(f"  stream gauge {name}: ({x}, {y})")


def lane(y, name, strength):
    """A 2-wide, 3-deep channel from X0 to the east edge, fed by a water source on each of its two tiles."""
    channel(X0, X - 1, y, y + 1, FLOOR)
    source(X0, y, strength)
    source(X0, y + 1, strength)
    labels.append(f"{name}: channel y {y}-{y + 1}, x {X0}-{X - 1}, sources 2 x {strength}")


# ---- Test channels (wheel mechanics) -------------------------------------------------------------------------
LANE_STRENGTH = 1.0

lane(150, "A. Reference (no wheel)", LANE_STRENGTH)
gauge(185, 150, "A before (x 185)")
gauge(215, 150, "A after (x 215)")

lane(158, "B. One wheel", LANE_STRENGTH)
gauge(185, 158, "B before")
wheel(199, 158, "B")
gauge(215, 158, "B after")

lane(166, "C. Four wheels in a row (6 tiles apart)", LANE_STRENGTH)
gauge(172, 166, "C before the first")
for k in range(4):
    wheel(180 + 9 * k, 166, f"C{k + 1}")
gauge(222, 166, "C after the last")

lane(174, "D. Wheel with a bypass (1-wide channel at y 178, joined at x 185 and x 215)", LANE_STRENGTH)
channel(185, 215, 176, 178, FLOOR)  # cross cuts + bypass: y 176-177 only at the ends, y 178 all along
for x in range(186, 215):
    for y in (176, 177):
        H[x][y] = G
        water.pop((x, y), None)
gauge(190, 174, "D before")
wheel(199, 174, "D")
gauge(200, 178, "D bypass (beside the wheel)")
gauge(220, 174, "D after the join")

lane(186, "E. Strong current: can the backed-up water flood the wheel? (over 2 m above its base)", 3.0)
gauge(190, 186, "E before")
wheel(199, 186, "E")
gauge(215, 186, "E after")

# ---- Overlay showcase ------------------------------------------------------------------------------------------
# F. River with a 2 m waterfall: 3 wide, floor G - 1 down to G - 3 at x = 200.
channel(X0, 199, 70, 72, G - 1, 0.3)
channel(200, X - 1, 70, 72, G - 3, 0.3)
for y in (70, 71, 72):
    source(X0, y, 0.6)
labels.append("F. River with a 2 m waterfall at x 200: y 70-72, sources 3 x 0.6")
# G. Lake with an inlet and an outlet: fast in the channels, slow in the middle of the lake.
channel(X0, 169, 99, 100, G - 1, 0.3)              # inlet
channel(170, 200, 90, 110, G - 3, 2.0)             # lake, 3 deep
channel(201, X - 1, 99, 100, G - 2, 0.3)           # outlet, 2 deep (the lake drains to about 1 m)
source(X0, 99, 1.0)
source(X0, 100, 1.0)
labels.append("G. Lake x 170-200, y 90-110 (3 deep), inlet y 99-100 from x 150, outlet to the east edge")
# H. Still pond: no source, no outlet (all dark blue on the overlay).
channel(160, 166, 118, 124, G - 2, 1.5)
labels.append("H. Still pond: x 160-166, y 118-124")

# ---- Keep the settlement (district centre + beavers), at the ground height -------------------------------------
for e in world["Entities"]:
    t, c = e["Template"], e["Components"]
    if t.startswith("DistrictCenter."):
        bx, by = c["BlockObject"]["Coordinates"]["X"], c["BlockObject"]["Coordinates"]["Y"]
        assert all(H[bx + i][by + j] == G for i in range(-2, 5) for j in range(-2, 5)), "DC area not flat"
        c["BlockObject"]["Coordinates"]["Z"] = G
        entities.append(e)
    elif t in ("BeaverAdult", "BeaverChild"):
        c["Character"]["Position"]["Y"] = float(G)
        entities.append(e)
world["Entities"] = entities

# ---- Terrain and water -------------------------------------------------------------------------------------------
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
    cols[y * X + x] = f"{depth}:0:0:{H[x][y]}:{depth}"  # depth:contamination:overflow:floor:old depth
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
s["CameraService"]["CameraState"]["Target"] = {"X": 200.0, "Y": float(G), "Z": 168.0}
s["CameraService"]["CameraState"]["ZoomLevel"] = 8.0

files["world.json"] = json.dumps(world, separators=(",", ":")).encode()
meta = json.loads(files["save_metadata.json"])
meta["Timestamp"] = datetime.now().strftime("%m/%d/%Y %H:%M:%S")
mods = [m for m in meta.get("Mods", []) if m.get("Id") != "BeaverCurrents"]
mods.append({"Id": "BeaverCurrents", "Name": "Beaver Currents", "Version": "0.1.0.0"})
meta["Mods"] = mods
files["save_metadata.json"] = json.dumps(meta, separators=(",", ":")).encode()
with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED) as z:
    for name, data in files.items():
        z.writestr(name, data)

print(f"Map {X}x{Y}x{Z}, ground {G}; {len(entities)} entities; {len(water)} water tiles")
for line in labels:
    print(line)
