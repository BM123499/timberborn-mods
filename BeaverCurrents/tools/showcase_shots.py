"""The CurrentsShowcase's camera shots: one save per shot, each opening on its subject at midday.

Usage: python showcase_shots.py <settled.timber> [out folder]
Takes a showcase save that has run until the water settled and writes a copy per shot (default: next to it),
changing only the camera and the time of day. make_currents_showcase.py uses the same list.
"""
import json
import os
import sys
import zipfile
from datetime import datetime

G = 4  # the showcase's ground height
MIDDAY = 0.4  # DayNightCycle.DayProgress

# Camera: Target (map x, height, map y); HorizontalAngle 0 looks toward +y, 90 toward +x, 270 toward -x;
# VerticalAngle is the tilt down; a lower ZoomLevel is closer.
# The overlay button cycles flow, depth, contamination, power, momentum (J shows it, Shift+J the next mode).
SHOTS = [
    ("0 Overview", (160.0, G, 160.0), 6.0, 0.0, 56.0),
    ("1 Waterfall and lake (Shift+J depth, J flow)", (84.0, G, 170.0), 5.0, 270.0, 50.0),
    ("2 Mill race and wheels (J flow, Shift+J depth)", (160.0, G, 161.0), 4.0, 0.0, 45.0),
    ("3 Weir and floodgate", (152.0, G, 166.0), 4.5, 300.0, 50.0),
    ("4 Water power at the mill (overlay - power)", (165.0, G, 163.0), 4.0, 0.0, 60.0),
    ("5 Waterfall momentum (overlay - momentum)", (80.0, G, 170.0), 5.0, 90.0, 55.0),
    ("6 Badwater stream and side bay (overlay - contamination)", (222.0, G, 182.0), 5.0, 0.0, 55.0),
    ("7 Eddy in the side bay (overlay - momentum, flow)", (233.0, G, 184.0), 3.5, 0.0, 65.0),
]


def write_shots(world, files, out_dir):
    s = world["Singletons"]
    s["DayNightCycle"]["DayProgress"] = MIDDAY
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


if __name__ == "__main__":
    src = sys.argv[1]
    out = sys.argv[2] if len(sys.argv) > 2 else (os.path.dirname(src) or ".")
    with zipfile.ZipFile(src) as z:
        files = {n: z.read(n) for n in z.namelist()}
    write_shots(json.loads(files["world.json"]), files, out)
