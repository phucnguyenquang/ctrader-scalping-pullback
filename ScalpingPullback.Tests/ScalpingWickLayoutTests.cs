using System;
using cAlgo.Indicators;
using Xunit;

public class ScalpingWickLayoutTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    [InlineData(1000)]
    public void HighAndLowMarkersKeepSixPixelSpacingAcrossPriceScales(double pixelsPerPrice)
    {
        Func<double, double> toY = price => (4000 - price) * pixelsPerPrice;
        Func<double, double> toPrice = y => 4000 - y / pixelsPerPrice;
        // Different wick levels represent both short and long candles. Pip size is irrelevant.
        foreach (double wick in new[] { 3880.0, 3879.99, 3800.0 })
        {
            Assert.True(WickLayout.TryPrice(wick, true, WickLayout.TriangleOffset, toY, toPrice, out double high));
            Assert.True(WickLayout.TryPrice(wick, false, WickLayout.TriangleOffset, toY, toPrice, out double low));
            Assert.Equal(6, toY(wick) - toY(high), 6);
            Assert.Equal(6, toY(low) - toY(wick), 6);
        }
    }

    [Fact]
    public void LabelsSitOutsideTrianglesAndCloseTheGapWhenTrianglesAreHidden()
    {
        Func<double, double> toY = price => 200 - price;
        Func<double, double> toPrice = y => 200 - y;
        Assert.True(WickLayout.TryPrice(100, true, WickLayout.LabelOffset(true), toY, toPrice, out double highLabel));
        Assert.True(WickLayout.TryPrice(100, false, WickLayout.LabelOffset(true), toY, toPrice, out double lowLabel));
        Assert.Equal(114, highLabel);
        Assert.Equal(86, lowLabel);
        Assert.Equal(6, WickLayout.LabelOffset(false));
        Assert.True(WickLayout.LabelOffset(true) > WickLayout.TriangleOffset);
    }

    [Fact]
    public void RecoveryArrowsUseTenPixelsOnBothSides()
    {
        Assert.True(WickLayout.TryPrice(100, true, WickLayout.ArrowOffset, p => 200 - p, y => 200 - y, out double sell));
        Assert.True(WickLayout.TryPrice(100, false, WickLayout.ArrowOffset, p => 200 - p, y => 200 - y, out double buy));
        Assert.Equal(110, sell);
        Assert.Equal(90, buy);
    }

    [Fact]
    public void InvalidOrUninitializedChartConversionsDoNotPlaceAnnotations()
    {
        Assert.False(WickLayout.TryPrice(100, true, 6, _ => double.NaN, y => y, out _));
        Assert.False(WickLayout.TryPrice(100, false, 6, p => p, _ => double.PositiveInfinity, out _));
        Assert.False(WickLayout.TryPrice(100, true, 6, _ => 0, _ => 0, out _));
        Assert.False(WickLayout.TryPrice(100, false, 6, _ => 0, _ => 0, out _));
        Assert.False(WickLayout.TryPrice(double.NaN, true, 6, p => p, y => y, out _));
    }
}
