using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using cAlgo.API;
using cAlgo.API.Internals;
using ScalpingPullbackBot.Trading;
using Frame = ScalpingPullbackBot.Trading.Frame;

namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class ScalpingPullbackFtmo : Robot
    {
        [Parameter("Enable New Entries", Group = "Account", DefaultValue = false)] public bool EnableEntries { get; set; }
        [Parameter("Expected Account Number", Group = "Account", DefaultValue = 0)] public int ExpectedAccount { get; set; }
        [Parameter("Phase", Group = "Account", DefaultValue = EvaluationPhase.Challenge)] public EvaluationPhase Phase { get; set; }
        [Parameter("Exact Gold Symbol", Group = "Account", DefaultValue = "XAUUSD")] public string GoldSymbol { get; set; }
        [Parameter("Initial USD Capital", Group = "Account", DefaultValue = 100000, MinValue = 100000, MaxValue = 100000)] public double InitialCapital { get; set; }
        [Parameter("PAC Length", Group = "Signals", DefaultValue = 34, MinValue = 2)] public int PacLength { get; set; }
        [Parameter("Fast EMA", Group = "Signals", DefaultValue = 89, MinValue = 2)] public int FastLength { get; set; }
        [Parameter("Medium EMA", Group = "Signals", DefaultValue = 200, MinValue = 2)] public int MediumLength { get; set; }
        [Parameter("PAC Recovery Lookback", Group = "Signals", DefaultValue = 3, MinValue = 1)] public int Lookback { get; set; }
        [Parameter("HA Calculations", Group = "Signals", DefaultValue = false)] public bool UseHa { get; set; }
        [Parameter("Ideal Fractals", Group = "Signals", DefaultValue = false)] public bool IdealFractals { get; set; }
        [Parameter("Risk USD", Group = "Risk", DefaultValue = 250, MinValue = 1, MaxValue = 250)] public double RiskUsd { get; set; }
        [Parameter("Daily Equity Loss Cap USD", Group = "Risk", DefaultValue = 1000, MinValue = 1, MaxValue = 1000)] public double DailyCap { get; set; }
        [Parameter("Review Drawdown USD", Group = "Risk", DefaultValue = 4000, MinValue = 1000, MaxValue = 8000)] public double ReviewDrawdown { get; set; }
        [Parameter("Max Entries Per FTMO Day", Group = "Risk", DefaultValue = 4, MinValue = 1, MaxValue = 4)] public int MaxEntries { get; set; }
        [Parameter("FTMO Safety Margin USD", Group = "Risk", DefaultValue = 250, MinValue = 250)] public double SafetyMargin { get; set; }
        [Parameter("Phase Target Buffer USD", Group = "Risk", DefaultValue = 100, MinValue = 100)] public double TargetBuffer { get; set; }
        [Parameter("Stop Buffer ATR", Group = "Filters", DefaultValue = .2, MinValue = .01)] public double BufferAtr { get; set; }
        [Parameter("Exit Model", Group = "Management", DefaultValue = ExitModel.PartialAndTrail)] public ExitModel ExitStyle { get; set; }
        [Parameter("Partial At R", Group = "Management", DefaultValue = 1, MinValue = .5)] public double PartialAtR { get; set; }
        [Parameter("Round Trip USD Per Lot", Group = "Costs", DefaultValue = 0, MinValue = 0)] public double CommissionPerLot { get; set; }
        [Parameter("Slippage Allowance ATR", Group = "Costs", DefaultValue = .05, MinValue = .001)] public double SlipAtr { get; set; }

        private SignalEngine _m5;
        private int _nextM5;
        private RiskPolicy _risk;
        private string _label;
        private bool _ready, _fault, _reviewLock, _targetLock, _managing;
        private double _startingBalance;
        private int _startingOpen;
        private DateTime _blockedDay = DateTime.MinValue, _lastSignal = DateTime.MinValue;
        private AccountSnapshot _cachedSnapshot;
        private int _cachedHistoryCount = -1;
        private double _cachedBalance = double.NaN;
        private string _cachedOpenKey;
        private DateTime _cachedDay;
        private LedgerRow[] _cachedRows = Array.Empty<LedgerRow>();
        private readonly Dictionary<long, double> _closedVolumes = new Dictionary<long, double>();
        private readonly Dictionary<long, DateTime> _settlementLagSince = new Dictionary<long, DateTime>();
        private readonly Dictionary<long, DateTime> _lastStopBar = new Dictionary<long, DateTime>();
        private readonly RunAudit _audit = new RunAudit();
        private readonly RetryBudget _retries = new RetryBudget();
        private readonly Dictionary<long, string> _exitIntents = new Dictionary<long, string>();
        private readonly HashSet<long> _partialDone = new HashSet<long>();
        private readonly HashSet<string> _notices = new HashSet<string>();
        private DateTime Now => TradingClock.Utc(Server.Time);
        private double ValuePerPrice => Symbol.PipValue / Symbol.PipSize;
        private double CostPerUnit => CommissionPerLot / Symbol.LotSize;
        private Position[] Owned => Positions.Where(p => p.Label == _label && p.SymbolName == SymbolName).ToArray();

        protected override void OnStart()
        {
            _label = "SPF1-" + Phase + "-" + ExitStyle;
            if ((RunningMode == RunningMode.RealTime && (ExpectedAccount == 0 || Account.Number != ExpectedAccount)) || Account.Asset.Name != "USD" ||
                SymbolName != GoldSymbol || !GoldSymbol.StartsWith("XAUUSD", StringComparison.OrdinalIgnoreCase) ||
                TimeFrame != TimeFrame.Minute5 || !double.IsFinite(ValuePerPrice) || ValuePerPrice <= 0)
            { Print("STARTUP REJECTED: verify account number, USD, exact XAUUSD symbol, M5 and symbol specifications."); Stop(); return; }
            if (Positions.Any(p => p.Label != _label || p.SymbolName != SymbolName) || Owned.Length > 1)
            { Print("STARTUP REJECTED: dedicated account / single position required."); Stop(); return; }
            _risk = new RiskPolicy { Initial = InitialCapital, DailyCap = DailyCap,
                ReviewLoss = ReviewDrawdown, Safety = SafetyMargin, TargetBuffer = TargetBuffer, Phase = Phase, MaxEntries = MaxEntries };
            var settings = new SignalSettings { Pac = PacLength, Fast = FastLength, Medium = MediumLength,
                Lookback = Lookback, HeikinAshi = UseHa, IdealFractals = IdealFractals };
            _m5 = new SignalEngine(settings);
            LoadHistory(Bars, settings.Warmup + 150);
            while (_nextM5 < Bars.Count && TradingClock.Utc(Bars.OpenTimes[_nextM5]).AddMinutes(5) <= Now)
                _m5.Add(Read(Bars, _nextM5++));
            if (_m5.Frames.Count > 0) _lastSignal = _m5.Frames[^1].Raw.Time;
            AccountSnapshot account = Snapshot();
            _startingBalance = Account.Balance; _startingOpen = Owned.Length;
            _blockedDay = RecoveryRules.BlockedDay(Now, account, _cachedRows, Owned.Length);
            foreach (Position p in Owned)
                if (!Restore(p, out _)) { _fault = true; Notice("Unreconciled position: entries locked; protective closure only."); }
            Positions.Closed += OnPositionClosed;
            Timer.Start(1);
            _ready = true;
            Print("Loaded {0} on account {1}; entries={2}, M5={3}, UTC={4:O}. One instance only.", _label, Account.Number, EnableEntries, _m5.Frames.Count, Now);
            Monitor();
        }

        private static void LoadHistory(Bars bars, int required)
        {
            for (int i = 0; bars.Count < required && i < 50; i++) if (bars.LoadMoreHistory() == 0) break;
        }
        private static Candle Read(Bars bars, int i) => new Candle(bars.OpenTimes[i], bars.OpenPrices[i], bars.HighPrices[i], bars.LowPrices[i], bars.ClosePrices[i]);
        protected override void OnBarClosed()
        {
            if (!_ready) return;
            // OnBarClosed exposes Bars without the new live candle. Time checks also handle delayed first ticks.
            while (_nextM5 < Bars.Count && TradingClock.Utc(Bars.OpenTimes[_nextM5]).AddMinutes(5) <= Now)
            {
                Frame f = _m5.Add(Read(Bars, _nextM5++));
                DateTime closeTime = f.Raw.Time.AddMinutes(5);
                Monitor();
                if (f.Raw.Time <= _lastSignal) continue;
                _lastSignal = f.Raw.Time; // Consume even blocked/rejected signals.
                if (f.Recovery == 0) continue;
                Print("ARROW {0:O}: direction={1}", f.Raw.Time, f.Recovery);
                if (Now - closeTime > TimeSpan.FromSeconds(30)) { Print("SKIP {0:O}: stale closed-bar signal", f.Raw.Time); continue; }
                TryEnter(f, closeTime);
            }
        }
        protected override void OnTick() { if (_ready) Monitor(); }
        protected override void OnTimer() { if (_ready) Monitor(); }
        protected override void OnStop()
        {
            Timer.Stop(); Positions.Closed -= OnPositionClosed;
            if (!_ready) return;
            Print("FTMO_STATS," + JsonSerializer.Serialize(new { ExitModel = ExitStyle.ToString(), Phase = Phase.ToString(),
                _audit.StartedUtc, _audit.EndedUtc, _audit.MaxDrawdown, _audit.FtmoBreachSeen, _audit.Samples,
                OpenPositions = Owned.Length, StartingOpenPositions = _startingOpen, StartingBalance = _startingBalance,
                EndingBalance = Account.Balance, RunAccount = Account.Number, Fault = _fault, InitialCapital, CommissionPerLot, SlipAtr }));
            foreach (var day in _audit.Days.Values.OrderBy(d => d.DayUtc)) Print("FTMO_DAY," + JsonSerializer.Serialize(day));
            foreach (var h in Rows()) Print("FTMO_DEAL," + JsonSerializer.Serialize(new { h.DealId, h.PositionId, h.EntryUtc, h.CloseUtc, h.Net, h.Volume }));
        }
        protected override void OnException(Exception exception)
        { _fault = true; Print("FAULT: entries locked; broker stops remain. {0}", exception.Message); }
        private void OnPositionClosed(PositionClosedEventArgs args)
        { if (args.Position.Label == _label) Print("POSITION CLOSED {0}; reason={1}; remaining-position net={2}", args.Position.Id, args.Reason, args.Position.NetProfit); }
        private void Notice(string message)
        { if (_notices.Add(TradingClock.Day(Now).ToString("yyyyMMdd") + message)) Print(message); }

        private LedgerRow[] Rows() => History.Select(h => new LedgerRow { PositionId = h.PositionId, DealId = h.ClosingDealId,
            EntryUtc = TradingClock.Utc(h.EntryTime), CloseUtc = TradingClock.Utc(h.ClosingTime), Net = h.NetProfit,
            Volume = h.VolumeInUnits, Label = h.Label, Symbol = h.SymbolName, Comment = h.Comment }).ToArray();
        private AccountSnapshot Snapshot()
        {
            string openKey = string.Join(",", Positions.Select(p => p.Id));
            if (_cachedSnapshot != null && _cachedHistoryCount == History.Count && _cachedBalance == Account.Balance &&
                _cachedOpenKey == openKey && _cachedDay == TradingClock.Day(Now)) return _cachedSnapshot;
            _cachedRows = Rows(); _closedVolumes.Clear();
            foreach (var group in _cachedRows.GroupBy(r => r.PositionId)) _closedVolumes[group.Key] = group.Sum(r => r.Volume);
            _cachedSnapshot = AccountSnapshot.Build(Now, Account.Balance, InitialCapital, ReviewDrawdown, _cachedRows,
                Positions.Select(p => new OpenTrade { Id = p.Id, EntryUtc = TradingClock.Utc(p.EntryTime), Label = p.Label, Symbol = p.SymbolName, Comment = p.Comment }), _label, SymbolName);
            _cachedHistoryCount = History.Count; _cachedBalance = Account.Balance; _cachedOpenKey = openKey; _cachedDay = TradingClock.Day(Now);
            return _cachedSnapshot;
        }
        private bool HistoryConsistent() => Math.Abs(Account.Balance - InitialCapital - Snapshot().HistoryNet) <= .05;

        private bool Restore(Position p, out TradeMetadata m)
        {
            _closedVolumes.TryGetValue(p.Id, out double closed);
            bool valid = PositionRecovery.Reconcile(p.Comment, TradingClock.Utc(p.EntryTime), p.EntryPrice, Direction(p),
                p.VolumeInUnits, closed, RiskUsd, Symbol.VolumeInUnitsStep, Symbol.VolumeInUnitsMin, out m, out bool partial);
            if (valid && TradeMath.EstimatedRisk(m.OriginalVolume, (p.EntryPrice - m.InitialStop) * Direction(p),
                ValuePerPrice, CostPerUnit, 0) > m.PlannedRisk + .01) valid = false;
            if (valid && partial) _partialDone.Add(p.Id);
            return valid;
        }
        private static int Direction(Position p) => p.TradeType == TradeType.Buy ? 1 : -1;
        private double RoundStop(double price, int d) => (d == 1 ? Math.Floor(price / Symbol.TickSize) : Math.Ceiling(price / Symbol.TickSize)) * Symbol.TickSize;
        private bool ValidBrokerStop(int d, double stop)
        {
            double quote = d == 1 ? Symbol.Bid : Symbol.Ask;
            double minimum = Symbol.MinDistanceType == SymbolMinDistanceType.Pips ? Symbol.MinStopLossDistance * Symbol.PipSize : quote * Symbol.MinStopLossDistance / 100;
            return (quote - stop) * d >= Math.Max(minimum, Symbol.TickSize);
        }
        private string GeneralBlock(AccountSnapshot account)
        {
            if (!EnableEntries) return "new entries disabled";
            if (_fault || _reviewLock || _targetLock) return "latched fault/review/phase lock";
            if (_blockedDay == TradingClock.Day(Now)) return "daily/restart lock";
            if (Positions.Count > 0 || PendingOrders.Count > 0) return "existing account exposure";
            if (!HistoryConsistent()) return "incomplete history or cash movement; reconcile account";
            if (!Symbol.MarketHours.IsOpened()) return "market closed";
            TimeSpan untilClose = Symbol.MarketHours.TimeTillClose();
            if (untilClose <= TimeSpan.FromHours(2) && LongBreakAt(Now.Add(untilClose))) return "long market break within two hours";
            return _risk.EntryBlock(account, Account.Equity, RiskUsd);
        }
        private bool LongBreakAt(DateTime close)
            => !Symbol.MarketHours.IsOpened(close.AddHours(2));

        private void TryEnter(Frame signal, DateTime closeTime)
        {
            string reason = GeneralBlock(Snapshot());
            double stop = double.NaN;
            if (reason == null)
                reason = _m5.EntryReason(signal, Symbol.Bid, Symbol.Ask, BufferAtr, out stop);
            if (reason != null) { Print("SKIP {0:O}: {1}", signal.Raw.Time, reason); return; }
            int d = signal.Recovery;
            double exitQuote = d == 1 ? Symbol.Bid : Symbol.Ask;
            double minimum = Symbol.MinDistanceType == SymbolMinDistanceType.Pips ?
                Symbol.MinStopLossDistance * Symbol.PipSize : exitQuote * Symbol.MinStopLossDistance / 100;
            stop = TradeMath.WidenStop(stop, d, exitQuote, minimum, Symbol.TickSize);
            stop = RoundStop(stop, d);
            double quote = d == 1 ? Symbol.Ask : Symbol.Bid;
            double distance = (quote - stop) * d, slip = SlipAtr * signal.Atr;
            if (!double.IsFinite(distance) || distance <= 0 || !ValidBrokerStop(d, stop))
            { Print("SKIP: invalid broker stop after widening"); return; }
            double volume = TradeMath.Size(RiskUsd, distance, ValuePerPrice, CostPerUnit, 2 * slip,
                Symbol.VolumeInUnitsStep, Symbol.VolumeInUnitsMin, Symbol.VolumeInUnitsMax);
            if (volume <= 0) { Print("SKIP: unsplittable risk-sized position"); return; }
            if (Symbol.GetEstimatedMargin(d == 1 ? TradeType.Buy : TradeType.Sell, volume) > Account.FreeMargin * .9)
            { Print("SKIP: margin reserve"); return; }
            var metadata = new TradeMetadata { OriginalVolume = volume, InitialStop = stop, PlannedRisk = RiskUsd, OriginalQuote = quote, SignalUtc = signal.Raw.Time };
            Print("ENTRY ATTEMPT {0:O}: direction={1}; units={2}; quote={3}; stop={4}", signal.Raw.Time, d, volume, quote, stop);
            TradeResult result = ExecuteMarketRangeOrder(d == 1 ? TradeType.Buy : TradeType.Sell, SymbolName,
                volume, slip / Symbol.PipSize, quote, _label, distance / Symbol.PipSize,
                ExitStyle == ExitModel.FixedTwoRBaseline ? 2 * distance / Symbol.PipSize : (double?)null, metadata.Encode());
            if (!result.IsSuccessful) { Print("ENTRY REJECTED: {0}; no retry for signal {1:O}", result.Error, signal.Raw.Time); return; }
            Position p = result.Position;
            double actualRisk = TradeMath.EstimatedRisk(p.VolumeInUnits, (p.EntryPrice - stop) * d, ValuePerPrice, CostPerUnit, slip);
            Print("OPEN idea {0}; direction={1}; units={2}; entry={3}; structuralStop={4}; estimatedRisk={5:F2}; signal={6:O}", p.Id, d, volume, p.EntryPrice, stop, actualRisk, signal.Raw.Time);
            if (!p.StopLoss.HasValue || Owned.Length != 1 || actualRisk > RiskUsd + .01 ||
                Math.Abs(p.EntryPrice - quote) > slip + Symbol.TickSize || !ValidBrokerStop(d, stop))
            { _fault = true; CloseFull(p, "post-fill protection/risk check"); return; }
            double? target = ExitStyle == ExitModel.FixedTwoRBaseline ? p.EntryPrice + 2 * (p.EntryPrice - stop) : (double?)null;
            try
            {
                var protection = ModifyPosition(p, stop, target, ProtectionType.Absolute);
                if (!protection.IsSuccessful) { _fault = true; Print("Structural stop failed: {0}", protection.Error); CloseFull(p, "failed structural stop"); }
            }
            catch (Exception e) { _fault = true; Print("Structural stop exception: {0}", e.Message); CloseFull(p, "structural stop exception"); }
        }

        private void Monitor()
        {
            if (_managing) return;
            _managing = true;
            try
            {
                var account = Snapshot();
                _audit.Observe(Now, Account.Equity, account.DayBalance, InitialCapital);
                string emergency = _risk.Emergency(account, Account.Equity);
                if (account.ForeignActivity || !HistoryConsistent() || PendingOrders.Count > 0)
                { _fault = true; Notice("Account history/exposure conflict: new entries locked; remove conflicting activity and reconcile."); }
                if (Owned.Length > 1) { _fault = true; emergency = "multiple owned positions"; }
                if (emergency != null)
                {
                    _blockedDay = TradingClock.Day(Now);
                    if (emergency.Contains("review")) _reviewLock = true;
                    Notice("RISK LOCK: " + emergency);
                }
                double liquidation = Account.Equity - Owned.Sum(p => CostPerUnit * p.VolumeInUnits);
                if (_risk.PhaseTargetReached(liquidation, Account.Balance, Owned.Length == 0)) _targetLock = true;
                if (_targetLock)
                    Notice(account.TradingDays < 4 && Phase != EvaluationPhase.Funded ?
                        "PHASE PAUSED: target reached before four trading days; manual review, no qualifying filler trades." :
                        "PHASE PAUSED: close positions, verify final balance and FTMO objectives; phase will not switch automatically.");
                bool marketExit = Symbol.MarketHours.TimeTillClose() <= TimeSpan.FromMinutes(5);
                foreach (Position p in Owned)
                {
                    _closedVolumes.TryGetValue(p.Id, out double closedVolume);
                    if (PositionRecovery.SettlementLag(p.Comment, p.VolumeInUnits, closedVolume,
                        Symbol.VolumeInUnitsStep, out bool fullyClosed))
                    {
                        if (fullyClosed) continue; // Broker closure is already in history; the position snapshot is stale.
                        if (!_settlementLagSince.TryGetValue(p.Id, out DateTime firstSeen))
                            _settlementLagSince[p.Id] = firstSeen = Now;
                        if (Now - firstSeen <= TimeSpan.FromSeconds(10)) continue;
                    }
                    else _settlementLagSince.Remove(p.Id);
                    bool recovered = Restore(p, out TradeMetadata m);
                    if (!recovered) { _fault = true; Notice("Position metadata/history mismatch; protective closure required."); }
                    bool widened = recovered && p.StopLoss.HasValue && !TradeMath.NotWidened(Direction(p), p.StopLoss.Value, m.InitialStop, Symbol.TickSize);
                    if (widened) { _fault = true; Notice("Broker stop widened beyond original protection; closing position."); }
                    _exitIntents.TryGetValue(p.Id, out string pendingExit);
                    string closeReason = emergency ?? pendingExit ?? (_targetLock ? "phase target" : !p.StopLoss.HasValue ? "missing broker stop" :
                        !recovered ? "unreconciled position" : widened ? "widened broker stop" : marketExit ? "market closing" : null);
                    if (closeReason != null)
                    {
                        CloseFull(p, closeReason); continue;
                    }
                    if (_fault || ExitStyle == ExitModel.FixedTwoRBaseline) continue;
                    ManagePosition(p, m);
                }
            }
            finally { _managing = false; }
        }

        private void ManagePosition(Position p, TradeMetadata m)
        {
            int d = Direction(p);
            double exit = d == 1 ? Symbol.Bid : Symbol.Ask;
            double initialDistance = (p.EntryPrice - m.InitialStop) * d;
            if (!_partialDone.Contains(p.Id) && (exit - p.EntryPrice) * d >= initialDistance * PartialAtR)
            {
                string key = "partial-" + p.Id;
                if (_retries.CanAttempt(key, Now))
                {
                    double half = TradeMath.NormalizeDown(m.OriginalVolume / 2, Symbol.VolumeInUnitsStep);
                    if (half < Symbol.VolumeInUnitsMin || p.VolumeInUnits - half < Symbol.VolumeInUnitsMin)
                    { _fault = true; CloseFull(p, "partial volume invalid"); return; }
                    var result = SafeAction(key, () => ClosePosition(p, half));
                    if (result != null && result.IsSuccessful) { _partialDone.Add(p.Id); _retries.Succeeded(key); Print("PARTIAL idea {0}; units={1}", p.Id, half); }
                    else
                    {
                        if (result == null || _retries.Exhausted(key)) { _fault = true; CloseFull(p, "partial execution failed"); }
                        return;
                    }
                }
                if (_retries.Exhausted(key)) { _fault = true; CloseFull(p, "partial retries exhausted"); }
            }
            if (!_partialDone.Contains(p.Id)) return;
            double next = TradeMath.BreakEven(d, p.EntryPrice, CostPerUnit, ValuePerPrice);
            if (_m5.Frames.Count > 0)
            {
                Frame f = _m5.Frames[^1];
                var pivots = d == 1 ? _m5.Lows : _m5.Highs;
                var eligible = pivots.Where(x => _m5.Frames[x.Index].Raw.Time >= TradingClock.Utc(p.EntryTime)).ToArray();
                if (eligible.Length > 0)
                {
                    double buffer = Math.Max(2 * (Symbol.Ask - Symbol.Bid), BufferAtr * f.Atr);
                    double trail = eligible[^1].Price - d * buffer;
                    next = d == 1 ? Math.Max(next, trail) : Math.Min(next, trail);
                }
            }
            // Round toward profit for break-even, then respect the broker's executable stop distance.
            next = RoundStop(next, -d);
            if (!TradeMath.Tightens(d, p.StopLoss, next, Symbol.Bid, Symbol.Ask) || !ValidBrokerStop(d, next)) return;
            string stopKey = "stop-" + p.Id;
            if (!_retries.CanAttempt(stopKey, Now)) return;
            DateTime barTime = _m5.Frames.Count == 0 ? DateTime.MinValue : _m5.Frames[^1].Raw.Time;
            if (_lastStopBar.TryGetValue(p.Id, out var changedOn) && changedOn == barTime) return;
            var changed = SafeAction(stopKey, () => ModifyPosition(p, next, null, ProtectionType.Absolute));
            if (changed != null && changed.IsSuccessful) { _lastStopBar[p.Id] = barTime; _retries.Succeeded(stopKey); Print("STOP idea {0}; price={1}", p.Id, next); }
            if (changed == null || _retries.Exhausted(stopKey)) { _fault = true; CloseFull(p, "stop modification retries exhausted"); }
        }
        private TradeResult SafeAction(string key, Func<TradeResult> action)
        {
            try
            {
                var result = action();
                if (!result.IsSuccessful) Failed(key, result);
                return result;
            }
            catch (Exception e)
            { _retries.Failed(key, Now); _fault = true; Print("ACTION EXCEPTION {0}: {1}", key, e.Message); return null; }
        }
        private void Failed(string key, TradeResult result)
        { _retries.Failed(key, Now); Print("ACTION FAILED {0}: {1}; bounded retry after 10 seconds", key, result.Error); }
        private void CloseFull(Position p, string reason)
        {
            _exitIntents[p.Id] = reason;
            string key = "close-" + p.Id;
            if (!_retries.CanAttempt(key, Now))
            { if (_retries.Exhausted(key)) Notice("CLOSURE FAILED THREE TIMES: manual intervention required for position " + p.Id); return; }
            var result = SafeAction(key, () => ClosePosition(p));
            if (result != null && result.IsSuccessful) { _exitIntents.Remove(p.Id); _retries.Succeeded(key); Print("EXIT idea {0}: {1}", p.Id, reason); }
            else _fault = true;
        }
    }
}
