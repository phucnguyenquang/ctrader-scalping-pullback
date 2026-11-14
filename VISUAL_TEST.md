# cTrader visual test — 14 November 2026

Environment: cTrader 5.9.162 on macOS, built-in Retina display. Symbol: broker XAUUSD. The market was closed; cTrader showed an inactive session. No orders were placed.

## Installed and loaded

Built with `dotnet build ScalpingPullback.csproj -p:AlgoPublish=false`, then copied `bin/Debug/net6.0/cTrader Source Codes.algo` to `/Users/phucnguyen/cAlgo/Sources/Indicators/ScalpingPullback.algo`. cTrader discovered the indicator and successfully loaded all three instances. The indicator Logs view showed the informational load entry without a runtime error for each inspected instance.

Build completed with zero warnings/errors. After the display fix, `dotnet test ScalpingPullback.Tests/ScalpingPullback.Tests.csproj -p:AlgoPublish=false --nologo` passed all 14 tests. SHA-256 of both the built and installed package matched: `722ff493484c0b21742de8b436cd323a78f8e6658533c1630ade5f1add561c52`.

| Chart | Settings | Observed |
| --- | --- | --- |
| XAUUSD M1 | Pine defaults, including HA calculations | PAC boundaries, center and cloud; fast/medium EMA; colored bars; upper/lower fractal triangles; historical recovery sell arrows; red-to-yellow background transition. |
| XAUUSD M5 | Pine defaults | PAC/cloud, fast/medium EMA, colored bars, fractals and historical recovery sell arrows rendered. |
| XAUUSD M30 | Defaults except slow EMA on, HH/LH/HL/LL on, ideal fractals on, closed-candle arrows on, HA calculations off | All three ribbon EMAs, PAC/cloud, pivot labels, fractal markers and historical sell arrow rendered. Settings and six output values were present in the indicator header. |

The charts remain loaded with these settings. Optional labels can overlap nearby markers at the tested narrow tiled-chart width.

## Rendering defect fixed

The first M1 check revealed gaps between background bands. On this cTrader/macOS display, `Chart.Width` uses logical points while drawing thickness requires backing pixels. Added a 2× macOS thickness factor and used whole candle-slot widths. Rebuilt, replaced the installed package, and observed cTrader reload the indicator. The final M1/M5/M30 screenshots showed continuous red background shading, with a yellow transition on M1. M1 was inspected at multiple zoom levels during the check. Bands do not introduce price coordinates into autoscaling; the optional 600 EMA on M30 legitimately expands its visible price range.

A regression test covers the observed 467-point/102-slot viewport and 2× backing scale. The macOS scale factor is a platform heuristic; external non-Retina displays, alternative scaling, Windows, chart resizing and all zoom levels still require separate checks.

## Verification limits

- This verifies successful local installation, chart loading and sampled rendering. It is not a matched-feed TradingView comparison. No TradingView parity screenshots or bar-by-bar comparisons were captured.
- Weekend closure prevented live ticks, signal appearance/withdrawal, the next-bar delayed-arrow transition and popup delivery from being exercised in cTrader. Deterministic timing tests cover those logic paths separately.
- Both calculation/fractal modes were loaded, but their numerical and placement parity against Pine was not visually established. Green trend shading and buy arrows were not observed in the sampled history.
- The original `scalping.rtf` was left unchanged.
