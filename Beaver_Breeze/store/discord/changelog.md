## Beaver Breeze — next update (unreleased)

- **New: map wind range.** The Weather settings, saved with each game, now set a prevailing wind direction with a spread (± degrees), and the weakest and strongest wind in m/s. Each new weather stays inside that range; the defaults keep vanilla's random wind.
- **Smog:** Keeps its concentration when air flow restarts. It moves at the intended speed with larger grid cells, reaches cells along diagonal paths, and stays under solid roofs.
- **Wind and weather:** Thin structures still affect the wind grid's height. Weather changes resume at the saved point after loading, including changes that started just before saving. Older saves still work.
- **Windmills and fans:** Windmill heads turn smoothly when the wind reverses. A fan that just stopped cannot briefly boost nearby windmills while its airflow fades.
- **Performance:** Reduced CPU smog work in clean air and removed a periodic diagnostic scan.

This update has not been published yet.
