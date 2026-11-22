using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using cAlgo.Robots;

namespace cAlgo.Backtesting
{
    /// <summary>Rolling FTMO 2-step passability metrics computed from a continuous multi-month equity/trade log.</summary>
    public sealed class FtmoChallengeStats
    {
        public int WindowsEvaluated { get; init; }
        public double Step1PassRatePct { get; init; }
        public double Step2PassRatePct { get; init; }
        public double BreachRatePct { get; init; }
        public double MedianDaysToStep1 { get; init; }
        public double MedianDaysToStep2 { get; init; }
    }

    /// <summary>Sub-period or category performance breakdown.</summary>
    public sealed class BucketBreakdown
    {
        public string Label { get; init; }
        public int Trades { get; init; }
        public int Wins { get; init; }
        public int Losses { get; init; }
        public double WinRatePct { get; init; }
        public double NetProfit { get; init; }
        public double ProfitFactor { get; init; }
    }

    /// <summary>Computes FTMO 2-step challenge rolling passability, regime stability, and diagnostic buckets.</summary>
    public static class FtmoChallengeEvaluator
    {
        /// <summary>Simulates rolling FTMO Step 1 (+10%) and Step 2 (+5%) attempts across every trading day.</summary>
        public static FtmoChallengeStats EvaluateRollingChallenge(BacktestResult run, double initialBalance = 100000.0)
        {
            if (run == null || run.Days.Count < 10)
                return new FtmoChallengeStats();

            var tradesByDay = run.Trades
                .GroupBy(t => t.PragueEntryDate, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            IReadOnlyList<FtmoDayAudit> days = run.Days;
            int totalWindows = 0;
            int step1Passes = 0;
            int step2Passes = 0;
            int breaches = 0;
            var daysToStep1 = new List<double>();
            var daysToStep2 = new List<double>();

            // Evaluate every start day with at least 20 remaining active days in the sample
            int maxStart = Math.Max(0, days.Count - 20);
            for (int s = 0; s < maxStart; s++)
            {
                totalWindows++;
                DateTime startDate = DateTime.ParseExact(days[s].PragueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);

                bool step1Done = false;
                bool step2Done = false;
                bool breached = false;

                double phaseEquity = initialBalance;
                int phaseTradingDays = 0;
                int phaseStage = 1; // 1 = Step 1 (+10%), 2 = Step 2 (+5%)
                double step1DaysElapsed = 0;

                for (int i = s; i < days.Count && !breached && !step2Done; i++)
                {
                    FtmoDayAudit day = days[i];
                    double dayStart = phaseEquity;

                    // Approximate intrabar floating drawdown on the start day proportionally
                    double intrabarDailyDrop = Math.Max(0.0, day.MaxDailyLossUsd);
                    if (dayStart - intrabarDailyDrop <= initialBalance * 0.95 ||
                        phaseEquity - intrabarDailyDrop <= initialBalance * 0.90)
                    {
                        breached = true;
                        break;
                    }

                    if (tradesByDay.TryGetValue(day.PragueDate, out List<TradeLedgerEntry> dayTrades) && dayTrades.Count > 0)
                    {
                        phaseTradingDays++;
                        foreach (TradeLedgerEntry t in dayTrades)
                        {
                            phaseEquity += t.RealizedNetProfit;
                            double overallLoss = initialBalance - phaseEquity;
                            double dailyLoss = dayStart - phaseEquity;
                            if (dailyLoss >= initialBalance * 0.05 || overallLoss >= initialBalance * 0.10)
                            {
                                breached = true;
                                break;
                            }
                        }
                    }

                    if (breached)
                        break;

                    DateTime curDate = DateTime.ParseExact(day.PragueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    double elapsed = (curDate - startDate).TotalDays + 1.0;

                    if (phaseStage == 1 && phaseEquity >= initialBalance * 1.10 && phaseTradingDays >= 4)
                    {
                        step1Done = true;
                        step1DaysElapsed = elapsed;
                        daysToStep1.Add(elapsed);

                        // Advance into Step 2 starting next trading day on fresh $100k simulation
                        phaseStage = 2;
                        phaseEquity = initialBalance;
                        phaseTradingDays = 0;
                    }
                    else if (phaseStage == 2 && phaseEquity >= initialBalance * 1.05 && phaseTradingDays >= 4)
                    {
                        step2Done = true;
                        daysToStep2.Add(elapsed);
                    }
                }

                if (breached) breaches++;
                if (step1Done) step1Passes++;
                if (step2Done) step2Passes++;
            }

            if (totalWindows == 0)
                return new FtmoChallengeStats();

            return new FtmoChallengeStats
            {
                WindowsEvaluated = totalWindows,
                Step1PassRatePct = Math.Round((step1Passes * 100.0) / totalWindows, 2),
                Step2PassRatePct = Math.Round((step2Passes * 100.0) / totalWindows, 2),
                BreachRatePct = Math.Round((breaches * 100.0) / totalWindows, 2),
                MedianDaysToStep1 = Median(daysToStep1),
                MedianDaysToStep2 = Median(daysToStep2)
            };
        }

        /// <summary>Splits trades by monthly YYYY-MM buckets to check consistency across bull and bear markets.</summary>
        public static List<BucketBreakdown> BreakdownByMonth(IReadOnlyList<TradeLedgerEntry> trades) =>
            GroupTrades(trades, t => t.EntryTimeUtc.ToString("yyyy-MM", CultureInfo.InvariantCulture), sortByKey: true);

        /// <summary>Splits trades into first-half vs second-half of sample to check cross-regime balance.</summary>
        public static (BucketBreakdown firstHalf, BucketBreakdown secondHalf) SplitHalves(
            IReadOnlyList<TradeLedgerEntry> trades,
            DateTime startUtc,
            DateTime endUtc)
        {
            DateTime midUtc = new DateTime((startUtc.Ticks + endUtc.Ticks) / 2, DateTimeKind.Utc);
            var first = trades.Where(t => t.EntryTimeUtc < midUtc).ToList();
            var second = trades.Where(t => t.EntryTimeUtc >= midUtc).ToList();
            return (
                ComputeBucket($"Half1 ({startUtc:MMM}–{midUtc:MMM})", first),
                ComputeBucket($"Half2 ({midUtc:MMM}–{endUtc:MMM})", second)
            );
        }

        /// <summary>Prints rich diagnostic tables strictly on the provided run (e.g., Train window).</summary>
        public static string FormatDiagnosticsReport(BacktestResult run, DateTime startUtc, DateTime endUtc)
        {
            var sb = new StringBuilder();
            FtmoRunSummary s = run.Summary;
            FtmoChallengeStats challenge = EvaluateRollingChallenge(run, s.InitialBalance);
            (BucketBreakdown h1, BucketBreakdown h2) = SplitHalves(run.Trades, startUtc, endUtc);

            sb.AppendLine($"=== Backtest Diagnostics [{startUtc:yyyy-MM-dd} .. {endUtc:yyyy-MM-dd}] ===");
            sb.AppendLine(FtmoRunAudit.FormatReadableSummary(s));
            sb.AppendLine($"  Rolling FTMO ({challenge.WindowsEvaluated} starts): Step1Pass={challenge.Step1PassRatePct:F1}% (median {challenge.MedianDaysToStep1:F0}d), Step2Pass={challenge.Step2PassRatePct:F1}% (median {challenge.MedianDaysToStep2:F0}d), Breach={challenge.BreachRatePct:F1}%");
            sb.AppendLine($"  Regime Halves: {h1.Label} => {h1.Trades}T PF={h1.ProfitFactor:F2} ${h1.NetProfit:+0.00;-0.00} | {h2.Label} => {h2.Trades}T PF={h2.ProfitFactor:F2} ${h2.NetProfit:+0.00;-0.00}");

            AppendTable(sb, "Monthly Breakdown", BreakdownByMonth(run.Trades));
            AppendTable(sb, "Direction Split", GroupTrades(run.Trades, t => t.Direction == 1 ? "Long" : "Short", true));
            AppendTable(sb, "Entry Hour (UTC)", GroupTrades(run.Trades, t => $"{t.EntryHourUtc:00}:00 UTC", true));
            AppendTable(sb, "Exit Category", GroupTrades(run.Trades, t => t.ExitCategory ?? "Unknown", false));
            AppendTable(sb, "SL Distance ($)", GroupTrades(run.Trades, t =>
            {
                if (t.SlDistancePrice < 5.0) return "0_<5";
                if (t.SlDistancePrice < 6.0) return "1_5-6";
                if (t.SlDistancePrice < 8.0) return "2_6-8";
                if (t.SlDistancePrice < 12.0) return "3_8-12";
                return "4_12+";
            }, true));
            AppendTable(sb, "Primary ATR ($)", GroupTrades(run.Trades, t =>
            {
                if (t.EntryAtr < 3.0) return "0_<3";
                if (t.EntryAtr < 5.0) return "1_3-5";
                if (t.EntryAtr < 8.0) return "2_5-8";
                return "3_8+";
            }, true));
            AppendTable(sb, "PAC Extension (ATR)", GroupTrades(run.Trades, t =>
            {
                if (t.EntryPacExtensionAtr < 0.5) return "0_<0.5";
                if (t.EntryPacExtensionAtr < 1.0) return "1_0.5-1.0";
                if (t.EntryPacExtensionAtr < 1.5) return "2_1.0-1.5";
                if (t.EntryPacExtensionAtr < 1.8) return "3_1.5-1.8";
                return "4_1.8+";
            }, true));

            return sb.ToString();
        }

        private static List<BucketBreakdown> GroupTrades(
            IReadOnlyList<TradeLedgerEntry> trades,
            Func<TradeLedgerEntry, string> keySelector,
            bool sortByKey)
        {
            var groups = trades.GroupBy(keySelector, StringComparer.Ordinal)
                .Select(g => ComputeBucket(g.Key, g.ToList()));

            return (sortByKey
                ? groups.OrderBy(b => b.Label, StringComparer.Ordinal)
                : groups.OrderByDescending(b => b.Trades)).ToList();
        }

        private static BucketBreakdown ComputeBucket(string label, IReadOnlyList<TradeLedgerEntry> items)
        {
            int wins = 0, losses = 0;
            double grossWin = 0, grossLoss = 0;
            foreach (TradeLedgerEntry t in items)
            {
                if (t.RealizedNetProfit > 1e-6)
                {
                    wins++;
                    grossWin += t.RealizedNetProfit;
                }
                else if (t.RealizedNetProfit < -1e-6)
                {
                    losses++;
                    grossLoss += -t.RealizedNetProfit;
                }
            }

            double pf = grossLoss > 0 ? grossWin / grossLoss : (grossWin > 0 ? 999.0 : 0.0);
            double wr = items.Count > 0 ? (wins * 100.0) / items.Count : 0.0;
            return new BucketBreakdown
            {
                Label = label,
                Trades = items.Count,
                Wins = wins,
                Losses = losses,
                WinRatePct = Math.Round(wr, 2),
                NetProfit = Math.Round(grossWin - grossLoss, 2),
                ProfitFactor = Math.Round(pf, 2)
            };
        }

        private static void AppendTable(StringBuilder sb, string title, List<BucketBreakdown> rows)
        {
            sb.AppendLine($"\n  [{title}]");
            foreach (BucketBreakdown r in rows)
            {
                sb.AppendLine($"    {r.Label,-16} | T={r.Trades,3} (W={r.Wins,2}/L={r.Losses,2}, WR={r.WinRatePct,5:F1}%) | PF={r.ProfitFactor,5:F2} | Net=${r.NetProfit,+9:F2}");
            }
        }

        private static double Median(List<double> values)
        {
            if (values == null || values.Count == 0)
                return 0.0;
            values.Sort();
            int mid = values.Count / 2;
            return values.Count % 2 == 0
                ? (values[mid - 1] + values[mid]) / 2.0
                : values[mid];
        }
    }
}
