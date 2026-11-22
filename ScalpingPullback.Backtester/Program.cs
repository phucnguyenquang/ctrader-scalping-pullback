using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using cAlgo.Robots;
using cAlgo.Strategies;

namespace cAlgo.Backtesting
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 1;
            }

            string cmd = args[0].ToLowerInvariant();
            Dictionary<string, string> opts = ParseOptions(args, 1);

            try
            {
                return cmd switch
                {
                    "run" => RunSingle(opts),
                    "calibrate" => RunCalibration(opts),
                    "diagnose" => RunDiagnose(opts),
                    "optimize" => RunOptimize(opts),
                    _ => PrintUnknown(cmd)
                };
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"ERROR: {ex.Message}");
                Console.Error.WriteLine(ex.StackTrace);
                return 2;
            }
        }

        private static int RunSingle(Dictionary<string, string> opts)
        {
            string dataDir = GetOpt(opts, "data-dir", "data");
            string presetPath = RequireOpt(opts, "preset");
            DateTime fromUtc = ParseUtc(RequireOpt(opts, "from"));
            DateTime toUtc = ParseUtc(RequireOpt(opts, "to"));

            MarketDataSet data = CsvBarLoader.LoadFromDirectory(dataDir);
            LoadedPreset loaded = PresetSerializer.LoadCbotset(presetPath);
            PrimaryTimeFrame tf = ResolvePrimaryTimeFrame(opts, loaded.Metadata);
            string defaultMode = tf == PrimaryTimeFrame.M15 ? "m5ohlc" : "m1open";
            SimulationMode mode = ParseMode(GetOpt(opts, "mode", defaultMode));

            var costs = new SimulationCostModel
            {
                FixedSpreadPrice = double.Parse(GetOpt(opts, "spread", "0.43"), CultureInfo.InvariantCulture),
                AdverseSlippagePrice = double.Parse(GetOpt(opts, "slippage", "0.0"), CultureInfo.InvariantCulture),
                CommissionUsdPerMillionPerSide = double.Parse(GetOpt(opts, "commission", "30.0"), CultureInfo.InvariantCulture),
                StopFillMode = string.Equals(GetOpt(opts, "stop-fill", "gap"), "exact", StringComparison.OrdinalIgnoreCase)
                    ? StopFillMode.FillAtExactStop
                    : StopFillMode.FillAtMarketOnGap
            };

            if (opts.ContainsKey("no-target-stop"))
                loaded.Config.StopOnChallengeTargetReached = false;

            BacktestResult res = BacktestEngine.Run(
                data,
                loaded.Config,
                fromUtc,
                toUtc,
                costs,
                mode,
                label: loaded.Metadata.InstanceLabel,
                primaryTimeFrame: tf);
            Console.WriteLine(FtmoRunAudit.FormatReadableSummary(res.Summary));
            Console.WriteLine($"  FallbackM5TicksWhileOpen={res.FallbackM5TicksWhileOpen}");

            if (opts.ContainsKey("diagnostics"))
                Console.WriteLine(FtmoChallengeEvaluator.FormatDiagnosticsReport(res, fromUtc, toUtc));

            if (opts.TryGetValue("dump-trades", out string dumpPath) && !string.IsNullOrWhiteSpace(dumpPath))
            {
                DumpTradesCsv(dumpPath, res.Trades);
                Console.WriteLine($"Wrote {res.Trades.Count} trades to {dumpPath}");
            }

            return 0;
        }

        private static int RunCalibration(Dictionary<string, string> opts)
        {
            string dataDir = GetOpt(opts, "data-dir", "data");
            string presetsDir = GetOpt(opts, "presets-dir", Path.Combine("ScalpingPullback.FtmoBot", "presets"));
            MarketDataSet data = CsvBarLoader.LoadFromDirectory(dataDir);

            var targets = new[]
            {
                (
                    Name: "Run 1 (v1 Legacy)",
                    Preset: "v1_legacy_pac_arrows.cbotset",
                    From: ParseUtc("2026-10-21T00:00:00Z"),
                    To: ParseUtc("2026-11-21T00:00:00Z"),
                    ExpTrades: 12, ExpLong: 0, ExpShort: 12, ExpNet: 725.45, ExpPf: 1.22, ExpTp1: 5
                ),
                (
                    Name: "Run 3 (v2.1 Hybrid)",
                    Preset: "v2.1_run3_hybrid.cbotset",
                    From: ParseUtc("2026-10-21T00:00:00Z"),
                    To: ParseUtc("2026-11-21T00:00:00Z"),
                    ExpTrades: 36, ExpLong: 7, ExpShort: 29, ExpNet: 4762.94, ExpPf: 1.63, ExpTp1: 18
                ),
                (
                    Name: "Run 4 (v2.1 Defaults)",
                    Preset: "v2.1_defaults.cbotset",
                    From: ParseUtc("2026-10-21T00:00:00Z"),
                    To: ParseUtc("2026-11-21T00:00:00Z"),
                    ExpTrades: 47, ExpLong: 11, ExpShort: 36, ExpNet: -721.42, ExpPf: 0.95, ExpTp1: -1
                ),
                (
                    Name: "Run 5 (Jun-Jul Stress)",
                    Preset: "v2.1_multimonth_optimal.cbotset",
                    From: ParseUtc("2026-06-01T00:00:00Z"),
                    To: ParseUtc("2026-07-11T00:00:00Z"),
                    ExpTrades: 42, ExpLong: 12, ExpShort: 30, ExpNet: -6512.88, ExpPf: 0.50, ExpTp1: 10
                )
            };

            var modelVariants = new[]
            {
                ("M1Open | GapFill | $30/M-side", SimulationMode.M1Open, new SimulationCostModel { FixedSpreadPrice = 0.43, CommissionUsdPerMillionPerSide = 30.0, StopFillMode = StopFillMode.FillAtMarketOnGap }),
                ("M1OhlcConservative | GapFill | $30/M-side", SimulationMode.M1OhlcConservative, new SimulationCostModel { FixedSpreadPrice = 0.43, CommissionUsdPerMillionPerSide = 30.0, StopFillMode = StopFillMode.FillAtMarketOnGap })
            };

            foreach ((string label, SimulationMode simMode, SimulationCostModel cost) in modelVariants)
            {
                Console.WriteLine();
                Console.WriteLine($"=== Calibration Model: {label} ===");
                foreach (var t in targets)
                {
                    LoadedPreset loaded = PresetSerializer.LoadCbotset(Path.Combine(presetsDir, t.Preset));
                    BacktestResult res = BacktestEngine.Run(data, loaded.Config, t.From, t.To, cost, simMode);
                    int longs = res.Trades.Count(x => x.Direction == 1);
                    int shorts = res.Trades.Count(x => x.Direction == -1);
                    FtmoRunSummary s = res.Summary;

                    Console.WriteLine(
                        $"  {t.Name,-23} | Sim: {s.TotalTradesClosed,2}T ({longs}L/{shorts}S) TP1={s.Tp1PartialCount,2} Net=${s.NetProfit,+9:F2} PF={s.ProfitFactor,4:F2} Daily={s.MaxDailyLossPct,4:F2}% PeakDD={s.MaxPeakToTroughDrawdownPct,4:F2}% Emg={s.EmergencyFlattenCount} " +
                        $"|| cTrader: {t.ExpTrades}T ({t.ExpLong}L/{t.ExpShort}S) TP1={(t.ExpTp1 >= 0 ? t.ExpTp1.ToString() : "n/a")} Net=${t.ExpNet,+9:F2} PF={t.ExpPf,4:F2}");
                }
            }

            return 0;
        }

        private static int RunDiagnose(Dictionary<string, string> opts)
        {
            string dataDir = GetOpt(opts, "data-dir", "data");
            string presetPath = RequireOpt(opts, "preset");
            DateTime fromUtc = ParseUtc(GetOpt(opts, "from", "2025-11-21T00:00:00Z"));
            DateTime toUtc = ParseUtc(GetOpt(opts, "to", "2026-08-21T00:00:00Z"));

            MarketDataSet data = CsvBarLoader.LoadFromDirectory(dataDir);
            LoadedPreset loaded = PresetSerializer.LoadCbotset(presetPath);
            PrimaryTimeFrame tf = ResolvePrimaryTimeFrame(opts, loaded.Metadata);
            string defaultMode = tf == PrimaryTimeFrame.M15 ? "m5ohlc" : "m1open";
            SimulationMode mode = ParseMode(GetOpt(opts, "mode", defaultMode));
            loaded.Config.StopOnChallengeTargetReached = false;

            BacktestResult res = BacktestEngine.Run(
                data,
                loaded.Config,
                fromUtc,
                toUtc,
                SimulationCostModel.FtmoDefault,
                mode,
                label: loaded.Metadata.InstanceLabel,
                primaryTimeFrame: tf);
            Console.WriteLine(FtmoChallengeEvaluator.FormatDiagnosticsReport(res, fromUtc, toUtc));
            return 0;
        }

        private static int RunOptimize(Dictionary<string, string> opts)
        {
            string dataDir = GetOpt(opts, "data-dir", "data");
            string presetsDir = Path.Combine("ScalpingPullback.FtmoBot", "presets");
            DateTime trainFrom = ParseUtc(GetOpt(opts, "train-from", "2025-11-21T00:00:00Z"));
            DateTime trainTo = ParseUtc(GetOpt(opts, "train-to", "2026-08-21T00:00:00Z"));
            DateTime oosFrom = ParseUtc(GetOpt(opts, "oos-from", "2026-08-21T00:00:00Z"));
            DateTime oosTo = ParseUtc(GetOpt(opts, "oos-to", "2026-11-21T00:00:00Z"));
            string outDir = GetOpt(opts, "out-dir", "backtest-results");

            MarketDataSet data = CsvBarLoader.LoadFromDirectory(dataDir);
            var runner = new OptimizationRunner(data, SimulationCostModel.FtmoDefault, trainFrom, trainTo);
            Directory.CreateDirectory(outDir);

            // Stage 1: M15 Dual-Track Uncapped-Runner Core Grid on Train (128 combos)
            var stage1 = OptimizationRunner.BuildM15Stage1Grid();
            List<OptimizationRunner.CandidateResult> s1Results = runner.EvaluateCandidates(
                stage1,
                SimulationMode.M5OhlcConservative,
                PrimaryTimeFrame.M15);
            WriteGridCsv(Path.Combine(outDir, "m15_stage1_grid.csv"), s1Results);

            List<OptimizationRunner.CandidateResult> trackAQualified = s1Results
                .Where(r => !r.Disqualified && r.Track == "TrackA_Intra")
                .ToList();
            List<OptimizationRunner.CandidateResult> trackBQualified = s1Results
                .Where(r => !r.Disqualified && r.Track == "TrackB_Swing")
                .ToList();

            Console.WriteLine($"\nM15 Stage 1 Qualified: TrackA_Intra={trackAQualified.Count}, TrackB_Swing={trackBQualified.Count} (out of {s1Results.Count})");
            foreach (var r in trackAQualified.Take(5))
                PrintCandidateLine(r);
            foreach (var r in trackBQualified.Take(5))
                PrintCandidateLine(r);

            if (trackAQualified.Count == 0 && trackBQualified.Count == 0)
            {
                Console.Error.WriteLine("STOPPING: Zero M15 Stage 1 candidates met all FTMO + cross-regime constraints on Train.");
                return 1;
            }

            OptimizationRunner.CandidateResult trackAAnchor = trackAQualified.FirstOrDefault();
            OptimizationRunner.CandidateResult trackBAnchor = trackBQualified.FirstOrDefault();

            // Stage 1b: Exit Architecture A/B Control on Top Track A & Track B Anchors (up to 12 configs)
            var exitAbGrid = OptimizationRunner.BuildM15ExitAbGrid(trackAAnchor, trackBAnchor);
            List<OptimizationRunner.CandidateResult> exitAbResults = runner.EvaluateCandidates(
                exitAbGrid,
                SimulationMode.M5OhlcConservative,
                PrimaryTimeFrame.M15);
            WriteGridCsv(Path.Combine(outDir, "m15_exit_ab.csv"), exitAbResults);

            Console.WriteLine("\n=== Stage 1b: Exit Architecture A/B on Train ===");
            foreach (var r in exitAbResults.OrderBy(r => r.Track).ThenByDescending(r => r.RawScore))
                PrintCandidateLine(r);

            // Stage 2: Neighbor-Stability Fine Grid around Track A Anchor and Track B Anchor (54 each)
            var frozenFinalists = new List<(string Label, string Track, OptimizationRunner.CandidateResult Candidate)>();

            List<OptimizationRunner.CandidateResult> s2TrackA = new List<OptimizationRunner.CandidateResult>();
            if (trackAAnchor != null)
            {
                var gA = OptimizationRunner.BuildM15Stage2FineGrid(trackAAnchor.Config, "TrackA_Intra", "A2");
                s2TrackA = runner.EvaluateCandidates(gA, SimulationMode.M5OhlcConservative, PrimaryTimeFrame.M15);
                OptimizationRunner.ComputeM15NeighborPlateauScores(s2TrackA);
                s2TrackA = s2TrackA.OrderBy(r => r.Disqualified ? 1 : 0).ThenByDescending(r => r.PlateauScore).ToList();
                WriteGridCsv(Path.Combine(outDir, "m15_stage2_trackA_fine.csv"), s2TrackA);

                OptimizationRunner.CandidateResult topA = s2TrackA.FirstOrDefault(r => !r.Disqualified) ?? trackAAnchor;
                frozenFinalists.Add(($"M15_TrackA_#1 ({topA.Id})", "TrackA_Intra", topA));

                OptimizationRunner.CandidateResult altA = trackAQualified
                    .FirstOrDefault(r => r.Config.TrailMode != topA.Config.TrailMode);
                if (altA != null)
                    frozenFinalists.Add(($"M15_TrackA_Alt ({altA.Id})", "TrackA_Intra", altA));
            }

            List<OptimizationRunner.CandidateResult> s2TrackB = new List<OptimizationRunner.CandidateResult>();
            if (trackBAnchor != null)
            {
                var gB = OptimizationRunner.BuildM15Stage2FineGrid(trackBAnchor.Config, "TrackB_Swing", "B2");
                s2TrackB = runner.EvaluateCandidates(gB, SimulationMode.M5OhlcConservative, PrimaryTimeFrame.M15);
                OptimizationRunner.ComputeM15NeighborPlateauScores(s2TrackB);
                s2TrackB = s2TrackB.OrderBy(r => r.Disqualified ? 1 : 0).ThenByDescending(r => r.PlateauScore).ToList();
                WriteGridCsv(Path.Combine(outDir, "m15_stage2_trackB_fine.csv"), s2TrackB);

                OptimizationRunner.CandidateResult topB = s2TrackB.FirstOrDefault(r => !r.Disqualified) ?? trackBAnchor;
                frozenFinalists.Add(($"M15_TrackB_#1 ({topB.Id})", "TrackB_Swing", topB));

                OptimizationRunner.CandidateResult altB = trackBQualified
                    .FirstOrDefault(r => r.Config.TrailMode != topB.Config.TrailMode);
                if (altB != null)
                    frozenFinalists.Add(($"M15_TrackB_Alt ({altB.Id})", "TrackB_Swing", altB));
            }

            Console.WriteLine("\n=== Stage 2 Frozen Train Finalists ===");
            foreach (var f in frozenFinalists)
                PrintCandidateLine(f.Candidate);

            // Stage 3: Evaluate Frozen Finalists + M5 Baselines ONCE on Untouched OOS Holdout + Full 12M + Cost Stress
            LoadedPreset m5OptBase = PresetSerializer.LoadCbotset(Path.Combine(presetsDir, "v2.1_multimonth_optimal.cbotset"));
            LoadedPreset m5DefBase = PresetSerializer.LoadCbotset(Path.Combine(presetsDir, "v2.1_defaults.cbotset"));
            LoadedPreset v1Base = PresetSerializer.LoadCbotset(Path.Combine(presetsDir, "v1_legacy_pac_arrows.cbotset"));

            var evalItems = new List<(string Label, PrimaryTimeFrame Tf, StrategyConfig Config, OptimizationRunner.CandidateResult TrainRef)>
            {
                ("Baseline_M5_v2.1_optimal", PrimaryTimeFrame.M5, m5OptBase.Config, null),
                ("Baseline_M5_v2.1_defaults", PrimaryTimeFrame.M5, m5DefBase.Config, null),
                ("Baseline_M5_v1_legacy", PrimaryTimeFrame.M5, v1Base.Config, null)
            };
            foreach (var f in frozenFinalists)
                evalItems.Add((f.Label, PrimaryTimeFrame.M15, f.Candidate.Config, f.Candidate));

            var reportSb = new StringBuilder();
            reportSb.AppendLine("# FTMO Gold Strategy & Preset Optimization Report");
            reportSb.AppendLine();
            reportSb.AppendLine($"- **Train Window:** `{trainFrom:yyyy-MM-dd}` .. `{trainTo:yyyy-MM-dd}` (9 months)");
            reportSb.AppendLine($"- **Untouched OOS Holdout:** `{oosFrom:yyyy-MM-dd}` .. `{oosTo:yyyy-MM-dd}` (final 3 months)");
            reportSb.AppendLine($"- **M5 Stage 1 Search (`288` Presets):** **0 / 288** passed cross-regime + FTMO gates (best PF `0.87`, net `-$6,513`; cost/noise drag + M5 H2 collapse).");
            reportSb.AppendLine($"- **M15 Stage 1 Qualified:** `TrackA_Intra = {trackAQualified.Count}`, `TrackB_Swing = {trackBQualified.Count}` out of `{s1Results.Count}`.");
            reportSb.AppendLine();

            reportSb.AppendLine("## M15 Train Stage 2 Top Plateaus & Selected Finalists");
            reportSb.AppendLine("| Label | Track | PlateauScore | Trades | WR% | PF | Ret% | PeakDD% | MaxDaily% | S1Pass% | S2Pass% | Breach% | H1 PF / $ | H2 PF / $ | ExTop3 ($) | L / S ($) | Key Params |");
            reportSb.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|---|---|---|");
            foreach (var f in frozenFinalists)
                AppendMarkdownTrainRow(reportSb, f.Label, f.Candidate);

            reportSb.AppendLine();
            reportSb.AppendLine("## Stage 1b: Exit Architecture A/B Control on Train");
            reportSb.AppendLine("| Id | Track | Disq | Trades | WR% | PF | Ret% | PeakDD% | S1Pass% | S2Pass% | ExTop3 ($) | Config Summary |");
            reportSb.AppendLine("|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|");
            foreach (var r in exitAbResults.OrderBy(x => x.Track).ThenByDescending(x => x.RawScore))
            {
                FtmoRunSummary s = r.TrainResult.Summary;
                string cfgStr = $"TP1={(r.Config.EnableTp1Partial ? $"{r.Config.Tp1R:F1}R({r.Config.PartialCloseFraction:P0})" : "Off")}, HardTP2={(r.Config.EnableHardTp2 ? $"{r.Config.Tp2R:F0}R" : "Off")}";
                reportSb.AppendLine($"| {r.Id} | {r.Track} | {r.Disqualified} | {s.TotalTradesClosed} | {s.WinRatePct:F1}% | {s.ProfitFactor:F2} | {s.TotalReturnPct:+0.00;-0.00}% | {s.MaxPeakToTroughDrawdownPct:F2}% | {r.TrainChallenge.Step1PassRatePct:F1}% | {r.TrainChallenge.Step2PassRatePct:F1}% | ${r.ExTop3Net:+0;-0} | {cfgStr} |");
            }

            reportSb.AppendLine();
            reportSb.AppendLine("## Stage 3: Untouched OOS Holdout & Full 12M Cross-Stress Verification");
            reportSb.AppendLine("| Candidate | TF | Window | Mode & Costs | Trades | WR% | PF | Net ($) | PeakDD% | MaxDaily% | MaxOverall% | Emg | S1Pass% | S2Pass% | ExTop3 ($) | L / S ($) |");
            reportSb.AppendLine("|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|");

            Console.WriteLine("\n=== Stage 3: Untouched OOS + Full 12M Verification (Evaluated ONCE) ===");
            var stage3Results = new Dictionary<string, (BacktestResult oosDef, BacktestResult oosOhlc, BacktestResult oosStress, BacktestResult fullDef, FtmoChallengeStats fullCh)>();

            foreach (var item in evalItems)
            {
                StrategyConfig cfg = PresetSerializer.CloneConfig(item.Config);
                cfg.StopOnChallengeTargetReached = false;

                var checks = item.Tf == PrimaryTimeFrame.M5
                    ? new[]
                    {
                        ("OOS (3M)", oosFrom, oosTo, "M1Open | Default", SimulationMode.M1Open, SimulationCostModel.FtmoDefault),
                        ("OOS (3M)", oosFrom, oosTo, "M1OhlcCons | Default", SimulationMode.M1OhlcConservative, SimulationCostModel.FtmoDefault),
                        ("OOS (3M)", oosFrom, oosTo, "M1Open | Stress", SimulationMode.M1Open, SimulationCostModel.FtmoStress),
                        ("Full (12M)", trainFrom, oosTo, "M1Open | Default", SimulationMode.M1Open, SimulationCostModel.FtmoDefault),
                        ("Full (12M)", trainFrom, oosTo, "M1OhlcCons | Default", SimulationMode.M1OhlcConservative, SimulationCostModel.FtmoDefault),
                        ("Full (12M)", trainFrom, oosTo, "M1Open | Stress", SimulationMode.M1Open, SimulationCostModel.FtmoStress)
                    }
                    : new[]
                    {
                        ("OOS (3M)", oosFrom, oosTo, "M5OhlcCons | Default", SimulationMode.M5OhlcConservative, SimulationCostModel.FtmoDefault),
                        ("OOS (3M)", oosFrom, oosTo, "M1OhlcCons | Default", SimulationMode.M1OhlcConservative, SimulationCostModel.FtmoDefault),
                        ("OOS (3M)", oosFrom, oosTo, "M5OhlcCons | Stress", SimulationMode.M5OhlcConservative, SimulationCostModel.FtmoStress),
                        ("Full (12M)", trainFrom, oosTo, "M5OhlcCons | Default", SimulationMode.M5OhlcConservative, SimulationCostModel.FtmoDefault),
                        ("Full (12M)", trainFrom, oosTo, "M1OhlcCons | Default", SimulationMode.M1OhlcConservative, SimulationCostModel.FtmoDefault),
                        ("Full (12M)", trainFrom, oosTo, "M5OhlcCons | Stress", SimulationMode.M5OhlcConservative, SimulationCostModel.FtmoStress)
                    };

                BacktestResult oosDef = null, oosOhlc = null, oosStress = null, fullDef = null;
                FtmoChallengeStats fullCh = null;

                foreach (var ch in checks)
                {
                    BacktestResult r = BacktestEngine.Run(data, cfg, ch.Item2, ch.Item3, ch.Item6, ch.Item5, primaryTimeFrame: item.Tf);
                    FtmoChallengeStats cs = FtmoChallengeEvaluator.EvaluateRollingChallenge(r, cfg.InitialAccountBalance);
                    FtmoRunSummary s = r.Summary;
                    double exTop3 = r.Trades.Select(t => t.RealizedNetProfit).OrderByDescending(x => x).Skip(3).Sum();
                    double lNet = r.Trades.Where(t => t.Direction == 1).Sum(t => t.RealizedNetProfit);
                    double sNet = r.Trades.Where(t => t.Direction == -1).Sum(t => t.RealizedNetProfit);

                    if (ch.Item1 == "OOS (3M)" && ch.Item4.Contains("Default") && !ch.Item4.StartsWith("M1Ohlc")) oosDef = r;
                    if (ch.Item1 == "OOS (3M)" && ch.Item4 == "M1OhlcCons | Default") oosOhlc = r;
                    if (ch.Item1 == "OOS (3M)" && ch.Item4.Contains("Stress")) oosStress = r;
                    if (ch.Item1 == "Full (12M)" && ch.Item4.Contains("Default") && !ch.Item4.StartsWith("M1Ohlc"))
                    {
                        fullDef = r;
                        fullCh = cs;
                    }

                    reportSb.AppendLine($"| {item.Label} | {item.Tf} | {ch.Item1} | {ch.Item4} | {s.TotalTradesClosed} | {s.WinRatePct:F1}% | {s.ProfitFactor:F2} | {s.NetProfit:+0.00;-0.00} | {s.MaxPeakToTroughDrawdownPct:F2}% | {s.MaxDailyLossPct:F2}% | {s.MaxOverallLossPct:F2}% | {s.EmergencyFlattenCount} | {cs.Step1PassRatePct:F1}% | {cs.Step2PassRatePct:F1}% | ${exTop3:+0;-0} | ${lNet:+0;-0} / ${sNet:+0;-0} |");
                    Console.WriteLine($"  {item.Label,-26} | {ch.Item1,-10} | {ch.Item4,-20} | {s.TotalTradesClosed,3}T PF={s.ProfitFactor,4:F2} Net=${s.NetProfit,+8:F2} PeakDD={s.MaxPeakToTroughDrawdownPct,4:F2}% Day={s.MaxDailyLossPct,4:F2}% S1={cs.Step1PassRatePct,5:F1}% S2={cs.Step2PassRatePct,5:F1}%");
                }

                stage3Results[item.Label] = (oosDef, oosOhlc, oosStress, fullDef, fullCh);
            }

            // Risk Sizing Comparison (0.50% vs 0.75%) on TrackA_#1 & TrackB_#1
            reportSb.AppendLine();
            reportSb.AppendLine("## Risk Sizing Sensitivity (`0.50%` vs `0.75%`)");
            reportSb.AppendLine("| Candidate | Risk% | Window | Trades | PF | Net ($) | PeakDD% | MaxDaily% | S1Pass% | S2Pass% | Breach% |");
            reportSb.AppendLine("|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|");
            foreach (var f in frozenFinalists.Where(x => x.Label.Contains("_#1")))
            {
                foreach (double risk in new[] { 0.50, 0.75 })
                {
                    StrategyConfig rCfg = PresetSerializer.CloneConfig(f.Candidate.Config);
                    rCfg.BaseRiskPercent = risk;
                    rCfg.StopOnChallengeTargetReached = false;

                    foreach (var w in new[] { ("Train (9M)", trainFrom, trainTo), ("OOS (3M)", oosFrom, oosTo), ("Full (12M)", trainFrom, oosTo) })
                    {
                        BacktestResult rr = BacktestEngine.Run(data, rCfg, w.Item2, w.Item3, SimulationCostModel.FtmoDefault, SimulationMode.M5OhlcConservative, primaryTimeFrame: PrimaryTimeFrame.M15);
                        FtmoChallengeStats rcs = FtmoChallengeEvaluator.EvaluateRollingChallenge(rr, rCfg.InitialAccountBalance);
                        FtmoRunSummary rs = rr.Summary;
                        reportSb.AppendLine($"| {f.Label} | {risk:F2}% | {w.Item1} | {rs.TotalTradesClosed} | {rs.ProfitFactor:F2} | {rs.NetProfit:+0.00;-0.00} | {rs.MaxPeakToTroughDrawdownPct:F2}% | {rs.MaxDailyLossPct:F2}% | {rcs.Step1PassRatePct:F1}% | {rcs.Step2PassRatePct:F1}% | {rcs.BreachRatePct:F1}% |");
                    }
                }
            }

            // Evaluate OOS Pass Gates & Export Verified Presets
            reportSb.AppendLine();
            reportSb.AppendLine("## Export Decision & Gate 2 OOS Audit");

            bool anyExported = false;
            void TryExportTrack(string trackName, string fileName, string instanceLabel)
            {
                var primary = frozenFinalists.FirstOrDefault(x => x.Track == trackName && x.Label.Contains("_#1"));
                if (primary.Candidate == null)
                    return;

                var r = stage3Results[primary.Label];
                bool oosPass = r.oosDef.Summary.NetProfit > 0 &&
                               r.oosDef.Summary.ProfitFactor >= 1.15 &&
                               r.oosStress.Summary.NetProfit > 0 &&
                               r.oosOhlc.Summary.NetProfit > 0 &&
                               r.oosDef.Summary.MaxDailyLossPct < 3.5 &&
                               r.oosDef.Summary.MaxOverallLossPct < 6.5 &&
                               r.oosDef.Summary.EmergencyFlattenCount == 0 &&
                               r.oosOhlc.Summary.MaxDailyLossPct < 3.5 &&
                               r.oosOhlc.Summary.MaxOverallLossPct < 6.5;

                reportSb.AppendLine($"- **{trackName} (`{primary.Label}`)**: OOS Gate Passed = **{oosPass}** (`OOS Def Net=${r.oosDef.Summary.NetProfit:+0.00;-0.00}, PF={r.oosDef.Summary.ProfitFactor:F2}; OOS M1Ohlc=${r.oosOhlc.Summary.NetProfit:+0.00;-0.00}; OOS Stress=${r.oosStress.Summary.NetProfit:+0.00;-0.00}`).");

                if (oosPass)
                {
                    anyExported = true;
                    string outPath = Path.Combine(presetsDir, fileName);
                    StrategyConfig exportCfg = PresetSerializer.CloneConfig(primary.Candidate.Config);
                    exportCfg.BaseRiskPercent = 0.50;
                    exportCfg.StopOnChallengeTargetReached = true;
                    var exportMeta = new PresetMetadata
                    {
                        Symbol = "XAUUSD",
                        Period = "m15",
                        EnableTrading = true,
                        EnforceXauUsdM5 = false,
                        InstanceLabel = instanceLabel,
                        LogRejections = false
                    };
                    PresetSerializer.SaveCbotset(outPath, exportCfg, exportMeta);
                    Console.WriteLine($"\nExported verified preset -> {outPath}");

                    reportSb.AppendLine();
                    reportSb.AppendLine($"### Full 12M Monthly Breakdown — `{fileName}` (`BaseRisk=0.50%`)");
                    reportSb.AppendLine("| Month | Trades | Wins | Losses | WR% | PF | Net ($) |");
                    reportSb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
                    foreach (BucketBreakdown m in FtmoChallengeEvaluator.BreakdownByMonth(r.fullDef.Trades))
                        reportSb.AppendLine($"| {m.Label} | {m.Trades} | {m.Wins} | {m.Losses} | {m.WinRatePct:F1}% | {m.ProfitFactor:F2} | {m.NetProfit:+0.00;-0.00} |");
                }
            }

            TryExportTrack("TrackA_Intra", "v2.2_m15_intraday_ftmo.cbotset", "SP_FTMO_M15_INTRA");
            TryExportTrack("TrackB_Swing", "v2.2_m15_swing_ftmo.cbotset", "SP_FTMO_M15_SWING");

            string reportPath = Path.Combine(outDir, "optimization_report.md");
            File.WriteAllText(reportPath, reportSb.ToString());
            Console.WriteLine($"Wrote optimization report -> {reportPath}");
            return anyExported ? 0 : 1;
        }

        private static PrimaryTimeFrame ResolvePrimaryTimeFrame(Dictionary<string, string> opts, PresetMetadata meta)
        {
            if (opts.TryGetValue("tf", out string rawTf) && !string.IsNullOrWhiteSpace(rawTf))
            {
                return string.Equals(rawTf, "m15", StringComparison.OrdinalIgnoreCase)
                    ? PrimaryTimeFrame.M15
                    : PrimaryTimeFrame.M5;
            }

            return string.Equals(meta?.Period, "m15", StringComparison.OrdinalIgnoreCase)
                ? PrimaryTimeFrame.M15
                : PrimaryTimeFrame.M5;
        }

        private static void AppendMarkdownTrainRow(StringBuilder sb, string label, OptimizationRunner.CandidateResult r)
        {
            FtmoRunSummary s = r.TrainResult.Summary;
            string flatStr = r.Config.EnableWeekendFlatten
                ? $"WkndFlat={r.Config.WeekendFlattenUtc.Hours:00}Z"
                : $"Flat={r.Config.ForceFlattenUtc?.Hours.ToString("00") ?? "Off"}Z";
            string p = $"H={r.Config.SessionStartUtc.Hours}-{r.Config.SessionEndUtc.Hours}, {flatStr}, H1={r.Config.H1Mode}, Trail={r.Config.TrailMode}, Slow={r.Config.RequireSlowEmaFilter}, Dir={r.Config.RequireDirectionalRawCandle}, Flip={r.Config.ExitOnOppositeTrend}, SlBuf={r.Config.SlBufferAtr:F2}, SlAtr=[{r.Config.MinSlAtr:F2},{r.Config.MaxSlAtr:F2}], Gap={r.Config.MinEmaGapAtr:F2}";
            sb.AppendLine($"| {label} | {r.Track} | {r.PlateauScore:F2} | {s.TotalTradesClosed} | {s.WinRatePct:F1}% | {s.ProfitFactor:F2} | {s.TotalReturnPct:+0.00;-0.00}% | {s.MaxPeakToTroughDrawdownPct:F2}% | {s.MaxDailyLossPct:F2}% | {r.TrainChallenge.Step1PassRatePct:F1}% | {r.TrainChallenge.Step2PassRatePct:F1}% | {r.TrainChallenge.BreachRatePct:F1}% | {r.Half1.ProfitFactor:F2} / ${r.Half1.NetProfit:+0;-0} | {r.Half2.ProfitFactor:F2} / ${r.Half2.NetProfit:+0;-0} | ${r.ExTop3Net:+0;-0} | ${r.LongNet:+0;-0} / ${r.ShortNet:+0;-0} | {p} |");
        }

        private static void PrintCandidateLine(OptimizationRunner.CandidateResult r)
        {
            FtmoRunSummary s = r.TrainResult.Summary;
            string flatStr = r.Config.EnableWeekendFlatten ? $"Wk{r.Config.WeekendFlattenUtc.Hours}Z" : $"Fl{r.Config.ForceFlattenUtc?.Hours ?? 99}Z";
            Console.WriteLine(
                $"  {r.Id,-16} | {r.Track,-12} | Sc={r.PlateauScore,6:F2} ({r.RawScore,6:F2}) | {s.TotalTradesClosed,3}T WR={s.WinRatePct,4:F1}% PF={s.ProfitFactor,4:F2} Ret={s.TotalReturnPct,+6:F2}% DD={s.MaxPeakToTroughDrawdownPct,4:F2}% Day={s.MaxDailyLossPct,4:F2}% | S1={r.TrainChallenge.Step1PassRatePct,5:F1}% S2={r.TrainChallenge.Step2PassRatePct,5:F1}% | Ex3=${r.ExTop3Net,+6:F0} L=${r.LongNet,+5:F0} S=${r.ShortNet,+5:F0} | H={r.Config.SessionStartUtc.Hours}-{r.Config.SessionEndUtc.Hours} {flatStr} H1={r.Config.H1Mode} Tr={r.Config.TrailMode} Slow={r.Config.RequireSlowEmaFilter} Dir={r.Config.RequireDirectionalRawCandle} Flp={r.Config.ExitOnOppositeTrend} Sl=[{r.Config.SlBufferAtr:F2},{r.Config.MinSlAtr:F2},{r.Config.MaxSlAtr:F2}]");
        }

        private static void WriteGridCsv(string path, IEnumerable<OptimizationRunner.CandidateResult> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("id,stage,track,disqualified,reason,raw_score,plateau_score,trades,win_rate,pf,return_pct,net_profit,ex_top3_net,long_net,short_net,peak_dd_pct,max_daily_pct,max_overall_pct,step1_pass_pct,step2_pass_pct,breach_pct,half1_pf,half1_net,half2_pf,half2_net,start_utc,end_utc,weekend_flat,force_flat_utc,h1_mode,slow_ema,dir_candle,trail_mode,exit_flip,enable_tp1,partial_frac,enable_tp2,tp2_r,sl_buf,min_sl_atr,max_sl_atr,ema_gap");
            foreach (var r in rows)
            {
                FtmoRunSummary s = r.TrainResult.Summary;
                sb.AppendLine(string.Join(",",
                    r.Id, r.Stage, r.Track ?? "", r.Disqualified, EscapeCsv(r.DisqualifyReason ?? ""),
                    r.RawScore.ToString("F4", CultureInfo.InvariantCulture),
                    r.PlateauScore.ToString("F4", CultureInfo.InvariantCulture),
                    s.TotalTradesClosed,
                    s.WinRatePct.ToString("F2", CultureInfo.InvariantCulture),
                    s.ProfitFactor.ToString("F4", CultureInfo.InvariantCulture),
                    s.TotalReturnPct.ToString("F4", CultureInfo.InvariantCulture),
                    s.NetProfit.ToString("F2", CultureInfo.InvariantCulture),
                    r.ExTop3Net.ToString("F2", CultureInfo.InvariantCulture),
                    r.LongNet.ToString("F2", CultureInfo.InvariantCulture),
                    r.ShortNet.ToString("F2", CultureInfo.InvariantCulture),
                    s.MaxPeakToTroughDrawdownPct.ToString("F4", CultureInfo.InvariantCulture),
                    s.MaxDailyLossPct.ToString("F4", CultureInfo.InvariantCulture),
                    s.MaxOverallLossPct.ToString("F4", CultureInfo.InvariantCulture),
                    r.TrainChallenge.Step1PassRatePct.ToString("F2", CultureInfo.InvariantCulture),
                    r.TrainChallenge.Step2PassRatePct.ToString("F2", CultureInfo.InvariantCulture),
                    r.TrainChallenge.BreachRatePct.ToString("F2", CultureInfo.InvariantCulture),
                    r.Half1.ProfitFactor.ToString("F2", CultureInfo.InvariantCulture),
                    r.Half1.NetProfit.ToString("F2", CultureInfo.InvariantCulture),
                    r.Half2.ProfitFactor.ToString("F2", CultureInfo.InvariantCulture),
                    r.Half2.NetProfit.ToString("F2", CultureInfo.InvariantCulture),
                    r.Config.SessionStartUtc.Hours,
                    r.Config.SessionEndUtc.Hours,
                    r.Config.EnableWeekendFlatten,
                    r.Config.ForceFlattenUtc?.Hours ?? -1,
                    r.Config.H1Mode,
                    r.Config.RequireSlowEmaFilter,
                    r.Config.RequireDirectionalRawCandle,
                    r.Config.TrailMode,
                    r.Config.ExitOnOppositeTrend,
                    r.Config.EnableTp1Partial,
                    r.Config.PartialCloseFraction.ToString("F2", CultureInfo.InvariantCulture),
                    r.Config.EnableHardTp2,
                    r.Config.Tp2R.ToString("F2", CultureInfo.InvariantCulture),
                    r.Config.SlBufferAtr.ToString("F2", CultureInfo.InvariantCulture),
                    r.Config.MinSlAtr.ToString("F2", CultureInfo.InvariantCulture),
                    r.Config.MaxSlAtr.ToString("F2", CultureInfo.InvariantCulture),
                    r.Config.MinEmaGapAtr.ToString("F2", CultureInfo.InvariantCulture)));
            }
            File.WriteAllText(path, sb.ToString());
        }

        private static void DumpTradesCsv(string path, IReadOnlyList<TradeLedgerEntry> trades)
        {
            var sb = new StringBuilder();
            sb.AppendLine("pid,dir,entry_utc,exit_utc,entry,exit,sl,sl_dist,sl_atr,atr,ext_atr,tp1,tp2,vol,tp1_hit,early_be,mfe_r,mae_r,gross,comm,net,category,reason");
            foreach (TradeLedgerEntry t in trades)
            {
                sb.AppendLine(string.Join(",",
                    t.PositionId, t.Direction, t.EntryTimeUtc.ToString("O"), t.ExitTimeUtc.ToString("O"),
                    t.EntryPrice.ToString("F2", CultureInfo.InvariantCulture),
                    t.FinalExitPrice.ToString("F2", CultureInfo.InvariantCulture),
                    t.InitialStopLoss.ToString("F2", CultureInfo.InvariantCulture),
                    t.SlDistancePrice.ToString("F2", CultureInfo.InvariantCulture),
                    t.SlDistanceAtr.ToString("F2", CultureInfo.InvariantCulture),
                    t.EntryAtr.ToString("F2", CultureInfo.InvariantCulture),
                    t.EntryPacExtensionAtr.ToString("F2", CultureInfo.InvariantCulture),
                    t.TakeProfit1.ToString("F2", CultureInfo.InvariantCulture),
                    t.TakeProfit2.ToString("F2", CultureInfo.InvariantCulture),
                    t.InitialVolumeUnits.ToString("F0", CultureInfo.InvariantCulture),
                    t.Tp1Hit, t.EarlyBeHit,
                    t.MfeR.ToString("F2", CultureInfo.InvariantCulture),
                    t.MaeR.ToString("F2", CultureInfo.InvariantCulture),
                    t.GrossProfit.ToString("F2", CultureInfo.InvariantCulture),
                    t.TotalCommission.ToString("F2", CultureInfo.InvariantCulture),
                    t.RealizedNetProfit.ToString("F2", CultureInfo.InvariantCulture),
                    EscapeCsv(t.ExitCategory),
                    EscapeCsv(t.CloseReason)));
            }
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, sb.ToString());
        }

        private static string EscapeCsv(string s) =>
            s.Contains(',') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

        private static Dictionary<string, string> ParseOptions(string[] args, int startIdx)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = startIdx; i < args.Length; i++)
            {
                string arg = args[i];
                if (!arg.StartsWith("--", StringComparison.Ordinal))
                    continue;
                string key = arg.Substring(2);
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    dict[key] = args[i + 1];
                    i++;
                }
                else
                {
                    dict[key] = "true";
                }
            }
            return dict;
        }

        private static string GetOpt(Dictionary<string, string> opts, string key, string fallback) =>
            opts.TryGetValue(key, out string v) ? v : fallback;

        private static string RequireOpt(Dictionary<string, string> opts, string key)
        {
            if (!opts.TryGetValue(key, out string v) || string.IsNullOrWhiteSpace(v))
                throw new ArgumentException($"Missing required option --{key}");
            return v;
        }

        private static DateTime ParseUtc(string raw)
        {
            DateTime parsed = DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            return DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        }

        private static SimulationMode ParseMode(string raw) =>
            raw.ToLowerInvariant() switch
            {
                "m5ohlc" => SimulationMode.M5OhlcConservative,
                "m1ohlc" or "m1ohlc-conservative" => SimulationMode.M1OhlcConservative,
                _ => SimulationMode.M1Open
            };

        private static int PrintUnknown(string cmd)
        {
            Console.Error.WriteLine($"Unknown command: {cmd}");
            PrintUsage();
            return 1;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("Usage: ScalpingPullback.Backtester <run|calibrate|diagnose|optimize> [options]");
        }
    }
}
