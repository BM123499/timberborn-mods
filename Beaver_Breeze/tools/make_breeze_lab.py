"""Builds the "BreezeLab" test save for Beaver Breeze from a fresh Timberborn save.

Usage: python make_breeze_lab.py <base.timber> <out.timber> [Folktails|IronTeeth]

IronTeeth switches the save's faction and district centre and uses the Iron Teeth buildings; what Iron Teeth
lacks (windmills, refineries, the carousel, lodges, contamination barriers) is left out, piles become industrial piles.

Flat 256x256 map (ground top z = G) with: a tall wall, a wall with a gap, a hill, a tower,
an exposed and a sheltered clean pond (evaporation), badwater pools and canals (smog), working
industry, a sealed room with fans outside (smog must not cross its walls), a smog yard next to the district centre (beavers breathe smog), weather stations reading
the local air, finished large wind turbines placed to compare, a windmill yard (rows, small
and large windmills, fans at rotor height), a row of game buildings shaped by their 3D models (storage,
battery, houses, tank, platforms) and a working, powered carousel (its breeze). Keeps the district centre
and beavers of the base save.
Packed array layout (MapIndexService.Pack): index = level * X*Y + y * X + x.
"""
import json
import sys
import uuid
import zipfile
from datetime import datetime

G = 4  # ground top (voxels z < G are solid)

base_path, out_path = sys.argv[1], sys.argv[2]
FACTION = sys.argv[3] if len(sys.argv) > 3 else "Folktails"
assert FACTION in ("Folktails", "IronTeeth"), FACTION
with zipfile.ZipFile(base_path) as z:
    world = json.loads(z.read("world.json"))
    files = {n: z.read(n) for n in z.namelist()}
s = world["Singletons"]
X, Y = s["MapSize"]["Size"]["X"], s["MapSize"]["Size"]["Y"]
N = X * Y
Z = len(s["TerrainMap"]["Voxels"]["Array"].split(" ")) // N  # terrain levels
H = [[G] * Y for _ in range(X)]  # H[x][y] = terrain top
water = {}  # (x, y) -> (depth, contamination)
roofs = set()  # (x, y, z): terrain voxels above open air (a slab over a tunnel)
labels = []


def rect(x0, x1, y0, y1, h):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            H[x][y] = h


def pond(x0, x1, y0, y1, floor, depth, contamination, name):
    rect(x0, x1, y0, y1, floor)
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            water[(x, y)] = (depth, contamination)
    labels.append(f"{name}: x {x0}-{x1}, y {y0}-{y1}")


# 1. Tall wall (wakes): 2 thick, 41 long, 12 high.
rect(150, 151, 30, 70, G + 12)
labels.append("Tall wall: x 150-151, y 30-70, 12 high")
# 2. Wall with a 3-tile gap (speed-up through the gap).
rect(40, 41, 15, 105, G + 10)
rect(40, 41, 59, 61, G)
labels.append("Gap wall: x 40-41, y 15-105, 10 high, gap at y 59-61")
# 3. Stepped hill, flat top (radius 4), 12 high, foot radius 22.
cx, cy = 200, 200
for x in range(cx - 23, cx + 24):
    for y in range(cy - 23, cy + 24):
        r = ((x - cx) ** 2 + (y - cy) ** 2) ** 0.5
        if r <= 4:
            H[x][y] = G + 12
        elif r < 22:
            H[x][y] = G + max(0, round(12 * (22 - r) / 18))
labels.append("Hill: centre (200, 200), 12 high, flat top")
# 4. Tower 6x6, 16 high (vortex shedding).
rect(60, 65, 180, 185, G + 16)
labels.append("Tower: x 60-65, y 180-185, 16 high")
# 5. Evaporation: sheltered pond inside a walled square vs an exposed one. Both 3 deep, clean.
for x in range(150, 172):
    for y in range(140, 162):
        if x in (150, 171) or y in (140, 161):
            H[x][y] = G + 8
labels.append("Enclosure: x 150-171, y 140-161, 8 high")
pond(158, 163, 148, 153, G - 3, 3.0, 0.0, "Sheltered pond (inside enclosure)")
pond(120, 125, 148, 153, G - 3, 3.0, 0.0, "Exposed pond")
# 6. Smog: badwater pool west of the district centre, and a big open pool.
pond(80, 87, 126, 133, G - 3, 3.0, 1.0, "Badwater pool near the district centre")
pond(100, 109, 60, 69, G - 3, 3.0, 1.0, "Open badwater pool")

# 7. Smog examples (north strip, y >= 196). Permanent ones are fed by badwater sources (3x3) in
# channels that run off the map edge, where the game drains water (no flooding).
sources = []   # (x, y, z, strength): corner of a 3x3 BadwaterSource
barriers = []  # (x, y): 1x1 contamination barriers on the ground


def canal(x0, x1, y0, y1, name):
    pond(x0, x1, y0, y1, G - 2, 0.5, 1.0, name)


# 7a. Smog river: north-south badwater canal draining off the top edge. Downwind (+x): a barrier
# patch (soil under it stays clean) and a wall the smog piles up against (clean air behind).
canal(10, 12, 200, Y - 1, "Smog river (source at the south end, drains off the top edge)")
sources.append((10, 200, G - 2, 1.0))
for x in range(30, 36):
    for y in range(215, 221):
        barriers.append((x, y))
labels.append("Barrier patch in the smog: x 30-35, y 215-220")
rect(60, 61, 196, 252, G + 10)
labels.append("Smog wall: x 60-61, y 196-252, 10 high")
# 7b. Smog trap: badwater pool inside a walled square vs the same pool in the open (both static).
for x in range(100, 122):
    for y in range(200, 222):
        if x in (100, 121) or y in (200, 221):
            H[x][y] = G + 8
labels.append("Smog trap enclosure: x 100-121, y 200-221, 8 high")
pond(108, 113, 208, 213, G - 3, 3.0, 1.0, "Trapped badwater pool (inside the enclosure)")
pond(135, 140, 208, 213, G - 3, 3.0, 1.0, "Open badwater pool (same size, for comparison)")
# 7c. Smog along the wind: east-west canal (source at the west end) draining off the east edge.
# With wind toward +x the smog keeps adding up along it.
canal(80, X - 1, 244, 246, "Downwind canal (source at x 80, drains off the east edge)")
sources.append((80, 244, G - 2, 1.0))

# Large wind turbines (3x3, corner coordinates).
turbines = [
    ("wall upwind", 135, 49), ("wall lee 1", 154, 49), ("wall lee 2", 160, 49), ("wall lee 3", 168, 49),
    ("wall lee 4", 180, 49), ("wall far", 200, 49),
    ("gap upwind", 30, 59), ("gap exit", 43, 59), ("behind gap wall", 43, 35), ("gap far", 60, 59),
    ("hill top", 199, 199), ("hill foot upwind", 170, 199), ("hill foot lee", 228, 199),
    ("tower upwind", 50, 181), ("tower lee 1", 68, 181), ("tower lee 2", 76, 181),
    ("open reference", 120, 100),
]
entities = []
for name, x, y in turbines:
    hs = {H[x + i][y + j] for i in range(3) for j in range(3)}
    assert len(hs) == 1 and not any((x + i, y + j) in water for i in range(3) for j in range(3)), name
    entities.append({
        "Id": str(uuid.uuid4()), "Template": "LargeWindTurbine.Folktails",
        "Components": {
            "BlockObject": {"Coordinates": {"X": x, "Y": y, "Z": hs.pop()}},
            "Inventory:ConstructionSite": {"Storage": {"Goods": [
                {"Good": "Paper", "Amount": 30}, {"Good": "Gear", "Amount": 20}, {"Good": "Plank", "Amount": 40}]}},
        },
    })

# 8. Industry smog. Two Folktails refineries (no power needed) east of the district centre, connected to
# it by a path along y = 129 (all entrances are the tile south of the footprint, at local x given below),
# preloaded with carrots and water: they really work, so their roofs emit smog while producing.
# Plus an unpowered smelter and explosives factory (idle: emit only with "Debug: idle industry emits smog").
occupied = set()


def footprint(x, y, sx, sy):
    return {(x + i, y + j) for i in range(sx) for j in range(sy)}


def building(template, x, y, sx, sy, cost, extra=None):
    tiles = footprint(x, y, sx, sy)
    assert all(H[i][j] == G and (i, j) not in water for i, j in tiles), ("building site not flat/dry", template)
    assert not (tiles & occupied), ("overlap", template)
    occupied.update(tiles)
    components = {
        "BlockObject": {"Coordinates": {"X": x, "Y": y, "Z": G}},
        "Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": g, "Amount": a} for g, a in cost]}},
    }
    components.update(extra or {})
    entities.append({"Id": str(uuid.uuid4()), "Template": template, "Components": components})


def workshop(workers, recipe=None, goods=()):
    """Components every workshop needs on load (as saved by the game), fresh: no progress, empty history."""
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


def refinery(x, y):
    building("Refinery.Folktails", x, y, 3, 2, [("Plank", 30), ("Gear", 10), ("MetalBlock", 10)],
             workshop(2, "Biofuel.Carrot", [("Carrot", 50), ("Water", 50)]))


occupied.update(footprint(101, 130, 3, 3))  # district centre (entrance at (102, 129))
refinery(108, 130)  # entrance (110, 129)
refinery(113, 130)  # entrance (115, 129)
labels.append("Working refineries (industry smog): (108, 130) and (113, 130), path along y = 129 from the DC")
for x in range(100, 119):
    assert H[x][129] == G and (x, 129) not in water and (x, 129) not in occupied
    entities.append({"Id": str(uuid.uuid4()), "Template": "Path",
                     "Components": {"BlockObject": {"Coordinates": {"X": x, "Y": 129, "Z": G}}}})
building("Smelter.Folktails", 60, 140, 2, 4, [("Plank", 50), ("Gear", 20), ("ScrapMetal", 30)], workshop(1))
building("ExplosivesFactory.Folktails", 63, 140, 2, 4, [("Plank", 30), ("Gear", 30), ("MetalBlock", 30)],
         workshop(1, "Explosives"))
labels.append("Idle smelter (60, 140) and explosives factory (63, 140): smog only with the debug setting")

# 9. Smog yard: a static badwater pool right upwind (west) of the district centre, with low walls on its
# west, north and south sides so the smog lingers. Idle beavers hang around the district centre and
# three start next to the pool, so they breathe smog and use up their Fresh air need (with the
# hardcore setting on they can also catch the contamination illness).
pond(92, 96, 133, 137, G - 3, 3.0, 1.0, "Smog yard pool (upwind of the district centre)")
rect(89, 89, 128, 140, G + 3)
rect(89, 97, 140, 140, G + 3)
rect(89, 97, 128, 128, G + 3)
labels.append("Smog yard walls: x 89-97, y 128-140, 3 high, open toward the district centre (east)")
SMOG_YARD_BEAVERS = [(93.5, 131.5), (95.5, 130.5), (97.5, 132.5)]

# 10. Weather stations (Beaver Breeze reads the local wind and smog; signal source preset per station).
# Signal: 0 = local wind, 1 = local smog ("weather" = the toggle off). Mode: 0 = above, 1 = below.
LOCAL_SIGNALS = {"weather": 1, "wind": 0, "smog": 1}


def weather_station(name, x, y, source, threshold):
    extra = {"BeaverBreeze.LocalAirStation": {
        "UseLocalAir": source != "weather", "Signal": LOCAL_SIGNALS[source], "Mode": 0,
        "WindThreshold": threshold if source == "wind" else 0.5,
        "SmogThreshold": threshold if source == "smog" else 0.2}}
    building("WeatherStation.Folktails", x, y, 3, 1, [("Gear", 10), ("TreatedPlank", 8)], extra)
    labels.append(f"Weather station {name}: ({x}, {y}), signal {source}"
                  + ("" if source == "weather" else f" above {round(threshold * 100)}%"))


weather_station("smog yard", 93, 139, "smog", 0.1)
weather_station("downwind of the refineries", 120, 131, "smog", 0.1)
weather_station("open (next to the reference turbine)", 125, 101, "wind", 0.5)
weather_station("lee of the tall wall", 154, 56, "wind", 0.5)
weather_station("smog river", 20, 225, "smog", 0.2)

# 11. Buildings yard (Beaver Breeze buildings, east of the open reference turbine; wind toward +x assumed):
# fans in the smog yard and over the badwater pool, and a chimney between the idle smelter and explosives
# factory. All placed finished.
def place(template, x, y, tiles, cost, z=G, orientation=None, ground=True):
    """tiles: the footprint (world x, y) taken on the ground (checked flat, dry and free)."""
    if ground:
        assert all(H[i][j] == G and (i, j) not in water for i, j in tiles), ("site not flat/dry", template, x, y)
        assert not (set(tiles) & occupied), ("overlap", template, x, y)
        occupied.update(tiles)
    block = {"Coordinates": {"X": x, "Y": y, "Z": z}}
    if orientation:
        block["Orientation"] = orientation
    entities.append({"Id": str(uuid.uuid4()), "Template": template, "Components": {
        "BlockObject": block,
        "Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": g, "Amount": a} for g, a in cost]}}}})


def fan_power(x, y, z=G):
    """A dev power generator (1x1x2, placed finished, connects on every side) on the fan's left side, +y when it
    blows +x: the fan takes power from its sides, so it runs and can be paused like a real one."""
    assert (x, y) not in water and (x, y) not in occupied and H[x][y] == z, ("generator site", x, y)
    occupied.add((x, y))
    entities.append({"Id": str(uuid.uuid4()), "Template": "DevPowerGenerator",
                     "Components": {"BlockObject": {"Coordinates": {"X": x, "Y": y, "Z": z}}}})


# Fan at the west end of the smog yard blowing +x (Cw270) across the pool and out of the open side.
place("BreezeFan.Folktails", 90, 135, [(90, 135)], [("Plank", 20), ("Gear", 6)], orientation="Cw270")
fan_power(90, 136)
labels.append("Fan (90, 135) in the smog yard blowing +x, dev power generator at (90, 136)")
# Fan west of the open badwater pool, blowing +x over it.
place("BreezeFan.Folktails", 97, 64, [(97, 64)], [("Plank", 20), ("Gear", 6)], orientation="Cw270")
fan_power(97, 65)
labels.append("Fan (97, 64) blowing +x over the open badwater pool, dev power generator at (97, 65)")
# Chimney between the idle smelter (x 60-61) and explosives factory (x 63-64), touching both.
place("BreezeChimney.Folktails", 62, 141, [(62, 141)], [("Plank", 12), ("MetalBlock", 6)])
labels.append("Tall chimney (62, 141) touching and venting the idle smelter and explosives factory")

# Iron Teeth wind tunnel (5x5x4, powered 400 hp): blows up out of its roof. Dev power generators on its left, right and
# back (the connections its blueprint has there; it also takes power from below), a weather station beside it to read
# the air. Only in the Iron Teeth lab (the Folktails have no tunnel).
if FACTION == "IronTeeth":
    TX, TY = 100, 95
    place("WindTunnel.IronTeeth", TX, TY, [(TX + i, TY + j) for i in range(5) for j in range(5)],
          [("Plank", 100), ("Gear", 50), ("MetalBlock", 50)])
    # The tunnel's piston part saves its height and the game's loader requires it (a save without it fails to load);
    # 0 is only the starting height, the part moves to its real one at once.
    entities[-1]["Components"]["MechanicalNodeTransformHeight"] = {"TransformHeight": 0.0}
    for gx, gy in ((TX - 1, TY + 2), (TX + 5, TY + 2), (TX + 2, TY + 5)):
        fan_power(gx, gy)
    weather_station("beside the wind tunnel", TX + 7, TY + 6, "wind", 0.5)
    labels.append(f"Wind tunnel ({TX}, {TY}), 5x5, blowing up; dev power generators on its left, right and back")

# 12. Windmill yard (south strip, y 6-24; wind toward +x): realistic windmill power reads every tile of the
# 3x3 rotor (large: its top two levels, small: its top level) and rotors slow the air behind them a little.
LARGE_COST = [("Paper", 30), ("Gear", 20), ("Plank", 40)]
SMALL_COST = [("Log", 20), ("Plank", 20)]


def windmill(template, x, y, cost):
    place(template, x, y, [(x + i, y + j) for i in range(3) for j in range(3)], cost)


def fan_on_pillar(x, y, height):
    """A fan on a terrain pillar `height` tall, blowing +x (top of the fan at ground + height + 1)."""
    assert H[x][y] == G and (x, y) not in water and (x, y) not in occupied, ("pillar site", x, y)
    H[x][y] = G + height
    occupied.add((x, y))
    place("BreezeFan.Folktails", x, y, [(x, y)], [("Plank", 20), ("Gear", 6)], z=G + height, orientation="Cw270",
          ground=False)
    # Its generator on a pillar of the same height beside it (+y).
    assert H[x][y + 1] == G and (x, y + 1) not in water and (x, y + 1) not in occupied, ("generator pillar", x, y)
    H[x][y + 1] = G + height
    fan_power(x, y + 1, G + height)


for k in range(4):  # touching row along the wind: drag losses
    windmill("LargeWindTurbine.Folktails", 60 + 3 * k, 6, LARGE_COST)
labels.append("Windmill row, touching: 4 large windmills, x 60-71, y 6-8 (each behind loses a little)")
for k in range(4):  # spaced row: 5-tile gaps
    windmill("LargeWindTurbine.Folktails", 60 + 8 * k, 12, LARGE_COST)
labels.append("Windmill row, 5-tile gaps: 4 large windmills, x 60-87, y 12-14")
for k in range(4):
    windmill("WindTurbine.Folktails", 60 + 3 * k, 18, SMALL_COST)
labels.append("Small windmill row, touching: x 60-71, y 18-20")
windmill("LargeWindTurbine.Folktails", 130, 12, LARGE_COST)
labels.append("Lone large windmill (reference for the rows and the fans): (130, 12)")
windmill("WindTurbine.Folktails", 130, 18, SMALL_COST)
labels.append("Lone small windmill (130, 18): on flat land it reads the weather's strength (full power at 100% wind)")
# Fans at rotor height: large rotor = levels G+3..G+4, so the 2-high fan stands on a 3-high pillar; small
# rotor = level G+3, fan on a 2-high pillar. Each is powered by a dev generator on a pillar beside it.
fan_on_pillar(99, 7, 3)
for k in range(3):
    windmill("LargeWindTurbine.Folktails", 100 + 3 * k, 6, LARGE_COST)
labels.append("Fan on a 3-high pillar (99, 7) blowing +x into 3 touching large windmills (x 100-108, y 6-8)")
fan_on_pillar(99, 19, 2)
for k in range(2):
    windmill("WindTurbine.Folktails", 100 + 3 * k, 18, SMALL_COST)
labels.append("Fan on a 2-high pillar (99, 19) blowing +x into 2 small windmills (x 100-105, y 18-20); "
              "in calm air they stay below their 3 m/s minimum")

# 13. Building shapes (east, x 190-192, y 80-133; wind toward +x): game buildings are shaped in the air by their
# 3D models (solid, porous or open per tile; goods storage counted half full; the battery's weight left out).
# Spaced 4-5 tiles apart so each wake shows on the overlay. Not connected to anything.
def stored(good, amount):
    return {"SingleGoodAllower": {"AllowedGood": good},
            "Inventory:Stockpile": {"Storage": {"Goods": [{"Good": good, "Amount": amount}]}},
            "StockpileVisualizers": {"CurrentGood": good}}


SHAPES = [  # template, size x, y, cost, extra components
    ("LargeWarehouse.Folktails", 3, 3, [("Log", 60), ("Plank", 80)], stored("Plank", 100)),
    ("LargePile.Folktails", 3, 3, [("Log", 6)], stored("Log", 60)),
    ("MediumWarehouse.Folktails", 3, 2, [("Log", 15)], stored("Plank", 50)),
    ("GravityBattery.Folktails", 2, 2, [("Plank", 40), ("Gear", 40), ("MetalBlock", 10)],
     {"LayeredVerticalBlockObstacle": {"OccupancyRange": 0.0}}),
    ("DoubleLodge.Folktails", 2, 2, [("Log", 20)], None),
    ("LargeTank.Folktails", 3, 3, [("Plank", 80), ("Gear", 60), ("MetalBlock", 30)], stored("Water", 300)),
    ("TriplePlatform.Folktails", 1, 1, [("Plank", 10)], None),
    ("SmallPile.Folktails", 1, 1, [("Log", 2)], stored("Log", 10)),
]
shape_y = 80
for template, sx, sy, cost, extra in SHAPES:
    building(template, 190, shape_y, sx, sy, cost, extra)
    labels.append(f"Shape row: {template.split('.')[0]} at (190, {shape_y})")
    shape_y += sy + 4

# 14. Working carousel (breeze while beavers ride it): east end of the district centre's path. Its doorstep is
# on its ring one level up (local (2, 0, 1)): a platform with a path on it, reached by stairs from the path
# along y = 129. Power (it takes 400 hp) from a dev power generator through a shaft into its left side (the
# ring's ground level is free).
CX, CY = 124, 131  # footprint x 124-128, y 131-135
building("Carousel.Folktails", CX, CY, 5, 5, [("Plank", 50), ("Gear", 50), ("MetalBlock", 40)])
place("Platform.Folktails", CX + 2, CY, [], [("Plank", 6)], ground=False)  # in the carousel's ring
entities.append({"Id": str(uuid.uuid4()), "Template": "Path",
                 "Components": {"BlockObject": {"Coordinates": {"X": CX + 2, "Y": CY, "Z": G + 1}}}})
place("Stairs.Folktails", CX + 2, CY - 1, [(CX + 2, CY - 1)], [("Log", 1), ("Plank", 4)], orientation="Cw180")
for x in range(119, CX + 3):  # extend the district centre's path to the foot of the stairs
    assert H[x][129] == G and (x, 129) not in water and (x, 129) not in occupied, ("carousel path", x)
    occupied.add((x, 129))
    entities.append({"Id": str(uuid.uuid4()), "Template": "Path",
                     "Components": {"BlockObject": {"Coordinates": {"X": x, "Y": 129, "Z": G}}}})
place("PowerShaft.Folktails", CX, CY + 2, [], [("Log", 1)], ground=False)  # in the ring, into its left side
assert H[CX - 1][CY + 2] == G and (CX - 1, CY + 2) not in occupied, "generator site"
occupied.add((CX - 1, CY + 2))
entities.append({"Id": str(uuid.uuid4()), "Template": "DevPowerGenerator",  # placed finished, no cost
                 "Components": {"BlockObject": {"Coordinates": {"X": CX - 1, "Y": CY + 2, "Z": G}}}})
labels.append(f"Working carousel ({CX}, {CY}), 5x5: stairs at ({CX + 2}, {CY - 1}) from the path along y = 129, "
              f"dev power generator ({CX - 1}, {CY + 2}) + shaft into its left side")

# 15. Covered smelter: inside a short terrain tunnel (walls along both long sides, a slab over the roof), so
# the cell above its roof is solid and its smog leaves by its door (the doorstep at its front, y = 141). Idle:
# emits only with "Debug: idle industry emits smog".
SX, SY = 70, 142  # footprint x 70-71, y 142-145; entrance in front of (71, 142)
building("Smelter.Folktails", SX, SY, 2, 4, [("Plank", 50), ("Gear", 20), ("ScrapMetal", 30)], workshop(1))
for y in range(SY, SY + 4):
    for x in (SX - 1, SX + 2):  # side walls, up to and including the slab's level
        assert H[x][y] == G and (x, y) not in occupied and (x, y) not in water, ("tunnel wall", x, y)
        H[x][y] = G + 4
        occupied.add((x, y))
    for x in range(SX - 1, SX + 3):  # slab: one level above the smelter's top (G + 2)
        roofs.add((x, y, G + 3))
labels.append(f"Covered smelter ({SX}, {SY}) in a terrain tunnel (walls x {SX - 1} and {SX + 2}, slab at level "
              f"{G + 3}): its smog leaves by its door at ({SX + 1}, {SY - 1}) (needs 'Debug: idle industry emits smog')")

# 16. Smog into water: a static badwater pool (1.0) and, 6 tiles east, a clean pool, both inside one ring of
# low walls. The badwater's smog stays in the still air inside and slowly contaminates the clean water (setting
# "Contaminates water": mostly in still air, at most a third of the smog above it).
for x in range(156, 183):
    for y in range(100, 116):
        assert H[x][y] == G and (x, y) not in water and (x, y) not in occupied, ("smog-into-water site", x, y)
for x in range(157, 181):
    for y in range(102, 114):
        if x in (157, 180) or y in (102, 113):
            H[x][y] = G + 3
labels.append("Smog-into-water enclosure: x 157-180, y 102-113, 3 high, around both pools")
pond(160, 165, 105, 110, G - 3, 3.0, 1.0, "Badwater pool (inside the smog-into-water enclosure)")
pond(172, 177, 105, 110, G - 3, 3.0, 0.0, "Clean pool 6 tiles east of it (same enclosure)")

# 17. Wall leak (south of the hill's west side, x 70-81, y 165-170): a badwater pool in a sealed room (1-thick walls,
# slab on top) and two fans outside its east wall blowing away from it. The smog must stay in the room: the air
# right outside looks back further than the wall is thick when it drifts over one cell per smog step (the fans at
# "Drift speed" 400% on the graphics card, or at default settings on the processor).
for x in range(69, 84):
    for y in range(163, 173):
        assert H[x][y] == G and (x, y) not in water and (x, y) not in occupied, ("wall leak site", x, y)
for x in range(70, 76):
    for y in range(165, 171):
        if x in (70, 75) or y in (165, 170):
            H[x][y] = G + 4
            occupied.add((x, y))
        else:
            roofs.add((x, y, G + 3))
pond(71, 74, 166, 169, G - 3, 3.0, 1.0, "Sealed room's badwater pool (wall leak test, walls x 70-75, y 165-170)")
for y in (167, 168):
    place("BreezeFan.Folktails", 76, y, [(76, y)], [("Plank", 20), ("Gear", 6)], orientation="Cw270")
fan_power(76, 166)
fan_power(76, 169)
labels.append("Two fans (76, 167-168) on the sealed room's east wall blowing +x, away from it")
weather_station("outside the sealed room (should stay clean)", 78, 167, "smog", 0.1)

for x, y, z, strength in sources:
    assert all(H[x + i][y + j] == z for i in range(3) for j in range(3)), ("source not on channel floor", x, y)
    entities.append({
        "Id": str(uuid.uuid4()), "Template": "BadwaterSource",
        "Components": {
            "WaterSource": {"SpecifiedStrength": strength, "CurrentStrength": strength},
            "BlockObject": {"Coordinates": {"X": x, "Y": y, "Z": z}},
            # Disabled countdown = always on (as in the game's maps).
            "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                       "DaysUntilActivation": 10.0, "DaysPassed": 0.0},
        },
    })
for x, y in barriers:
    assert H[x][y] == G and (x, y) not in water, ("barrier not on flat dry ground", x, y)
    entities.append({
        "Id": str(uuid.uuid4()), "Template": "ContaminationBarrier.Folktails",
        "Components": {
            "BlockObject": {"Coordinates": {"X": x, "Y": y, "Z": G}},
            "Inventory:ConstructionSite": {"Storage": {"Goods": [
                {"Good": "MetalBlock", "Amount": 1}, {"Good": "Plank", "Amount": 5}]}},
        },
    })

# Iron Teeth: the same buildings under their own templates; those it lacks are dropped (windmills, refinery,
# carousel and what it needs, lodge, barrier), piles become industrial piles.
IRON_TEETH_ONLY_FOLKTAILS = ("WindTurbine", "LargeWindTurbine", "Refinery", "Carousel", "DoubleLodge",
                             "ContaminationBarrier", "Platform")
IRON_TEETH_RENAMES = {"LargePile": "LargeIndustrialPile", "SmallPile": "SmallIndustrialPile"}
OTHER_FACTION_GOODS = {"IronTeeth": {"Antidote", "Biofuel", "Book", "Bread", "Carrot", "Catalyst", "CattailCracker",
                                     "CattailFlour", "CattailRoot", "Chestnut", "Dandelion", "GrilledChestnut",
                                     "GrilledPotato", "GrilledSpadderdock", "MaplePastry", "MapleSyrup", "Paper",
                                     "Potato", "PunchCard", "Spadderdock", "SunflowerSeeds", "Wheat",
                                     "WheatFlour"}}
if FACTION == "IronTeeth":
    kept, dropped = [], {}
    for e in entities:
        name, _, fac = e["Template"].partition(".")
        if fac == "Folktails":
            if name in IRON_TEETH_ONLY_FOLKTAILS:
                dropped[name] = dropped.get(name, 0) + 1
                continue
            e["Template"] = IRON_TEETH_RENAMES.get(name, name) + ".IronTeeth"
        kept.append(e)
    entities[:] = kept
    for name, n in sorted(dropped.items()):
        print(f"  left out for Iron Teeth: {n} x {name}")

# Keep the settlement (district centre + beavers), lifted to the new ground height.
for e in world["Entities"]:
    t = e["Template"]
    c = e["Components"]
    if t.startswith("DistrictCenter."):
        bx, by = c["BlockObject"]["Coordinates"]["X"], c["BlockObject"]["Coordinates"]["Y"]
        assert all(H[bx + i][by + j] == G for i in range(-2, 5) for j in range(-2, 5)), "DC area not flat"
        c["BlockObject"]["Coordinates"]["Z"] = G
        if not t.endswith("." + FACTION):
            # Same building; keep only the goods both factions share (the game adds the missing records on load).
            e["Template"] = "DistrictCenter." + FACTION
            keep = lambda good: good not in OTHER_FACTION_GOODS[FACTION]
            dist = c.get("DistrictDistributionSetting", {})
            dist["GoodDistributionSettings"] = [g for g in dist.get("GoodDistributionSettings", []) if keep(g["GoodId"])]
            reg = c.get("DistrictGoodSamplingRegistry", {}).get("GoodSamplingRegistry", {})
            reg["GoodSampleHistory"] = [g for g in reg.get("GoodSampleHistory", []) if keep(g["Good"])]
            for registry in c.get("DistrictGoodsBalance", {}).values():
                registry["Goods"] = [g for g in registry.get("Goods", []) if keep(g if isinstance(g, str) else
                                                                                  g.get("Good", g.get("Id")))]
            inv = c.get("Inventory:SimpleOutputInventory", {}).get("Storage", {})
            inv["Goods"] = [g for g in inv.get("Goods", []) if keep(g["Good"])]
        entities.append(e)
    elif t in ("BeaverAdult", "BeaverChild"):
        c["Character"]["Position"]["Y"] = float(G)
        if t == "BeaverAdult" and SMOG_YARD_BEAVERS:
            px, py = SMOG_YARD_BEAVERS.pop(0)
            c["Character"]["Position"]["X"], c["Character"]["Position"]["Z"] = px, py
        entities.append(e)
world["Entities"] = entities

# Terrain.
assert max(max(col) for col in H) < Z
voxels = ["0"] * (N * Z)
for x in range(X):
    for y in range(Y):
        for k in range(H[x][y]):
            voxels[k * N + y * X + x] = "1"
for x, y, k in roofs:
    assert k < Z
    voxels[k * N + y * X + x] = "1"
s["TerrainMap"]["Voxels"]["Array"] = " ".join(voxels)

# Water: one column per tile (no overhangs); keep the saved level count, other levels empty.
levels = s["WaterMapNew"]["Levels"]
cols = ["0"] * (N * levels)
for (x, y), (depth, contamination) in water.items():
    floor = H[x][y]
    cols[y * X + x] = f"{depth}:{contamination}:0:{floor}:{depth}"
s["WaterMapNew"]["WaterColumns"]["Array"] = " ".join(cols)
s["WaterMapNew"]["ColumnOutflows"]["Array"] = " ".join(["0"] * (N * levels))
ev = s["WaterEvaporationMap"]
ev["EvaporationModifiers"]["Array"] = " ".join(["1"] * (N * ev["Levels"]))
sm = s["SoilMoistureSimulator"]
sm["MoistureLevels"]["Array"] = " ".join(["0"] * (N * sm["Size"]))
sc = s["SoilContaminationSimulator"]
for key in ("ContaminationCandidates", "ContaminationLevels"):
    sc[key]["Array"] = " ".join(["0"] * (N * sc["Size"]))
for key in ("PlantingService", "TreeCuttingArea"):
    pass  # already empty in a fresh save
s.pop("ExplosionService", None)

s["CameraService"]["CameraState"]["Target"] = {"X": 76.0, "Y": float(G), "Z": 167.0}
s["CameraService"]["CameraState"]["ZoomLevel"] = 8.0

if FACTION != "Folktails":
    s["FactionService"]["Id"] = FACTION
    s["BuildEveryStructureAchievement"] = {"BuiltStructures": [f"DistrictCenter.{FACTION}"]}
    s["BuildingUnlockingService"] = {"UnlockedBuildings": []}

files["world.json"] = json.dumps(world, separators=(",", ":")).encode()
meta = json.loads(files["save_metadata.json"])
meta["Timestamp"] = datetime.now().strftime("%m/%d/%Y %H:%M:%S")
files["save_metadata.json"] = json.dumps(meta, separators=(",", ":")).encode()
with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED) as z:
    for name, data in files.items():
        z.writestr(name, data)

print(f"Map {X}x{Y}x{Z}, ground {G}; {len(entities)} entities ({len(turbines)} turbines, "
      f"{len(sources)} badwater sources, {len(barriers)} barriers); {len(water)} water tiles")
for line in labels:
    print("  " + line)
for name, x, y in turbines:
    print(f"  turbine {name}: ({x}, {y})")
