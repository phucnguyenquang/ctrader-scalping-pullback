using System;
using System.Collections.Generic;
using System.Globalization;
using cAlgo.Strategies;

namespace cAlgo.Robots
{
    /// <summary>Coordinates MTF closed-bar feeding, FTMO risk guards, order execution, and trade management.</summary>
    public sealed class FtmoBotCoordinator
    {
        private static readonly TimeSpan RetryBackoff = TimeSpan.FromSeconds(2);

        private sealed class TrackedPosition
        {
            public long PositionId { get; init; }
            public OpenPositionState State { get; set; }
            public double RemainingVolumeUnits { get; set; }
            public double RealizedPartialNetProfit { get; set; }
            public bool PendingFullClose { get; set; }
            public bool HasBrokerTakeProfit2 { get; init; }
            public DateTime? Tp2ReachedSinceUtc { get; set; }
        }

        private readonly StrategyConfig _config;
        private readonly IBotExecutionGateway _gateway;
        private readonly string _label;
        private readonly bool _allowTrading;
        private readonly bool _logRejections;
        private readonly TimeSpan _brokerTp2GracePeriod;
        private readonly HashSet<long> _closedPositionIds = new HashSet<long>();
        private readonly Dictionary<string, DateTime> _failedRetriesUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        private DateTime? _lastFedH1OpenUtc;
        private DateTime? _lastFedM15OpenUtc;
        private DateTime? _lastFedM5OpenUtc;
        private TrackedPosition _active;

        public FtmoBotCoordinator(
            StrategyConfig config,
            IBotExecutionGateway gateway,
            string label = "SP_FTMO_M5",
            bool allowTrading = true,
            bool logRejections = false,
            TimeSpan? brokerTp2GracePeriod = null)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _config.Validate();
            _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
            _label = string.IsNullOrWhiteSpace(label) ? "SP_FTMO_M5" : label;
            _allowTrading = allowTrading;
            _logRejections = logRejections;
            _brokerTp2GracePeriod = brokerTp2GracePeriod.HasValue && brokerTp2GracePeriod.Value > TimeSpan.Zero
                ? brokerTp2GracePeriod.Value
                : TimeSpan.Zero;

            M5Tracker = new IndicatorTracker(_config);
            M15Tracker = new IndicatorTracker(_config);
            H1Tracker = new IndicatorTracker(_config);
            RiskManager = new FtmoRiskManager(_config);
            Strategy = new PullbackFtmoStrategy(_config);
            Audit = new FtmoRunAudit(_config);
        }

        public StrategyConfig Config => _config;
        public IndicatorTracker M5Tracker { get; }
        public IndicatorTracker M15Tracker { get; }
        public IndicatorTracker H1Tracker { get; }
        public FtmoRiskManager RiskManager { get; }
        public PullbackFtmoStrategy Strategy { get; }
        public FtmoRunAudit Audit { get; }

        public OpenPositionState ActivePosition => _active?.State;
        public long? ActivePositionId => _active?.PositionId;
        public int LastClosedBarIndex { get; private set; } = -1;

        /// <summary>Seeds historical closed bars across H1, M15, and M5 without placing orders.</summary>
        public void SeedHistory(
            IEnumerable<BarData> m5Bars,
            IEnumerable<BarData> m15Bars,
            IEnumerable<BarData> h1Bars)
        {
            if (h1Bars != null)
            {
                foreach (BarData bar in h1Bars)
                    FeedClosedH1Bar(bar);
            }

            if (m15Bars != null)
            {
                foreach (BarData bar in m15Bars)
                    FeedClosedM15Bar(bar);
            }

            if (m5Bars != null)
            {
                foreach (BarData bar in m5Bars)
                    FeedClosedM5HistoryBar(bar);
            }
        }

        /// <summary>Feeds a closed H1 bar once, deduplicated by open timestamp.</summary>
        public bool FeedClosedH1Bar(BarData bar)
        {
            DateTime utcOpen = DateTime.SpecifyKind(bar.TimeUtc, DateTimeKind.Utc);
            if (_lastFedH1OpenUtc.HasValue && utcOpen <= _lastFedH1OpenUtc.Value)
                return false;

            _lastFedH1OpenUtc = utcOpen;
            H1Tracker.Update(bar);
            return true;
        }

        /// <summary>Feeds a closed M15 bar once, deduplicated by open timestamp.</summary>
        public bool FeedClosedM15Bar(BarData bar)
        {
            DateTime utcOpen = DateTime.SpecifyKind(bar.TimeUtc, DateTimeKind.Utc);
            if (_lastFedM15OpenUtc.HasValue && utcOpen <= _lastFedM15OpenUtc.Value)
                return false;

            _lastFedM15OpenUtc = utcOpen;
            M15Tracker.Update(bar);
            return true;
        }

        /// <summary>Processes a newly closed M5 bar: updates indicators, manages open positions, and evaluates entries.</summary>
        public void ProcessClosedM5Bar(
            BarData bar,
            DateTime nowUtc,
            MarketAccountState state,
            BrokerSymbolSpec symbolSpec)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            if (symbolSpec == null)
                throw new ArgumentNullException(nameof(symbolSpec));

            DateTime utcOpen = DateTime.SpecifyKind(bar.TimeUtc, DateTimeKind.Utc);
            if (_lastFedM5OpenUtc.HasValue && utcOpen <= _lastFedM5OpenUtc.Value)
                return;

            _lastFedM5OpenUtc = utcOpen;
            IndicatorState m5 = M5Tracker.Update(bar);

            DateTime utcNow = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            RiskManager.UpdateClockAndEquity(utcNow, state.Equity, state.Balance);
            Audit.ObserveEquity(utcNow, state.Equity, RiskManager.DayStartEquity);

            ManageOrFlattenIfNeeded(utcNow, state, symbolSpec);

            if (m5.ArrowDirection != 0)
                Audit.RecordArrowSeen();

            bool hasSignal = Strategy.HasRawSignalCandidate(m5);
            int signalDir = Strategy.GetRawSignalDirection(m5);
            if (hasSignal)
                Audit.RecordSignalSeen();

            if (!_allowTrading)
            {
                if (hasSignal)
                    Audit.RecordRejection("Trading disabled");
                return;
            }

            if (!state.IsMarketOpen)
            {
                if (hasSignal)
                    Audit.RecordRejection("Market closed");
                return;
            }

            Audit.RecordEvaluation();
            EntryDecision decision = Strategy.EvaluateClosedBar(
                m5,
                M15Tracker.Current,
                H1Tracker.Current,
                RiskManager,
                utcNow,
                state.Balance,
                state.Equity,
                state.Bid,
                state.Ask,
                _active != null,
                LastClosedBarIndex);

            if (!decision.ShouldEnter)
            {
                Audit.RecordRejection(decision.Reason);
                if (_logRejections && hasSignal)
                    _gateway.Log($"REJECT {utcOpen:yyyy-MM-dd HH:mm} dir={signalDir}: {decision.Reason}");
                return;
            }

            ExecuteEntryDecision(decision, m5, utcNow, state, symbolSpec);
        }

        /// <summary>Runs live emergency drawdown, TP1/TP2, trailing stop, and pre-news flatten checks.</summary>
        public void ProcessTickOrTimer(
            DateTime nowUtc,
            MarketAccountState state,
            BrokerSymbolSpec symbolSpec)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            if (symbolSpec == null)
                throw new ArgumentNullException(nameof(symbolSpec));

            DateTime utcNow = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            RiskManager.UpdateClockAndEquity(utcNow, state.Equity, state.Balance);
            Audit.ObserveEquity(utcNow, state.Equity, RiskManager.DayStartEquity);

            ManageOrFlattenIfNeeded(utcNow, state, symbolSpec);
        }

        /// <summary>Handles position closure idempotently and records whole-trade P&L in risk and audit trackers.</summary>
        public void NotifyPositionClosed(
            long positionId,
            double totalOrFinalNetProfit,
            bool includesPriorPartials,
            DateTime closeTimeUtc,
            string closeReason)
        {
            if (!_closedPositionIds.Add(positionId))
                return;

            DateTime utcClose = DateTime.SpecifyKind(closeTimeUtc, DateTimeKind.Utc);
            double partialNet = _active != null && _active.PositionId == positionId
                ? _active.RealizedPartialNetProfit
                : 0.0;
            double totalNet = includesPriorPartials
                ? totalOrFinalNetProfit
                : partialNet + totalOrFinalNetProfit;

            RiskManager.RecordTradeClosed(totalNet);
            Audit.RecordTradeClosed(utcClose, totalNet);
            LastClosedBarIndex = M5Tracker.Current?.BarIndex ?? LastClosedBarIndex;

            if (_active != null && _active.PositionId == positionId)
                _active = null;

            _gateway.Log($"CLOSED pos={positionId} net={totalNet:F2} reason={closeReason}");
        }

        /// <summary>Restores an open broker position on cBot start using comment metadata or broker stop/TP fallback.</summary>
        public void ReconcileExistingPosition(
            long positionId,
            int direction,
            double entryPrice,
            double? currentStopLoss,
            double? currentTakeProfit,
            double currentVolumeUnits,
            string comment,
            double fallbackAtr)
        {
            if (direction != 1 && direction != -1)
            {
                _gateway.Log($"RECONCILE SKIPPED pos={positionId}: invalid direction {direction}");
                return;
            }

            double initialSl;
            double currentSl;
            double tp1;
            double tp2;
            bool tp1Hit;

            if (PositionCommentMetadata.TryParse(comment, out PositionCommentMetadata meta))
            {
                initialSl = meta.InitialStopLoss;
                currentSl = currentStopLoss ?? meta.InitialStopLoss;
                tp1 = _config.EnableTp1Partial ? meta.TakeProfit1 : double.NaN;
                tp2 = _config.EnableHardTp2 ? meta.TakeProfit2 : double.NaN;
                tp1Hit = _config.EnableTp1Partial && currentVolumeUnits < meta.InitialVolumeUnits - 1e-6;
            }
            else
            {
                double safeAtr = double.IsFinite(fallbackAtr) && fallbackAtr > 0 ? fallbackAtr : 1.0;
                double slDist = currentStopLoss.HasValue
                    ? Math.Abs(entryPrice - currentStopLoss.Value)
                    : safeAtr * _config.MinSlAtr;
                if (slDist <= 0)
                    slDist = safeAtr;

                initialSl = currentStopLoss ?? (entryPrice - direction * slDist);
                currentSl = initialSl;
                tp1 = _config.EnableTp1Partial
                    ? entryPrice + direction * slDist * _config.Tp1R
                    : double.NaN;
                tp2 = currentTakeProfit ?? (_config.EnableHardTp2
                    ? entryPrice + direction * slDist * _config.Tp2R
                    : double.NaN);
                tp1Hit = _config.EnableTp1Partial &&
                         currentStopLoss.HasValue &&
                         (direction == 1 ? currentStopLoss.Value >= entryPrice : currentStopLoss.Value <= entryPrice);
            }

            _active = new TrackedPosition
            {
                PositionId = positionId,
                RemainingVolumeUnits = currentVolumeUnits,
                HasBrokerTakeProfit2 = currentTakeProfit.HasValue,
                State = new OpenPositionState
                {
                    Direction = direction,
                    EntryPrice = entryPrice,
                    InitialStopLoss = initialSl,
                    CurrentStopLoss = currentSl,
                    TakeProfit1 = tp1,
                    TakeProfit2 = tp2,
                    Tp1Hit = tp1Hit,
                    EntryBarIndex = M5Tracker.Current?.BarIndex ?? -1
                }
            };

            _gateway.Log($"RECONCILED pos={positionId} dir={direction} vol={currentVolumeUnits} sl={currentSl:F2} tp1={tp1:F2} tp2={tp2:F2} tp1Hit={tp1Hit}");
        }

        private void FeedClosedM5HistoryBar(BarData bar)
        {
            DateTime utcOpen = DateTime.SpecifyKind(bar.TimeUtc, DateTimeKind.Utc);
            if (_lastFedM5OpenUtc.HasValue && utcOpen <= _lastFedM5OpenUtc.Value)
                return;

            _lastFedM5OpenUtc = utcOpen;
            M5Tracker.Update(bar);
        }

        private void ExecuteEntryDecision(
            EntryDecision decision,
            IndicatorState m5,
            DateTime utcNow,
            MarketAccountState state,
            BrokerSymbolSpec symbolSpec)
        {
            int dir = decision.Direction;
            double normalizedSl = BarFeedHelper.NormalizeStopLoss(dir, decision.StopLoss, symbolSpec.TickSize);
            double exitQuote = dir == 1 ? state.Bid : state.Ask;

            if (!BarFeedHelper.IsBrokerStopValid(dir, normalizedSl, exitQuote, symbolSpec.MinStopDistancePrice, symbolSpec.TickSize))
            {
                Audit.RecordRejection("Invalid broker SL distance");
                if (_logRejections)
                    _gateway.Log($"REJECT {m5.TimeUtc:yyyy-MM-dd HH:mm}: Invalid broker SL distance");
                return;
            }

            double slDistance = Math.Abs(decision.EntryPrice - normalizedSl);
            if (slDistance <= 0)
            {
                Audit.RecordRejection("Invalid SL distance");
                return;
            }

            double volume = RiskManager.CalculateVolumeInUnits(
                state.Balance,
                state.Equity,
                slDistance,
                symbolSpec.TickSize,
                symbolSpec.TickValuePerUnit,
                symbolSpec.VolumeStep,
                symbolSpec.MinVolume,
                symbolSpec.MaxVolume);

            if (volume <= 0)
            {
                Audit.RecordRejection("Position volume below minimum");
                if (_logRejections)
                    _gateway.Log($"REJECT {m5.TimeUtc:yyyy-MM-dd HH:mm}: Position volume below minimum");
                return;
            }

            if (!_gateway.HasSufficientMargin(dir, volume))
            {
                Audit.RecordRejection("Margin insufficient");
                if (_logRejections)
                    _gateway.Log($"REJECT {m5.TimeUtc:yyyy-MM-dd HH:mm}: Margin insufficient");
                return;
            }

            double plannedTp1 = double.NaN;
            double plannedTp2 = double.NaN;
            if (_config.TargetSlMode == TargetSlMode.SwingHighLow)
            {
                if (_config.EnableTp1Partial && double.IsFinite(decision.TakeProfit1))
                    plannedTp1 = BarFeedHelper.NormalizeTakeProfit(dir, decision.TakeProfit1, symbolSpec.TickSize);

                if (_config.EnableHardTp2 && double.IsFinite(decision.TakeProfit2))
                {
                    plannedTp2 = BarFeedHelper.NormalizeTakeProfit(dir, decision.TakeProfit2, symbolSpec.TickSize);
                    double minTpDist = Math.Max(symbolSpec.MinStopDistancePrice, symbolSpec.TickSize > 0 ? symbolSpec.TickSize : 0.0);
                    if ((plannedTp2 - exitQuote) * dir < minTpDist - 1e-9)
                    {
                        Audit.RecordRejection("Invalid broker TP distance");
                        if (_logRejections)
                            _gateway.Log($"REJECT {m5.TimeUtc:yyyy-MM-dd HH:mm}: Invalid broker TP distance");
                        return;
                    }
                }
            }
            else
            {
                if (_config.EnableTp1Partial)
                {
                    plannedTp1 = BarFeedHelper.NormalizeTakeProfit(
                        dir,
                        decision.EntryPrice + dir * slDistance * _config.Tp1R,
                        symbolSpec.TickSize);
                }

                if (_config.EnableHardTp2)
                {
                    plannedTp2 = BarFeedHelper.NormalizeTakeProfit(
                        dir,
                        decision.EntryPrice + dir * slDistance * _config.Tp2R,
                        symbolSpec.TickSize);
                }
            }

            double? brokerTp2 = _config.EnableHardTp2 && double.IsFinite(plannedTp2)
                ? plannedTp2
                : (double?)null;

            var metadata = new PositionCommentMetadata
            {
                InitialStopLoss = normalizedSl,
                TakeProfit1 = plannedTp1,
                TakeProfit2 = plannedTp2,
                InitialVolumeUnits = volume
            };

            ExecutionOrderResult order = _gateway.OpenMarketPosition(
                dir,
                volume,
                normalizedSl,
                brokerTp2,
                _label,
                metadata.Encode());

            if (order == null || !order.IsSuccessful)
            {
                Audit.RecordRejection("Order execution failed");
                _gateway.Log($"ENTRY FAILED dir={dir} vol={volume}: {order?.Error ?? "Unknown error"}");
                return;
            }

            double filledEntry = order.EntryPrice > 0 ? order.EntryPrice : decision.EntryPrice;
            double filledVolume = order.VolumeInUnits > 0 ? order.VolumeInUnits : volume;
            double actualSlDist = (filledEntry - normalizedSl) * dir > 0
                ? Math.Abs(filledEntry - normalizedSl)
                : slDistance;

            double actualTp1 = double.NaN;
            double actualTp2 = double.NaN;
            if (_config.TargetSlMode == TargetSlMode.SwingHighLow)
            {
                if (_config.EnableTp1Partial)
                {
                    actualTp1 = double.IsFinite(plannedTp1) && (plannedTp1 - filledEntry) * dir > 0
                        ? plannedTp1
                        : BarFeedHelper.NormalizeTakeProfit(dir, filledEntry + dir * actualSlDist * _config.MinTp1R, symbolSpec.TickSize);
                }

                if (_config.EnableHardTp2)
                {
                    bool validAfterFill = double.IsFinite(plannedTp2) &&
                                          (plannedTp2 - filledEntry) * dir > 0 &&
                                          (!double.IsFinite(actualTp1) || (plannedTp2 - actualTp1) * dir > 0);
                    actualTp2 = validAfterFill
                        ? plannedTp2
                        : BarFeedHelper.NormalizeTakeProfit(dir, filledEntry + dir * actualSlDist * _config.Tp2R, symbolSpec.TickSize);
                }
            }
            else
            {
                if (_config.EnableTp1Partial)
                    actualTp1 = filledEntry + dir * actualSlDist * _config.Tp1R;

                if (_config.EnableHardTp2)
                {
                    actualTp2 = BarFeedHelper.NormalizeTakeProfit(
                        dir,
                        filledEntry + dir * actualSlDist * _config.Tp2R,
                        symbolSpec.TickSize);
                }
            }

            double? actualBrokerTp2 = _config.EnableHardTp2 && double.IsFinite(actualTp2)
                ? actualTp2
                : (double?)null;
            double tickTolerance = symbolSpec.TickSize > 0 ? symbolSpec.TickSize : 1e-6;
            bool slNeedsAlign = !order.StopLoss.HasValue || Math.Abs(order.StopLoss.Value - normalizedSl) > tickTolerance;
            bool tpNeedsAlign = actualBrokerTp2.HasValue &&
                                (!order.TakeProfit.HasValue || Math.Abs(order.TakeProfit.Value - actualBrokerTp2.Value) > tickTolerance);
            double currentBrokerSl = order.StopLoss ?? normalizedSl;
            bool hasBrokerTp2 = actualBrokerTp2.HasValue && order.TakeProfit.HasValue;

            if (slNeedsAlign || tpNeedsAlign)
            {
                ExecutionActionResult align = _gateway.ModifyPositionStopLoss(
                    order.PositionId,
                    normalizedSl,
                    actualBrokerTp2,
                    "Align initial SL and TP2 after fill");

                if (align != null && align.IsSuccessful)
                {
                    currentBrokerSl = normalizedSl;
                    hasBrokerTp2 = actualBrokerTp2.HasValue;
                }
                else if (align != null && align.PositionAlreadyClosed)
                {
                    _gateway.Log($"OPEN ALIGN SKIPPED pos={order.PositionId}: position already closed on broker");
                    return;
                }
                else if (!order.StopLoss.HasValue)
                {
                    _gateway.Log($"CRITICAL pos={order.PositionId}: broker SL missing and align failed ({align?.Error}). Closing immediately.");
                    _gateway.ClosePositionFull(order.PositionId, "Missing broker stop loss after fill");
                    return;
                }
            }

            _active = new TrackedPosition
            {
                PositionId = order.PositionId,
                RemainingVolumeUnits = filledVolume,
                HasBrokerTakeProfit2 = hasBrokerTp2,
                State = new OpenPositionState
                {
                    Direction = dir,
                    EntryPrice = filledEntry,
                    InitialStopLoss = normalizedSl,
                    CurrentStopLoss = currentBrokerSl,
                    TakeProfit1 = actualTp1,
                    TakeProfit2 = actualTp2,
                    Tp1Hit = false,
                    EntryBarIndex = m5.BarIndex
                }
            };

            RiskManager.RecordTradeOpened(utcNow);
            Audit.RecordTradeOpened(utcNow);
            string tp1Text = double.IsFinite(actualTp1) ? actualTp1.ToString("F2", CultureInfo.InvariantCulture) : "Off";
            string tp2Text = double.IsFinite(actualTp2) ? actualTp2.ToString("F2", CultureInfo.InvariantCulture) : "Off";
            _gateway.Log($"OPEN pos={order.PositionId} dir={dir} vol={filledVolume} entry={filledEntry:F2} sl={currentBrokerSl:F2} tp1={tp1Text} tp2={tp2Text}");
        }

        private void ManageOrFlattenIfNeeded(
            DateTime utcNow,
            MarketAccountState state,
            BrokerSymbolSpec symbolSpec)
        {
            if (RiskManager.ShouldEmergencyFlatten(utcNow, state.Equity, out string emergencyReason))
            {
                if (_active != null && !_active.PendingFullClose)
                {
                    long posId = _active.PositionId;
                    string key = "emergency-" + posId;
                    if (!CanRetry(key, utcNow))
                        return;

                    ExecutionActionResult res = _gateway.ClosePositionFull(posId, emergencyReason);
                    if (res != null && res.IsSuccessful)
                    {
                        ClearRetry(key);
                        if (_active != null && _active.PositionId == posId)
                            _active.PendingFullClose = true;
                        Audit.RecordEmergencyFlatten();
                        Audit.RecordExitReason("Emergency flatten: " + emergencyReason);
                        _gateway.Log($"EMERGENCY FLATTEN pos={posId}: {emergencyReason}");
                    }
                    else if (!HandleAlreadyClosed(posId, key, res, $"EMERGENCY FLATTEN SKIPPED pos={posId}: already closed on broker ({emergencyReason})"))
                    {
                        MarkFailed(key, utcNow);
                        _gateway.Log($"EMERGENCY FLATTEN FAILED pos={posId}: {res?.Error}");
                    }
                }
                return;
            }

            if (_active == null || M5Tracker.Current == null || !state.IsMarketOpen || _active.PendingFullClose)
                return;

            double exitPrice = _active.State.Direction == 1 ? state.Bid : state.Ask;
            PositionAction action = Strategy.ManageOpenPosition(_active.State, M5Tracker.Current, exitPrice, utcNow);

            if (action.Action == PositionActionType.CloseFull &&
                string.Equals(action.Reason, "TP2 runner target reached", StringComparison.Ordinal) &&
                _active.HasBrokerTakeProfit2 &&
                _brokerTp2GracePeriod > TimeSpan.Zero)
            {
                _active.Tp2ReachedSinceUtc ??= utcNow;
                if ((utcNow - _active.Tp2ReachedSinceUtc.Value) < _brokerTp2GracePeriod)
                    return;
            }
            else
            {
                _active.Tp2ReachedSinceUtc = null;
            }

            switch (action.Action)
            {
                case PositionActionType.Hold:
                    return;

                case PositionActionType.CloseFull:
                    ExecuteFullClose(_active.PositionId, action.Reason, utcNow);
                    return;

                case PositionActionType.TakePartialAndBreakeven:
                    ExecutePartialAndBreakeven(action, exitPrice, symbolSpec, utcNow);
                    return;

                case PositionActionType.UpdateStopLoss:
                    TryTightenStopLoss(_active.PositionId, action.NewStopLoss, exitPrice, symbolSpec, utcNow, action.Reason);
                    return;
            }
        }

        private void ExecuteFullClose(long posId, string reason, DateTime utcNow)
        {
            string key = "close-" + posId;
            if (!CanRetry(key, utcNow))
                return;

            ExecutionActionResult closeRes = _gateway.ClosePositionFull(posId, reason);
            if (closeRes != null && closeRes.IsSuccessful)
            {
                ClearRetry(key);
                if (_active != null && _active.PositionId == posId)
                    _active.PendingFullClose = true;
                Audit.RecordExitReason(reason);
                _gateway.Log($"CLOSE FULL pos={posId}: {reason}");
            }
            else if (!HandleAlreadyClosed(posId, key, closeRes, $"CLOSE SKIPPED pos={posId}: already closed on broker ({reason})"))
            {
                MarkFailed(key, utcNow);
                _gateway.Log($"CLOSE FULL FAILED pos={posId} ({reason}): {closeRes?.Error}");
            }
        }

        private void ExecutePartialAndBreakeven(
            PositionAction action,
            double exitPrice,
            BrokerSymbolSpec symbolSpec,
            DateTime utcNow)
        {
            long posId = _active.PositionId;
            if (!_active.State.Tp1Hit)
            {
                double partialUnits = RiskManager.CalculatePartialCloseVolume(
                    _active.RemainingVolumeUnits,
                    action.CloseFraction,
                    symbolSpec.VolumeStep,
                    symbolSpec.MinVolume);

                if (partialUnits > 0)
                {
                    string partialKey = "partial-" + posId;
                    if (!CanRetry(partialKey, utcNow))
                        return;

                    ExecutionActionResult partialRes = _gateway.ClosePositionPartial(posId, partialUnits, action.Reason);
                    if (HandleAlreadyClosed(posId, partialKey, partialRes, $"PARTIAL SKIPPED pos={posId}: already closed on broker"))
                        return;
                    if (partialRes == null || !partialRes.IsSuccessful)
                    {
                        MarkFailed(partialKey, utcNow);
                        _gateway.Log($"PARTIAL CLOSE FAILED pos={posId}: {partialRes?.Error}");
                        return;
                    }

                    ClearRetry(partialKey);
                    if (_active == null || _active.PositionId != posId)
                        return;

                    _active.RemainingVolumeUnits = Math.Max(0.0, _active.RemainingVolumeUnits - partialUnits);
                    _active.RealizedPartialNetProfit += partialRes.RealizedNetProfit;
                    _active.State = ClonePositionState(_active.State, _active.State.CurrentStopLoss, tp1Hit: true);
                    Audit.RecordTp1Partial();
                    _gateway.Log($"TP1 PARTIAL pos={posId}: closed={partialUnits} remaining={_active.RemainingVolumeUnits} net={partialRes.RealizedNetProfit:F2}");
                }
                else
                {
                    _active.State = ClonePositionState(_active.State, _active.State.CurrentStopLoss, tp1Hit: true);
                    _gateway.Log($"TP1 UNSPLITTABLE pos={posId}: remaining={_active.RemainingVolumeUnits} below split min={symbolSpec.MinVolume}; moving SL to breakeven.");
                }
            }

            if (_active == null || _active.PositionId != posId)
                return;

            int dir = _active.State.Direction;
            double targetSl = action.NewStopLoss;
            string slReason = "Move SL to breakeven at TP1";
            double normalizedBeSl = BarFeedHelper.NormalizeStopLoss(dir, targetSl, symbolSpec.TickSize);
            OpenPositionState previewState = ClonePositionState(_active.State, normalizedBeSl, tp1Hit: true);
            PositionAction trailPreview = Strategy.ManageOpenPosition(previewState, M5Tracker.Current, exitPrice, utcNow);
            if (trailPreview.Action == PositionActionType.UpdateStopLoss)
            {
                double normalizedTrailSl = BarFeedHelper.NormalizeStopLoss(dir, trailPreview.NewStopLoss, symbolSpec.TickSize);
                if (BarFeedHelper.IsMoreProtectiveByTick(dir, normalizedTrailSl, normalizedBeSl, symbolSpec.TickSize) &&
                    BarFeedHelper.IsBrokerStopValid(dir, normalizedTrailSl, exitPrice, symbolSpec.MinStopDistancePrice, symbolSpec.TickSize))
                {
                    targetSl = normalizedTrailSl;
                    slReason = "Move SL to breakeven + trail at TP1";
                }
            }

            TryTightenStopLoss(posId, targetSl, exitPrice, symbolSpec, utcNow, slReason);
        }

        private void TryTightenStopLoss(
            long posId,
            double candidateStopLoss,
            double exitPrice,
            BrokerSymbolSpec symbolSpec,
            DateTime utcNow,
            string reason)
        {
            if (_active == null || _active.PositionId != posId)
                return;

            int dir = _active.State.Direction;
            double normalizedSl = BarFeedHelper.NormalizeStopLoss(dir, candidateStopLoss, symbolSpec.TickSize);
            if (!BarFeedHelper.IsMoreProtectiveByTick(dir, normalizedSl, _active.State.CurrentStopLoss, symbolSpec.TickSize))
                return;

            if (!BarFeedHelper.IsBrokerStopValid(dir, normalizedSl, exitPrice, symbolSpec.MinStopDistancePrice, symbolSpec.TickSize))
                return;

            string slKey = "sl-" + posId;
            if (!CanRetry(slKey, utcNow))
                return;

            double? brokerTp2 = double.IsFinite(_active.State.TakeProfit2)
                ? _active.State.TakeProfit2
                : (double?)null;

            ExecutionActionResult modRes = _gateway.ModifyPositionStopLoss(
                posId,
                normalizedSl,
                brokerTp2,
                reason);

            if (modRes != null && modRes.IsSuccessful)
            {
                ClearRetry(slKey);
                if (_active != null && _active.PositionId == posId)
                    _active.State = ClonePositionState(_active.State, normalizedSl, _active.State.Tp1Hit);
                _gateway.Log($"MODIFY SL pos={posId}: newSL={normalizedSl:F2} ({reason})");
            }
            else if (!HandleAlreadyClosed(posId, slKey, modRes, $"MODIFY SL SKIPPED pos={posId}: already closed on broker ({reason})"))
            {
                MarkFailed(slKey, utcNow);
                _gateway.Log($"MODIFY SL FAILED pos={posId}: {modRes?.Error}");
            }
        }

        private bool HandleAlreadyClosed(long posId, string retryKey, ExecutionActionResult result, string message)
        {
            if (result == null || !result.PositionAlreadyClosed)
                return false;

            ClearRetry(retryKey);
            if (_active != null && _active.PositionId == posId)
                _active.PendingFullClose = true;
            _gateway.Log(message);
            return true;
        }

        private bool CanRetry(string key, DateTime utcNow)
        {
            return !_failedRetriesUtc.TryGetValue(key, out DateTime failedAt) || (utcNow - failedAt) >= RetryBackoff;
        }

        private void MarkFailed(string key, DateTime utcNow)
        {
            _failedRetriesUtc[key] = utcNow;
        }

        private void ClearRetry(string key)
        {
            _failedRetriesUtc.Remove(key);
        }

        private static OpenPositionState ClonePositionState(OpenPositionState source, double currentStopLoss, bool tp1Hit)
        {
            return new OpenPositionState
            {
                Direction = source.Direction,
                EntryPrice = source.EntryPrice,
                InitialStopLoss = source.InitialStopLoss,
                CurrentStopLoss = currentStopLoss,
                TakeProfit1 = source.TakeProfit1,
                TakeProfit2 = source.TakeProfit2,
                Tp1Hit = tp1Hit,
                EntryBarIndex = source.EntryBarIndex
            };
        }
    }
}
