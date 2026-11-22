# Repository Guidelines

## Project Structure & Module Organization

This repository ports **Scalping PullBack Tool R1.1** from Pine Script v4 to cTrader and builds a standalone **FTMO 2-Step Challenge** strategy around its signals:

- `scalping.rtf` — unmodified Pine Script v4 behavior reference (leave intact).
- `Shared/ScalpingMath.cs` — single source of truth for HA candles, EMAs, PAC channels, trend state, fractals, HH/LH/HL/LL classification, and recovery trade state.
- `ScalpingPullback.algo.cs` & `ScalpingPullback.csproj` — read-only `cAlgo.Indicators` overlay indicator.
- `ScalpingPullback.Strategy/` — pure `.NET 6.0` strategy engine (`namespace cAlgo.Strategies`) implementing the FTMO 2-step strategy specified in `STRATEGY.md`.
- `ScalpingPullback.FtmoBot/` — cTrader FTMO cBot (`namespace cAlgo.Robots`) wrapping `ScalpingPullback.Strategy`.
- `ScalpingPullback.Bot/` — legacy/superseded cBot implementation (ignore for new FTMO strategy and cBot work).
- `ScalpingPullback.Backtester/` — pure `.NET 6.0` local backtest calibration & parameter optimization CLI (`namespace cAlgo.Backtesting`) + `tools/merge_mcp_bars.py` helper (raw `data/` and `backtest-results/` outputs remain gitignored).
- `ScalpingPullback.Tests/` — xUnit test suite (`*Tests.cs`) covering indicator math, timing, layout, legacy bot helpers, `StrategyTests.cs`, `FtmoBotCoordinatorTests.cs`, and `BacktesterTests.cs`.
- Project docs & tracking: `README.md`, `STRATEGY.md`, `PROJECT_STATUS.md`, and `VISUAL_TEST.md`.

## Build, Test, and Development Commands

On macOS, inspect the Pine reference without altering the RTF wrapper:

```sh
textutil -convert txt -stdout scalping.rtf > /tmp/scalping.pine
```

Build and test from the repository root (always pass `-p:AlgoPublish=false` on cTrader projects to avoid automatic publication):

```sh
dotnet build ScalpingPullback.csproj -p:AlgoPublish=false
dotnet build ScalpingPullback.Strategy/ScalpingPullback.Strategy.csproj
dotnet build ScalpingPullback.FtmoBot/ScalpingPullback.FtmoBot.csproj -c Release -p:AlgoPublish=false
dotnet build ScalpingPullback.Backtester/ScalpingPullback.Backtester.csproj -c Release
dotnet test ScalpingPullback.Tests/ScalpingPullback.Tests.csproj -p:AlgoPublish=false
```

Compilation and unit tests alone do not establish cTrader chart behavior or broker tick-feed performance.

## Coding Conventions

- Use descriptive `PascalCase` C# types and methods and `_camelCase` private fields.
- Keep calculation and decision logic separate from cTrader chart drawing and live order execution.
- Reuse `Shared/ScalpingMath.cs` instead of duplicating indicator math.
- Keep strategy types in `namespace cAlgo.Strategies`, FTMO cBot/adapter types in `namespace cAlgo.Robots`, and local backtester/optimizer types in `namespace cAlgo.Backtesting` (never `ScalpingPullback.*`) so unqualified `ScalpingPullback` references in tests and indicator code never collide with `cAlgo.Indicators.ScalpingPullback`.
- Preserve Pine defaults and user-facing parameter meanings in `ScalpingPullback.algo.cs`. Pine fractals always use raw highs/lows with a two-bar confirmation plot offset; keep `DelayArrow` and popup alert timing as separate behaviors.

## Testing Guidelines

- Add deterministic xUnit tests (`*Tests.cs`) for indicator math, strategy entry/exit gates, and FTMO risk rules.
- Compare TradingView and cTrader on matching symbols, timeframes, settings, and history for visual parity.
- Distinguish compiled, unit-tested, packaged, installed, loaded, backtested, and visually verified results in status docs.

## Git & Workflow Conventions

- Active development happens on `main` using short imperative commit subjects.
- Do not alter sibling projects outside this repository or automatically deploy an `.algo` during ordinary development unless explicitly requested.
- Update `PROJECT_STATUS.md` when completing phases, changing locked strategy rules, or recording backtest results.
