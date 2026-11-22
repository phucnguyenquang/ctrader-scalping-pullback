# Project Status & Roadmap

**Goal:** Build and validate a strategy derived from **Scalping PullBack Tool R1.1** and apply it to a new FTMO-compliant cTrader cBot designed to pass the **FTMO 2-Step Challenge**.

---

## Phase Roadmap

| Phase | Scope | Status | Verification |
| :--- | :--- | :--- | :--- |
| **Phase 0: Indicator Port** | `ScalpingPullback.algo.cs` + `Shared/ScalpingMath.cs` | **Complete** | Builds (`0` warnings/errors), 55 indicator/timing/layout/legacy-bot tests pass; loaded visually in cTrader 5.9.162 ([VISUAL_TEST.md](VISUAL_TEST.md)) |
| **Phase 1: Standalone Strategy (v2.1)** | [STRATEGY.md](STRATEGY.md) + `ScalpingPullback.Strategy/` (`cAlgo.Strategies`) | **Complete** | **v2.1 Fractal Swing Pullback** (skips sub-`1.00R` micro-swings, caps TP1 at `[1.00R, 1.60R]`, adds standalone `1.00R` BE, relaxes bar `p+2` directional gate; v1 selectable for A/B tests); builds (`0` warnings/errors), **78/78 total tests passing** |
| **Phase 2: New FTMO cBot (v2.1)** | Fresh cTrader cBot wrapping `cAlgo.Strategies` ([ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/), ignoring legacy `ScalpingPullback.Bot/`) | **Complete** | Exposes `MaxTp1R`, `BreakevenTriggerR`, and v2.1 defaults + startup config echo; includes 4 validated `.cbotset` presets under `ScalpingPullback.FtmoBot/presets/`; bundles `ScalpingPullback.Strategy.dll` into Release `ScalpingPullbackFtmoBot.algo` (`-p:AlgoPublish=false`), installed locally at `/Users/phucnguyen/cAlgo/Sources/Robots/ScalpingPullbackFtmoBot.algo` |
| **Phase 3: Backtest & FTMO Validation** | XAUUSD M5 `m1BarsFromServer` (M1 bar opening) backtests across market regimes | **In Progress** | **5 M1-bar backtests (`Runs 1–5`) completed** and logged below; next test evaluates **`06:00–10:00 UTC` + `H1Mode = FastMediumBias`** across a 6–12 month bull+bear window |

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
- [x] Add deterministic cBot integration/adapter unit tests (`FtmoBotCoordinatorTests`, **78/78** total tests) and compile Release bundle with `-p:AlgoPublish=false`.
- [x] Package ready-to-load cTrader `.cbotset` preset catalog under [ScalpingPullback.FtmoBot/presets/](ScalpingPullback.FtmoBot/presets/) (`v2.1_defaults.cbotset`, `v2.1_run3_hybrid.cbotset`, `v2.1_multimonth_optimal.cbotset`, `v1_legacy_pac_arrows.cbotset`).

### Phase 3: Backtesting & Validation
- [x] Run initial Oct–Nov and Jun–Jul `m1BarsFromServer` backtests (`Runs 1–5`) comparing v1, v2, v2.1 defaults, and v2.1 hybrid across trending and choppy months.
- [ ] Run **6–12 month** `m1BarsFromServer` (M1 bar opening) backtests on cTrader `XAUUSD M5` testing **`06:00–10:00 UTC` (`13:00–17:00 ICT`) + `H1Mode = FastMediumBias`** (with `StopOnChallengeTargetReached = false`) across both bullish and bearish Gold regimes *(full tick data is too heavy locally)*.
- [ ] Verify max daily loss stays `< 3.5%` and max overall drawdown stays `< 6.5%` across the full 6–12 month sample, and measure days to Step 1 (`+10%`) / Step 2 (`+5%`).
- [ ] A/B compare `TrailMode = PacOppositeBand` vs `ConfirmedFractal` on the winning multi-month configuration before locking final code defaults.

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
   - Counterfactually filtering Run 5 (`Jun–Jul`) to `06:00–09:59 UTC` + Short (`H1`-aligned) flips **`-$6,512.88` (PF `0.50`)** to **`+$1,719.66` (PF `1.69`, `5W / 7L`)**. This remains an untested counterfactual until validated in a fresh 6–12 month M1-bar run covering both bullish and bearish Gold regimes with **`SessionStartHourUtc = 6` + `H1Mode = FastMediumBias`**.
