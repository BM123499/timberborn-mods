"""Builds the "CurrentsLab" test save for Beaver Currents from an existing Timberborn save.

Usage: python make_currents_lab.py <base.timber> <out.timber> [Folktails|IronTeeth]
(e.g. base = Saves/BreezeLab/BreezeLab.timber, out = Saves/CurrentsLab/CurrentsLab.timber; the faction defaults to
Folktails. IronTeeth switches the save's faction and district centre and tests the Iron Teeth wheels instead.)

Flat 256x256 map (ground top z = G). Water lanes run west -> east from water sources at x = 150 and drain off the
east edge (the game removes water there), so they settle into steady currents:
  - four 2-wide test channels, 3 deep (floor G - 3), side by side (north part of the map, y 150-180):
    reference (no wheel), one wheel, four wheels in a row, and a wheel with a bypass around it;
  - an overlay showcase (south, y 60-125): a river with a 2 m waterfall, a lake with an inlet and an outlet,
    and a still pond.
  - water structures (north, y 196-247): dams, a staircase of floodgates at fractional heights, a weir (levee),
    a cascade of waterfalls off a plateau, a narrows, two bends, a wheel 6 tiles below a waterfall and one at its foot.
  - waterfall momentum (south, y 2-54): two pools fed by the same inlet, one over a 2 m step, one on the pool's floor.
  - wall friction (y 128-143): the same flow per metre in 1, 3 and 8 wide channels.
  - water under pressure (y 79-81): a U, two open shafts joined by a full 30-tile tunnel under solid ground.
Stream gauges sit before and after the wheels. Water wheels: WaterWheel.Folktails (3 x 2 x 3, water tiles = its
middle column, water expected along x), placed finished on the channel floor. Keeps the district centre and
beavers of the base save; everything else is rebuilt. The save requires only Harmony, Mod Settings and Beaver Currents.

Iron Teeth (from the game's resources.assets; water along +x, no rotation):
  - LargeWaterWheel.IronTeeth 5 x 3 x 5, BaseZ 2 (its grid starts 2 below the level saved: it stands on the bank
    and hangs 2 down into the channel): water tiles local (2,1),(2,2); row y = 0 is the axle side and needs ground
    up to 2 above the grid's bottom under local (2,0,2): the channel's bank. Its test channels are 2 deep so the
    bank fits. Floods when the water is over 3 m above the channel floor (WaterCoordinates z = 1, + BaseZ).
  - CompactWaterWheel.IronTeeth 3 x 1 x 3: water tile local (1,0); 1 wide. Floods over 2 m above its base.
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
FACTION = sys.argv[3] if len(sys.argv) > 3 else "Folktails"
assert FACTION in ("Folktails", "IronTeeth"), FACTION
with zipfile.ZipFile(base_path) as z:
    world = json.loads(z.read("world.json"))
    files = {n: z.read(n) for n in z.namelist()}
s = world["Singletons"]
X, Y = s["MapSize"]["Size"]["X"], s["MapSize"]["Size"]["Y"]
N = X * Y
Z = len(s["TerrainMap"]["Voxels"]["Array"].split(" ")) // N
H = [[G] * Y for _ in range(X)]   # H[x][y] = terrain top
water = {}                         # (x, y) -> depth
roofs = {}                         # (x, y) -> (from, to): solid voxels from <= z < to above a tunnel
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


def place(template, x, y, size_x, size_y, cost, name, bank_row=False, base_z=0):
    """A wheel at corner (x, y), no rotation (water along +x). With bank_row, the row y is the axle side and must be
    ground exactly 2 above the channel floor (the large Iron Teeth wheel); the other rows sit in the water.
    base_z = the blueprint's BlockObjectSpec.BaseZ: the save stores the bottom of the block grid + BaseZ."""
    rows = range(1, size_y) if bank_row else range(size_y)
    tiles = {(x + i, y + j) for i in range(size_x) for j in rows}
    floors = {H[i][j] for i, j in tiles}
    assert len(floors) == 1 and all(t in water for t in tiles) and not (tiles & occupied), ("wheel site", name)
    base = floors.pop()
    if bank_row:
        bank = {(x + i, y) for i in range(size_x)}
        assert all(H[i][j] == base + 2 and (i, j) not in water for i, j in bank), ("wheel bank", name)
        tiles |= bank
    occupied.update(tiles)
    entity(template, x, y, base + base_z,
           {"Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": g, "Amount": n} for g, n in cost]}}})
    labels.append(f"  {template} {name}: x {x}-{x + size_x - 1}, y {y}-{y + size_y - 1}")


def wheel(x, y, name):
    """WaterWheel.Folktails at corner (x, y): x..x+2 along the channel, y..y+1 across it (no rotation:
    the water runs along +x through its middle column x+1)."""
    place("WaterWheel.Folktails", x, y, 3, 2, [("Log", 50)], name)


def large_wheel(x, y_water, name):
    """LargeWaterWheel.IronTeeth over a 2-wide channel at y_water..y_water+1; its axle side is the bank row
    y_water - 1. Water tiles: column x + 2."""
    place("LargeWaterWheel.IronTeeth", x, y_water - 1, 5, 3, [("Log", 70), ("Plank", 80)], name, bank_row=True,
          base_z=2)


def compact_wheel(x, y, name):
    """CompactWaterWheel.IronTeeth at corner (x, y): x..x+2 along the channel, 1 wide. Water tile: x + 1."""
    place("CompactWaterWheel.IronTeeth", x, y, 3, 1, [("Log", 25)], name)


def gauge(x, y, name):
    assert (x, y) in water and (x, y) not in occupied, ("gauge site", x, y)
    occupied.add((x, y))
    entity(f"StreamGauge.{FACTION}", x, y, H[x][y],
           {"StreamGauge": {"HighestWaterLevel": 0.0},
            "Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": "Log", "Amount": 2},
                                                                 {"Good": "Plank", "Amount": 4}]}}},
           orientation="Cw90")
    labels.append(f"  stream gauge {name}: ({x}, {y})")


def lane(y, name, strength, width=2, floor=FLOOR):
    """A channel (2 wide, 3 deep by default) from X0 to the east edge, fed by a water source on each tile across."""
    channel(X0, X - 1, y, y + width - 1, floor)
    for j in range(width):
        source(X0, y + j, strength)
    ys = f"y {y}" if width == 1 else f"y {y}-{y + width - 1}"
    labels.append(f"{name}: channel {ys}, {G - floor} deep, x {X0}-{X - 1}, sources {width} x {strength}")


# ---- Test channels (wheel mechanics) -------------------------------------------------------------------------
LANE_STRENGTH = 1.0


def folktails_lanes():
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


def iron_teeth_lanes():
    floor = G - 2  # 2 deep: the large wheel's axle needs the bank 2 above its base
    lane(150, "A. Reference (no wheel)", LANE_STRENGTH, floor=floor)
    gauge(185, 150, "A before (x 185)")
    gauge(215, 150, "A after (x 215)")

    lane(158, "B. One large wheel", LANE_STRENGTH, floor=floor)
    gauge(185, 158, "B before")
    large_wheel(199, 158, "B")
    gauge(215, 158, "B after")

    lane(166, "C. Four large wheels in a row (5 tiles apart)", LANE_STRENGTH, floor=floor)
    gauge(172, 166, "C before the first")
    for k in range(4):
        large_wheel(180 + 10 * k, 166, f"C{k + 1}")
    gauge(222, 166, "C after the last")

    lane(174, "D. One compact wheel (1-wide channel)", LANE_STRENGTH, width=1, floor=floor)
    gauge(185, 174, "D before")
    compact_wheel(199, 174, "D")
    gauge(215, 174, "D after")

    lane(178, "E. Four compact wheels in a row (1-wide channel, 5 tiles apart)", LANE_STRENGTH, width=1, floor=floor)
    gauge(172, 178, "E before the first")
    for k in range(4):
        compact_wheel(180 + 8 * k, 178, f"E{k + 1}")
    gauge(222, 178, "E after the last")

    lane(182, "F. Compact wheel in a 2-wide channel (half the river passes beside it)", LANE_STRENGTH, floor=floor)
    gauge(185, 182, "F before")
    compact_wheel(199, 182, "F")
    gauge(200, 183, "F beside the wheel")
    gauge(215, 182, "F after")


if FACTION == "IronTeeth":
    iron_teeth_lanes()
else:
    folktails_lanes()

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

# ---- Water structures (north, y 196-247): dams, floodgates, a weir, waterfalls, a narrows, a bend ---------------
# Same blueprints for both factions (Template.<faction>): Dam 1x1x1 (water obstacle 0.65 m: the game's partial
# obstacle, water spills over its top), Levee 1x1x1 (1 m, solid), Floodgate / DoubleFloodgate / TripleFloodgate
# 1x1 (3 / 4 / 5 blocks tall, gate up to 1 / 2 / 3 m; saved "Floodgate": Height, AutomationHeight = max).
# Structures stand on the channel floor; their tiles start dry (the game fills them; a solid obstacle moves the
# water column's floor up).
FLOODGATES = {1: "Floodgate", 2: "DoubleFloodgate", 3: "TripleFloodgate"}


def structure(kind, x, y, cost, components=None, name=""):
    assert (x, y) in water and (x, y) not in occupied, ("structure site", kind, x, y)
    occupied.add((x, y))
    water.pop((x, y))
    c = {"Inventory:ConstructionSite": {"Storage": {"Goods": [{"Good": g, "Amount": n} for g, n in cost]}}}
    c.update(components or {})
    entity(f"{kind}.{FACTION}", x, y, H[x][y], c)
    labels.append(f"  {kind}.{FACTION} {name}: ({x}, {y})")


def dam_across(x, ys, name):
    for y in ys:
        structure("Dam", x, y, [("Log", 20)], name=name)


def levee_across(x, ys, name):
    for y in ys:
        structure("Levee", x, y, [("Log", 12)], name=name)


def floodgate_across(x, ys, max_height, height, name):
    kind = FLOODGATES[max_height]
    for y in ys:
        structure(kind, x, y, [("Log", 10 * max_height), ("Plank", 5 * max_height)],
                  {"Floodgate": {"Height": height, "AutomationHeight": float(max_height), "IsSynchronized": True}},
                  name=f"{name}, gate at {height} m")


def faction_wheel(x, y, name):
    """The faction's 3-high wheel: Folktails' 3 x 2 wheel, or Iron Teeth's compact 3 x 1 (in a 2-wide channel half
    the water passes beside it)."""
    (wheel if FACTION == "Folktails" else compact_wheel)(x, y, name)


def sources(x, ys, strength):
    for y in ys:
        source(x, y, strength)


# I. Two dams across the channel: the water backs up to 0.65 m over the dams' base and spills over them.
lane(196, "I. Dams across the channel at x 190 (0.65 m)", LANE_STRENGTH)
gauge(185, 196, "I before the dams")
dam_across(190, (196, 197), "I")
gauge(200, 196, "I after the dams")

# J. A staircase of floodgates at fractional heights (the overlay's gate-top rule), highest upstream.
lane(202, "J. Floodgates: triple at 2.3 m (x 175), double at 1.4 m (x 195), single at 0.6 m (x 215)",
     LANE_STRENGTH)
gauge(170, 202, "J before the triple gate")
floodgate_across(175, (202, 203), 3, 2.3, "J1")
gauge(185, 202, "J between triple and double")
floodgate_across(195, (202, 203), 2, 1.4, "J2")
gauge(205, 202, "J between double and single")
floodgate_across(215, (202, 203), 1, 0.6, "J3")
gauge(225, 202, "J after the single gate")

# K. A weir: a levee (1 m, solid) across the channel; the water climbs over it and falls 1 m on the far side.
lane(208, "K. Weir: levees across the channel at x 190 (1 m)", LANE_STRENGTH)
gauge(185, 208, "K before the weir")
levee_across(190, (208, 209), "K")
gauge(195, 208, "K below the weir")

# L. Cascade: a channel cut 1 deep into a 2 m plateau (x 150-169), then falls of 2 m, 1 m and 1 m.
rect(X0 - 2, 169, 212, 218, G + 2)  # 2 tiles past the sources: a wall closing the channel's west end
channel(X0, 169, 214, 216, G + 1, 0.3)
channel(170, 184, 214, 216, G - 1, 0.3)
channel(185, 199, 214, 216, G - 2, 0.3)
channel(200, X - 1, 214, 216, G - 3, 0.3)
sources(X0, (214, 215, 216), 0.6)
gauge(165, 215, "L on the plateau")
gauge(178, 215, "L below the 2 m fall")
gauge(192, 215, "L below the first 1 m fall")
gauge(207, 215, "L below the second 1 m fall")
labels.append("L. Cascade: y 214-216, on a 2 m plateau to x 169, falls at x 170 (2 m), 185 (1 m), 200 (1 m)")

# M. Narrows: 4 wide, 1 wide for 15 tiles (x 190-204, y 223), 4 wide again.
channel(X0, 189, 221, 224, FLOOR, 0.4)
channel(190, 204, 223, 223, FLOOR, 0.4)
channel(205, X - 1, 221, 224, FLOOR, 0.4)
sources(X0, (221, 222, 223, 224), 0.5)
gauge(185, 223, "M before the narrows")
gauge(197, 223, "M in the narrows")
gauge(210, 223, "M after the narrows")
labels.append("M. Narrows: y 221-224 (4 wide), 1 wide at y 223 for x 190-204, sources 4 x 0.5")

# N. Bend: east along y 230-231 to x 189, north to y 241, east again along y 240-241.
channel(X0, 189, 230, 231, FLOOR, 0.4)
channel(188, 189, 230, 241, FLOOR, 0.4)
channel(188, X - 1, 240, 241, FLOOR, 0.4)
sources(X0, (230, 231), LANE_STRENGTH)
gauge(180, 230, "N before the first bend")
gauge(188, 236, "N between the bends")
gauge(200, 240, "N after the second bend")
labels.append("N. Two bends: y 230-231 east to x 189, north to y 241, east along y 240-241")

# O. A wheel below a waterfall: 2 m fall at x 190, the faction's 3-high wheel at x 196.
channel(X0, 189, 246, 247, G - 1, 0.3)
channel(190, X - 1, 246, 247, FLOOR, 0.4)
sources(X0, (246, 247), LANE_STRENGTH)
gauge(185, 246, "O above the fall")
faction_wheel(196, 246, "O")
gauge(210, 246, "O after the wheel")
labels.append("O. Wheel below a 2 m waterfall: y 246-247, fall at x 190")

# P. A wheel right at the foot of a fall: 2 m fall at x 190, the wheel's water tiles 1 tile past it (where the fall's
# momentum makes the water run fast; compare with O, 6 tiles down).
channel(X0, 189, 250, 251, G - 1, 0.3)
channel(190, X - 1, 250, 251, FLOOR, 0.4)
sources(X0, (250, 251), LANE_STRENGTH)
gauge(185, 250, "P above the fall")
faction_wheel(190, 250, "P")
gauge(210, 250, "P after the wheel")
labels.append("P. Wheel at the foot of a 2 m waterfall: y 250-251, fall at x 190, wheel x 190-192")

# ---- Waterfall momentum and wall friction (south, y 2-54 and y 128-146) ---------------------------------------------
def pool_with_inlet(y0, inlet_floor, name):
    """A 3-wide inlet from X0 into a pool x 180-214 (25 across, 3 deep) whose outlet (2 deep) drains to the east
    edge: the pool settles about 1 m deep. Gauges along the inlet's axis and off it."""
    yc = y0 + 12
    channel(X0, 179, yc - 1, yc + 1, inlet_floor, 0.3)
    channel(180, 214, y0, y0 + 24, G - 3, 1.0)
    channel(215, X - 1, yc - 1, yc + 1, G - 2, 0.3)
    sources(X0, (yc - 1, yc, yc + 1), LANE_STRENGTH)
    for x in (183, 190, 200, 210):
        gauge(x, yc, f"{name} on the jet's axis, x {x}")
    gauge(190, yc - 8, f"{name} off the axis (x 190, 8 tiles aside)")
    labels.append(f"{name}: inlet y {yc - 1}-{yc + 1} on floor {inlet_floor}, pool x 180-214, y {y0}-{y0 + 24}")


# Q. Over a 2 m fall: the inlet runs on the ground 1 deep and falls into the pool (its jet should reach about twice
# as far as before waterfall momentum). R. The same pool fed on its own floor, no fall.
pool_with_inlet(2, G - 1, "Q. Inlet falling 2 m into a pool")
pool_with_inlet(30, G - 3, "R. Same pool, inlet without a fall")

# S. Wall friction: the same flow per metre of width (one source of 1.0 per tile) in 1, 3 and 8 wide channels, 3 deep.
# Wall roughness 0: all three run alike. At 25: the 1-wide one is deeper and slower, the 8-wide one's middle barely
# changes.
for y, width in ((128, 1), (131, 3), (136, 8)):
    lane(y, f"S. Wall friction, {width} wide", LANE_STRENGTH, width=width)
    gauge(200, y + width // 2, f"S {width} wide, middle (x 200)")
    if width > 1:
        gauge(200, y, f"S {width} wide, at the bank (x 200)")

# T. Water under pressure: a U. A source fills shaft A, the water goes through a 1 x 1 tunnel into shaft B and leaves
# over an outlet raised 1 m (to the tunnel's ceiling, so the tunnel stays full). A stands above B by what it takes to
# push the water through. Expected A - B at 1 m3/s: about 0.36 m with roughness 0 (the game's own: under pressure it
# pushes with 1/8 of the level difference), about 0.48 m at roughness 25 (friction adds ~0.12 m). Without the pressure
# scaling of our friction: about 1.3 m with the ceiling's drag, 1.0 m in 1.3.0 (which has none).
T_TUNNEL = 30
tx0 = X0 + 4                  # first tunnel tile
tx1 = tx0 + T_TUNNEL          # first tile of shaft B
assert all(H[x][y] == G and (x, y) not in water for x in range(X0 - 1, X) for y in range(77, 84)), "T area taken"
channel(X0, tx0 - 1, 79, 81, FLOOR, 1.5)
channel(tx0, tx1 - 1, 80, 80, FLOOR, 1.0)
for x in range(tx0, tx1):
    roofs[(x, 80)] = (FLOOR + 1, G)
channel(tx1, tx1 + 2, 79, 81, FLOOR, 1.4)
channel(tx1 + 3, X - 1, 79, 81, FLOOR + 1, 0.4)
source(X0, 80, LANE_STRENGTH)
gauge(X0 + 2, 80, "T shaft A (before the tunnel)")
gauge(tx1 + 1, 80, "T shaft B (after the tunnel)")
labels.append(f"T. U with a full tunnel: shafts x {X0}-{tx0 - 1} and {tx1}-{tx1 + 2} (y 79-81), "
              f"tunnel x {tx0}-{tx1 - 1} at y 80, source 1 x {LANE_STRENGTH}")

# Goods only the other faction has (the game's GoodCollectionSpec "Folktails" / "IronTeeth", minus the shared ones).
OTHER_FACTION_GOODS = {
    "IronTeeth": {"Antidote", "Biofuel", "Book", "Bread", "Carrot", "Catalyst", "CattailCracker", "CattailFlour",
                  "CattailRoot", "Chestnut", "Dandelion", "GrilledChestnut", "GrilledPotato", "GrilledSpadderdock",
                  "MaplePastry", "MapleSyrup", "Paper", "Potato", "PunchCard", "Spadderdock", "SunflowerSeeds",
                  "Wheat", "WheatFlour"},
    "Folktails": {"Algae", "AlgaeRation", "CanolaOil", "CanolaSeeds", "Cassava", "Coffee", "CoffeeBean", "Corn",
                  "CornRation", "Eggplant", "EggplantRation", "FermentedCassava", "FermentedMushroom",
                  "FermentedSoybean", "Grease", "Kohlrabi", "MangroveFruit", "MetalPart", "Mushroom", "Soybean"},
}

# ---- Keep the settlement (district centre + beavers), at the ground height -------------------------------------
for e in world["Entities"]:
    t, c = e["Template"], e["Components"]
    if t.startswith("DistrictCenter."):
        bx, by = c["BlockObject"]["Coordinates"]["X"], c["BlockObject"]["Coordinates"]["Y"]
        assert all(H[bx + i][by + j] == G for i in range(-2, 5) for j in range(-2, 5)), "DC area not flat"
        c["BlockObject"]["Coordinates"]["Z"] = G
        if not t.endswith("." + FACTION):
            # Same 3 x 3 x 5 building. The game requires its components, so keep them with only the goods both
            # factions share (the game adds default records for the missing ones when it loads).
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
        entities.append(e)
world["Entities"] = entities

# ---- Terrain and water -------------------------------------------------------------------------------------------
assert max(max(col) for col in H) < Z
voxels = ["0"] * (N * Z)
for x in range(X):
    for y in range(Y):
        for k in range(H[x][y]):
            voxels[k * N + y * X + x] = "1"
for (x, y), (z0, z1) in roofs.items():
    for k in range(z0, z1):
        voxels[k * N + y * X + x] = "1"
s["TerrainMap"]["Voxels"]["Array"] = " ".join(voxels)

levels = s["WaterMapNew"]["Levels"]
assert levels >= 2 or not roofs, "a tunnel needs two water levels in the base save"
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
s["FactionService"]["Id"] = FACTION
s["BuildEveryStructureAchievement"] = {"BuiltStructures": [f"DistrictCenter.{FACTION}"]}
s["BuildingUnlockingService"] = {"UnlockedBuildings": sorted({e["Template"] for e in entities
                                                             if any(k in e["Template"] for k in ("Wheel", "Gauge", "Dam", "Floodgate", "Levee"))})}
s["CameraService"]["CameraState"]["Target"] = {"X": 200.0, "Y": float(G), "Z": 168.0}
s["CameraService"]["CameraState"]["ZoomLevel"] = 8.0

files["world.json"] = json.dumps(world, separators=(",", ":")).encode()
meta = json.loads(files["save_metadata.json"])
meta["Timestamp"] = datetime.now().strftime("%m/%d/%Y %H:%M:%S")
# Only what the lab needs: not Beaver Breeze (the base save's mod), so it loads without it.
mods = [m for m in meta.get("Mods", []) if m.get("Id") not in ("BeaverCurrents", "BeaverBreeze")]
mods.append({"Id": "BeaverCurrents", "Name": "Beaver Currents", "Version": "0.1.0.0"})
meta["Mods"] = mods
files["save_metadata.json"] = json.dumps(meta, separators=(",", ":")).encode()
with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED) as z:
    for name, data in files.items():
        z.writestr(name, data)

print(f"Map {X}x{Y}x{Z}, ground {G}; {len(entities)} entities; {len(water)} water tiles")
for line in labels:
    print(line)
