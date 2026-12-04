"""Builds an interactive page from the building models written by the dev-panel tool
"Beaver Breeze: dump building models" (one OBJ per building, one group per model part).

Usage: python tools/model_viewer.py <dump folder> <out folder>
  The dump folder is %USERPROFILE%/AppData/LocalLow/Mechanistry/Timberborn/BeaverBreeze_models.
  Writes <out>/index.html and <out>/models.json.
  For the air resistance layer, also write <out>/airshape.json with the C# report (the game's own code):
    BREEZE_MODELS=<out>/models.json BREEZE_AIRSHAPE_OUT=<out>/airshape.json       dotnet test tests/BeaverBreeze.Tests --filter FullyQualifiedName~BuildingAirShapeReport

A part whose mesh holds pieces stacked on each other (the windmill's box and tower legs are one mesh) is cut
where its pieces stack on each other, so each can be hidden on its own.
"""
import json
import os
import sys

STEP = 0.01  # tiles: heights tried as cuts
OVERLAP = 0.05  # tiles one piece may sink into the one below it
MIN_PIECE = 4  # triangles on each side of a cut


def load(path):
    verts, groups, order, inactive, size, current = [], {}, [], set(), [1, 1, 1], None
    for line in open(path, encoding="utf-8"):
        p = line.split()
        if not p:
            continue
        if p[0] == "#" and len(p) >= 5 and p[1] == "size":
            size = [int(p[2]), int(p[3]), int(p[4])]
        elif p[0] == "#" and len(p) >= 3 and p[1] == "inactive":
            inactive.add(" ".join(p[2:]))
        elif p[0] == "g":
            current = " ".join(p[1:])
            if current not in groups:
                groups[current] = []
                order.append(current)
        elif p[0] == "v":
            verts.append(tuple(float(x) for x in p[1:4]))
        elif p[0] == "f" and current is not None:
            groups[current].append(tuple(int(i.split("/")[0]) - 1 for i in p[1:4]))
    return verts, groups, order, inactive, size


def components(verts, faces):
    """Groups triangles into connected pieces (vertices at the same position count as shared)."""
    key = {}
    parent = list(range(len(faces)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for fi, f in enumerate(faces):
        for i in f:
            k = tuple(round(c, 4) for c in verts[i])
            if k in key:
                ra, rb = find(fi), find(key[k])
                if ra != rb:
                    parent[ra] = rb
            else:
                key[k] = fi
    groups = {}
    for fi in range(len(faces)):
        groups.setdefault(find(fi), []).append(faces[fi])
    out = []
    for fs in groups.values():
        ys = [verts[i][1] for f in fs for i in f]
        out.append((min(ys), max(ys), fs))
    return out


def split_by_height(verts, faces):
    """Cuts a mesh at heights where its connected pieces stack on each other, so the windmill's box and the
    tower legs standing in it come apart. A height h is a cut if every piece lies below it or above it,
    allowing OVERLAP of sinking in (the legs reach 4 cm into the box). One cut per run of such heights, at
    the run's middle; each piece goes to the side holding its middle. Returns [lo, hi, faces] bottom up."""
    comps = components(verts, faces)
    lo_all = min(c[0] for c in comps)
    hi_all = max(c[1] for c in comps)
    steps = int((hi_all - lo_all) / STEP)

    def splits(h):
        below = above = 0
        for lo, hi, fs in comps:
            if hi <= h + OVERLAP and (lo + hi) / 2 < h:
                below += len(fs)
            elif lo >= h - OVERLAP and (lo + hi) / 2 >= h:
                above += len(fs)
            else:
                return False
        return below >= MIN_PIECE and above >= MIN_PIECE

    cuts, run = [], []
    for k in range(1, steps):
        h = lo_all + k * STEP
        if splits(h):
            run.append(h)
        elif run:
            cuts.append((run[0] + run[-1]) / 2)
            run = []
    if run:
        cuts.append((run[0] + run[-1]) / 2)
    pieces = [[1e9, -1e9, []] for _ in range(len(cuts) + 1)]
    for lo, hi, fs in comps:
        mid = (lo + hi) / 2
        n = sum(1 for c in cuts if mid >= c)
        pieces[n][0] = min(pieces[n][0], lo)
        pieces[n][1] = max(pieces[n][1], hi)
        pieces[n][2].extend(fs)
    return [p for p in pieces if p[2]]


def building(path):
    verts, groups, order, inactive, size = load(path)
    out_verts, index, parts = [], {}, []

    def vid(i):
        if i not in index:
            index[i] = len(out_verts)
            out_verts.append(verts[i])
        return index[i]

    for name in order:
        faces = groups[name]
        if not faces:
            continue
        pieces = split_by_height(verts, faces)
        for lo, hi, pf in pieces:
            label = name if len(pieces) == 1 else f"{name} @ {lo:.2f}-{hi:.2f}"
            tris = [vid(i) for f in pf for i in f]
            parts.append({"name": label, "path": name, "off": name in inactive,
                          "y": [round(lo, 3), round(hi, 3)], "t": tris})
    flat = [round(c, 3) for v in out_verts for c in v]
    return {"size": size, "v": flat, "parts": parts}


def main():
    src, dst = sys.argv[1], sys.argv[2]
    os.makedirs(dst, exist_ok=True)
    models = {}
    for fn in sorted(os.listdir(src)):
        if fn.endswith(".obj"):
            models[fn[:-4]] = building(os.path.join(src, fn))
    with open(os.path.join(dst, "models.json"), "w", encoding="utf-8") as f:
        json.dump(models, f, separators=(",", ":"))
    html = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "model_viewer.html"), encoding="utf-8").read()
    with open(os.path.join(dst, "index.html"), "w", encoding="utf-8") as f:
        f.write(html)
    parts = sum(len(m["parts"]) for m in models.values())
    print(f"{len(models)} buildings, {parts} parts -> {dst}")


if __name__ == "__main__":
    main()
