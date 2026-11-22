using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using cAlgo.Robots;
using cAlgo.Strategies;
using Xunit;

public class FtmoBotCoordinatorTests
{
    private sealed class FakeExecutionGateway : IBotExecutionGateway
    {
        public sealed class RecordedCall
        {
            public string Kind { get; init; }
            public long PositionId { get; init; }
            public int Direction { get; init; }
            public double Volume { get; init; }
            public double? StopLoss { get; init; }
            public double? TakeProfit { get; init; }
            public string Label { get; init; }
            public string Comment { get; init; }
            public string Reason { get; init; }
        }

        private long _nextPosId = 100;

        public List<RecordedCall> Calls { get; } = new List<RecordedCall>();
        public List<string> Logs { get; } = new List<string>();
        public bool SufficientMargin { get; set; } = true;
        public bool FailNextOpen { get; set; }
        public bool FailNextModify { get; set; }
        public bool ReturnAlreadyClosedOnFull { get; set; }
        public bool SynchronousCloseOnFull { get; set; }
        public double PartialRealizedNetProfit { get; set; } = 375.0;
        public double FinalRealizedNetProfit { get; set; } = 750.0;
        public double? SlipFillOffset { get; set; }
        public double? SimulatedFillPrice { get; set; }

        public FtmoBotCoordinator CoordinatorToNotify { get; set; }
        public DateTime SynchronousCloseUtc { get; set; } = new DateTime(2026, 11, 16, 6, 0, 0, DateTimeKind.Utc);

        public ExecutionOrderResult OpenMarketPosition(
            int direction,
            double volumeInUnits,
            double stopLossPrice,
            double? takeProfitPrice,
            string label,
            string comment)
        {
            Calls.Add(new RecordedCall
            {
                Kind = "Open",
                Direction = direction,
                Volume = volumeInUnits,
                StopLoss = stopLossPrice,
                TakeProfit = takeProfitPrice,
                Label = label,
                Comment = comment
            });

            if (FailNextOpen)
            {
                FailNextOpen = false;
                return new ExecutionOrderResult { IsSuccessful = false, Error = "Simulated broker reject" };
            }

            long id = ++_nextPosId;
            return new ExecutionOrderResult
            {
                IsSuccessful = true,
                PositionId = id,
                EntryPrice = SimulatedFillPrice ?? 0.0,
                VolumeInUnits = volumeInUnits,
                StopLoss = stopLossPrice,
                TakeProfit = takeProfitPrice
            };
        }

        public ExecutionActionResult ClosePositionFull(long positionId, string reason)
        {
            Calls.Add(new RecordedCall
            {
                Kind = "CloseFull",
                PositionId = positionId,
                Reason = reason
            });

            if (ReturnAlreadyClosedOnFull)
            {
                ReturnAlreadyClosedOnFull = false;
                return new ExecutionActionResult
                {
                    IsSuccessful = false,
                    PositionAlreadyClosed = true,
                    Error = "EntityNotFound"
                };
            }

            if (SynchronousCloseOnFull && CoordinatorToNotify != null)
                CoordinatorToNotify.NotifyPositionClosed(positionId, FinalRealizedNetProfit, includesPriorPartials: false, SynchronousCloseUtc, reason);

            return new ExecutionActionResult { IsSuccessful = true, RealizedNetProfit = FinalRealizedNetProfit };
        }

        public ExecutionActionResult ClosePositionPartial(long positionId, double volumeInUnits, string reason)
        {
            Calls.Add(new RecordedCall
            {
                Kind = "ClosePartial",
                PositionId = positionId,
                Volume = volumeInUnits,
                Reason = reason
            });

            return new ExecutionActionResult
            {
                IsSuccessful = true,
                RealizedNetProfit = PartialRealizedNetProfit
            };
        }

        public ExecutionActionResult ModifyPositionStopLoss(
            long positionId,
            double newStopLossPrice,
            double? takeProfitPrice,
            string reason)
        {
            Calls.Add(new RecordedCall
            {
                Kind = "ModifySl",
                PositionId = positionId,
                StopLoss = newStopLossPrice,
                TakeProfit = takeProfitPrice,
                Reason = reason
            });

            if (FailNextModify)
            {
                FailNextModify = false;
                return new ExecutionActionResult { IsSuccessful = false, Error = "Simulated modify reject" };
            }

            return new ExecutionActionResult { IsSuccessful = true };
        }

        public bool HasSufficientMargin(int direction, double volumeInUnits) => SufficientMargin;

        public void Log(string message) => Logs.Add(message);
    }

    private static StrategyConfig CreateFastTestConfig()
    {
        return new StrategyConfig
        {
            EntryMode = EntrySignalMode.PacRecoveryArrow,
            TargetSlMode = TargetSlMode.FixedR,
            HiLoLen = 5,
            FastEmaLength = 8,
            MediumEmaLength = 15,
            SlowEmaLength = 30,
            Lookback = 3,
            UseHaCandles = true,
            AtrLength = 14,
            MinPrimaryWarmupBars = 35,
            MinHtfWarmupBars = 20,
            M15Mode = M15AlignmentMode.StrictTrend,
            H1Mode = H1AlignmentMode.FastMediumBias,
            RequireSlowEmaFilter = true,
            RequireDirectionalRawCandle = true,
            MaxExtensionAtr = 3.0,
            MinEmaGapAtr = 0.10,
            SlBufferAtr = 0.25,
            MinSlAtr = 1.00,
            MaxSlAtr = 2.50,
            Tp1R = 1.50,
            BreakevenTriggerR = 0.0,
            TrailMode = TrailingStopMode.PacOppositeBand,
            InitialAccountBalance = 100000.0
        };
    }

    private static BrokerSymbolSpec CreateXauUsdSpec()
    {
        return new BrokerSymbolSpec
        {
            TickSize = 0.01,
            TickValuePerUnit = 0.01,
            PipSize = 0.01,
            VolumeStep = 1.0,
            MinVolume = 1.0,
            MaxVolume = 10000.0,
            MinStopDistancePrice = 0.20
        };
    }

    private static List<BarData> BuildBullTrendBars(DateTime startUtc, int count, TimeSpan step, double startPrice = 2500.0, double risePerBar = 1.0)
    {
        var bars = new List<BarData>(count);
        for (int i = 0; i < count; i++)
        {
            double open = startPrice + i * risePerBar;
            bars.Add(new BarData(startUtc.AddTicks(step.Ticks * i), open, open + 2.2, open - 0.8, open + 0.9));
        }
        return bars;
    }

    private static (List<BarData> h1, List<BarData> m15, List<BarData> m5History, BarData[] warmupTriggerBars, BarData recoveryBar) BuildAlignedLongPullbackScenario(DateTime signalCloseUtc)
    {
        // Build H1 and M15 clear uptrends ending at or before signalCloseUtc
        var h1 = BuildBullTrendBars(signalCloseUtc.AddHours(-30), 25, TimeSpan.FromHours(1), 2480.0, 1.5);
        var m15 = BuildBullTrendBars(signalCloseUtc.AddMinutes(-15 * 30), 25, TimeSpan.FromMinutes(15), 2510.0, 1.2);

        // 40-bar steady uptrend followed by a 2-bar pullback into PAC and 1 recovery bar
        DateTime m5Start = signalCloseUtc.AddMinutes(-5 * 43);
        var m5History = new List<BarData>(40);
        for (int i = 0; i < 40; i++)
        {
            double basePrice = 2600.0 + i * 1.2;
            m5History.Add(new BarData(m5Start.AddMinutes(i * 5), basePrice, basePrice + 1.5, basePrice - 0.5, basePrice + 1.0));
        }

        var pb1 = new BarData(m5Start.AddMinutes(40 * 5), 2648.0, 2648.5, 2642.0, 2642.5);
        var pb2 = new BarData(m5Start.AddMinutes(41 * 5), 2642.5, 2643.0, 2641.5, 2642.0);
        var recoveryBar = new BarData(m5Start.AddMinutes(42 * 5), 2648.5, 2654.0, 2648.0, 2653.5);

        return (h1, m15, m5History, new[] { pb1, pb2 }, recoveryBar);
    }

    [Fact]
    public void BarFeedHelperIsBarClosedPreventsHtfLookaheadAndDeduplicatesBars()
    {
        DateTime nowUtc = new DateTime(2026, 11, 16, 4, 15, 0, DateTimeKind.Utc);

        // Historical bar before the last index is always closed
        Assert.True(BarFeedHelper.IsBarClosed(0, 10, new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc), TimeSpan.FromHours(1), nowUtc));

        // Forming H1 bar opened at 04:00 is NOT closed at 04:15
        Assert.False(BarFeedHelper.IsBarClosed(9, 10, new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc), TimeSpan.FromHours(1), nowUtc));

        // M15 bar opened at 04:00 IS closed at 04:15
        Assert.True(BarFeedHelper.IsBarClosed(9, 10, new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc), TimeSpan.FromMinutes(15), nowUtc));

        // Out-of-range index returns false
        Assert.False(BarFeedHelper.IsBarClosed(-1, 10, nowUtc, TimeSpan.FromMinutes(5), nowUtc));
        Assert.False(BarFeedHelper.IsBarClosed(10, 10, nowUtc, TimeSpan.FromMinutes(5), nowUtc));

        // Deduplication in coordinator rejects duplicate or older HTF bars
        var gateway = new FakeExecutionGateway();
        var coordinator = new FtmoBotCoordinator(CreateFastTestConfig(), gateway);
        var h1Bar = new BarData(new DateTime(2026, 11, 16, 3, 0, 0, DateTimeKind.Utc), 2600, 2605, 2599, 2604);
        Assert.True(coordinator.FeedClosedH1Bar(h1Bar));
        Assert.False(coordinator.FeedClosedH1Bar(h1Bar));
        Assert.False(coordinator.FeedClosedH1Bar(new BarData(new DateTime(2026, 11, 16, 2, 0, 0, DateTimeKind.Utc), 2595, 2601, 2594, 2600)));
        Assert.Equal(1, coordinator.H1Tracker.BarCount);

        var m15Bar = new BarData(new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc), 2600, 2603, 2599, 2602);
        Assert.True(coordinator.FeedClosedM15Bar(m15Bar));
        Assert.False(coordinator.FeedClosedM15Bar(m15Bar));
        Assert.Equal(1, coordinator.M15Tracker.BarCount);
    }

    [Fact]
    public void SeedHistoryDoesNotOpenTradesAndClosedM5EntryExecutesWithSizingAndMetadata()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway();
        var coordinator = new FtmoBotCoordinator(cfg, gateway, label: "FTMO_TEST");
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        DateTime entryTimeUtc = new DateTime(2026, 11, 16, 4, 25, 0, DateTimeKind.Utc); // 11:25 ICT
        (var h1, var m15, var m5History, var triggerBars, var recoveryBar) = BuildAlignedLongPullbackScenario(entryTimeUtc);

        // Seed history with all M5 bars — must NOT trigger any order
        coordinator.SeedHistory(m5History, m15, h1);
        Assert.Empty(gateway.Calls);
        Assert.Null(coordinator.ActivePositionId);

        var account = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = recoveryBar.Close,
            Ask = recoveryBar.Close + 0.25,
            IsMarketOpen = true
        };

        foreach (BarData pb in triggerBars)
            coordinator.ProcessClosedM5Bar(pb, pb.TimeUtc.AddMinutes(5), account, spec);
        Assert.Null(coordinator.ActivePositionId);

        coordinator.ProcessClosedM5Bar(recoveryBar, entryTimeUtc, account, spec);

        Assert.NotNull(coordinator.ActivePositionId);
        Assert.NotNull(coordinator.ActivePosition);
        Assert.Single(gateway.Calls, c => c.Kind == "Open");

        var openCall = gateway.Calls.Single(c => c.Kind == "Open");
        Assert.Equal(1, openCall.Direction);
        Assert.Equal("FTMO_TEST", openCall.Label);
        Assert.True(openCall.Volume > 0);
        Assert.True(openCall.StopLoss < account.Ask);
        Assert.True(openCall.TakeProfit > account.Ask);

        // Verify metadata comment parses cleanly back to exact levels
        Assert.True(PositionCommentMetadata.TryParse(openCall.Comment, out var meta));
        Assert.Equal(openCall.StopLoss.Value, meta.InitialStopLoss, 6);
        Assert.Equal(openCall.TakeProfit.Value, meta.TakeProfit2, 6);
        Assert.Equal(openCall.Volume, meta.InitialVolumeUnits, 6);
        Assert.Equal(1, coordinator.RiskManager.TradesToday);
        Assert.Equal(1, coordinator.RiskManager.TradingDaysCount);
    }

    [Fact]
    public void FullTradeLifecycleHandlesTp1PartialBreakevenPacTrailAndIdempotentCloseWithCooldown()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway
        {
            PartialRealizedNetProfit = 375.0,
            FinalRealizedNetProfit = 550.0,
            SynchronousCloseOnFull = true
        };
        var coordinator = new FtmoBotCoordinator(cfg, gateway);
        gateway.CoordinatorToNotify = coordinator;
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        DateTime entryTimeUtc = new DateTime(2026, 11, 16, 4, 25, 0, DateTimeKind.Utc);
        (var h1, var m15, var m5History, var triggerBars, var recoveryBar) = BuildAlignedLongPullbackScenario(entryTimeUtc);
        coordinator.SeedHistory(m5History, m15, h1);

        var baseAccount = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = recoveryBar.Close,
            Ask = recoveryBar.Close + 0.25,
            IsMarketOpen = true
        };
        foreach (BarData pb in triggerBars)
            coordinator.ProcessClosedM5Bar(pb, pb.TimeUtc.AddMinutes(5), baseAccount, spec);
        coordinator.ProcessClosedM5Bar(recoveryBar, entryTimeUtc, baseAccount, spec);

        long posId = coordinator.ActivePositionId!.Value;
        OpenPositionState opened = coordinator.ActivePosition!;
        double initialVol = gateway.Calls.Single(c => c.Kind == "Open").Volume;
        double expectedPartial = coordinator.RiskManager.CalculatePartialCloseVolume(initialVol, cfg.PartialCloseFraction, spec.VolumeStep, spec.MinVolume);
        Assert.True(expectedPartial > 0);

        // 1. Price reaches TP1 -> partial close 50% + move SL to BE + 0.05R (keeping TP2)
        DateTime tp1Time = entryTimeUtc.AddMinutes(2);
        var tp1Account = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100375.0,
            FreeMargin = 100000.0,
            Bid = opened.TakeProfit1 + 0.10,
            Ask = opened.TakeProfit1 + 0.35,
            IsMarketOpen = true
        };
        coordinator.ProcessTickOrTimer(tp1Time, tp1Account, spec);

        Assert.True(coordinator.ActivePosition!.Tp1Hit);
        var partialCall = gateway.Calls.Single(c => c.Kind == "ClosePartial");
        Assert.Equal(expectedPartial, partialCall.Volume, 6);

        var beModify = gateway.Calls.Last(c => c.Kind == "ModifySl");
        double expectedBeSl = BarFeedHelper.NormalizeStopLoss(1, opened.EntryPrice + opened.RiskDistance * cfg.BreakevenOffsetR, spec.TickSize);
        Assert.Equal(expectedBeSl, beModify.StopLoss!.Value, 6);
        Assert.Equal(opened.TakeProfit2, beModify.TakeProfit!.Value, 6);

        // 2. Subsequent strong bullish M5 bars raise PAC Low above BE stop -> monotonic PAC trail
        DateTime nextBarOpen = recoveryBar.TimeUtc.AddMinutes(5);
        double p = recoveryBar.Close + 2.0;
        for (int k = 0; k < 6; k++)
        {
            DateTime barOpen = nextBarOpen.AddMinutes(k * 5);
            double high = p + 6.0;
            var bullBar = new BarData(barOpen, p, high, p - 0.1, p + 5.0);
            var trailAccount = new MarketAccountState
            {
                Balance = 100375.0,
                Equity = 100900.0,
                FreeMargin = 100000.0,
                Bid = Math.Min(opened.TakeProfit2 - 0.50, p + 5.0),
                Ask = Math.Min(opened.TakeProfit2 - 0.25, p + 5.25),
                IsMarketOpen = true
            };
            coordinator.ProcessClosedM5Bar(bullBar, barOpen.AddMinutes(5), trailAccount, spec);
            p += 5.0;
        }

        Assert.True(coordinator.ActivePosition!.CurrentStopLoss > expectedBeSl);
        Assert.True(gateway.Calls.Count(c => c.Kind == "ModifySl") >= 2);

        // 3. Price reaches TP2 -> full close (synchronous close fires NotifyPositionClosed)
        DateTime tp2Time = nextBarOpen.AddMinutes(32);
        gateway.SynchronousCloseUtc = tp2Time;
        var tp2Account = new MarketAccountState
        {
            Balance = 100375.0,
            Equity = 100925.0,
            FreeMargin = 100000.0,
            Bid = opened.TakeProfit2 + 0.10,
            Ask = opened.TakeProfit2 + 0.35,
            IsMarketOpen = true
        };
        coordinator.ProcessTickOrTimer(tp2Time, tp2Account, spec);
        Assert.Null(coordinator.ActivePositionId);

        // Duplicate NotifyPositionClosed must be completely idempotent
        coordinator.NotifyPositionClosed(posId, 550.0, includesPriorPartials: false, tp2Time, "Duplicate event");

        // Immediately following closed M5 bar must be gated by post-trade cooldown
        DateTime cooldownBarOpen = nextBarOpen.AddMinutes(30);
        coordinator.ProcessClosedM5Bar(
            new BarData(cooldownBarOpen, 2680.0, 2682.0, 2679.0, 2681.0),
            cooldownBarOpen.AddMinutes(5),
            new MarketAccountState
            {
                Balance = 100925.0,
                Equity = 100925.0,
                FreeMargin = 100925.0,
                Bid = 2681.0,
                Ask = 2681.25,
                IsMarketOpen = true
            },
            spec);
        Assert.Equal(1, coordinator.Audit.RejectionCounts["Post-trade cooldown active"]);
        Assert.Single(gateway.Calls, c => c.Kind == "Open");

        // Whole-trade P&L = 375 (partial) + 550 (final) = 925
        FtmoRunSummary summary = coordinator.Audit.BuildSummary(
            tp2Time, "XAUUSD", "M5", 100925.0, 100925.0, coordinator.RiskManager.TradingDaysCount, 0);
        Assert.Equal(1, summary.TotalTradesOpened);
        Assert.Equal(1, summary.TotalTradesClosed);
        Assert.Equal(1, summary.WinningTrades);
        Assert.Equal(925.0, summary.NetProfit, 2);
        Assert.Equal(1, summary.Tp1PartialCount);
        Assert.Equal(coordinator.M5Tracker.Current!.BarIndex - 1, coordinator.LastClosedBarIndex);
    }

    [Fact]
    public void UnsplittableMinimumLotSkipsPartialCloseButStillMovesStopToBreakeven()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway();
        var coordinator = new FtmoBotCoordinator(cfg, gateway);
        var spec = new BrokerSymbolSpec
        {
            TickSize = 0.01,
            TickValuePerUnit = 0.01,
            PipSize = 0.01,
            VolumeStep = 1.0,
            MinVolume = 1.0,
            MaxVolume = 10000.0,
            MinStopDistancePrice = 0.20
        };

        DateTime nowUtc = new DateTime(2026, 11, 16, 4, 25, 0, DateTimeKind.Utc);
        (var h1, var m15, var m5History, var triggerBars, _) = BuildAlignedLongPullbackScenario(nowUtc);
        coordinator.SeedHistory(m5History, m15, h1);
        coordinator.FeedClosedM15Bar(new BarData(nowUtc.AddMinutes(-15), 2550, 2552, 2549, 2551));
        var preState = new MarketAccountState { Balance = 100000, Equity = 100000, FreeMargin = 100000, Bid = 2640, Ask = 2640.2 };
        foreach (BarData pb in triggerBars)
            coordinator.ProcessClosedM5Bar(pb, pb.TimeUtc.AddMinutes(5), preState, spec);

        // Reconcile a 1.0-unit minimum-lot position that cannot be split into 0.5 + 0.5
        coordinator.ReconcileExistingPosition(
            positionId: 777,
            direction: 1,
            entryPrice: 2645.0,
            currentStopLoss: 2640.0,
            currentTakeProfit: 2660.0,
            currentVolumeUnits: 1.0,
            comment: new PositionCommentMetadata
            {
                InitialStopLoss = 2640.0,
                TakeProfit1 = 2652.5,
                TakeProfit2 = 2660.0,
                InitialVolumeUnits = 1.0
            }.Encode(),
            fallbackAtr: 3.0);

        // Trigger TP1 at 2653.0 (above TP1 2652.5; BE 2645.25 is already tighter than M5 PAC trail)
        coordinator.ProcessTickOrTimer(
            nowUtc,
            new MarketAccountState
            {
                Balance = 100000,
                Equity = 100050,
                FreeMargin = 100000,
                Bid = 2653.0,
                Ask = 2653.2,
                IsMarketOpen = true
            },
            spec);

        Assert.DoesNotContain(gateway.Calls, c => c.Kind == "ClosePartial");
        Assert.True(coordinator.ActivePosition!.Tp1Hit);
        var beCall = Assert.Single(gateway.Calls, c => c.Kind == "ModifySl");
        Assert.Equal(2645.25, beCall.StopLoss!.Value, 6);
    }

    [Fact]
    public void EmergencyFlattenTriggersOnDailyAndOverallDrawdownAndBlocksFurtherEntries()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway
        {
            SynchronousCloseOnFull = true,
            FinalRealizedNetProfit = -3600.0
        };
        var coordinator = new FtmoBotCoordinator(cfg, gateway);
        gateway.CoordinatorToNotify = coordinator;
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        DateTime entryTimeUtc = new DateTime(2026, 11, 16, 4, 25, 0, DateTimeKind.Utc);
        (var h1, var m15, var m5History, var triggerBars, var recoveryBar) = BuildAlignedLongPullbackScenario(entryTimeUtc);
        coordinator.SeedHistory(m5History, m15, h1);

        var openState = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = recoveryBar.Close,
            Ask = recoveryBar.Close + 0.25,
            IsMarketOpen = true
        };
        foreach (BarData pb in triggerBars)
            coordinator.ProcessClosedM5Bar(pb, pb.TimeUtc.AddMinutes(5), openState, spec);
        coordinator.ProcessClosedM5Bar(recoveryBar, entryTimeUtc, openState, spec);
        Assert.NotNull(coordinator.ActivePositionId);

        // Floating equity drops -3.6% -> breaches DailyEmergencyFlattenPct (3.5%)
        DateTime crashTime = entryTimeUtc.AddMinutes(3);
        gateway.SynchronousCloseUtc = crashTime;
        var crashState = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 96400.0,
            FreeMargin = 96400.0,
            Bid = recoveryBar.Close - 2.0,
            Ask = recoveryBar.Close - 1.75,
            IsMarketOpen = true
        };
        coordinator.ProcessTickOrTimer(crashTime, crashState, spec);

        Assert.Null(coordinator.ActivePositionId);
        Assert.Single(gateway.Calls, c => c.Kind == "CloseFull");

        // Next recovery setup on same Prague day must be blocked by daily loss guard
        var pb2 = new BarData(recoveryBar.TimeUtc.AddMinutes(5), recoveryBar.Close, recoveryBar.Close + 0.2, recoveryBar.Close - 4.0, recoveryBar.Close - 3.5);
        var rec2 = new BarData(recoveryBar.TimeUtc.AddMinutes(10), pb2.Close, pb2.Close + 5.5, pb2.Close - 0.3, pb2.Close + 5.0);
        var afterCrashState = new MarketAccountState
        {
            Balance = 96400.0,
            Equity = 96400.0,
            FreeMargin = 96400.0,
            Bid = rec2.Close,
            Ask = rec2.Close + 0.25,
            IsMarketOpen = true
        };
        coordinator.ProcessClosedM5Bar(pb2, pb2.TimeUtc.AddMinutes(5), afterCrashState, spec);
        coordinator.ProcessClosedM5Bar(rec2, rec2.TimeUtc.AddMinutes(5), afterCrashState, spec);

        Assert.Single(gateway.Calls, c => c.Kind == "Open");

        // Overall drawdown -6.5% also triggers emergency flatten even across days
        coordinator.ReconcileExistingPosition(901, 1, 2650.0, 2642.0, 2674.0, 50.0, string.Empty, 4.0);
        DateTime nextDay = new DateTime(2026, 11, 17, 4, 0, 0, DateTimeKind.Utc);
        gateway.SynchronousCloseUtc = nextDay;
        coordinator.ProcessTickOrTimer(nextDay, new MarketAccountState
        {
            Balance = 96400.0,
            Equity = 93400.0, // -6.6% overall drawdown from 100k
            FreeMargin = 93400.0,
            Bid = 2646.0,
            Ask = 2646.25,
            IsMarketOpen = true
        }, spec);

        Assert.Null(coordinator.ActivePositionId);
        Assert.Equal(2, gateway.Calls.Count(c => c.Kind == "CloseFull"));
        FtmoRunSummary summary = coordinator.Audit.BuildSummary(nextDay, "XAUUSD", "M5", 93400.0, 93400.0, 1, 0);
        Assert.Equal(2, summary.EmergencyFlattenCount);
        Assert.False(summary.FtmoDailyLimitBreached);
        Assert.False(summary.FtmoOverallLimitBreached);
    }

    [Fact]
    public void PreUsNewsForceFlattenClosesOpenPositionAtTwelveUtc()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway
        {
            SynchronousCloseOnFull = true,
            FinalRealizedNetProfit = 180.0
        };
        var coordinator = new FtmoBotCoordinator(cfg, gateway);
        gateway.CoordinatorToNotify = coordinator;
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        DateTime entryTimeUtc = new DateTime(2026, 11, 16, 4, 25, 0, DateTimeKind.Utc);
        (var h1, var m15, var m5History, var triggerBars, var recoveryBar) = BuildAlignedLongPullbackScenario(entryTimeUtc);
        coordinator.SeedHistory(m5History, m15, h1);

        var openState = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = recoveryBar.Close,
            Ask = recoveryBar.Close + 0.25,
            IsMarketOpen = true
        };
        foreach (BarData pb in triggerBars)
            coordinator.ProcessClosedM5Bar(pb, pb.TimeUtc.AddMinutes(5), openState, spec);
        coordinator.ProcessClosedM5Bar(recoveryBar, entryTimeUtc, openState, spec);
        Assert.NotNull(coordinator.ActivePositionId);

        // At 11:55 UTC, open position stays open
        DateTime beforeFlatten = new DateTime(2026, 11, 16, 11, 55, 0, DateTimeKind.Utc);
        coordinator.ProcessTickOrTimer(beforeFlatten, openState, spec);
        Assert.NotNull(coordinator.ActivePositionId);

        // At 12:00 UTC (19:00 ICT), pre-US-news flatten closes immediately
        DateTime flattenTime = new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc);
        gateway.SynchronousCloseUtc = flattenTime;
        coordinator.ProcessTickOrTimer(flattenTime, openState, spec);

        Assert.Null(coordinator.ActivePositionId);
        var closeCall = Assert.Single(gateway.Calls, c => c.Kind == "CloseFull");
        Assert.Contains("flatten", closeCall.Reason, StringComparison.OrdinalIgnoreCase);
        FtmoRunSummary summary = coordinator.Audit.BuildSummary(flattenTime, "XAUUSD", "M5", 100180.0, 100180.0, 1, 0);
        Assert.Equal(1, summary.ForceFlattenCount);
    }

    [Fact]
    public void RestartReconciliationRestoresMetadataAndDetectsCompletedPartial()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway();
        var coordinator = new FtmoBotCoordinator(cfg, gateway);

        var meta = new PositionCommentMetadata
        {
            InitialStopLoss = 2642.0,
            TakeProfit1 = 2662.0,
            TakeProfit2 = 2674.0,
            InitialVolumeUnits = 100.0
        };

        // Case 1: Current volume < V0 means TP1 partial was already completed prior to restart
        coordinator.ReconcileExistingPosition(
            positionId: 501,
            direction: 1,
            entryPrice: 2650.0,
            currentStopLoss: 2650.4,
            currentTakeProfit: 2674.0,
            currentVolumeUnits: 50.0,
            comment: meta.Encode(),
            fallbackAtr: 4.0);

        Assert.NotNull(coordinator.ActivePosition);
        Assert.Equal(501L, coordinator.ActivePositionId);
        Assert.True(coordinator.ActivePosition!.Tp1Hit);
        Assert.Equal(2642.0, coordinator.ActivePosition.InitialStopLoss, 6);
        Assert.Equal(2650.4, coordinator.ActivePosition.CurrentStopLoss, 6);
        Assert.Equal(2662.0, coordinator.ActivePosition.TakeProfit1, 6);
        Assert.Equal(2674.0, coordinator.ActivePosition.TakeProfit2, 6);

        // Case 2: Unparseable/missing comment falls back cleanly without crashing
        coordinator.ReconcileExistingPosition(
            positionId: 502,
            direction: -1,
            entryPrice: 2660.0,
            currentStopLoss: 2668.0,
            currentTakeProfit: null,
            currentVolumeUnits: 80.0,
            comment: "legacy-manual",
            fallbackAtr: 4.0);

        Assert.Equal(502L, coordinator.ActivePositionId);
        Assert.False(coordinator.ActivePosition!.Tp1Hit);
        Assert.Equal(2668.0, coordinator.ActivePosition.InitialStopLoss, 6);
        Assert.Equal(2660.0 - 8.0 * cfg.Tp1R, coordinator.ActivePosition.TakeProfit1, 6);
        Assert.Equal(2660.0 - 8.0 * cfg.Tp2R, coordinator.ActivePosition.TakeProfit2, 6);
    }

    [Fact]
    public void RunAuditProducesStructuredSummaryDailyRecordsAndRejectionDiagnostics()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway();
        var coordinator = new FtmoBotCoordinator(cfg, gateway);
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        // Feed bars outside session window (01:00 UTC = 08:00 ICT) -> records warmup/session rejections
        DateTime earlyUtc = new DateTime(2026, 11, 16, 1, 0, 0, DateTimeKind.Utc);
        var state = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 99200.0,
            FreeMargin = 99200.0,
            Bid = 2640.0,
            Ask = 2640.25,
            IsMarketOpen = true
        };

        for (int i = 0; i < 40; i++)
        {
            DateTime t = earlyUtc.AddMinutes(i * 5);
            double p = 2600.0 + i * 1.0;
            coordinator.ProcessClosedM5Bar(new BarData(t, p, p + 1.5, p - 0.5, p + 1.0), t.AddMinutes(5), state, spec);
        }

        // Dynamic rejection reasons should aggregate under normalized bucket names
        coordinator.Audit.RecordRejection("Spread 0.85 exceeds max 0.60");
        coordinator.Audit.RecordRejection("Spread 0.92 exceeds max 0.60");
        coordinator.Audit.RecordRejection("Ribbon gap 0.20 below min ATR threshold");

        FtmoRunSummary summary = coordinator.Audit.BuildSummary(
            earlyUtc.AddHours(4),
            "XAUUSD",
            "M5",
            100000.0,
            99200.0,
            0,
            0);

        Assert.Equal(40, summary.SignalsEvaluated);
        Assert.Equal(2, summary.RejectionCounts["Spread exceeds max"]);
        Assert.Equal(1, summary.RejectionCounts["Ribbon gap below min ATR threshold"]);
        Assert.True(summary.RejectionCounts.ContainsKey("M5 warmup incomplete"));
        Assert.Equal(0.80, summary.MaxDailyLossPct, 4);
        Assert.Equal(800.0, summary.MaxDailyLossUsd, 2);

        string summaryJson = coordinator.Audit.ToSummaryJson(summary);
        using JsonDocument doc = JsonDocument.Parse(summaryJson);
        Assert.Equal("XAUUSD", doc.RootElement.GetProperty("Symbol").GetString());
        Assert.Equal(40, doc.RootElement.GetProperty("SignalsEvaluated").GetInt32());

        IReadOnlyList<string> dailyLines = coordinator.Audit.ToDailyJsonLines();
        Assert.Single(dailyLines);
        using JsonDocument dayDoc = JsonDocument.Parse(dailyLines[0]);
        Assert.Equal("2026-11-16", dayDoc.RootElement.GetProperty("PragueDate").GetString());

        string readable = FtmoRunAudit.FormatReadableSummary(summary);
        Assert.Contains("FTMO Run Summary [XAUUSD M5]", readable);
        Assert.Contains("TopRejections:", readable);
    }

    [Fact]
    public void Tp1CombinesBreakevenAndImmediatePacTrailIntoSingleModify()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway();
        var coordinator = new FtmoBotCoordinator(cfg, gateway);
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        DateTime baseUtc = new DateTime(2026, 11, 16, 4, 25, 0, DateTimeKind.Utc);
        (var h1, var m15, var m5History, var triggerBars, var recoveryBar) = BuildAlignedLongPullbackScenario(baseUtc);
        coordinator.SeedHistory(m5History, m15, h1);

        var warmupAccount = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = 2650.0,
            Ask = 2650.2,
            IsMarketOpen = true
        };
        foreach (BarData pb in triggerBars)
            coordinator.ProcessClosedM5Bar(pb, pb.TimeUtc.AddMinutes(5), warmupAccount, spec);
        coordinator.ProcessClosedM5Bar(recoveryBar, baseUtc, warmupAccount, spec);

        // Push PAC Low far above 2648.40 BE stop via strong follow-through M5 bars
        double price = 2653.5;
        DateTime lastBarClose = baseUtc;
        for (int k = 0; k < 6; k++)
        {
            DateTime barOpen = baseUtc.AddMinutes(k * 5);
            lastBarClose = barOpen.AddMinutes(5);
            coordinator.ProcessClosedM5Bar(
                new BarData(barOpen, price, price + 4.0, price - 0.1, price + 3.5),
                lastBarClose,
                warmupAccount,
                spec);
            price += 3.5;
        }

        IndicatorState m5 = coordinator.M5Tracker.Current!;
        double expectedTrail = BarFeedHelper.NormalizeStopLoss(1, m5.PacLow - m5.Atr * cfg.SlBufferAtr, spec.TickSize);
        Assert.True(expectedTrail > 2648.40);

        // Reconcile an open position entered earlier at 2648.0 whose TP1 (2660.0) has not yet been hit
        coordinator.ReconcileExistingPosition(
            positionId: 888,
            direction: 1,
            entryPrice: 2648.0,
            currentStopLoss: 2640.0,
            currentTakeProfit: 2672.0,
            currentVolumeUnits: 40.0,
            comment: new PositionCommentMetadata
            {
                InitialStopLoss = 2640.0,
                TakeProfit1 = 2660.0,
                TakeProfit2 = 2672.0,
                InitialVolumeUnits = 40.0
            }.Encode(),
            fallbackAtr: m5.Atr);

        // TP1 hit should partial close AND issue exactly ONE ModifySl directly to expectedTrail (not BE then Trail)
        var tp1Tick = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100400.0,
            FreeMargin = 100000.0,
            Bid = 2662.0,
            Ask = 2662.2,
            IsMarketOpen = true
        };
        coordinator.ProcessTickOrTimer(lastBarClose.AddSeconds(10), tp1Tick, spec);

        Assert.Single(gateway.Calls, c => c.Kind == "ClosePartial");
        var modCall = Assert.Single(gateway.Calls, c => c.Kind == "ModifySl");
        Assert.Equal(expectedTrail, modCall.StopLoss!.Value, 6);
        Assert.Equal(expectedTrail, coordinator.ActivePosition!.CurrentStopLoss, 6);

        // Subsequent tick on same bar must emit zero additional ModifySl calls
        coordinator.ProcessTickOrTimer(lastBarClose.AddSeconds(11), tp1Tick, spec);
        Assert.Single(gateway.Calls, c => c.Kind == "ModifySl");
    }

    [Fact]
    public void BrokerTp2GracePeriodDefersSoftwareCloseAndHandlesEntityNotFoundQuietly()
    {
        StrategyConfig cfg = CreateFastTestConfig();
        var gateway = new FakeExecutionGateway();
        var coordinator = new FtmoBotCoordinator(cfg, gateway, brokerTp2GracePeriod: TimeSpan.FromSeconds(2));
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        DateTime entryTimeUtc = new DateTime(2026, 11, 16, 4, 25, 0, DateTimeKind.Utc);
        (var h1, var m15, var m5History, var triggerBars, var recoveryBar) = BuildAlignedLongPullbackScenario(entryTimeUtc);
        coordinator.SeedHistory(m5History, m15, h1);

        var openState = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = recoveryBar.Close,
            Ask = recoveryBar.Close + 0.25,
            IsMarketOpen = true
        };
        foreach (BarData pb in triggerBars)
            coordinator.ProcessClosedM5Bar(pb, pb.TimeUtc.AddMinutes(5), openState, spec);
        coordinator.ProcessClosedM5Bar(recoveryBar, entryTimeUtc, openState, spec);

        long posId = coordinator.ActivePositionId!.Value;
        OpenPositionState opened = coordinator.ActivePosition!;

        var tp2State = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 101500.0,
            FreeMargin = 100000.0,
            Bid = opened.TakeProfit2 + 0.20,
            Ask = opened.TakeProfit2 + 0.45,
            IsMarketOpen = true
        };

        // At t+0s and t+1s, grace period defers software CloseFull so broker TP2 can settle without race
        DateTime tp2HitUtc = entryTimeUtc.AddMinutes(1);
        coordinator.ProcessTickOrTimer(tp2HitUtc, tp2State, spec);
        coordinator.ProcessTickOrTimer(tp2HitUtc.AddSeconds(1), tp2State, spec);
        Assert.DoesNotContain(gateway.Calls, c => c.Kind == "CloseFull");

        // At t+2s, grace period expires -> fallback CloseFull fires; simulate broker EntityNotFound race
        gateway.ReturnAlreadyClosedOnFull = true;
        coordinator.ProcessTickOrTimer(tp2HitUtc.AddSeconds(2), tp2State, spec);
        Assert.Single(gateway.Calls, c => c.Kind == "CloseFull");
        Assert.DoesNotContain(gateway.Logs, l => l.Contains("FAILED", StringComparison.Ordinal));
        Assert.Contains(gateway.Logs, l => l.Contains("CLOSE SKIPPED", StringComparison.Ordinal));

        // Subsequent tick does not keep hammering CloseFull while waiting for Positions.Closed
        coordinator.ProcessTickOrTimer(tp2HitUtc.AddSeconds(3), tp2State, spec);
        Assert.Single(gateway.Calls, c => c.Kind == "CloseFull");

        coordinator.NotifyPositionClosed(posId, 1450.0, includesPriorPartials: true, tp2HitUtc.AddSeconds(3), "TakeProfit");
        Assert.Null(coordinator.ActivePositionId);
    }

    [Fact]
    public void V2FractalPullbackCoordinatorExecutesPreservesStructuralTargetsAndTrailsByFractal()
    {
        var cfg = new StrategyConfig
        {
            EntryMode = EntrySignalMode.FractalPullback,
            TargetSlMode = TargetSlMode.SwingHighLow,
            HiLoLen = 5,
            FastEmaLength = 8,
            MediumEmaLength = 15,
            SlowEmaLength = 30,
            UseHaCandles = true,
            AtrLength = 14,
            MinPrimaryWarmupBars = 35,
            MinHtfWarmupBars = 20,
            M15Mode = M15AlignmentMode.FastMediumBias,
            H1Mode = H1AlignmentMode.Off,
            RequireSlowEmaFilter = false,
            MinEmaGapAtr = 0.10,
            MaxPivotBelowMediumEmaAtr = 1.50,
            TrailMode = TrailingStopMode.ConfirmedFractal,
            InitialAccountBalance = 100000.0
        };

        // Simulate realistic positive fill slippage (ask=2634.50, filled=2634.80) to verify structural TP1/TP2 preservation
        var gateway = new FakeExecutionGateway
        {
            SimulatedFillPrice = 2634.80,
            PartialRealizedNetProfit = 420.0,
            FinalRealizedNetProfit = 680.0,
            SynchronousCloseOnFull = true
        };
        var coordinator = new FtmoBotCoordinator(cfg, gateway, label: "FTMO_V2");
        gateway.CoordinatorToNotify = coordinator;
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        DateTime entryCloseUtc = new DateTime(2026, 11, 16, 4, 25, 0, DateTimeKind.Utc);
        var m15 = BuildBullTrendBars(entryCloseUtc.AddMinutes(-15 * 30), 25, TimeSpan.FromMinutes(15), 2580.0, 1.5);

        // Build M5 history ending 4 bars prior to entryCloseUtc, with two confirmed raw swing tops (2641.5 and 2647.5)
        DateTime m5Start = entryCloseUtc.AddMinutes(-5 * 42);
        var m5History = new List<BarData>();
        for (int i = 0; i < 30; i++)
        {
            double o = 2592.0 + i * 1.1;
            m5History.Add(new BarData(m5Start.AddMinutes(i * 5), o, o + 1.5, o - 0.5, o + 1.0));
        }

        // Swing Top #1 at index 31 = 2641.5 (~1.5R), Swing Top #2 at index 34 = 2647.5 (~2.8R)
        m5History.Add(new BarData(m5Start.AddMinutes(30 * 5), 2625.0, 2634.0, 2624.5, 2633.0));
        m5History.Add(new BarData(m5Start.AddMinutes(31 * 5), 2633.0, 2641.5, 2632.5, 2635.0));
        m5History.Add(new BarData(m5Start.AddMinutes(32 * 5), 2635.0, 2637.0, 2633.5, 2635.5));
        m5History.Add(new BarData(m5Start.AddMinutes(33 * 5), 2635.5, 2638.0, 2634.5, 2636.5));
        m5History.Add(new BarData(m5Start.AddMinutes(34 * 5), 2636.5, 2647.5, 2635.5, 2637.0));
        m5History.Add(new BarData(m5Start.AddMinutes(35 * 5), 2637.0, 2638.5, 2633.5, 2634.5));
        m5History.Add(new BarData(m5Start.AddMinutes(36 * 5), 2634.5, 2635.5, 2632.5, 2633.5));

        coordinator.SeedHistory(m5History, m15, null);
        Assert.Empty(gateway.Calls);

        // Live pullback into PAC forming Bottom Fractal pivot at bar 39 (low=2630.5), confirmed on bar 41
        var pbBars = new[]
        {
            new BarData(m5Start.AddMinutes(37 * 5), 2633.5, 2634.0, 2631.8, 2632.2),
            new BarData(m5Start.AddMinutes(38 * 5), 2632.2, 2633.0, 2631.2, 2631.8),
            new BarData(m5Start.AddMinutes(39 * 5), 2631.8, 2632.5, 2630.5, 2632.0),
            new BarData(m5Start.AddMinutes(40 * 5), 2632.0, 2633.8, 2631.4, 2633.2)
        };
        var preState = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = 2633.0,
            Ask = 2633.25,
            IsMarketOpen = true
        };
        foreach (BarData bar in pbBars)
            coordinator.ProcessClosedM5Bar(bar, bar.TimeUtc.AddMinutes(5), preState, spec);
        Assert.Null(coordinator.ActivePositionId);

        var confirmBar = new BarData(m5Start.AddMinutes(41 * 5), 2633.2, 2635.0, 2632.8, 2634.25);
        var entryAccount = new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = 2634.25,
            Ask = 2634.50,
            IsMarketOpen = true
        };
        coordinator.ProcessClosedM5Bar(confirmBar, entryCloseUtc, entryAccount, spec);

        Assert.NotNull(coordinator.ActivePositionId);
        OpenPositionState active = coordinator.ActivePosition!;
        IndicatorState entryM5 = coordinator.M5Tracker.Current!;
        double expectedSl = BarFeedHelper.NormalizeStopLoss(1, 2630.5 - entryM5.Atr * cfg.SlBufferAtr, spec.TickSize);
        double expectedTp1 = BarFeedHelper.NormalizeTakeProfit(1, 2641.5 - entryM5.Atr * cfg.TpBufferAtr, spec.TickSize);
        double expectedTp2 = BarFeedHelper.NormalizeTakeProfit(1, 2647.5 - entryM5.Atr * cfg.TpBufferAtr, spec.TickSize);

        var openCall = Assert.Single(gateway.Calls, c => c.Kind == "Open");
        Assert.Equal(expectedSl, openCall.StopLoss!.Value, 6);
        Assert.Equal(expectedTp2, openCall.TakeProfit!.Value, 6);
        Assert.True(PositionCommentMetadata.TryParse(openCall.Comment, out PositionCommentMetadata meta));
        Assert.Equal(expectedTp1, meta.TakeProfit1, 6);
        Assert.Equal(expectedTp2, meta.TakeProfit2, 6);

        // Even though fill slipped to 2634.80, coordinator preserves exact structural TP1 & TP2
        Assert.Equal(2634.80, active.EntryPrice, 6);
        Assert.Equal(expectedTp1, active.TakeProfit1, 6);
        Assert.Equal(expectedTp2, active.TakeProfit2, 6);

        // Standalone +1.00R breakeven triggers ModifySl before TP1 is hit
        double beTriggerPrice = active.EntryPrice + active.RiskDistance * cfg.BreakevenTriggerR + 0.05;
        Assert.True(beTriggerPrice < expectedTp1);
        DateTime earlyBeUtc = entryCloseUtc.AddMinutes(1);
        coordinator.ProcessTickOrTimer(earlyBeUtc, new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100250.0,
            FreeMargin = 100000.0,
            Bid = beTriggerPrice,
            Ask = beTriggerPrice + 0.25,
            IsMarketOpen = true
        }, spec);
        Assert.False(coordinator.ActivePosition!.Tp1Hit);
        Assert.DoesNotContain(gateway.Calls, c => c.Kind == "ClosePartial");
        double expectedBeSl = BarFeedHelper.NormalizeStopLoss(1, active.EntryPrice + active.RiskDistance * cfg.BreakevenOffsetR, spec.TickSize);
        var beModifyCall = Assert.Single(gateway.Calls, c => c.Kind == "ModifySl");
        Assert.Equal(expectedBeSl, beModifyCall.StopLoss!.Value, 6);

        // Hit TP1 -> partial close 50% without a duplicate BE ModifySl
        DateTime tp1Utc = entryCloseUtc.AddMinutes(2);
        coordinator.ProcessTickOrTimer(tp1Utc, new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100420.0,
            FreeMargin = 100000.0,
            Bid = expectedTp1 + 0.10,
            Ask = expectedTp1 + 0.35,
            IsMarketOpen = true
        }, spec);
        Assert.True(coordinator.ActivePosition!.Tp1Hit);
        Assert.Single(gateway.Calls, c => c.Kind == "ClosePartial");
        Assert.Single(gateway.Calls, c => c.Kind == "ModifySl");

        // Form a higher confirmed M5 Bottom Fractal at 2637.5 -> ConfirmedFractal trails SL upward above BE
        DateTime nextOpen = confirmBar.TimeUtc.AddMinutes(5);
        var trailBars = new[]
        {
            new BarData(nextOpen,                    2639.0, 2642.0, 2639.0, 2641.0),
            new BarData(nextOpen.AddMinutes(5),      2641.0, 2642.0, 2638.5, 2639.0),
            new BarData(nextOpen.AddMinutes(10),     2639.0, 2640.0, 2637.5, 2639.5), // higher bottom pivot = 2637.5
            new BarData(nextOpen.AddMinutes(15),     2639.5, 2643.5, 2638.5, 2643.0),
            new BarData(nextOpen.AddMinutes(20),     2643.0, 2645.5, 2642.0, 2645.0)  // confirms bottom at 2637.5
        };
        foreach (BarData tb in trailBars)
        {
            coordinator.ProcessClosedM5Bar(tb, tb.TimeUtc.AddMinutes(5), new MarketAccountState
            {
                Balance = 100420.0,
                Equity = 100850.0,
                FreeMargin = 100000.0,
                Bid = 2645.0,
                Ask = 2645.25,
                IsMarketOpen = true
            }, spec);
        }

        IndicatorState latestM5 = coordinator.M5Tracker.Current!;
        double expectedFractalTrail = BarFeedHelper.NormalizeStopLoss(1, 2637.5 - latestM5.Atr * cfg.SlBufferAtr, spec.TickSize);
        Assert.Equal(expectedFractalTrail, coordinator.ActivePosition!.CurrentStopLoss, 6);

        // Close at TP2 and check audit metadata fields
        DateTime tp2Utc = nextOpen.AddMinutes(26);
        gateway.SynchronousCloseUtc = tp2Utc;
        coordinator.ProcessTickOrTimer(tp2Utc, new MarketAccountState
        {
            Balance = 100420.0,
            Equity = 101100.0,
            FreeMargin = 100000.0,
            Bid = expectedTp2 + 0.15,
            Ask = expectedTp2 + 0.40,
            IsMarketOpen = true
        }, spec);
        Assert.Null(coordinator.ActivePositionId);

        FtmoRunSummary summary = coordinator.Audit.BuildSummary(tp2Utc, "XAUUSD", "M5", 101100.0, 101100.0, 1, 0);
        Assert.Equal("FractalPullback", summary.EntryMode);
        Assert.Equal("SwingHighLow", summary.TargetSlMode);
        Assert.Equal("FastMediumBias", summary.M15Mode);
        Assert.True(summary.RawSignalCount >= 1);
        Assert.Equal(1, summary.TotalTradesClosed);
        Assert.Equal(1100.0, summary.NetProfit, 2);
    }

    [Fact]
    public void V2RunAuditNormalizesStructuralRejectionReasons()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo();
        var audit = new FtmoRunAudit(cfg);

        audit.RecordRejection("Structural SL 1.50 below min ATR threshold");
        audit.RecordRejection("Structural SL 1.80 below min ATR threshold");
        audit.RecordRejection("Structural SL 14.50 exceeds max ATR threshold");
        audit.RecordRejection("Nearest swing target 0.85R below min 1.20R");
        audit.RecordRejection("Nearest M15 swing target 1.05R below min 1.20R");

        FtmoRunSummary summary = audit.BuildSummary(
            new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc),
            "XAUUSD", "M5", 100000.0, 100000.0, 0, 0);

        Assert.Equal(2, summary.RejectionCounts["Structural SL below min ATR threshold"]);
        Assert.Equal(1, summary.RejectionCounts["Structural SL exceeds max ATR threshold"]);
        Assert.Equal(1, summary.RejectionCounts["Nearest swing target below min R:R"]);
        Assert.Equal(1, summary.RejectionCounts["Nearest M15 swing target below min R:R"]);
        Assert.Equal("FractalPullback", summary.EntryMode);
        Assert.Equal("SwingHighLow", summary.TargetSlMode);
    }

    [Fact]
    public void PositionCommentMetadataRoundTripsDisabledTargetsAndCoordinatorSendsNullBrokerTp2()
    {
        var disabledMeta = new PositionCommentMetadata
        {
            InitialStopLoss = 4085.25,
            TakeProfit1 = double.NaN,
            TakeProfit2 = double.NaN,
            InitialVolumeUnits = 15
        };
        string encoded = disabledMeta.Encode();
        Assert.Contains("TP1=0|TP2=0", encoded, StringComparison.Ordinal);
        Assert.True(PositionCommentMetadata.TryParse(encoded, out PositionCommentMetadata decoded));
        Assert.Equal(4085.25, decoded.InitialStopLoss, 6);
        Assert.True(double.IsNaN(decoded.TakeProfit1));
        Assert.True(double.IsNaN(decoded.TakeProfit2));
        Assert.Equal(15, decoded.InitialVolumeUnits, 6);
        Assert.False(PositionCommentMetadata.TryParse("SL=4085.25|TP1=-1|TP2=0|V0=15", out _));
        Assert.False(PositionCommentMetadata.TryParse("SL=4085.25|V0=15", out _));

        // Friday 2026-11-20 19:00 UTC signal (prior to weekend flatten 20:00Z)
        DateTime signalCloseUtc = new DateTime(2026, 11, 20, 19, 0, 0, DateTimeKind.Utc);
        (List<BarData> h1, _, List<BarData> m5Hist, BarData[] warmupTriggers, BarData recoveryBar) =
            BuildAlignedLongPullbackScenario(signalCloseUtc);

        StrategyConfig cfg = CreateFastTestConfig();
        cfg.M15Mode = M15AlignmentMode.Off;
        cfg.EnableTp1Partial = false;
        cfg.EnableHardTp2 = false;
        cfg.TrailAfterTp1Only = true;
        cfg.TrailMode = TrailingStopMode.FastEma;
        cfg.SessionStartUtc = TimeSpan.FromHours(0);
        cfg.SessionEndUtc = TimeSpan.FromHours(20);
        cfg.ForceFlattenUtc = null;
        cfg.EnableWeekendFlatten = true;
        cfg.WeekendFlattenUtc = TimeSpan.FromHours(20);

        var gateway = new FakeExecutionGateway();
        var coordinator = new FtmoBotCoordinator(cfg, gateway);
        gateway.CoordinatorToNotify = coordinator;
        gateway.SynchronousCloseOnFull = true;
        BrokerSymbolSpec spec = CreateXauUsdSpec();

        coordinator.SeedHistory(m5Hist, null, h1);
        foreach (BarData b in warmupTriggers)
        {
            coordinator.ProcessClosedM5Bar(b, b.TimeUtc.AddMinutes(5), new MarketAccountState
            {
                Balance = 100000.0,
                Equity = 100000.0,
                FreeMargin = 100000.0,
                Bid = b.Close,
                Ask = b.Close + 0.25,
                IsMarketOpen = true
            }, spec);
        }

        coordinator.ProcessClosedM5Bar(recoveryBar, signalCloseUtc, new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100000.0,
            FreeMargin = 100000.0,
            Bid = recoveryBar.Close,
            Ask = recoveryBar.Close + 0.25,
            IsMarketOpen = true
        }, spec);

        Assert.NotNull(coordinator.ActivePositionId);
        Assert.True(double.IsNaN(coordinator.ActivePosition!.TakeProfit1));
        Assert.True(double.IsNaN(coordinator.ActivePosition.TakeProfit2));
        var openCall = Assert.Single(gateway.Calls, c => c.Kind == "Open");
        Assert.Null(openCall.TakeProfit);

        // Rising bar pushes FastEma trail higher -> ModifySl must receive TakeProfit == null (never NaN)
        DateTime nextClose = signalCloseUtc.AddMinutes(5);
        var surgeBar = new BarData(signalCloseUtc, 2653.5, 2662.0, 2653.0, 2661.0);
        coordinator.ProcessClosedM5Bar(surgeBar, nextClose, new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100400.0,
            FreeMargin = 100000.0,
            Bid = 2661.0,
            Ask = 2661.25,
            IsMarketOpen = true
        }, spec);

        var modCalls = gateway.Calls.FindAll(c => c.Kind == "ModifySl");
        Assert.NotEmpty(modCalls);
        Assert.All(modCalls, m => Assert.Null(m.TakeProfit));
        Assert.DoesNotContain(gateway.Calls, c => c.Kind == "ClosePartial");

        // Friday 20:00Z triggers weekend flatten
        DateTime fri2000 = new DateTime(2026, 11, 20, 20, 0, 0, DateTimeKind.Utc);
        gateway.SynchronousCloseUtc = fri2000;
        coordinator.ProcessTickOrTimer(fri2000, new MarketAccountState
        {
            Balance = 100000.0,
            Equity = 100400.0,
            FreeMargin = 100000.0,
            Bid = 2660.0,
            Ask = 2660.25,
            IsMarketOpen = true
        }, spec);

        Assert.Null(coordinator.ActivePositionId);
        var closeCall = Assert.Single(gateway.Calls, c => c.Kind == "CloseFull");
        Assert.Equal("Weekend flatten time reached", closeCall.Reason);
    }
}
