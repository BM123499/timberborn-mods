In the base game, water runs downhill but forgets where it was heading. Beaver Currents gives it momentum and friction with the river bed and banks, and makes water wheels take their power from the current itself.

![](https://images.steamusercontent.com/ugc/18007774236381534154/9A62BC54827269B1D0B7D99DB516FEF833CE4330/)

## Water momentum

- Moving water keeps moving. A jet from a channel shoots far out into a lake instead of spreading out at once.
- At a bend, the current is thrown against the outer bank and the inner bank stays still.
- A fast current drags the still water beside it along and slows down itself, so a side bay turns slowly in an eddy. Behind obstacles the water goes calm in a wake.
- Waterfalls carry their momentum on: the water at the foot of a fall shoots onward. A fall into deep water that covers its ledge carries none, so a still pond stays still.
- Realistic spillways (on by default in new games): water piles up over a ledge, a levee, a dam or a floodgate as in real life, about 0.7 m above the top for 1 m³/s per tile of width, so lakes rise and fall with the river. Waterfalls throw spray and mist at their foot, and the water readout shows the pressure in full tunnels and pipes.
- The setting runs from 0% (off) to 300%, and 100% is the default.

![](https://images.steamusercontent.com/ugc/13208582197946634414/98E3F97A54A2B8FE1390F98012E5D596C05D43DF/)

![](https://images.steamusercontent.com/ugc/9401410652773576100/CC29314C3D5A766B9DB99EC3B58D4EE72E7DBC92/)

![](https://images.steamusercontent.com/ugc/15776253827193658435/36FF9FE466B7069960943F7F87873314F59AB634/)

## River bed and wall friction

- The river bed slows shallow water, while deep water runs faster. A wide, shallow river is slow, and a deep, narrow channel is fast.
- Banks and walls beside the water slow it too. A narrow channel loses more of its speed than a wide river, where only the water along the banks slows down.
- Choose one roughness for the bed and walls (smooth, earth, natural or rough; earth is the default), or 0 to turn it off.

## Water wheels

Off by default: turn on **Realistic power** in the settings and wheels follow the rules below. Wheel drag and **Follow demand** work with or without it.

- A wheel's power grows with the speed of the current cubed and with the depth of water on its paddles. A fast, deep stream drives a wheel far harder than a slow trickle. With the default settings, full power comes at 2.5 m/s.
- Wheels take their energy from the water. The water backs up behind a wheel and leaves it slower, so wheels in a row share one river's energy. Wheels close together add up their drag.
- Each lane across a wheel is slowed by its own current, so a fast lane is held back more than a slow one. Water too slow to turn the wheel gives neither power nor drag.
- A wheel takes only the power its network uses, after the other generators, and holds the water back only by that. While a battery on the network isn't full, it takes all it can. Turn off **Follow demand** to have wheels always take everything.
- **Minimum output** (default 5%) is the least a wheel always gives, used or not. Each wheel's panel has its own Minimum output slider to set it higher for that wheel, for example to hold a river back like a weir.
- A wheel narrower than the river is partly bypassed, so wheels that fill the channel get the most.
- A torque limit stops a wheel from producing endless power in very fast water.
- The build menu tooltip shows the power curve.
- Works with the Folktails water wheel and the Iron Teeth compact and large water wheels.
- Turn on **Realistic power** in the settings for this power rule. It is off by default, so wheels use the base game's rule.

![](https://images.steamusercontent.com/ugc/11144261587792797247/C4B3E39E93F3D82BD3370E19BCDD131CE6BFF53F/)

*Four wheels in a row on one stream: 418, 273, 211 and 176 hp. Each wheel takes energy the next one would have had.*

![](https://images.steamusercontent.com/ugc/12213787965284872375/CF87DE38406AE48FA047852ACBC84FA903543F61/)

## Overlays

One overlay with five modes. **J** shows or hides it, **Shift+J** goes to the next mode and **Ctrl+J** to the previous one. The button at the top right does the same: click to show or hide, right-click for the next mode. The overlay also works in the map editor, with the same water as in game.

- **Flow:** colours the water by how strongly it flows and draws arrows along the current.
- **Depth:** colour bands that read like depth contours.
- **Contamination:** how much badwater is in the water, with arrows along the current. Still water is marked: a dot where it still mixes with the water beside it, a ring where nothing moves in or out.
- **Water power:** what a water wheel would make on each tile, to find the best spot before you build.
- **Momentum:** where momentum carries the current on (orange) or holds it back (blue).
- While the overlay is shown, point at the water to read its depth, flow, speed, water power and contamination. The water turns see-through and wheels are outlined.

![](https://images.steamusercontent.com/ugc/14709071087484923741/31667C4EF0FB819EDE49D4D490B966359D6376C3/)

## Water at the start

Maps were made for the base game's water, and on some a strong river can flood your start. The map's water sources, clean and badwater, can start weaker and grow evenly to their full strength, so you can build dams and levees before the rivers run at full force.

- **Water at the start** sets how strong the sources are on day 1, from 0% to 100%. The default, 100%, leaves the map's water as it is.
- **Full strength on day** sets when they reach full strength (day 60 by default), or Never to keep them at the starting share.
- Drought and badtide still apply on top. Drilled underground sources aren't affected.

## Existing saves

Saves from before 1.6.0 keep the game's water; if you turn Realistic spillways on there, lakes behind dams, ledges and floodgates rise, so check your banks. With Realistic power on, water wheels make a different amount of power than in the base game, so a mill that worked before may need a faster or deeper stream. Wheels with nothing using their power hold the water back less than at full power.

## Settings

Everything can be adjusted in the Mod Settings screen.

- Water and water wheel settings are stored per save. The values you set in the main menu are the defaults for new games.
- A map saved in the editor stores its water settings (not the water wheel ones), and a new game on it starts with them instead of your main menu values.
- Overlay settings are the same in every save.

## Support

Beaver Currents is free and always will be. If you enjoy it and want to say thanks, you can buy me a coffee on [Ko-fi](https://ko-fi.com/123499).
