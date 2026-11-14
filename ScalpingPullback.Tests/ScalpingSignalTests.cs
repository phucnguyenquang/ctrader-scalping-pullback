using System;
using cAlgo.Indicators;
using Xunit;

public class ScalpingSignalTests
{
    [Fact]
    public void HeikinAshiAndEmaUseTheirOwnPreviousValues()
    {
        double firstClose = ScalpingMath.HaClose(10, 14, 8, 12);
        double firstOpen = ScalpingMath.FirstHaOpen(10, 12);
        Assert.Equal(11, firstClose);
        Assert.Equal(11, firstOpen);
        Assert.Equal(11, ScalpingMath.HaOpen(firstOpen, firstClose));
        Assert.Equal(12, ScalpingMath.Ema(double.NaN, 12, 3));
        Assert.Equal(13, ScalpingMath.Ema(12, 14, 3));
        Assert.NotEqual(ScalpingMath.Ema(12, 14, 3), ScalpingMath.Ema(12, firstClose, 3));
    }

    [Fact]
    public void TrendRequiresPacBoundaryAndFastEmaOnSameSide()
    {
        Assert.Equal(1, ScalpingMath.Trend(110, 100, 112, 101));
        Assert.Equal(-1, ScalpingMath.Trend(90, 100, 99, 88));
        Assert.Equal(0, ScalpingMath.Trend(110, 100, 112, 99));
        Assert.Equal(0, ScalpingMath.Trend(90, 100, 101, 88));
    }

    [Fact]
    public void RegularAndBwFractalsDifferAndConfirmAtSecondLaterBar()
    {
        double[] highs = { 1, 3, 5, 5, 2 };
        double[] lows = { 5, 3, 1, 1, 4 };
        Assert.True(ScalpingMath.IsTop(i => highs[i], 4, false));
        Assert.False(ScalpingMath.IsTop(i => highs[i], 4, true));
        Assert.True(ScalpingMath.IsBottom(i => lows[i], 4, false));
        Assert.False(ScalpingMath.IsBottom(i => lows[i], 4, true));
        Assert.Equal(2, ScalpingMath.FractalPivotIndex(4));
        double[] regularHighs = { 1, 2, 5, 4, 3 };
        Assert.True(ScalpingMath.IsTop(i => regularHighs[i], 4, true));
    }

    [Fact]
    public void HhLlClassificationNeedsTwoEarlierConfirmedPivots()
    {
        Assert.Null(ScalpingMath.ClassifyHigh(5, 4, double.NaN));
        Assert.Equal("HH", ScalpingMath.ClassifyHigh(7, 5, 6));
        Assert.Equal("LH", ScalpingMath.ClassifyHigh(3, 5, 4));
        Assert.Equal("HL", ScalpingMath.ClassifyLow(7, 5, 6));
        Assert.Equal("LL", ScalpingMath.ClassifyLow(3, 5, 4));
        Assert.Null(ScalpingMath.ClassifyHigh(5, 5, 4));
    }

    [Fact]
    public void PacRecoveryRequiresRecentOppositeCenterClose()
    {
        int sinceBelow = -1;
        sinceBelow = ScalpingMath.BarsSince(true, sinceBelow);
        sinceBelow = ScalpingMath.BarsSince(false, sinceBelow);
        Assert.True(ScalpingMath.PacExitUp(99, 102, 100, sinceBelow, 3));
        Assert.False(ScalpingMath.PacExitUp(100, 102, 100, sinceBelow, 3));
        Assert.False(ScalpingMath.PacExitUp(99, 102, 100, 4, 3));
        Assert.False(ScalpingMath.PacExitUp(99, 102, 100, -1, 3));
        Assert.True(ScalpingMath.PacExitDown(101, 98, 100, 3, 3));
    }

    [Fact]
    public void TradeStateTransitionsUseUndelayedPineRules()
    {
        int signalBarTrade = ScalpingMath.AdvanceTrade(0, 102, 100, true, false);
        Assert.Equal(1, signalBarTrade);
        Assert.Equal(1, ScalpingMath.ArrowDirection(0, signalBarTrade));
        Assert.Equal(1, ScalpingMath.AdvanceTrade(signalBarTrade, 103, 100, false, false));
        Assert.Equal(0, ScalpingMath.ArrowDirection(signalBarTrade, 1));
        Assert.Equal(0, ScalpingMath.AdvanceTrade(signalBarTrade, 99, 100, false, false));
        Assert.Equal(-1, ScalpingMath.AdvanceTrade(0, 98, 100, false, true));
    }
}
