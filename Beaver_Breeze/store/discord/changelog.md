## :dash: Beaver Breeze 1.1.0

**Wind**
- **Map wind range:** new Weather settings, saved with each game: a prevailing wind direction with a spread (± degrees), and the weakest and strongest wind in m/s. The defaults keep vanilla's random wind
- **Weather after a load:** a weather change picks up where it left off, even one that started just before the save. Older saves still work
- **Thin structures:** they now count toward the height of the wind grid

**Smog**
- **Air flow restarts:** smog keeps its concentration when the air flow restarts, e.g. after changing an air-flow setting
- **Larger grid cells:** smog moves at the intended speed
- **Diagonals and roofs:** smog reaches cells along diagonal paths and no longer leaks through solid roofs

**Windmills and fans**
- **Wind reversals:** windmill heads turn smoothly when the wind turns around
- **Stopped fans:** a fan that just stopped no longer gives nearby windmills a brief power boost while its air fades

**Performance**
- **Clean air:** less CPU work for smog where there's none, and a periodic diagnostic scan is gone

Full notes in the Workshop change notes. Feedback is welcome!
