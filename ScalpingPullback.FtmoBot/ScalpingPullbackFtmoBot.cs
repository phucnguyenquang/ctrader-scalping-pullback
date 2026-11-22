using System;
using System.Collections.Generic;
using System.Linq;
using cAlgo.API;
using cAlgo.API.Internals;
using cAlgo.Strategies;

namespace cAlgo.Robots
{
    [Robot(TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class ScalpingPullbackFtmoBot : Robot, IBotExecutionGateway
    {
        private const int MaxHistoryLoadAttempts = 50;

        // === FTMO Challenge ===
        [Parameter("Enable Trading", Group = "FTMO Challenge", DefaultValue = true)]
        public bool EnableTrading { get; set; }

        [Parameter("Challenge Step", Group = "FTMO Challenge", DefaultValue = FtmoChallengeStep.Step1)]
        public FtmoChallengeStep ChallengeStep { get; set; }

        [Parameter("Initial Balance (0 = Account)", Group = "FTMO Challenge", DefaultValue = 100000.0, MinValue = 0.0)]
        public double InitialAccountBalance { get; set; }

        [Parameter("Base Risk %", Group = "FTMO Challenge", DefaultValue = 0.50, MinValue = 0.05, MaxValue = 2.0)]
        public double BaseRiskPercent { get; set; }

        [Parameter("DD Throttle %", Group = "FTMO Challenge", DefaultValue = 3.00, MinValue = 0.50, MaxValue = 9.0)]
        public double DrawdownThrottlePct { get; set; }

        [Parameter("DD Risk Multiplier", Group = "FTMO Challenge", DefaultValue = 0.50, MinValue = 0.10, MaxValue = 1.0)]
        public double DrawdownRiskMultiplier { get; set; }

        [Parameter("Internal Daily Loss Limit %", Group = "FTMO Challenge", DefaultValue = 2.50, MinValue = 0.25, MaxValue = 4.90)]
        public double InternalDailyLossLimitPct { get; set; }

        [Parameter("Daily Emergency Flatten %", Group = "FTMO Challenge", DefaultValue = 3.50, MinValue = 0.50, MaxValue = 4.95)]
        public double DailyEmergencyFlattenPct { get; set; }

        [Parameter("Internal Max Loss Limit %", Group = "FTMO Challenge", DefaultValue = 6.50, MinValue = 1.0, MaxValue = 9.90)]
        public double InternalMaxLossLimitPct { get; set; }

        [Parameter("Daily Profit Lock %", Group = "FTMO Challenge", DefaultValue = 2.00, MinValue = 0.0, MaxValue = 10.0)]
        public double DailyProfitLockPct { get; set; }

        [Parameter("Max Trades Per Day", Group = "FTMO Challenge", DefaultValue = 4, MinValue = 0, MaxValue = 20)]
        public int MaxTradesPerDay { get; set; }

        [Parameter("Max Consecutive Losses/Day", Group = "FTMO Challenge", DefaultValue = 2, MinValue = 0, MaxValue = 10)]
        public int MaxConsecutiveLossesPerDay { get; set; }

        [Parameter("Stop At Target", Group = "FTMO Challenge", DefaultValue = true)]
        public bool StopOnChallengeTargetReached { get; set; }

        [Parameter("Target Buffer %", Group = "FTMO Challenge", DefaultValue = 0.10, MinValue = 0.0, MaxValue = 2.0)]
        public double ChallengeTargetBufferPct { get; set; }

        // === Session & Execution ===
        [Parameter("Enforce XAUUSD M5", Group = "Session & Execution", DefaultValue = true)]
        public bool EnforceXauUsdM5 { get; set; }

        [Parameter("Instance Label", Group = "Session & Execution", DefaultValue = "SP_FTMO_M5")]
        public string InstanceLabel { get; set; }

        [Parameter("Session Start Hour UTC", Group = "Session & Execution", DefaultValue = 2, MinValue = 0, MaxValue = 23)]
        public int SessionStartHourUtc { get; set; }

        [Parameter("Session End Hour UTC", Group = "Session & Execution", DefaultValue = 10, MinValue = 0, MaxValue = 23)]
        public int SessionEndHourUtc { get; set; }

        [Parameter("Enable Pre-News Flatten", Group = "Session & Execution", DefaultValue = true)]
        public bool EnablePreNewsFlatten { get; set; }

        [Parameter("Force Flatten Hour UTC", Group = "Session & Execution", DefaultValue = 12, MinValue = 0, MaxValue = 23)]
        public int ForceFlattenHourUtc { get; set; }

        [Parameter("Enable Weekend Flatten", Group = "Session & Execution", DefaultValue = false)]
        public bool EnableWeekendFlatten { get; set; }

        [Parameter("Weekend Flatten Hour UTC", Group = "Session & Execution", DefaultValue = 20, MinValue = 0, MaxValue = 23)]
        public int WeekendFlattenHourUtc { get; set; }

        [Parameter("Max Spread Price", Group = "Session & Execution", DefaultValue = 0.60, MinValue = 0.0)]
        public double MaxSpreadPrice { get; set; }

        [Parameter("Max Spread / ATR Ratio", Group = "Session & Execution", DefaultValue = 0.25, MinValue = 0.0)]
        public double MaxSpreadToAtrRatio { get; set; }

        [Parameter("Cooldown Bars After Close", Group = "Session & Execution", DefaultValue = 2, MinValue = 0)]
        public int CooldownBarsAfterClose { get; set; }

        // === Strategy Mode ===
        [Parameter("Entry Mode", Group = "Strategy Mode", DefaultValue = EntrySignalMode.FractalPullback)]
        public EntrySignalMode EntryMode { get; set; }

        [Parameter("SL & TP Mode", Group = "Strategy Mode", DefaultValue = TargetSlMode.SwingHighLow)]
        public TargetSlMode TargetSlMode { get; set; }

        // === Higher Timeframes & Filters ===
        [Parameter("M15 Alignment Mode", Group = "Higher Timeframes & Filters", DefaultValue = M15AlignmentMode.FastMediumBias)]
        public M15AlignmentMode M15Mode { get; set; }

        [Parameter("H1 Alignment Mode", Group = "Higher Timeframes & Filters", DefaultValue = H1AlignmentMode.Off)]
        public H1AlignmentMode H1Mode { get; set; }

        [Parameter("Require Slow EMA 600", Group = "Higher Timeframes & Filters", DefaultValue = false)]
        public bool RequireSlowEmaFilter { get; set; }

        [Parameter("Require Directional Raw Candle", Group = "Higher Timeframes & Filters", DefaultValue = false)]
        public bool RequireDirectionalRawCandle { get; set; }

        [Parameter("Require Pullback To PAC", Group = "Higher Timeframes & Filters", DefaultValue = true)]
        public bool RequirePullbackToPac { get; set; }

        [Parameter("Max Pivot Beyond EMA 200 (ATR)", Group = "Higher Timeframes & Filters", DefaultValue = 0.50, MinValue = 0.0)]
        public double MaxPivotBelowMediumEmaAtr { get; set; }

        [Parameter("Min EMA Gap (ATR)", Group = "Higher Timeframes & Filters", DefaultValue = 0.20, MinValue = 0.0)]
        public double MinEmaGapAtr { get; set; }

        [Parameter("Max PAC Extension (ATR)", Group = "Higher Timeframes & Filters", DefaultValue = 1.80, MinValue = 0.1)]
        public double MaxExtensionAtr { get; set; }

        // === Indicator ===
        [Parameter("PAC Length", Group = "Indicator", DefaultValue = 34, MinValue = 2)]
        public int HiLoLen { get; set; }

        [Parameter("Fast EMA", Group = "Indicator", DefaultValue = 89, MinValue = 2)]
        public int FastEmaLength { get; set; }

        [Parameter("Medium EMA", Group = "Indicator", DefaultValue = 200, MinValue = 2)]
        public int MediumEmaLength { get; set; }

        [Parameter("Slow EMA", Group = "Indicator", DefaultValue = 600, MinValue = 2)]
        public int SlowEmaLength { get; set; }

        [Parameter("Recovery Lookback", Group = "Indicator", DefaultValue = 3, MinValue = 1)]
        public int Lookback { get; set; }

        [Parameter("Use Heikin Ashi", Group = "Indicator", DefaultValue = true)]
        public bool UseHaCandles { get; set; }

        [Parameter("Ideal Fractals Only", Group = "Indicator", DefaultValue = false)]
        public bool FilterIdealFractals { get; set; }

        [Parameter("ATR Length", Group = "Indicator", DefaultValue = 14, MinValue = 2)]
        public int AtrLength { get; set; }

        [Parameter("Min M5 Warmup Bars", Group = "Indicator", DefaultValue = 250, MinValue = 10)]
        public int MinPrimaryWarmupBars { get; set; }

        [Parameter("Min HTF Warmup Bars", Group = "Indicator", DefaultValue = 200, MinValue = 10)]
        public int MinHtfWarmupBars { get; set; }

        // === Exits & Trailing ===
        [Parameter("Max Fractal Age Bars", Group = "Exits & Trailing", DefaultValue = 20, MinValue = 1)]
        public int MaxFractalAgeBars { get; set; }

        [Parameter("SL Buffer (ATR)", Group = "Exits & Trailing", DefaultValue = 0.20, MinValue = 0.0)]
        public double SlBufferAtr { get; set; }

        [Parameter("Min SL (ATR)", Group = "Exits & Trailing", DefaultValue = 0.60, MinValue = 0.1)]
        public double MinSlAtr { get; set; }

        [Parameter("Max SL (ATR)", Group = "Exits & Trailing", DefaultValue = 2.80, MinValue = 0.2)]
        public double MaxSlAtr { get; set; }

        [Parameter("TP Buffer (ATR)", Group = "Exits & Trailing", DefaultValue = 0.10, MinValue = 0.0)]
        public double TpBufferAtr { get; set; }

        [Parameter("Min Swing TP1 (R)", Group = "Exits & Trailing", DefaultValue = 1.00, MinValue = 0.2)]
        public double MinTp1R { get; set; }

        [Parameter("Max Swing TP1 (R)", Group = "Exits & Trailing", DefaultValue = 1.60, MinValue = 0.5)]
        public double MaxTp1R { get; set; }

        [Parameter("TP1 Fallback / Fixed (R)", Group = "Exits & Trailing", DefaultValue = 1.25, MinValue = 0.2)]
        public double Tp1R { get; set; }

        [Parameter("Enable TP1 Partial", Group = "Exits & Trailing", DefaultValue = true)]
        public bool EnableTp1Partial { get; set; }

        [Parameter("TP1 Close Fraction", Group = "Exits & Trailing", DefaultValue = 0.50, MinValue = 0.1, MaxValue = 0.95)]
        public double PartialCloseFraction { get; set; }

        [Parameter("Breakeven Trigger (R, 0=TP1 Only)", Group = "Exits & Trailing", DefaultValue = 1.00, MinValue = 0.0)]
        public double BreakevenTriggerR { get; set; }

        [Parameter("Move SL to BE at TP1", Group = "Exits & Trailing", DefaultValue = true)]
        public bool MoveToBreakevenAtTp1 { get; set; }

        [Parameter("BE Offset (R)", Group = "Exits & Trailing", DefaultValue = 0.05, MinValue = 0.0)]
        public double BreakevenOffsetR { get; set; }

        [Parameter("Enable Hard TP2", Group = "Exits & Trailing", DefaultValue = true)]
        public bool EnableHardTp2 { get; set; }

        [Parameter("Min Swing TP2 (R)", Group = "Exits & Trailing", DefaultValue = 2.00, MinValue = 0.5)]
        public double MinTp2R { get; set; }

        [Parameter("Max Swing TP2 (R)", Group = "Exits & Trailing", DefaultValue = 4.00, MinValue = 1.0)]
        public double MaxTp2R { get; set; }

        [Parameter("TP2 Fallback / Fixed (R)", Group = "Exits & Trailing", DefaultValue = 3.00, MinValue = 0.5)]
        public double Tp2R { get; set; }

        [Parameter("M5 Swing Target Lookback Bars", Group = "Exits & Trailing", DefaultValue = 60, MinValue = 5)]
        public int MaxSwingTargetLookbackBars { get; set; }

        [Parameter("M15 Swing Target Lookback Bars", Group = "Exits & Trailing", DefaultValue = 40, MinValue = 5)]
        public int MaxM15SwingTargetLookbackBars { get; set; }

        [Parameter("Trail Mode", Group = "Exits & Trailing", DefaultValue = TrailingStopMode.ConfirmedFractal)]
        public TrailingStopMode TrailMode { get; set; }

        [Parameter("Trail After TP1 Only", Group = "Exits & Trailing", DefaultValue = true)]
        public bool TrailAfterTp1Only { get; set; }

        [Parameter("Exit On Opposite Trend", Group = "Exits & Trailing", DefaultValue = true)]
        public bool ExitOnOppositeTrend { get; set; }

        // === Diagnostics ===
        [Parameter("Log Rejected Signals", Group = "Diagnostics", DefaultValue = false)]
        public bool LogRejections { get; set; }

        private FtmoBotCoordinator _coordinator;
        private Bars _m15Bars;
        private Bars _h1Bars;
        private TimeSpan _primaryDuration;
        private int _nextH1Index;
        private int _nextM15Index;
        private int _nextM5Index;
        private bool _ready;
        private bool _busy;
        private string _effectiveLabel;

        protected override void OnStart()
        {
            _effectiveLabel = string.IsNullOrWhiteSpace(InstanceLabel) ? "SP_FTMO_M5" : InstanceLabel.Trim();

            if (EnforceXauUsdM5 &&
                (TimeFrame != TimeFrame.Minute5 || !SymbolName.StartsWith("XAUUSD", StringComparison.OrdinalIgnoreCase)))
            {
                Print("STARTUP REJECTED: Attach ScalpingPullbackFtmoBot to an XAUUSD M5 chart (or disable EnforceXauUsdM5).");
                Stop();
                return;
            }

            if (!TryResolveTimeFrameDuration(TimeFrame, out _primaryDuration))
            {
                Print("STARTUP REJECTED: Unsupported chart timeframe {0}. Supported: M5, M15, M30, H1, H4.", TimeFrame);
                Stop();
                return;
            }

            if (Symbol.TickSize <= 0 || Symbol.TickValue <= 0 || Symbol.PipSize <= 0 ||
                Symbol.VolumeInUnitsStep <= 0 || Symbol.VolumeInUnitsMin <= 0)
            {
                Print("STARTUP REJECTED: Invalid broker symbol specification.");
                Stop();
                return;
            }

            Position[] owned = Positions.Where(p => p.Label == _effectiveLabel && p.SymbolName == SymbolName).ToArray();
            if (owned.Length > 1)
            {
                Print("STARTUP REJECTED: Multiple open positions ({0}) found for label {1} on {2}.", owned.Length, _effectiveLabel, SymbolName);
                Stop();
                return;
            }

            StrategyConfig cfg = BuildConfig();
            try
            {
                cfg.Validate();
            }
            catch (Exception ex)
            {
                Print("STARTUP REJECTED: Invalid configuration - {0}", ex.Message);
                Stop();
                return;
            }

            bool needM15 = cfg.M15Mode != M15AlignmentMode.Off || cfg.TargetSlMode == TargetSlMode.SwingHighLow;
            bool needH1 = cfg.H1Mode != H1AlignmentMode.Off;

            _m15Bars = needM15 ? MarketData.GetBars(TimeFrame.Minute15) : null;
            _h1Bars = needH1 ? MarketData.GetBars(TimeFrame.Hour) : null;

            int m5Required = Math.Max(cfg.MinPrimaryWarmupBars, cfg.RequireSlowEmaFilter ? cfg.SlowEmaLength : cfg.MediumEmaLength) + 100;
            int htfRequired = Math.Max(cfg.MinHtfWarmupBars, cfg.MediumEmaLength) + 100;
            LoadHistory(Bars, m5Required);
            if (_m15Bars != null)
                LoadHistory(_m15Bars, htfRequired);
            if (_h1Bars != null)
                LoadHistory(_h1Bars, htfRequired);

            _coordinator = new FtmoBotCoordinator(
                cfg,
                this,
                _effectiveLabel,
                EnableTrading,
                LogRejections,
                brokerTp2GracePeriod: TimeSpan.FromSeconds(2));

            DateTime utcNow = UtcNow();
            List<BarData> h1History = _h1Bars != null
                ? CollectClosedBars(_h1Bars, TimeSpan.FromHours(1), utcNow, out _nextH1Index)
                : new List<BarData>();
            List<BarData> m15History = _m15Bars != null
                ? CollectClosedBars(_m15Bars, TimeSpan.FromMinutes(15), utcNow, out _nextM15Index)
                : new List<BarData>();
            List<BarData> m5History = CollectClosedBars(Bars, _primaryDuration, utcNow, out _nextM5Index);
            _coordinator.SeedHistory(m5History, m15History, h1History);

            if (owned.Length == 1)
            {
                Position pos = owned[0];
                int dir = pos.TradeType == TradeType.Buy ? 1 : -1;
                double fallbackAtr = _coordinator.M5Tracker.Current?.Atr ?? 1.0;
                _coordinator.ReconcileExistingPosition(
                    pos.Id,
                    dir,
                    pos.EntryPrice,
                    pos.StopLoss,
                    pos.TakeProfit,
                    pos.VolumeInUnits,
                    pos.Comment,
                    fallbackAtr);
            }

            Positions.Closed += OnPositionClosed;
            Timer.Start(1);
            _ready = true;

            Print(
                "Started ScalpingPullbackFtmoBot [{0} {1}] Label={2}, Step={3}, Entry={4}, SlTp={5}, M15={6}, H1={7}, Trail={8}, SlowEma={9}, DirCandle={10}, SlAtr=[{11:F2},{12:F2}], BeR={13:F2}, Tp1En={14}, Tp2En={15}, WkndFlat={16}({17:00}Z), Trading={18}, Seeded Primary={19}/M15={20}/H1={21}",
                SymbolName,
                TimeFrame,
                _effectiveLabel,
                cfg.ChallengeStep,
                cfg.EntryMode,
                cfg.TargetSlMode,
                cfg.M15Mode,
                cfg.H1Mode,
                cfg.TrailMode,
                cfg.RequireSlowEmaFilter,
                cfg.RequireDirectionalRawCandle,
                cfg.MinSlAtr,
                cfg.MaxSlAtr,
                cfg.BreakevenTriggerR,
                cfg.EnableTp1Partial,
                cfg.EnableHardTp2,
                cfg.EnableWeekendFlatten,
                cfg.WeekendFlattenUtc.Hours,
                EnableTrading,
                m5History.Count,
                m15History.Count,
                h1History.Count);

            _coordinator.ProcessTickOrTimer(utcNow, CaptureAccountState(), CaptureSymbolSpec());
        }

        protected override void OnBarClosed()
        {
            if (!_ready || _busy)
                return;

            _busy = true;
            try
            {
                DateTime utcNow = UtcNow();
                SyncClosedHigherTimeframes(utcNow);
                SyncClosedM5(utcNow);
            }
            finally
            {
                _busy = false;
            }
        }

        protected override void OnTick() => MonitorTick();

        protected override void OnTimer() => MonitorTick();

        protected override void OnStop()
        {
            Timer.Stop();
            Positions.Closed -= OnPositionClosed;

            if (_coordinator == null)
                return;

            int openAtStop = Positions.Count(p => p.Label == _effectiveLabel && p.SymbolName == SymbolName);
            FtmoRunSummary summary = _coordinator.Audit.BuildSummary(
                UtcNow(),
                SymbolName,
                TimeFrame.ToString(),
                Account.Balance,
                Account.Equity,
                _coordinator.RiskManager.TradingDaysCount,
                openAtStop);

            Print(FtmoRunAudit.FormatReadableSummary(summary));
            Print("FTMO_SUMMARY," + _coordinator.Audit.ToSummaryJson(summary));
            foreach (string line in _coordinator.Audit.ToDailyJsonLines())
                Print("FTMO_DAILY," + line);
        }

        protected override void OnException(Exception exception)
        {
            Print("BOT EXCEPTION: {0}", exception);
        }

        private void MonitorTick()
        {
            if (!_ready || _busy)
                return;

            _busy = true;
            try
            {
                DateTime utcNow = UtcNow();
                SyncClosedHigherTimeframes(utcNow);
                _coordinator.ProcessTickOrTimer(utcNow, CaptureAccountState(), CaptureSymbolSpec());
            }
            finally
            {
                _busy = false;
            }
        }

        private void OnPositionClosed(PositionClosedEventArgs args)
        {
            Position pos = args.Position;
            if (pos == null || pos.Label != _effectiveLabel || pos.SymbolName != SymbolName)
                return;

            HistoricalTrade[] deals = History.Where(h => h.PositionId == pos.Id).ToArray();
            if (deals.Length > 0)
            {
                double totalNet = deals.Sum(h => h.NetProfit);
                _coordinator.NotifyPositionClosed(pos.Id, totalNet, includesPriorPartials: true, UtcNow(), args.Reason.ToString());
            }
            else
            {
                _coordinator.NotifyPositionClosed(pos.Id, pos.NetProfit, includesPriorPartials: false, UtcNow(), args.Reason.ToString());
            }
        }

        private void SyncClosedHigherTimeframes(DateTime utcNow)
        {
            if (_h1Bars != null)
            {
                TimeSpan h1Duration = TimeSpan.FromHours(1);
                while (_nextH1Index < _h1Bars.Count &&
                       BarFeedHelper.IsBarClosed(_nextH1Index, _h1Bars.Count, _h1Bars.OpenTimes[_nextH1Index], h1Duration, utcNow))
                {
                    _coordinator.FeedClosedH1Bar(ToBarData(_h1Bars, _nextH1Index));
                    _nextH1Index++;
                }
            }

            if (_m15Bars != null)
            {
                TimeSpan m15Duration = TimeSpan.FromMinutes(15);
                while (_nextM15Index < _m15Bars.Count &&
                       BarFeedHelper.IsBarClosed(_nextM15Index, _m15Bars.Count, _m15Bars.OpenTimes[_nextM15Index], m15Duration, utcNow))
                {
                    _coordinator.FeedClosedM15Bar(ToBarData(_m15Bars, _nextM15Index));
                    _nextM15Index++;
                }
            }
        }

        private void SyncClosedM5(DateTime utcNow)
        {
            MarketAccountState state = CaptureAccountState();
            BrokerSymbolSpec spec = CaptureSymbolSpec();

            while (_nextM5Index < Bars.Count &&
                   BarFeedHelper.IsBarClosed(_nextM5Index, Bars.Count, Bars.OpenTimes[_nextM5Index], _primaryDuration, utcNow))
            {
                _coordinator.ProcessClosedM5Bar(ToBarData(Bars, _nextM5Index), utcNow, state, spec);
                _nextM5Index++;
            }
        }

        private StrategyConfig BuildConfig()
        {
            return new StrategyConfig
            {
                ChallengeStep = ChallengeStep,
                InitialAccountBalance = InitialAccountBalance > 0 ? InitialAccountBalance : Account.Balance,
                BaseRiskPercent = BaseRiskPercent,
                DrawdownThrottlePct = DrawdownThrottlePct,
                DrawdownRiskMultiplier = DrawdownRiskMultiplier,
                InternalDailyLossLimitPct = InternalDailyLossLimitPct,
                DailyEmergencyFlattenPct = DailyEmergencyFlattenPct,
                InternalMaxLossLimitPct = InternalMaxLossLimitPct,
                DailyProfitLockPct = DailyProfitLockPct,
                MaxTradesPerDay = MaxTradesPerDay,
                MaxConsecutiveLossesPerDay = MaxConsecutiveLossesPerDay,
                StopOnChallengeTargetReached = StopOnChallengeTargetReached,
                ChallengeTargetBufferPct = ChallengeTargetBufferPct,
                SessionStartUtc = TimeSpan.FromHours(SessionStartHourUtc),
                SessionEndUtc = TimeSpan.FromHours(SessionEndHourUtc),
                ForceFlattenUtc = EnablePreNewsFlatten ? TimeSpan.FromHours(ForceFlattenHourUtc) : (TimeSpan?)null,
                EnableWeekendFlatten = EnableWeekendFlatten,
                WeekendFlattenUtc = TimeSpan.FromHours(WeekendFlattenHourUtc),
                MaxSpreadPrice = MaxSpreadPrice,
                MaxSpreadToAtrRatio = MaxSpreadToAtrRatio,
                CooldownBarsAfterClose = CooldownBarsAfterClose,
                EntryMode = EntryMode,
                TargetSlMode = TargetSlMode,
                M15Mode = M15Mode,
                H1Mode = H1Mode,
                RequireSlowEmaFilter = RequireSlowEmaFilter,
                RequireDirectionalRawCandle = RequireDirectionalRawCandle,
                RequirePullbackToPac = RequirePullbackToPac,
                MaxPivotBelowMediumEmaAtr = MaxPivotBelowMediumEmaAtr,
                MinEmaGapAtr = MinEmaGapAtr,
                MaxExtensionAtr = MaxExtensionAtr,
                HiLoLen = HiLoLen,
                FastEmaLength = FastEmaLength,
                MediumEmaLength = MediumEmaLength,
                SlowEmaLength = SlowEmaLength,
                Lookback = Lookback,
                UseHaCandles = UseHaCandles,
                FilterIdealFractals = FilterIdealFractals,
                AtrLength = AtrLength,
                MinPrimaryWarmupBars = MinPrimaryWarmupBars,
                MinHtfWarmupBars = MinHtfWarmupBars,
                MaxFractalAgeBars = MaxFractalAgeBars,
                SlBufferAtr = SlBufferAtr,
                MinSlAtr = MinSlAtr,
                MaxSlAtr = MaxSlAtr,
                TpBufferAtr = TpBufferAtr,
                MinTp1R = MinTp1R,
                MaxTp1R = MaxTp1R,
                Tp1R = Tp1R,
                EnableTp1Partial = EnableTp1Partial,
                PartialCloseFraction = PartialCloseFraction,
                BreakevenTriggerR = BreakevenTriggerR,
                MoveToBreakevenAtTp1 = MoveToBreakevenAtTp1,
                BreakevenOffsetR = BreakevenOffsetR,
                EnableHardTp2 = EnableHardTp2,
                MinTp2R = MinTp2R,
                MaxTp2R = MaxTp2R,
                Tp2R = Tp2R,
                MaxSwingTargetLookbackBars = MaxSwingTargetLookbackBars,
                MaxM15SwingTargetLookbackBars = MaxM15SwingTargetLookbackBars,
                TrailMode = TrailMode,
                TrailAfterTp1Only = TrailAfterTp1Only,
                ExitOnOppositeTrend = ExitOnOppositeTrend
            };
        }

        private static bool TryResolveTimeFrameDuration(TimeFrame tf, out TimeSpan duration)
        {
            if (tf == TimeFrame.Minute5)
            {
                duration = TimeSpan.FromMinutes(5);
                return true;
            }
            if (tf == TimeFrame.Minute15)
            {
                duration = TimeSpan.FromMinutes(15);
                return true;
            }
            if (tf == TimeFrame.Minute30)
            {
                duration = TimeSpan.FromMinutes(30);
                return true;
            }
            if (tf == TimeFrame.Hour)
            {
                duration = TimeSpan.FromHours(1);
                return true;
            }
            if (tf == TimeFrame.Hour4)
            {
                duration = TimeSpan.FromHours(4);
                return true;
            }

            duration = TimeSpan.Zero;
            return false;
        }

        private DateTime UtcNow() => DateTime.SpecifyKind(Server.TimeInUtc, DateTimeKind.Utc);

        private MarketAccountState CaptureAccountState()
        {
            return new MarketAccountState
            {
                Balance = Account.Balance,
                Equity = Account.Equity,
                FreeMargin = Account.FreeMargin,
                Bid = Symbol.Bid,
                Ask = Symbol.Ask,
                IsMarketOpen = Symbol.MarketHours.IsOpened()
            };
        }

        private BrokerSymbolSpec CaptureSymbolSpec()
        {
            double mid = (Symbol.Bid + Symbol.Ask) * 0.5;
            double minStopPrice = Symbol.MinDistanceType == SymbolMinDistanceType.Pips
                ? Symbol.MinStopLossDistance * Symbol.PipSize
                : mid * Symbol.MinStopLossDistance / 100.0;

            return new BrokerSymbolSpec
            {
                TickSize = Symbol.TickSize,
                TickValuePerUnit = Symbol.TickValue,
                PipSize = Symbol.PipSize,
                VolumeStep = Symbol.VolumeInUnitsStep,
                MinVolume = Symbol.VolumeInUnitsMin,
                MaxVolume = Symbol.VolumeInUnitsMax,
                MinStopDistancePrice = minStopPrice
            };
        }

        private static void LoadHistory(Bars bars, int requiredCount)
        {
            for (int i = 0; bars.Count < requiredCount && i < MaxHistoryLoadAttempts; i++)
            {
                if (bars.LoadMoreHistory() <= 0)
                    break;
            }
        }

        private static List<BarData> CollectClosedBars(Bars bars, TimeSpan duration, DateTime utcNow, out int nextIndex)
        {
            var result = new List<BarData>(bars.Count);
            int i = 0;
            for (; i < bars.Count; i++)
            {
                if (!BarFeedHelper.IsBarClosed(i, bars.Count, bars.OpenTimes[i], duration, utcNow))
                    break;

                result.Add(ToBarData(bars, i));
            }
            nextIndex = i;
            return result;
        }

        private static BarData ToBarData(Bars bars, int index)
        {
            return new BarData(
                DateTime.SpecifyKind(bars.OpenTimes[index], DateTimeKind.Utc),
                bars.OpenPrices[index],
                bars.HighPrices[index],
                bars.LowPrices[index],
                bars.ClosePrices[index]);
        }

        // === IBotExecutionGateway ===

        public ExecutionOrderResult OpenMarketPosition(
            int direction,
            double volumeInUnits,
            double stopLossPrice,
            double? takeProfitPrice,
            string label,
            string comment)
        {
            TradeType tradeType = direction == 1 ? TradeType.Buy : TradeType.Sell;
            double expectedEntry = direction == 1 ? Symbol.Ask : Symbol.Bid;
            double? slPips = Symbol.PipSize > 0
                ? Math.Abs(expectedEntry - stopLossPrice) / Symbol.PipSize
                : (double?)null;
            double? tpPips = takeProfitPrice.HasValue && Symbol.PipSize > 0
                ? Math.Abs(takeProfitPrice.Value - expectedEntry) / Symbol.PipSize
                : (double?)null;

            TradeResult result = ExecuteMarketOrder(tradeType, SymbolName, volumeInUnits, label, slPips, tpPips, comment);
            if (!result.IsSuccessful || result.Position == null)
            {
                return new ExecutionOrderResult
                {
                    IsSuccessful = false,
                    Error = result.Error.ToString()
                };
            }

            Position p = result.Position;
            return new ExecutionOrderResult
            {
                IsSuccessful = true,
                PositionId = p.Id,
                EntryPrice = p.EntryPrice,
                VolumeInUnits = p.VolumeInUnits,
                StopLoss = p.StopLoss,
                TakeProfit = p.TakeProfit
            };
        }

        public ExecutionActionResult ClosePositionFull(long positionId, string reason)
        {
            Position pos = Positions.FirstOrDefault(p => p.Id == positionId);
            if (pos == null)
                return PositionNotFoundResult(positionId);

            TradeResult result = ClosePosition(pos);
            return result.IsSuccessful
                ? new ExecutionActionResult { IsSuccessful = true }
                : FailedActionResult(result);
        }

        public ExecutionActionResult ClosePositionPartial(long positionId, double volumeInUnits, string reason)
        {
            Position pos = Positions.FirstOrDefault(p => p.Id == positionId);
            if (pos == null)
                return PositionNotFoundResult(positionId);

            var existingDeals = new HashSet<int>(History.Where(h => h.PositionId == positionId).Select(h => h.ClosingDealId));
            TradeResult result = ClosePosition(pos, volumeInUnits);
            if (!result.IsSuccessful)
                return FailedActionResult(result);

            double realizedNet = History
                .Where(h => h.PositionId == positionId && !existingDeals.Contains(h.ClosingDealId))
                .Sum(h => h.NetProfit);

            return new ExecutionActionResult
            {
                IsSuccessful = true,
                RealizedNetProfit = realizedNet
            };
        }

        public ExecutionActionResult ModifyPositionStopLoss(
            long positionId,
            double newStopLossPrice,
            double? takeProfitPrice,
            string reason)
        {
            Position pos = Positions.FirstOrDefault(p => p.Id == positionId);
            if (pos == null)
                return PositionNotFoundResult(positionId);

            TradeResult result = ModifyPosition(pos, newStopLossPrice, takeProfitPrice, ProtectionType.Absolute);
            return result.IsSuccessful
                ? new ExecutionActionResult { IsSuccessful = true }
                : FailedActionResult(result);
        }

        private static ExecutionActionResult PositionNotFoundResult(long positionId)
        {
            return new ExecutionActionResult
            {
                IsSuccessful = false,
                PositionAlreadyClosed = true,
                Error = $"Position {positionId} not found"
            };
        }

        private static ExecutionActionResult FailedActionResult(TradeResult result)
        {
            return new ExecutionActionResult
            {
                IsSuccessful = false,
                PositionAlreadyClosed = result.Error == ErrorCode.EntityNotFound,
                Error = result.Error.ToString()
            };
        }

        public bool HasSufficientMargin(int direction, double volumeInUnits)
        {
            if (Account.FreeMargin <= 0)
                return false;

            TradeType tradeType = direction == 1 ? TradeType.Buy : TradeType.Sell;
            double estimatedMargin = Symbol.GetEstimatedMargin(tradeType, volumeInUnits);
            return estimatedMargin <= Account.FreeMargin * 0.90;
        }

        public void Log(string message)
        {
            Print("{0}", message);
        }
    }
}
