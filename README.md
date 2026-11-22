# Scalping PullBack Tool R1.1 for cTrader

`ScalpingPullback.algo.cs` ports the Pine v4 study in `scalping.rtf` as a read-only cTrader overlay indicator. The RTF is the unmodified behavior reference. The indicator does not place orders.

## Build and test

From this directory:

```sh
dotnet build ScalpingPullback.csproj -p:AlgoPublish=false
dotnet build ScalpingPullback.Strategy/ScalpingPullback.Strategy.csproj
dotnet build ScalpingPullback.FtmoBot/ScalpingPullback.FtmoBot.csproj -p:AlgoPublish=false
dotnet test ScalpingPullback.Tests/ScalpingPullback.Tests.csproj -p:AlgoPublish=false
```

The build creates local DLLs and `.algo` bundles under each project's `bin/Debug/net6.0/` directory (`ScalpingPullbackFtmoBot.algo` for the FTMO cBot). `AlgoPublish=false` prevents automatic installation into cTrader's local folders. These commands do not load the indicator or cBot on a chart.

## Pine behavior mapped

- PAC high, low and close are EMAs of calculation candles; the ribbon uses close EMAs of length 89, 200 and 600 by default. All six EMAs seed at the first available source value.
- Heikin Ashi calculation candles are enabled by default. Chart fractals always use raw bar highs and lows. The HA open starts at `(first raw open + first raw close) / 2` for the available history, so results can differ if the two platforms load a different start date.
- Default fractals use Bill Williams comparisons; `Show Ideal Fractals Only` selects strict five-bar comparisons. A fractal is confirmed on bar `n` and drawn on bar `n-2`. HH/LH/HL/LL require two earlier confirmed pivots.
- Trend shading is green when fast EMA and PAC low exceed medium EMA, red when fast EMA and PAC high are below medium EMA, and yellow otherwise. Translucent, full-height vertical bands are centered on each visible candle, so the shading does not add price limits to chart autoscaling. Bands refresh on ticks, scroll, resize and zoom; their pixel width approximates one candle slot from the viewport capacity, including when some slots are empty.
- Plots and chart markers use the Pine v4 palette. PAC boundaries have about 50% opacity, the EMA ribbon and recovery arrows about 80%, and the PAC fill and trend shading about 10%.
- Fractal triangles use a 6-pixel screen-coordinate offset from raw candle wicks, recovery arrows use 10 pixels, and centered pivot labels sit 14 pixels outside the wick (6 when triangles are hidden). These offsets use cTrader's chart coordinates, so they stay compact across symbols and zoom levels. Visible annotations refresh on chart events and viewport changes checked every 250 ms, including while the market is closed. Markers use compact 8-point triangle/arrow text glyphs, and pivot labels use 8-point text; display scaling affects physical screenshot pixels.
- Buy/sell state changes follow PAC exits with the configured lookback. `Show Alert Arrows Only on Closed Candles` draws the arrow one bar later at the signal bar. Popup alerts use the **undelayed** state transition, are deduplicated per bar and direction, and suppress a signal already active at initial attachment. Popup alerts are an added cTrader delivery option; Pine's `alertcondition` cannot be registered directly with cTrader.

## Deployment and visual verification

Installed locally as `/Users/phucnguyen/cAlgo/Sources/Indicators/ScalpingPullback.algo` and loaded in cTrader 5.9.162 on 14 November 2026. XAUUSD M1 and M5 use defaults; M30 enables the slow EMA, pivot labels, ideal fractals and closed-candle arrows, with HA calculations disabled. See [VISUAL_TEST.md](VISUAL_TEST.md) for observations and limits.

Visual testing found and fixed striped trend shading on the Mac Retina display. The current background uses a 2× thickness factor on macOS and 1× elsewhere. Other display scaling and external non-Retina monitors have not been verified.

## Remaining chart parity checks

Compare against the Pine study using the same symbol, timeframe, parameters and available history. Check signal-by-signal PAC exits, arrows on forming and closed bars, and popup timing when the market reopens. Record broker feed and session differences. The local cTrader visual check does not establish TradingView market-data parity.

## FTMO Strategy & cBot Roadmap

- **Active FTMO Strategy (v2.1 — Fractal Swing Pullback):** [STRATEGY.md](STRATEGY.md) and [ScalpingPullback.Strategy/](ScalpingPullback.Strategy/) implement a standalone `XAUUSD M5` (with `M15` mid-term bias) strategy in `cAlgo.Strategies` inside the `09:00–17:00 ICT` (`02:00–10:00 UTC`) window. Entries trigger on confirmed raw top/bottom fractals pulling back into the PAC/EMA 89–200 zone, with strict High/Low-based SL, two-stage M5/M15 swing High/Low TP (TP1 inside `[1.00R, 1.60R]`, skipping sub-`1.00R` micro-swings), standalone `+1.00R` breakeven, and confirmed-fractal runner trailing; the earlier v1 PAC-arrow model remains selectable for A/B backtesting.
- **FTMO cBot & Presets (v2.1 Complete):** [ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/) wraps `cAlgo.Strategies` in `ScalpingPullbackFtmoBot` (`cAlgo.Robots`) with no-lookahead MTF bar feeding, tick-normalized structural SL/TP1/TP2 preservation, restart comment reconciliation, structured `FTMO_SUMMARY` / `FTMO_DAILY` audit output, and 4 ready-to-load cTrader presets under [ScalpingPullback.FtmoBot/presets/](ScalpingPullback.FtmoBot/presets/). Compiled (`0` warnings/errors), unit-tested (**78/78** passing), and installed locally as `/Users/phucnguyen/cAlgo/Sources/Robots/ScalpingPullbackFtmoBot.algo`.
- **Phase 3 Backtest Progress (Runs 1–5):** Across five `m1BarsFromServer` backtests, the v2.1 hybrid preset (`Run 3`, `21 Oct – 21 Nov 2026`) achieved **`+$4,762.94` (`+4.76%`, PF `1.63`, `52.78%` WR)** vs. `-$721.42` (`Run 4`, relaxed defaults), while the `Jun–Jul 2026` stress test (`Run 5`, `-$6,512.88`) verified the `-3.0%` DD throttle and `-6.50%` emergency flatten without an FTMO breach and revealed two cross-regime leaks: `03:00–05:59 UTC` Asian chop (`-$8,715.56` combined) and `H1Mode = Off` counter-macro Longs (`-$4,860.89` combined). Next validation tests `06:00–10:00 UTC` + `H1Mode = FastMediumBias` over 6–12 months; full details are tracked in [PROJECT_STATUS.md](PROJECT_STATUS.md).
- **Legacy cBot (Superseded):** The earlier prototype in [ScalpingPullback.Bot/README.md](ScalpingPullback.Bot/README.md) is kept only for historical reference and is ignored for the new FTMO cBot build.
