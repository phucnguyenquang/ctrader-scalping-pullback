using System;
using System.Collections.Generic;
using cAlgo.Indicators;
using cAlgo.Strategies;
using Xunit;

public class StrategyTests
{
    private static IndicatorState MakeState(
        int barIndex = 650,
        int trend = 1,
        int arrow = 1,
        double rawOpen = 2650.0,
        double rawHigh = 2655.0,
        double rawLow = 2649.0,
        double rawClose = 2654.0,
        double pacHigh = 2653.0,
        double pacLow = 2648.0,
        double pacClose = 2650.5,
        double fastEma = 2645.0,
        double mediumEma = 2635.0,
        double slowEma = 2620.0,
        double atr = 4.0,
        double lastBottom = 2647.5,
        double lastTop = 2656.0,
        int lastBottomBarIndex = -1,
        int lastTopBarIndex = -1)
    {
        return new IndicatorState
        {
            BarIndex = barIndex,
            TimeUtc = new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc),
            RawOpen = rawOpen,
            RawHigh = rawHigh,
            RawLow = rawLow,
            RawClose = rawClose,
            CalcOpen = rawOpen,
            CalcHigh = rawHigh,
            CalcLow = rawLow,
            CalcClose = rawClose,
            PacHigh = pacHigh,
            PacLow = pacLow,
            PacClose = pacClose,
            FastEma = fastEma,
            MediumEma = mediumEma,
            SlowEma = slowEma,
            Atr = atr,
            Trend = trend,
            Trade = arrow,
            ArrowDirection = arrow,
            LastFractalBottom = lastBottom,
            LastFractalTop = lastTop,
            LastFractalBottomBarIndex = lastBottomBarIndex,
            LastFractalTopBarIndex = lastTopBarIndex
        };
    }

    [Fact]
    public void PresetUsesConfirmedXauUsdM5VietnamSessionAndHaSettings()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo();
        cfg.Validate();

        Assert.Equal(EntrySignalMode.FractalPullback, cfg.EntryMode);
        Assert.Equal(TargetSlMode.SwingHighLow, cfg.TargetSlMode);
        Assert.True(cfg.UseHaCandles);
        Assert.Equal(0.50, cfg.BaseRiskPercent);
        Assert.Equal(250, cfg.MinPrimaryWarmupBars);
        Assert.Equal(M15AlignmentMode.FastMediumBias, cfg.M15Mode);
        Assert.Equal(H1AlignmentMode.Off, cfg.H1Mode);
        Assert.False(cfg.RequireSlowEmaFilter);
        Assert.False(cfg.RequireDirectionalRawCandle);
        Assert.True(cfg.RequirePullbackToPac);
        Assert.Equal(0.50, cfg.MaxPivotBelowMediumEmaAtr);
        Assert.Equal(0.20, cfg.MinEmaGapAtr);
        Assert.Equal(TimeSpan.FromHours(2), cfg.SessionStartUtc);
        Assert.Equal(TimeSpan.FromHours(10), cfg.SessionEndUtc);
        Assert.Equal(TimeSpan.FromHours(12), cfg.ForceFlattenUtc);
        Assert.Equal(20, cfg.MaxFractalAgeBars);
        Assert.Equal(0.20, cfg.SlBufferAtr);
        Assert.Equal(0.60, cfg.MinSlAtr);
        Assert.Equal(2.80, cfg.MaxSlAtr);
        Assert.Equal(0.10, cfg.TpBufferAtr);
        Assert.Equal(1.00, cfg.MinTp1R);
        Assert.Equal(1.60, cfg.MaxTp1R);
        Assert.Equal(1.25, cfg.Tp1R);
        Assert.Equal(1.00, cfg.BreakevenTriggerR);
        Assert.Equal(2.00, cfg.MinTp2R);
        Assert.Equal(4.00, cfg.MaxTp2R);
        Assert.Equal(TrailingStopMode.ConfirmedFractal, cfg.TrailMode);

        StrategyConfig v1 = StrategyConfig.CreateXauUsdM5FtmoV1Legacy();
        v1.Validate();
        Assert.Equal(EntrySignalMode.PacRecoveryArrow, v1.EntryMode);
        Assert.Equal(TargetSlMode.FixedR, v1.TargetSlMode);
        Assert.Equal(600, v1.MinPrimaryWarmupBars);
        Assert.Equal(M15AlignmentMode.StrictTrend, v1.M15Mode);
        Assert.Equal(H1AlignmentMode.FastMediumBias, v1.H1Mode);
        Assert.True(v1.RequireSlowEmaFilter);
        Assert.True(v1.RequireDirectionalRawCandle);
        Assert.Equal(0.25, v1.MinEmaGapAtr);
        Assert.Equal(0.25, v1.SlBufferAtr);
        Assert.Equal(1.00, v1.MinSlAtr);
        Assert.Equal(2.50, v1.MaxSlAtr);
        Assert.Equal(1.50, v1.Tp1R);
        Assert.Equal(0.0, v1.BreakevenTriggerR);
        Assert.Equal(TrailingStopMode.PacOppositeBand, v1.TrailMode);

        cfg.InitialAccountBalance = 0;
        Assert.Throws<ArgumentOutOfRangeException>(() => cfg.Validate());
    }

    [Fact]
    public void SessionWindowEnforcesVietnamNineAmToFivePmAndAvoidsUsNews()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo();
        var strategy = new PullbackFtmoStrategy(cfg);

        // 08:59 ICT (01:59 UTC) -> outside
        Assert.False(strategy.IsWithinTradingSession(new DateTime(2026, 11, 16, 1, 59, 0, DateTimeKind.Utc)));
        // 09:00 ICT (02:00 UTC) -> inside
        Assert.True(strategy.IsWithinTradingSession(new DateTime(2026, 11, 16, 2, 0, 0, DateTimeKind.Utc)));
        // 16:55 ICT (09:55 UTC) -> inside
        Assert.True(strategy.IsWithinTradingSession(new DateTime(2026, 11, 16, 9, 55, 0, DateTimeKind.Utc)));
        // 17:00 ICT (10:00 UTC) -> outside (stops before US session)
        Assert.False(strategy.IsWithinTradingSession(new DateTime(2026, 11, 16, 10, 0, 0, DateTimeKind.Utc)));
        // 20:30 ICT (13:30 UTC US CPI/NFP window) -> outside
        Assert.False(strategy.IsWithinTradingSession(new DateTime(2026, 11, 16, 13, 30, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void IndicatorTrackerMatchesScalpingMathOnTrendingPullbackSeries()
    {
        var cfg = new StrategyConfig
        {
            HiLoLen = 5,
            FastEmaLength = 8,
            MediumEmaLength = 15,
            SlowEmaLength = 30,
            Lookback = 3,
            UseHaCandles = true,
            AtrLength = 14
        };
        var tracker = new IndicatorTracker(cfg);
        var bars = new List<BarData>();
        DateTime start = new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc);

        for (int i = 0; i < 40; i++)
        {
            double basePrice = 2600.0 + i * 1.2;
            bars.Add(new BarData(start.AddMinutes(i * 5), basePrice, basePrice + 1.5, basePrice - 0.5, basePrice + 1.0));
        }
        // Shallow pullback into PAC followed by recovery candle
        bars.Add(new BarData(start.AddMinutes(40 * 5), 2648.0, 2648.5, 2641.0, 2641.5));
        bars.Add(new BarData(start.AddMinutes(41 * 5), 2641.5, 2642.0, 2639.0, 2640.0));
        bars.Add(new BarData(start.AddMinutes(42 * 5), 2640.0, 2652.0, 2639.8, 2651.5));

        double haOpen = double.NaN;
        double haClose = double.NaN;
        double pacHigh = double.NaN;
        double pacLow = double.NaN;
        double pacClose = double.NaN;
        double fast = double.NaN;
        double med = double.NaN;
        int sinceBelow = -1;
        int trade = 0;
        IndicatorState latest = null;
        int expectedArrow = 0;

        for (int i = 0; i < bars.Count; i++)
        {
            BarData b = bars[i];
            latest = tracker.Update(b);

            double prevHaClose = haClose;
            haClose = ScalpingMath.HaClose(b.Open, b.High, b.Low, b.Close);
            haOpen = i == 0 ? ScalpingMath.FirstHaOpen(b.Open, b.Close) : ScalpingMath.HaOpen(haOpen, prevHaClose);
            double cHigh = Math.Max(b.High, Math.Max(haOpen, haClose));
            double cLow = Math.Min(b.Low, Math.Min(haOpen, haClose));

            fast = ScalpingMath.Ema(fast, haClose, cfg.FastEmaLength);
            med = ScalpingMath.Ema(med, haClose, cfg.MediumEmaLength);
            pacHigh = ScalpingMath.Ema(pacHigh, cHigh, cfg.HiLoLen);
            pacLow = ScalpingMath.Ema(pacLow, cLow, cfg.HiLoLen);
            pacClose = ScalpingMath.Ema(pacClose, haClose, cfg.HiLoLen);

            int trend = ScalpingMath.Trend(fast, med, pacHigh, pacLow);
            sinceBelow = ScalpingMath.BarsSince(haClose < pacClose, sinceBelow);
            bool buy = trend == 1 && ScalpingMath.PacExitUp(haOpen, haClose, pacHigh, sinceBelow, cfg.Lookback);
            int prevTrade = trade;
            trade = ScalpingMath.AdvanceTrade(prevTrade, haClose, pacClose, buy, false);
            expectedArrow = ScalpingMath.ArrowDirection(prevTrade, trade);
        }

        Assert.NotNull(latest);
        Assert.Equal(pacHigh, latest.PacHigh, 10);
        Assert.Equal(pacLow, latest.PacLow, 10);
        Assert.Equal(pacClose, latest.PacClose, 10);
        Assert.Equal(fast, latest.FastEma, 10);
        Assert.Equal(med, latest.MediumEma, 10);
        Assert.Equal(expectedArrow, latest.ArrowDirection);
        Assert.True(latest.Atr > 0);
    }

    [Fact]
    public void EntryGateEnforcesHtfSpreadExtensionMacroAndClampedStructuralSl()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5FtmoV1Legacy();
        var strategy = new PullbackFtmoStrategy(cfg);
        var risk = new FtmoRiskManager(cfg);
        DateTime ictMorning = new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc); // 11:00 ICT

        IndicatorState m5 = MakeState();
        IndicatorState m15 = MakeState(barIndex: 250, trend: 1);
        IndicatorState h1 = MakeState(barIndex: 250, trend: 1);

        // 1. Valid entry
        EntryDecision ok = strategy.EvaluateClosedBar(m5, m15, h1, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(ok.ShouldEnter);
        Assert.Equal(1, ok.Direction);
        Assert.Equal(0.50, ok.RiskPercent);
        // Anchor = min(2647.5, 2648.0) = 2647.5; buffer = 0.25*4 = 1.0 -> SL 2646.5 -> dist 7.8 (within [4.0, 10.0])
        Assert.Equal(2646.5, ok.StopLoss, 6);
        Assert.Equal(2654.3 + 7.8 * 1.5, ok.TakeProfit1, 6);
        Assert.Equal(2654.3 + 7.8 * 3.0, ok.TakeProfit2, 6);

        // 2. Misaligned H1 bias rejects under default FastMediumBias; StrictTrend rejects H1 yellow
        IndicatorState h1BearBias = MakeState(barIndex: 250, trend: 0, fastEma: 2630.0, mediumEma: 2640.0);
        EntryDecision h1BiasBlocked = strategy.EvaluateClosedBar(m5, m15, h1BearBias, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(h1BiasBlocked.ShouldEnter);

        StrategyConfig strictCfg = StrategyConfig.CreateXauUsdM5FtmoV1Legacy();
        strictCfg.H1Mode = H1AlignmentMode.StrictTrend;
        var strictStrategy = new PullbackFtmoStrategy(strictCfg);
        IndicatorState h1Yellow = MakeState(barIndex: 250, trend: 0, fastEma: 2645.0, mediumEma: 2635.0);
        EntryDecision h1StrictBlocked = strictStrategy.EvaluateClosedBar(m5, m15, h1Yellow, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(h1StrictBlocked.ShouldEnter);

        // 3. Misaligned M15 rejects
        IndicatorState m15Bear = MakeState(barIndex: 250, trend: -1);
        EntryDecision m15Blocked = strategy.EvaluateClosedBar(m5, m15Bear, h1, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(m15Blocked.ShouldEnter);

        // 4. Slow EMA 600 macro filter rejects
        IndicatorState belowSlow = MakeState(slowEma: 2660.0);
        EntryDecision macroBlocked = strategy.EvaluateClosedBar(belowSlow, m15, h1, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(macroBlocked.ShouldEnter);

        // 5. Wide spread or corrupt quote rejects
        EntryDecision spreadBlocked = strategy.EvaluateClosedBar(m5, m15, h1, risk, ictMorning, 100000, 100000, 2654.0, 2654.8, false, -1);
        Assert.False(spreadBlocked.ShouldEnter);
        EntryDecision badQuote = strategy.EvaluateClosedBar(m5, m15, h1, risk, ictMorning, 100000, 100000, 2654.5, 2654.2, false, -1);
        Assert.False(badQuote.ShouldEnter);
        EntryDecision zeroQuote = strategy.EvaluateClosedBar(m5, m15, h1, risk, ictMorning, 100000, 100000, 0.0, 2654.2, false, -1);
        Assert.False(zeroQuote.ShouldEnter);

        // 6. Overextended price from PAC Close rejects (> 1.8 * 4.0 = 7.2)
        IndicatorState extended = MakeState(rawClose: 2659.0, pacClose: 2650.0);
        EntryDecision extBlocked = strategy.EvaluateClosedBar(extended, m15, h1, risk, ictMorning, 100000, 100000, 2659.0, 2659.3, false, -1);
        Assert.False(extBlocked.ShouldEnter);

        // 7. Distant fresh fractal gets clamped to MaxSlAtr (2.5 * 4.0 = 10.0)
        IndicatorState deepBottom = MakeState(lastBottom: 2620.0, lastBottomBarIndex: 645);
        EntryDecision clamped = strategy.EvaluateClosedBar(deepBottom, m15, h1, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(clamped.ShouldEnter);
        Assert.Equal(2654.3 - 10.0, clamped.StopLoss, 6);

        // 8. Stale fractal (> 20 bars old) falls back to PacLow (2648.0 - 1.0 = 2647.0)
        IndicatorState staleBottom = MakeState(lastBottom: 2645.0, lastBottomBarIndex: 600);
        EntryDecision fallbackSl = strategy.EvaluateClosedBar(staleBottom, m15, h1, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(fallbackSl.ShouldEnter);
        Assert.Equal(2647.0, fallbackSl.StopLoss, 6);
    }

    [Fact]
    public void PositionManagementHandlesTp1BreakevenMonotonicPacTrailAndTrendFlip()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5FtmoV1Legacy();
        var strategy = new PullbackFtmoStrategy(cfg);

        var pos = new OpenPositionState
        {
            Direction = 1,
            EntryPrice = 2654.0,
            InitialStopLoss = 2646.0, // R = 8.0
            CurrentStopLoss = 2646.0,
            TakeProfit1 = 2666.0,     // +1.5R
            TakeProfit2 = 2678.0,     // +3.0R
            Tp1Hit = false,
            EntryBarIndex = 650
        };

        // 1. TP1 reached -> partial close 50% + move SL to BE + 0.05R (2654.4)
        IndicatorState m5 = MakeState(trend: 1, pacLow: 2652.0, atr: 4.0);
        PositionAction tp1Action = strategy.ManageOpenPosition(pos, m5, 2666.5);
        Assert.Equal(PositionActionType.TakePartialAndBreakeven, tp1Action.Action);
        Assert.Equal(0.50, tp1Action.CloseFraction);
        Assert.Equal(2654.4, tp1Action.NewStopLoss, 6);

        // 2. Runner active: PAC Low - 0.25*ATR = 2658.0 - 1.0 = 2657.0 > 2654.4 -> trail SL up
        var runner = new OpenPositionState
        {
            Direction = 1,
            EntryPrice = 2654.0,
            InitialStopLoss = 2646.0,
            CurrentStopLoss = tp1Action.NewStopLoss,
            TakeProfit1 = 2666.0,
            TakeProfit2 = 2678.0,
            Tp1Hit = true,
            EntryBarIndex = 650
        };
        IndicatorState higherPac = MakeState(trend: 1, pacLow: 2658.0, atr: 4.0);
        PositionAction trailUp = strategy.ManageOpenPosition(runner, higherPac, 2668.0);
        Assert.Equal(PositionActionType.UpdateStopLoss, trailUp.Action);
        Assert.Equal(2657.0, trailUp.NewStopLoss, 6);

        // 3. PAC dips lower -> SL never loosens
        var trailedRunner = new OpenPositionState
        {
            Direction = 1,
            EntryPrice = 2654.0,
            InitialStopLoss = 2646.0,
            CurrentStopLoss = 2657.0,
            TakeProfit1 = 2666.0,
            TakeProfit2 = 2678.0,
            Tp1Hit = true,
            EntryBarIndex = 650
        };
        IndicatorState lowerPac = MakeState(trend: 1, pacLow: 2655.0, atr: 4.0);
        PositionAction noLoosen = strategy.ManageOpenPosition(trailedRunner, lowerPac, 2665.0);
        Assert.Equal(PositionActionType.Hold, noLoosen.Action);

        // 4. Opposite trend flip closes runner
        IndicatorState flipped = MakeState(trend: -1);
        PositionAction flipExit = strategy.ManageOpenPosition(trailedRunner, flipped, 2662.0);
        Assert.Equal(PositionActionType.CloseFull, flipExit.Action);
    }

    [Fact]
    public void FtmoRiskManagerEnforcesDailyLossOverallDrawdownThrottleProfitLockAndPragueReset()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo(FtmoChallengeStep.Step1, 100000.0);
        var risk = new FtmoRiskManager(cfg);

        DateTime day1 = new DateTime(2026, 11, 16, 3, 0, 0, DateTimeKind.Utc);
        Assert.True(risk.CanOpenNewTrade(day1, 100000, 100000, out _));
        Assert.Equal(0.50, risk.GetEffectiveRiskPercent(100000));

        // Drawdown >= 3.0% throttles risk from 0.50% to 0.25%
        Assert.Equal(0.25, risk.GetEffectiveRiskPercent(96900));

        // Daily loss -2.5% blocks new entries; -3.5% triggers emergency flatten
        Assert.False(risk.CanOpenNewTrade(day1.AddHours(1), 97500, 97500, out _));
        Assert.True(risk.ShouldEmergencyFlatten(day1.AddHours(1), 96500, out _));

        // Next Prague day (23:00 UTC in CET winter = 00:00 Prague) resets daily loss from new equity
        DateTime day2 = new DateTime(2026, 11, 16, 23, 5, 0, DateTimeKind.Utc);
        Assert.True(risk.CanOpenNewTrade(day2, 97500, 97500, out _));
        Assert.Equal(97500, risk.DayStartEquity);

        // 2 consecutive losses pause for the rest of day 2
        risk.RecordTradeOpened();
        risk.RecordTradeClosed(-500);
        risk.RecordTradeOpened();
        risk.RecordTradeClosed(-500);
        Assert.False(risk.CanOpenNewTrade(day2.AddHours(4), 96500, 96500, out _));

        // Next day resets consecutive losses; +2.0% daily profit lock stops overtrading
        DateTime day3 = new DateTime(2026, 11, 18, 3, 0, 0, DateTimeKind.Utc);
        Assert.True(risk.CanOpenNewTrade(day3, 96500, 96500, out _));
        Assert.False(risk.CanOpenNewTrade(day3.AddHours(2), 98500, 98500, out _));

        // Overall drawdown -6.5% blocks trading
        Assert.False(risk.CanOpenNewTrade(day3.AddHours(3), 93500, 93500, out _));
    }

    [Fact]
    public void FtmoRiskManagerStopsAtChallengeTargetAndComputesVolumeCorrectly()
    {
        StrategyConfig step1 = StrategyConfig.CreateXauUsdM5Ftmo(FtmoChallengeStep.Step1, 100000.0);
        var risk1 = new FtmoRiskManager(step1);
        DateTime t = new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc);

        // Step 1 target is 10.0% + 0.10% buffer = 10.10%
        Assert.True(risk1.CanOpenNewTrade(t, 109900, 109900, out _));
        Assert.False(risk1.CanOpenNewTrade(t, 110100, 110100, out _));

        // Step 2 target is 5.0% + 0.10% buffer = 5.10%
        StrategyConfig step2 = StrategyConfig.CreateXauUsdM5Ftmo(FtmoChallengeStep.Step2, 100000.0);
        var risk2 = new FtmoRiskManager(step2);
        Assert.True(risk2.CanOpenNewTrade(t, 104900, 104900, out _));
        Assert.False(risk2.CanOpenNewTrade(t, 105100, 105100, out _));

        // Volume sizing: $100k * 0.50% = $500 risk; SL = $5.00; tickSize=0.01, tickVal=0.01 -> $5 loss/unit -> 100 units (1.00 lot)
        double units = risk1.CalculateVolumeInUnits(
            currentBalance: 100000.0,
            currentEquity: 100000.0,
            slDistancePrice: 5.0,
            tickSize: 0.01,
            tickValuePerUnit: 0.01,
            volumeStep: 1.0,
            minVolume: 1.0,
            maxVolume: 10000.0);
        Assert.Equal(100.0, units);

        // Partial close sizing: splittable vs minimum-volume position
        Assert.Equal(50.0, risk1.CalculatePartialCloseVolume(100.0, 0.50, 1.0, 1.0));
        Assert.Equal(0.0, risk1.CalculatePartialCloseVolume(1.0, 0.50, 1.0, 1.0));
        Assert.Equal(0.0, risk1.CalculatePartialCloseVolume(2.0, 0.50, 1.0, 2.0));

        // TradingDaysCount tracks distinct Prague calendar days
        risk1.RecordTradeOpened(t);
        risk1.RecordTradeOpened(t.AddHours(2));
        Assert.Equal(1, risk1.TradingDaysCount);
        risk1.RecordTradeOpened(t.AddDays(1));
        Assert.Equal(2, risk1.TradingDaysCount);
    }

    [Fact]
    public void ShortSideEntryClampingTp1TrailingAndNewsFlattenBehaveSymmetrically()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5FtmoV1Legacy();
        var strategy = new PullbackFtmoStrategy(cfg);
        var risk = new FtmoRiskManager(cfg);
        DateTime ictMorning = new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc);

        IndicatorState m5Short = MakeState(
            trend: -1,
            arrow: -1,
            rawOpen: 2630.0,
            rawHigh: 2631.0,
            rawLow: 2625.0,
            rawClose: 2626.0,
            pacHigh: 2632.0,
            pacLow: 2627.0,
            pacClose: 2629.5,
            fastEma: 2638.0,
            mediumEma: 2648.0,
            slowEma: 2660.0,
            atr: 4.0,
            lastTop: 2627.0,
            lastTopBarIndex: 646);
        IndicatorState m15Bear = MakeState(barIndex: 250, trend: -1);
        IndicatorState h1Bear = MakeState(barIndex: 250, trend: -1, fastEma: 2635.0, mediumEma: 2645.0);

        // Tight fractal top gets clamped up to MinSlAtr (1.0 * 4.0 = 4.0)
        // Raw anchor = max(2627.0, 2632.0) = 2632.0; + 1.0 = 2633.0 -> dist 7.0 -> wait: 7.0 > 4.0, test MinSlAtr separately below
        EntryDecision shortOk = strategy.EvaluateClosedBar(m5Short, m15Bear, h1Bear, risk, ictMorning, 100000, 100000, 2626.0, 2626.3, false, -1);
        Assert.True(shortOk.ShouldEnter);
        Assert.Equal(-1, shortOk.Direction);
        Assert.Equal(2633.0, shortOk.StopLoss, 6);
        Assert.Equal(2626.0 - 7.0 * 1.5, shortOk.TakeProfit1, 6);
        Assert.Equal(2626.0 - 7.0 * 3.0, shortOk.TakeProfit2, 6);

        // MinSlAtr clamping when PAC High + buffer is too close (< 4.0)
        IndicatorState tightPacShort = MakeState(
            trend: -1,
            arrow: -1,
            rawOpen: 2630.0,
            rawHigh: 2630.5,
            rawLow: 2625.0,
            rawClose: 2626.0,
            pacHigh: 2627.0,
            pacLow: 2624.0,
            pacClose: 2626.0,
            fastEma: 2638.0,
            mediumEma: 2648.0,
            slowEma: 2660.0,
            atr: 4.0,
            lastTop: 2626.5,
            lastTopBarIndex: 646);
        EntryDecision minClamped = strategy.EvaluateClosedBar(tightPacShort, m15Bear, h1Bear, risk, ictMorning, 100000, 100000, 2626.0, 2626.3, false, -1);
        Assert.True(minClamped.ShouldEnter);
        Assert.Equal(2626.0 + 4.0, minClamped.StopLoss, 6);

        var shortPos = new OpenPositionState
        {
            Direction = -1,
            EntryPrice = 2626.0,
            InitialStopLoss = 2633.0,
            CurrentStopLoss = 2633.0,
            TakeProfit1 = 2615.5,
            TakeProfit2 = 2605.0,
            Tp1Hit = false,
            EntryBarIndex = 650
        };

        // Spike past TP2 before TP1 closes 100% immediately
        PositionAction tp2Spike = strategy.ManageOpenPosition(shortPos, m5Short, 2604.5, ictMorning);
        Assert.Equal(PositionActionType.CloseFull, tp2Spike.Action);
        Assert.Equal(1.0, tp2Spike.CloseFraction);

        // TP1 hit moves Short SL to BE - 0.05R (2626.0 - 0.35 = 2625.65)
        PositionAction shortTp1 = strategy.ManageOpenPosition(shortPos, m5Short, 2615.0, ictMorning);
        Assert.Equal(PositionActionType.TakePartialAndBreakeven, shortTp1.Action);
        Assert.Equal(2625.65, shortTp1.NewStopLoss, 6);

        // Runner trails downward monotonically with PAC High + 0.25 * ATR
        var shortRunner = new OpenPositionState
        {
            Direction = -1,
            EntryPrice = 2626.0,
            InitialStopLoss = 2633.0,
            CurrentStopLoss = shortTp1.NewStopLoss,
            TakeProfit1 = 2615.5,
            TakeProfit2 = 2605.0,
            Tp1Hit = true,
            EntryBarIndex = 650
        };
        IndicatorState lowerPacShort = MakeState(trend: -1, pacHigh: 2620.0, atr: 4.0);
        PositionAction trailDown = strategy.ManageOpenPosition(shortRunner, lowerPacShort, 2614.0, ictMorning.AddHours(7)); // 11:00 UTC < 12:00 flatten
        Assert.Equal(PositionActionType.UpdateStopLoss, trailDown.Action);
        Assert.Equal(2621.0, trailDown.NewStopLoss, 6);

        // Pre-US-news ForceFlattenUtc at 12:00 UTC (19:00 ICT) closes runner
        PositionAction newsFlatten = strategy.ManageOpenPosition(shortRunner, lowerPacShort, 2614.0, new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal(PositionActionType.CloseFull, newsFlatten.Action);

        // Opposite M5 trend flip closes Short runner
        IndicatorState bullFlip = MakeState(trend: 1);
        PositionAction flipExit = strategy.ManageOpenPosition(shortRunner, bullFlip, 2618.0, ictMorning);
        Assert.Equal(PositionActionType.CloseFull, flipExit.Action);
    }

    [Fact]
    public void IndicatorTrackerRecordsConfirmedFractalSnapshotsAndRollingSwingHistory()
    {
        var cfg = new StrategyConfig
        {
            HiLoLen = 5,
            FastEmaLength = 8,
            MediumEmaLength = 15,
            SlowEmaLength = 30,
            AtrLength = 14
        };
        var tracker = new IndicatorTracker(cfg);
        DateTime start = new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc);
        var states = new List<IndicatorState>();

        // Feed 25 oscillating 6-bar cycles (25 * 6 = 150 bars -> > 20 top and > 20 bottom fractals)
        for (int i = 0; i < 150; i++)
        {
            int phase = i % 6;
            double offset = phase switch
            {
                0 => 0.0,
                1 => 2.0,
                2 => 5.0,  // swing top pivot
                3 => 2.5,
                4 => 0.5,
                _ => -3.0  // swing bottom pivot
            };
            double open = 2600.0 + i * 0.1 + offset;
            double high = open + (phase == 2 ? 3.0 : 1.0);
            double low = open - (phase == 5 ? 3.0 : 1.0);
            double close = open + (phase < 3 ? 0.6 : -0.6);
            states.Add(tracker.Update(new BarData(start.AddMinutes(i * 5), open, high, low, close)));
        }

        // First top fractal occurs at pivot index 2 (phase=2), confirmed on bar index 4
        IndicatorState topConfirm = states[4];
        IndicatorState topPivot = states[2];
        Assert.True(topConfirm.NewTopFractalConfirmed);
        Assert.Equal(2, topConfirm.ConfirmedTopPivotBarIndex);
        Assert.Equal(topPivot.RawHigh, topConfirm.ConfirmedTopPivotPrice, 10);
        Assert.Equal(topPivot.PacHigh, topConfirm.ConfirmedTopPivotPacHigh, 10);
        Assert.Equal(topPivot.PacLow, topConfirm.ConfirmedTopPivotPacLow, 10);
        Assert.Equal(topPivot.MediumEma, topConfirm.ConfirmedTopPivotMediumEma, 10);
        Assert.Equal(topPivot.Atr, topConfirm.ConfirmedTopPivotAtr, 10);

        // First bottom fractal occurs at pivot index 5 (phase=5), confirmed on bar index 7
        IndicatorState bottomConfirm = states[7];
        IndicatorState bottomPivot = states[5];
        Assert.True(bottomConfirm.NewBottomFractalConfirmed);
        Assert.Equal(5, bottomConfirm.ConfirmedBottomPivotBarIndex);
        Assert.Equal(bottomPivot.RawLow, bottomConfirm.ConfirmedBottomPivotPrice, 10);
        Assert.Equal(bottomPivot.PacHigh, bottomConfirm.ConfirmedBottomPivotPacHigh, 10);
        Assert.Equal(bottomPivot.PacLow, bottomConfirm.ConfirmedBottomPivotPacLow, 10);
        Assert.Equal(bottomPivot.MediumEma, bottomConfirm.ConfirmedBottomPivotMediumEma, 10);
        Assert.Equal(bottomPivot.Atr, bottomConfirm.ConfirmedBottomPivotAtr, 10);

        // Next non-confirming bar resets New*Confirmed flags
        IndicatorState nonConfirm = states[6];
        Assert.False(nonConfirm.NewTopFractalConfirmed);
        Assert.False(nonConfirm.NewBottomFractalConfirmed);

        // Rolling swing lists retain at most 20 recent swings with oldest evicted
        IndicatorState final = states[^1];
        Assert.Equal(20, final.RecentFractalTops.Count);
        Assert.Equal(20, final.RecentFractalBottoms.Count);
        Assert.True(final.RecentFractalTops[0].BarIndex > 2);
        Assert.True(final.RecentFractalBottoms[0].BarIndex > 5);
    }

    [Fact]
    public void FractalPullbackEntriesEnforceMidTermFilterPullbackZoneAndSwingHighLowTargets()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo();
        var strategy = new PullbackFtmoStrategy(cfg);
        var risk = new FtmoRiskManager(cfg);
        DateTime ictMorning = new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc);

        // Yellow PAC (Trend == 0, PacLow < MediumEma), yet FastEma > MediumEma && PacClose > MediumEma;
        // Confirmation bar p+2 can also be a pause/non-directional candle under v2.1 defaults
        var m5Long = new IndicatorState
        {
            BarIndex = 300,
            TimeUtc = ictMorning,
            RawOpen = 2654.5,
            RawHigh = 2655.0,
            RawLow = 2651.5,
            RawClose = 2654.0,
            PacHigh = 2653.5,
            PacLow = 2647.0,
            PacClose = 2650.5,
            FastEma = 2652.0,
            MediumEma = 2648.0,
            SlowEma = 2670.0, // Below EMA 600 allowed when RequireSlowEmaFilter = false
            Atr = 4.0,
            Trend = 0,
            NewBottomFractalConfirmed = true,
            ConfirmedBottomPivotPrice = 2647.8,
            ConfirmedBottomPivotBarIndex = 298,
            ConfirmedBottomPivotPacHigh = 2651.0,
            ConfirmedBottomPivotPacLow = 2647.5,
            ConfirmedBottomPivotMediumEma = 2648.0,
            ConfirmedBottomPivotAtr = 4.0,
            LastFractalBottom = 2647.8,
            LastFractalBottomBarIndex = 298,
            RecentFractalTops = new[]
            {
                new SwingPoint(280, 2664.4, "HH"), // 2664.4 - 0.4 = 2664.0 -> 9.7 / 7.3 = 1.33R (in [1.00R, 1.60R])
                new SwingPoint(260, 2674.4, "HH")  // 2674.4 - 0.4 = 2674.0 -> 19.7 / 7.3 = 2.70R (in [2.00R, 4.00R])
            }
        };
        var m15Long = new IndicatorState
        {
            BarIndex = 220,
            FastEma = 2655.0,
            MediumEma = 2645.0,
            Trend = 0
        };

        Assert.Equal(1, strategy.GetRawSignalDirection(m5Long));
        Assert.True(strategy.HasRawSignalCandidate(m5Long));

        EntryDecision longOk = strategy.EvaluateClosedBar(m5Long, m15Long, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(longOk.ShouldEnter);
        Assert.Equal(1, longOk.Direction);
        // SL = 2647.8 - 0.20*4.0 = 2647.0; Entry = 2654.3 -> SL dist = 7.3 (1.825 ATR)
        Assert.Equal(2647.0, longOk.StopLoss, 6);
        Assert.Equal(2664.0, longOk.TakeProfit1, 6);
        Assert.Equal(2674.0, longOk.TakeProfit2, 6);

        // Enabling RequireDirectionalRawCandle rejects the pause confirmation bar
        StrategyConfig dirCandleCfg = StrategyConfig.CreateXauUsdM5Ftmo();
        dirCandleCfg.RequireDirectionalRawCandle = true;
        EntryDecision dirRejected = new PullbackFtmoStrategy(dirCandleCfg).EvaluateClosedBar(
            m5Long, m15Long, null, new FtmoRiskManager(dirCandleCfg), ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(dirRejected.ShouldEnter);
        Assert.Equal("Raw M5 candle not directional", dirRejected.Reason);

        // Short fractal pullback with M5 + M15 swing targets
        var m5Short = new IndicatorState
        {
            BarIndex = 300,
            TimeUtc = ictMorning,
            RawOpen = 2645.0,
            RawHigh = 2645.5,
            RawLow = 2641.5,
            RawClose = 2642.0,
            PacHigh = 2646.0,
            PacLow = 2642.5,
            PacClose = 2644.0,
            FastEma = 2644.0,
            MediumEma = 2648.0,
            SlowEma = 2620.0,
            Atr = 4.0,
            Trend = 0,
            NewTopFractalConfirmed = true,
            ConfirmedTopPivotPrice = 2647.2,
            ConfirmedTopPivotBarIndex = 298,
            ConfirmedTopPivotPacHigh = 2646.5,
            ConfirmedTopPivotPacLow = 2643.5,
            ConfirmedTopPivotMediumEma = 2648.0,
            ConfirmedTopPivotAtr = 4.0,
            LastFractalTop = 2647.2,
            LastFractalTopBarIndex = 298,
            RecentFractalBottoms = new[]
            {
                new SwingPoint(285, 2632.6, "LL") // 2632.6 + 0.4 = 2633.0 -> 9.0 / 6.0 = 1.50R (in [1.00R, 1.60R])
            }
        };
        var m15Short = new IndicatorState
        {
            BarIndex = 220,
            FastEma = 2640.0,
            MediumEma = 2650.0,
            RecentFractalBottoms = new[]
            {
                new SwingPoint(205, 2623.6, "LL") // 2623.6 + 0.4 = 2624.0 -> 18.0 / 6.0 = 3.00R
            }
        };

        EntryDecision shortOk = strategy.EvaluateClosedBar(m5Short, m15Short, null, risk, ictMorning, 100000, 100000, 2642.0, 2642.3, false, -1);
        Assert.True(shortOk.ShouldEnter);
        Assert.Equal(-1, shortOk.Direction);
        // SL = 2647.2 + 0.20*4.0 = 2648.0; Entry = 2642.0 -> SL dist = 6.0 (1.50 ATR)
        Assert.Equal(2648.0, shortOk.StopLoss, 6);
        Assert.Equal(2633.0, shortOk.TakeProfit1, 6);
        Assert.Equal(2624.0, shortOk.TakeProfit2, 6);

        // Simultaneous top + bottom confirmation is ambiguous and rejected
        var ambiguous = new IndicatorState
        {
            BarIndex = 300,
            Atr = 4.0,
            FastEma = 2652.0,
            MediumEma = 2648.0,
            PacClose = 2650.5,
            NewTopFractalConfirmed = true,
            NewBottomFractalConfirmed = true
        };
        Assert.Equal(0, strategy.GetRawSignalDirection(ambiguous));
        Assert.True(strategy.HasRawSignalCandidate(ambiguous));
        EntryDecision ambigDecision = strategy.EvaluateClosedBar(ambiguous, m15Long, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(ambigDecision.ShouldEnter);
        Assert.Equal("Ambiguous simultaneous top and bottom fractal", ambigDecision.Reason);

        // Mid-air pullback (pivotLow > pivotPacHigh) rejected
        var midAir = new IndicatorState
        {
            BarIndex = 300,
            RawOpen = 2652.0,
            RawClose = 2654.0,
            PacClose = 2650.5,
            FastEma = 2652.0,
            MediumEma = 2648.0,
            Atr = 4.0,
            NewBottomFractalConfirmed = true,
            ConfirmedBottomPivotPrice = 2652.5,
            ConfirmedBottomPivotBarIndex = 298,
            ConfirmedBottomPivotPacHigh = 2651.0,
            ConfirmedBottomPivotMediumEma = 2648.0,
            ConfirmedBottomPivotAtr = 4.0
        };
        EntryDecision midAirRejected = strategy.EvaluateClosedBar(midAir, m15Long, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(midAirRejected.ShouldEnter);
        Assert.Equal("Fractal pivot did not pull back to PAC", midAirRejected.Reason);

        // Pivot breaching Medium EMA beyond 0.50 ATR rejected
        var breachedMedium = new IndicatorState
        {
            BarIndex = 300,
            RawOpen = 2652.0,
            RawClose = 2654.0,
            PacClose = 2650.5,
            FastEma = 2652.0,
            MediumEma = 2648.0,
            Atr = 4.0,
            NewBottomFractalConfirmed = true,
            ConfirmedBottomPivotPrice = 2645.0, // < 2648.0 - 0.50*4.0 = 2646.0
            ConfirmedBottomPivotBarIndex = 298,
            ConfirmedBottomPivotPacHigh = 2651.0,
            ConfirmedBottomPivotMediumEma = 2648.0,
            ConfirmedBottomPivotAtr = 4.0
        };
        EntryDecision breachRejected = strategy.EvaluateClosedBar(breachedMedium, m15Long, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(breachRejected.ShouldEnter);
        Assert.Equal("Fractal pivot breached Medium EMA boundary", breachRejected.Reason);

        // M15 bias misaligned rejected
        var m15Bear = new IndicatorState { BarIndex = 220, FastEma = 2640.0, MediumEma = 2650.0 };
        EntryDecision m15Rejected = strategy.EvaluateClosedBar(m5Long, m15Bear, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(m15Rejected.ShouldEnter);
        Assert.Equal("M15 Fast/Medium EMA bias misaligned", m15Rejected.Reason);
    }

    [Fact]
    public void SwingHighLowSlAndTpGatesRejectBadGeometryHandleBlueSkyAndTrailByConfirmedFractal()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo();
        var strategy = new PullbackFtmoStrategy(cfg);
        var risk = new FtmoRiskManager(cfg);
        DateTime ictMorning = new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc);
        var m15Bull = new IndicatorState { BarIndex = 220, FastEma = 2660.0, MediumEma = 2645.0 };

        IndicatorState BuildLongCandidate(double pivotPrice, double atr, SwingPoint[] tops)
        {
            return new IndicatorState
            {
                BarIndex = 300,
                TimeUtc = ictMorning,
                RawOpen = 2652.0,
                RawHigh = 2655.0,
                RawLow = 2651.5,
                RawClose = 2654.0,
                PacHigh = 2653.5,
                PacLow = 2648.5,
                PacClose = 2650.5,
                FastEma = 2652.0,
                MediumEma = 2648.0,
                Atr = atr,
                Trend = 1,
                NewBottomFractalConfirmed = true,
                ConfirmedBottomPivotPrice = pivotPrice,
                ConfirmedBottomPivotBarIndex = 298,
                ConfirmedBottomPivotPacHigh = 2654.0,
                ConfirmedBottomPivotMediumEma = 2648.0,
                ConfirmedBottomPivotAtr = atr,
                RecentFractalTops = tops
            };
        }

        // 1. SL too tight (< 0.60 * ATR = 2.40): pivot=2653.5 -> SL=2652.7 -> dist=1.60
        EntryDecision tooTightSl = strategy.EvaluateClosedBar(
            BuildLongCandidate(2653.5, 4.0, new[] { new SwingPoint(290, 2670.0) }),
            m15Bull, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(tooTightSl.ShouldEnter);
        Assert.Contains("below min ATR threshold", tooTightSl.Reason);

        // 2. SL too wide (> 2.80 * ATR = 11.20): pivot=2642.0 (allow medium hold via larger MaxPivotBelowMediumEmaAtr for test)
        var wideCfg = StrategyConfig.CreateXauUsdM5Ftmo();
        wideCfg.MaxPivotBelowMediumEmaAtr = 2.50;
        var wideStrategy = new PullbackFtmoStrategy(wideCfg);
        EntryDecision tooWideSl = wideStrategy.EvaluateClosedBar(
            BuildLongCandidate(2642.0, 4.0, new[] { new SwingPoint(290, 2680.0) }),
            m15Bull, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.False(tooWideSl.ShouldEnter);
        Assert.Contains("exceeds max ATR threshold", tooWideSl.Reason);

        // 3. Sub-MinTp1R (< 1.00R) micro-swing is skipped (not rejected):
        //    pivot=2648.0 -> SL=2647.2, dist=7.1; micro=2660.0 (2659.6 = 0.75R) skipped -> picks 2664.7 (2664.3 = 1.41R)
        EntryDecision skippedMicro = strategy.EvaluateClosedBar(
            BuildLongCandidate(2648.0, 4.0, new[]
            {
                new SwingPoint(292, 2660.0), // 0.75R -> skipped
                new SwingPoint(280, 2664.7)  // 1.41R -> selected for TP1
            }),
            m15Bull, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(skippedMicro.ShouldEnter);
        Assert.Equal(2664.3, skippedMicro.TakeProfit1, 6);
        Assert.Equal(2654.3 + 7.1 * 3.0, skippedMicro.TakeProfit2, 6);

        // If M5 only has a sub-1.00R micro-swing and M15 has no qualifying swing -> falls back to Tp1R (1.25R) / Tp2R (3.00R)
        EntryDecision onlyMicroFallback = strategy.EvaluateClosedBar(
            BuildLongCandidate(2648.0, 4.0, new[] { new SwingPoint(292, 2660.0) }),
            m15Bull, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(onlyMicroFallback.ShouldEnter);
        Assert.Equal(2654.3 + 7.1 * 1.25, onlyMicroFallback.TakeProfit1, 6);
        Assert.Equal(2654.3 + 7.1 * 3.0, onlyMicroFallback.TakeProfit2, 6);

        // 4. M5 blue-sky -> skips sub-1.00R M15 micro-swing and selects qualifying M15 swing inside [1.00R, 1.60R]
        IndicatorState m5BlueSky = BuildLongCandidate(2648.0, 4.0, Array.Empty<SwingPoint>());
        var m15GoodSwings = new IndicatorState
        {
            BarIndex = 220,
            FastEma = 2660.0,
            MediumEma = 2645.0,
            RecentFractalTops = new[]
            {
                new SwingPoint(215, 2660.0), // 0.75R -> skipped
                new SwingPoint(210, 2665.3)  // 2664.9 -> 1.49R -> selected
            }
        };
        EntryDecision m15FallbackOk = strategy.EvaluateClosedBar(m5BlueSky, m15GoodSwings, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(m15FallbackOk.ShouldEnter);
        Assert.Equal(2664.9, m15FallbackOk.TakeProfit1, 6);
        Assert.Equal(2654.3 + 7.1 * 3.0, m15FallbackOk.TakeProfit2, 6);

        // 5. Full blue-sky (neither M5 nor M15 overhead swings) -> falls back to Tp1R (1.25R) and Tp2R (3.00R)
        EntryDecision fullBlueSky = strategy.EvaluateClosedBar(m5BlueSky, m15Bull, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(fullBlueSky.ShouldEnter);
        Assert.Equal(2654.3 + 7.1 * 1.25, fullBlueSky.TakeProfit1, 6);
        Assert.Equal(2654.3 + 7.1 * 3.0, fullBlueSky.TakeProfit2, 6);

        // 6. Distant M5 swing > MaxTp1R (e.g., 2.50R): dist=7.1 -> 2.50R = 2672.05; swing top = 2672.45 -> target 2672.05
        // Caps TP1 at Tp1R (1.25R) while placing TP2 at that distant swing high (within [2.00R, 4.00R])
        EntryDecision distantSwing = strategy.EvaluateClosedBar(
            BuildLongCandidate(2648.0, 4.0, new[] { new SwingPoint(270, 2672.45) }),
            m15Bull, null, risk, ictMorning, 100000, 100000, 2654.0, 2654.3, false, -1);
        Assert.True(distantSwing.ShouldEnter);
        Assert.Equal(2654.3 + 7.1 * 1.25, distantSwing.TakeProfit1, 6);
        Assert.Equal(2672.05, distantSwing.TakeProfit2, 6);

        // 7. Standalone BreakevenTriggerR (1.00R) + monotonic ConfirmedFractal runner trailing
        var preTp1Pos = new OpenPositionState
        {
            Direction = 1,
            EntryPrice = 2654.3,
            InitialStopLoss = 2647.2, // RiskDistance = 7.1
            CurrentStopLoss = 2647.2,
            TakeProfit1 = 2665.0,     // ~1.51R
            TakeProfit2 = 2675.6,     // 3.00R
            Tp1Hit = false,
            EntryBarIndex = 300
        };
        IndicatorState higherFractalState = MakeState(trend: 1, atr: 4.0, lastBottom: 2658.0, lastBottomBarIndex: 305);

        // Before +1.00R and before TP1, TrailAfterTp1Only holds
        PositionAction beforeBeHold = strategy.ManageOpenPosition(preTp1Pos, higherFractalState, 2661.0);
        Assert.Equal(PositionActionType.Hold, beforeBeHold.Action);

        // At +1.00R (2661.45 > 2654.3 + 7.1, still below TP1 2665.0), standalone BE moves SL to Entry + 0.05R (2654.655)
        PositionAction earlyBe = strategy.ManageOpenPosition(preTp1Pos, higherFractalState, 2661.45);
        Assert.Equal(PositionActionType.UpdateStopLoss, earlyBe.Action);
        Assert.Equal(2654.3 + 7.1 * 0.05, earlyBe.NewStopLoss, 6);

        // Subsequent tick at +1.05R holds (BE already set, Tp1Hit still false)
        var protectedPreTp1 = new OpenPositionState
        {
            Direction = 1,
            EntryPrice = 2654.3,
            InitialStopLoss = 2647.2,
            CurrentStopLoss = earlyBe.NewStopLoss,
            TakeProfit1 = 2665.0,
            TakeProfit2 = 2675.6,
            Tp1Hit = false,
            EntryBarIndex = 300
        };
        PositionAction alreadyBeHold = strategy.ManageOpenPosition(protectedPreTp1, higherFractalState, 2661.8);
        Assert.Equal(PositionActionType.Hold, alreadyBeHold.Action);

        // Hitting TP1 returns TakePartialAndBreakeven without loosening SL
        PositionAction tp1Action = strategy.ManageOpenPosition(protectedPreTp1, higherFractalState, 2665.2);
        Assert.Equal(PositionActionType.TakePartialAndBreakeven, tp1Action.Action);
        Assert.Equal(earlyBe.NewStopLoss, tp1Action.NewStopLoss, 6);

        // After TP1, ConfirmedFractal trails behind LastFractalBottom - 0.20*4.0 = 2657.2
        var runnerPos = new OpenPositionState
        {
            Direction = 1,
            EntryPrice = 2654.3,
            InitialStopLoss = 2647.2,
            CurrentStopLoss = earlyBe.NewStopLoss,
            TakeProfit1 = 2665.0,
            TakeProfit2 = 2675.6,
            Tp1Hit = true,
            EntryBarIndex = 300
        };
        PositionAction trailFractal = strategy.ManageOpenPosition(runnerPos, higherFractalState, 2666.0);
        Assert.Equal(PositionActionType.UpdateStopLoss, trailFractal.Action);
        Assert.Equal(2657.2, trailFractal.NewStopLoss, 6);

        // Lower fractal never loosens stop loss
        var trailedRunner = new OpenPositionState
        {
            Direction = 1,
            EntryPrice = 2654.3,
            InitialStopLoss = 2647.2,
            CurrentStopLoss = 2657.2,
            TakeProfit1 = 2665.0,
            TakeProfit2 = 2675.6,
            Tp1Hit = true,
            EntryBarIndex = 300
        };
        IndicatorState lowerFractalState = MakeState(trend: 1, atr: 4.0, lastBottom: 2655.0, lastBottomBarIndex: 308);
        PositionAction noLoosen = strategy.ManageOpenPosition(trailedRunner, lowerFractalState, 2664.0);
        Assert.Equal(PositionActionType.Hold, noLoosen.Action);
    }

    [Fact]
    public void V22UncappedRunnerFastEmaTrailingAndWeekendFlattenRulesWorkCorrectly()
    {
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5FtmoV1Legacy();
        cfg.M15Mode = M15AlignmentMode.Off;
        cfg.H1Mode = H1AlignmentMode.FastMediumBias;
        cfg.EnableTp1Partial = false;
        cfg.EnableHardTp2 = false;
        cfg.TrailAfterTp1Only = true; // Must not deadlock trailing when EnableTp1Partial == false
        cfg.TrailMode = TrailingStopMode.FastEma;
        cfg.ForceFlattenUtc = null;
        cfg.EnableWeekendFlatten = true;
        cfg.WeekendFlattenUtc = TimeSpan.FromHours(20);
        cfg.SessionStartUtc = TimeSpan.FromHours(0);
        cfg.SessionEndUtc = TimeSpan.FromHours(21);

        var strategy = new PullbackFtmoStrategy(cfg);
        var risk = new FtmoRiskManager(cfg);

        var h1Bull = new IndicatorState { BarIndex = 220, FastEma = 4080.0, MediumEma = 4050.0 };
        var m15LongSignal = MakeState(
            trend: 1,
            atr: 6.0,
            arrow: 1,
            pacClose: 4096.0,
            pacLow: 4094.0,
            pacHigh: 4098.0,
            fastEma: 4100.0,
            mediumEma: 4085.0,
            slowEma: 4040.0,
            rawOpen: 4095.0,
            rawClose: 4101.0);

        // Before Friday flatten hour -> valid entry returns NaN TP1 and NaN TP2
        DateTime friAfternoon = new DateTime(2026, 11, 20, 19, 45, 0, DateTimeKind.Utc);
        EntryDecision entry = strategy.EvaluateClosedBar(
            m15LongSignal, null, h1Bull, risk, friAfternoon, 100000, 100000, 4100.8, 4101.2, false, -1);
        Assert.True(entry.ShouldEnter);
        Assert.True(double.IsNaN(entry.TakeProfit1));
        Assert.True(double.IsNaN(entry.TakeProfit2));

        // FastEma trailing computes FastEma - SlBufferAtr*ATR even though Tp1Hit == false
        var pos = new OpenPositionState
        {
            Direction = 1,
            EntryPrice = entry.EntryPrice,
            InitialStopLoss = entry.StopLoss,
            CurrentStopLoss = entry.StopLoss,
            TakeProfit1 = double.NaN,
            TakeProfit2 = double.NaN,
            Tp1Hit = false,
            EntryBarIndex = 300
        };
        var higherFastState = MakeState(trend: 1, atr: 6.0, fastEma: 4105.0, mediumEma: 4088.0);
        PositionAction trail = strategy.ManageOpenPosition(pos, higherFastState, 4112.0, friAfternoon.AddMinutes(5));
        Assert.Equal(PositionActionType.UpdateStopLoss, trail.Action);
        Assert.Equal(4105.0 - 6.0 * cfg.SlBufferAtr, trail.NewStopLoss, 6);

        var shortPos = new OpenPositionState
        {
            Direction = -1,
            EntryPrice = 4100.0,
            InitialStopLoss = 4110.0,
            CurrentStopLoss = 4110.0,
            TakeProfit1 = double.NaN,
            TakeProfit2 = double.NaN,
            Tp1Hit = false,
            EntryBarIndex = 300
        };
        var lowerFastState = MakeState(trend: -1, atr: 6.0, fastEma: 4095.0, mediumEma: 4110.0);
        PositionAction shortTrail = strategy.ManageOpenPosition(shortPos, lowerFastState, 4085.0, friAfternoon.AddMinutes(5));
        Assert.Equal(PositionActionType.UpdateStopLoss, shortTrail.Action);
        Assert.Equal(4095.0 + 6.0 * cfg.SlBufferAtr, shortTrail.NewStopLoss, 6);

        // Weekend flatten window blocks new entries at Friday 20:00Z, Saturday, and Sunday 21:55Z, allows Sunday 22:00Z
        DateTime fri2000 = new DateTime(2026, 11, 20, 20, 0, 0, DateTimeKind.Utc);
        EntryDecision friBlocked = strategy.EvaluateClosedBar(
            m15LongSignal, null, h1Bull, risk, fri2000, 100000, 100000, 4100.8, 4101.2, false, -1);
        Assert.False(friBlocked.ShouldEnter);
        Assert.Equal("Weekend flatten window active", friBlocked.Reason);
        Assert.True(strategy.IsInWeekendFlattenWindow(new DateTime(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc)));
        Assert.True(strategy.IsInWeekendFlattenWindow(new DateTime(2026, 11, 22, 21, 55, 0, DateTimeKind.Utc)));
        Assert.False(strategy.IsInWeekendFlattenWindow(new DateTime(2026, 11, 22, 22, 0, 0, DateTimeKind.Utc)));

        // ManageOpenPosition closes full at Friday weekend flatten time
        PositionAction wkndClose = strategy.ManageOpenPosition(pos, higherFastState, 4112.0, fri2000);
        Assert.Equal(PositionActionType.CloseFull, wkndClose.Action);
        Assert.Equal("Weekend flatten time reached", wkndClose.Reason);

        // Validate catches out-of-range WeekendFlattenUtc
        StrategyConfig badCfg = StrategyConfig.CreateXauUsdM5Ftmo();
        badCfg.WeekendFlattenUtc = TimeSpan.FromHours(24);
        Assert.Throws<ArgumentOutOfRangeException>(() => badCfg.Validate());
    }
}
