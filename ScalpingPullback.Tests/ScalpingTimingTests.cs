using System;
using System.Reflection;
using cAlgo.API;
using cAlgo.Indicators;
using Xunit;

public class ScalpingTimingTests
{
    [Fact]
    public void UndelayedArrowAppearsAndWithdrawsOnTheFormingBarWithoutDuplicatePopup()
    {
        var timing = new ScalpingSignalTiming();
        Assert.Equal(0, timing.Resolve(9, 0, 0, 0, false, true, true, true).AlertDirection);

        SignalEffects appeared = timing.Resolve(10, 0, 0, 1, false, true, true, true);
        Assert.Equal(10, appeared.ArrowBar);
        Assert.Equal(1, appeared.ArrowDirection);
        Assert.Equal(1, appeared.AlertDirection);

        SignalEffects withdrawn = timing.Resolve(10, 0, 0, 0, false, true, true, true);
        Assert.Equal(10, withdrawn.ArrowBar);
        Assert.Equal(0, withdrawn.ArrowDirection);
        Assert.Equal(0, withdrawn.AlertDirection);

        SignalEffects reappeared = timing.Resolve(10, 0, 0, 1, false, true, true, true);
        Assert.Equal(1, reappeared.ArrowDirection);
        Assert.Equal(0, reappeared.AlertDirection);
        Assert.Equal(1, timing.Resolve(11, 0, 0, 1, false, true, true, true).AlertDirection);
    }

    [Fact]
    public void DelayedArrowIsDrawnOnSignalBarOnlyAfterNextBarStarts()
    {
        var timing = new ScalpingSignalTiming();
        timing.Resolve(9, 0, 0, 0, true, true, true, true);

        SignalEffects forming = timing.Resolve(10, 0, 0, 1, true, true, true, true);
        Assert.Equal(9, forming.ArrowBar);
        Assert.Equal(0, forming.ArrowDirection);
        Assert.Equal(1, forming.AlertDirection);

        SignalEffects nextBar = timing.Resolve(11, 0, 1, 1, true, true, true, true);
        Assert.Equal(10, nextBar.ArrowBar);
        Assert.Equal(1, nextBar.ArrowDirection);
        Assert.Equal(0, nextBar.AlertDirection);
    }

    [Fact]
    public void InitialAttachmentAndHistoricalPassNeverEmitPopup()
    {
        var timing = new ScalpingSignalTiming();
        Assert.Equal(0, timing.Resolve(8, 0, 0, 1, false, true, false, true).AlertDirection);
        Assert.Equal(0, timing.Resolve(9, 0, 0, 1, false, true, true, true).AlertDirection);
        Assert.Equal(0, timing.Resolve(9, 0, 0, 1, false, true, true, true).AlertDirection);
        Assert.Equal(0, timing.Resolve(10, 0, 0, -1, false, true, true, false).AlertDirection);
        Assert.Equal(1, timing.Resolve(11, 0, 0, 1, false, false, true, true).AlertDirection);
    }

    [Fact]
    public void AlternatingSignalsAlertOnlyOncePerDirectionOnOneBar()
    {
        var timing = new ScalpingSignalTiming();
        timing.Resolve(9, 0, 0, 0, false, true, true, true);
        Assert.Equal(1, timing.Resolve(10, 0, 0, 1, false, true, true, true).AlertDirection);
        Assert.Equal(-1, timing.Resolve(10, 0, 0, -1, false, true, true, true).AlertDirection);
        Assert.Equal(0, timing.Resolve(10, 0, 0, 1, false, true, true, true).AlertDirection);
        Assert.Equal(0, timing.Resolve(10, 0, 0, -1, false, true, true, true).AlertDirection);
        Assert.Equal(1, timing.Resolve(11, 0, 0, 1, false, true, true, true).AlertDirection);
    }

    [Fact]
    public void SuppressedAttachmentDirectionStaysSeenIfOppositeSignalAppears()
    {
        var timing = new ScalpingSignalTiming();
        Assert.Equal(0, timing.Resolve(10, 0, 0, 1, false, true, true, true).AlertDirection);
        Assert.Equal(-1, timing.Resolve(10, 0, 0, -1, false, true, true, true).AlertDirection);
        Assert.Equal(0, timing.Resolve(10, 0, 0, 1, false, true, true, true).AlertDirection);
    }

    [Fact]
    public void PinePaletteAlphaAndTrendBandWidthAreExplicit()
    {
        Color grayBoundary = Color.FromHex(OutputColor(nameof(ScalpingPullback.PacHigh)));
        Color fastRibbon = Color.FromHex(OutputColor(nameof(ScalpingPullback.FastEma)));
        Assert.Equal((byte)128, grayBoundary.A);
        Assert.Equal((byte)120, grayBoundary.R);
        Assert.Equal((byte)204, fastRibbon.A);
        Assert.Equal((byte)76, fastRibbon.R);
        Assert.Equal(10, ScalpingMath.TrendBandThickness(1000, 100));
        Assert.Equal(1, ScalpingMath.TrendBandThickness(50, 100));
    }

    [Fact]
    public void MacRetinaBandWidthAccountsForBackingPixels()
    {
        // Geometry observed in cTrader 5.9.162: 467 logical points, 102 candle slots.
        Assert.Equal(8, ScalpingMath.TrendBandThickness(467, 102, 2));
        Assert.Equal(4, ScalpingMath.TrendBandThickness(467, 102, 1));
        Assert.Equal(2, ScalpingMath.TrendBandThickness(50, 100, 2));
    }

    [Fact]
    public void PartialViewportUsesSlotCapacityForBandWidth()
    {
        // A viewport with 100 slots and only 60 loaded bars still has 10-pixel slots.
        int maxVisibleBars = 100;
        int loadedVisibleBars = 60;
        Assert.Equal(10, ScalpingMath.TrendBandThickness(1000, maxVisibleBars));
        Assert.NotEqual(ScalpingMath.TrendBandThickness(1000, loadedVisibleBars),
            ScalpingMath.TrendBandThickness(1000, maxVisibleBars));
    }

    private static string OutputColor(string propertyName)
    {
        PropertyInfo property = typeof(ScalpingPullback).GetProperty(propertyName);
        return property.GetCustomAttribute<OutputAttribute>().LineColor;
    }
}
