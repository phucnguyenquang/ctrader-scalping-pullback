# Scalping PullBack FTMO Strategy (XAUUSD M5)

This document defines the trading strategy built from **Scalping PullBack Tool R1.1** ([ScalpingPullback.algo.cs](ScalpingPullback.algo.cs) and [Shared/ScalpingMath.cs](Shared/ScalpingMath.cs)), designed specifically to pass the **FTMO 2-Step Challenge** while avoiding US-session news volatility.

---

## 1. Market, Timeframes, and Session Window

| Setting | Value | Rationale |
| :--- | :--- | :--- |
| **Instrument** | `XAUUSD` (Gold) | High intraday liquidity during Asian/London overlap and London session |
| **Execution Timeframe** | `M5` | Primary pullback-recovery signal, structural SL, and trade management |
| **Higher Timeframes (HTF)** | `M15` + `H1` | Multi-timeframe trend alignment filter |
| **Calculation Candles** | **Heikin Ashi (`UseHaCandles = true`)** | Smoother PAC & EMA trend transitions; fractals still use **raw** highs/lows |
| **Trading Window** | **09:00–17:00 Vietnam Time (ICT, UTC+7)** | **02:00–10:00 UTC** — covers Tokyo/Singapore afternoon, Frankfurt open, and London morning/midday while stopping new entries before NY/US macro news |

- **Outside Session & Pre-US-News Flatten:** No new trades are opened outside `02:00–10:00 UTC`. Between `10:00` and `12:00 UTC` (`17:00–19:00 ICT`), existing open positions continue to be managed (TP1 partial close, breakeven move, trailing stop). At `ForceFlattenUtc = 12:00 UTC` (`19:00 ICT`), any remaining open trade is closed cleanly before major US macro releases (`12:30 / 13:30 UTC`).

---

## 2. Indicator Signals Mapped to Strategy Rules

All core math reuses `ScalpingMath` directly to stay aligned with the chart indicator:

- **Price Action Channel (PAC):** `EMA(34)` of HA High, HA Low, and HA Close.
- **EMA Ribbon:** `Fast EMA (89)`, `Medium EMA (200)`, and `Slow EMA (600)` of HA Close.
- **Trend State (`ScalpingMath.Trend`):**
  - **Bullish (`+1`, Green):** `FastEma(89) > MediumEma(200)` AND `PacLow(34) > MediumEma(200)`
  - **Bearish (`-1`, Red):** `FastEma(89) < MediumEma(200)` AND `PacHigh(34) < MediumEma(200)`
  - **Transition (`0`, Yellow):** Everything else → **No new trades**
- **Pullback Recovery Trigger (`ArrowDirection` on Closed M5 Bar):**
  - **Buy (`+1`):** `Trend == +1`, HA `Close` closed below `PacClose` within the last `Lookback = 3` bars, and the newly closed M5 bar exits upward (`haOpen < PacHigh && haClose > PacHigh`), transitioning `_trade` from `0` to `+1`.
  - **Sell (`-1`):** `Trend == -1`, HA `Close` closed above `PacClose` within the last `Lookback = 3` bars, and the newly closed M5 bar exits downward (`haOpen > PacLow && haClose < PacLow`), transitioning `_trade` from `0` to `-1`.
- **Confirmed Fractals (Raw Candles):**
  - Bill Williams 5-bar fractals (`FilterIdealFractals = false`) confirmed at bar `n` for pivot `n - 2` using **raw** bar highs and lows.

---

## 3. Multi-Layer Entry Filters (Quality Gate)

A closed-bar M5 recovery arrow (`+1` or `-1`) triggers an entry **only if all** conditions pass:

1. **Warmup & Liquidity Gate:**
   - M5 has at least `600` bars loaded (so EMA 600 is stabilized); M15 and H1 have at least `200` bars loaded.
   - Current time is inside `02:00–10:00 UTC` (09:00–17:00 ICT).
   - Spread `<= 0.60` price units (or `<= 25%` of M5 `ATR(14)`).
   - At least `2` closed M5 bars (`10` minutes) since the last trade closed, and `MaxOpenPositions == 1`.
2. **HTF Confluence (`M15` and `H1`):**
   - `M15` indicator `Trend == direction` (`+1` for Buy, `-1` for Sell).
   - `H1` alignment defaults to `FastMediumBias` (`H1 FastEma(89) > MediumEma(200)` for Buy, `<` for Sell), preventing valid M5/M15 pullbacks from being blocked during temporary H1 PAC consolidations (also configurable to `StrictTrend` or `Off`).
3. **Macro & Ribbon Quality:**
   - **Slow EMA (600) Filter:** M5 HA Close must be above `SlowEma(600)` for Buys, and below `SlowEma(600)` for Sells.
   - **Ribbon Separation Filter:** `|FastEma(89) - MediumEma(200)| >= 0.25 * ATR(14)` to avoid flat, tangled EMA chop.
4. **Price Action & Anti-Chasing:**
   - **Raw Candle Confirmation:** The newly closed raw M5 bar must close in the trade direction (`RawClose > RawOpen` for Buy, `RawClose < RawOpen` for Sell).
   - **No Overextension:** Distance from `RawClose` to `PacClose` must be `<= 1.80 * ATR(14)` so spikes are not chased.

---

## 4. Stop Loss, Take Profit & Runner Management

### Structural Stop Loss
- **Long SL:** `min(RecentFractalBottom, PacLow) - 0.25 * ATR(14)`
- **Short SL:** `max(RecentFractalTop, PacHigh) + 0.25 * ATR(14)`
- **Fractal Freshness (`MaxFractalAgeBars = 20`):** Only confirmed fractals formed within the last `20` M5 bars are used as anchors; older fractals fall back to `PacLow` / `PacHigh`.
- **ATR Bounds:** Clamped to `[1.0 * ATR(14), 2.5 * ATR(14)]` from entry price so risk distance stays realistic relative to Gold's intraday volatility.

### Two-Stage Exit Plan
1. **TP1 Partial Close (+1.5R):**
   - Close **50%** of the position at `1.5R` (if `CalculatePartialCloseVolume` confirms both closed and remaining volume meet `minVolume`; otherwise keep full size and still move SL to breakeven).
   - Move Stop Loss to **Breakeven + 0.05R** to cover spread/commissions.
2. **TP2 Runner (Remaining 50%):**
   - Hard Take Profit at **3.0R** (checked before TP1 so price spikes straight through TP2 close 100% immediately).
   - **Trailing Stop (Active after TP1):** On each closed M5 bar, monotonically tighten SL behind `PacLow - 0.25 * ATR(14)` (Long) or `PacHigh + 0.25 * ATR(14)` (Short).
   - **Trend-Flip & Pre-News Protection:** If M5 `Trend` flips completely opposite (`-direction`), or `ForceFlattenUtc` (`12:00 UTC` / `19:00 ICT`) is reached, exit the remaining position at market.

---

## 5. FTMO 2-Step Challenge Risk Rules

| Parameter | Strategy Guard | FTMO Rule |
| :--- | :--- | :--- |
| **Base Risk per Trade** | **0.50%** of effective balance (`min(initial, current)`) | — |
| **Drawdown Risk Throttle** | Halve risk to **0.25%** if total drawdown `>= 3.0%` | — |
| **Internal Daily Loss Limit** | **-2.50%** block new entries / **-3.50%** emergency flatten | **-5.00%** max daily loss (resets 00:00 Prague CE(S)T) |
| **Internal Max Overall Loss** | **-6.50%** hard trading halt | **-10.00%** max total loss |
| **Daily Profit Lock** | Stop new entries once realized daily P&L `>= +2.00%` | Protects strong days from overtrading |
| **Daily Overtrading Guards** | Max **4 trades/day**; pause day after **2 consecutive losses** | — |
| **Challenge Targets** | Step 1: **+10.0%** (with +0.1% buffer) / Step 2: **+5.0%** (with +0.1% buffer); tracks distinct Prague `TradingDaysCount` | Step 1: +10% / Step 2: +5%, min 4 trading days |

---

## 6. Implementation & Audit Reference

- **Phase 1 Strategy Engine:** [ScalpingPullback.Strategy/](ScalpingPullback.Strategy/) (`cAlgo.Strategies`) implements `IndicatorTracker`, `PullbackFtmoStrategy`, and `FtmoRiskManager`.
- **Phase 2 FTMO cBot:** [ScalpingPullback.FtmoBot/](ScalpingPullback.FtmoBot/) (`cAlgo.Robots`) wraps the strategy engine in `ScalpingPullbackFtmoBot` and `FtmoBotCoordinator` with no-lookahead `H1` → `M15` → `M5` closed-bar syncing, tick-normalized SL/TP1/TP2 execution, restart comment reconciliation (`PositionCommentMetadata`), and structured `FTMO_SUMMARY` / `FTMO_DAILY` audit logs via `FtmoRunAudit`.
