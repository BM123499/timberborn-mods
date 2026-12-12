"""Builds the "LogicLab" test save for Beaver Logic from an existing Timberborn save.

Usage: python make_logic_lab.py <base.timber> <out.timber> [Folktails|IronTeeth] [--stress N]
       [--stress-only | --aa | --no-rules]
(--stress-only: Beaver Logic rules on the stress grid alone; --aa: Advanced Automation scripts doing the same work
on the stress grid and no Beaver Logic rules; --no-rules: the same buildings with no rules at all, the control run.
Compare the two mods' cost as each run's frame and tick time minus the control's.)
(base = Saves/BreezeLab/BreezeLab.timber: flat 256x256 Folktails map with a district centre at (101, 130) and
beavers; out = Saves/LogicLab/LogicLab.timber, or Saves/LogicLab_IronTeeth/LogicLab_IronTeeth.timber.)

IronTeeth switches the save's faction and district centre and lays out the Iron Teeth buildings instead (see
iron_teeth() below: breeding pods, detonator, water sensors, the newer comparisons and group kinds).

Both factions get a stress grid north-west of the district centre (--stress N buildings, default 600, 0 = none):
warehouses on roads and lanterns, each with several rules (district stock, all districts, seasons, hours, own and
shared variables), to measure the mod's cost with Timber Profiler.

Folktails: everything except the completion-notice site is placed finished, on flat ground (top z = G):
  - Main road y 129 (x 60-150) past the district centre's entrance (102, 129). North of it, entrances on the road:
    two grills (3 recipes each: recipe states, inputs), an explosives factory (the old crash case), warehouses of
    logs, potatoes, chestnuts, spadderdock, planks and grilled potatoes (district stock conditions).
    A lever wired to grill 2 (the wired-signal condition + combining with the game's automation).
  - Side road y 119 (x 104-135), joined to the main road at x 104: a lumberjack flag by a pine wood (half marked
    for cutting), a gate on the road (states Open / Closed; closing it cuts the gatherer off), a gatherer flag by
    blueberry bushes.
  - Water channel y 100-101, 3 deep, sources at x 100 draining off the east edge, with a floodgate, a double and a
    triple floodgate across it (height states, water conditions); two side channels north off it at x 150 and 152
    with a throttling valve and a fill valve; a water wheel in the canal and a water pump on its north bank
    (water read at the wheel and at the pump's intake).
  - A forester (planting priority), a clutch (alone), the lever driven by its own logic.
  - A small warehouse whose stored good changes, a firework launcher wired to the lever (firework, firing, aim),
    the district centre's import / export, and away from everything two dynamites and an unstable core.
  - Farm at the side road's east end: a farmhouse by ripe carrots, ripe and growing wheat ("Ready to collect").
  - Power yard north of the main road: wind turbine -> shaft -> gravity battery -> shaft -> lumber mill (battery
    charge, power use, power met); two lodges (beds) and a campfire (visitors, full, wellbeing).
  - The game's automation: a weather station (drought) -> relay NOT -> wired to the fill valve (wire conditions).
  - The mechanical pump and two showers first built in game (pump fluid / flow / depth, outlet depth, needs).
  - A badwater dome (water source regulator) on a badwater source in a sealed 9 x 9 pit at x 60-68, y 60-68.
  - The canal's water sources change strength by the hour (their logic is shown in dev mode only).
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

argv = sys.argv[1:]
STRESS = 600
if "--stress" in argv:
    i = argv.index("--stress")
    STRESS = int(argv[i + 1])
    del argv[i:i + 2]
# --stress-only: Beaver Logic rules on the stress grid only (a fair baseline next to --aa).
# --aa: the stress grid gets Advanced Automation scripts doing the same work instead, and no building keeps
# Beaver Logic rules (to compare the two mods' cost with Timber Profiler).
# --no-rules: the same buildings with no rules from either mod (the control run: each mod's cost is its run
# minus this one).
AA = "--aa" in argv
NO_RULES = "--no-rules" in argv
STRESS_ONLY = AA or NO_RULES or "--stress-only" in argv
argv = [a for a in argv if a not in ("--aa", "--stress-only", "--no-rules")]
STRESS_IDS = set()
base_path, out_path = argv[0], argv[1]
FACTION = argv[2] if len(argv) > 2 else "Folktails"
assert FACTION in ("Folktails", "IronTeeth"), FACTION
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


def compare(what, good, letter, threshold, upper=None):
    """Any comparison: B below, A above, L at most, G at least, E exactly, N different, R between, O outside (the
    last two take upper)."""
    return f"M[{what};{esc(good)};{letter};{num(threshold)};{'' if upper is None else num(upper)};1]"


def AT_LEAST(n, *children):
    return f"L({n}," + ",".join(children) + ")"


def AT_MOST(n, *children):
    return f"U({n}," + ",".join(children) + ")"


TRUE, FALSE = "C[1]", "C[0]"


def measure(what, good, below, threshold, restart=None, scope=None, days=1):
    """District stock etc.: below/above a threshold; with restart, it switches back only past restart. scope: None
    (the building's own district) or "all"; days: daily measures averaged over that many days."""
    tail = f";{scope or ''};{days}" if scope or days != 1 else ""
    return (f"M[{what};{esc(good)};{'B' if below else 'A'};{num(threshold)};{'' if restart is None else num(restart)};1"
            f"{tail}]")


def setting(name, state):
    """This building's setting is in a state now (whoever set it)."""
    return f"T[{esc(name)};{esc(state)}]"


def working(on=True):
    """During the beavers' working hours (or outside them)."""
    return f"K[{1 if on else 0}]"


CHIME = "Environment.Buildings.Speaker.Chime_01"


def notice(kind, sprite="", text="", sound=None, repeat=False, on_top=False):
    """A warning action's state: kind[!]|sprite~once.all.SoundId|text (Core/Blocks/NoticeState.cs)."""
    middle = sprite + (f"~{'repeat' if repeat else 'once'}.all.{esc(sound)}" if sound else "")
    return (kind + ("!" if on_top else "")) + (f"|{middle}|{text}" if middle or text else "")


INPUTS = "I[]"
TEMPERATE, DROUGHT, BADTIDE = 1, 2, 4


def season(flags):
    return f"S[{flags}]"


def hours(start, end):
    return f"H[{num(start)};{num(end)}]"


def wire(on=True):
    return f"X[{1 if on else 0}]"


MISSING_INPUTS, OUTPUT_FULL, NO_POWER, FULL = "B[MissingInputs]", "B[OutputFull]", "B[NoPower]", "B[Full]"


def var(name, glob=False):
    """A variable as an action's setting: this building's ("var/name") or a global one ("global/name")."""
    return ("global/" if glob else "var/") + name


def value(a, op=None, b=None):
    """A variable's value: "A" or "A op B" (op: + - * / min max); a side is a number or a measure(...) block."""
    side = lambda x: num(x) if isinstance(x, (int, float)) else x
    return side(a) if op is None else f"{side(a)} {op} {side(b)}"


KEEP = "keep"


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
    if any("lever" in acts for _, acts, *_ in rules):
        e["Components"]["BeaverLogic.Program"]["ModOutput"] = True
    labels.append(f"    logic: {description}")
    return e


def path(x, y):
    if (x, y) in occupied:
        return
    occupied.add((x, y))
    entity("Path", x, y, G)


def finish(dc_logic):
    # ---- Keep the district centre and beavers ---------------------------------------------------------------------
    for e in world["Entities"]:
        t, c = e["Template"], e["Components"]
        if t.startswith("DistrictCenter."):
            assert c["BlockObject"]["Coordinates"]["X"] == 101 and c["BlockObject"]["Coordinates"]["Y"] == 130
            c["BlockObject"]["Coordinates"]["Z"] = G
            if not t.endswith("." + FACTION):
                # Same 3 x 3 x 5 building. The game requires its components, so keep them with only the goods both
                # factions share (the game adds default records for the missing ones when it loads).
                e["Template"] = "DistrictCenter." + FACTION
                dist = c.get("DistrictDistributionSetting", {})
                dist["GoodDistributionSettings"] = [g for g in dist.get("GoodDistributionSettings", [])
                                                    if g["GoodId"] in COMMON_GOODS]
                reg = c.get("DistrictGoodSamplingRegistry", {}).get("GoodSamplingRegistry", {})
                reg["GoodSampleHistory"] = [g for g in reg.get("GoodSampleHistory", []) if g["Good"] in COMMON_GOODS]
                for registry in c.get("DistrictGoodsBalance", {}).values():
                    registry["Goods"] = [g for g in registry.get("Goods", [])
                                         if (g if isinstance(g, str) else g.get("Good", g.get("Id"))) in COMMON_GOODS]
                inv = c.get("Inventory:SimpleOutputInventory", {}).get("Storage", {})
                inv["Goods"] = [g for g in inv.get("Goods", []) if g["Good"] in COMMON_GOODS]
            entities.append(e)
            labels.append("District centre: x 101-103, y 130-132")
            dc_logic(e)
        elif t in ("BeaverAdult", "BeaverChild"):
            c["Character"]["Position"]["Y"] = float(G)
            entities.append(e)
    world["Entities"] = entities
    if STRESS_ONLY:
        for e in entities:
            if e["Id"] not in STRESS_IDS or NO_RULES:
                e["Components"].pop("BeaverLogic.Program", None)
                e["Components"].pop("IgorZ.Automation.AutomationSystem.AutomationBehavior", None)
        labels.append("No rules from either mod (control)" if NO_RULES
                      else "AA scripts on the stress grid; no Beaver Logic rules anywhere" if AA
                      else "Beaver Logic rules on the stress grid only")

    # ---- Terrain, water, singletons --------------------------------------------------------------------------------
    voxels = ["0"] * (N * Z)
    for x in range(X):
        for y in range(Y):
            for k in range(H[x][y]):
                voxels[k * N + y * X + x] = "1"
    s["TerrainMap"]["Voxels"]["Array"] = " ".join(voxels)
    s["FactionService"]["Id"] = FACTION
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
    s["BuildEveryStructureAchievement"] = {"BuiltStructures": [f"DistrictCenter.{FACTION}"]}
    s["BuildingUnlockingService"] = {"UnlockedBuildings": sorted({
        e["Template"] for e in entities if "." in e["Template"] and not e["Template"].startswith("DistrictCenter")})}
    s["CameraService"]["CameraState"]["Target"] = {"X": 100.0, "Y": float(G), "Z": 118.0}
    s["CameraService"]["CameraState"]["ZoomLevel"] = 6.0
    s["BeaverLogic.ManualValues"] = {"Values": "canal%20target|0.75"}

    files["world.json"] = json.dumps(world, separators=(",", ":")).encode()
    meta = json.loads(files["save_metadata.json"])
    meta["Timestamp"] = datetime.now().strftime("%m/%d/%Y %H:%M:%S")
    meta["Mods"] = [m for m in meta.get("Mods", []) if m.get("Id") not in ("BeaverCurrents", "BeaverBreeze", "Harmony",
                                                                           "eMka.ModSettings", "BeaverLogic")]
    meta["Mods"].append({"Id": "BeaverLogic", "Name": "Beaver Logic", "Version": "0.1.0.0"})
    meta["Mods"].append({"Id": "Harmony", "Name": "Harmony", "Version": "2.4.1"})
    if AA:
        meta["Mods"] = [m for m in meta["Mods"] if m["Id"] != "BeaverLogic"]
        meta["Mods"] += [{"Id": "eMka.ModSettings", "Name": "Mod Settings", "Version": "1.1.1"},
                         {"Id": "Timberborn.IgorZ.CustomTools", "Name": "CustomTools", "Version": "1.4.2"},
                         {"Id": "Timberborn.IgorZ.Automation", "Name": "Advanced Automation", "Version": "4.12.1"}]
    elif NO_RULES:
        meta["Mods"] = [m for m in meta["Mods"] if m["Id"] != "BeaverLogic"]
    files["save_metadata.json"] = json.dumps(meta, separators=(",", ":")).encode()
    with zipfile.ZipFile(out_path, "w", zipfile.ZIP_DEFLATED) as z:
        for name, data in files.items():
            z.writestr(name, data)

    print(f"Map {X}x{Y}x{Z}, ground {G}; {len(entities)} entities; {len(water)} water tiles")
    for line in labels:
        print(line)


def folktails_district_centre(e):
    logic(e, "import: water forced in drought or badtide (else auto), logs off then; export logs over 50 % while "
             "district logs > 300 (again under 200), else no export; new workplaces get bots while the district "
             "has any bot, else beavers",
          [(season(DROUGHT | BADTIDE), {"import/Water": "forced", "import/Log": "off"}),
           (measure("DistrictStock", "Log", False, 300, 200), {"export/Log": "50"}),
           (measure("DistrictBots", "", False, 0), {"districtworkertype": "Bot"})],
          {"import/Water": "auto", "import/Log": "auto", "export/Log": "none", "districtworkertype": "Beaver"})


COMMON_GOODS = {"Badwater", "Berries", "Dirt", "Explosives", "Extract", "Fireworks", "Gear", "Log", "MetalBlock",
                "PineResin", "Plank", "ScrapMetal", "Water"}


def F(name):
    return f"{name}.{FACTION}"


# ---- Stress grid (both factions) --------------------------------------------------------------------------------
# Rows of 60 buildings on their own roads at x 60-119, from y 156 up, joined to the main road by a spine at x 58.
STRESS_X, STRESS_Y, STRESS_ROW = 60, 156, 60


def stress_rules(i):
    """Six rules per building, thresholds spread so that they don't all turn true together; only variables, so that
    no beaver is sent anywhere."""
    shared = var(f"stress {i % 20}", True)
    own_a, own_b, own_c = var("level"), var("hard times"), var("day part")
    low = 20 + i % 40
    return ([
        (measure("DistrictStock", "Log", True, low, low + 20), {own_a: value(1)}),
        (ANY(season(DROUGHT | BADTIDE), measure("DistrictStock", "Plank", True, 10 + i % 30, scope="all")),
         {own_b: value(1)}),
        (ALL(hours(i % 12, 12 + i % 12), NONE(wire(True))),
         {shared: value(measure("DistrictStock", "Water", False, 0), "+", i % 7)}),
        (AT_LEAST(2, working(True), compare("DistrictStock", "Berries", "R", 10, 50 + i % 50),
                  compare("DistrictBeavers", "", "G", 5)), {own_c: value(2)}),
        (compare("Variable", "level", "N", 0), {own_c: value(measure("Variable", "level", False, 0), "+", 1)}),
        (compare("GlobalVariable", f"stress {(i + 1) % 20}", "O", 5, 500), {own_b: value(0)}),
    ], {own_a: value(0), own_b: KEEP, own_c: KEEP, shared: KEEP})


def aa_rules(e, rules):
    """Advanced Automation scripts (its save format: AutomationBehavior's Actions, Lisp syntax, numbers x 100).
    rules: [(condition, action)]."""
    e["Components"]["IgorZ.Automation.AutomationSystem.AutomationBehavior"] = {"Actions": [
        {"TypeId": "IgorZ.Automation.Actions.ScriptedAction", "Expression": action,
         "Condition": {"TypeId": "IgorZ.Automation.Conditions.ScriptedCondition", "Expression": condition}}
        for condition, action in rules]}
    return e


def aa_num(v):
    return str(round(v * 100))


def aa_stock(good):
    return f"(sig District.ResourceStock.{good})"


def aa_set(name, value):
    return f"(act Signals.Set '{name}' {value})"


def aa_hours(start, end):
    minutes = "(sig Time.MinuteOfDay)"
    return f"(and (ge {minutes} {aa_num(start * 60)}) (lt {minutes} {aa_num(end * 60)}))"


def stress_aa_rules(i):
    """The same work as stress_rules(i), as AA scripts. AA has no variables of a building's own, so they are custom
    signals named after the building; no latch, so the log rule is two scripts; AA reads only the building's own
    district, so "all districts" is the own one (the lab has one)."""
    level, hard, part = f"S{i}Level", f"S{i}Hard", f"S{i}Part"
    low = 20 + i % 40
    start, end = i % 12, 12 + i % 12
    shared = f"(sig Signals.Stress{(i + 1) % 20})"
    return [
        (f"(lt {aa_stock('Log')} {aa_num(low)})", aa_set(level, aa_num(1))),
        (f"(ge {aa_stock('Log')} {aa_num(low + 20)})", aa_set(level, aa_num(0))),
        (f"(or (ne (sig Weather.Season) 'TemperateWeather') (lt {aa_stock('Plank')} {aa_num(10 + i % 30)}))",
         aa_set(hard, aa_num(1))),
        (aa_hours(start, end),
         aa_set(f"Stress{i % 20}", f"(add {aa_stock('Water')} {aa_num(i % 7)})")),
        (f"(and (ge {aa_stock('Berries')} {aa_num(10)}) (le {aa_stock('Berries')} {aa_num(50 + i % 50)}) "
         f"(ge (sig District.Beavers) {aa_num(5)}))", aa_set(part, aa_num(2))),
        (f"(ne (sig Signals.{level}) 0)", aa_set(part, f"(add (sig Signals.{level}) {aa_num(1)})")),
        (f"(or (lt {shared} {aa_num(5)}) (gt {shared} {aa_num(500)}))", aa_set(hard, aa_num(0))),
    ]


def stress():
    if STRESS <= 0:
        return
    rows = (STRESS + STRESS_ROW - 1) // STRESS_ROW
    top = STRESS_Y + 3 * (rows - 1)
    assert top + 3 < Y, ("too many stress buildings", STRESS)
    listed = len(labels)
    # Empty, for a good no rule reads and nothing in the lab makes: hundreds of them must not change the district's
    # stocks, which the other test buildings' rules compare.
    idle = "CoffeeBean" if FACTION == "IronTeeth" else "SunflowerSeeds"
    for x in (58, 59):
        path(x, ROAD)
    for y in range(ROAD + 1, top + 1):
        path(58, y)
    for i in range(STRESS):
        row, col = divmod(i, STRESS_ROW)
        x, y = STRESS_X + col, STRESS_Y + 3 * row
        path(x, y)
        if col == 0:
            path(59, y)
        if i % 6 == 5:
            take(x, y + 1, 1, 1, "stress lantern")
            e = entity(F("Lantern"), x, y + 1, G, cost(("Log", 2), ("Plank", 4)))
            if AA:
                # AA can't colour a lantern: the colour's choice goes to a signal (2 day, 1 logs low, 0 else).
                low_logs = f"(le {aa_stock('Log')} {aa_num(30 + i % 50)})"
                aa_rules(e, [(aa_hours(6, 18), aa_set(f"L{i}Color", aa_num(2))),
                             (f"(and (not {aa_hours(6, 18)}) {low_logs})", aa_set(f"L{i}Color", aa_num(1))),
                             (f"(and (not {aa_hours(6, 18)}) (not {low_logs}))", aa_set(f"L{i}Color", aa_num(0)))])
            else:
                logic(e, "", [(hours(6, 18), {"color": "00ff00"}),
                              (compare("DistrictStock", "Log", "L", 30 + i % 50), {"color": "ffaa00"})],
                      {"color": "ff0000"})
        else:
            e = stock(F("SmallWarehouse"), x, 1, 1, [("Log", 3)], idle, 0, y=y + 1)
            if AA:
                aa_rules(e, stress_aa_rules(i))
            else:
                logic(e, "", *stress_rules(i))
        STRESS_IDS.add(e["Id"])
    del labels[listed:]
    labels.append(f"Stress grid: {STRESS} buildings with rules, x {STRESS_X}-{STRESS_X + STRESS_ROW - 1}, "
                  f"y {STRESS_Y}-{top + 1} ({rows} rows on their own roads, spine x 58)")


# ---- Newest conditions and floodgate rows (both factions), east of the centre at y 140-146 ----------------------
def newest():
    switch_id = new_id()
    take(150, 141, 1, 1, "lab switch")
    entity(F("Lever"), 150, 141, G,
           {**cost(("Plank", 1), ("Gear", 2)), "Lever": {"IsOn": False, "IsSpringReturn": False, "IsPinned": False},
            "Automator": {"State": "Off"}, "NamedEntity": {"EntityName": "Lab switch"}}, switch_id)
    labels.append("Newest conditions (lanterns: green = true, red = false); lever \"Lab switch\" at (150, 141):")

    def lantern(x, description, rules, otherwise):
        take(x, 141, 1, 1, "condition lantern")
        labels.append(f"  Lantern ({x}, 141)")
        logic(entity(F("Lantern"), x, 141, G, cost(("Log", 2), ("Plank", 4))), description, rules, otherwise)

    for x, description, condition in (
            (152, "green while the lever \"Lab switch\" is on (no wire)", f"G[{esc(switch_id)};{esc('Lab switch')};1]"),
            (154, "green when this cycle's bad season lasts over 3 days", compare("HazardDuration", "", "A", 3)),
            (156, "green when log storage capacity (all districts) is over 100",
             measure("DistrictCapacity", "Log", False, 100, scope="all")),
            (158, "green from day 2", compare("DayNumber", "", "G", 2))):
        lantern(x, description, [(condition, {"color": "00ff00"})], {"color": "ff0000"})
    lantern(160, "readout: its panel lists the values as variables",
            [(TRUE, {var("bad season days"): value(measure("HazardDuration", "", False, 0)),
                     var("day"): value(measure("DayNumber", "", False, 0)),
                     var("cycle"): value(measure("CycleNumber", "", False, 0)),
                     var("log capacity"): value(measure("DistrictCapacity", "Log", False, 0, scope="all")),
                     var("population"): value(measure("DistrictPopulation", "", False, 0, scope="all")),
                     var("free beds"): value(measure("DistrictFreeBeds", "", False, 0, scope="all"))})], {})

    def row(y, first, count, ruled, what):
        labels.append(f"Floodgate row, synchronized: x {first}-{first + count - 1}, y {y} ({what})")
        for i in range(count):
            x = first + i
            take(x, y, 1, 1, "floodgate row")
            gate = entity(F("TripleFloodgate"), x, y, G,
                          {**cost(("Log", 30), ("Plank", 15)),
                           "Floodgate": {"Height": 1.5, "AutomationHeight": 3.0, "IsSynchronized": True}})
            if i in ruled:
                rules, otherwise, description = ruled[i]
                logic(gate, description, rules, otherwise)

    row(144, 150, 4, {0: ([(hours(6, 18), {"floodgate": "2.5"})], {"floodgate": "0.5"},
                          "2.5 m by day, 0.5 m by night; the three others follow")},
        "one gate with rules")
    row(146, 150, 5, {0: ([(TRUE, {"floodgate": "2.5"})], {}, "holds 2.5 m"),
                      4: ([(TRUE, {"floodgate": "0.5"})], {}, "holds 0.5 m")},
        "both ends with rules: the gates between follow the nearer end")


# ---- Iron Teeth layout ------------------------------------------------------------------------------------------
# Footprints from the game's Blueprints.zip. Entrances are south (local y -1), so buildings sit at road + 1.
def iron_teeth_district_centre(e):
    logic(e, "import: water forced in drought or badtide (else auto), logs off then; export logs over 50 % while "
             "district logs are at least 300, else no export; new workplaces get bots while the district has any bot",
          [(season(DROUGHT | BADTIDE), {"import/Water": "forced", "import/Log": "off"}),
           (compare("DistrictStock", "Log", "G", 300), {"export/Log": "50"}),
           (measure("DistrictBots", "", False, 0), {"districtworkertype": "Bot"})],
          {"import/Water": "auto", "import/Log": "auto", "export/Log": "none", "districtworkertype": "Beaver"})


def worker(extra=None):
    c = {"Workplace": {"DesiredWorkers": 1}, "WorkplaceWorkerType": {"WorkerType": "Beaver", "WasSet": True}}
    c.update(extra or {})
    return c


def manufactory(recipe=None):
    c = worker()
    c["Manufactory"] = {"ProductionProgress": 0.0, "IngredientsConsumed": False}
    if recipe:
        c["Manufactory"]["CurrentRecipe"] = recipe
    c["Inventory:Manufactory"] = {"Storage": {"Goods": []}}
    c["WorkshopProductivityCounter"] = json.loads(json.dumps(PRODUCTIVITY))
    return c


def water_input(depth):
    return {"WaterInput": {"CleanWaterAmount": 0.0, "ContaminatedWaterAmount": 0.0},
            "WaterInputPipeCoordinates": {"DepthLimit": depth, "UseDepthLimit": False}}


def turned(e, orientation):
    e["Components"]["BlockObject"]["Orientation"] = orientation
    return e


def plant(template, x, y, components):
    take(x, y, 1, 1, template)
    c = {"WateredNaturalResource": {"DyingProgress": 0.0}}
    c.update(components)
    entity(template, x, y, G, c)


def iron_teeth():
    labels.append(f"IRON TEETH. Main road y {ROAD}, x 60-150 (district centre at x 101-103, y 130-132)")
    north = ROAD + 1

    def food(x, recipe, name):
        return building(F("FoodFactory"), x, north, 3, 3, [("Plank", 40), ("Gear", 15), ("MetalBlock", 10)],
                        manufactory(recipe), name=f"{name} (recipe {recipe})")

    logic(food(60, "CornRation", "Food factory 1"),
          "group kinds: no inputs -> pause; output full -> notice; district corn rations at most 50 -> that recipe; "
          "at least 2 of (rations under 80, working hours, temperate) -> very high; at most 1 of them -> low",
          [(NONE(INPUTS), {"works": "pause", "haulers": "on"}),
           (OUTPUT_FULL, {"notice": "icon|NoStorage|Output full: haul it away"}),
           (compare("DistrictStock", "CornRation", "L", 50), {"recipe": "CornRation"}),
           (compare("DistrictStock", "EggplantRation", "L", 50), {"recipe": "EggplantRation"}),
           (AT_LEAST(2, compare("DistrictStock", "CornRation", "B", 80), working(True), season(TEMPERATE)),
            {"priority": "VeryHigh"}),
           (AT_MOST(1, compare("DistrictStock", "CornRation", "B", 80), working(True), season(TEMPERATE)),
            {"priority": "Low"})],
          {"works": "work", "recipe": "AlgaeRation", "priority": "Normal", "haulers": "off", "notice": "none"})
    food2 = food(64, "EggplantRation", "Food factory 2, wired to the lever")
    logic(food2, "works while the lever is On and it's not drought or badtide; a counter rising once per check",
          [(ALL(wire(True), NONE(season(DROUGHT | BADTIDE))), {"works": "work"}),
           (TRUE, {var("SchedulerTicks"): value(measure("Variable", "SchedulerTicks", False, 0), "+", 1)})],
          {"works": "pause", var("SchedulerTicks"): KEEP})
    lever_id = new_id()
    take(68, north, 1, 1, "lever")
    logic(entity(F("Lever"), 68, north, G,
                 {**cost(("Plank", 1), ("Gear", 2)), "Lever": {"IsOn": True, "IsSpringReturn": False,
                                                               "IsPinned": False}}, lever_id),
          "on while district corn rations are below 50 (again under 30): runs food factory 2 by wire. Press it by "
          "hand to see the override",
          [(measure("DistrictStock", "CornRation", True, 50, 30), {"lever": "on"})], {"lever": "off"})
    food2["Components"]["Automatable"] = {"Input": lever_id}
    take(69, north, 1, 1, "clutch")
    logic(entity(F("Clutch"), 69, north, G,
                 {**cost(("Gear", 2), ("MetalBlock", 6)), "Clutch": {"Mode": "Engaged"}}),
          "engaged in working hours, else disengaged",
          [(working(True), {"clutch": "engaged"})], {"clutch": "disengaged"})

    factory = manufactory("Explosives")
    factory["WorkshopRandomNeedApplier"] = {"ApplicationTriggerProgress": 0.0}
    logic(building(F("ExplosivesFactory"), 71, north, 2, 4, [("Plank", 30), ("Gear", 30)], factory,
                   name="Explosives factory (no power here)"),
          "no power -> alert; works 6:00-18:00; priority very high while planks are outside 20-80, else low",
          [(NO_POWER, {"notice": "alert|GenericError|No power: connect a shaft"}),
           (hours(6, 18), {"works": "work"}),
           (compare("DistrictStock", "Plank", "O", 20, 80), {"priority": "VeryHigh"})],
          {"works": "pause", "priority": "Low", "notice": "none"})

    stock(F("MediumWarehouse"), 74, 3, 2, [("Log", 15)], "Log", 150)
    logic(stock(F("MediumWarehouse"), 78, 3, 2, [("Log", 15)], "Corn", 120),
          "obtain in drought or badtide; supply while district corn is below 40 (again over 60); else accept",
          [(season(DROUGHT | BADTIDE), {"emptying": "obtain"}),
           (measure("DistrictStock", "Corn", True, 40, 60), {"emptying": "supply"})],
          {"emptying": "keep"})
    logic(stock(F("MediumWarehouse"), 82, 3, 2, [("Log", 15)], "Plank", 100),
          "emptied while over 70 % full (keeps again under 30 %); warning while \"logs wanted\" is different from 0",
          [(measure("StockpileFill", "", False, 70, 30), {"emptying": "empty"}),
           (compare("GlobalVariable", "logs wanted", "N", 0),
            {"notice": notice("icon", "", "Lumberjacks want logs")})],
          {"emptying": "keep", "notice": "none"})
    stock(F("MediumWarehouse"), 86, 3, 2, [("Log", 15)], "CornRation", 0)
    stock(F("MediumWarehouse"), 90, 3, 2, [("Log", 15)], "Berries", 60)
    logic(stock(F("SmallWarehouse"), 97, 1, 1, [("Log", 3)], "Kohlrabi", 10),
          "stored good: kohlrabi 6:00-18:00, corn otherwise",
          [(hours(6, 18), {"storedgood": "Kohlrabi"})], {"storedgood": "Corn"})

    for x in range(151, 156):
        path(x, ROAD)
    take(155, north, 1, 1, "construction-progress site")
    site = entity(F("SmallWarehouse"), 155, north, G, {
        **cost(("Log", 3)), "BlockObjectState": {"Finished": False},
        "ConstructionSite": {"BuildTimeProgressInHours": 0.0}})
    labels.append("Unfinished small warehouse with a construction-progress alert: (155, 130)")
    logic(site, "alert when the construction progress reaches 100% (that is, when it is built)",
          [(compare("ConstructionProgress", "", "G", 100), {"notice": "alert|WellbeingHighscore|Construction complete"})],
          {"notice": "none"})

    launcher = building(F("FireworkLauncher"), 99, north, 1, 1, [("Gear", 1), ("TreatedPlank", 2)], {
        "FireworkLauncher": {"FireworkId": "Firework.CometBlue", "Heading": 0, "Pitch": 0, "FlightDistance": 20,
                             "IsContinuous": False, "PreviousState": False},
        "Inventory:FireworkLauncher": {"Storage": {"Goods": [{"Good": "Fireworks", "Amount": 20}]}},
        "Automatable": {"Input": lever_id},
    }, name="Firework launcher, wired to the lever")
    logic(launcher, "night -> gold palms, continuous; badtide -> red kamuro; else blue comets once",
          [(hours(20, 6), {"firework": "Firework.PalmGold", "fireworkmode": "continuous"}),
           (season(BADTIDE), {"firework": "Firework.KamuroRed"})],
          {"firework": "Firework.CometBlue", "fireworkmode": "once"})

    # Breeding pods, south entrance on the main road. Water + berries (advanced: berries + extract) per cycle.
    def pod(x, kind, goods, price, name):
        return building(F(kind), x, north, 1, 1, price, {
            "BreedingPod": {"CyclesRemaining": 5},
            "Inventory:BreedingPod": {"Storage": {"Goods": [{"Good": g, "Amount": n} for g, n in goods]}},
        }, name=name)

    logic(pod(106, "BreedingPod", [("Water", 2), ("Berries", 2)], [("Log", 10)], "Breeding pod 1"),
          "pause while anyone has no bed, else work; icon while it has no water",
          [(compare("DistrictHomeless", "", "A", 0), {"works": "pause"}),
           (compare("InputStock", "Water", "B", 1), {"notice": "icon|NotEnoughWater|Pod out of water"})],
          {"works": "work", "notice": "none"})
    logic(pod(108, "BreedingPod", [("Water", 2), ("Berries", 2)], [("Log", 10)], "Breeding pod 2"),
          "work only while the district has at most 15 beavers",
          [(compare("DistrictBeavers", "", "L", 15), {"works": "work"})], {"works": "pause"})
    logic(pod(110, "AdvancedBreedingPod", [("Berries", 2), ("Extract", 2)], [("TreatedPlank", 5), ("MetalBlock", 2)],
              "Advanced breeding pod"),
          "work while no beaver is unemployed (exactly 0), else pause; an icon once the beaver is 90% grown",
          [(compare("DistrictUnemployed", "", "E", 0), {"works": "work"}),
           (compare("BreedingProgress", "", "A", 90), {"notice": "icon|Hunger|Beaver almost grown"})],
          {"works": "pause", "notice": "none"})

    for x in (112, 114, 116):
        home = building(F("Rowhouse"), x, north, 1, 2, [("Log", 20)], name="Rowhouse (beds)")
    logic(home, "icon while nobody lives here; alert once the settlement has over 40 beavers and bots",
          [(compare("Residents", "", "L", 0), {"notice": "icon|NothingToDo|Nobody lives here"}),
           (compare("DistrictPopulation", "", "A", 40)[:-1] + ";all;1]", {"notice": "alert|GenericError|Over 40"})],
          {"notice": "none"})
    building(F("Barrack"), 118, north, 3, 2, [("Log", 40)], name="Barrack (beds)")
    logic(building(F("Campfire"), 122, north, 3, 3, [("Log", 15)],
                   {"AttractionLoadRate": {"MaxLoad": [0] * 24, "ActualLoad": [0] * 24}}, name="Campfire"),
          "open 16:00-22:00, else closed; warning with a chime above 3 visitors",
          [(hours(16, 22), {"works": "work"}),
           (measure("Visitors", "", False, 3), {"notice": notice("icon", "", "Busy campfire", sound=CHIME)})],
          {"works": "pause", "notice": "none"})

    # Power yard: large power wheel (beavers walk in it) -> shaft -> gravity battery -> shaft -> lumber mill.
    take(126, north, 3, 3, "power wheel")
    logic(entity(F("LargePowerWheel"), 126, north, G, {**cost(("Log", 50)), **worker(), "WorkshopProductivityCounter": json.loads(json.dumps(PRODUCTIVITY))}),
          "works while the battery is under 90 %", [(measure("BatteryCharge", "", True, 90), {"works": "work"})],
          {"works": "pause"})
    for x in (129, 132):
        take(x, north + 1, 1, 1, "shaft")
        entity(F("PowerShaft"), x, north + 1, G, cost(("Log", 1)))
    take(130, north, 2, 2, "battery")
    entity(F("GravityBattery"), 130, north, G,
           {**cost(("Plank", 40), ("Gear", 40), ("MetalBlock", 10)),
            "LayeredVerticalBlockObstacle": {"OccupancyRange": 0.1}})
    mill = manufactory()
    mill["WorkshopRandomNeedApplier"] = {"ApplicationTriggerProgress": 0.0}
    logic(building(F("IndustrialLumberMill"), 133, north, 2, 3, [("Log", 20)], mill, name="Industrial lumber mill"),
          "battery under 10 % or no logs -> pause; power met under 100 % -> warning on top; else work",
          [(ANY(measure("BatteryCharge", "", True, 10), NONE(INPUTS)), {"works": "pause"}),
           (measure("PowerMet", "", True, 100), {"notice": notice("icon", "NoPower", "Not enough power",
                                                                  on_top=True)})],
          {"works": "work", "notice": "none"})
    labels.append(f"  Power yard: wheel x 126-128, shaft 129, battery 130-131, shaft 132, mill 133-134 (y {north})")

    station_id, relay_id = new_id(), new_id()
    take(140, north, 3, 1, "weather station")
    logic(entity(F("WeatherStation"), 140, north, G,
                 {**cost(("TreatedPlank", 8), ("Gear", 10)),
                  "WeatherStation": {"Mode": "Drought", "EarlyActivationEnabled": False, "EarlyActivationHours": 0},
                  "Automator": {"State": "Off"}, "NamedEntity": {"EntityName": "Drought"}}, station_id),
          "Beaver Logic output on 6:00-18:00; switch to Native to restore drought detection",
          [(hours(6, 18), {"lever": "on"})], {"lever": "off"})
    take(144, north, 1, 1, "relay")
    entity(F("Relay"), 144, north, G,
           {**cost(("Plank", 1), ("Gear", 1)), "Relay": {"Mode": "Not", "Inputs": [station_id], "InputsCount": 1},
            "Automator": {"State": "On"}, "NamedEntity": {"EntityName": "Not drought"}}, relay_id)
    stock(F("SmallWarehouse"), 146, 1, 1, [("Log", 3)], "Plank", 40)

    # ---- Side road: lumberjack, gatherer, forester, gate, farm ----------------------------------------------------
    labels.append(f"Side road y {ROAD2}, x 104-149, joined to the main road along x 104")
    logic(building(F("LumberjackFlag"), 108, ROAD2 + 1, 1, 1, [("Log", 4)], worker(), name="Lumberjack flag"),
          "district logs below 200 (again under 160) -> work; logs under 100 -> global \"logs wanted\" 20",
          [(measure("DistrictStock", "Log", True, 200, 160), {"works": "work"}),
           (measure("DistrictStock", "Log", True, 100), {var("logs wanted", True): value(20)})],
          {"works": "pause", var("logs wanted", True): value(0)})
    logic(building(F("GathererFlag"), 124, ROAD2 + 1, 1, 1, [("Log", 4)], worker(), name="Gatherer flag"),
          "works with at least 5 blueberries ready in range (again from 15), not in badtide",
          [(ALL(working(True), NONE(season(BADTIDE)), measure("ReadyToCollect", "Blueberry", False, 5, 15)),
            {"works": "work"})], {"works": "pause"})
    logic(building(F("Forester"), 112, ROAD2 + 1, 2, 2, [("Log", 10), ("Plank", 7)],
                   worker({"Forester": {"ReplantDeadTrees": False}}), name="Forester"),
          "logs below 100 -> birch first; homeless -> pine first; else oak",
          [(measure("DistrictStock", "Log", True, 100), {"planting": "Birch"}),
           (measure("DistrictHomeless", "", False, 0), {"planting": "Pine"}),
           (compare("SpotsToPlant", "", "L", 0), {"notice": "icon|NothingToDo|Nothing to plant"})],
          {"planting": "Oak", "notice": "none"})
    take(116, ROAD2, 1, 1, "gate")
    gate = entity(F("Gate"), 116, ROAD2, G,
                  {**cost(("Plank", 6), ("Gear", 4), ("ScrapMetal", 4)), "Gate": {"OpeningMode": "Open"},
                   "GateNavMeshBlocker": {"NavMeshBlocked": False}})
    logic(turned(gate, "Cw90"), "closed at night (21:00-5:00) and in badtide, else open",
          [(ANY(hours(21, 5), season(BADTIDE)), {"gate": "closed"})], {"gate": "open"})
    farm = worker({"FarmHouse": {"PlantingPrioritized": True},
                   "Inventory:SimpleOutputInventory": {"Storage": {"Goods": []}}})
    logic(building(F("FarmHouse"), 138, ROAD2 + 1, 2, 2, [("Log", 20)], farm, name="Farmhouse"),
          "more than 10 crops ready -> harvesting first; district corn below 50 -> plant corn first",
          [(measure("ReadyToCollect", "", False, 10), {"farmwork": "harvesting"}),
           (measure("DistrictStock", "Corn", True, 50), {"planting": "Corn"})],
          {"farmwork": "planting", "planting": "none"})
    for x in range(136, 148):
        for y in range(110, 118):
            if x < 142 and y >= 112:
                plant("Kohlrabi", x, y, {"Growable": {"GrowthProgress": 1.0}})
            elif x >= 142:
                plant("Corn", x, y, {"Growable": {"GrowthProgress": 1.0 if y < 112 else 0.3}})
    labels.append("  Fields: ripe kohlrabi x 136-141, y 112-117; corn x 142-147: ripe y 110-111, growing y 112-117")
    for x0, template in ((104, "Pine"), (120, "BlueberryBush")):
        for x in range(x0, x0 + 11, 2):
            for y in range(104, 117, 2):
                plant(template, x, y, {"CoordinatesOffsetter": {"Random": True},
                                       "GatherableYieldGrower": {"GrowthProgress": 1.0}})
                if template == "Pine" and y <= 110:
                    cutting.append({"X": x, "Y": y, "Z": G})
    labels.append("  Pines x 104-114 and blueberry bushes x 120-130, y 104-116")

    for x in range(60, 151):
        path(x, ROAD)
    for y in range(ROAD2, ROAD):
        path(104, y)
    for x in range(104, 150):
        path(x, ROAD2)

    # ---- Canal: floodgates, water sensors, wheel, pumps, shower, valves -------------------------------------------
    for x in range(100, X):
        for y in (CANAL, CANAL + 1):
            H[x][y] = FLOOR
            water[(x, y)] = 0.6
    labels.append(f"Canal y {CANAL}-{CANAL + 1}, 3 deep, sources at x 100, drains off the east edge")
    for y in (CANAL, CANAL + 1):
        occupied.add((100, y))
        entity("WaterSource", 100, y, FLOOR, {
            "WaterSource": {"SpecifiedStrength": 1.0, "CurrentStrength": 1.0},
            "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                       "DaysUntilActivation": 10.0, "DaysPassed": 0.0}})
    for x, kind, top, height, rules, text in (
            (140, "Floodgate", 1, 0.5, [(season(DROUGHT), {"floodgate": "1.0"})], "1.0 m in drought, else 0"),
            (165, "DoubleFloodgate", 2, 1.0, [(measure("DaysUntilHazard", "", True, 3), {"floodgate": "1.0"})],
             "1.0 m when a drought or badtide is under 3 days away, else 0"),
            (190, "TripleFloodgate", 3, 1.5, [(TRUE, {"floodgate": "global/canal depth"})],
             "follows the water wheel's shared canal depth")):
        for y in (CANAL, CANAL + 1):
            take(x, y, 1, 1, kind)
            water.pop((x, y))
            g = entity(F(kind), x, y, FLOOR, {**cost(("Log", 10 * top), ("Plank", 5 * top)),
                       "Floodgate": {"Height": height, "AutomationHeight": float(top), "IsSynchronized": False}})
            logic(g, text if y == CANAL else "the same", rules, {"floodgate": "0.0"})
        labels.append(f"  {kind}: x {x}, y {CANAL}-{CANAL + 1}")
    take(120, CANAL, 3, 1, "water wheel")
    logic(entity(F("CompactWaterWheel"), 120, CANAL, FLOOR, cost(("Log", 25))),
          "warning while water flows slowly; publishes the canal depth",
          [(measure("WaterFlow", "", True, 0.3), {"notice": "icon|NotEnoughWater|Slow water: little power"}),
           (TRUE, {var("canal depth", True): value(measure("WaterDepth", "", False, 0))})],
          {"notice": "none", var("canal depth", True): KEEP})

    # Water sensors on the south bank: their second tile (y = CANAL) hangs over the water.
    for x, kind, threshold, what, level in (
            (108, "DepthSensor", None, "WaterDepth", 0.3),
            (110, "FlowSensor", 0.3, "WaterFlow", 0.2),
            (112, "ContaminationSensor", 0.05, "WaterContamination", 5)):
        take(x, CANAL - 1, 1, 1, kind)
        saved = {"Mode": "Greater"}
        if threshold is not None:
            saved["Threshold"] = threshold
        logic(entity(F(kind), x, CANAL - 1, G, {**cost(("Gear", 4)), kind: saved, "Automator": {"State": "Off"}}),
              f"Beaver Logic output on while {what} is above {level}",
              [(compare(what, "", "A", level), {"lever": "on"})], {"lever": "off"})
        labels.append(f"  {kind}: ({x}, {CANAL - 1}-{CANAL})")

    take(133, CANAL + 2, 2, 2, "water pump")
    logic(turned(entity(F("DeepWaterPump"), 134, CANAL + 3, G,
                        {**manufactory(), **water_input(6), **cost(("Log", 12))}), "Cw180"),
          "works while the water at its intake is deeper than 0.3 m and under 5 % badwater",
          [(ALL(measure("WaterDepth", "", False, 0.3), measure("WaterContamination", "", True, 5)), {"works": "work"})],
          {"works": "pause"})
    for y in range(CANAL + 4, ROAD2):
        path(133, y)
    for bx in (150, 152):
        for y in range(CANAL + 2, CANAL + 11):
            H[bx][y] = FLOOR
        water[(bx, CANAL + 2)] = 0.6
        take(bx, CANAL + 3, 1, 2, "valve")
    logic(entity(F("ThrottlingValve"), 150, CANAL + 3, FLOOR,
                 {**cost(("TreatedPlank", 5), ("MetalBlock", 5)),
                  "ThrottlingValve": {"IsSynchronized": False, "OutflowLimitEnabled": True, "OutflowLimit": 1.0,
                                      "AutomationOutflowLimitEnabled": False, "AutomationOutflowLimit": 0.0,
                                      "ReactionSpeed": 1.0}}),
          "closed in drought or while the outlet is over 1 m deep; 0.5 m3/s while the water here is under 0.3 m",
          [(ANY(season(DROUGHT), measure("OutletDepth", "", False, 1.0)), {"valve": "0.00"}),
           (measure("WaterDepth", "", True, 0.3), {"valve": "0.50"})], {"valve": "none"})
    fill_valve = logic(entity(F("FillValve"), 152, CANAL + 3, FLOOR, cost(("Plank", 5), ("MetalBlock", 5))),
                       "wired to the relay (NOT drought): wire Off -> no limit; else 0.5 m",
                       [(wire(False), {"fillvalve": "none"})], {"fillvalve": "0.50"})
    fill_valve["Components"]["Automatable"] = {"Input": relay_id}

    for x in range(150, 153):
        for y in range(CANAL + 5, CANAL + 8):
            take(x, y, 1, 1, "mechanical pump")
    logic(turned(entity(F("DeepMechanicalPump"), 150, CANAL + 7, G, {
        **cost(("Gear", 50), ("TreatedPlank", 15)),
        "WaterMover": {"CleanWaterMovement": True, "ContaminatedWaterMovement": True, "FlowRate": 0.0},
        **water_input(8)}), "Cw90"),
          "outlet deeper than 1 m -> pause; badtide -> clean water only; else both",
          [(measure("OutletDepth", "", False, 1.0), {"works": "pause"}),
           (season(BADTIDE), {"pumpfluid": "water"})], {"works": "work", "pumpfluid": "both"})
    labels.append("  Deep mechanical pump: x 150-152, y 105-107 (unpowered)")
    take(149, CANAL + 1, 1, 2, "shower")
    logic(turned(entity(F("DoubleShower"), 149, CANAL + 2, G, {
        **cost(("Log", 10), ("Plank", 1)), **water_input(6),
        "AttractionLoadRate": {"MaxLoad": [0] * 24, "ActualLoad": [0] * 24}}), "Cw180"),
          "open unless drought or badwater at the intake",
          [(ALL(NONE(season(DROUGHT)), measure("WaterContamination", "", True, 5)), {"works": "work"})],
          {"works": "pause"})
    for y in range(CANAL + 3, ROAD2):
        path(149, y)

    # ---- Explosives, away from everything: dynamites, a detonator on one, an unstable core ------------------------
    labels.append("Explosives (nothing near them):")
    logic(building(F("Dynamite"), 62, 145, 1, 1, [("Explosives", 1)], name="Dynamite at (62, 145)"),
          "detonates 12:00-12:30", [(hours(12, 12.5), {"detonate": "detonate"})], {"detonate": "wait"})
    building(F("Dynamite"), 65, 145, 1, 1, [("Explosives", 1)], name="Dynamite under the detonator, (65, 145)")
    # On the dynamite's own tile (the game looks for it there, and deletes a detonator without one).
    logic(entity(F("Detonator"), 65, 145, G, cost(("MetalBlock", 1), ("Explosives", 1), ("Extract", 1))),
          "detonates the dynamite under it in badtide only", [(season(BADTIDE), {"detonate": "detonate"})],
          {"detonate": "wait"})
    logic(building(F("TripleDynamite"), 68, 145, 1, 1, [("Explosives", 1), ("Extract", 2)],
                   name="Triple dynamite at (68, 145)"),
          "never (False)", [(FALSE, {"detonate": "detonate"})], {"detonate": "wait"})
    take(60, 106, 2, 2, "unstable core")
    logic(entity("UnstableCore", 60, 106, G, {
        "UnstableCore": {"ExplosionRadius": 5},
        "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                   "DaysUntilActivation": 10.0, "DaysPassed": 0.0}}),
          "radius 2 in temperate weather, 5 otherwise; detonates when drought or badtide is under 1 day away",
          [(measure("DaysUntilHazard", "", True, 1), {"detonate": "detonate"}),
           (season(TEMPERATE), {"coreradius": "2"})], {"detonate": "wait", "coreradius": "5"})

    # Lights and controllers.
    for x, template, components in (
            (160, "Timer", {"Timer": {"Mode": "Oscillator", "Input": station_id, "TimerIntervalA": {"Ticks": 20},
                                      "TimerIntervalB": {"Ticks": 20}, "Counter": 0}}),
            (162, "Memory", {"Memory": {"Mode": "Toggle", "InputA": station_id}})):
        take(x, 150, 1, 1, template)
        logic(entity(F(template), x, 150, G, {**cost(("Plank", 1)), **components, "Automator": {"State": "Off"}}),
              "output on during daytime", [(hours(6, 18), {"lever": "on"})], {"lever": "off"})
    for x, template in ((164, "Indicator"), (166, "Lantern")):
        take(x, 150, 1, 1, template)
        components = {"Indicator": {}, "Automatable": {"Input": station_id}} if x == 164 else {}
        logic(entity(F(template), x, 150, G, {**cost(("Log", 1)), **components}),
              "green during daytime, red otherwise", [(hours(6, 18), {"color": "00ff00"})], {"color": "ff0000"})
    labels.append("  Timer, memory, indicator, lantern: x 160-166, y 150")


if FACTION == "IronTeeth":
    iron_teeth()
    newest()
    stress()
    finish(iron_teeth_district_centre)
    sys.exit()


# ---- Main road and the buildings on it -------------------------------------------------------------------------
labels.append(f"Main road y {ROAD}, x 60-150 (district centre at x 101-103, y 130-132)")
logic(grill(64, "GrilledPotato", "Grill 1"),
      "1) no inputs -> pause + haulers prioritized; 2) output full -> warning icon (no-storage icon, own text); 3) district grilled potatoes < 50 "
      "-> recipe grilled potatoes + priority very high; 4) grilled chestnuts < 50 -> recipe grilled chestnuts; "
      "5) while its recipe IS grilled chestnuts (whoever set it): 5.1) chestnuts < 10 -> warning; "
      "otherwise work, grilled potatoes, normal priority, haulers off, no warning",
      [(NONE(INPUTS), {"works": "pause", "haulers": "on"}),
       (OUTPUT_FULL, {"notice": "icon|NoStorage|Output full: haul it away"}),
       (measure("DistrictStock", "GrilledPotato", True, 50), {"recipe": "GrilledPotato", "priority": "VeryHigh"}),
       (measure("DistrictStock", "GrilledChestnut", True, 50), {"recipe": "GrilledChestnut"}),
       (setting("recipe", "GrilledChestnut"), {},
        [(measure("DistrictStock", "Chestnut", True, 10),
          {"notice": notice("icon", "NoStorage", "Grilling chestnuts, but fewer than 10 left")})])],
      {"works": "work", "recipe": "GrilledPotato", "priority": "Normal", "haulers": "off", "notice": "none"})
grill2 = grill(68, "GrilledChestnut", "Grill 2, wired to the lever")
logic(grill2, "works when the lever is On and it's not drought or badtide; haulers prioritized while inputs are missing",
      [(ALL(wire(True), NONE(season(DROUGHT | BADTIDE))), {"works": "work"}),
       (NONE(INPUTS), {"haulers": "on"}),
       (measure("FinishedBatches", "", False, 10),
        {"notice": notice("icon", "", "More than 10 batches of this recipe completed")}),
       (hours(0, 24), {var("SchedulerTicks"): value(measure("Variable", "SchedulerTicks", False, 0), "+", 1)})],
      {"works": "pause", "haulers": "off", "notice": "none", var("SchedulerTicks"): KEEP})
labels.append("    SchedulerTicks on Grill 2 counts evaluations; it should rise once per 10 simulation ticks")
lever_id = new_id()
take(71, ROAD + 1, 1, 1, "lever")
labels.append(f"  Lever (On) wired to grill 2: (71, {ROAD + 1})")
logic(entity("Lever.Folktails", 71, ROAD + 1, G,
             {**cost(("Plank", 1), ("Gear", 2)), "Lever": {"IsOn": True, "IsSpringReturn": False, "IsPinned": False}},
             lever_id),
      "on while district grilled chestnuts < 50 (again under 30), else off: the lever's logic runs grill 2 by wire",
      [(measure("DistrictStock", "GrilledChestnut", True, 50, 30), {"lever": "on"})], {"lever": "off"})
take(72, ROAD + 1, 1, 1, "clutch")
labels.append(f"  Clutch: (72, {ROAD + 1})")
logic(entity("Clutch.Folktails", 72, ROAD + 1, G,
             {**cost(("Gear", 2), ("MetalBlock", 6)), "Clutch": {"Mode": "Engaged"}}),
      "engaged 6:00-18:00, disengaged otherwise (alone here: no shafts)",
      [(hours(6, 18), {"clutch": "engaged"})], {"clutch": "disengaged"})
grill2["Components"]["Automatable"] = {"Input": lever_id}

factory = dict(WORKER)
factory["Manufactory"] = {"ProductionProgress": 0.0, "IngredientsConsumed": False, "CurrentRecipe": "Explosives"}
factory["Inventory:Manufactory"] = {"Storage": {"Goods": []}}
factory["WorkshopProductivityCounter"] = json.loads(json.dumps(PRODUCTIVITY))
factory["WorkshopRandomNeedApplier"] = {"ApplicationTriggerProgress": 0.0}
logic(building("ExplosivesFactory.Folktails", 74, ROAD + 1, 2, 4, [("Plank", 30), ("Gear", 30), ("MetalBlock", 30)],
               factory, name="Explosives factory (the IFinishedPausable crash case; powered, no power here)"),
      "1) no power -> warning icon and alert, own text (it has none here); 2) works 6:00-18:00 only; 3) work priority very high "
      "while district planks > 80 or science points > 100, else low",
      [(NO_POWER, {"notice": "alert|GenericError|No power: connect a shaft"}),
       (hours(6, 18), {"works": "work"}),
       (ANY(measure("DistrictStock", "Plank", False, 80), measure("SciencePoints", "", False, 100)),
        {"priority": "VeryHigh"})],
      {"works": "pause", "priority": "Low", "notice": "none"})

stock("MediumWarehouse.Folktails", 78, 3, 2, [("Log", 15)], "Log", 150)
logic(stock("MediumWarehouse.Folktails", 82, 3, 2, [("Log", 15)], "Potato", 120),
      "storage mode: obtain in drought or badtide; supply while district potatoes < 40 (again over 60); else accept",
      [(season(DROUGHT | BADTIDE), {"emptying": "obtain"}),
       (measure("DistrictStock", "Potato", True, 40, 60), {"emptying": "supply"})],
      {"emptying": "keep"})
logic(stock("MediumWarehouse.Folktails", 86, 3, 2, [("Log", 15)], "Plank", 100),
      "emptied while this warehouse is over 70% full (keeps goods again under 30%); obtains planks "
      "while the district used more planks than it made, on average over the last 3 days; warning while the total "
      "of the global \"logs wanted\" (set by the lumberjack) is over 10",
      [(measure("StockpileFill", "", False, 70, 30), {"emptying": "empty"}),
       (measure("DistrictNet", "Plank", True, 0, days=3), {"emptying": "obtain"}),
       (measure("GlobalVariable", "logs wanted", False, 10), {"notice": notice("icon", "", "Lumberjacks want logs")})],
      {"emptying": "keep", "notice": "none"})
stock("SmallWarehouse.Folktails", 90, 1, 1, [("Log", 3)], "Chestnut", 30)
stock("SmallWarehouse.Folktails", 91, 1, 1, [("Log", 3)], "Spadderdock", 30)
stock("MediumWarehouse.Folktails", 93, 3, 2, [("Log", 15)], "GrilledPotato", 0)
stock("MediumWarehouse.Folktails", 106, 3, 2, [("Log", 15)], "GrilledChestnut", 0)
logic(stock("SmallWarehouse.Folktails", 97, 1, 1, [("Log", 3)], "Chestnut", 10),
      "stored good: chestnuts 6:00-18:00, spadderdock otherwise (haulers empty out the other good)",
      [(hours(6, 18), {"storedgood": "Chestnut"})], {"storedgood": "Spadderdock"})
# An unfinished site with a construction-progress alert, accessible from the east end of the main road.
for x in range(151, 156):
    path(x, ROAD)
take(155, ROAD + 1, 1, 1, "construction-progress site")
site = entity("SmallWarehouse.Folktails", 155, ROAD + 1, G, {
    **cost(("Log", 3)),
    "BlockObjectState": {"Finished": False},
    "ConstructionSite": {"BuildTimeProgressInHours": 0.0},
})
labels.append("Unfinished small warehouse with a construction-progress alert: (155, 130)")
logic(site, "alert when the construction progress reaches 100% (that is, when it is built)",
      [(compare("ConstructionProgress", "", "G", 100), {"notice": "alert|WellbeingHighscore|Construction complete"})],
      {"notice": "none"})
# Firework launcher: 1 x 1, entrance south (on the road); wired to the lever like grill 2, so it fires while it's On.
launcher = building("FireworkLauncher.Folktails", 99, ROAD + 1, 1, 1, [("Gear", 1), ("TreatedPlank", 2)], {
    "FireworkLauncher": {"FireworkId": "Firework.CometBlue", "Heading": 0, "Pitch": 0, "FlightDistance": 20,
                         "IsContinuous": False, "PreviousState": False},
    "Inventory:FireworkLauncher": {"Storage": {"Goods": [{"Good": "Fireworks", "Amount": 20}]}},
    "Automatable": {"Input": lever_id},
}, name="Firework launcher, wired to the lever (20 fireworks)")
logic(launcher,
      "1) night (20:00-6:00) -> gold palms, fired continuously, 40 m; 2) badtide -> red kamuro; heading east (90) "
      "6:00-12:00, else west (-90); otherwise blue comets, once per signal, pitch 15, 20 m",
      [(hours(20, 6), {"firework": "Firework.PalmGold", "fireworkmode": "continuous", "fireworkdistance": "40"}),
       (season(BADTIDE), {"firework": "Firework.KamuroRed"}),
       (hours(6, 12), {"fireworkheading": "90"})],
      {"firework": "Firework.CometBlue", "fireworkmode": "once", "fireworkheading": "-90", "fireworkpitch": "15",
       "fireworkdistance": "20"})

# ---- UI stress test: one building with a long rule list (UI redesign screenshots) ---------------------------------
labels.append("UI stress test: small warehouse of planks at (146, %d) with 14 rules, nested rules, long notice texts, variables" % (ROAD + 1))
logic(stock("SmallWarehouse.Folktails", 146, 1, 1, [("Log", 3)], "Plank", 40),
      "UI stress test: 14 rules (4 with nested rules), all-of / any-of / none-of groups, shared and own variables, "
      "long warning texts, a keep variable; for screenshots of a very long rule list at the smallest UI scale",
      [(ALL(season(DROUGHT), measure("DistrictStock", "Plank", True, 50, 80)),
        {"notice": notice("icon", "NoStorage", "Drought and the planks are running low: stop building anything that is not essential", sound=CHIME)},
        [(measure("DistrictStock", "Log", True, 100, scope="all"), {var("plank alarm"): value(2)}),
         (ANY(wire(True), working(False)), {var("plank alarm"): value(1)},
          [(measure("DistrictUnemployed", "", False, 2), {var("plank alarm"): value(measure("Variable", "plank alarm", False, 0), "+", 1)})])]),
       (measure("DistrictStock", "Plank", True, 20), {var("planks wanted", True): value(40)}),
       (measure("DistrictStock", "Plank", False, 200), {var("planks wanted", True): value(0)}),
       (ANY(season(BADTIDE), season(DROUGHT)), {var("hard times"): value(1)}),
       (NONE(season(DROUGHT | BADTIDE)), {var("hard times"): value(0)}),
       (measure("Variable", "hard times", False, 0), {"notice": notice("icon", "", "Hard times: the weather is against us")}),
       (hours(6, 18), {var("day ticks"): value(measure("Variable", "day ticks", False, 0), "+", 1)}),
       (hours(18, 24), {var("night ticks"): value(measure("Variable", "night ticks", False, 0), "+", 1)}),
       (measure("DistrictBots", "", False, 0), {var("bots seen"): value(1)}),
       (measure("DistrictStock", "Log", True, 50), {var("log alarm"): value(1)}),
       (measure("DistrictStock", "Log", False, 300), {var("log alarm"): value(0)}),
       (ALL(measure("DistrictStock", "Plank", False, 60), measure("DistrictStock", "Log", False, 60)),
        {var("surplus"): value(measure("DistrictStock", "Plank", False, 0), "min", measure("DistrictStock", "Log", False, 0))}),
       (setting("works", "pause"), {}, [(wire(False), {var("paused by lever"): value(1)})]),
       (measure("Variable", "plank alarm", False, 1), {"notice": notice("icon", "", "Plank alarm raised by a nested rule")})],
      {"notice": "none", var("plank alarm"): KEEP, var("hard times"): KEEP, var("day ticks"): KEEP,
       var("night ticks"): KEEP, var("bots seen"): KEEP, var("log alarm"): KEEP, var("surplus"): KEEP,
       var("paused by lever"): value(0), var("planks wanted", True): KEEP})

# ---- Side road: wood, gate, bushes -----------------------------------------------------------------------------
labels.append(f"Side road y {ROAD2}, x 104-149, joined to the main road along x 104")
logic(building("LumberjackFlag.Folktails", 108, ROAD2 + 1, 1, 1, [("Log", 4)], dict(WORKER), name="Lumberjack flag"),
      "1) more than 2 unemployed beavers -> 2 workers; 2) district logs < 200 (again under 160) -> work, 1 worker; "
      "inside it 2.1) logs in ALL districts < 100 -> 2 workers; otherwise pause, 1 worker. Variables: "
      "3) logs < 100 -> global \"logs wanted\" = 20 (else 0); 4) drought -> its \"log alarm\" = 1; "
      "5) logs > 200 -> \"log alarm\" = 0 (else keep: it stays on after the drought until logs pass 200); "
      "6) \"log alarm\" > 0 -> warning \"Log alarm\"",
      [(measure("DistrictUnemployed", "", False, 2), {"workers": "2"}),
       (measure("DistrictStock", "Log", True, 200, 160), {"works": "work", "workers": "1"},
        [(measure("DistrictStock", "Log", True, 100, scope="all"), {"workers": "2"})]),
       (measure("DistrictStock", "Log", True, 100), {var("logs wanted", True): value(20)}),
       (season(DROUGHT), {var("log alarm"): value(1)}),
       (measure("DistrictStock", "Log", False, 200), {var("log alarm"): value(0)}),
       (measure("Variable", "log alarm", False, 0), {"notice": notice("icon", "", "Log alarm")})],
      {"works": "pause", "workers": "1", var("logs wanted", True): value(0), var("log alarm"): KEEP,
       "notice": "none"})
logic(building("GathererFlag.Folktails", 124, ROAD2 + 1, 1, 1, [("Log", 4)], dict(WORKER), name="Gatherer flag"),
      "works during working hours, not in badtide, with at least 5 blueberries ready in range (again from 15); "
      "gathers blueberries first while district berries < 100",
      [(ALL(working(True), NONE(season(BADTIDE)), measure("ReadyToCollect", "Blueberry", False, 5, 15)),
        {"works": "work"}),
       (measure("DistrictStock", "Berries", True, 100), {"gathering": "BlueberryBush"})],
      {"works": "pause", "gathering": "none"})
forester = dict(WORKER)
forester["Forester"] = {"ReplantDeadTrees": False}
logic(building("Forester.Folktails", 112, ROAD2 + 1, 2, 2, [("Plank", 8), ("Gear", 6)], forester,
               name="Forester (no planting area: only its settings)"),
      "1) no worker -> warning icon; 2) district logs < 100 -> plant birch first; 3) homeless beavers -> plant pine "
      "first; 4) less than 2 days left of a drought or badtide -> maple first; otherwise oak first",
      [(measure("Workers", "", True, 1), {"notice": "icon"}),
       (measure("DistrictStock", "Log", True, 100), {"planting": "Birch"}),
       (measure("DistrictHomeless", "", False, 0), {"planting": "Pine"}),
       (ALL(NONE(season(TEMPERATE)), measure("DaysUntilTemperate", "", True, 2)), {"planting": "Maple"})],
      {"planting": "Oak", "notice": "none"})
take(116, ROAD2, 1, 1, "gate")
labels.append(f"  Gate on the side road: (116, {ROAD2}) (closed = the gatherer can't get home)")
gate = entity("Gate.Folktails", 116, ROAD2, G,
              {**cost(("Plank", 6), ("Gear", 4), ("ScrapMetal", 4)), "Gate": {"OpeningMode": "Open"},
               "GateNavMeshBlocker": {"NavMeshBlocked": False}})
# Unrotated, a gate lets beavers through along y; the side road runs along x. 1 x 1: turning it moves nothing.
gate["Components"]["BlockObject"]["Orientation"] = "Cw90"
logic(gate,
      "closed at night (21:00-5:00), outside working hours, and during badtide, else open",
      [(ANY(hours(21, 5), working(False), season(BADTIDE)), {"gate": "closed"})], {"gate": "open"})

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
for x in range(104, 150):
    path(x, ROAD2)

# ---- Water channel with floodgates -----------------------------------------------------------------------------
for x in range(100, X):
    for y in (CANAL, CANAL + 1):
        H[x][y] = FLOOR
        water[(x, y)] = 0.6
labels.append(f"Canal y {CANAL}-{CANAL + 1}, 3 deep, sources at x 100 (2 x 1.0), drains off the east edge")
for y in (CANAL, CANAL + 1):
    occupied.add((100, y))
    logic(entity("WaterSource", 100, y, FLOOR, {
        "WaterSource": {"SpecifiedStrength": 1.0, "CurrentStrength": 1.0},
        "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                   "DaysUntilActivation": 10.0, "DaysPassed": 0.0}}),
          f"(dev mode only) water source ({100}, {y}): strength 1.0 from 6:00 to 18:00, 0.5 at night",
          [(hours(6, 18), {"waterstrength": "1.0"})], {"waterstrength": "0.5"})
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
            if g is gates[0]:
                logic(g, "1.0 m when the drought or badtide is less than 3 days away, else 0.0 m",
                      [(measure("DaysUntilHazard", "", True, 3), {"floodgate": "1.0"})], {"floodgate": "0.0"})
            else:
                logic(g, "follow the manual shared value canal target (starts at 0.75 m)",
                      [(hours(0, 24), {"floodgate": "global/canal target"})], {"floodgate": "0.0"})
    elif kind == "TripleFloodgate":
        for g in gates:
            # A floodgate reads the water on its deeper (upstream) side.
            if g is gates[0]:
                logic(g, "follow the water wheel's shared canal depth",
                      [(hours(0, 24), {"floodgate": "global/canal depth"})], {"floodgate": "0.0"})
            else:
                logic(g, "1.5 m (holding water) while the water upstream is under 1.0 m, else 0.0 m",
                      [(measure("WaterDepth", "", True, 1.0), {"floodgate": "1.5"})], {"floodgate": "0.0"})

# ---- A water wheel in the canal and a water pump on its north bank ---------------------------------------------
# WaterWheel.Folktails: 3 x 2, unrotated = water along +x (the canal's flow), on the canal floor; its tiles stay water.
take(120, CANAL, 3, 2, "water wheel")
labels.append(f"Water wheel: x 120-122, y {CANAL}-{CANAL + 1} in the canal")
logic(entity("WaterWheel.Folktails", 120, CANAL, FLOOR, cost(("Log", 50))),
      "warning while water flows slowly; publish canal depth for the triple floodgate",
      [(measure("WaterFlow", "", True, 0.3), {"notice": "icon|NotEnoughWater|Slow water: little power"}),
       (hours(0, 24), {var("canal depth", True): value(measure("WaterDepth", "", False, 0))})],
      {"notice": "none", var("canal depth", True): KEEP})
# WaterPump.Folktails: 2 x 3, BaseZ 1; local rows y 0-1 stand on the ground, row y 2 overhangs the water with the
# intake at local (0, 2, -1) (its pipe goes down up to 2); entrance local (1, -1). Turned Cw180 (local (x, y) ->
# (-x, -y) + corner): corner (134, 103) covers x 133-134, y 101-103, overhangs the canal at y 101, and its
# entrance is (133, 104); a path runs north from there to the side road (past the gate at x 116).
take(133, CANAL + 2, 2, 2, "water pump")
pump = dict(WORKER)
pump.update({
    "Manufactory": {"ProductionProgress": 0.0, "IngredientsConsumed": False},
    "Inventory:Manufactory": {"Storage": {"Goods": []}},
    "WorkshopProductivityCounter": json.loads(json.dumps(PRODUCTIVITY)),
    "WaterInput": {"CleanWaterAmount": 0.0, "ContaminatedWaterAmount": 0.0},
    "WaterInputPipeCoordinates": {"DepthLimit": 2, "UseDepthLimit": False},
})
pump.update(cost(("Log", 12)))
pump_entity = entity("WaterPump.Folktails", 134, CANAL + 3, G, pump)
pump_entity["Components"]["BlockObject"]["Orientation"] = "Cw180"
labels.append(f"Water pump: x 133-134, y {CANAL + 1}-{CANAL + 3} (turned, intake over the canal at (134, {CANAL + 1}))")
logic(pump_entity,
      "works while the water at its intake is deeper than 0.3 m and under 5 % badwater, else paused",
      [(ALL(measure("WaterDepth", "", False, 0.3), measure("WaterContamination", "", True, 5)), {"works": "work"})],
      {"works": "pause"})
for y in range(CANAL + 4, ROAD2):
    path(133, y)

# ---- Side channels off the canal, north along x 150 and 152, with a valve and a fill valve ---------------------
# Valves are 1 x 2: input at local y 0, output at y 1 (north), so they sit unrotated in a north-south channel.
for bx in (150, 152):
    for y in range(CANAL + 2, CANAL + 11):
        H[bx][y] = FLOOR
    water[(bx, CANAL + 2)] = 0.6
    take(bx, CANAL + 3, 1, 2, "valve")
labels.append(f"Side channels x 150 and 152, y {CANAL + 2}-{CANAL + 10} off the canal, dry past the valves")
labels.append(f"  Valve (throttling): x 150, y {CANAL + 3}-{CANAL + 4}")
logic(entity("ThrottlingValve.Folktails", 150, CANAL + 3, FLOOR,
             {**cost(("TreatedPlank", 5), ("MetalBlock", 5)),
              "ThrottlingValve": {"IsSynchronized": False, "OutflowLimitEnabled": True, "OutflowLimit": 1.0,
                                  "AutomationOutflowLimitEnabled": False, "AutomationOutflowLimit": 0.0,
                                  "ReactionSpeed": 1.0}}),
      "closed in drought or while the water past it (outlet) is over 1.0 m deep; 0.5 m3/s while the water here is "
      "under 0.3 m; otherwise no limit",
      [(ANY(season(DROUGHT), measure("OutletDepth", "", False, 1.0)), {"valve": "0.00"}),
       (measure("WaterDepth", "", True, 0.3), {"valve": "0.50"})],
      {"valve": "none"})
labels.append(f"  Fill valve: x 152, y {CANAL + 3}-{CANAL + 4}")
fill_valve = logic(entity("FillValve.Folktails", 152, CANAL + 3, FLOOR, cost(("Plank", 5), ("MetalBlock", 5))),
      "wired to the relay (NOT drought): 1) wire Off (drought) -> no limit; 2) drought or badtide less than 3 days "
      "away -> 1.5 m; else 0.5 m (while the wire is On the game's automation height wins)",
      [(wire(False), {"fillvalve": "none"}),
       (measure("DaysUntilHazard", "", True, 3), {"fillvalve": "1.50"})],
      {"fillvalve": "0.50"})

# ---- Explosives, away from everything: two dynamites and an unstable core ---------------------------------------
labels.append("Explosives (nothing near them):")
for x, kind, description, rules in (
        (62, "Dynamite", "detonates 12:00-12:30 (the first noon after loading: watch it go)",
         [(hours(12, 12.5), {"detonate": "detonate"})]),
        (65, "DoubleDynamite", "detonates in badtide only", [(season(BADTIDE), {"detonate": "detonate"})])):
    logic(building(f"{kind}.Folktails", x, 145, 1, 1, [("Explosives", 1)], name=f"{kind} at ({x}, 145)"),
          description, rules, {"detonate": "wait"})
take(60, 106, 2, 2, "unstable core")
labels.append("  Unstable core (map object): x 60-61, y 106-107")
logic(entity("UnstableCore", 60, 106, G, {
          "UnstableCore": {"ExplosionRadius": 5},
          "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                                     "DaysUntilActivation": 10.0, "DaysPassed": 0.0}}),
      "explosion radius 2 in temperate weather, 5 otherwise; detonates when drought or badtide is under 1 day away",
      [(measure("DaysUntilHazard", "", True, 1), {"detonate": "detonate"}),
       (season(TEMPERATE), {"coreradius": "2"})],
      {"detonate": "wait", "coreradius": "5"})

# ---- Farm: a farmhouse east on the side road, ripe carrots, growing and ripe wheat ------------------------------
# EfficientFarmHouse.Folktails: 2 x 3, entrance local (1, -1) -> on the side road.
farm = dict(WORKER)
farm.update({"FarmHouse": {"PlantingPrioritized": True}, "Workplace": {"DesiredWorkers": 1},
             "Inventory:SimpleOutputInventory": {"Storage": {"Goods": []}}})
logic(building("EfficientFarmHouse.Folktails", 138, ROAD2 + 1, 2, 3, [("Log", 25)], farm, name="Farmhouse"),
      "1) more than 10 crops ready to collect (everything) -> harvesting first; inside it 1.1) more than 30 ready "
      "(again under 15) -> 3 workers; 1.2) more than 40 ready -> warning with a chime (once); "
      "2) district carrots < 50 -> plant carrots first; otherwise planting first, 1 worker, no priority, no warning",
      [(measure("ReadyToCollect", "", False, 10), {"farmwork": "harvesting"},
        [(measure("ReadyToCollect", "", False, 30, 15), {"workers": "3"}),
         (measure("ReadyToCollect", "", False, 40), {"notice": notice("icon", "", "Crops waiting to be harvested",
                                                                         sound=CHIME)})]),
       (measure("DistrictStock", "Carrot", True, 50), {"planting": "Carrot"})],
      {"farmwork": "planting", "workers": "1", "planting": "none", "notice": "none"})


def crop(template, x, y, growth):
    take(x, y, 1, 1, template)
    entity(template, x, y, G, {"Growable": {"GrowthProgress": growth},
                               "WateredNaturalResource": {"DyingProgress": 0.0}})


for x in range(136, 148):
    for y in range(110, 118):
        if x < 142 and y >= 112:
            crop("Carrot", x, y, 1.0)
        elif x >= 142:
            crop("Wheat", x, y, 1.0 if y < 112 else 0.3)
labels.append("  Fields: ripe carrots x 136-141, y 112-117; wheat x 142-147: ripe y 110-111, growing y 112-117; "
              "x 136-141, y 110-111 empty")

# ---- Power yard north of the main road: wind turbine -> shaft -> gravity battery -> shaft -> lumber mill --------
# Transputs (blueprints): turbine at its centre tile, every side (only the centre stands on the ground); battery at
# local (0, 1) left and (1, 1) right; lumber mill along its local x = 0 side, facing left.
PY = ROAD + 1
labels.append("Power yard (north of the main road):")
take(120, PY + 1, 1, 1, "turbine mast")  # the turbine's blades are above: only its mast stands on the ground
for x in range(119, 122):
    for y in range(PY, PY + 3):
        if (x, y) != (121, PY + 1):
            occupied.add((x, y))
entity("WindTurbine.Folktails", 119, PY, G, cost(("Log", 20), ("Plank", 20)))
labels.append(f"  Wind turbine: x 119-121, y {PY}-{PY + 2} (mast at (120, {PY + 1}))")
for x in (121, 124):
    take(x, PY + 1, 1, 1, "shaft")
    entity("PowerShaft.Folktails", x, PY + 1, G, cost(("Log", 1)))
take(122, PY, 2, 2, "battery")
entity("GravityBattery.Folktails", 122, PY, G,
       {**cost(("Plank", 40), ("Gear", 40), ("MetalBlock", 10)), "LayeredVerticalBlockObstacle": {"OccupancyRange": 0.1}})
labels.append(f"  Gravity battery: x 122-123, y {PY}-{PY + 1}; shafts at (121, {PY + 1}) and (124, {PY + 1})")
mill = dict(WORKER)
mill.update({"Manufactory": {"ProductionProgress": 0.0, "IngredientsConsumed": False},
             "Inventory:Manufactory": {"Storage": {"Goods": []}},
             "WorkshopProductivityCounter": json.loads(json.dumps(PRODUCTIVITY)),
             "WorkshopRandomNeedApplier": {"ApplicationTriggerProgress": 0.0}})
logic(building("LumberMill.Folktails", 125, PY, 2, 3, [("Log", 40), ("Gear", 5)], mill, name="Lumber mill (powered)"),
      "1) battery < 10 % or no logs anywhere -> pause; 2) plank over 80 % made -> full power (finish it); "
      "3) battery < 30 % (again over 60 %) -> power use 50 %; 4) power met < 100 % -> warning on top (no power "
      "icon); 5) productivity < 50 % (again over 70 %) -> warning \"Workers idle\"; 6) power met < 100 % -> its "
      "counter \"short rounds\" = short rounds + 1 (else keep); otherwise work at full power",
      [(ANY(measure("BatteryCharge", "", True, 10), NONE(INPUTS)), {"works": "pause"}),
       (measure("ProductionProgress", "", False, 80), {"poweruse": "100"}),
       (measure("BatteryCharge", "", True, 30, 60), {"poweruse": "50"}),
       (measure("PowerMet", "", True, 100), {"notice": notice("icon", "NoPower", "Not enough power", on_top=True)}),
       (measure("Productivity", "", True, 50, 70), {"notice": notice("icon", "", "Workers idle")}),
       (measure("PowerMet", "", True, 100), {var("short rounds"): value(measure("Variable", "short rounds", False, 0), "+", 1)}),
       (TRUE, {var("power surplus"): value(measure("PowerSurplus", "", False, 0)),
               var("battery energy"): value(measure("BatteryStored", "", False, 0)),
               var("battery capacity"): value(measure("BatteryCapacity", "", False, 0))})],
      {"works": "work", "poweruse": "100", "notice": "none", var("short rounds"): KEEP})

# ---- Homes and a campfire, north of the main road ---------------------------------------------------------------
for x in (129, 132):
    building("Lodge.Folktails", x, ROAD + 1, 2, 2, [("Log", 12)], name="Lodge (beds)")
logic(building("Campfire.Folktails", 135, ROAD + 1, 3, 3, [("Log", 15)],
               {"AttractionLoadRate": {"MaxLoad": [0] * 24, "ActualLoad": [0] * 24}}, name="Campfire"),
      "1) open 16:00-22:00, or any time while the district's wellbeing is under 5; inside it 1.1) full -> warning "
      "on top; 2) more than 3 visitors -> warning with a chime, repeated; otherwise closed",
      [(ANY(hours(16, 22), measure("DistrictWellbeing", "", True, 5)), {"works": "work"},
        [(FULL, {"notice": notice("icon", "", "Campfire full", on_top=True)})]),
       (measure("Visitors", "", False, 3), {"notice": notice("icon", "", "Busy campfire", sound=CHIME, repeat=True)})],
      {"works": "pause", "notice": "none"})

# ---- The game's own automation: a weather station (drought) and a relay (NOT) wired to the fill valve -----------
station_id, relay_id = new_id(), new_id()
take(140, ROAD + 1, 3, 1, "weather station")
station = entity("WeatherStation.Folktails", 140, ROAD + 1, G,
       {**cost(("TreatedPlank", 8), ("Gear", 10)),
        "WeatherStation": {"Mode": "Drought", "EarlyActivationEnabled": False, "EarlyActivationHours": 0},
        "Automator": {"State": "Off"}, "NamedEntity": {"EntityName": "Drought"}}, station_id)
logic(station, "Beaver Logic output on 6:00-18:00; switch to Native to restore drought detection",
      [(hours(6, 18), {"lever": "on"})], {"lever": "off"})
take(144, ROAD + 1, 1, 1, "relay")
entity("Relay.Folktails", 144, ROAD + 1, G,
       {**cost(("Plank", 1), ("Gear", 1)), "Relay": {"Mode": "Not", "Inputs": [station_id], "InputsCount": 1},
        "Automator": {"State": "On"}, "NamedEntity": {"EntityName": "Not drought"}}, relay_id)
fill_valve["Components"]["Automatable"] = {"Input": relay_id}
labels.append(f"Weather station (drought) x 140-142, y {ROAD + 1} -> relay NOT (144, {ROAD + 1}) -> the fill valve")

# Controller handoff and customizable-light fixtures, away from the production yard.
for x, template, components in (
    (160, "Timer.Folktails", {"Timer": {"Mode": "Oscillator", "Input": station_id,
        "TimerIntervalA": {"Ticks": 20}, "TimerIntervalB": {"Ticks": 20}, "Counter": 0}}),
    (162, "Memory.Folktails", {"Memory": {"Mode": "Toggle", "InputA": station_id}}),
):
    take(x, 150, 1, 1, template)
    fixture = entity(template, x, 150, G, {**cost(("Plank", 1), ("Gear", 1)), **components,
        "Automator": {"State": "Off"}})
    logic(fixture, "Output on during daytime; Native restarts the saved timer or memory from Off",
          [(hours(6, 18), {"lever": "on"})], {"lever": "off"})
    labels.append(f"Controller fixture {template}: ({x}, 150)")
for x, template in ((164, "Indicator.Folktails"), (166, "Lantern.Folktails")):
    take(x, 150, 1, 1, template)
    components = {"Indicator": {}, "Automatable": {"Input": station_id}} if x == 164 else {}
    fixture = entity(template, x, 150, G, {**cost(("Log", 1)), **components})
    logic(fixture, "green light during daytime, red otherwise; indicator replication locks color control",
          [(hours(6, 18), {"color": "00ff00"})], {"color": "ff0000"})

# ---- The mechanical pump and the two showers the user built in the lab (01h17m autosave) ------------------------
# MechanicalPump.Folktails 3 x 3 turned Cw90 at (150, 107): x 150-152, y 105-107, over the side channels.
for x in range(150, 153):
    for y in range(CANAL + 5, CANAL + 8):
        take(x, y, 1, 1, "mechanical pump")
labels.append("Mechanical pump: x 150-152, y 105-107 (unpowered: its power met stays 0)")
pump2 = entity("MechanicalPump.Folktails", 150, CANAL + 7, G, {
    **cost(("Gear", 50), ("TreatedPlank", 15)),
    "WaterMover": {"CleanWaterMovement": True, "ContaminatedWaterMovement": True, "FlowRate": 0.0},
    "WaterInput": {"CleanWaterAmount": 0.0, "ContaminatedWaterAmount": 0.0},
    "WaterInputPipeCoordinates": {"DepthLimit": 3, "UseDepthLimit": False}})
pump2["Components"]["BlockObject"]["Orientation"] = "Cw90"
logic(pump2,
      "1) the water past it (outlet) deeper than 1 m -> pause; 2) badtide -> clean water only; 3) power met < 100 % "
      "-> pipe depth 1 m; 4) 6:00-18:00 -> flow 0.50; otherwise both fluids, flow 0.25, pipe as deep as it reaches",
      [(measure("OutletDepth", "", False, 1.0), {"works": "pause"}),
       (season(BADTIDE), {"pumpfluid": "water"}),
       (measure("PowerMet", "", True, 100), {"pumpdepth": "1"}),
       (hours(6, 18), {"pumpflow": "0.50"})],
      {"works": "work", "pumpfluid": "both", "pumpflow": "0.25", "pumpdepth": "none"})
for x in (132, 149):
    # Shower.Folktails 1 x 2 turned Cw180: (x, 101-102), the intake over the canal; entrance (x, 103).
    take(x, CANAL + 1, 1, 2, "shower")
    shower = entity("Shower.Folktails", x, CANAL + 2, G, {
        **cost(("Log", 10), ("Plank", 1)),
        "WaterInput": {"CleanWaterAmount": 0.0, "ContaminatedWaterAmount": 0.0},
        "AttractionLoadRate": {"MaxLoad": [0] * 24, "ActualLoad": [0] * 24},
        "WaterInputPipeCoordinates": {"DepthLimit": 3, "UseDepthLimit": False}})
    shower["Components"]["BlockObject"]["Orientation"] = "Cw180"
    labels.append(f"  Shower: ({x}, {CANAL + 1}-{CANAL + 2}), entrance ({x}, {CANAL + 3})")
    logic(shower, "open while fewer than 80 % of the district's beavers have wet fur met, never in drought or when "
                  "the water at its intake is over 5 % badwater",
          [(ALL(measure("DistrictNeed", "WetFur", True, 80), NONE(season(DROUGHT)),
                measure("WaterContamination", "", True, 5)), {"works": "work"})],
          {"works": "pause"})
for y in range(CANAL + 3, ROAD2):
    path(149, y)
path(132, CANAL + 3)
path(132, CANAL + 4)

# ---- Badwater dome (the water source regulator) on a badwater source, in its own pit far from everything --------
PIT = 60
for x in range(PIT, PIT + 9):
    for y in range(PIT, PIT + 9):
        H[x][y] = FLOOR
        occupied.add((x, y))
entity("BadwaterSource", PIT + 3, PIT + 3, FLOOR, {
    "WaterSource": {"SpecifiedStrength": 1.0, "CurrentStrength": 1.0},
    "TimeActivatedComponent": {"IsEnabled": False, "CyclesUntilCountdownActivation": 5,
                               "DaysUntilActivation": 10.0, "DaysPassed": 0.0}})
# Same level as the source: the game looks for it at the dome's own foundation tiles (UnderstructureFinder).
logic(entity("BadwaterDome.Folktails", PIT + 3, PIT + 3, FLOOR,
             {**cost(("Log", 20), ("Plank", 20)), "WaterSourceRegulator": {"RegulatorState": "Closed"}}),
      "open 12:00-12:30 and during badtide, closed otherwise (watch the pit fill a little at noon)",
      [(ANY(hours(12, 12.5), season(BADTIDE)), {"regulator": "open"})], {"regulator": "closed"})
labels.append(f"Badwater dome on a badwater source: x {PIT + 3}-{PIT + 5}, y {PIT + 3}-{PIT + 5}, in a 9 x 9 pit "
              f"(x {PIT}-{PIT + 8}, y {PIT}-{PIT + 8})")

newest()
stress()
finish(folktails_district_centre)
