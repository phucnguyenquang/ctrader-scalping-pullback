using System;

namespace cAlgo.Indicators
{
    internal static class ScalpingMath
    {
        internal static int TrendBandThickness(double width, int maxVisibleBars, int pixelScale = 1)
        {
            // cTrader Mac reports chart width in points but drawing thickness in backing pixels.
            return Math.Max(1, (int)Math.Floor(width / Math.Max(1, maxVisibleBars))) * pixelScale;
        }
        internal static int FractalPivotIndex(int confirmationIndex) { return confirmationIndex - 2; }
        internal static double FirstHaOpen(double open, double close) { return (open + close) / 2.0; }
        internal static double HaOpen(double previousOpen, double previousClose) { return (previousOpen + previousClose) / 2.0; }
        internal static double HaClose(double open, double high, double low, double close) { return (open + high + low + close) / 4.0; }
        internal static double Ema(double previous, double value, int length)
        {
            return double.IsNaN(previous) ? value : previous + (2.0 / (length + 1)) * (value - previous);
        }
        internal static int Trend(double fast, double medium, double pacHigh, double pacLow)
        {
            return fast > medium && pacLow > medium ? 1 : fast < medium && pacHigh < medium ? -1 : 0;
        }
        internal static bool IsTop(Func<int, double> high, int index, bool ideal)
        {
            int p = index - 2;
            return ideal
                ? high(p - 2) < high(p - 1) && high(p - 1) < high(p) && high(p) > high(p + 1) && high(p + 1) > high(p + 2)
                : high(p - 2) < high(p) && high(p - 1) <= high(p) && high(p) >= high(p + 1) && high(p) > high(p + 2);
        }
        internal static bool IsBottom(Func<int, double> low, int index, bool ideal)
        {
            int p = index - 2;
            return ideal
                ? low(p - 2) > low(p - 1) && low(p - 1) > low(p) && low(p) < low(p + 1) && low(p + 1) < low(p + 2)
                : low(p - 2) > low(p) && low(p - 1) >= low(p) && low(p) <= low(p + 1) && low(p) < low(p + 2);
        }
        internal static string ClassifyHigh(double current, double previous, double second)
        {
            if (double.IsNaN(previous) || double.IsNaN(second)) return null;
            if (current > previous && current > second) return "HH";
            if (current < previous && current < second) return "LH";
            return null;
        }
        internal static string ClassifyLow(double current, double previous, double second)
        {
            if (double.IsNaN(previous) || double.IsNaN(second)) return null;
            if (current > previous && current > second) return "HL";
            if (current < previous && current < second) return "LL";
            return null;
        }
        internal static int BarsSince(bool condition, int previous)
        {
            return condition ? 0 : previous < 0 ? -1 : previous == int.MaxValue ? int.MaxValue : previous + 1;
        }
        internal static bool PacExitUp(double open, double close, double upper, int sinceBelow, int lookback)
        {
            return open < upper && close > upper && sinceBelow >= 0 && sinceBelow <= lookback;
        }
        internal static bool PacExitDown(double open, double close, double lower, int sinceAbove, int lookback)
        {
            return open > lower && close < lower && sinceAbove >= 0 && sinceAbove <= lookback;
        }
        internal static int AdvanceTrade(int previous, double close, double pacCenter, bool buy, bool sell)
        {
            if (previous == 1 && close < pacCenter || previous == -1 && close > pacCenter) return 0;
            if (previous == 0 && buy) return 1;
            if (previous == 0 && sell) return -1;
            return previous;
        }
        internal static int ArrowDirection(int previous, int current)
        {
            return previous == 0 && current != 0 ? current : 0;
        }
    }

}
