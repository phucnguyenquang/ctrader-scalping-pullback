using System;
using System.Collections.Generic;

namespace cAlgo.Strategies
{
    /// <summary>Tracks FTMO 2-step daily/overall drawdown limits, risk throttling, and position sizing.</summary>
    public sealed class FtmoRiskManager
    {
        private readonly StrategyConfig _config;
        private readonly TimeZoneInfo _ftmoTimeZone;
        private readonly HashSet<DateTime> _tradingDays = new HashSet<DateTime>();

        private DateTime? _currentFtmoDate;
        private double _dayStartEquity;
        private int _tradesToday;
        private int _consecutiveLossesToday;

        public FtmoRiskManager(StrategyConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _ftmoTimeZone = ResolvePragueTimeZone();
            _dayStartEquity = config.InitialAccountBalance;
        }

        public int TradesToday => _tradesToday;
        public int ConsecutiveLossesToday => _consecutiveLossesToday;
        public double DayStartEquity => _dayStartEquity;
        public int TradingDaysCount => _tradingDays.Count;

        /// <summary>Advances the Prague-time day boundary and resets daily counters when needed.</summary>
        public void UpdateClockAndEquity(DateTime timeUtc, double currentEquity, double? currentBalance = null)
        {
            DateTime pragueDate = GetPragueDate(timeUtc);

            if (_currentFtmoDate == null || pragueDate > _currentFtmoDate.Value)
            {
                _currentFtmoDate = pragueDate;
                _dayStartEquity = currentBalance.HasValue
                    ? Math.Max(currentBalance.Value, currentEquity)
                    : currentEquity;
                _tradesToday = 0;
                _consecutiveLossesToday = 0;
            }
        }

        /// <summary>Records a newly opened trade for daily trade count and FTMO trading-day tracking.</summary>
        public void RecordTradeOpened(DateTime? timeUtc = null)
        {
            _tradesToday++;
            if (timeUtc.HasValue)
                _tradingDays.Add(GetPragueDate(timeUtc.Value));
            else if (_currentFtmoDate.HasValue)
                _tradingDays.Add(_currentFtmoDate.Value);
        }

        /// <summary>Records a closed trade outcome for consecutive-loss tilt protection.</summary>
        public void RecordTradeClosed(double netProfit)
        {
            if (netProfit < 0)
                _consecutiveLossesToday++;
            else if (netProfit > 0)
                _consecutiveLossesToday = 0;
        }

        /// <summary>Checks whether live floating equity has reached the emergency daily or overall flatten limit.</summary>
        public bool ShouldEmergencyFlatten(DateTime timeUtc, double currentEquity, out string reason)
        {
            UpdateClockAndEquity(timeUtc, currentEquity);

            double overallLossPct = OverallLossPercent(currentEquity);
            if (overallLossPct >= _config.InternalMaxLossLimitPct)
            {
                reason = $"Overall drawdown {overallLossPct:F2}% reached internal max limit {_config.InternalMaxLossLimitPct:F2}%";
                return true;
            }

            double dailyLossPct = DailyLossPercent(currentEquity);
            if (dailyLossPct >= _config.DailyEmergencyFlattenPct)
            {
                reason = $"Daily loss {dailyLossPct:F2}% reached emergency flatten {_config.DailyEmergencyFlattenPct:F2}%";
                return true;
            }

            reason = null;
            return false;
        }

        /// <summary>Evaluates whether a new entry is permitted under all FTMO challenge and daily risk gates.</summary>
        public bool CanOpenNewTrade(DateTime timeUtc, double currentBalance, double currentEquity, out string blockReason)
        {
            UpdateClockAndEquity(timeUtc, currentEquity, currentBalance);

            double overallLossPct = OverallLossPercent(currentEquity);
            if (overallLossPct >= _config.InternalMaxLossLimitPct)
            {
                blockReason = $"FTMO max loss guard active ({overallLossPct:F2}% >= {_config.InternalMaxLossLimitPct:F2}%)";
                return false;
            }

            double dailyLossPct = DailyLossPercent(currentEquity);
            if (dailyLossPct >= _config.InternalDailyLossLimitPct)
            {
                blockReason = $"FTMO daily loss guard active ({dailyLossPct:F2}% >= {_config.InternalDailyLossLimitPct:F2}%)";
                return false;
            }

            double totalReturnPct = (currentBalance - _config.InitialAccountBalance) / _config.InitialAccountBalance * 100.0;
            if (_config.StopOnChallengeTargetReached && totalReturnPct >= _config.ChallengeTargetPercent)
            {
                blockReason = $"Challenge target reached ({totalReturnPct:F2}% >= {_config.ChallengeTargetPercent:F2}%)";
                return false;
            }

            double dailyProfitPct = (currentBalance - _dayStartEquity) / _config.InitialAccountBalance * 100.0;
            if (_config.DailyProfitLockPct > 0 && dailyProfitPct >= _config.DailyProfitLockPct)
            {
                blockReason = $"Daily profit lock reached ({dailyProfitPct:F2}% >= {_config.DailyProfitLockPct:F2}%)";
                return false;
            }

            if (_config.MaxTradesPerDay > 0 && _tradesToday >= _config.MaxTradesPerDay)
            {
                blockReason = $"Max trades per day reached ({_tradesToday}/{_config.MaxTradesPerDay})";
                return false;
            }

            if (_config.MaxConsecutiveLossesPerDay > 0 && _consecutiveLossesToday >= _config.MaxConsecutiveLossesPerDay)
            {
                blockReason = $"Daily consecutive loss limit reached ({_consecutiveLossesToday}/{_config.MaxConsecutiveLossesPerDay})";
                return false;
            }

            blockReason = null;
            return true;
        }

        /// <summary>Returns the active risk percent per trade, applying drawdown throttling when needed.</summary>
        public double GetEffectiveRiskPercent(double currentEquity)
        {
            double overallLossPct = OverallLossPercent(currentEquity);
            if (overallLossPct >= _config.DrawdownThrottlePct)
                return _config.BaseRiskPercent * _config.DrawdownRiskMultiplier;

            return _config.BaseRiskPercent;
        }

        /// <summary>Computes normalized position volume in units from risk percent and SL price distance.</summary>
        public double CalculateVolumeInUnits(
            double currentBalance,
            double currentEquity,
            double slDistancePrice,
            double tickSize,
            double tickValuePerUnit,
            double volumeStep,
            double minVolume,
            double maxVolume)
        {
            if (slDistancePrice <= 0 || tickSize <= 0 || tickValuePerUnit <= 0 || volumeStep <= 0)
                return 0;

            double effectiveBase = Math.Min(_config.InitialAccountBalance, Math.Min(currentBalance, currentEquity));
            if (effectiveBase <= 0)
                return 0;

            double riskPct = GetEffectiveRiskPercent(currentEquity);
            double riskAmount = effectiveBase * (riskPct / 100.0);
            double lossPerUnit = (slDistancePrice / tickSize) * tickValuePerUnit;
            if (lossPerUnit <= 0)
                return 0;

            double rawUnits = riskAmount / lossPerUnit;
            double stepped = Math.Floor(rawUnits / volumeStep) * volumeStep;
            if (stepped < minVolume)
                return 0;

            return Math.Min(stepped, maxVolume);
        }

        /// <summary>Computes a step-aligned partial close volume, returning 0 if the split leaves or closes below minVolume.</summary>
        public double CalculatePartialCloseVolume(double openVolume, double fraction, double volumeStep, double minVolume)
        {
            if (openVolume <= 0 || fraction <= 0 || fraction >= 1 || volumeStep <= 0)
                return 0;

            double closeUnits = Math.Floor((openVolume * fraction) / volumeStep) * volumeStep;
            double remainingUnits = openVolume - closeUnits;
            if (closeUnits < minVolume || remainingUnits < minVolume)
                return 0;

            return closeUnits;
        }

        private DateTime GetPragueDate(DateTime timeUtc)
        {
            DateTime utc = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc);
            return TimeZoneInfo.ConvertTimeFromUtc(utc, _ftmoTimeZone).Date;
        }

        private double OverallLossPercent(double currentEquity)
        {
            double loss = _config.InitialAccountBalance - currentEquity;
            return loss <= 0 ? 0.0 : (loss / _config.InitialAccountBalance) * 100.0;
        }

        private double DailyLossPercent(double currentEquity)
        {
            double loss = _dayStartEquity - currentEquity;
            return loss <= 0 ? 0.0 : (loss / _config.InitialAccountBalance) * 100.0;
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
