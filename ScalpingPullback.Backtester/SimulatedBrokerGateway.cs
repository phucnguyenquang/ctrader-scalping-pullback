using System;
using System.Collections.Generic;
using System.Globalization;
using cAlgo.Robots;

namespace cAlgo.Backtesting
{
    /// <summary>Simulates FTMO broker execution, commission, margin, SL/TP triggers, and trade ledger accounting.</summary>
    public sealed class SimulatedBrokerGateway : IBotExecutionGateway
    {
        private sealed class SimulatedPosition
        {
            public long PositionId { get; init; }
            public int Direction { get; init; }
            public double EntryPrice { get; init; }
            public double InitialStopLoss { get; init; }
            public double CurrentStopLoss { get; set; }
            public double? TakeProfit { get; set; }
            public double InitialVolume { get; init; }
            public double RemainingVolume { get; set; }
            public double EntryCommission { get; init; }
            public double ProportionalEntryCommissionConsumed { get; set; }
            public double AccruedExitCommission { get; set; }
            public double RealizedPartialGross { get; set; }
            public double RealizedPartialNet { get; set; }
            public double TakeProfit1 { get; set; }
            public double TakeProfit2 { get; set; }
            public bool Tp1Hit { get; set; }
            public bool EarlyBeHit { get; set; }
            public bool TrailMoved { get; set; }
            public double EntryAtr { get; set; }
            public double EntryPacExtensionAtr { get; set; }
            public DateTime EntryTimeUtc { get; init; }
            public double MaxFavorableR { get; set; }
            public double MaxAdverseR { get; set; }
        }

        private readonly SimulationCostModel _costs;
        private readonly double _initialBalance;
        private readonly TimeZoneInfo _pragueTz;
        private readonly List<TradeLedgerEntry> _trades = new List<TradeLedgerEntry>();
        private readonly List<string> _logs = new List<string>();

        private long _nextPositionId = 1;
        private double _balance;
        private DateTime _currentTimeUtc;
        private double _currentBid;
        private double _currentAsk;
        private SimulatedPosition _position;

        // Pending diagnostics from current signal evaluation for ledger enrichment
        private double _pendingEntryAtr;
        private double _pendingEntryPacExtAtr;

        public SimulatedBrokerGateway(double initialBalance, SimulationCostModel costs = null)
        {
            if (initialBalance <= 0)
                throw new ArgumentOutOfRangeException(nameof(initialBalance));

            _initialBalance = initialBalance;
            _balance = initialBalance;
            _costs = costs ?? SimulationCostModel.FtmoDefault;
            _pragueTz = ResolvePragueTimeZone();
        }

        public double Balance => _balance;
        public double Equity => ComputeEquity();
        public double FreeMargin => ComputeFreeMargin();
        public bool HasOpenPosition => _position != null;
        public IReadOnlyList<TradeLedgerEntry> Trades => _trades;
        public IReadOnlyList<string> Logs => _logs;

        /// <summary>Wires immediate closure callbacks so coordinator state stays synchronized on broker or bot exits.</summary>
        public Action<long, double, bool, DateTime, string> OnPositionClosedCallback { get; set; }

        /// <summary>Records indicator context right before ExecuteEntryDecision opens a position.</summary>
        public void SetPendingEntryContext(double atr, double pacExtensionAtr)
        {
            _pendingEntryAtr = atr;
            _pendingEntryPacExtAtr = pacExtensionAtr;
        }

        /// <summary>Updates simulated market quote and tracks MFE/MAE for any open position.</summary>
        public void UpdateQuote(DateTime utcNow, double bid, double ask)
        {
            _currentTimeUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
            _currentBid = bid;
            _currentAsk = ask;

            if (_position != null)
            {
                double mark = _position.Direction == 1 ? bid : ask;
                double risk = Math.Abs(_position.EntryPrice - _position.InitialStopLoss);
                if (risk > 0)
                {
                    double excursionR = (_position.Direction == 1
                        ? (mark - _position.EntryPrice)
                        : (_position.EntryPrice - mark)) / risk;
                    if (excursionR > _position.MaxFavorableR)
                        _position.MaxFavorableR = excursionR;
                    if (-excursionR > _position.MaxAdverseR)
                        _position.MaxAdverseR = -excursionR;
                }
            }
        }

        /// <summary>Checks whether current market quote triggers broker StopLoss or TakeProfit2 and settles it.</summary>
        public bool CheckBrokerStopOrTakeProfit(bool isSyntheticIntrabarWick = false)
        {
            if (_position == null)
                return false;

            SimulatedPosition pos = _position;
            double exitQuote = pos.Direction == 1 ? _currentBid : _currentAsk;

            bool slHit = pos.Direction == 1
                ? exitQuote <= pos.CurrentStopLoss
                : exitQuote >= pos.CurrentStopLoss;
            bool tpHit = pos.TakeProfit.HasValue &&
                         (pos.Direction == 1
                             ? exitQuote >= pos.TakeProfit.Value
                             : exitQuote <= pos.TakeProfit.Value);

            if (!slHit && !tpHit)
                return false;

            // Conservative precedence: StopLoss beats TakeProfit if both trigger simultaneously
            bool isStop = slHit;
            double fillPrice = (isSyntheticIntrabarWick || _costs.StopFillMode == StopFillMode.FillAtExactStop)
                ? (isStop ? pos.CurrentStopLoss : pos.TakeProfit!.Value)
                : exitQuote;

            if (isStop && _costs.AdverseSlippagePrice > 0)
                fillPrice -= pos.Direction * _costs.AdverseSlippagePrice;

            string reason = isStop ? "StopLoss" : "TakeProfit";
            SettleAndRemovePosition(pos, fillPrice, isStop ? ClassifyStopExit(pos) : "TP2", reason);
            return true;
        }

        /// <summary>Captures live simulated account state snapshot.</summary>
        public MarketAccountState CaptureAccountState(bool isMarketOpen = true)
        {
            double equity = ComputeEquity();
            double usedMargin = ComputeUsedMargin();
            return new MarketAccountState
            {
                Balance = _balance,
                Equity = equity,
                FreeMargin = equity - usedMargin,
                Bid = _currentBid,
                Ask = _currentAsk,
                IsMarketOpen = isMarketOpen
            };
        }

        /// <summary>Marks an open position to market at run end for accurate final summary reporting.</summary>
        public double MarkToMarketAtEnd()
        {
            if (_position == null)
                return _balance;

            return ComputeEquity();
        }

        public ExecutionOrderResult OpenMarketPosition(
            int direction,
            double volumeInUnits,
            double stopLossPrice,
            double? takeProfitPrice,
            string label,
            string comment)
        {
            _ = label;
            if (_position != null)
            {
                return new ExecutionOrderResult
                {
                    IsSuccessful = false,
                    Error = "Position already active in single-position simulator"
                };
            }

            if (volumeInUnits <= 0 || _currentBid <= 0 || _currentAsk <= 0)
            {
                return new ExecutionOrderResult
                {
                    IsSuccessful = false,
                    Error = "Invalid volume or quote"
                };
            }

            double fillPrice = (direction == 1 ? _currentAsk : _currentBid) + direction * _costs.AdverseSlippagePrice;
            double entryComm = ComputeCommission(volumeInUnits, fillPrice);
            _balance -= entryComm;

            PositionCommentMetadata.TryParse(comment, out PositionCommentMetadata meta);

            long posId = _nextPositionId++;
            _position = new SimulatedPosition
            {
                PositionId = posId,
                Direction = direction,
                EntryPrice = fillPrice,
                InitialStopLoss = stopLossPrice,
                CurrentStopLoss = stopLossPrice,
                TakeProfit = takeProfitPrice,
                InitialVolume = volumeInUnits,
                RemainingVolume = volumeInUnits,
                EntryCommission = entryComm,
                TakeProfit1 = meta?.TakeProfit1 ?? double.NaN,
                TakeProfit2 = meta?.TakeProfit2 ?? (takeProfitPrice ?? double.NaN),
                EntryAtr = _pendingEntryAtr,
                EntryPacExtensionAtr = _pendingEntryPacExtAtr,
                EntryTimeUtc = _currentTimeUtc
            };

            return new ExecutionOrderResult
            {
                IsSuccessful = true,
                PositionId = posId,
                EntryPrice = fillPrice,
                VolumeInUnits = volumeInUnits,
                StopLoss = stopLossPrice,
                TakeProfit = takeProfitPrice
            };
        }

        public ExecutionActionResult ClosePositionPartial(long positionId, double volumeInUnits, string reason)
        {
            _ = reason;
            if (_position == null || _position.PositionId != positionId)
            {
                return new ExecutionActionResult
                {
                    IsSuccessful = false,
                    PositionAlreadyClosed = true,
                    Error = $"Position {positionId} not found"
                };
            }

            double closeVol = Math.Min(volumeInUnits, _position.RemainingVolume);
            double exitFill = (_position.Direction == 1 ? _currentBid : _currentAsk) -
                              _position.Direction * _costs.AdverseSlippagePrice;
            double gross = (exitFill - _position.EntryPrice) * _position.Direction * closeVol;
            double exitComm = ComputeCommission(closeVol, exitFill);
            double propEntryComm = _position.EntryCommission * (closeVol / _position.InitialVolume);
            double net = gross - propEntryComm - exitComm;

            _balance += gross - exitComm;
            _position.RemainingVolume -= closeVol;
            _position.ProportionalEntryCommissionConsumed += propEntryComm;
            _position.AccruedExitCommission += exitComm;
            _position.RealizedPartialGross += gross;
            _position.RealizedPartialNet += net;
            _position.Tp1Hit = true;

            return new ExecutionActionResult
            {
                IsSuccessful = true,
                RealizedNetProfit = net
            };
        }

        public ExecutionActionResult ClosePositionFull(long positionId, string reason)
        {
            if (_position == null || _position.PositionId != positionId)
            {
                return new ExecutionActionResult
                {
                    IsSuccessful = false,
                    PositionAlreadyClosed = true,
                    Error = $"Position {positionId} not found"
                };
            }

            SimulatedPosition pos = _position;
            double exitFill = (pos.Direction == 1 ? _currentBid : _currentAsk) -
                              pos.Direction * _costs.AdverseSlippagePrice;
            string exitCat = ClassifyBotCloseReason(reason, pos);
            SettleAndRemovePosition(pos, exitFill, exitCat, reason);

            return new ExecutionActionResult
            {
                IsSuccessful = true
            };
        }

        public ExecutionActionResult ModifyPositionStopLoss(
            long positionId,
            double newStopLossPrice,
            double? takeProfitPrice,
            string reason)
        {
            if (_position == null || _position.PositionId != positionId)
            {
                return new ExecutionActionResult
                {
                    IsSuccessful = false,
                    PositionAlreadyClosed = true,
                    Error = $"Position {positionId} not found"
                };
            }

            _position.CurrentStopLoss = newStopLossPrice;
            if (takeProfitPrice.HasValue)
                _position.TakeProfit = takeProfitPrice;

            if (!string.IsNullOrEmpty(reason))
            {
                if (reason.Contains("Breakeven trigger", StringComparison.OrdinalIgnoreCase))
                    _position.EarlyBeHit = true;
                if (reason.Contains("Trail", StringComparison.OrdinalIgnoreCase))
                    _position.TrailMoved = true;
            }

            return new ExecutionActionResult { IsSuccessful = true };
        }

        public bool HasSufficientMargin(int direction, double volumeInUnits)
        {
            if (volumeInUnits <= 0 || _costs.Leverage <= 0)
                return false;

            double refPrice = direction == 1 ? _currentAsk : _currentBid;
            if (refPrice <= 0)
                return false;

            double free = ComputeFreeMargin();
            if (free <= 0)
                return false;

            double requiredMargin = (volumeInUnits * refPrice) / _costs.Leverage;
            return requiredMargin <= free * 0.90;
        }

        public void Log(string message)
        {
            _logs.Add(message);
        }

        private void SettleAndRemovePosition(
            SimulatedPosition pos,
            double exitFillPrice,
            string exitCategory,
            string closeReason)
        {
            double remVol = pos.RemainingVolume;
            double finalGross = (exitFillPrice - pos.EntryPrice) * pos.Direction * remVol;
            double finalExitComm = ComputeCommission(remVol, exitFillPrice);
            double remEntryComm = Math.Max(0.0, pos.EntryCommission - pos.ProportionalEntryCommissionConsumed);
            double finalLegNet = finalGross - remEntryComm - finalExitComm;

            _balance += finalGross - finalExitComm;

            double totalGross = pos.RealizedPartialGross + finalGross;
            double totalCommission = pos.EntryCommission + pos.AccruedExitCommission + finalExitComm;
            double totalNet = pos.RealizedPartialNet + finalLegNet;

            double slDist = Math.Abs(pos.EntryPrice - pos.InitialStopLoss);
            double slAtr = pos.EntryAtr > 0 ? slDist / pos.EntryAtr : 0.0;
            string pragueDate = TimeZoneInfo
                .ConvertTimeFromUtc(pos.EntryTimeUtc, _pragueTz)
                .Date
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            _trades.Add(new TradeLedgerEntry
            {
                PositionId = pos.PositionId,
                Direction = pos.Direction,
                EntryTimeUtc = pos.EntryTimeUtc,
                ExitTimeUtc = _currentTimeUtc,
                EntryPrice = pos.EntryPrice,
                FinalExitPrice = exitFillPrice,
                InitialStopLoss = pos.InitialStopLoss,
                SlDistancePrice = slDist,
                SlDistanceAtr = slAtr,
                EntryAtr = pos.EntryAtr,
                EntryPacExtensionAtr = pos.EntryPacExtensionAtr,
                TakeProfit1 = pos.TakeProfit1,
                TakeProfit2 = pos.TakeProfit2,
                InitialVolumeUnits = pos.InitialVolume,
                Tp1Hit = pos.Tp1Hit,
                EarlyBeHit = pos.EarlyBeHit,
                MfeR = pos.MaxFavorableR,
                MaeR = pos.MaxAdverseR,
                GrossProfit = totalGross,
                TotalCommission = totalCommission,
                RealizedNetProfit = totalNet,
                ExitCategory = exitCategory,
                CloseReason = closeReason,
                EntryHourUtc = pos.EntryTimeUtc.Hour,
                PragueEntryDate = pragueDate
            });

            _position = null;
            OnPositionClosedCallback?.Invoke(pos.PositionId, totalNet, true, _currentTimeUtc, closeReason);
        }

        private double ComputeCommission(double volumeInUnits, double price)
        {
            if (volumeInUnits <= 0 || price <= 0 || _costs.CommissionUsdPerMillionPerSide <= 0)
                return 0.0;

            return (volumeInUnits * price / 1_000_000.0) * _costs.CommissionUsdPerMillionPerSide;
        }

        private double ComputeEquity()
        {
            if (_position == null)
                return _balance;

            double exitMark = _position.Direction == 1 ? _currentBid : _currentAsk;
            double unrealizedGross = (exitMark - _position.EntryPrice) * _position.Direction * _position.RemainingVolume;
            return _balance + unrealizedGross;
        }

        private double ComputeUsedMargin()
        {
            if (_position == null || _costs.Leverage <= 0)
                return 0.0;

            return (_position.RemainingVolume * _position.EntryPrice) / _costs.Leverage;
        }

        private double ComputeFreeMargin() => ComputeEquity() - ComputeUsedMargin();

        private static string ClassifyStopExit(SimulatedPosition pos)
        {
            if (pos.Tp1Hit)
                return pos.TrailMoved ? "TP1+Trail" : "TP1+BE";

            return pos.EarlyBeHit ? "EarlyBE" : "FullSL";
        }

        private static string ClassifyBotCloseReason(string reason, SimulatedPosition pos)
        {
            if (string.IsNullOrWhiteSpace(reason))
                return "BotClose";
            if (reason.Contains("TP2", StringComparison.OrdinalIgnoreCase))
                return "TP2";
            if (reason.Contains("flatten", StringComparison.OrdinalIgnoreCase))
            {
                if (reason.Contains("Weekend", StringComparison.OrdinalIgnoreCase))
                    return "WeekendFlatten";
                if (reason.Contains("Pre-US-news", StringComparison.OrdinalIgnoreCase))
                    return "NewsFlatten";
            }
            if (reason.Contains("Daily loss", StringComparison.OrdinalIgnoreCase) ||
                reason.Contains("Overall drawdown", StringComparison.OrdinalIgnoreCase))
                return "EmergencyFlatten";
            if (reason.Contains("trend flipped", StringComparison.OrdinalIgnoreCase))
                return pos.Tp1Hit ? "TP1+Flip" : "OppositeTrend";
            return reason;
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
