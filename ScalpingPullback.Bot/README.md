# Scalping Pullback FTMO cBot

A separate automated robot for a dedicated FTMO Standard 2-Step **$100,000 USD XAUUSD** account. Closed M5 Pine-arrow entries, normal candles by default. The existing indicator remains a read-only overlay. No installation, Cloud activation, or orders are performed by building this project.

## Delivery status

| Stage | Status |
| --- | --- |
| Implemented | Yes: shared calculations, cBot, audit helper, focused tests |
| Compiled and packaged | Yes; see `IMPLEMENTATION_STATUS.md` for verification |
| Local backtest package installed / Cloud-loaded | Local package installed; Cloud not performed |
| Matched-feed signal comparison | Not performed |
| 12-month historical / untouched holdout | Not performed; authentic tick data needed |
| 20-day / 50-idea forward demo | Not performed |
| Ready for a paid Challenge | **No — performance and execution release gates remain open** |

## Build and tests

From the repository root:

```sh
dotnet build ScalpingPullback.csproj -p:AlgoPublish=false
dotnet build ScalpingPullback.Bot/ScalpingPullback.Bot.csproj -p:AlgoPublish=false
dotnet test ScalpingPullback.Tests/ScalpingPullback.Tests.csproj -p:AlgoPublish=false
python3 -m unittest discover -s tools -p 'test_*.py' -v
```

The named cBot package is `ScalpingPullback.Bot/bin/Debug/net6.0/ScalpingPullbackFtmo.algo`. The SDK also writes the identical `SCALPING.algo` in that directory. Both contain the robot; neither is automatically published. Keep the named package separate from the indicator package.

## What it trades

- PAC 34 and fast/medium EMAs 89/200 reproduce the Pine recovery arrows. The 600 EMA is indicator display context.
- Each newly closed M5 Pine recovery arrow is a candidate, once. There is no M15, swing-structure, candle-size, ATR stop-range, spread-ratio, drift, or opposing-swing reward filter. Signals received more than 30 seconds after the bar close remain stale and are not replayed.
- The raw-price low/high from the latest opposite-side PAC center-line close through the arrow bar is the structural stop. Add `max(2 × spread, Stop Buffer ATR × ATR)` beyond that extreme. Widen as needed to satisfy the broker's minimum stop distance, round to the tick, then size again to the $250 risk budget.
- Invalid quotes, unavailable history, an unsplittable minimum volume, insufficient margin, or a rejected protected order can still prevent an entry. Account safety and broker market-hours rules also remain active.
- Heikin Ashi calculations are optional and default off. They affect the PAC/EMA arrow; stops, ATR, swing pivots for trailing, and orders use raw broker prices. Ideal Fractals affects trailing pivots only.

These are deterministic definitions, not evidence of a profitable edge.

## Position management and costs

Default `Exit Model = PartialAndTrail`:

1. Send a bounded-range market order with an initial broker-side stop.
2. Correct the stop to the rounded structural price after the fill. Recheck actual estimated risk. Close and latch a fault if the stop, fill range, or risk check fails.
3. At +1R, close half the original volume, rounded down to the symbol's volume step. Here 1R is the **actual fill-to-original-structural-stop price distance**, before fees.
4. Move the remainder's stop to entry plus estimated round-trip costs for its volume. Then trail behind newly confirmed M5 pivots formed after entry, using the buffer rule. Stops only tighten. There is no fixed final target.
5. Restrict successful management stop changes to one per completed M5 candle. Each failed action has at most three attempts, separated by at least ten seconds. Failed protective closures require intervention after that budget is exhausted; the broker stop remains where possible.

Volume must support both a partial close and a valid remaining position. Odd step counts can leave slightly more than half as the remainder. Rejected entry orders are never retried for the same signal.

`FixedTwoRBaseline` is an explicit research comparison mode. It retains the same entry filters, size/splittability checks, costs, account rules and broker-market-close exits, and uses one structural stop and a fixed 2R take-profit without partials or trailing. Run it on a fresh backtest using the same data and dates. Changing modes on an existing account is blocked by the dedicated-history check.

`Round Trip USD Per Lot` means commission and other predictable transaction fees for **one symbol-defined lot**, including both entry and exit. It is divided by `Symbol.LotSize`, not an assumed gold contract size. Check the FTMO cTrader symbol specification and actual demo charges. Zero means no commission is reserved in sizing; set the broker fee accurately. Do not enter a one-way commission as round-trip cost.

`Slippage Allowance ATR`, default 0.05, reserves that amount for **each** of entry and exit. Native `PipValue/PipSize`, the actual spread, lot size and volume step are used. This is a sizing reserve and entry range limit; it does **not** force a backtest emulator to charge realistic slippage. Actual slippage still needs execution evidence and stress testing. Entry margin must leave at least 10% of current free margin unused.

## Account limits and daily accounting

| Setting | Default |
| --- | ---: |
| Planned risk, fees and slippage included | $250 |
| Internal daily equity-loss cap | $1,000 |
| Review drawdown below initial capital | $4,000 |
| Maximum entries per FTMO day | 4 |
| Consecutive losing completed ideas before day pause | 3 |
| Extra margin above FTMO hard equity floors | $250 |
| Profit target liquidation buffer | $100 |

The daily starting balance is reconstructed as current balance minus net historical exits since Prague midnight. Open net P/L remains in account equity. Costs already included in cTrader equity are not manually added to the equity reading again. Prospective stop-out checks additionally reserve the full proposed trade budget, conservatively allowing for costs not yet charged.

FTMO floors are `max($90,000, midnight balance − $5,000)`; prospective stop-out equity must remain another $250 above that. It must also respect the $1,000 internal day cap and the separate initial-capital review threshold. Floating losses trigger monitoring; the internal cap is not a guaranteed fill price.

Partial exits are grouped by broker position ID. A trade idea counts as one entry, one trading day contribution, and one completed net result. A profitable partial cannot hide an overall losing idea. Losing streaks do not reset between sessions. A three-loss pause lasts until the next FTMO day; a further loss without an intervening winner can trigger another pause.

The review threshold latches in memory and is also checked against reconstructed realized history. Resuming after a review requires an explicit operator decision; it is never automatically enlarged. Raising `Review Drawdown USD` is a manual change to the agreed risk policy, not a recovery mechanism. Cash movements, missing history, other bots, manual trades, pending orders, or another strategy label block new entries. Reconcile them before use. Funded withdrawals/new accounts require a fresh manual account/profile review.

Challenge and Verification modes stop at $10,000/$5,000 net profit, respectively. With open exposure, liquidation must first exceed the target by the $100 buffer plus estimated remaining fees; with no exposure, an already realized target is preserved immediately. The bot never switches phases. It pauses for review if the four-entry-day requirement is unmet instead of opening filler trades. Funded mode has no evaluation target.

## Market hours

- There are no London or New York session windows or session-end exits. FTMO accounting days still use **Europe/Prague**.
- The platform's market-hours checks block entries when the market is closed or a long break is approaching. Open positions are closed five minutes before the platform's market close, subject to available ticks and execution.
- The cBot no longer reads a weekly calendar or blocks/forces exits around news and exceptional closures. Review those periods externally before using this strategy on an account with restrictions.

## Cloud operation and restart checklist

[cTrader Cloud](https://help.ctrader.com/ctrader-algo/documentation/cbots/cloud-requirements/) cannot send ordinary HTTP requests and deletes local files on restart. This robot uses neither runtime HTTP nor durable local files. Only compiled cross-platform code, parameters, broker positions, and broker history are required. Cloud loading on the intended FTMO account remains unverified.

Before a demo run:

1. Use one instance only on the dedicated USD account, XAUUSD M5. Configure the exact symbol (including any broker suffix), phase and `Expected Account Number`. The account-number binding is enforced in real-time mode; isolated native backtests use their simulated account.
2. Confirm $100,000 initial account capital, complete history, symbol sizes, fees, volume steps, margin and market hours. Do not mix phases or exit models on the same running account.
3. Set the broker commission and slippage assumptions accurately. Keep `Enable New Entries = false` while checking startup logs and parameters.
4. For an authorized demo run, enable entries explicitly. Verify native Cloud availability, metadata comments, actual partial-close history, stop behavior and timing before considering a paid Challenge.
5. Leave the instance running for broker-market-close, trailing and equity monitoring. Manual stop/crash leaves broker stops in place, but ends that monitoring until a running instance resumes.

After restart:

- Historical candles rebuild calculations without entering historical signals.
- Original volume, stop, signal time and planned risk come from the broker comment. Partial history must reconcile with remaining volume. Unknown reductions or missing metadata trigger protective closure; they never cause a guessed second partial.
- Any entry, exit, or existing position at startup blocks further entries for the rest of that FTMO day. A later day can resume only with reconciled state; unresolved faults remain blocked in the current instance.
- Inspect logs and account history before restarting/resuming after any loss, fault or connectivity issue. Cloud cannot retain a lost in-memory equity excursion, fault latch or failed-close counter. Realized-history checks and conservative day lockouts do not establish what happened during an outage. If that history is uncertain, leave entries disabled until manual reconciliation. Do not claim fully durable account protection from the Cloud-only design.
- Three rejected protective closure attempts require operator intervention. Gaps, disconnections, unavailable quotes, a broker rejection, multiple instances can defeat timed exits. The robot cannot guarantee FTMO compliance.

## Historical and forward release gates

Use native cTrader tick backtests with $100,000 USD initial balance, genuine broker specifications. Use Funded mode for uninterrupted strategy research without an evaluation profit-target stop; separately test Challenge and Verification stop behavior on fresh simulations. Keep all risk controls enabled.

1. At least 12 months; use the first nine or more for development and freeze the final three months. Extend if the holdout contains fewer than 100 completed ideas. Do not retune against the holdout and keep calling it untouched.
2. Repeat exactly the same data/settings for `PartialAndTrail` and `FixedTwoRBaseline`. Include realistic bid/ask spreads, actual commission and separately justified execution slippage. The slippage reserve alone is insufficient evidence.
3. Require positive net profit, profit factor ≥1.2, equity drawdown < $4,000 and no FTMO breach in the holdout. Inspect runtime-fault flags.
4. Forward demo: at least 20 distinct entry days and 50 completed ideas, whichever takes longer, with the same gates.
5. Review higher-spread/commission/slippage runs, gaps, terminal/Cloud restarts, delayed data, rejected entries, partial-close failures and stop-change/closure failures. Native broker integration must be exercised; pure unit tests do not simulate broker execution.

On a normal stop the robot prints `FTMO_STATS`, `FTMO_DAY` and `FTMO_DEAL` JSON records. Export the plain text logs for each uninterrupted run. Daily equity drawdown is observed on every monitoring callback, not reconstructed from closed-trade profit alone. No complete report is guaranteed after a crash. Such a segment needs reconciliation rather than a passing audit.

```sh
python3 tools/audit_run.py --logs /tmp/holdout-backtest.log --kind historical \
  --holdout-start 2026-08-01T22:00:00Z --untouched-confirmed --output /tmp/holdout-audit.json
python3 tools/audit_run.py --logs /tmp/demo-week1.log /tmp/demo-week2.log \
  /tmp/demo-week3.log /tmp/demo-week4.log --kind forward --output /tmp/demo-audit.json
```

Use the **actual** holdout boundary (preferably Prague midnight); the example is not a prescribed test period. Combined segments must use the same account, phase, exit model and costs, have no time overlap, start/end flat and preserve balance continuity. Historical deal rows repeated across exports are deduplicated, and trades predating the observed sample cannot pad the count. The audit also reports observed closed-profit $5,000/$10,000 milestone dates and whether four entry days had elapsed. These are cumulative-profit observations, not a simulation of both evaluation accounts or a prediction of passing time. The helper returns exit code 1 for `NOT_READY`, 2 for malformed evidence, and 0 for `PASS_FOR_REVIEW`.

`PASS_FOR_REVIEW` covers the stated numerical/sample gates only. It does not verify data authenticity, that settings were frozen, realistic fill assumptions, matching feeds, stress scenarios, baseline superiority or probability/time of passing. Those remain manual evidence gates. Synthetic test fixtures validate tooling only and are not trading validation.
