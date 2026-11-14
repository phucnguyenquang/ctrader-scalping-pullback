using System;
using System.Collections.Generic;
using cAlgo.API;

namespace cAlgo.Indicators
{
    [Cloud("PAC High", "PAC Low", FirstColor = "#787B86", SecondColor = "#787B86", Opacity = 0.10)]
    [Indicator(IsOverlay = true, TimeZone = TimeZones.UTC, AccessRights = AccessRights.None)]
    public class ScalpingPullback : Indicator
    {
        private static readonly Color PineBlue = Color.FromHex("#2196F3");
        private static readonly Color PineRed = Color.FromHex("#FF5252");
        private static readonly Color PineGray = Color.FromHex("#787B86");
        private static readonly Color PineGreen = Color.FromHex("#4CAF50");
        private static readonly Color PineLime = Color.FromHex("#00E676");
        private static readonly Color PineMaroon = Color.FromHex("#880E4F");
        private static readonly Color PineYellow = Color.FromHex("#FFEB3B");

        [Parameter("High Low PAC channel Length", DefaultValue = 34, MinValue = 2)]
        public int HiLoLen { get; set; }

        [Parameter("Fast EMA Length", DefaultValue = 89, MinValue = 2)]
        public int FastEmaLength { get; set; }

        [Parameter("Medium EMA Length", DefaultValue = 200, MinValue = 2)]
        public int MediumEmaLength { get; set; }

        [Parameter("Slow EMA Length", DefaultValue = 600, MinValue = 2)]
        public int SlowEmaLength { get; set; }

        [Parameter("Show Fast EMA", DefaultValue = true)]
        public bool ShowFastEma { get; set; }

        [Parameter("Show Medium EMA", DefaultValue = true)]
        public bool ShowMediumEma { get; set; }

        [Parameter("Show Slow EMA", DefaultValue = false)]
        public bool ShowSlowEma { get; set; }

        [Parameter("Show HH/LH/HL/LL", DefaultValue = false)]
        public bool ShowHhLl { get; set; }

        [Parameter("Show Fractals", DefaultValue = true)]
        public bool ShowFractals { get; set; }

        [Parameter("Show Ideal Fractals Only", DefaultValue = false)]
        public bool FilterBw { get; set; }

        [Parameter("Show coloured Bars around PAC", DefaultValue = true)]
        public bool ShowBarColor { get; set; }

        [Parameter("Show Buy/Sell Alert Arrows", DefaultValue = true)]
        public bool ShowBuySell { get; set; }

        [Parameter("Pullback Lookback for PAC Cross Check", DefaultValue = 3, MinValue = 1)]
        public int Lookback { get; set; }

        [Parameter("Show Alert Arrows Only on Closed Candles", DefaultValue = false)]
        public bool DelayArrow { get; set; }

        [Parameter("Show Trend Background Color", DefaultValue = true)]
        public bool ShowTrendBackgroundColor { get; set; }

        [Parameter("Use Heikin Ashi Candles in Algo Calculations", DefaultValue = true)]
        public bool UseHaCandles { get; set; }

        [Parameter("Enable Popup Alerts", DefaultValue = true)]
        public bool EnablePopupAlerts { get; set; }

        [Output("PAC High", LineColor = "#80787B86", Thickness = 1)]
        public IndicatorDataSeries PacHigh { get; set; }

        [Output("PAC Low", LineColor = "#80787B86", Thickness = 1)]
        public IndicatorDataSeries PacLow { get; set; }

        [Output("PAC Close", LineColor = "#FF5252", Thickness = 2)]
        public IndicatorDataSeries PacClose { get; set; }

        [Output("Fast EMA", LineColor = "#CC4CAF50", Thickness = 2)]
        public IndicatorDataSeries FastEma { get; set; }

        [Output("Medium EMA", LineColor = "#CC2196F3", Thickness = 3)]
        public IndicatorDataSeries MediumEma { get; set; }

        [Output("Slow EMA", LineColor = "#CC363A45", Thickness = 4)]
        public IndicatorDataSeries SlowEma { get; set; }

        private IndicatorDataSeries _haOpen;
        private IndicatorDataSeries _haClose;
        private IndicatorDataSeries _fastValue;
        private IndicatorDataSeries _mediumValue;
        private IndicatorDataSeries _slowValue;
        private IndicatorDataSeries _trend;
        private IndicatorDataSeries _trade;
        private IndicatorDataSeries _sinceBelow;
        private IndicatorDataSeries _sinceAbove;
        private IndicatorDataSeries _lastTop;
        private IndicatorDataSeries _secondTop;
        private IndicatorDataSeries _lastBottom;
        private IndicatorDataSeries _secondBottom;
        private readonly HashSet<string> _backgroundNames = new HashSet<string>();
        private readonly ScalpingSignalTiming _signalTiming = new ScalpingSignalTiming();
        private int _backgroundFirst = -1;
        private int _backgroundLast = -1;
        private int _backgroundLastTrend = int.MinValue;
        private int _backgroundThickness = -1;
        private readonly Dictionary<string, WickAnnotation> _annotations = new Dictionary<string, WickAnnotation>();
        private bool _annotationsReady;
        private (double Top, double Bottom, double Height, double Width, int First, int Last) _annotationViewport;

        protected override void Initialize()
        {
            _haOpen = CreateDataSeries();
            _haClose = CreateDataSeries();
            _fastValue = CreateDataSeries();
            _mediumValue = CreateDataSeries();
            _slowValue = CreateDataSeries();
            _trend = CreateDataSeries();
            _trade = CreateDataSeries();
            _sinceBelow = CreateDataSeries();
            _sinceAbove = CreateDataSeries();
            _lastTop = CreateDataSeries();
            _secondTop = CreateDataSeries();
            _lastBottom = CreateDataSeries();
            _secondBottom = CreateDataSeries();
            Chart.ScrollChanged += OnChartScrollChanged;
            Chart.SizeChanged += OnChartSizeChanged;
            Chart.ZoomChanged += OnChartZoomChanged;
            Timer.Start(TimeSpan.FromMilliseconds(250));
        }

        private void OnChartScrollChanged(ChartScrollEventArgs args) { RefreshChart(); }
        private void OnChartSizeChanged(ChartSizeEventArgs args) { RefreshChart(); }
        private void OnChartZoomChanged(ChartZoomEventArgs args) { RefreshChart(); }

        private void RefreshChart()
        {
            DrawTrendBackground();
            RefreshAnnotations();
        }

        protected override void OnTimer() { RefreshAnnotations(); }

        protected override void OnDestroy()
        {
            Timer.Stop();
            Chart.ScrollChanged -= OnChartScrollChanged;
            Chart.SizeChanged -= OnChartSizeChanged;
            Chart.ZoomChanged -= OnChartZoomChanged;
        }

        public override void Calculate(int index)
        {
            double rawOpen = Bars.OpenPrices[index];
            double rawHigh = Bars.HighPrices[index];
            double rawLow = Bars.LowPrices[index];
            double rawClose = Bars.ClosePrices[index];
            double haClose = ScalpingMath.HaClose(rawOpen, rawHigh, rawLow, rawClose);
            double haOpen = index == 0
                ? ScalpingMath.FirstHaOpen(rawOpen, rawClose)
                : ScalpingMath.HaOpen(_haOpen[index - 1], _haClose[index - 1]);
            _haOpen[index] = haOpen;
            _haClose[index] = haClose;

            double open = UseHaCandles ? haOpen : rawOpen;
            double close = UseHaCandles ? haClose : rawClose;
            double high = UseHaCandles ? Math.Max(rawHigh, Math.Max(haOpen, haClose)) : rawHigh;
            double low = UseHaCandles ? Math.Min(rawLow, Math.Min(haOpen, haClose)) : rawLow;
            double fast = ScalpingMath.Ema(index == 0 ? double.NaN : _fastValue[index - 1], close, FastEmaLength);
            double medium = ScalpingMath.Ema(index == 0 ? double.NaN : _mediumValue[index - 1], close, MediumEmaLength);
            double slow = ScalpingMath.Ema(index == 0 ? double.NaN : _slowValue[index - 1], close, SlowEmaLength);
            _fastValue[index] = fast;
            _mediumValue[index] = medium;
            _slowValue[index] = slow;
            FastEma[index] = ShowFastEma ? fast : double.NaN;
            MediumEma[index] = ShowMediumEma ? medium : double.NaN;
            SlowEma[index] = ShowSlowEma ? slow : double.NaN;
            PacHigh[index] = ScalpingMath.Ema(index == 0 ? double.NaN : PacHigh[index - 1], high, HiLoLen);
            PacLow[index] = ScalpingMath.Ema(index == 0 ? double.NaN : PacLow[index - 1], low, HiLoLen);
            PacClose[index] = ScalpingMath.Ema(index == 0 ? double.NaN : PacClose[index - 1], close, HiLoLen);
            int trend = ScalpingMath.Trend(fast, medium, PacHigh[index], PacLow[index]);
            _trend[index] = trend;

            if (ShowBarColor)
                Chart.SetBarColor(index, close > PacHigh[index] ? PineBlue : close < PacLow[index] ? PineRed : PineGray);
            else
                Chart.ResetBarColor(index);

            DrawFractals(index);

            int sinceBelow = ScalpingMath.BarsSince(close < PacClose[index], index == 0 ? -1 : (int)_sinceBelow[index - 1]);
            int sinceAbove = ScalpingMath.BarsSince(close > PacClose[index], index == 0 ? -1 : (int)_sinceAbove[index - 1]);
            _sinceBelow[index] = sinceBelow;
            _sinceAbove[index] = sinceAbove;
            bool buy = trend == 1 && ScalpingMath.PacExitUp(open, close, PacHigh[index], sinceBelow, Lookback);
            bool sell = trend == -1 && ScalpingMath.PacExitDown(open, close, PacLow[index], sinceAbove, Lookback);
            int previousTrade = index == 0 ? 0 : (int)_trade[index - 1];
            int trade = ScalpingMath.AdvanceTrade(previousTrade, close, PacClose[index], buy, sell);
            _trade[index] = trade;

            int beforePreviousTrade = index < 2 ? 0 : (int)_trade[index - 2];
            SignalEffects effects = _signalTiming.Resolve(index, beforePreviousTrade, previousTrade, trade,
                DelayArrow, ShowBuySell, IsLastBar, EnablePopupAlerts);
            if (effects.ArrowBar >= 0)
                DrawArrow(effects.ArrowBar, effects.ArrowDirection);

            if (IsLastBar)
            {
                bool firstLayout = !_annotationsReady;
                _annotationsReady = true;
                RefreshAnnotations(firstLayout);
                DrawTrendBackground();
                if (effects.AlertDirection != 0)
                    Notifications.ShowPopup("Scalping PullBack", effects.AlertDirection == 1 ? "BUY" : "SELL", PopupNotificationState.Information);
            }
        }

        private void DrawFractals(int index)
        {
            bool top = index >= 4 && ScalpingMath.IsTop(i => Bars.HighPrices[i], index, FilterBw);
            bool bottom = index >= 4 && ScalpingMath.IsBottom(i => Bars.LowPrices[i], index, FilterBw);
            double previousTop = index == 0 ? double.NaN : _lastTop[index - 1];
            double secondTop = index == 0 ? double.NaN : _secondTop[index - 1];
            double previousBottom = index == 0 ? double.NaN : _lastBottom[index - 1];
            double secondBottom = index == 0 ? double.NaN : _secondBottom[index - 1];
            double topValue = top ? Bars.HighPrices[index - 2] : double.NaN;
            double bottomValue = bottom ? Bars.LowPrices[index - 2] : double.NaN;
            _lastTop[index] = top ? topValue : previousTop;
            _secondTop[index] = top ? previousTop : secondTop;
            _lastBottom[index] = bottom ? bottomValue : previousBottom;
            _secondBottom[index] = bottom ? previousBottom : secondBottom;
            if (index < 4)
                return;

            int pivot = ScalpingMath.FractalPivotIndex(index);
            DrawMarker("top-" + index, ShowFractals && top, ChartIconType.DownTriangle, pivot,
                Bars.HighPrices[pivot], true, PineRed);
            DrawMarker("bottom-" + index, ShowFractals && bottom, ChartIconType.UpTriangle, pivot,
                Bars.LowPrices[pivot], false, PineLime);
            DrawLabel("high-label-" + index, ShowHhLl && top,
                ScalpingMath.ClassifyHigh(topValue, previousTop, secondTop), pivot,
                Bars.HighPrices[pivot], true, PineMaroon);
            DrawLabel("low-label-" + index, ShowHhLl && bottom,
                ScalpingMath.ClassifyLow(bottomValue, previousBottom, secondBottom), pivot,
                Bars.LowPrices[pivot], false, PineGreen);
        }

        private void DrawMarker(string name, bool visible, ChartIconType icon, int bar, double wick, bool above, Color color)
        {
            if (visible)
                SetAnnotation(name, bar, wick, above, WickLayout.TriangleOffset, color, icon);
            else
                RemoveAnnotation(name);
        }

        private void DrawLabel(string name, bool visible, string label, int bar, double wick, bool above, Color color)
        {
            if (visible && label != null)
                SetAnnotation(name, bar, wick, above, WickLayout.LabelOffset(ShowFractals), color,
                    default, "[" + label + "]");
            else
                RemoveAnnotation(name);
        }

        private void DrawArrow(int bar, int direction)
        {
            string name = "recovery-" + bar;
            if (!ShowBuySell || direction == 0)
            {
                RemoveAnnotation(name);
                return;
            }
            SetAnnotation(name, bar, direction == 1 ? Bars.LowPrices[bar] : Bars.HighPrices[bar],
                direction != 1, WickLayout.ArrowOffset,
                Color.FromArgb(204, direction == 1 ? PineGreen : PineMaroon),
                direction == 1 ? ChartIconType.UpArrow : ChartIconType.DownArrow);
        }

        private void RemoveAnnotation(string name)
        {
            _annotations.Remove(name);
            Chart.RemoveObject(name);
        }

        private void SetAnnotation(string name, int bar, double wick, bool above, double offset,
            Color color, ChartIconType icon, string label = null)
        {
            if (!_annotations.TryGetValue(name, out WickAnnotation annotation))
            {
                annotation = new WickAnnotation { Name = name };
                _annotations.Add(name, annotation);
            }
            annotation.Time = Bars.OpenTimes[bar];
            // Loading older history can shift bar-index-based names to another timestamp.
            if (annotation.Icon != null && annotation.Icon.Time != annotation.Time) annotation.Icon.Time = annotation.Time;
            if (annotation.Text != null && annotation.Text.Time != annotation.Time) annotation.Text.Time = annotation.Time;
            annotation.Wick = wick;
            annotation.Above = above;
            annotation.Offset = offset;
            annotation.Color = color;
            annotation.IconType = icon;
            annotation.Label = label;
            if (_annotationsReady && bar >= Chart.FirstVisibleBarIndex && bar <= Chart.LastVisibleBarIndex)
                PositionAnnotation(annotation);
        }

        private void RefreshAnnotations(bool force = false)
        {
            if (!_annotationsReady || Bars.Count == 0 || Chart.Height <= 0)
                return;
            var viewport = (Chart.TopY, Chart.BottomY, Chart.Height, Chart.Width,
                Chart.FirstVisibleBarIndex, Chart.LastVisibleBarIndex);
            if (!force && viewport.Equals(_annotationViewport))
                return;
            int first = Math.Max(0, Chart.FirstVisibleBarIndex);
            int last = Math.Min(Bars.Count - 1, Chart.LastVisibleBarIndex);
            if (last < first)
                return;
            bool positioned = true;
            foreach (WickAnnotation annotation in _annotations.Values)
                if (annotation.Time >= Bars.OpenTimes[first] && annotation.Time <= Bars.OpenTimes[last])
                    positioned &= PositionAnnotation(annotation);
            // Retry on the next timer tick if cTrader has not finished laying out the chart.
            if (positioned) _annotationViewport = viewport;
        }

        private bool PositionAnnotation(WickAnnotation annotation)
        {
            if (!WickLayout.TryPrice(annotation.Wick, annotation.Above, annotation.Offset,
                Chart.YValueToY, Chart.YToYValue, out double price))
                return false;
            if (annotation.Label == null)
            {
                if (annotation.Icon == null)
                    annotation.Icon = Chart.DrawIcon(annotation.Name, annotation.IconType,
                        annotation.Time, price, annotation.Color);
                if (annotation.Icon.Y != price) annotation.Icon.Y = price;
                if (annotation.Icon.IconType != annotation.IconType) annotation.Icon.IconType = annotation.IconType;
                if (!annotation.Icon.Color.Equals(annotation.Color)) annotation.Icon.Color = annotation.Color;
            }
            else
            {
                if (annotation.Text == null)
                {
                    annotation.Text = Chart.DrawText(annotation.Name, annotation.Label,
                        annotation.Time, price, annotation.Color);
                    annotation.Text.HorizontalAlignment = HorizontalAlignment.Center;
                    annotation.Text.VerticalAlignment = annotation.Above ? VerticalAlignment.Top : VerticalAlignment.Bottom;
                }
                if (annotation.Text.Y != price) annotation.Text.Y = price;
                if (annotation.Text.Text != annotation.Label) annotation.Text.Text = annotation.Label;
            }
            return true;
        }

        private void DrawTrendBackground()
        {
            if (!ShowTrendBackgroundColor || Bars.Count == 0)
                return;
            int first = Math.Max(0, Chart.FirstVisibleBarIndex);
            int last = Math.Min(Bars.Count - 1, Chart.LastVisibleBarIndex);
            if (last < first)
                return;
            int thickness = ScalpingMath.TrendBandThickness(Chart.Width, Chart.MaxVisibleBars,
                OperatingSystem.IsMacOS() ? 2 : 1);
            int lastTrend = (int)_trend[last];
            if (first == _backgroundFirst && last == _backgroundLast && lastTrend == _backgroundLastTrend &&
                thickness == _backgroundThickness)
                return;
            foreach (string name in _backgroundNames)
                Chart.RemoveObject(name);
            _backgroundNames.Clear();
            _backgroundFirst = first;
            _backgroundLast = last;
            _backgroundLastTrend = lastTrend;
            _backgroundThickness = thickness;
            for (int bar = first; bar <= last; bar++)
            {
                string name = "trend-background-" + bar;
                int direction = (int)_trend[bar];
                Color shade = direction == 1 ? PineGreen : direction == -1 ? PineRed : PineYellow;
                var line = Chart.DrawVerticalLine(name, bar, Color.FromArgb(26, shade), thickness);
                line.ZIndex = -100;
                _backgroundNames.Add(name);
            }
        }
    }

    internal sealed class WickAnnotation
    {
        internal string Name;
        internal DateTime Time;
        internal double Wick;
        internal bool Above;
        internal double Offset;
        internal Color Color;
        internal ChartIconType IconType;
        internal string Label;
        internal ChartIcon Icon;
        internal ChartText Text;
    }

    internal static class WickLayout
    {
        internal const double TriangleOffset = 6;
        internal const double ArrowOffset = 10;
        internal static double LabelOffset(bool showFractals) { return showFractals ? 14 : 6; }

        internal static bool TryPrice(double wick, bool above, double offset,
            Func<double, double> priceToY, Func<double, double> yToPrice, out double price)
        {
            price = double.NaN;
            if (!double.IsFinite(wick) || !double.IsFinite(offset) || offset < 0)
                return false;
            double y = priceToY(wick);
            if (!double.IsFinite(y)) return false;
            double roundTrip = yToPrice(y);
            if (!double.IsFinite(roundTrip) || Math.Abs(roundTrip - wick) > Math.Max(1, Math.Abs(wick)) * 1e-9)
                return false;
            price = yToPrice(y + (above ? -offset : offset));
            // A chart that is not laid out can return zero for both conversions.
            return double.IsFinite(price) && (above ? price > wick : price < wick);
        }
    }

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

    internal readonly struct SignalEffects
    {
        internal SignalEffects(int arrowBar, int arrowDirection, int alertDirection)
        {
            ArrowBar = arrowBar;
            ArrowDirection = arrowDirection;
            AlertDirection = alertDirection;
        }

        internal int ArrowBar { get; }
        internal int ArrowDirection { get; }
        internal int AlertDirection { get; }
    }

    internal sealed class ScalpingSignalTiming
    {
        private bool _liveInitialized;
        private int _seenAlertBar = -1;
        private int _seenDirections;

        internal SignalEffects Resolve(int index, int beforePreviousTrade, int previousTrade, int trade,
            bool delayArrow, bool showArrows, bool isLastBar, bool popupEnabled)
        {
            int arrowBar = delayArrow ? index - 1 : index;
            int arrowDirection = 0;
            if (arrowBar >= 0 && showArrows)
                arrowDirection = delayArrow
                    ? ScalpingMath.ArrowDirection(beforePreviousTrade, previousTrade)
                    : ScalpingMath.ArrowDirection(previousTrade, trade);

            int alertDirection = 0;
            if (isLastBar)
            {
                if (_seenAlertBar != index)
                {
                    _seenAlertBar = index;
                    _seenDirections = 0;
                }
                if (previousTrade == 0 && trade != 0)
                {
                    int bit = trade == 1 ? 1 : 2;
                    bool firstForDirection = (_seenDirections & bit) == 0;
                    _seenDirections |= bit;
                    if (_liveInitialized && firstForDirection && popupEnabled)
                        alertDirection = trade;
                }
                _liveInitialized = true;
            }
            return new SignalEffects(arrowBar, arrowDirection, alertDirection);
        }
    }
}
