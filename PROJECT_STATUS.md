# Project Status & Roadmap

**Goal:** Build and validate a strategy derived from **Scalping PullBack Tool R1.1** and apply it to a new FTMO-compliant cTrader cBot designed to pass the **FTMO 2-Step Challenge**.

---

## Phase Roadmap

| Phase | Scope | Status | Verification |
| :--- | :--- | :--- | :--- |
| **Phase 0: Indicator Port** | `ScalpingPullback.algo.cs` + `Shared/ScalpingMath.cs` | **Complete** | Builds (`0` warnings/errors), 55 indicator/timing/layout/legacy-bot tests pass; loaded visually in cTrader 5.9.162 ([VISUAL_TEST.md](VISUAL_TEST.md)) |
| **Phase 1: Standalone Strategy** | [STRATEGY.md](STRATEGY.md) + `ScalpingPullback.Strategy/` (`cAlgo.Strategies`) | **Complete** | Builds (`0` warnings/errors), 8 new `StrategyTests` added (**63/63 total tests passing**) |
| **Phase 2: New FTMO cBot** | Fresh cTrader cBot wrapping `cAlgo.Strategies` ([ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/), ignoring legacy `ScalpingPullback.Bot/`) | **Complete** | Builds (`0` warnings/errors), bundles `ScalpingPullback.Strategy.dll` into Release `ScalpingPullbackFtmoBot.algo` (`-p:AlgoPublish=false`), 10 `FtmoBotCoordinatorTests` added (**73/73 total tests passing**); installed locally at `/Users/phucnguyen/cAlgo/Sources/Robots/ScalpingPullbackFtmoBot.algo` |
| **Phase 3: Backtest & FTMO Validation** | XAUUSD M5 tick backtests across multiple market regimes | **Next** | Initial 1-month M1-bar smoke backtest recorded below; 6–12 month Tick Data validation pending |

---

## Locked Strategy Decisions (Phase 1)

- **Legacy cBot Status:** `ScalpingPullback.Bot/` is ignored/superseded for the new FTMO effort.
- **Instrument & Timeframes:** `XAUUSD` on `M5` primary execution, filtered by `M15` strict trend (`RequireM15Trend = true`) and `H1` `FastMediumBias` (`FastEma(89)` vs `MediumEma(200)`, configurable to `StrictTrend` or `Off`).
- **Calculation Mode:** Heikin Ashi candles (`UseHaCandles = true`) for PAC(34), EMAs (89/200/600), and recovery arrows; Bill Williams fractals use **raw** highs/lows with a `MaxFractalAgeBars = 20` freshness check.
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
- **Exits & Volume Safety:** Structural SL clamped to `[1.0, 2.5] * ATR(14)`, 50% partial close at `+1.5R` + BE (`+0.05R`), monotonic PAC opposite-band trailing, TP2 at `+3.0R` (checked prior to TP1 on spikes), opposite-trend exit, and `CalculatePartialCloseVolume` safeguard for unsplittable minimum lots.

---

## Upcoming Checklists

### Phase 2: New FTMO cBot
- [x] Create a new cBot project ([ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/), separate from `ScalpingPullback.Bot/`) referencing `ScalpingPullback.Strategy`.
- [x] Feed closed `M5`, `M15`, and `H1` bars from `MarketData.GetBars` into `IndicatorTracker` instances (`BarFeedHelper.IsBarClosed` + timestamp deduplication).
- [x] Execute `PullbackFtmoStrategy.EvaluateClosedBar` on closed `M5` bars inside `02:00–10:00 UTC`.
- [x] Execute `FtmoRiskManager.ShouldEmergencyFlatten` and `PullbackFtmoStrategy.ManageOpenPosition` on ticks/bars (handling partial closes via `CalculatePartialCloseVolume`, SL updates, and `12:00 UTC` flatten).
- [x] Add structured FTMO run summary/audit logging (`FtmoRunAudit`: daily DD, max DD, `TradingDaysCount`, normalized rejection diagnostics, `FTMO_SUMMARY` / `FTMO_DAILY` JSON).
- [x] Add deterministic cBot integration/adapter unit tests (`FtmoBotCoordinatorTests`) and compile with `-p:AlgoPublish=false`.

### Phase 3: Backtesting & Validation
- [ ] Backtest on cTrader `XAUUSD M5` tick data across trending and choppy months.
- [ ] Verify max daily loss stays `< 3.5%` and max overall drawdown stays `< 6.5%`.
- [ ] Compare `H1AlignmentMode.FastMediumBias` vs `StrictTrend` on trade count, win rate, profit factor, and days to Step 1 (`+10%`) / Step 2 (`+5%`).
- [ ] Document backtest metrics and chart verification findings in this repo.

---

## Backtest Log (Phase 3 Baseline)

### Run 1 — Initial 1-Month Smoke Backtest (`21 Oct – 21 Nov 2026`)
- **Environment & Settings:** FTMO cTrader `XAUUSD M5`, `Step1`, `H1Mode = FastMediumBias`, `TrailMode = PacOppositeBand`, `$100,000` starting capital, `0.50%` base risk, **`m1BarsFromServer` data** with `0.43` fixed spread (`$30/million` commission).
- **Results (`12` trade ideas / `17` deal legs, `0` Long / `12` Short):**
  - **Net Profit / ROI:** `+$725.45` (`+0.73%`), ending balance/equity `$100,725.45`.
  - **Win Rate / Profit Factor:** `50.00%` (`6W / 6L` by idea), **PF `1.22`** (gross profit `$3,989.19`, gross loss `-$3,263.74`).
  - **Risk & FTMO Compliance:** Max Daily Loss `1.16%` (`$1,162.90` on Oct 23, 2-loss daily pause activated), Max Overall Loss `0.48%` (`$481.57`), Max Peak-to-Trough Equity DD `1.92%` (`$1,952.76`), `8` Prague trading days (`Min4 = True`), `0` emergency flattens, `0` FTMO breaches, `2` pre-US-news (`12:00 UTC`) flattens, `5` TP1 partials.
- **Post-Run Execution Polish (Redeployed):**
  - Added a `2s` broker TP2 grace window (`brokerTp2GracePeriod`) plus quiet `EntityNotFound` (`PositionAlreadyClosed`) handling so hard broker TP2 fills do not log noisy fallback close failures.
  - Combined TP1 breakeven + immediate PAC opposite-band trailing into a single `ModifyPosition` call and normalized initial entry `TP2` consistently with `TP1` (`2` additional unit tests added; **73/73** passing).
- **Next Validation:** Run **6–12 month** `Tick data from server` backtests covering both bullish and bearish XAUUSD regimes before tuning parameters or adjusting base risk.
