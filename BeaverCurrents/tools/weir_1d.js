// Prototype of a weir rule on one row of game water (same face rule and apply step as game_water_1d.js), with any floors.
// `node tools/weir_1d.js`
//
// The rule: where a face crosses an edge (the two floors differ, or it enters a gate or dam with a part-metre top), its
// flow is at most what a real broad crest passes, q = 1.7 H^1.5, H = the water's head above the edge (depth over it plus velocity head, at most half of it, so
// H = the depth alone gives critical flow). Drowned from below: nothing changes while the far side stands less than 0.8
// of the head above the edge (a broad crest's modular limit); above that the limit lets go, gone when the two sides are level,
// and the game's own rule takes over. "The head" there is at least what the current flow needs over a free edge, or a
// lake that once dropped to the water on the sill would count itself as drowned for ever. (Closing toward zero instead, as Villemonte's factor does, swung by metres.)
// The limit is approached, not jumped to: a flow that follows the depth a substep late overshoots (lakes swung by
// metres from 2 m3/s), so it moves by 1 / (1 + dt dq/dh) of the way each substep.
const DT = 0.3, FF = 2.25 * DT, KEEP = 0.999, BAL = 0.8, SPILL = 0.1, G = 9.81;
// Backwater a broad crest ignores, as a share of the head. Must be above critical depth's 2/3: the water standing on a
// sill is the backwater of the face that climbs onto it.
const MODULAR = 0.8;

function weirCap(headDepth, q, depth, tail) {
  if (headDepth <= 0) return 0;
  const v = depth > 0 ? q / depth : 0;
  const H = headDepth + Math.min(v * v / (2 * G), 0.5 * headDepth);
  const drowned = Math.min(1, Math.max(0, (tail / Math.max(headDepth, (q / 1.7) ** (2 / 3)) - MODULAR) / (1 - MODULAR)));
  const limit = 1.7 * H ** 1.5 / Math.max(1e-6, 1 - drowned * drowned);
  const damping = 1 + DT * 1.5 * limit / headDepth;
  return q + (limit - q) / damping;
}

// floor: one per tile; water leaves the last tile into a sink at floor 0 (the map edge). One source on tile 0.
// gates: { tile: top above that tile's floor, m } (the game's height limit: the Dam is 0.65).
function make(floor, source, weir, gates = {}) {
  const n = floor.length;
  return { n, floor: [...floor, 0], d: new Array(n + 1).fill(0), out: Array.from({ length: n + 1 }, () => [0, 0]),
           old: new Array(n + 1).fill(0), source, weir, gates };
}

// The game's face rule (OutflowsUpdateTask.GetOutflow, open water) with the weir limit on top.
function faceFlow(s, i, k, j) {
  const { floor, d, out } = s;
  let head = floor[i] + d[i] - floor[j] - d[j];
  let carried = out[i][k] * KEEP;
  const gate = s.gates[j];
  if (gate !== undefined) {
    carried *= 0.995;
    const above = floor[i] + d[i] - floor[j];
    if (above < gate) {
      // Hard dam: no push, the carried flow dies out.
      const smoothing = Math.min(2, Math.max(0.5, 1 - (d[i] - s.old[i]) * 2.25));
      return carried - 0.02 * Math.min(1, Math.max(0, Math.min(1, (gate - above) / 0.1) * smoothing));
    }
    if (above - gate < 0.1 && head > 0) head *= (above - gate) / 0.1;
  } else if (d[j] === 0 && floor[i] === floor[j]) {
    head -= SPILL;
  }
  let q = carried + FF * head;
  if (s.weir && (floor[i] !== floor[j] || gate !== undefined)) {
    const crest = gate !== undefined ? floor[j] + gate : Math.max(floor[i], floor[j]);
    q = Math.min(q, weirCap(floor[i] + d[i] - crest, out[i][k], d[i], floor[j] + d[j] - crest));
  }
  return q;
}

function substep(s) {
  const { n, floor, d, out } = s;
  const flows = [];
  for (let i = 0; i < n; i++) {
    const f = [0, 0];
    if (d[i] > 0) {
      for (const [k, j] of [[0, i - 1], [1, i + 1]]) {
        if (j < 0 || floor[j] >= floor[i] + d[i]) continue;
        const q = faceFlow(s, i, k, j);
        if (q > 0) f[k] = q;
      }
      const r = d[i] / ((f[0] + f[1]) * DT);
      if (r < 1) { f[0] *= r; f[1] *= r; }
    }
    flows[i] = f;
  }
  flows[n] = [0, 0];
  const nd = d.slice();
  for (let i = 0; i < n; i++) {
    const inL = i > 0 ? flows[i - 1][1] : 0, inR = flows[i + 1][0];
    out[i][0] = Math.max(0, flows[i][0] - inL * BAL);
    out[i][1] = Math.max(0, flows[i][1] - inR * BAL);
    const evaporation = d[i] < 0.02 ? 0.001 : 0.0001;
    nd[i] = Math.max(0, d[i] + (inL - flows[i][0] + inR - flows[i][1] - evaporation) * DT);
  }
  nd[0] += DT * s.source;
  s.old = d;
  s.d = nd;
  s.flow = flows;
}

function run(s, seconds) {
  for (let t = 0; t < seconds / DT; t++) substep(s);
  return s;
}

// Range of a value over the next `count` substeps: 0 = a true steady state, not a limit cycle.
function swing(s, value, count = 200) {
  let lo = Infinity, hi = -Infinity;
  for (let t = 0; t < count; t++) {
    substep(s);
    lo = Math.min(lo, value(s));
    hi = Math.max(hi, value(s));
  }
  return hi - lo;
}

module.exports = { make, run, substep, faceFlow, weirCap, DT };

if (require.main === module) {
  const N = 100, CREST = 50;
  const floors = (at) => Array.from({ length: N }, (_, i) => at(i));
  const FLOWS = [0.25, 0.5, 1, 2, 4];
  const cases = [
    // [name, floors, edge tile, [label, tile] to read, gates, height of the edge above floor 1]
    ['Channel to a ledge', floors(() => 1), N - 1,
      [['brink', 99], ['3 back', 96], ['10 back', 89], ['30 back', 69]]],
    ['Lake behind a 1 m sill', floors((i) => i === CREST ? 2 : 1), CREST,
      [['on the sill', CREST], ['lake, above sill', CREST - 5]]],
    ['Sill drowned by an equal sill', floors((i) => i === CREST || i === 80 ? 2 : 1), CREST,
      [['lake, above sill', CREST - 5], ['below, above sill', CREST + 5]]],
    ['Sill drowned by a 1 m higher sill', floors((i) => i === CREST ? 2 : i === 80 ? 3 : 1), CREST,
      [['lake, above sill', CREST - 5], ['below, above sill', CREST + 5]]],
    ['Lake behind a Dam (0.65 m)', floors(() => 1), CREST - 1,
      [['on the dam', CREST], ['lake, above top', CREST - 5]], { [CREST]: 0.65 }, 0.65],
    ['Lake behind a floodgate at 1.5 m', floors((i) => i === CREST ? 2 : 1), CREST - 1,
      [['on the gate', CREST], ['lake, above top', CREST - 5]], { [CREST]: 0.5 }, 1.5],
    ['Dam drowned by an equal Dam', floors(() => 1), CREST - 1,
      [['lake, above top', CREST - 5], ['below, above top', CREST + 5]], { [CREST]: 0.65, 80: 0.65 }, 0.65],
  ];
  for (const [name, floor, edge, reads, gates = {}, top = 1] of cases) {
    console.log(`\n${name}`);
    console.log(['q', 'rule', ...reads.map((r) => r[0]), 'flow at edge', 'swing (depth, flow)'].join(' | '));
    for (const q of FLOWS) {
      for (const weir of [false, true]) {
        const s = run(make(floor, q, weir, gates), 7200);
        const values = reads.map(([label, i]) =>
          (s.d[i] - (/above (sill|top)/.test(label) ? 1 + top - floor[i] : 0)).toFixed(2));
        const flow = s.flow[edge][1].toFixed(3);
        const dSwing = swing(s, (w) => w.d[edge]).toFixed(3), qSwing = swing(s, (w) => w.flow[edge][1]).toFixed(3);
        console.log([q, weir ? 'weir' : 'game', ...values, flow, `${dSwing}, ${qSwing}`].join(' | '));
      }
    }
    console.log('theory, free: critical depth ' + FLOWS.map((q) => ((q * q / G) ** (1 / 3)).toFixed(2)).join(' ')
      + ', still head ' + FLOWS.map((q) => ((q / 1.7) ** (2 / 3)).toFixed(2)).join(' '));
  }

  // The answer must not depend on how the lake got there, nor the lake's length.
  console.log('\nLake behind a 1 m sill, other histories: depth above the sill');
  const sill = floors((i) => i === CREST ? 2 : 1);
  for (const q of [0.25, 1]) {
    const s = run(make(sill, 4, true), 3600);
    s.source = q;
    console.log(`after a flood of 4, q ${q}: ${(run(s, 14400).d[CREST - 5] - 1).toFixed(2)}`);
  }
  const full = make(sill, 1, true);
  full.d = full.d.map((_, i) => i <= CREST ? 3 - full.floor[i] : i < N ? 0.5 : 0);
  console.log(`starting 2 m deep, q 1: ${(run(full, 14400).d[CREST - 5] - 1).toFixed(2)}`);
  for (const len of [20, 200]) {
    const s = make(Array.from({ length: len + 20 }, (_, i) => i === len ? 2 : 1), 0.5, true);
    const first = run(s, 14400).d[len - 5] - 1;
    s.source = 2;
    console.log(`lake ${len} tiles long, q 0.5 then 2: ${first.toFixed(2)} ${(run(s, 14400).d[len - 5] - 1).toFixed(2)}`);
  }
}
