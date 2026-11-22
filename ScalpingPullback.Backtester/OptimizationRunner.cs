using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using cAlgo.Robots;
using cAlgo.Strategies;

namespace cAlgo.Backtesting
{
    /// <summary>Evaluates staged parameter grids with FTMO disqualifications, neighbor stability, OOS holdout, and cost stress.</summary>
    public sealed class OptimizationRunner
    {
        public sealed class CandidateResult
        {
            public string Id { get; init; }
            public string Stage { get; init; }
            public string Track { get; init; }
            public StrategyConfig Config { get; init; }
            public BacktestResult TrainResult { get; init; }
            public FtmoChallengeStats TrainChallenge { get; init; }
            public BucketBreakdown Half1 { get; init; }
            public BucketBreakdown Half2 { get; init; }
            public double ExTop3Net { get; init; }
            public double LongNet { get; init; }
            public double ShortNet { get; init; }
            public bool Disqualified { get; init; }
            public string DisqualifyReason { get; init; }
            public double RawScore { get; init; }
            public double PlateauScore { get; set; }
        }

        private readonly MarketDataSet _data;
        private readonly SimulationCostModel _baseCosts;
        private readonly DateTime _trainStartUtc;
        private readonly DateTime _trainEndUtc;

        public OptimizationRunner(
            MarketDataSet data,
            SimulationCostModel baseCosts,
            DateTime trainStartUtc,
            DateTime trainEndUtc)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            _baseCosts = baseCosts ?? SimulationCostModel.FtmoDefault;
            _trainStartUtc = DateTime.SpecifyKind(trainStartUtc, DateTimeKind.Utc);
            _trainEndUtc = DateTime.SpecifyKind(trainEndUtc, DateTimeKind.Utc);
        }

        public List<CandidateResult> EvaluateCandidates(
            IReadOnlyList<(string id, string stage, string track, StrategyConfig cfg)> candidates,
            SimulationMode mode = SimulationMode.M5OhlcConservative,
            PrimaryTimeFrame primaryTimeFrame = PrimaryTimeFrame.M15)
        {
            var results = new ConcurrentBag<CandidateResult>();
            var sw = Stopwatch.StartNew();

            Parallel.ForEach(candidates, item =>
            {
                StrategyConfig evalCfg = PresetSerializer.CloneConfig(item.cfg);
                evalCfg.StopOnChallengeTargetReached = false;
                evalCfg.Validate();

                BacktestResult res = BacktestEngine.Run(
                    _data,
                    evalCfg,
                    _trainStartUtc,
                    _trainEndUtc,
                    _baseCosts,
                    mode,
                    primaryTimeFrame: primaryTimeFrame);

                FtmoChallengeStats challenge = FtmoChallengeEvaluator.EvaluateRollingChallenge(res, evalCfg.InitialAccountBalance);
                (BucketBreakdown h1, BucketBreakdown h2) = FtmoChallengeEvaluator.SplitHalves(res.Trades, _trainStartUtc, _trainEndUtc);
                double exTop3Net = res.Trades.Select(t => t.RealizedNetProfit).OrderByDescending(x => x).Skip(3).Sum();
                double longNet = res.Trades.Where(t => t.Direction == 1).Sum(t => t.RealizedNetProfit);
                double shortNet = res.Trades.Where(t => t.Direction == -1).Sum(t => t.RealizedNetProfit);

                (bool disq, string disqReason, double score) = primaryTimeFrame == PrimaryTimeFrame.M15
                    ? ScoreM15TrainCandidate(res, challenge, h1, h2, exTop3Net, longNet, shortNet)
                    : ScoreTrainCandidate(res, challenge, h1, h2);

                results.Add(new CandidateResult
                {
                    Id = item.id,
                    Stage = item.stage,
                    Track = item.track,
                    Config = evalCfg,
                    TrainResult = res,
                    TrainChallenge = challenge,
                    Half1 = h1,
                    Half2 = h2,
                    ExTop3Net = Math.Round(exTop3Net, 2),
                    LongNet = Math.Round(longNet, 2),
                    ShortNet = Math.Round(shortNet, 2),
                    Disqualified = disq,
                    DisqualifyReason = disqReason,
                    RawScore = score,
                    PlateauScore = score
                });
            });

            sw.Stop();
            Console.WriteLine($"Evaluated {candidates.Count} candidates in {sw.Elapsed.TotalSeconds:F1}s ({primaryTimeFrame}, {mode})");

            return results
                .OrderBy(r => r.Disqualified ? 1 : 0)
                .ThenByDescending(r => r.RawScore)
                .ToList();
        }

        public static StrategyConfig CreateM15BaseConfig()
        {
            return new StrategyConfig
            {
                ChallengeStep = FtmoChallengeStep.Step1,
                InitialAccountBalance = 100000.0,
                BaseRiskPercent = 0.50,
                DrawdownThrottlePct = 3.00,
                DrawdownRiskMultiplier = 0.50,
                InternalDailyLossLimitPct = 2.50,
                DailyEmergencyFlattenPct = 3.50,
                InternalMaxLossLimitPct = 6.50,
                DailyProfitLockPct = 2.00,
                MaxTradesPerDay = 4,
                MaxConsecutiveLossesPerDay = 2,
                StopOnChallengeTargetReached = false,
                ChallengeTargetBufferPct = 0.10,
                EntryMode = EntrySignalMode.PacRecoveryArrow,
                TargetSlMode = TargetSlMode.FixedR,
                M15Mode = M15AlignmentMode.Off,
                H1Mode = H1AlignmentMode.FastMediumBias,
                MinPrimaryWarmupBars = 250,
                MinHtfWarmupBars = 200,
                MinEmaGapAtr = 0.20,
                MaxExtensionAtr = 1.80,
                SlBufferAtr = 0.25,
                MinSlAtr = 1.00,
                MaxSlAtr = 2.50,
                EnableTp1Partial = false,
                EnableHardTp2 = false,
                BreakevenTriggerR = 0.0,
                TrailAfterTp1Only = false,
                TrailMode = TrailingStopMode.PacOppositeBand,
                ExitOnOppositeTrend = true,
                WeekendFlattenUtc = TimeSpan.FromHours(20),
                CooldownBarsAfterClose = 2,
                MaxSpreadPrice = 0.60,
                MaxSpreadToAtrRatio = 0.25
            };
        }

        public static List<(string id, string stage, string track, StrategyConfig cfg)> BuildM15Stage1Grid()
        {
            var list = new List<(string, string, string, StrategyConfig)>();
            (string Track, int StartH, int EndH, int? ForceFlatH, bool WeekendFlat)[] windows =
            {
                ("TrackA_Intra", 0, 19, 20, false),
                ("TrackA_Intra", 0, 20, 20, false),
                ("TrackB_Swing", 0, 20, null, true),
                ("TrackB_Swing", 0, 21, null, true)
            };

            H1AlignmentMode[] h1Modes = { H1AlignmentMode.FastMediumBias, H1AlignmentMode.StrictTrend };
            TrailingStopMode[] trails = { TrailingStopMode.PacOppositeBand, TrailingStopMode.FastEma };
            bool[] slowEmas = { false, true };
            bool[] dirCandles = { false, true };
            bool[] flipExits = { true, false };

            int id = 1;
            foreach (var win in windows)
            foreach (H1AlignmentMode h1 in h1Modes)
            foreach (TrailingStopMode trail in trails)
            foreach (bool slow in slowEmas)
            foreach (bool dir in dirCandles)
            foreach (bool flip in flipExits)
            {
                StrategyConfig c = CreateM15BaseConfig();
                c.SessionStartUtc = TimeSpan.FromHours(win.StartH);
                c.SessionEndUtc = TimeSpan.FromHours(win.EndH);
                c.ForceFlattenUtc = win.ForceFlatH.HasValue ? TimeSpan.FromHours(win.ForceFlatH.Value) : (TimeSpan?)null;
                c.EnableWeekendFlatten = win.WeekendFlat;
                c.H1Mode = h1;
                c.TrailMode = trail;
                c.RequireSlowEmaFilter = slow;
                c.MinPrimaryWarmupBars = slow ? 600 : 250;
                c.RequireDirectionalRawCandle = dir;
                c.ExitOnOppositeTrend = flip;
                list.Add(($"M15_{id++:000}", "M15_Stage1", win.Track, c));
            }

            return list;
        }

        public static List<(string id, string stage, string track, StrategyConfig cfg)> BuildM15ExitAbGrid(
            CandidateResult trackAAnchor,
            CandidateResult trackBAnchor)
        {
            var list = new List<(string, string, string, StrategyConfig)>();
            var anchors = new[] { trackAAnchor, trackBAnchor }.Where(a => a != null).ToArray();

            int id = 1;
            foreach (CandidateResult anchor in anchors)
            {
                void AddVariant(string variantName, Action<StrategyConfig> mutate)
                {
                    StrategyConfig c = PresetSerializer.CloneConfig(anchor.Config);
                    mutate(c);
                    c.StopOnChallengeTargetReached = false;
                    list.Add(($"EAB_{id++:00}_{variantName}", $"ExitAB_{anchor.Track}", anchor.Track, c));
                }

                AddVariant("Uncapped", c =>
                {
                    c.EnableTp1Partial = false;
                    c.EnableHardTp2 = false;
                    c.BreakevenTriggerR = 0.0;
                    c.TrailAfterTp1Only = false;
                });

                AddVariant("TP1_1.5R_30pct", c =>
                {
                    c.EnableTp1Partial = true;
                    c.Tp1R = 1.50;
                    c.PartialCloseFraction = 0.30;
                    c.EnableHardTp2 = false;
                    c.BreakevenTriggerR = 0.0;
                    c.TrailAfterTp1Only = false;
                });

                AddVariant("TP1_1.5R_50pct", c =>
                {
                    c.EnableTp1Partial = true;
                    c.Tp1R = 1.50;
                    c.PartialCloseFraction = 0.50;
                    c.EnableHardTp2 = false;
                    c.BreakevenTriggerR = 0.0;
                    c.TrailAfterTp1Only = false;
                });

                AddVariant("TP1_2.0R_30pct", c =>
                {
                    c.EnableTp1Partial = true;
                    c.Tp1R = 2.00;
                    c.PartialCloseFraction = 0.30;
                    c.EnableHardTp2 = false;
                    c.BreakevenTriggerR = 0.0;
                    c.TrailAfterTp1Only = false;
                });

                AddVariant("HardTP2_6R", c =>
                {
                    c.EnableTp1Partial = false;
                    c.EnableHardTp2 = true;
                    c.Tp2R = 6.00;
                    c.MaxTp2R = 6.00;
                    c.BreakevenTriggerR = 0.0;
                    c.TrailAfterTp1Only = false;
                });

                AddVariant("HardTP2_8R", c =>
                {
                    c.EnableTp1Partial = false;
                    c.EnableHardTp2 = true;
                    c.Tp2R = 8.00;
                    c.MaxTp2R = 8.00;
                    c.BreakevenTriggerR = 0.0;
                    c.TrailAfterTp1Only = false;
                });
            }

            return list;
        }

        public static List<(string id, string stage, string track, StrategyConfig cfg)> BuildM15Stage2FineGrid(
            StrategyConfig anchor,
            string track,
            string prefix)
        {
            var list = new List<(string, string, string, StrategyConfig)>();
            double[] slBufs = { 0.15, 0.25, 0.35 };
            double[] minSls = { 0.80, 1.00, 1.25 };
            double[] maxSls = { 2.20, 2.50, 3.00 };
            double[] emaGaps = { 0.15, 0.20 };

            int id = 1;
            foreach (double slBuf in slBufs)
            foreach (double minSl in minSls)
            foreach (double maxSl in maxSls)
            foreach (double gap in emaGaps)
            {
                StrategyConfig c = PresetSerializer.CloneConfig(anchor);
                c.SlBufferAtr = slBuf;
                c.MinSlAtr = minSl;
                c.MaxSlAtr = maxSl;
                c.MinEmaGapAtr = gap;
                c.StopOnChallengeTargetReached = false;
                list.Add(($"{prefix}_{id++:000}", $"M15_Stage2_{track}", track, c));
            }

            return list;
        }

        /// <summary>Computes neighbor-stability plateau scores across M15 Stage 2 fine-grid points.</summary>
        public static void ComputeM15NeighborPlateauScores(List<CandidateResult> fineResults)
        {
            foreach (CandidateResult target in fineResults)
            {
                if (target.Disqualified)
                {
                    target.PlateauScore = -9999.0;
                    continue;
                }

                var neighbors = new List<double> { target.RawScore };
                foreach (CandidateResult other in fineResults)
                {
                    if (ReferenceEquals(target, other) || other.Disqualified)
                        continue;

                    int diffCount = 0;
                    if (Math.Abs(target.Config.SlBufferAtr - other.Config.SlBufferAtr) > 1e-6) diffCount++;
                    if (Math.Abs(target.Config.MinSlAtr - other.Config.MinSlAtr) > 1e-6) diffCount++;
                    if (Math.Abs(target.Config.MaxSlAtr - other.Config.MaxSlAtr) > 1e-6) diffCount++;
                    if (Math.Abs(target.Config.MinEmaGapAtr - other.Config.MinEmaGapAtr) > 1e-6) diffCount++;

                    if (diffCount == 1)
                        neighbors.Add(other.RawScore);
                }

                double neighborMean = neighbors.Average();
                target.PlateauScore = Math.Round(0.45 * target.RawScore + 0.55 * neighborMean, 4);
            }
        }

        public static (bool disqualified, string reason, double score) ScoreM15TrainCandidate(
            BacktestResult res,
            FtmoChallengeStats challenge,
            BucketBreakdown h1,
            BucketBreakdown h2,
            double exTop3Net,
            double longNet,
            double shortNet)
        {
            FtmoRunSummary s = res.Summary;
            if (s.EmergencyFlattenCount > 0)
                return (true, "Emergency flatten triggered", -1000.0);
            if (s.MaxDailyLossPct >= 3.5)
                return (true, $"MaxDailyLoss {s.MaxDailyLossPct:F2}% >= 3.5%", -1000.0);
            if (s.MaxOverallLossPct >= 6.5)
                return (true, $"MaxOverallLoss {s.MaxOverallLossPct:F2}% >= 6.5%", -1000.0);
            if (s.TotalTradesClosed < 60)
                return (true, $"Insufficient trades ({s.TotalTradesClosed} < 60)", -500.0);
            if (s.NetProfit <= 0 || s.ProfitFactor < 1.30)
                return (true, $"Weak expectancy (PF={s.ProfitFactor:F2}, Net=${s.NetProfit:F0})", -200.0);
            if (h1.Trades < 20 || h2.Trades < 20)
                return (true, $"Unbalanced trade distribution ({h1.Trades} vs {h2.Trades})", -300.0);
            if (h1.NetProfit <= 0 || h2.NetProfit <= 0 || Math.Min(h1.ProfitFactor, h2.ProfitFactor) < 1.15)
                return (true, $"Imbalanced regime half ({h1.ProfitFactor:F2}/{h1.NetProfit:+0;-0}, {h2.ProfitFactor:F2}/{h2.NetProfit:+0;-0})", -150.0);
            if (longNet <= 0 || shortNet <= 0)
                return (true, $"One-sided direction (L=${longNet:F0}, S=${shortNet:F0})", -150.0);
            if (exTop3Net <= 0)
                return (true, $"Top-3 outlier dependent (ExTop3=${exTop3Net:F0})", -150.0);

            double calmar = s.TotalReturnPct / Math.Max(1.0, s.MaxPeakToTroughDrawdownPct);
            double pfBonus = Math.Min(3.0, s.ProfitFactor) * 4.0;
            double passBonus = (challenge.Step1PassRatePct * 0.12) + (challenge.Step2PassRatePct * 0.18) - (challenge.BreachRatePct * 0.40);
            double regimeBonus = Math.Min(h1.ProfitFactor, h2.ProfitFactor) * 3.0;
            double ddPenalty = Math.Max(0.0, s.MaxPeakToTroughDrawdownPct - 3.5) * 1.5;

            double score = calmar * 2.5 + pfBonus + passBonus + regimeBonus - ddPenalty;
            return (false, null, Math.Round(score, 4));
        }

        public static List<(string id, string stage, StrategyConfig cfg)> BuildStage1PresetGrid(StrategyConfig baseCfg)
        {
            var list = new List<(string, string, StrategyConfig)>();
            int[] startHours = { 2, 6, 7 };
            int[] endHours = { 10, 11 };
            H1AlignmentMode[] h1Modes = { H1AlignmentMode.Off, H1AlignmentMode.FastMediumBias };
            bool[] slowEmas = { false, true };
            bool[] dirCandles = { false, true };
            TrailingStopMode[] trails =
            {
                TrailingStopMode.PacOppositeBand,
                TrailingStopMode.ConfirmedFractal,
                TrailingStopMode.TightestOfPacAndFractal
            };
            bool[] flipExits = { true, false };

            int id = 1;
            foreach (int sh in startHours)
            foreach (int eh in endHours)
            foreach (H1AlignmentMode h1 in h1Modes)
            foreach (bool slow in slowEmas)
            foreach (bool dir in dirCandles)
            foreach (TrailingStopMode trail in trails)
            foreach (bool flip in flipExits)
            {
                StrategyConfig c = PresetSerializer.CloneConfig(baseCfg);
                c.SessionStartUtc = TimeSpan.FromHours(sh);
                c.SessionEndUtc = TimeSpan.FromHours(eh);
                c.H1Mode = h1;
                c.RequireSlowEmaFilter = slow;
                c.MinPrimaryWarmupBars = slow ? Math.Max(600, c.SlowEmaLength) : 250;
                c.RequireDirectionalRawCandle = dir;
                c.TrailMode = trail;
                c.ExitOnOppositeTrend = flip;
                c.StopOnChallengeTargetReached = false;

                list.Add(($"S1_{id++:000}", "Stage1_Preset", c));
            }

            return list;
        }

        public static (bool disqualified, string reason, double score) ScoreTrainCandidate(
            BacktestResult res,
            FtmoChallengeStats challenge,
            BucketBreakdown h1,
            BucketBreakdown h2)
        {
            FtmoRunSummary s = res.Summary;
            if (s.EmergencyFlattenCount > 0)
                return (true, "Emergency flatten triggered", -1000.0);
            if (s.MaxDailyLossPct >= 3.5)
                return (true, $"MaxDailyLoss {s.MaxDailyLossPct:F2}% >= 3.5%", -1000.0);
            if (s.MaxOverallLossPct >= 6.5)
                return (true, $"MaxOverallLoss {s.MaxOverallLossPct:F2}% >= 6.5%", -1000.0);
            if (s.TotalTradesClosed < 40)
                return (true, $"Insufficient trades ({s.TotalTradesClosed} < 40)", -500.0);
            if (s.NetProfit <= 0 || s.ProfitFactor < 1.15)
                return (true, $"Weak expectancy (PF={s.ProfitFactor:F2}, Net=${s.NetProfit:F0})", -200.0);

            if (h1.Trades < 12 || h2.Trades < 12)
                return (true, $"Unbalanced trade distribution ({h1.Trades} vs {h2.Trades})", -300.0);
            if (h1.NetProfit <= 0 || h2.NetProfit <= 0)
                return (true, $"Negative regime half ({h1.NetProfit:+0;-0} / {h2.NetProfit:+0;-0})", -150.0);

            double calmar = s.TotalReturnPct / Math.Max(1.0, s.MaxPeakToTroughDrawdownPct);
            double pfBonus = Math.Min(3.0, s.ProfitFactor) * 4.0;
            double passBonus = (challenge.Step1PassRatePct * 0.12) + (challenge.Step2PassRatePct * 0.18) - (challenge.BreachRatePct * 0.40);
            double regimeBonus = Math.Min(h1.ProfitFactor, h2.ProfitFactor) * 3.0;
            double ddPenalty = Math.Max(0.0, s.MaxPeakToTroughDrawdownPct - 3.0) * 1.5;

            double score = calmar * 2.5 + pfBonus + passBonus + regimeBonus - ddPenalty;
            return (false, null, Math.Round(score, 4));
        }
    }
}
