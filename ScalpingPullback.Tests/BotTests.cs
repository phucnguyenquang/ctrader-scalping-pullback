using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ScalpingPullbackBot.Trading;
using Xunit;

public class BotTests
{
    private static DateTime U(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
    private static readonly DateTime Monday = U("2026-11-09T00:00:00Z");
    private static LedgerRow Row(long id, double net, string entry = "2026-11-09T09:00:00Z", string close = "2026-11-09T09:30:00Z", double volume = 100)
        => new LedgerRow { PositionId = id, Net = net, EntryUtc = U(entry), CloseUtc = U(close), Volume = volume, Label = "bot", Symbol = "XAUUSD" };
    private static AccountSnapshot Account(double balance = 100000, params LedgerRow[] rows)
        => AccountSnapshot.Build(Monday.AddHours(15), balance, 100000, 4000, rows, Array.Empty<OpenTrade>(), "bot", "XAUUSD");

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void StreamingCalculationsMatchPineReferenceSeries(bool ha)
    {
        var e = new SignalEngine(new SignalSettings { HeikinAshi = ha });
        double fast = double.NaN, medium = double.NaN, upper = double.NaN, lower = double.NaN, center = double.NaN;
        double previousHaOpen = 0, previousHaClose = 0;
        int state = 0, below = -1, above = -1;
        for (int i = 0; i < 400; i++)
        {
            double open = 100 + .03 * i + Math.Sin(i * .4) * 4, close = open + Math.Cos(i * .2);
            var c = new Candle(Monday.AddMinutes(5 * i), open, Math.Max(open, close) + 1, Math.Min(open, close) - 1, close);
            double hc = (c.Open + c.High + c.Low + c.Close) / 4, ho = i == 0 ? (c.Open + c.Close) / 2 : (previousHaOpen + previousHaClose) / 2;
            double calcClose = ha ? hc : c.Close, calcOpen = ha ? ho : c.Open;
            double calcHigh = ha ? Math.Max(c.High, Math.Max(ho, hc)) : c.High, calcLow = ha ? Math.Min(c.Low, Math.Min(ho, hc)) : c.Low;
            fast = Ema(fast, calcClose, 89); medium = Ema(medium, calcClose, 200);
            upper = Ema(upper, calcHigh, 34); lower = Ema(lower, calcLow, 34); center = Ema(center, calcClose, 34);
            int trend = fast > medium && lower > medium ? 1 : fast < medium && upper < medium ? -1 : 0;
            below = calcClose < center ? 0 : below < 0 ? -1 : below + 1;
            above = calcClose > center ? 0 : above < 0 ? -1 : above + 1;
            bool buy = trend == 1 && calcOpen < upper && calcClose > upper && below >= 0 && below <= 3;
            bool sell = trend == -1 && calcOpen > lower && calcClose < lower && above >= 0 && above <= 3;
            int previous = state;
            state = state == 1 && calcClose < center || state == -1 && calcClose > center ? 0 :
                state == 0 && buy ? 1 : state == 0 && sell ? -1 : state;
            var f = e.Add(c);
            Assert.Equal(fast, f.Fast, 10); Assert.Equal(medium, f.Medium, 10);
            Assert.Equal(upper, f.Upper, 10); Assert.Equal(lower, f.Lower, 10); Assert.Equal(center, f.Center, 10);
            Assert.Equal(state, f.Trade); Assert.Equal(previous == 0 ? state : 0, f.Recovery);
            previousHaOpen = ho; previousHaClose = hc;
        }
    }
    private static double Ema(double p, double v, int n) => double.IsNaN(p) ? v : p + 2.0 / (n + 1) * (v - p);

    [Theory] [InlineData(false)] [InlineData(true)]
    public void FractalsUseRawWicksAndBecomeAvailableTwoBarsLater(bool ha)
    {
        var e = new SignalEngine(new SignalSettings { HeikinAshi = ha });
        double[] highs = { 11, 12, 15, 13, 12 };
        for (int i = 0; i < 4; i++) e.Add(new Candle(Monday.AddMinutes(i * 5), 10, highs[i], 9, 10));
        Assert.Empty(e.Highs);
        e.Add(new Candle(Monday.AddMinutes(20), 10, highs[4], 9, 10));
        Assert.Equal(15, Assert.Single(e.Highs).Price);
        Assert.Equal(2, e.Highs[0].Index); Assert.Equal(4, e.Highs[0].Confirmed);
    }
    [Fact]
    public void BadOrReplayedCandlesAreRejected()
    {
        var e = new SignalEngine(new SignalSettings());
        var c = new Candle(Monday, 100, 101, 99, 100);
        e.Add(c); Assert.Throws<ArgumentException>(() => e.Add(c));
        Assert.Throws<ArgumentException>(() => e.Add(new Candle(Monday.AddMinutes(5), 100, 99, 98, 100)));
    }

    [Theory]
    [InlineData("2026-03-29T12:00:00Z", "2026-03-30T12:00:00Z", 23)]
    [InlineData("2026-10-25T12:00:00Z", "2026-10-26T12:00:00Z", 25)]
    public void PragueResetHandlesShortAndLongDstDays(string first, string second, int hours)
    {
        // Compare starts of transition day and the following day.
        Assert.Equal(hours, (TradingClock.DayStart(U(second)) - TradingClock.DayStart(U(first))).TotalHours);
    }

    [Fact]
    public void RiskSizeIncludesFeesAndEntryPlusExitSlippageAndRoundsDown()
    {
        double units = TradeMath.Size(250, 4, 1, .07, .4, 1, 1, 10000);
        Assert.Equal(55, units);
        Assert.True(TradeMath.EstimatedRisk(units, 4, 1, .07, .4) <= 250);
        Assert.True(TradeMath.EstimatedRisk(units + 1, 4, 1, .07, .4) > 250);
        Assert.Equal(0, TradeMath.Size(2, 4, 1, .07, .4, 1, 1, 10000));
        Assert.Equal(0, TradeMath.Size(250, double.NaN, 1, .07, .4, 1, 1, 10000));
    }
    [Fact]
    public void BreakEvenIncludesRemainingCostsAndTrailingNeverWidens()
    {
        Assert.Equal(100.07, TradeMath.BreakEven(1, 100, .07, 1), 8);
        Assert.Equal(99.93, TradeMath.BreakEven(-1, 100, .07, 1), 8);
        Assert.False(TradeMath.Tightens(1, 99, 98, 101, 101.1));
        Assert.False(TradeMath.Tightens(-1, 102, 103, 101, 101.1));
        Assert.False(TradeMath.Tightens(1, 99, 102, 101, 101.1));
        Assert.True(TradeMath.Tightens(-1, 103, 102, 101, 101.1));
    }
    [Fact]
    public void PositionRecoveryDetectsCompletedPartialAndRejectsUnknownReductions()
    {
        var m = new TradeMetadata { SignalUtc = Monday.AddHours(9), OriginalVolume = 101, InitialStop = 95, OriginalQuote = 100, PlannedRisk = 250 };
        Assert.True(PositionRecovery.Reconcile(m.Encode(), Monday.AddHours(9.1), 100, 1, 101, 0, 250, 1, 1, out _, out bool done));
        Assert.False(done);
        Assert.True(PositionRecovery.Reconcile(m.Encode(), Monday.AddHours(9.1), 100, 1, 51, 50, 250, 1, 1, out _, out done));
        Assert.True(done);
        Assert.False(PositionRecovery.Reconcile(m.Encode(), Monday.AddHours(9.1), 100, 1, 90, 11, 250, 1, 1, out _, out _));
        Assert.False(PositionRecovery.Reconcile(m.Encode(), Monday.AddHours(9.1), 100, 1, 51, 0, 250, 1, 1, out _, out _));
        Assert.False(PositionRecovery.Reconcile("broken", Monday.AddHours(9.1), 100, 1, 51, 50, 250, 1, 1, out _, out _));
    }
    [Fact]
    public void ClosingDealCanPrecedeOpenPositionSnapshotWithoutCreatingAFalseFault()
    {
        var m = new TradeMetadata { SignalUtc = Monday.AddHours(9), OriginalVolume = 12, InitialStop = 95, OriginalQuote = 100, PlannedRisk = 250 };
        Assert.False(PositionRecovery.SettlementLag(m.Encode(), 12, 0, 1, out _));
        Assert.True(PositionRecovery.SettlementLag(m.Encode(), 12, 6, 1, out bool full));
        Assert.False(full); // Partial deal is recorded; the snapshot still shows the old size.
        Assert.False(PositionRecovery.SettlementLag(m.Encode(), 6, 6, 1, out _));
        Assert.True(PositionRecovery.SettlementLag(m.Encode(), 12, 12, 1, out full));
        Assert.True(full); // Final deal is recorded; the position has already closed.
        Assert.False(PositionRecovery.SettlementLag("broken", 12, 12, 1, out _));
    }
    [Theory]
    [InlineData(1, 95, 95, true)] [InlineData(1, 94.99, 95, false)]
    [InlineData(-1, 105, 105, true)] [InlineData(-1, 105.01, 105, false)]
    public void ExternalStopWideningIsDetectedInBothDirections(int direction, double current, double original, bool expected)
        => Assert.Equal(expected, TradeMath.NotWidened(direction, current, original, .01));
    [Fact]
    public void BrokerMetadataRoundTripsIndependentlyOfMachineCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            var m = new TradeMetadata { SignalUtc = Monday, OriginalVolume = 100, InitialStop = 2995.12, OriginalQuote = 3000.12, PlannedRisk = 250 };
            Assert.True(TradeMetadata.TryParse(m.Encode(), out var restored));
            Assert.Equal(m.InitialStop, restored.InitialStop); Assert.Equal(Monday, restored.SignalUtc);
            Assert.False(TradeMetadata.TryParse("SPF1|1|NaN|2|3|4", out _));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
    [Fact]
    public void PartialExitsCountAsOneEntryAndOneCompletedIdea()
    {
        var a = Account(100100, Row(1, 125, volume: 50), Row(1, -25, close: "2026-11-09T10:00:00Z", volume: 50));
        Assert.Equal(1, a.EntriesToday); Assert.Equal(1, a.TradingDays); Assert.Equal(0, a.ConsecutiveLosses);
        Assert.Equal(100000, a.DayBalance);
        var open = new[] { new OpenTrade { Id = 1, EntryUtc = Monday.AddHours(9), Label = "bot", Symbol = "XAUUSD" } };
        a = AccountSnapshot.Build(Monday.AddHours(15), 100125, 100000, 4000, new[] { Row(1, -125, volume: 50) }, open, "bot", "XAUUSD");
        Assert.Equal(0, a.ConsecutiveLosses); Assert.Equal(1, a.EntriesToday);
    }
    [Fact]
    public void LosingStreakPersistsAcrossSessionsAndPartialProfitsDoNotHideNetLosingIdeas()
    {
        var rows = new[] { Row(1, -250), Row(2, -250, close:"2026-11-09T10:00:00Z"),
            Row(3, 125, close:"2026-11-09T14:00:00Z", volume:50), Row(3, -200, close:"2026-11-09T14:30:00Z", volume:50) };
        var a = Account(99425, rows);
        Assert.Equal(3, a.EntriesToday); Assert.Equal(3, a.ConsecutiveLosses); Assert.True(a.LossPauseToday);
        Assert.Equal("three consecutive losing ideas", new RiskPolicy().EntryBlock(a, 99425, 250));
    }
    [Fact]
    public void DailyCapIncludesFloatingLossAndResetsAgainstNewMidnightBalance()
    {
        var a = Account(99500, Row(1, -500));
        var risk = new RiskPolicy();
        Assert.Equal(100000, a.DayBalance);
        Assert.Equal("internal daily equity loss cap", risk.Emergency(a, 99000));
        Assert.Equal("projected internal daily cap", risk.EntryBlock(a, 99100, 250));
        var next = AccountSnapshot.Build(U("2026-11-09T23:00:00Z"), 99500, 100000, 4000,
            new[] { Row(1, -500) }, Array.Empty<OpenTrade>(), "bot", "XAUUSD");
        Assert.Equal(99500, next.DayBalance); Assert.Equal(0, next.EntriesToday);
        Assert.Null(risk.Emergency(next, 99000));
    }
    [Fact]
    public void RiskFloorsUseStaticInitialCapitalAndDailyBalanceWithExtraMargin()
    {
        var p = new RiskPolicy { ReviewLoss = 8000, DailyCap = 1000 };
        Assert.Equal("total drawdown review lock", p.Emergency(Account(92000), 92000));
        var a = Account(95000); a.DayBalance = 100000;
        Assert.NotNull(p.EntryBlock(a, 95200, 250));
        a = Account(100000); a.EntriesToday = 4;
        Assert.Equal("daily entry count", p.EntryBlock(a, 100000, 250));
    }
    [Fact]
    public void HistoricalReviewThresholdRemainsLatchedAfterRecovery()
    {
        var a = Account(100000, Row(1, -4000), Row(2, 4000, close:"2026-11-09T10:00:00Z"));
        Assert.True(a.ReviewSeen);
        Assert.Equal("total drawdown review lock", new RiskPolicy().Emergency(a, 100000));
    }
    [Fact]
    public void ManualOrOtherBotActivityIsDetected()
    {
        var row = Row(1, 1); row.Label = "manual";
        Assert.True(Account(100001, row).ForeignActivity);
    }
    [Theory]
    [InlineData(EvaluationPhase.Challenge, 10000)] [InlineData(EvaluationPhase.Verification, 5000)]
    public void PhaseTargetsAreExplicitAndNeverAutomaticallyAdvance(EvaluationPhase phase, double target)
    { var p = new RiskPolicy { Phase = phase }; Assert.Equal(target, p.Target); Assert.Equal(phase, p.Phase); }
    [Fact]
    public void FundedModeHasNoEvaluationProfitTarget() => Assert.True(double.IsPositiveInfinity(new RiskPolicy { Phase = EvaluationPhase.Funded }.Target));
    [Fact]
    public void RetryFailuresAreBoundedAndThrottledWithoutBlockingAnEmergencyClose()
    {
        var r = new RetryBudget();
        for (int i = 0; i < 3; i++)
        {
            DateTime t = Monday.AddSeconds(i * 10);
            Assert.True(r.CanAttempt("partial", t)); r.Failed("partial", t);
            Assert.False(r.CanAttempt("partial", t.AddSeconds(1)));
        }
        Assert.True(r.Exhausted("partial")); Assert.False(r.CanAttempt("partial", Monday.AddHours(1)));
        Assert.True(r.CanAttempt("emergency-close", Monday));
    }
    [Fact]
    public void SuccessfulActionResetsItsRetryBudget()
    {
        var r = new RetryBudget(); r.Failed("stop", Monday); r.Succeeded("stop");
        Assert.True(r.CanAttempt("stop", Monday)); Assert.False(r.Exhausted("stop"));
    }
}

public class BotDecisionTests
{
    private static DateTime Start => new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc);
    private static SignalEngine ArrowFixture(bool sell = false)
    {
        var engine = new SignalEngine(new SignalSettings { Pac = 2, Fast = 3, Medium = 5 });
        var prices = Enumerable.Range(100, 40).Select(x => (double)x)
            .Concat(new double[] { 137, 136, 140, 141, 142 }).ToArray();
        for (int i = 0; i < prices.Length; i++)
        {
            double open = i == 0 ? prices[i] : prices[i - 1];
            double close = prices[i];
            double high = Math.Max(open, close) + .1, low = Math.Min(open, close) - .1;
            engine.Add(sell
                ? new Candle(Start.AddMinutes(5 * i), 300 - open, 300 - low, 300 - high, 300 - close)
                : new Candle(Start.AddMinutes(5 * i), open, high, low, close));
        }
        return engine;
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void EveryClosedPineArrowUsesRawPullbackExtreme(bool sell)
    {
        var engine = ArrowFixture(sell);
        var arrow = engine.Frames[^1];
        Assert.Equal(sell ? -1 : 1, arrow.Recovery);
        double bid = sell ? 157.9 : 141.9, ask = sell ? 158.0 : 142.0;
        Assert.Null(engine.EntryReason(arrow, bid, ask, .2, out double stop));
        int start = arrow.Index - (sell ? arrow.SinceAbove : arrow.SinceBelow);
        double extreme = sell ? engine.Frames.Skip(start).Max(x => x.Raw.High)
            : engine.Frames.Skip(start).Min(x => x.Raw.Low);
        Assert.Equal(extreme + (sell ? 1 : -1) * Math.Max(2 * (ask - bid), .2 * arrow.Atr), stop, 8);
    }
    [Fact]
    public void AFrameWithoutANewArrowCannotEnter()
    {
        var engine = ArrowFixture();
        Assert.Equal("no new closed recovery arrow", engine.EntryReason(engine.Frames[^2], 141.9, 142, .2, out _));
    }
    [Fact]
    public void BrokerMinimumWidensStopAndResizesWithinBudget()
    {
        double buy = TradeMath.WidenStop(99.8, 1, 100, .5, .01);
        double sell = TradeMath.WidenStop(100.2, -1, 100, .5, .01);
        Assert.Equal(99.49, buy, 8); Assert.Equal(100.51, sell, 8);
        Assert.Equal(99, TradeMath.WidenStop(99, 1, 100, .5, .01));
        double before = TradeMath.Size(250, .2, 1, 0, 0, 1, 1, 10000);
        double after = TradeMath.Size(250, 100.1 - buy, 1, 0, 0, 1, 1, 10000);
        Assert.True(after < before);
        Assert.True(TradeMath.EstimatedRisk(after, 100.1 - buy, 1, 0, 0) <= 250);
    }
    [Fact]
    public void HalfAtOneRThenBreakEvenAndTrailOnlyTightens()
    {
        double original = 101, half = TradeMath.NormalizeDown(original / 2, 1);
        Assert.Equal(50, half);
        Assert.True(original - half >= 1);
        double next = TradeMath.BreakEven(1, 100, .07, 1);
        Assert.True(TradeMath.Tightens(1, 95, next, 102, 102.1));
        Assert.False(TradeMath.Tightens(1, next, 99, 102, 102.1));
    }
    [Fact]
    public void RestartAfterAnEntryOrPartialExitBlocksTheWholeFtmoDay()
    {
        var row = new LedgerRow { PositionId = 1, EntryUtc = Start.AddHours(9), CloseUtc = Start.AddHours(10), Net = 125, Volume = 50, Label = "bot", Symbol = "XAUUSD" };
        var a = AccountSnapshot.Build(Start.AddHours(11), 100125, 100000, 4000, new[] { row }, Array.Empty<OpenTrade>(), "bot", "XAUUSD");
        DateTime blocked = RecoveryRules.BlockedDay(Start.AddHours(11), a, new[] { row }, 0);
        Assert.Equal(TradingClock.Day(Start), blocked);
        Assert.NotEqual(blocked, TradingClock.Day(Start.AddDays(1)));
        a.EntriesToday = 0;
        Assert.Equal(TradingClock.Day(Start), RecoveryRules.BlockedDay(Start, a, Array.Empty<LedgerRow>(), 1));
        Assert.Equal(DateTime.MinValue, RecoveryRules.BlockedDay(Start.AddDays(1), a, new[] { row }, 0));
    }
    [Fact]
    public void LiquidationTargetRequiresBufferButRealizedTargetDoesNotRequireMoreTrading()
    {
        var r = new RiskPolicy { Phase = EvaluationPhase.Challenge };
        Assert.False(r.PhaseTargetReached(110000, 109000, false));
        Assert.True(r.PhaseTargetReached(110100, 109000, false));
        Assert.True(r.PhaseTargetReached(110000, 110000, true));
        r.Phase = EvaluationPhase.Verification;
        Assert.True(r.PhaseTargetReached(105100, 100000, false));
        r.Phase = EvaluationPhase.Funded;
        Assert.False(r.PhaseTargetReached(200000, 200000, true));
    }
    [Fact]
    public void RunAuditCapturesIntrabarDrawdownAndBreachEvenIfTheDayRecovers()
    {
        var a = new RunAudit();
        a.Observe(Start, 100000, 100000, 100000);
        a.Observe(Start.AddSeconds(1), 94500, 100000, 100000);
        a.Observe(Start.AddSeconds(2), 100500, 100000, 100000);
        Assert.Equal(5500, a.MaxDrawdown); Assert.True(a.FtmoBreachSeen);
        Assert.Equal(5500, a.Days.Values.Single().MaxDrawdown);
        Assert.Equal(94500, a.Days.Values.Single().MinEquity);
    }
}
