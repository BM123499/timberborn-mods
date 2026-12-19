"""Writes the fan's, the chimney's and the scrubber's game models from their design pages (design/fan-chimney and
design/scrubber, design A of each), read through headless Edge: python tools/make_building_models.py

Model axes: x = grid x, y = height, z = grid y, from the tile's corner; the design's z is mirrored, which keeps
the building looking as it does in the browser, its front (+z there) toward the game's front (-z).
Objects the page names "#..." become model nodes of their own, so the game can move them (Buildings/FanAnimator)."""
import http.server, json, math, struct, subprocess, tempfile, threading, zlib
from pathlib import Path
import numpy as np

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / 'mod/Data/Buildings/BeaverBreeze'
EDGE = r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
UV_PER_TILE = 0.4  # plaster and metal: texture per tile, less on a face too large to stay within its area

# The design's palette names -> the game's materials. No stone among the game's building materials: plaster.
MATERIALS = {
    'Folktails': {'wood': 'BaseWood_LightBrown', 'wood2': 'BaseWood_LightBrown', 'frame': 'BaseWood_Brown',
                  'metal': 'BaseMetal', 'dark': 'BaseMetal', 'accent': 'BaseWood_LightBrown',
                  'blade': 'BaseWood_LightBrown', 'stone': 'Plaster_White', 'stone2': 'Plaster_White',
                  'panel': 'BaseWood_LightBrown#panel', 'post': 'BaseWood_Brown#post', 'hub': 'BaseWood_White#hub',
                  'coal': 'BaseMetal', 'moss': 'BaseWood_LightBrown'},
    'IronTeeth': {'wood': 'Plaster_White', 'wood2': 'Plaster_White', 'frame': 'BaseMetal',
                  'metal': 'BaseMetal', 'dark': 'BaseMetal', 'accent': 'BaseWood_Grey',
                  'blade': 'BaseWood_Grey', 'stone': 'Plaster_White', 'stone2': 'Plaster_White',
                  'panel': 'Plaster_White', 'post': 'BaseMetal', 'hub': 'BaseWood_Grey#hub',
                  'coal': 'BaseMetal', 'moss': 'Plaster_White'},
}
# How the game's textures are laid out (uv, from the bottom left):
# BaseWood_*: a sheet of separate boards, not a repeating wood. Its lower left quarter holds 8 whole planks side
# by side, so each face of a board takes one of them, along its length.
PLANKS, PLANK_WIDTH, PLANK_TOP, PLANK_EDGE = 8, 1 / 16, 0.495, 0.004
# The windmill box's own areas (named after a material's #): straight planks for its panels and its frame, and the
# end grain with a hole for its shaft sockets. (first plank's left, width, count, bottom, top)
STRAIGHT = {'panel': (0.5, 1 / 16, 4, 0.257, 0.494), 'post': (0.5, 1 / 16, 4, 0.51, 0.99)}
HUB = (0.505, 0.128, 0.618, 0.247)
# The area each other material's faces stay in: plaster repeats all over; the metal sheet's plain plate is its
# upper left quarter, the rest is ribs and patterns.
AREAS = {'Plaster_White': (0.01, 0.01, 0.99, 0.99), 'BaseMetal': (0.01, 0.51, 0.49, 0.99)}
# name -> (the design page, the design's function, footprint in model axes)
BUILDINGS = {'Fan': ('design/fan-chimney/index.html', 'fans["A · Ducted drum"]', (1, 2, 1)),
             'Chimney': ('design/fan-chimney/index.html', 'chimneys["A · Stone and bands"]', (1, 6, 1)),
             'Scrubber': ('design/scrubber/index.html', 'designs["A · Filter block"]', (1, 2, 1))}

DUMP = """
;{
const result = {};
for (const [faction, palette] of [["Folktails", 0], ["IronTeeth", 1]]) {
  for (const [building, make] of [%s]) {
    P = PALETTES[palette]; if (typeof aim !== "undefined") aim = 0;
    const g = new THREE.Group(); make(g); g.updateMatrixWorld(true);
    const nodes = [["", -1, [0, 0, 0]]], index = new Map([[g, 0]]), meshes = [], p = new THREE.Vector3();
    g.traverse(o => {
      if (o !== g && o.name.startsWith("#")) {
        let up = o.parent; while (!index.has(up)) up = up.parent;
        index.set(o, nodes.length);
        nodes.push([o.name, index.get(up), o.getWorldPosition(new THREE.Vector3()).toArray()]);
      }
      if (!o.isMesh || o.material.transparent) return;  // smoke is the game's own
      let owner = o; while (!index.has(owner)) owner = owner.parent;
      const geo = o.geometry.index ? o.geometry.toNonIndexed() : o.geometry, a = geo.attributes.position, v = [];
      for (let i = 0; i < a.count; i++) { p.fromBufferAttribute(a, i).applyMatrix4(o.matrixWorld); v.push(p.x, p.y, p.z); }
      const colour = Object.keys(P).find(k => P[k] === o.material.color.getHex());
      meshes.push([index.get(owner), colour, v]);
    });
    result[building + "." + faction] = {nodes, meshes};
  }
}
fetch('/export', { method: 'POST', body: JSON.stringify(result) });
}
"""


def dump(page_path):
    return DUMP % ', '.join(f'["{name}", {make}]' for name, (path, make, _) in BUILDINGS.items() if path == page_path)


def run_page(page):
    """What the page posts back. The page is served to headless Edge on this computer only."""
    got, posted = [], threading.Event()

    class Serve(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            self.send_response(200)
            self.send_header('Content-Type', 'text/html; charset=utf-8')
            self.end_headers()
            self.wfile.write(page.encode('utf-8'))

        def do_POST(self):
            got.append(self.rfile.read(int(self.headers['Content-Length'])).decode('utf-8'))
            self.send_response(204)
            self.end_headers()
            posted.set()

        def log_message(self, *args):
            pass

    with http.server.ThreadingHTTPServer(('127.0.0.1', 0), Serve) as server, \
            tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        subprocess.run([EDGE, '--headless=new', '--use-angle=swiftshader', '--enable-unsafe-swiftshader',
                        '--virtual-time-budget=4000', f'--user-data-dir={tmp}/profile', f'--screenshot={tmp}/page.png',
                        f'http://127.0.0.1:{server.server_port}/'], capture_output=True, timeout=120)
        done = posted.wait(90)
        server.shutdown()
    assert done, 'the page did not export (is three.js reachable?)'
    return json.loads(got[0])


sub = lambda a, b: (a[0] - b[0], a[1] - b[1], a[2] - b[2])
dot = lambda a, b: a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
cross = lambda a, b: (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
to_model = lambda p: (p[0] + 0.5, p[1], 0.5 - p[2])


# ---- Timbermesh: zlib-wrapped protobuf, as Timberborn.TimbermeshDTO reads it ----

def varint(n):
    n &= (1 << 64) - 1
    out = bytearray()
    while True:
        out.append(n & 127 | (128 if n > 127 else 0))
        n >>= 7
        if not n:
            return bytes(out)


field_int = lambda f, n: varint(f << 3) + varint(n)
field_bytes = lambda f, b: varint(f << 3 | 2) + varint(len(b)) + b
floats = lambda f, values: field_bytes(f, b''.join(varint((i + 1) << 3 | 5) + struct.pack('<f', v)
                                                    for i, v in enumerate(values)))


def prop(name, dim, rows):
    data = struct.pack('<%df' % (len(rows) * dim), *[x for r in rows for x in r])
    return field_bytes(7, field_bytes(1, name.encode()) + field_int(2, 4) + field_int(3, dim) + field_bytes(4, data))


def face_uvs(material, n, points):
    """uv for the corners of one flat face, and the directions u and v run in the model. points: (count, 3)."""
    n = np.array(n)
    up = np.array((0.0, 0.0, 1.0) if abs(n[1]) > 0.9 else (0.0, 1.0, 0.0))
    v = up - n * np.dot(up, n)
    v /= np.linalg.norm(v)
    u = np.cross(v, n)
    flat = np.array([points @ u, points @ v]).T
    centre = points.mean(0)
    pick = int(abs(math.sin(float(centre @ (12.99, 78.23, 37.72)))) * 43758.5)  # the same face, the same texture
    name = material.split('.')[0]
    area = material.partition('#')[2]
    if area == 'hub':  # the whole circle on the socket's face
        low, size = flat.min(0), np.maximum(np.ptp(flat, axis=0), 1e-6)
        u0, v0, u1, v1 = HUB
        uv = np.array((u0, v0)) + (flat - low) / size * (u1 - u0, v1 - v0)
    elif name.startswith('BaseWood'):
        # v along the face's long side, whichever way it lies (a blade, a rail); upright if it is about square.
        spread, axes = np.linalg.eigh(np.cov((flat - flat.mean(0)).T, bias=True))
        if spread[1] > 1.3 * spread[0]:
            a, b = axes[:, 1]
            u, v = b * u - a * v, a * u + b * v
            flat = np.array([points @ u, points @ v]).T
        low, size = flat.min(0), np.maximum(np.ptp(flat, axis=0), 1e-6)
        where = (flat - low) / size
        first, width, count, bottom, top = STRAIGHT.get(area, (0, PLANK_WIDTH, PLANKS, 0, PLANK_TOP))
        left = first + (pick % count) * width + PLANK_EDGE
        uv = np.array((left, bottom + PLANK_EDGE)) + where * (width - 2 * PLANK_EDGE, top - bottom - 2 * PLANK_EDGE)
    else:
        u0, v0, u1, v1 = AREAS[name]
        low, size = flat.min(0), np.ptp(flat, axis=0)
        room = np.array((u1 - u0, v1 - v0))
        scale = min(UV_PER_TILE, *(room / np.maximum(size, 1e-6)))
        shift = np.array((pick % 97 / 97, pick % 89 / 89)) * (room - size * scale)
        uv = (u0, v0) + shift + (flat - low) * scale
    return uv, u, v


def surfaces(materials):
    """{material: [triangle]} -> {material: [(triangle, normal, uv of its corners, tangent)]}. Triangles of the
    same mesh in the same plane are one face and share its mapping."""
    out = {}
    for material, tris in materials.items():
        faces = {}
        for mesh, (a, b, c) in tris:
            n = cross(sub(b, a), sub(c, a))
            length = math.sqrt(dot(n, n))
            if length < 1e-9:
                continue
            n = (n[0] / length, n[1] / length, n[2] / length)
            key = (mesh, *(round(x, 2) for x in n), round(dot(n, a), 3))
            faces.setdefault(key, (n, []))[1].append((a, b, c))
        for n, face in faces.values():
            uv, u, v = face_uvs(material, n, np.array([p for t in face for p in t]))
            handed = 1.0 if np.dot(np.cross(n, u), v) > 0 else -1.0
            for i, triangle in enumerate(face):
                out.setdefault(material, []).append(
                    (triangle, n, [tuple(map(float, uv[3 * i + k])) for k in range(3)], (*map(float, u), handed)))
    return out


def mesh_node(parent, name, offset, pivot, materials):
    """A node at offset from its parent. pivot: its place in the model; materials: as surfaces() returns."""
    position, normal, tangent, uv, meshes = [], [], [], [], []
    for material, tris in materials.items():
        indices = []
        for triangle, n, corners, t in tris:
            for p, where in zip(triangle, corners):
                indices.append(len(position))
                position.append(sub(p, pivot))
                normal.append(n)
                tangent.append(t)
                uv.append(where)
        meshes.append(field_bytes(8, field_bytes(1, b''.join(varint(i) for i in indices))
                                  + field_bytes(2, material.partition('#')[0].encode())))
    node = (field_int(1, parent) + field_bytes(2, name.encode()) + floats(3, offset) + floats(4, (0, 0, 0, 1))
            + floats(5, (1, 1, 1)) + field_int(6, len(position)))
    node += prop('position', 3, position) + prop('normal', 3, normal) + prop('tangent', 4, tangent)
    node += prop('color', 4, [(1, 1, 1, 1)] * len(position)) + prop('uv0', 2, uv)
    return field_bytes(3, node + b''.join(meshes))


def write_model(building, faction, found, size):
    name = f'Breeze{building}.{faction}.Model'
    # The root node sits at the model's origin; the others turn about their place in the design.
    pivots = [(0, 0, 0)] + [to_model(world) for _, _, world in found['nodes'][1:]]
    materials = [{} for _ in pivots]
    points = []
    for mesh, (node, colour, v) in enumerate(found['meshes']):
        base, mark, area = MATERIALS[faction][colour].partition('#')
        material = f'{base}.{faction}{mark}{area}'
        for i in range(0, len(v), 9):
            a, b, c = (to_model(v[j:j + 3]) for j in (i, i + 3, i + 6))
            # Mirroring turns three.js's outward faces inward; the game shows cross(b - a, c - a).
            materials[node].setdefault(material, []).append((mesh, (a, c, b)))
            points += (a, b, c)
    low, high = [min(p[i] for p in points) for i in range(3)], [max(p[i] for p in points) for i in range(3)]
    print(name, len(points) // 3, 'triangles, bounds', [round(c, 3) for c in low], [round(c, 3) for c in high])
    assert all(c >= -0.05 for c in low) and all(h <= s + 0.05 for h, s in zip(high, size)), 'outside the footprint'
    mapped = [surfaces(m) for m in materials]
    model = field_int(1, 1) + field_bytes(2, name.encode())
    for i, (node_name, parent, _) in enumerate(found['nodes']):
        offset = sub(pivots[i], pivots[parent]) if parent >= 0 else (0, 0, 0)
        model += mesh_node(parent, node_name or name, offset, pivots[i], mapped[i])
    data = zlib.compress(model, 6)
    assert data[:2] == b'\x78\x9c'  # the header the game checks for
    (OUT / building / f'{name}.timbermesh').write_bytes(data)
    return mapped


def main():
    found = {}
    for path in dict.fromkeys(path for path, _, _ in BUILDINGS.values()):
        page = (ROOT / path).read_text(encoding='utf-8')
        end = page.rindex('</script>')
        found.update(run_page(page[:end] + dump(path) + page[end:]))
    return {(building, faction): write_model(building, faction, found[f'{building}.{faction}'], size)
            for building, (_, _, size) in BUILDINGS.items() for faction in MATERIALS}


if __name__ == '__main__':
    main()
