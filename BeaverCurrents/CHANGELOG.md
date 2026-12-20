# Changelog

## 1.6.0 (2026-12-19)
- New setting "Realistic spillways" (on by default in new games): water has to pile up to get over a ledge, a levee, a dam or a
  floodgate, as much as it would in real life (about 0.7 m at 1 m³/s per tile of width), so lakes rise and fall with
  the river and a wider spillway holds them lower. Water under bridges, in caves and under pressure keeps the game's
  rules. Games saved before 1.6.0 keep the game's water: turn it on in their settings (lakes will rise, so check your banks).
- The water readout at the mouse shows the pressure of water in a full tunnel or pipe: how far above the ceiling it
  would stand.
- "Realistic power" for water wheels is now off by default (it was on): wheels use the game's power rule until you
  turn it on. Games saved with it on keep it; others now start without it.
- Spray and mist at the foot of waterfalls: ledges, dams and floodgates. More with more water and a higher drop,
  tinted for badwater. New "Effects" settings: "Waterfall spray" (on) and "Spray amount (%)".

## 1.5.0 (2026-12-12)
- Fixed: momentum and roughness didn't work in the map editor, which ran the game's water.
- The water overlay and its readout work in the map editor too.
- Saving a map in the editor stores its water settings (Roughness, Momentum and the two "Water at the start"
  settings), and a new game on it starts with them instead of your main menu's. Maps without them, and games already
  saved, are unchanged.

## 1.4.0 (2026-12-11)
- One "Roughness" setting for the river bed, banks, walls and ceilings (it was "Bed roughness" and "Wall
  roughness"). A save keeps its bed roughness for all of them; its old wall roughness is no longer used.
- Water touching a solid ceiling now feels its drag. Open water, and water that doesn't reach the ceiling, feel none.
- Fixed: in water under pressure (full tunnels and pipes), bed and wall friction was 8x too strong, so they now
  carry more water. Wheel drag there is scaled the same way.

## 1.3.0 (2026-12-10)
- New settings "Water at the start" (0-100%) and "Full strength on day" (2-150, or Never): the map's water sources,
  clean and badwater, start weaker and grow evenly to their full strength, so you can build before the rivers run
  at full force. Off by default (100%). Drought and badtide still apply on top; drilled underground sources aren't
  affected.
- A message the first time a save is played with the mod: some maps may need these settings or "Momentum" lowered.
  "Don't show again" hides it for every save.

## 1.2.1 (2026-12-09)
- Sideways momentum mixing now uses only the water span shared by neighbouring channels and changes the net
  flow once. It no longer creates opposing outflows or transfers momentum through a wall between water levels.
- Water wheels calculate resistance separately for each lane across their width, so a faster lane is held back
  more than a slower one. Water below the wheel's minimum operating flow gives neither power nor drag.
- A stopped or blocked wheel no longer counts as available power when its network sets wheel demand.
- The contamination overlay classifies still water using the game's balanced flows; its dots and rings use
  fewer mesh vertices.
- Wall friction counts all the open water beside a channel: a solid band with water above and below it
  is no longer taken for a wall as high as the water.
- A current spreads into perfectly still water beside it too (it skipped water whose flow was exactly 0).
- A waterfall's push fades out smoothly as the pool below rises to its lip, instead of stopping at once.
- The contamination overlay no longer marks water as stuck beside layered water (under a platform, in a cave):
  the flows into the upper layer weren't seen.
- Water wheels stacked at different heights over the same tiles each slow their own water; the drag no longer
  moves to the level of the wheel built last.

## 1.2.0 (2026-12-09)
- Water momentum mixes sideways: a fast current drags the still water beside it along and slows down itself.
- Waterfalls carry their momentum on: the water at the foot of a fall shoots onward. A fall into deep water that
  covers its ledge carries none, so a still pond no longer spins into a whirlpool.
- Momentum follows the flows the game actually accepted, so it stays steady next to dams, gates and shallow water.
- Wall roughness: banks and walls beside the water slow it too (setting "Wall roughness", default 0.025).
- Water wheels close together add up their drag instead of the last one overwriting the others.
- New overlay modes: water power (what a wheel would make on each tile), contamination (it also marks still water)
  and momentum (where it carries the current on or holds it back).
- One overlay button that cycles through the modes, with new icons.
- While the overlay is shown, pointing at the water shows its depth, flow, speed, water power and contamination,
  and in the momentum mode what momentum does there.

## 1.1.1 (2026-12-07)
- The wheel panel's slider is named "Minimum output", like the global setting.

## 1.1.0 (2026-12-07)
- Water wheels give only the power their network uses (all of it while a battery charges), and hold the water
  back only by that much.
- A minimum torque per wheel, set in the wheel's panel.
- The wheel's tooltip gives its power in plain hp.

## 1.0.0 (2026-12-06)
- Water keeps its momentum: jets cross lakes and bends throw the current to the outer bank.
- River bed friction (Manning): the bed slows shallow water, with a roughness setting.
- Water wheels draw their power from the current and slow the stream they turn in (Betz head loss), with a
  realistic power rule, a torque limit and a loading setting; full power at 2.5 m/s.
- Water overlays for the current and the depth (key J or the button at the top right).
