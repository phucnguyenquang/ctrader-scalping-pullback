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

## Compact wick spacing follow-up — 14 November, 18:05–18:09 UTC+7

Replaced the price-based marker spacing with screen-coordinate offsets and explicitly centered HH/LH/HL/LL labels. Defaults: triangle anchor 6 pixels beyond the raw wick, arrow anchor 10 pixels, nearest label edge 14 pixels; labels move to 6 pixels when triangles are hidden. Chart events and a 250 ms viewport check maintain positioning. The timer stops and event handlers are detached when the indicator is removed.

Loaded the updated package in cTrader 5.9.162 on the existing single XAUUSD M5 chart. Settings: lengths 34/89/200/600; fast/medium EMA on; slow off; pivot labels and regular fractals on; bar coloring off; arrows on; lookback 3; delayed arrows off; background off; HA calculations on; popup alerts off. Existing line styles and native marker/text sizes were retained.

Observed compact upper/lower fractal placement, centered high/low labels, and historical sell arrows close to the wicks. Inspected multiple horizontal zoom levels and scrolled history; the visible price range changed from roughly 3862.5–3902.5 to 3868–3888 while the gaps remained compact. The indicator log showed a successful load at 11:07:12 UTC and no runtime error. Screenshots of the chart and log are recorded inline in the task conversation.

Manual price-axis drag attempts did not produce a visible scale change in this app session, so independent manual scaling remains unverified. Chart resizing, labels with hidden triangles, and historical buy arrows were not visually exercised in this follow-up. Pure placement tests cover both arrow directions, both wick sides, hidden-triangle label spacing, varied price scales and invalid/uninitialized coordinate conversions. All 20 tests passed, and the build completed with zero warnings/errors. Live signal timing remains outside this rendering-only weekend check.

The final build also keeps cached drawing timestamps synchronized when older history shifts bar indices. Rebuilt, reran all 20 tests and replaced the installed package after that safeguard; its SHA-256 matches the built package: `c261604d92c90e0fc95672d05fb829ac71b6b15976497f2cf21950fd731960c9`.

## Smaller markers and labels — 14 November, 20:47 UTC+7

Replaced fixed-size native icons with 8-point filled triangle/arrow text glyphs and set pivot labels to 8 points. Existing colors, centered alignment and wick offsets are retained. Built without warnings/errors, passed all 20 tests, installed the updated package, and visually confirmed smaller triangles, historical sell arrows and centered labels on XAUUSD M5 in cTrader 5.9.162. The screenshot is recorded inline in the task conversation. Glyph appearance on other platforms/fonts has not been checked.
