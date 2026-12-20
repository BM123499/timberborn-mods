# Badwater across a current (shelved)

The mod's turbulent mixing of contamination, removed after the in-game test showed the game already spreads
badwater across a river 5-10x faster than real water (see CLAUDE.md, "Badwater across a current"). Not built.

- `ContaminationMixing.cs`, `ContaminationMixingPatch.cs`, `ContaminationMixingTests.cs`: the removed code (it also
  needs `WaterMomentumState.AllowsAxis` / `LimitedDirections`, removed with it; see commit 3f952fe).
- `simcore.js`: a 2D copy of the game's water with the mod's momentum (the scratch simulator behind the docs pages).
- `proto3.js`: the game's contamination step as it really runs (edges with tiny sideways flows spread), the removed
  mixing, and the "realistic option" (the game's spreading off where the water moves faster than V0, turbulence
  only). `node proto3.js [merge|river|lake] [game,mod,opt3] [V0]`; `IN=1.4` runs the merge at ~1 m/s like the
  in-game test; `DUMP=1` writes the fields, `python render.py <scene>` draws them in the overlay's colours.
- `contam_proto.js`, `contam_jet.js`: the first prototype. It skips edges with exactly zero flow, so the game's
  rule never spreads across a straight channel there: wrong for the real game, kept for the record.
- `density.js`: badwater heavier than water (docs/improvements.md, item 11). `node density.js [lake|tanks|river|zigzag|dam|hole|map2d|all_bad]`.
