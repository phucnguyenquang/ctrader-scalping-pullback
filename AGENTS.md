# Repository Guidelines

## Project Structure & Module Organization

This project ports **Scalping PullBack Tool R1.1** from Pine Script v4 to a cTrader indicator. `scalping.rtf` is the behavior reference; leave it intact. Its `INPUTS`, `BASE FUNCTIONS`, `SERIES SETUP`, `PLOTTING`, and `ALERTING` sections define the port. No C# implementation, project file, or tests exist here yet. Add one canonical C# source, a local `.csproj`, and focused tests. Sibling `ICT Convert` and `VWAP-Pro` illustrate port layouts.

## Build, Test, and Development Commands

On macOS, read the Pine code without editing the RTF wrapper:

```sh
textutil -convert txt -stdout scalping.rtf > /tmp/scalping.pine
```

There is no build command yet. After adding a cTrader project, document its path and compile with `dotnet build <project>.csproj -p:AlgoPublish=false` to avoid automatic publication. Run `dotnet test <tests>.csproj` once tests exist. Compilation alone does not establish chart behavior.

## Porting and Coding Conventions

Implement a read-only `cAlgo.Indicators` overlay indicator using the cTrader API; preserve Pine defaults and user-facing parameter meanings. Keep calculations distinct from chart drawing where practical, use descriptive PascalCase C# types and methods, and `_camelCase` private fields as in sibling ports. Preserve PAC high/low/close EMAs, the 89/200/600 EMA ribbon, trend colors, both fractal modes, HH/LH/HL/LL labels, and pullback recovery alerts. Heikin Ashi is optional for calculations; Pine fractals use raw highs and lows. Translate Pine's two-bar fractal plot offset to the correct cTrader bar index. Treat `DelayArrow` and alert timing as separate behaviors to check, not interchangeable settings.

## Testing Guidelines

No framework or coverage target is configured. Add deterministic tests for separated calculation or signal logic, with descriptive `*Tests.cs` names. Compare TradingView and cTrader on matching symbols, timeframes, settings, and available history. Check normal versus Heikin Ashi calculations, trend transitions, fractal placement, PAC exits, arrows, and alerts on forming and closed bars. Record feed differences and intentional deviations. Distinguish compiled, packaged, installed, loaded, and visually verified results.

## Commits & Pull Requests

This folder has no Git history, so no local commit convention is established. Use short imperative subjects if version control is added. A pull request should name the Pine behavior ported, list checks run, include chart settings and screenshots for visual changes, and state remaining parity gaps. Do not alter sibling projects or deploy an `.algo` as part of ordinary port development.
