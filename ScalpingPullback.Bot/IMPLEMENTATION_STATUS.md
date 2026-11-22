# Implementation status — 15 November 2026

The separate `ScalpingPullbackFtmo` cBot is implemented and packaged locally. It uses closed M5 Pine recovery arrows, raw-price swings, structural risk sizing, broker stops, partial exits or a fixed-2R comparison mode, broker market-hours checks, and account risk controls. The indicator and Pine reference were not changed for this cBot update.

At the user's request, the cBot no longer has weekly schedule or London/New York session parameters, calendar/news/exceptional-closure or session-window checks, or a `Costs Reviewed` gate. Commission and slippage parameters still affect sizing and signal checks. News restrictions and exceptional closures now require external handling.

## Current checks

| Check | Result |
| --- | --- |
| cBot build with automatic publication disabled | Passed; zero warnings/errors |
| C# tests | 57 passed |
| Python audit tests | 9 passed |
| Runtime activation | `Enable New Entries` still defaults to false |
| Native cTrader backtest and chart parity | One-month XAUUSD M5 backtest completed with zero orders; matched-feed chart parity remains open |
| Installed or deployed | Local backtest package installed; Cloud not performed |

Package: `ScalpingPullback.Bot/bin/Debug/net6.0/ScalpingPullbackFtmo.algo`.

The 12-month historical test, untouched holdout, comparison mode, execution stress tests, and forward demo remain open. Compilation and unit tests do not establish trade frequency, performance, or FTMO compliance. The cBot is not ready for a paid Challenge.

The prior 14 October–13 November 2026 backtest produced zero orders under the old entry filters. A new backtest of the simplified strategy is required.
