# Project Status & Roadmap

**Goal:** Build and validate a strategy derived from **Scalping PullBack Tool R1.1** and apply it to a new FTMO-compliant cTrader cBot designed to pass the **FTMO 2-Step Challenge**.

---

## Phase Roadmap

| Phase | Scope | Status | Verification |
| :--- | :--- | :--- | :--- |
| **Phase 0: Indicator Port** | `ScalpingPullback.algo.cs` + `Shared/ScalpingMath.cs` | **Complete** | Builds (`0` warnings/errors), 55 indicator/timing/layout/legacy-bot tests pass; loaded visually in cTrader 5.9.162 ([VISUAL_TEST.md](VISUAL_TEST.md)) |
| **Phase 1: Standalone Strategy (v2.2)** | [STRATEGY.md](STRATEGY.md) + `ScalpingPullback.Strategy/` (`cAlgo.Strategies`) | **Complete** | Preserves v2.1 `M5` defaults while adding backward-compatible `v2.2` uncapped-runner controls (`EnableTp1Partial`, `EnableHardTp2`, `TrailingStopMode.FastEma`) and `EnableWeekendFlatten`; builds (`0` warnings/errors), **83/83 total tests passing** |
| **Phase 2: New FTMO cBot (v2.2)** | Fresh cTrader cBot wrapping `cAlgo.Strategies` ([ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/), ignoring legacy `ScalpingPullback.Bot/`) | **Complete & Deployed** | Supports `M5`/`M15`/`M30`/`H1`/`H4` dynamic chart timeframes (`EnforceXauUsdM5 = False`), conditional HTF loading, null-safe disabled TP2, weekend flatten, and 6 validated `.cbotset` presets; Release `ScalpingPullbackFtmoBot.algo` compiled (`0` warnings/errors) and deployed to `/Users/phucnguyen/cAlgo/Sources/Robots/ScalpingPullbackFtmoBot.algo` |
| **Phase 3: MCP Data, Calibration & 12M Optimization** | [ScalpingPullback.Backtester/](ScalpingPullback.Backtester/) (`cAlgo.Backtesting`) + FTMO MCP 13M data (`tools/merge_mcp_bars.py`) | **Local Gate 1 & 2 Complete** *(Gate 3 manual cTrader Automate Pending)* | Calibrated `M1Open \| GapFill` against cTrader Runs 1, 3, 4, 5; diagnosed `0/288` M5 Train failure; optimized `M15` dual-track on Train (`2025-11-21..2026-08-21`), verified once on untouched OOS (`2026-08-21..2026-11-21`) & Full 12M (`+26.89%`, PF `1.85` intraday; `+26.70%`, PF `2.02` swing); **manual cTrader `M15` Gate 3 backtest pending** |

---

## Locked Strategy Decisions (v2.1 — Fractal Swing Pullback)

- **Legacy cBot Status:** `ScalpingPullback.Bot/` is ignored/superseded for the new FTMO effort.
- **A/B Selectability:** `EntryMode` (`FractalPullback` default vs. `PacRecoveryArrow` v1) and `TargetSlMode` (`SwingHighLow` default vs. `FixedR` v1) remain exposed in `StrategyConfig` and cBot parameters for direct A/B backtesting (`StrategyConfig.CreateXauUsdM5FtmoV1Legacy()` reproduces v1).
- **Instrument & Timeframes:** `XAUUSD` on `M5` primary execution (`250`-bar code default warmup; `600` when `RequireSlowEmaFilter = true`), filtered by M5 mid-term ribbon (`FastEma(89)` vs `MediumEma(200)`, `PacClose` vs `MediumEma(200)`, `|Fast - Medium| >= 0.20 * ATR(14)`) and `M15Mode = FastMediumBias` (`M15 FastEma(89)` vs `MediumEma(200)`). Code defaults currently keep `H1Mode = Off` and `RequireSlowEmaFilter = false` pending final multi-month validation (see **Key Empirical Findings** below).
- **Entry Trigger & Pullback Quality:** Confirmed raw Bill Williams 5-bar fractals (`Bottom Fractal` for Long, `Top Fractal` for Short; ambiguous simultaneous top+bottom rejected). At pivot bar `p = n - 2`, price must pull back into PAC (`pivotLow <= pivotPacHigh` for Long / `pivotHigh >= pivotPacLow` for Short) without breaching `MediumEma ± 0.50 * ATR`. `RequireDirectionalRawCandle` defaults to `false` in code (set `true` in `v2.1_run3_hybrid.cbotset` and `v2.1_multimonth_optimal.cbotset`).
- **High/Low SL, Structural TP1/TP2 & Early BE:**
  - **Strict SL:** `triggerPivotPrice ∓ 0.20 * ATR(14)` (`0.25` in Run 3/5 presets) with no inward clamping; setups with SL outside `[0.60, 2.80] * ATR(14)` (`[1.00, 2.50]` in Run 3/5 presets) are rejected.
  - **Standalone Early BE:** `BreakevenTriggerR = 1.00R` moves SL to `BE + 0.05R` before TP1 once `+1.00R` is reached (without altering TP1 partial logic).
  - **TP1 (`50%` partial inside `[1.00R, 1.60R]`):** Skips sub-`1.00R` local micro-fractals instead of rejecting entries, selecting the nearest opposing M5 swing (`60`-bar lookback, `∓ 0.10 * ATR`) in `[1.00R, 1.60R]`, or M15 swing (`40` M15 bars) in `[1.00R, 1.60R]` if M5 has none `>= 1.00R`. Falls back to `1.25R` (`1.50R` in Run 3/5 presets) on full blue-sky or when the next swing exceeds `1.60R` (keeping distant swings for `TP2`).
  - **TP2 (`50%` runner):** Next opposing M5/M15 swing in `[max(2.00R, tp1R + 0.50R), 4.00R]`, or `min(4.00R, max(3.00R, tp1R + 0.75R))` fallback.
  - **Trailing & Exits:** `TrailMode = ConfirmedFractal` in code defaults (`PacOppositeBand` in Run 3/5 presets), opposite M5 `Trend` flip exit, and `CalculatePartialCloseVolume` safeguard for unsplittable minimum lots.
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
- [x] Add deterministic cBot & backtester unit tests (`FtmoBotCoordinatorTests`, `BacktesterTests`, **83/83** total tests) and compile Release bundle with `-p:AlgoPublish=false`.
- [x] Package ready-to-load cTrader `.cbotset` preset catalog under [ScalpingPullback.FtmoBot/presets/](ScalpingPullback.FtmoBot/presets/) (`v2.2_m15_intraday_ftmo.cbotset`, `v2.2_m15_swing_ftmo.cbotset`, `v2.1_defaults.cbotset`, `v2.1_run3_hybrid.cbotset`, `v2.1_multimonth_optimal.cbotset`, `v1_legacy_pac_arrows.cbotset`).

### Phase 3: Backtesting & Validation
- [x] Run initial Oct–Nov and Jun–Jul `m1BarsFromServer` backtests (`Runs 1–5`) comparing v1, v2, v2.1 defaults, and v2.1 hybrid across trending and choppy months.
- [x] Fetch 13-month FTMO `XAUUSD` `H1` (`6,461`), `M15` (`25,832`), `M5` (`76,681`), and active-session `M1` (`204,034`) bars via cTrader MCP (`tools/merge_mcp_bars.py`), build calibrated `.NET 6.0` exact-engine simulator ([ScalpingPullback.Backtester/](ScalpingPullback.Backtester/)), and calibrate M5 parity against Runs 1, 3, 4, 5 (**Local Gate 1**).
- [x] Diagnose full 9-month `M5` Train failure (`0 / 288` Stage 1 presets passed), implement & optimize `M15` uncapped `FastEma` runner architecture on Train (`2025-11-21..2026-08-21`), and verify once on untouched OOS (`2026-08-21..2026-11-21`), `M1OhlcConservative`, and `FtmoStress` (**Local Gate 2**).
- [x] **Deploy Release `.algo` to cTrader:** Built `ScalpingPullback.FtmoBot` in `Release` (`0` warnings/errors) and copied `ScalpingPullbackFtmoBot.algo` (`58K`, SHA-256 verified identical to the Release build output) to `/Users/phucnguyen/cAlgo/Sources/Robots/ScalpingPullbackFtmoBot.algo`.
- [ ] **Manual Gate 3 (cTrader Automate):** Open cTrader Automate, reset parameters / re-add `ScalpingPullbackFtmoBot` on `XAUUSD M15`, load [v2.2_m15_intraday_ftmo.cbotset](ScalpingPullback.FtmoBot/presets/v2.2_m15_intraday_ftmo.cbotset) (and [v2.2_m15_swing_ftmo.cbotset](ScalpingPullback.FtmoBot/presets/v2.2_m15_swing_ftmo.cbotset)), run Full 12M (`2025-11-21 .. 2026-11-21`) and OOS 3M (`2026-08-21 .. 2026-11-21`) `m1BarsFromServer` backtests, and audit logs with `tools/audit_run.py`.

---

## Backtest Log (Phase 3)

### Run 1 — Initial 1-Month Smoke Backtest (v1 PAC-Arrow Baseline, `21 Oct – 21 Nov 2026`)
- **Environment & Settings:** FTMO cTrader `XAUUSD M5`, v1 (`EntryMode = PacRecoveryArrow`, `TargetSlMode = FixedR`), `Step1`, `H1Mode = FastMediumBias`, `TrailMode = PacOppositeBand`, `$100,000` starting capital, `0.50%` base risk, **`m1BarsFromServer` data** with `0.43` fixed spread (`$30/million` commission).
- **Results (`12` trade ideas / `17` deal legs, `0` Long / `12` Short):**
  - **Net Profit / ROI:** `+$725.45` (`+0.73%`), ending balance/equity `$100,725.45`.
  - **Win Rate / Profit Factor:** `50.00%` (`6W / 6L` by idea), **PF `1.22`** (gross profit `$3,989.19`, gross loss `-$3,263.74`).
  - **Risk & FTMO Compliance:** Max Daily Loss `1.16%` (`$1,162.90` on Oct 23, 2-loss daily pause activated), Max Overall Loss `0.48%` (`$481.57`), Max Peak-to-Trough Equity DD `1.92%` (`$1,952.76`), `8` Prague trading days (`Min4 = True`), `0` emergency flattens, `0` FTMO breaches, `2` pre-US-news (`12:00 UTC`) flattens, `5` TP1 partials.

### Run 2 — v2 Initial 1-Month Smoke Backtest (`21 Oct – 21 Nov 2026`, Stale v1 Cache + Pre-v2.1 Filters)
- **Environment & Settings:** FTMO cTrader `XAUUSD M5`, `EntryMode = FractalPullback`, `TargetSlMode = SwingHighLow`, `M15Mode = FastMediumBias`, `H1Mode = Off`, `$100,000` starting capital, **`m1BarsFromServer` data** (`0.43` fixed spread, `$30/million` commission). *Note:* cTrader preserved 7 cached v1 parameters (`RequireSlowEmaFilter = True`, `MinSlAtr = 1.00`, `MaxSlAtr = 2.50`, `TrailMode = PacOppositeBand`, `SlBufferAtr = 0.25`, `MinEmaGapAtr = 0.25`, `MinPrimaryWarmupBars = 600`).
- **Results (`5` trade ideas / `6` deal legs, `2` Long / `3` Short):**
  - **Net Profit / ROI:** `-$1,836.08` (`-1.84%`), ending balance `$98,163.92`, equity `$98,163.90`.
  - **Win Rate / Profit Factor:** `20.00%` (`1W / 4L`), **PF `0.18`** (gross profit `$389.66`, gross loss `-$2,225.74`).
  - **Risk & FTMO Compliance:** Max Daily Loss `0.63%` (`$627.20`), Max Overall Loss `1.84%` (`$1,836.10`), Peak-to-Trough Equity DD `2.38%` (`$2,397.33`), `5` Prague trading days (`Min4 = True`), `0` emergency flattens, `0` FTMO breaches, `1` TP1 partial.
- **Diagnostics Leading to v2.1 Fixes:** `538` in-session non-ambiguous fractals collapsed to `5` trades (`-52` `Raw M5 candle not directional`, `-45` `Nearest swing target below min R:R`). `4/5` trades reached `+1.34R`–`+1.97R` MFE, but `3` turned into full SLs because BE waited on uncapped structural TP1 (`1.73R`–`3.29R`).

### Run 3 — v2.1 Hybrid 1-Month Backtest (`21 Oct – 21 Nov 2026`, `v2.1_run3_hybrid.cbotset`)
- **Environment & Settings:** FTMO cTrader `XAUUSD M5`, v2.1 TP1/BE (`MinTp1R = 1.00`, `MaxTp1R = 1.60`, `BreakevenTriggerR = 1.00`) paired with `SlowEma = True`, `DirCandle = True`, `SlAtr = [1.00, 2.50]`, `SlBuffer = 0.25`, `MinEmaGap = 0.25`, `TrailMode = PacOppositeBand`, `H1Mode = Off`, **`m1BarsFromServer` data** (`0.43` spread, `$30/million` commission). *(Reproduced identically across two runs.)*
- **Results (`36` trade ideas / `54` deal legs, `7` Long / `29` Short):**
  - **Net Profit / ROI:** **`+$4,762.94` (`+4.76%`)**, ending balance `$104,762.94`, equity `$104,762.90`.
  - **Win Rate / Profit Factor:** **`52.78%`** (`19W / 17L`), **PF `1.63`**, `18` TP1 partials (`8` TP2s `+$8,236.29`, `6` TP1+Trail `+$2,795.74`, `4` TP1+BE `+$1,163.42`, `1` pre-TP1 `12:00 UTC` flatten `+$172.25`, `4` Early-BE scratches `-$159.15` saving `~$1,840`, `13` Full SLs `-$7,445.61`).
  - **Direction Split:** Shorts `29` (`17W / 12L`, `58.6%` WR, `+$6,384.83`, **PF `2.17`**); Longs `7` (`2W / 5L`, `28.6%` WR, `-$1,621.89`, PF `0.25`).
  - **Risk & FTMO Compliance:** Max Daily Loss `1.07%` (`$1,071.78`), Max Overall Loss `1.22%` (`$1,215.96`), Peak-to-Trough Equity DD `2.92%` (`$3,040.05`), `17` Prague trading days (`Min4 = True`), `0` emergency flattens, `0` FTMO breaches, `2` `12:00 UTC` flattens.

### Run 4 — v2.1 Pure Defaults A/B Backtest (`21 Oct – 21 Nov 2026`, `v2.1_defaults.cbotset`)
- **Environment & Settings:** FTMO cTrader `XAUUSD M5`, pure v2.1 defaults (`SlowEma = False`, `DirCandle = False`, `SlAtr = [0.60, 2.80]`, `SlBuffer = 0.20`, `MinEmaGap = 0.20`, `Tp1R = 1.25`, `TrailMode = ConfirmedFractal`), **`m1BarsFromServer` data** (`0.43` spread, `$30/million` commission).
- **Results (`47` trade ideas / `66` deal legs, `11` Long / `36` Short):**
  - **Net Profit / ROI:** `-$721.42` (`-0.72%`), ending balance `$99,278.58`, equity `$99,278.60`.
  - **Win Rate / Profit Factor:** `40.43%` (`19W / 28L`), **PF `0.95`**, `25` Full SLs (`-$14,333.71`), `10` TP2s (`+$10,114.29`), `5` TP1+Trail (`+$2,647.96`, avg `+$529.59`), `4` TP1+BE (`+$1,232.04`), `3` Early-BE scratches (`-$382.00`).
  - **Direction & SL Split:** Shorts `36` (`16W / 20L`, `+$2,078.46`, PF `1.19`); Longs `11` (`3W / 8L`, `-$2,799.88`, PF `0.31`). Stops `< $8` lost `-$6,055.36` (`8W / 20L`, `28.6%` WR) while stops `>= $8` earned `+$5,333.94` (`11W / 8L`, `57.9%` WR).
  - **Risk & Diagnostics:** Max Daily Loss `1.24%` (`$1,240.46`), Max Overall Loss `1.78%` (`$1,780.20`), Peak-to-Trough Equity DD `3.04%` (`$3,098.12`, triggered `3%` DD throttle), `20` trading days, `1,101` daily 2-loss lockout bars (vs `514` in Run 3), `0` FTMO breaches.

### Run 5 — Multi-Month Stress Test (`01 Jun – 10 Jul 2026`, `v2.1_multimonth_optimal.cbotset`)
- **Environment & Settings:** FTMO cTrader `XAUUSD M5`, `v2.1_multimonth_optimal.cbotset` (Run 3 Hybrid settings + `StopOnChallengeTargetReached = False`), **`m1BarsFromServer` data**.
- **Results (`42` trades before internal halt, `12` Long / `30` Short):**
  - **Net Profit / ROI:** `-$6,512.88` (`-6.51%`, peaked `+$1,345.25` in Week 23 before June–July chop).
  - **Win Rate / Profit Factor:** `23.8%` (`10W / 32L`), **PF `0.50`**, `28` Full SLs (`-$12,696.40`), `3` Early-BE scratches (`-$159.71`), `3` TP2s (`+$3,527.47`), `4` TP1+Trail (`+$1,706.24`), `3` TP1+BE (`+$1,273.89`).
  - **Direction & SL Split:** Shorts `30` (`9W / 21L`, `30.0%` WR, `-$3,273.88`, PF `0.66`); Longs `12` (`1W / 11L`, **`8.3%` WR**, `-$3,239.00`, PF `0.04`). Trades with `SL < $6` went `0W / 8L` (`0.0%` WR, `-$3,460.28`).
  - **FTMO Guardrails Verified Live:** `-3.0%` DD throttle automatically halved risk to `0.25%` from `PID27` (`29 Jun`) onward, and `-6.50%` internal max loss triggered `EMERGENCY FLATTEN` cleanly on `PID42` (`10 Jul 03:42 UTC`, `6.51%`), preventing an FTMO `-10%` breach.

---

## Key Empirical Findings (Runs 1–5)

1. **`03:00–05:59 UTC` (`10:00–12:59 ICT`) Asian Lunch / Pre-Frankfurt Chop Is Consistently Toxic:**
   - Across both independent test periods, `03:00–05:59 UTC` went **`1W / 19L` (`5.0%` WR, `-$8,076.72`)** in Jun–Jul (Run 5) and **`-$638.84`** in Oct–Nov (Run 3) — **`-$8,715.56` combined**.
   - Conversely, **`06:00–09:59 UTC` (`13:00–16:59 ICT`, Frankfurt + London Morning)** was profitable in **both** regimes: **`+$916.00`** (PF `1.28`) during Run 5's chop and **`+$5,010.20`** (`73.3%` WR) in Run 3 — **`+$5,926.20` combined** (`29` trades). (`02:00 UTC` was mildly positive in both: `+$391.58` and `+$647.84`, `+$1,039.42` combined.)
2. **Macro `H1Mode = FastMediumBias` (`H1 EMA 89 vs 200`) Prevents Dead-Cat-Bounce Longs:**
   - Disabling `H1Mode` let Longs fight Gold's `$4,483 → $3,582` bear market: **`1W / 11L` (`-\$3,239.00`, PF `0.04`)** in Run 5 and **`2W / 5L` (`-\$1,621.89`, PF `0.25`)** in Run 3 (**`3W / 16L`, `-\$4,860.89` combined**). Run 1's `0 Longs` was protective macro filtering, not a bug.
3. **Entry & Stop-Width Quality Filters (`SlowEma`, `DirCandle`, `SlBuffer = 0.25`, `MinSlAtr = 1.00`) Are Essential:**
   - Direct A/B comparison (Run 3 vs Run 4) showed relaxing those filters added `0` winners and `+11` pure losers (`+4.76%` PF `1.63` vs `-0.72%` PF `0.95`), doubled daily 2-loss tilt lockouts (`1,101` vs `514` bars), and exposed tight `< $6` stops (`0W / 8L`, `-$3,460` in Run 5) to Gold wick noise.
4. **v2.1 Trade Management (`MinTp1R = 1.0`, `MaxTp1R = 1.6`, `BreakevenTriggerR = 1.0`) Is Validated:**
   - Solved Run 2's rejection bottleneck and protected winners without choking runners (`10/14` early-BE trades in Run 3 still reached TP1). Meanwhile, `ConfirmedFractal` trailing delivered strong per-runner payouts in Run 4 (`10` TP2s, `+$529.59` avg trailed runner) and warrants a clean A/B check once entry window & H1 filters are fixed.
5. **Next Validation Hypothesis (Untested Counterfactual):**
   - Counterfactually filtering Run 5 (`Jun–Jul`) to `06:00–09:59 UTC` + Short (`H1`-aligned) flips **`-\$6,512.88` (PF `0.50`)** to **`+\$1,719.66` (PF `1.69`, `5W / 7L`)**. This remains an untested counterfactual until validated in a fresh 6–12 month M1-bar run covering both bullish and bearish Gold regimes with **`SessionStartHourUtc = 6` + `H1Mode = FastMediumBias`**.

---

## Local 13-Month MCP Backtester Calibration & M15 Optimization (2025-11-21 .. 2026-11-21)

### Historical Dataset & Calibrated Parity (Gate 1)
- **FTMO MCP Data Cached (`data/`, gitignored):** `H1 = 6,461` bars, `M15 = 25,832` bars, `M5 = 76,681` bars (`2025-10-20 .. 2026-11-20`), `M1 = 204,034` active-session bars (`01:50–15:00 UTC` weekdays `2025-11-21 .. 2026-11-20`).
- **M5 Calibration (`M1Open | GapFill | $0.43 spread | $30/M-side`, exact engine):**
  - Run 1 (`v1_legacy_pac_arrows`): Sim `12T (0L/12S), +\$534.49, PF 1.16` vs cTrader `12T, +\$725.45, PF 1.22`
  - Run 3 (`v2.1_run3_hybrid`): Sim `34T (7L/27S), +\$4,001.85, PF 1.56` vs cTrader `36T, +\$4,762.94, PF 1.63`
  - Run 4 (`v2.1_defaults`): Sim `44T (8L/36S), -\$508.41, PF 0.96` vs cTrader `47T, -\$721.42, PF 0.95`
  - Run 5 (`Jun–Jul Stress`): Sim `40T (12L/28S), -\$5,233.39, PF 0.58` vs cTrader `42T, -\$6,512.88, PF 0.50`
- **M5 Full 9-Month Train Failure Diagnosis (`2025-11-21 .. 2026-08-21`):**
  - **`0 / 288`** Stage 1 `M5 FractalPullback` presets qualified (best PF `0.87`, `-\$6,513`, `PeakDD 8.31%`), and **`0 / 144`** uncapped `M5 PacRecoveryArrow` sweeps held cross-regime profitability (all top M5 rows collapsed to `H2 PF 0.32–0.55`). Root cause: `~\$0.70/oz` round-trip friction on tight `M5` stops (`10–14%` of `1R`) plus early `1.00R` BE (`-\$1,551` on `2W/22L`), `50%` partial at `1.25R`, and `12:00 UTC` flatten cutting Gold trend tails.

### Validated M15 Dual-Track Optimization (`Train 9M` -> Untouched `OOS 3M` & `Full 12M`, `0.50%` Risk)
*(Local calibrated `ScalpingPullback.Backtester` results using exact `FtmoBotCoordinator` + `PullbackFtmoStrategy`; manual cTrader Automate verification still pending.)*

- **`v2.2_m15_intraday_ftmo.cbotset` (Track A — Daily Flatten `20:00 UTC`, `SlBuf=0.35`, `SlAtr=[0.80, 2.20]`, `FastEma` Trail):**
  - **Train (9M, `M5OhlcCons`):** `106T, 34.9% WR, PF 1.89, +21.10% (+\$21,100.84), PeakDD 3.57%, MaxDaily 1.00%, S1Pass 81.2%, S2Pass 74.4%, Breach 0.0%, ExTop3 +\$7,289` (`Half1 PF 1.31 / Half2 PF 2.66`)
  - **Untouched OOS (3M, `2026-08-21..2026-11-21`):** Default `38T, PF 1.73, +\$5,786.80, PeakDD 6.18%, MaxDaily 0.95%`; `M1OhlcCons` `+\$5,783.10`; `FtmoStress ($0.58 spread, $0.15 slip, $45/M)` `38T, PF 1.64, +\$5,247.09`
  - **Full 12M (`--no-target-stop`):** `144T, 34.7% WR, PF 1.85, +26.89% (+\$26,887.64), PeakDD 5.16%, MaxDaily 1.00%, S1Pass 75.2%, S2Pass 58.7%, Long +\$8,177 / Short +\$18,711`; Stress `PF 1.76, +\$24,953.61`
  - **Step 1 Challenge Run (`StopOnChallengeTargetReached = True`, start `2025-11-21`):** `+11.18% (+\$11,181.74)` in `80T / 61` trading days, `PeakDD 3.57%, MaxDaily 1.00%`
- **`v2.2_m15_swing_ftmo.cbotset` (Track B — Weekend Flatten Fri `20:00 UTC`, `SlBuf=0.15`, `SlAtr=[0.80, 3.00]`, `FastEma` Trail):**
  - **Train (9M, `M5OhlcCons`):** `98T, 27.6% WR, PF 2.12, +21.87% (+\$21,873.51), PeakDD 5.46%, MaxDaily 1.74%, S1Pass 80.1%, S2Pass 41.5%, Breach 0.0%, ExTop3 +\$5,281` (`Half1 PF 1.97 / Half2 PF 2.31`)
  - **Untouched OOS (3M, `2026-08-21..2026-11-21`):** Default `35T, PF 1.73, +\$4,830.80, PeakDD 5.44%, MaxDaily 0.75%`; `M1OhlcCons` `+\$4,828.39`; `FtmoStress` `36T, PF 1.49, +\$3,585.52`
  - **Full 12M (`--no-target-stop`):** `133T, 27.1% WR, PF 2.02, +26.70% (+\$26,704.31), PeakDD 5.46%, MaxDaily 1.74%, S1Pass 59.1%, S2Pass 38.0%, Long +\$9,661 / Short +\$17,044`; Stress `PF 1.88, +\$24,290.70`
  - **Step 1 Challenge Run (`StopOnChallengeTargetReached = True`, start `2025-11-21`):** `+11.74% (+\$11,735.58)` in `51T / 38` trading days, `PeakDD 4.27%, MaxDaily 1.22%`
