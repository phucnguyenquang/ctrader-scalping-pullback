using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using cAlgo.Strategies;

namespace cAlgo.Robots
{
    /// <summary>Per-Prague-day equity, drawdown, and realized P&L summary.</summary>
    public sealed class FtmoDayAudit
    {
        public string PragueDate { get; set; }
        public double DayStartEquity { get; set; }
        public double MinEquity { get; set; }
        public double MaxEquity { get; set; }
        public double EndEquity { get; set; }
        public double MaxDailyLossPct { get; set; }
        public double MaxDailyLossUsd { get; set; }
        public int TradesOpened { get; set; }
        public double RealizedNetProfit { get; set; }
    }

    /// <summary>Structured FTMO challenge run summary emitted at cBot stop or backtest end.</summary>
    public sealed class FtmoRunSummary
    {
        public DateTime StartedUtc { get; init; }
        public DateTime EndedUtc { get; init; }
        public string Symbol { get; init; }
        public string TimeFrame { get; init; }
        public string ChallengeStep { get; init; }
        public string EntryMode { get; init; }
        public string TargetSlMode { get; init; }
        public string M15Mode { get; init; }
        public string H1Mode { get; init; }
        public string TrailMode { get; init; }
        public double InitialBalance { get; init; }
        public double EndingBalance { get; init; }
        public double EndingEquity { get; init; }
        public double TotalReturnPct { get; init; }
        public double MaxDailyLossPct { get; init; }
        public double MaxDailyLossUsd { get; init; }
        public double MaxOverallLossPct { get; init; }
        public double MaxOverallLossUsd { get; init; }
        public double MaxPeakToTroughDrawdownPct { get; init; }
        public double MaxPeakToTroughDrawdownUsd { get; init; }
        public bool FtmoDailyLimitBreached { get; init; }
        public bool FtmoOverallLimitBreached { get; init; }
        public int EmergencyFlattenCount { get; init; }
        public int TradingDaysCount { get; init; }
        public bool MinTradingDaysMet { get; init; }
        public bool ChallengeTargetReached { get; init; }
        public int RawSignalCount { get; init; }
        public int RawM5ArrowCount { get; init; }
        public int SignalsEvaluated { get; init; }
        public int TotalTradesOpened { get; init; }
        public int TotalTradesClosed { get; init; }
        public int WinningTrades { get; init; }
        public int LosingTrades { get; init; }
        public int BreakevenTrades { get; init; }
        public double WinRatePct { get; init; }
        public double GrossProfit { get; init; }
        public double GrossLoss { get; init; }
        public double NetProfit { get; init; }
        public double ProfitFactor { get; init; }
        public int Tp1PartialCount { get; init; }
        public int ForceFlattenCount { get; init; }
        public int OppositeTrendExitCount { get; init; }
        public int OpenPositionsAtStop { get; init; }
        public Dictionary<string, int> RejectionCounts { get; init; } = new Dictionary<string, int>();
    }

    /// <summary>Tracks FTMO audit metrics, Prague daily observations, trade outcomes, and entry rejections.</summary>
    public sealed class FtmoRunAudit
    {
        private readonly StrategyConfig _config;
        private readonly TimeZoneInfo _pragueTz;
        private readonly Dictionary<string, FtmoDayAudit> _days = new Dictionary<string, FtmoDayAudit>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _rejections = new Dictionary<string, int>(StringComparer.Ordinal);

        private DateTime? _startedUtc;
        private DateTime? _endedUtc;
        private bool _hasObservedEquity;
        private double _peakEquity;
        private double _maxDailyLossUsd;
        private double _maxDailyLossPct;
        private double _maxOverallLossUsd;
        private double _maxOverallLossPct;
        private double _maxPeakToTroughDrawdownUsd;
        private double _maxPeakToTroughDrawdownPct;

        private int _rawSignalCount;
        private int _rawM5ArrowCount;
        private int _signalsEvaluated;
        private int _totalTradesOpened;
        private int _totalTradesClosed;
        private int _winningTrades;
        private int _losingTrades;
        private int _breakevenTrades;
        private double _grossProfit;
        private double _grossLoss;
        private int _tp1PartialCount;
        private int _emergencyFlattenCount;
        private int _forceFlattenCount;
        private int _oppositeTrendExitCount;

        public FtmoRunAudit(StrategyConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _pragueTz = ResolvePragueTimeZone();
            _peakEquity = config.InitialAccountBalance;
        }

        public IReadOnlyDictionary<string, FtmoDayAudit> Days => _days;
        public IReadOnlyDictionary<string, int> RejectionCounts => _rejections;

        /// <summary>Records an equity observation and updates daily, overall, and peak-to-trough drawdown bounds.</summary>
        public void ObserveEquity(DateTime timeUtc, double equity, double dayStartEquity)
        {
            DateTime utc = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc);
            _startedUtc ??= utc;
            if (!_endedUtc.HasValue || utc > _endedUtc.Value)
                _endedUtc = utc;

            if (!_hasObservedEquity)
            {
                _hasObservedEquity = true;
                _peakEquity = Math.Max(_config.InitialAccountBalance, equity);
            }
            else if (equity > _peakEquity)
            {
                _peakEquity = equity;
            }

            double peakDdUsd = Math.Max(0.0, _peakEquity - equity);
            double peakDdPct = _peakEquity > 0 ? (peakDdUsd / _peakEquity) * 100.0 : 0.0;
            _maxPeakToTroughDrawdownUsd = Math.Max(_maxPeakToTroughDrawdownUsd, peakDdUsd);
            _maxPeakToTroughDrawdownPct = Math.Max(_maxPeakToTroughDrawdownPct, peakDdPct);

            double initial = _config.InitialAccountBalance;
            double overallLossUsd = Math.Max(0.0, initial - equity);
            double overallLossPct = initial > 0 ? (overallLossUsd / initial) * 100.0 : 0.0;
            _maxOverallLossUsd = Math.Max(_maxOverallLossUsd, overallLossUsd);
            _maxOverallLossPct = Math.Max(_maxOverallLossPct, overallLossPct);

            double dailyLossUsd = Math.Max(0.0, dayStartEquity - equity);
            double dailyLossPct = initial > 0 ? (dailyLossUsd / initial) * 100.0 : 0.0;
            _maxDailyLossUsd = Math.Max(_maxDailyLossUsd, dailyLossUsd);
            _maxDailyLossPct = Math.Max(_maxDailyLossPct, dailyLossPct);

            FtmoDayAudit day = GetOrCreateDay(utc, dayStartEquity, equity);
            day.DayStartEquity = dayStartEquity;
            day.MinEquity = Math.Min(day.MinEquity, equity);
            day.MaxEquity = Math.Max(day.MaxEquity, equity);
            day.EndEquity = equity;
            day.MaxDailyLossUsd = Math.Max(day.MaxDailyLossUsd, dailyLossUsd);
            day.MaxDailyLossPct = Math.Max(day.MaxDailyLossPct, dailyLossPct);
        }

        public void RecordSignalSeen() => _rawSignalCount++;

        public void RecordArrowSeen() => _rawM5ArrowCount++;

        public void RecordEvaluation() => _signalsEvaluated++;

        /// <summary>Increments the normalized rejection diagnostic counter.</summary>
        public void RecordRejection(string rawReason)
        {
            string key = NormalizeRejectionReason(rawReason);
            _rejections.TryGetValue(key, out int count);
            _rejections[key] = count + 1;
        }

        public void RecordTradeOpened(DateTime timeUtc)
        {
            DateTime utc = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc);
            _totalTradesOpened++;
            FtmoDayAudit day = GetOrCreateDay(utc, _config.InitialAccountBalance, _config.InitialAccountBalance);
            day.TradesOpened++;
        }

        public void RecordTp1Partial() => _tp1PartialCount++;

        public void RecordEmergencyFlatten() => _emergencyFlattenCount++;

        public void RecordExitReason(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                return;

            if (reason.Contains("flatten", StringComparison.OrdinalIgnoreCase))
                _forceFlattenCount++;
            else if (reason.Contains("trend flipped", StringComparison.OrdinalIgnoreCase) ||
                     reason.Contains("opposite", StringComparison.OrdinalIgnoreCase))
                _oppositeTrendExitCount++;
        }

        public void RecordTradeClosed(DateTime timeUtc, double totalNetProfit)
        {
            DateTime utc = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc);
            _totalTradesClosed++;
            if (totalNetProfit > 1e-6)
            {
                _winningTrades++;
                _grossProfit += totalNetProfit;
            }
            else if (totalNetProfit < -1e-6)
            {
                _losingTrades++;
                _grossLoss += -totalNetProfit;
            }
            else
            {
                _breakevenTrades++;
            }

            FtmoDayAudit day = GetOrCreateDay(utc, _config.InitialAccountBalance, _config.InitialAccountBalance);
            day.RealizedNetProfit += totalNetProfit;
        }

        /// <summary>Builds a complete immutable run summary from observed metrics.</summary>
        public FtmoRunSummary BuildSummary(
            DateTime endedUtc,
            string symbol,
            string timeFrame,
            double endingBalance,
            double endingEquity,
            int tradingDaysCount,
            int openPositionsAtStop)
        {
            DateTime utcEnd = DateTime.SpecifyKind(endedUtc, DateTimeKind.Utc);
            DateTime started = _startedUtc ?? utcEnd;
            DateTime ended = _endedUtc.HasValue && _endedUtc.Value > utcEnd ? _endedUtc.Value : utcEnd;

            double initial = _config.InitialAccountBalance;
            double totalReturnPct = initial > 0 ? ((endingBalance - initial) / initial) * 100.0 : 0.0;
            double netProfit = _grossProfit - _grossLoss;
            double winRate = _totalTradesClosed > 0 ? (_winningTrades * 100.0) / _totalTradesClosed : 0.0;
            double profitFactor = _grossLoss > 0
                ? _grossProfit / _grossLoss
                : (_grossProfit > 0 ? 999.0 : 0.0);

            return new FtmoRunSummary
            {
                StartedUtc = started,
                EndedUtc = ended,
                Symbol = symbol ?? string.Empty,
                TimeFrame = timeFrame ?? string.Empty,
                ChallengeStep = _config.ChallengeStep.ToString(),
                EntryMode = _config.EntryMode.ToString(),
                TargetSlMode = _config.TargetSlMode.ToString(),
                M15Mode = _config.M15Mode.ToString(),
                H1Mode = _config.H1Mode.ToString(),
                TrailMode = _config.TrailMode.ToString(),
                InitialBalance = Math.Round(initial, 2),
                EndingBalance = Math.Round(endingBalance, 2),
                EndingEquity = Math.Round(endingEquity, 2),
                TotalReturnPct = Math.Round(totalReturnPct, 4),
                MaxDailyLossPct = Math.Round(_maxDailyLossPct, 4),
                MaxDailyLossUsd = Math.Round(_maxDailyLossUsd, 2),
                MaxOverallLossPct = Math.Round(_maxOverallLossPct, 4),
                MaxOverallLossUsd = Math.Round(_maxOverallLossUsd, 2),
                MaxPeakToTroughDrawdownPct = Math.Round(_maxPeakToTroughDrawdownPct, 4),
                MaxPeakToTroughDrawdownUsd = Math.Round(_maxPeakToTroughDrawdownUsd, 2),
                FtmoDailyLimitBreached = _maxDailyLossPct >= 5.0,
                FtmoOverallLimitBreached = _maxOverallLossPct >= 10.0,
                EmergencyFlattenCount = _emergencyFlattenCount,
                TradingDaysCount = tradingDaysCount,
                MinTradingDaysMet = tradingDaysCount >= 4,
                ChallengeTargetReached = totalReturnPct >= _config.ChallengeTargetPercent,
                RawSignalCount = _rawSignalCount,
                RawM5ArrowCount = _rawM5ArrowCount,
                SignalsEvaluated = _signalsEvaluated,
                TotalTradesOpened = _totalTradesOpened,
                TotalTradesClosed = _totalTradesClosed,
                WinningTrades = _winningTrades,
                LosingTrades = _losingTrades,
                BreakevenTrades = _breakevenTrades,
                WinRatePct = Math.Round(winRate, 2),
                GrossProfit = Math.Round(_grossProfit, 2),
                GrossLoss = Math.Round(_grossLoss, 2),
                NetProfit = Math.Round(netProfit, 2),
                ProfitFactor = Math.Round(profitFactor, 4),
                Tp1PartialCount = _tp1PartialCount,
                ForceFlattenCount = _forceFlattenCount,
                OppositeTrendExitCount = _oppositeTrendExitCount,
                OpenPositionsAtStop = openPositionsAtStop,
                RejectionCounts = _rejections
                    .OrderByDescending(kv => kv.Value)
                    .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                    .ToDictionary(kv => kv.Key, kv => kv.Value)
            };
        }

        public string ToSummaryJson(FtmoRunSummary summary)
        {
            if (summary == null)
                throw new ArgumentNullException(nameof(summary));

            return JsonSerializer.Serialize(summary);
        }

        public IReadOnlyList<string> ToDailyJsonLines()
        {
            return _days.Values
                .OrderBy(d => d.PragueDate, StringComparer.Ordinal)
                .Select(d => JsonSerializer.Serialize(d))
                .ToArray();
        }

        public static string FormatReadableSummary(FtmoRunSummary s)
        {
            if (s == null)
                return string.Empty;

            var sb = new StringBuilder();
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "FTMO Run Summary [{0} {1}] Step={2}, Entry={3}, SlTp={4}, M15={5}, H1={6}, Trail={7}, Return={8:+0.00;-0.00;0.00}% (${9:+0.00;-0.00;0.00}), Balance=${10:0.00}, Equity=${11:0.00}",
                s.Symbol,
                s.TimeFrame,
                s.ChallengeStep,
                s.EntryMode,
                s.TargetSlMode,
                s.M15Mode,
                s.H1Mode,
                s.TrailMode,
                s.TotalReturnPct,
                s.NetProfit,
                s.EndingBalance,
                s.EndingEquity);
            sb.AppendLine();
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "  Risk: MaxDailyLoss={0:0.00}% (${1:0.00}), MaxOverallLoss={2:0.00}% (${3:0.00}), PeakDD={4:0.00}% (${5:0.00}), BreachDaily={6}, BreachOverall={7}, EmergencyFlattens={8}",
                s.MaxDailyLossPct,
                s.MaxDailyLossUsd,
                s.MaxOverallLossPct,
                s.MaxOverallLossUsd,
                s.MaxPeakToTroughDrawdownPct,
                s.MaxPeakToTroughDrawdownUsd,
                s.FtmoDailyLimitBreached,
                s.FtmoOverallLimitBreached,
                s.EmergencyFlattenCount);
            sb.AppendLine();
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "  Trades: Signals={0}, Arrows={1}, Eval={2}, Opened={3}, Closed={4} (W={5}/L={6}/BE={7}, WinRate={8:0.00}%, PF={9:0.00}), TP1={10}, NewsFlatten={11}, FlipExit={12}, TradingDays={13} (Min4={14}), TargetReached={15}",
                s.RawSignalCount,
                s.RawM5ArrowCount,
                s.SignalsEvaluated,
                s.TotalTradesOpened,
                s.TotalTradesClosed,
                s.WinningTrades,
                s.LosingTrades,
                s.BreakevenTrades,
                s.WinRatePct,
                s.ProfitFactor,
                s.Tp1PartialCount,
                s.ForceFlattenCount,
                s.OppositeTrendExitCount,
                s.TradingDaysCount,
                s.MinTradingDaysMet,
                s.ChallengeTargetReached);

            if (s.RejectionCounts != null && s.RejectionCounts.Count > 0)
            {
                sb.AppendLine();
                string topRejections = string.Join(", ", s.RejectionCounts.Take(8).Select(kv => $"{kv.Key}={kv.Value}"));
                sb.Append("  TopRejections: ").Append(topRejections);
            }

            return sb.ToString();
        }

        private FtmoDayAudit GetOrCreateDay(DateTime utc, double dayStartEquity, double initialEquity)
        {
            string key = TimeZoneInfo.ConvertTimeFromUtc(utc, _pragueTz).Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!_days.TryGetValue(key, out FtmoDayAudit day))
            {
                day = new FtmoDayAudit
                {
                    PragueDate = key,
                    DayStartEquity = dayStartEquity,
                    MinEquity = initialEquity,
                    MaxEquity = initialEquity,
                    EndEquity = initialEquity
                };
                _days[key] = day;
            }
            return day;
        }

        private static string NormalizeRejectionReason(string rawReason)
        {
            if (string.IsNullOrWhiteSpace(rawReason))
                return "Unknown";

            if (rawReason.StartsWith("M5 warmup incomplete", StringComparison.Ordinal))
                return "M5 warmup incomplete";
            if (rawReason.StartsWith("FTMO max loss guard active", StringComparison.Ordinal))
                return "FTMO max loss guard active";
            if (rawReason.StartsWith("FTMO daily loss guard active", StringComparison.Ordinal))
                return "FTMO daily loss guard active";
            if (rawReason.StartsWith("Challenge target reached", StringComparison.Ordinal))
                return "Challenge target reached";
            if (rawReason.StartsWith("Daily profit lock reached", StringComparison.Ordinal))
                return "Daily profit lock reached";
            if (rawReason.StartsWith("Max trades per day reached", StringComparison.Ordinal))
                return "Max trades per day reached";
            if (rawReason.StartsWith("Daily consecutive loss limit reached", StringComparison.Ordinal))
                return "Daily consecutive loss limit reached";
            if (rawReason.StartsWith("Spread ", StringComparison.Ordinal) && rawReason.Contains("exceeds max", StringComparison.Ordinal))
                return "Spread exceeds max";
            if (rawReason.StartsWith("Spread ", StringComparison.Ordinal) && rawReason.Contains(" of ATR ", StringComparison.Ordinal))
                return "Spread exceeds ATR ratio";
            if (rawReason.StartsWith("Ribbon gap ", StringComparison.Ordinal))
                return "Ribbon gap below min ATR threshold";
            if (rawReason.StartsWith("M15 trend ", StringComparison.Ordinal))
                return "M15 trend misaligned";
            if (rawReason.StartsWith("H1 strict trend ", StringComparison.Ordinal))
                return "H1 strict trend misaligned";
            if (rawReason.StartsWith("Overextended ", StringComparison.Ordinal))
                return "Overextended from PAC Close";
            if (rawReason.StartsWith("Structural SL ", StringComparison.Ordinal) && rawReason.Contains("below min ATR", StringComparison.Ordinal))
                return "Structural SL below min ATR threshold";
            if (rawReason.StartsWith("Structural SL ", StringComparison.Ordinal) && rawReason.Contains("exceeds max ATR", StringComparison.Ordinal))
                return "Structural SL exceeds max ATR threshold";
            if (rawReason.StartsWith("Nearest swing target ", StringComparison.Ordinal))
                return "Nearest swing target below min R:R";
            if (rawReason.StartsWith("Nearest M15 swing target ", StringComparison.Ordinal))
                return "Nearest M15 swing target below min R:R";

            return rawReason.Trim();
        }

        private static TimeZoneInfo ResolvePragueTimeZone()
        {
            foreach (string id in new[] { "Europe/Prague", "Central Europe Standard Time" })
            {
                try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }

            return TimeZoneInfo.CreateCustomTimeZone("FTMO-CET", TimeSpan.FromHours(1), "FTMO CET", "FTMO CET");
        }
    }
}
