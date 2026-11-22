# Project Status & Roadmap

**Goal:** Build and validate a strategy derived from **Scalping PullBack Tool R1.1** and apply it to a new FTMO-compliant cTrader cBot designed to pass the **FTMO 2-Step Challenge**.

---

## Phase Roadmap

| Phase | Scope | Status | Verification |
| :--- | :--- | :--- | :--- |
| **Phase 0: Indicator Port** | `ScalpingPullback.algo.cs` + `Shared/ScalpingMath.cs` | **Complete** | Builds (`0` warnings/errors), 55 indicator/timing/layout/legacy-bot tests pass; loaded visually in cTrader 5.9.162 ([VISUAL_TEST.md](VISUAL_TEST.md)) |
| **Phase 1: Standalone Strategy (v2.1)** | [STRATEGY.md](STRATEGY.md) + `ScalpingPullback.Strategy/` (`cAlgo.Strategies`) | **Complete** | **v2.1 Fractal Swing Pullback** (skips sub-`1.00R` micro-swings, caps TP1 at `[1.00R, 1.60R]`, adds standalone `1.00R` BE, relaxes bar `p+2` directional gate; v1 selectable for A/B tests); builds (`0` warnings/errors), **78/78 total tests passing** |
| **Phase 2: New FTMO cBot (v2.1)** | Fresh cTrader cBot wrapping `cAlgo.Strategies` ([ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/), ignoring legacy `ScalpingPullback.Bot/`) | **Complete** | Exposes `MaxTp1R`, `BreakevenTriggerR`, and v2.1 defaults + startup config echo; bundles `ScalpingPullback.Strategy.dll` into Release `ScalpingPullbackFtmoBot.algo` (`-p:AlgoPublish=false`), installed locally at `/Users/phucnguyen/cAlgo/Sources/Robots/ScalpingPullbackFtmoBot.algo` |
| **Phase 3: Backtest & FTMO Validation** | XAUUSD M5 `m1BarsFromServer` (M1 bar opening) backtests across market regimes | **In Progress** | Run 1 (v1 baseline) and Run 2 (v2 initial smoke test) logged below; v2.1 multi-month M1-bar validation next |

---

## Locked Strategy Decisions (v2.1 — Fractal Swing Pullback)

- **Legacy cBot Status:** `ScalpingPullback.Bot/` is ignored/superseded for the new FTMO effort.
- **A/B Selectability:** `EntryMode` (`FractalPullback` default vs. `PacRecoveryArrow` v1) and `TargetSlMode` (`SwingHighLow` default vs. `FixedR` v1) remain exposed in `StrategyConfig` and cBot parameters for direct A/B backtesting (`StrategyConfig.CreateXauUsdM5FtmoV1Legacy()` reproduces v1).
- **Instrument & Timeframes:** `XAUUSD` on `M5` primary execution (`250`-bar warmup), filtered by M5 mid-term ribbon (`FastEma(89)` vs `MediumEma(200)`, `PacClose` vs `MediumEma(200)`, `|Fast - Medium| >= 0.20 * ATR(14)`) and `M15Mode = FastMediumBias` (`M15 FastEma(89)` vs `MediumEma(200)`). `H1Mode = Off` and `RequireSlowEmaFilter = false` by default to eliminate multi-week lag.
- **Entry Trigger & Pullback Quality:** Confirmed raw Bill Williams 5-bar fractals (`Bottom Fractal` for Long, `Top Fractal` for Short; ambiguous simultaneous top+bottom rejected). At pivot bar `p = n - 2`, price must pull back into PAC (`pivotLow <= pivotPacHigh` for Long / `pivotHigh >= pivotPacLow` for Short) without breaching `MediumEma ± 0.50 * ATR`. `RequireDirectionalRawCandle` defaults to `false` in v2.1 so pause/inside confirmation bars on `p + 2` are accepted.
- **High/Low SL, Structural TP1/TP2 & Early BE:**
  - **Strict SL:** `triggerPivotPrice ∓ 0.20 * ATR(14)` with no inward clamping; setups with SL outside `[0.60, 2.80] * ATR(14)` are rejected.
  - **Standalone Early BE:** `BreakevenTriggerR = 1.00R` moves SL to `BE + 0.05R` before TP1 once `+1.00R` is reached (without altering TP1 partial logic).
  - **TP1 (`50%` partial inside `[1.00R, 1.60R]`):** Skips sub-`1.00R` local micro-fractals instead of rejecting entries, selecting the nearest opposing M5 swing (`60`-bar lookback, `∓ 0.10 * ATR`) in `[1.00R, 1.60R]`, or M15 swing (`40` M15 bars) in `[1.00R, 1.60R]` if M5 has none `>= 1.00R`. Falls back to `1.25R` on full blue-sky or when the next swing exceeds `1.60R` (keeping distant swings for `TP2`).
  - **TP2 (`50%` runner):** Next opposing M5/M15 swing in `[max(2.00R, tp1R + 0.50R), 4.00R]`, or `min(4.00R, max(3.00R, tp1R + 0.75R))` fallback.
  - **Trailing & Exits:** `TrailMode = ConfirmedFractal` (`∓ 0.20 * ATR` after TP1), opposite M5 `Trend` flip exit, and `CalculatePartialCloseVolume` safeguard for unsplittable minimum lots.
- **Session & News Protection:**
  - Entry window: **09:00–17:00 Vietnam Time (ICT, UTC+7)** = `02:00–10:00 UTC`.
  - Pre-US-news flatten: **19:00 ICT** = `12:00 UTC` (`ForceFlattenUtc`), closing any remaining open trade before US macro releases.
- **FTMO 2-Step Risk Guardrails:**
  - Base risk per trade: **`0.50%`** of `min(initialBalance, currentBalance, currentEquity)`.
  - Drawdown risk throttle: halve to **`0.25%`** when overall drawdown reaches `-3.0%`.
  - Daily loss guards (Prague `Europe/Prague` midnight reset): `-2.50%` entry block, `-3.50%` emergency flatten (buffers inside FTMO `-5.0%`).
  - Overall loss guard: `-6.50%` hard trading halt (buffers inside FTMO `-10.0%`).
  - Daily protection: `+2.00%` daily profit lock, max `4` trades/day, pause day after `2` consecutive losses.
  - Challenge targets: Step 1 (`+10.1%` w/ buffer), Step 2 (`+5.1%` w/ buffer), and distinct Prague `TradingDaysCount` tracking for the 4-day minimum requirement.

---

## Upcoming Checklists

### Phase 2: New FTMO cBot
- [x] Create a new cBot project ([ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/), separate from `ScalpingPullback.Bot/`) referencing `ScalpingPullback.Strategy`.
- [x] Feed closed `M5`, `M15`, and `H1` bars from `MarketData.GetBars` into `IndicatorTracker` instances (`BarFeedHelper.IsBarClosed` + timestamp deduplication, capturing pivot-time context and rolling 20-swing High/Low history).
- [x] Execute `PullbackFtmoStrategy.EvaluateClosedBar` on closed `M5` bars inside `02:00–10:00 UTC` (v2.1 Fractal Swing Pullback default + v1 selectable).
- [x] Execute `FtmoRiskManager.ShouldEmergencyFlatten` and `PullbackFtmoStrategy.ManageOpenPosition` on ticks/bars (handling partial closes via `CalculatePartialCloseVolume`, standalone `1.00R` BE, structural TP1/TP2 preservation, confirmed-fractal trailing, and `12:00 UTC` flatten).
- [x] Add structured FTMO run summary/audit logging (`FtmoRunAudit`: daily DD, max DD, `TradingDaysCount`, normalized v1/v2 rejection diagnostics, `FTMO_SUMMARY` / `FTMO_DAILY` JSON).
- [x] Add deterministic cBot integration/adapter unit tests (`FtmoBotCoordinatorTests`, **78/78** total tests) and compile Release bundle with `-p:AlgoPublish=false`.

### Phase 3: Backtesting & Validation
- [ ] Run **6–12 month** `m1BarsFromServer` (M1 bar opening) backtests on cTrader `XAUUSD M5` (after clicking **Reset to Defaults**) comparing **v2.1 (`FractalPullback` + `SwingHighLow`)** against **v1 (`PacRecoveryArrow` + `FixedR`)** across trending and choppy months *(full tick data is too heavy locally)*.
- [ ] Verify max daily loss stays `< 3.5%` and max overall drawdown stays `< 6.5%`.
- [ ] Sensitivity-test `M15Mode` (`FastMediumBias` vs `StrictTrend`), `H1Mode` (`Off` vs `FastMediumBias`), `BreakevenTriggerR`, and `MaxTp1R` on trade count, Long/Short balance, win rate, profit factor, and days to Step 1 (`+10%`) / Step 2 (`+5%`).
- [ ] Document backtest metrics and chart verification findings in this repo.

---

## Backtest Log (Phase 3)

### Run 1 — Initial 1-Month Smoke Backtest (v1 PAC-Arrow Baseline, `21 Oct – 21 Nov 2026`)
- **Environment & Settings:** FTMO cTrader `XAUUSD M5`, v1 (`EntryMode = PacRecoveryArrow`, `TargetSlMode = FixedR`), `Step1`, `H1Mode = FastMediumBias`, `TrailMode = PacOppositeBand`, `$100,000` starting capital, `0.50%` base risk, **`m1BarsFromServer` data** with `0.43` fixed spread (`$30/million` commission).
- **Results (`12` trade ideas / `17` deal legs, `0` Long / `12` Short):**
  - **Net Profit / ROI:** `+$725.45` (`+0.73%`), ending balance/equity `$100,725.45`.
  - **Win Rate / Profit Factor:** `50.00%` (`6W / 6L` by idea), **PF `1.22`** (gross profit `$3,989.19`, gross loss `-$3,263.74`).
  - **Risk & FTMO Compliance:** Max Daily Loss `1.16%` (`$1,162.90` on Oct 23, 2-loss daily pause activated), Max Overall Loss `0.48%` (`$481.57`), Max Peak-to-Trough Equity DD `1.92%` (`$1,952.76`), `8` Prague trading days (`Min4 = True`), `0` emergency flattens, `0` FTMO breaches, `2` pre-US-news (`12:00 UTC`) flattens, `5` TP1 partials.
- **Takeaway Leading to v2:** v1's `H1Mode = FastMediumBias` (~9-day H1 EMA 200 macro lag) and late PAC-channel exit arrows suppressed all Long entries and clipped risk-to-reward.

### Run 2 — v2 Initial 1-Month Smoke Backtest (`21 Oct – 21 Nov 2026`, Stale v1 Cache + Pre-v2.1 Filters)
- **Environment & Settings:** FTMO cTrader `XAUUSD M5`, `EntryMode = FractalPullback`, `TargetSlMode = SwingHighLow`, `M15Mode = FastMediumBias`, `H1Mode = Off`, `$100,000` starting capital, **`m1BarsFromServer` data** (`0.43` fixed spread, `$30/million` commission). *Note:* cTrader preserved 7 cached v1 parameters (`RequireSlowEmaFilter = True`, `MinSlAtr = 1.00`, `MaxSlAtr = 2.50`, `TrailMode = PacOppositeBand`, `SlBufferAtr = 0.25`, `MinEmaGapAtr = 0.25`, `MinPrimaryWarmupBars = 600`).
- **Results (`5` trade ideas / `6` deal legs, `2` Long / `3` Short):**
  - **Net Profit / ROI:** `-$1,836.08` (`-1.84%`), ending balance `$98,163.92`, equity `$98,163.90`.
  - **Win Rate / Profit Factor:** `20.00%` (`1W / 4L`), **PF `0.18`** (gross profit `$389.66`, gross loss `-$2,225.74`).
  - **Risk & FTMO Compliance:** Max Daily Loss `0.63%` (`$627.20`), Max Overall Loss `1.84%` (`$1,836.10`), Peak-to-Trough Equity DD `2.38%` (`$2,397.33`), `5` Prague trading days (`Min4 = True`), `0` emergency flattens, `0` FTMO breaches, `1` TP1 partial.
- **Diagnostics Leading to v2.1 Fixes:**
  - **Filter funnel (`538` in-session non-ambiguous fractals → `5` trades):** `-305` M5 mid-term trend, `-23` stale Slow EMA 600, `-9` ribbon gap, `-16` M15 bias, `-39` no PAC pullback, `-27` breached Medium EMA, **`-52` `Raw M5 candle not directional`**, `-17` stale SL ATR bounds, and **`-45` (`90%` of remaining) `Nearest swing target below min R:R`**.
  - **MFE & trade management:** Dropping H1 EMA 200 restored both-sided entries (`2L / 3S`), and **4 of 5 trades reached `+1.34R` to `+1.97R` MFE** (`+$662.72` to `+$978.54`), but 3 winners turned into full SL losses because BE only moved at TP1 while structural TP1 was uncapped (reaching `1.73R` and `3.29R`).
  - **Fixes applied in v2.1:** Skip sub-`1.00R` micro-swings instead of rejecting, cap structural TP1 at `[1.00R, 1.60R]` with `1.25R` fallback, decouple standalone `BreakevenTriggerR = 1.00R`, relax `RequireDirectionalRawCandle` default to `false` in `FractalPullback`, and echo full config in `OnStart()` so cached cTrader settings are obvious.
- **Next Validation:** Click **Reset to Defaults** in cTrader and run **6–12 month** `m1BarsFromServer` backtests comparing **v2.1** vs **v1** across bullish and bearish XAUUSD regimes.
