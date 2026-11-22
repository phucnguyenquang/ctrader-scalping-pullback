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

        Assert.True(cfg.UseHaCandles);
        Assert.Equal(0.50, cfg.BaseRiskPercent);
        Assert.True(cfg.RequireM15Trend);
        Assert.Equal(H1AlignmentMode.FastMediumBias, cfg.H1Mode);
        Assert.Equal(TimeSpan.FromHours(2), cfg.SessionStartUtc);
        Assert.Equal(TimeSpan.FromHours(10), cfg.SessionEndUtc);
        Assert.Equal(TimeSpan.FromHours(12), cfg.ForceFlattenUtc);
        Assert.Equal(20, cfg.MaxFractalAgeBars);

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
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo();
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

        StrategyConfig strictCfg = StrategyConfig.CreateXauUsdM5Ftmo();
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
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo();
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
        StrategyConfig cfg = StrategyConfig.CreateXauUsdM5Ftmo();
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
}
