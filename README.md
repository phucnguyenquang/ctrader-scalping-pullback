# Scalping PullBack Tool R1.1 for cTrader

`ScalpingPullback.algo.cs` ports the Pine v4 study in `scalping.rtf` as a read-only cTrader overlay indicator. The RTF is the unmodified behavior reference. The indicator does not place orders.

## Build and test

From this directory:

```sh
dotnet build ScalpingPullback.csproj -p:AlgoPublish=false
dotnet build ScalpingPullback.Strategy/ScalpingPullback.Strategy.csproj
dotnet build ScalpingPullback.FtmoBot/ScalpingPullback.FtmoBot.csproj -c Release -p:AlgoPublish=false
dotnet build ScalpingPullback.Backtester/ScalpingPullback.Backtester.csproj -c Release
dotnet test ScalpingPullback.Tests/ScalpingPullback.Tests.csproj -p:AlgoPublish=false
```

The build creates local DLLs and `.algo` bundles under each project's `bin/Debug/net6.0/` or `bin/Release/net6.0/` directory (`ScalpingPullbackFtmoBot.algo` for the FTMO cBot) plus the local backtest/optimization CLI (`ScalpingPullback.Backtester`). `AlgoPublish=false` prevents automatic installation into cTrader's local folders during ordinary builds. These commands do not load the indicator or cBot on a chart.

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

- **Active FTMO Strategy (v2.2 — Fractal Swing Pullback & M15 Uncapped Runner):** [STRATEGY.md](STRATEGY.md) and [ScalpingPullback.Strategy/](ScalpingPullback.Strategy/) implement the standalone `XAUUSD` FTMO 2-Step Challenge strategy in `cAlgo.Strategies`. v2.2 preserves all `M5` defaults (`FastEma` `TrailingStopMode = 4` opt-in, `EnableTp1Partial = true`, `EnableHardTp2 = true`, `EnableWeekendFlatten = false`) and adds backward-compatible opt-ins for **M15 Uncapped Runner** trading (`05:00–13:00 UTC` / `06:00–12:00 UTC`, `FastEma` runner trailing, `EnableHardTp2 = false`, and `EnableWeekendFlatten = true` at `20:00 UTC`); the earlier v1 PAC-arrow model remains selectable for A/B backtesting.
- **FTMO cBot & Presets (v2.2 Deployed):** [ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/) wraps `cAlgo.Strategies` in `ScalpingPullbackFtmoBot` (`cAlgo.Robots`) with dynamic primary timeframe validation (`M5`/`M15`/`M30`/`H1`/`H4`), conditional HTF loading, no-lookahead MTF alignment, tick-normalized structural SL/TP1/TP2 (`null` broker TP2 when hard TP2 is disabled), restart comment reconciliation (`TP1=0|TP2=0`), structured `FTMO_SUMMARY` / `FTMO_DAILY` audit logs, weekend flatten, and 6 ready-to-load presets under [ScalpingPullback.FtmoBot/presets/](ScalpingPullback.FtmoBot/presets/) (`v2.2_m15_intraday_ftmo.cbotset`, `v2.2_m15_swing_ftmo.cbotset`, plus 4 earlier presets). Compiled (`0` warnings/errors), unit-tested (**83/83** passing), and Release `.algo` deployed locally to `/Users/phucnguyen/cAlgo/Sources/Robots/ScalpingPullbackFtmoBot.algo`.
- **Phase 3 Local Backtesting & Optimization (`ScalpingPullback.Backtester/`):** Built a calibrated `.NET 6.0` engine (`cAlgo.Backtesting`) using 13 months of FTMO `XAUUSD` MCP bars (`2025-10-20 .. 2026-11-20`), reproducing cTrader M5 calibration runs (`+$534.49`, `+$4,001.85`, `-$508.41`, `-$5,233.39`). On `2025-11-21 .. 2026-08-21` Train, `0/288` M5 parameter sets passed, driving the v2.2 M15 uncapped-runner upgrade and two FTMO-passing presets on `M5OhlcConservative` (`0.50%` risk): **`v2.2_m15_intraday_ftmo`** (`+$21,100.84` Train PF `1.89`, `+$5,786.80` 3M OOS PF `1.73`, `+$5,247.09` OOS stress, `+$26,887.64` 12M `PeakDD 5.16%`) and **`v2.2_m15_swing_ftmo`** (`+$21,873.51` Train PF `2.12`, `+$4,830.80` 3M OOS PF `1.73`, `+$3,585.52` OOS stress, `+$26,704.31` 12M `PeakDD 5.46%`). Next step is manual Gate 3 verification in cTrader Automate (`m1BarsFromServer` on `XAUUSD M15`); full details are tracked in [PROJECT_STATUS.md](PROJECT_STATUS.md).
- **Legacy cBot (Superseded):** The earlier prototype in [ScalpingPullback.Bot/README.md](ScalpingPullback.Bot/README.md) is kept only for historical reference and is ignored for the new FTMO cBot build.
