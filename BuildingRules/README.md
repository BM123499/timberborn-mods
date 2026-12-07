# Beaver Logic

A Timberborn mod: give each building its own logic. Blocks of conditions (district stock, the building's own
output and inputs, seasons, days until drought or badtide, hours, water depth / flow / contamination, a wired
signal) joined with ALL OF / ANY OF / NONE OF decide when a building works, which height a floodgate takes, whether
a gate is open, or which recipe a workshop makes. No sensors or relays to place; it works together with them.

Build: `dotnet build src/BeaverLogic` (deploys to Documents\Timberborn\Mods\BeaverLogic). Tests:
`dotnet test tests/BeaverLogic.Tests`.
