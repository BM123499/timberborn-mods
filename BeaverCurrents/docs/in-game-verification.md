# In-game verification for Unreleased water fixes

See [water performance](water-performance.md) for the headless comparison, timing-only capture and pending release checks.

The headless checks cover the numerical rules, but these cases need a running Timberborn save to confirm the wheel, network and overlay behavior in the game. Use a copy of a save. Enable **Diagnostic files** if timings or wheel shares need inspection; the dump and history are next to `Player.log`.

1. **Uneven current across a wheel:** Place a wheel so one row of its water tiles has a visibly faster current than the adjacent row. With **Wheels slow the water** on, inspect the upstream and downstream water flow or use the diagnostic dump. The fast lane should lose more head than the slow lane, with no drag transferred across the width. Rotate the wheel and repeat for the other axis.
2. **Slow tiles:** Give one lane flow below the game's minimum wheel outflow while another lane remains above it. The slow lane should contribute no power and no head loss; the moving lane should continue to work. Raise the slow lane's flow above the threshold and check that its contribution returns.
3. **Inactive generator:** Connect two wheels to one network with a steady load, then stop or block one wheel. Its available power should disappear from the network demand calculation; the active wheel should take the appropriate share. Reactivate it and check that the shares return.
4. **Contamination overlay:** Show a shallow, nearly still pool with opposing flows near the diffusion threshold. Compare the overlay's dot/ring/current mark with whether contamination actually spreads across that edge. Also check a layered tile under a platform or in a cave; it should not be marked stuck because upper-layer flows are not recorded.
5. **Momentum and timing:** Compare the same running save with momentum at 0% and 100% using `water` rows in `BeaverCurrents_history.csv`. Check a jet beside still water and two channels separated by a solid wall at different floor heights. The jet should widen; the separated channel should not receive momentum. Use repeated runs and compare median water-step times, since the headless postfix benchmark does not represent whole-game frame time.

Record the game version, save, settings, observed flow and timing here when these checks are performed. These checks have not yet been completed in a running game.
