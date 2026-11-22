# Scalping PullBack FTMO Strategy v2 (XAUUSD M5 — Fractal Swing Pullback)

This document defines the **v2 Fractal Swing Pullback** trading strategy built on **Scalping PullBack Tool R1.1** ([ScalpingPullback.algo.cs](ScalpingPullback.algo.cs) and [Shared/ScalpingMath.cs](Shared/ScalpingMath.cs)), designed specifically to pass the **FTMO 2-Step Challenge** while avoiding US-session news volatility.

The earlier **v1 PAC Recovery Arrow** rules remain selectable via configuration (`EntryMode = PacRecoveryArrow`, `TargetSlMode = FixedR`) for head-to-head A/B backtesting.

---

## 1. Market, Timeframes, and Session Window

| Setting | Value | Rationale |
| :--- | :--- | :--- |
| **Instrument** | `XAUUSD` (Gold) | High intraday liquidity during Asian/London overlap and London session |
| **Execution Timeframe** | `M5` | Confirmed fractal pullback trigger, structural SL, and swing/fractal trade management |
| **Higher Timeframe (HTF)** | `M15` (`FastMediumBias`) | Mid-term intraday trend bias without multi-week H1 EMA 200 lag (`H1Mode = Off` by default, configurable) |
| **Calculation Candles** | **Heikin Ashi (`UseHaCandles = true`)** | Smoother PAC & EMA mid-term trend; fractals always use **raw** highs/lows |
| **Trading Window** | **09:00–17:00 Vietnam Time (ICT, UTC+7)** | **02:00–10:00 UTC** — covers Tokyo/Singapore afternoon, Frankfurt open, and London morning/midday while stopping new entries before NY/US macro news |

- **Outside Session & Pre-US-News Flatten:** No new trades are opened outside `02:00–10:00 UTC`. Between `10:00` and `12:00 UTC` (`17:00–19:00 ICT`), existing open positions continue to be managed (TP1 partial close, breakeven move, confirmed-fractal trailing stop). At `ForceFlattenUtc = 12:00 UTC` (`19:00 ICT`), any remaining open trade is closed cleanly before major US macro releases (`12:30 / 13:30 UTC`).

---

## 2. Indicator Signals Mapped to Strategy Rules (v2)

All core math reuses `ScalpingMath` directly to stay aligned with the chart indicator:

- **Price Action Channel (PAC):** `EMA(34)` of HA High, HA Low, and HA Close.
- **Mid-Term EMA Ribbon:** `Fast EMA (89)` and `Medium EMA (200)` of HA Close (`Slow EMA (600)` disabled by default via `RequireSlowEmaFilter = false`).
- **Confirmed Fractals (Raw Candles):**
  - Bill Williams 5-bar fractals (`FilterIdealFractals = false`) confirmed on closed bar `n` for pivot `p = n - 2` using **raw** bar highs (`IsTop`) and lows (`IsBottom`).
  - `IndicatorTracker` captures pivot-bar indicator context (`PacHigh`, `PacLow`, `MediumEma`, `ATR`) and maintains a rolling history of the last `20` confirmed M5 and M15 swing highs/lows (`SwingPoint`).
- **Primary Entry Trigger (`EntryMode = FractalPullback`):**
  - **Buy (`+1`):** Closed M5 bar `n` confirms a new raw **Bottom Fractal (`▲`)** at pivot `p = n - 2`.
  - **Sell (`-1`):** Closed M5 bar `n` confirms a new raw **Top Fractal (`▼`)** at pivot `p = n - 2`.
  - **Ambiguity Guard:** If bar `n` simultaneously confirms both a top and bottom fractal, skip.

---

## 3. Multi-Layer Entry Filters (Quality Gate)

A newly confirmed M5 fractal pivot (`+1` or `-1`) triggers an entry **only if all** conditions pass:

1. **Warmup & Liquidity Gate:**
   - M5 has at least `250` bars loaded (or `600` if `RequireSlowEmaFilter = true`); M15 has at least `200` bars loaded.
   - Current time is inside `02:00–10:00 UTC` (09:00–17:00 ICT).
   - Spread `<= 0.60` price units (and `<= 25%` of M5 `ATR(14)`).
   - At least `2` closed M5 bars (`10` minutes) since the last trade closed, and `MaxOpenPositions == 1`.
2. **Mid-Term Trend Confluence (`M5` and `M15`):**
   - **M5 Mid-Term Ribbon:**
     - **Long:** `FastEma(89) > MediumEma(200)` AND `PacClose(34) > MediumEma(200)` (permits valid pullbacks where outer PAC edges temporarily dip yellow).
     - **Short:** `FastEma(89) < MediumEma(200)` AND `PacClose(34) < MediumEma(200)`.
   - **Ribbon Separation Filter:** `|FastEma(89) - MediumEma(200)| >= 0.20 * ATR(14)` to avoid flat, tangled EMA chop.
   - **M15 Mid-Term Bias (`M15Mode = FastMediumBias`):** `M15 FastEma(89) > M15 MediumEma(200)` for Longs, `<` for Shorts (`StrictTrend` or `Off` selectable).
   - **Optional Macro Filters:** `H1Mode = Off` and `RequireSlowEmaFilter = false` by default (configurable for A/B comparison).
3. **Pullback Location & Confirmation Quality (evaluated at pivot bar `p = n - 2`):**
   - **Pullback-to-PAC (`RequirePullbackToPac = true`):** Triggering bottom fractal must wick into/below `pivotPacHigh` (`pivotLow <= pivotPacHigh`) for Longs; top fractal must wick into/above `pivotPacLow` (`pivotHigh >= pivotPacLow`) for Shorts.
   - **Medium EMA Boundary Hold (`MaxPivotBelowMediumEmaAtr = 0.50`):** `pivotLow >= pivotMediumEma - 0.50 * pivotAtr` (Long) or `pivotHigh <= pivotMediumEma + 0.50 * pivotAtr` (Short) so broken trends are rejected.
   - **Directional Raw Candle (`RequireDirectionalRawCandle = true`):** The confirming M5 bar `n` must close in the trade direction (`RawClose > RawOpen` for Long, `RawClose < RawOpen` for Short).

---

## 4. High/Low Stop Loss, Structural Take Profit & Runner Management

### Strict Structural Stop Loss (`TargetSlMode = SwingHighLow`)
- **Long SL:** `ConfirmedBottomPivotLow - 0.20 * ATR(14)`
- **Short SL:** `ConfirmedTopPivotHigh + 0.20 * ATR(14)`
- **No Inward Clamping — Geometry Rejection:** Unlike v1, SL is **never** pulled inside the triggering swing pivot. Instead, the entry is **rejected** if true SL distance falls below `0.60 * ATR(14)` (oversized lot / spread noise risk) or exceeds `2.80 * ATR(14)` (wide spike).

### Two-Stage Structural Take Profit (`MinTp1R = 1.20R` Gate)
1. **TP1 Partial Close (50% + Breakeven `+0.05R`):**
   - Searches confirmed opposing **M5** swing highs/lows ahead of entry within `MaxSwingTargetLookbackBars = 60` bars (`swingLevel ∓ 0.10 * ATR(14)`).
   - **M5 Blue-Sky Fallback:** If no qualifying M5 opposing swing lies ahead of entry, checks the nearest confirmed opposing **M15** swing within `MaxM15SwingTargetLookbackBars = 40` M15 bars.
   - **Minimum R:R Gate:** If the nearest opposing swing gives `< 1.20R`, **reject the entry**.
   - **Distant / Full Blue-Sky Handling:** If the nearest opposing swing exceeds `MaxTp2R - 0.50` (`3.50R`), or if neither M5 nor M15 has an overhead/underfoot swing ahead of entry, TP1 falls back to `Tp1R = 1.50R`.
   - When TP1 fills: close **50%** (subject to `CalculatePartialCloseVolume` minimum lot safety) and move SL to **Breakeven + 0.05R**.
2. **TP2 Runner (Remaining 50%):**
   - Searches M5 and M15 opposing swings strictly beyond `TP1` whose distance lies within `[max(MinTp2R = 2.20R, tp1R + 0.50R), MaxTp2R = 4.00R]`, picking the nearest qualifying structural level.
   - If none falls in that window, sets hard TP2 at `min(MaxTp2R, max(Tp2R = 3.00R, tp1R + 0.75R))`.
   - Checked prior to TP1 on price spikes so gaps through TP2 close 100% immediately.
3. **Confirmed-Fractal Trailing & Protection (`TrailMode = ConfirmedFractal`):**
   - Active after TP1 hits (`TrailAfterTp1Only = true`): on each closed M5 bar, monotonically tighten SL behind newly confirmed raw **Bottom Fractal** `- 0.20 * ATR(14)` (Long) or **Top Fractal** `+ 0.20 * ATR(14)` (Short).
   - **Trend-Flip & Pre-News Protection:** If full M5 `ScalpingMath.Trend` flips opposite (`-direction`), or `ForceFlattenUtc` (`12:00 UTC` / `19:00 ICT`) is reached, exit remaining exposure at market.

---

## 5. FTMO 2-Step Challenge Risk Rules

| Parameter | Strategy Guard | FTMO Rule |
| :--- | :--- | :--- |
| **Base Risk per Trade** | **0.50%** of effective balance (`min(initial, currentBalance, currentEquity)`) | — |
| **Drawdown Risk Throttle** | Halve risk to **0.25%** if total drawdown `>= 3.0%` | — |
| **Internal Daily Loss Limit** | **-2.50%** block new entries / **-3.50%** emergency flatten | **-5.00%** max daily loss (resets 00:00 Prague CE(S)T) |
| **Internal Max Overall Loss** | **-6.50%** hard trading halt | **-10.00%** max total loss |
| **Daily Profit Lock** | Stop new entries once realized daily P&L `>= +2.00%` | Protects strong days from overtrading |
| **Daily Overtrading Guards** | Max **4 trades/day**; pause day after **2 consecutive losses** | — |
| **Challenge Targets** | Step 1: **+10.0%** (with +0.1% buffer) / Step 2: **+5.0%** (with +0.1% buffer); tracks distinct Prague `TradingDaysCount` | Step 1: +10% / Step 2: +5%, min 4 trading days |

---

## 6. Switching v1 Legacy Mode (A/B Backtesting) & Implementation Reference

- **A/B Testing v1 vs v2:** To reproduce the v1 Run 1 configuration in code or cTrader, call `StrategyConfig.CreateXauUsdM5FtmoV1Legacy()` or set `EntryMode = PacRecoveryArrow`, `TargetSlMode = FixedR`, `M15Mode = StrictTrend`, `H1Mode = FastMediumBias`, `RequireSlowEmaFilter = true`, `MinPrimaryWarmupBars = 600`, `MinEmaGapAtr = 0.25`, `SlBufferAtr = 0.25`, `MinSlAtr = 1.00`, `MaxSlAtr = 2.50`, and `TrailMode = PacOppositeBand`.
- **Strategy Engine:** [ScalpingPullback.Strategy/](ScalpingPullback.Strategy/) (`cAlgo.Strategies`) implements `IndicatorTracker`, `PullbackFtmoStrategy`, and `FtmoRiskManager`.
- **FTMO cBot:** [ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/) (`cAlgo.Robots`) wraps the strategy engine in `ScalpingPullbackFtmoBot` and `FtmoBotCoordinator` with no-lookahead `H1` → `M15` → `M5` closed-bar syncing, tick-normalized structural SL/TP1/TP2 preservation across slippage, restart comment reconciliation (`PositionCommentMetadata`), and structured `FTMO_SUMMARY` / `FTMO_DAILY` audit logs via `FtmoRunAudit`.
