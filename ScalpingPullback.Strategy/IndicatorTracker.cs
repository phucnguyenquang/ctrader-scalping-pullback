using System;
using System.Collections.Generic;
using cAlgo.Indicators;

namespace cAlgo.Strategies
{
    /// <summary>Incrementally computes Scalping PullBack indicator values, ATR, and fractals per closed bar.</summary>
    public sealed class IndicatorTracker
    {
        private const int MaxStoredSwings = 20;

        private readonly struct FractalUpdateResult
        {
            public FractalUpdateResult(
                string highLabel,
                string lowLabel,
                bool newTopConfirmed,
                bool newBottomConfirmed,
                double topPivotPrice,
                int topPivotBarIndex,
                double topPivotPacHigh,
                double topPivotPacLow,
                double topPivotMediumEma,
                double topPivotAtr,
                double bottomPivotPrice,
                int bottomPivotBarIndex,
                double bottomPivotPacHigh,
                double bottomPivotPacLow,
                double bottomPivotMediumEma,
                double bottomPivotAtr)
            {
                HighLabel = highLabel;
                LowLabel = lowLabel;
                NewTopConfirmed = newTopConfirmed;
                NewBottomConfirmed = newBottomConfirmed;
                TopPivotPrice = topPivotPrice;
                TopPivotBarIndex = topPivotBarIndex;
                TopPivotPacHigh = topPivotPacHigh;
                TopPivotPacLow = topPivotPacLow;
                TopPivotMediumEma = topPivotMediumEma;
                TopPivotAtr = topPivotAtr;
                BottomPivotPrice = bottomPivotPrice;
                BottomPivotBarIndex = bottomPivotBarIndex;
                BottomPivotPacHigh = bottomPivotPacHigh;
                BottomPivotPacLow = bottomPivotPacLow;
                BottomPivotMediumEma = bottomPivotMediumEma;
                BottomPivotAtr = bottomPivotAtr;
            }

            public static FractalUpdateResult Empty => new FractalUpdateResult(
                null, null, false, false,
                double.NaN, -1, double.NaN, double.NaN, double.NaN, double.NaN,
                double.NaN, -1, double.NaN, double.NaN, double.NaN, double.NaN);

            public string HighLabel { get; }
            public string LowLabel { get; }
            public bool NewTopConfirmed { get; }
            public bool NewBottomConfirmed { get; }
            public double TopPivotPrice { get; }
            public int TopPivotBarIndex { get; }
            public double TopPivotPacHigh { get; }
            public double TopPivotPacLow { get; }
            public double TopPivotMediumEma { get; }
            public double TopPivotAtr { get; }
            public double BottomPivotPrice { get; }
            public int BottomPivotBarIndex { get; }
            public double BottomPivotPacHigh { get; }
            public double BottomPivotPacLow { get; }
            public double BottomPivotMediumEma { get; }
            public double BottomPivotAtr { get; }
        }

        private readonly StrategyConfig _config;
        private readonly double[] _recentRawHighs = new double[5];
        private readonly double[] _recentRawLows = new double[5];
        private readonly double[] _recentPacHigh = new double[5];
        private readonly double[] _recentPacLow = new double[5];
        private readonly double[] _recentMediumEma = new double[5];
        private readonly double[] _recentAtr = new double[5];
        private readonly List<SwingPoint> _recentTopSwings = new List<SwingPoint>();
        private readonly List<SwingPoint> _recentBottomSwings = new List<SwingPoint>();

        private int _barIndex = -1;
        private double _haOpen = double.NaN;
        private double _haClose = double.NaN;
        private double _prevRawClose = double.NaN;
        private double _pacHigh = double.NaN;
        private double _pacLow = double.NaN;
        private double _pacClose = double.NaN;
        private double _fastEma = double.NaN;
        private double _mediumEma = double.NaN;
        private double _slowEma = double.NaN;
        private double _atr = double.NaN;
        private double _trSum;
        private int _sinceBelow = -1;
        private int _sinceAbove = -1;
        private int _trade;
        private double _lastTop = double.NaN;
        private double _secondTop = double.NaN;
        private double _lastBottom = double.NaN;
        private double _secondBottom = double.NaN;
        private int _lastTopBarIndex = -1;
        private int _lastBottomBarIndex = -1;

        public IndicatorTracker(StrategyConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public int BarCount => _barIndex + 1;
        public IndicatorState Current { get; private set; }

        /// <summary>Processes a completed bar and returns the updated indicator snapshot.</summary>
        public IndicatorState Update(BarData bar)
        {
            _barIndex++;
            int slot = _barIndex % 5;
            _recentRawHighs[slot] = bar.High;
            _recentRawLows[slot] = bar.Low;

            double haClose = ScalpingMath.HaClose(bar.Open, bar.High, bar.Low, bar.Close);
            double haOpen = _barIndex == 0
                ? ScalpingMath.FirstHaOpen(bar.Open, bar.Close)
                : ScalpingMath.HaOpen(_haOpen, _haClose);
            _haOpen = haOpen;
            _haClose = haClose;

            double calcOpen = _config.UseHaCandles ? haOpen : bar.Open;
            double calcClose = _config.UseHaCandles ? haClose : bar.Close;
            double calcHigh = _config.UseHaCandles ? Math.Max(bar.High, Math.Max(haOpen, haClose)) : bar.High;
            double calcLow = _config.UseHaCandles ? Math.Min(bar.Low, Math.Min(haOpen, haClose)) : bar.Low;

            _fastEma = ScalpingMath.Ema(_fastEma, calcClose, _config.FastEmaLength);
            _mediumEma = ScalpingMath.Ema(_mediumEma, calcClose, _config.MediumEmaLength);
            _slowEma = ScalpingMath.Ema(_slowEma, calcClose, _config.SlowEmaLength);
            _pacHigh = ScalpingMath.Ema(_pacHigh, calcHigh, _config.HiLoLen);
            _pacLow = ScalpingMath.Ema(_pacLow, calcLow, _config.HiLoLen);
            _pacClose = ScalpingMath.Ema(_pacClose, calcClose, _config.HiLoLen);

            UpdateAtr(bar);
            _recentPacHigh[slot] = _pacHigh;
            _recentPacLow[slot] = _pacLow;
            _recentMediumEma[slot] = _mediumEma;
            _recentAtr[slot] = _atr;

            int trend = ScalpingMath.Trend(_fastEma, _mediumEma, _pacHigh, _pacLow);
            _sinceBelow = ScalpingMath.BarsSince(calcClose < _pacClose, _sinceBelow);
            _sinceAbove = ScalpingMath.BarsSince(calcClose > _pacClose, _sinceAbove);

            bool buy = trend == 1 && ScalpingMath.PacExitUp(calcOpen, calcClose, _pacHigh, _sinceBelow, _config.Lookback);
            bool sell = trend == -1 && ScalpingMath.PacExitDown(calcOpen, calcClose, _pacLow, _sinceAbove, _config.Lookback);
            int prevTrade = _trade;
            _trade = ScalpingMath.AdvanceTrade(prevTrade, calcClose, _pacClose, buy, sell);
            int arrow = ScalpingMath.ArrowDirection(prevTrade, _trade);

            FractalUpdateResult fractals = UpdateFractals();

            Current = new IndicatorState
            {
                BarIndex = _barIndex,
                TimeUtc = bar.TimeUtc,
                RawOpen = bar.Open,
                RawHigh = bar.High,
                RawLow = bar.Low,
                RawClose = bar.Close,
                CalcOpen = calcOpen,
                CalcHigh = calcHigh,
                CalcLow = calcLow,
                CalcClose = calcClose,
                PacHigh = _pacHigh,
                PacLow = _pacLow,
                PacClose = _pacClose,
                FastEma = _fastEma,
                MediumEma = _mediumEma,
                SlowEma = _slowEma,
                Atr = _atr,
                Trend = trend,
                Trade = _trade,
                ArrowDirection = arrow,
                LastFractalTop = _lastTop,
                LastFractalBottom = _lastBottom,
                LastFractalTopBarIndex = _lastTopBarIndex,
                LastFractalBottomBarIndex = _lastBottomBarIndex,
                LastHighStructure = fractals.HighLabel,
                LastLowStructure = fractals.LowLabel,
                NewTopFractalConfirmed = fractals.NewTopConfirmed,
                NewBottomFractalConfirmed = fractals.NewBottomConfirmed,
                ConfirmedTopPivotPrice = fractals.TopPivotPrice,
                ConfirmedTopPivotBarIndex = fractals.TopPivotBarIndex,
                ConfirmedTopPivotPacHigh = fractals.TopPivotPacHigh,
                ConfirmedTopPivotPacLow = fractals.TopPivotPacLow,
                ConfirmedTopPivotMediumEma = fractals.TopPivotMediumEma,
                ConfirmedTopPivotAtr = fractals.TopPivotAtr,
                ConfirmedBottomPivotPrice = fractals.BottomPivotPrice,
                ConfirmedBottomPivotBarIndex = fractals.BottomPivotBarIndex,
                ConfirmedBottomPivotPacHigh = fractals.BottomPivotPacHigh,
                ConfirmedBottomPivotPacLow = fractals.BottomPivotPacLow,
                ConfirmedBottomPivotMediumEma = fractals.BottomPivotMediumEma,
                ConfirmedBottomPivotAtr = fractals.BottomPivotAtr,
                RecentFractalTops = _recentTopSwings.ToArray(),
                RecentFractalBottoms = _recentBottomSwings.ToArray()
            };
            return Current;
        }

        private void UpdateAtr(BarData bar)
        {
            double tr = double.IsNaN(_prevRawClose)
                ? bar.High - bar.Low
                : Math.Max(bar.High - bar.Low,
                    Math.Max(Math.Abs(bar.High - _prevRawClose), Math.Abs(bar.Low - _prevRawClose)));
            _prevRawClose = bar.Close;

            int len = _config.AtrLength;
            if (_barIndex < len)
            {
                _trSum += tr;
                _atr = _trSum / (_barIndex + 1);
                return;
            }

            _atr = ((_atr * (len - 1)) + tr) / len;
        }

        private FractalUpdateResult UpdateFractals()
        {
            if (_barIndex < 4)
                return FractalUpdateResult.Empty;

            bool top = ScalpingMath.IsTop(i => _recentRawHighs[i % 5], _barIndex, _config.FilterIdealFractals);
            bool bottom = ScalpingMath.IsBottom(i => _recentRawLows[i % 5], _barIndex, _config.FilterIdealFractals);
            int pivot = ScalpingMath.FractalPivotIndex(_barIndex);
            int pivotSlot = pivot % 5;

            string highLabel = null;
            double topPivotPrice = double.NaN;
            int topPivotBarIndex = -1;
            double topPivotPacHigh = double.NaN;
            double topPivotPacLow = double.NaN;
            double topPivotMediumEma = double.NaN;
            double topPivotAtr = double.NaN;
            if (top)
            {
                topPivotPrice = _recentRawHighs[pivotSlot];
                topPivotBarIndex = pivot;
                topPivotPacHigh = _recentPacHigh[pivotSlot];
                topPivotPacLow = _recentPacLow[pivotSlot];
                topPivotMediumEma = _recentMediumEma[pivotSlot];
                topPivotAtr = _recentAtr[pivotSlot];
                highLabel = ScalpingMath.ClassifyHigh(topPivotPrice, _lastTop, _secondTop);
                _secondTop = _lastTop;
                _lastTop = topPivotPrice;
                _lastTopBarIndex = pivot;
                RecordSwing(_recentTopSwings, pivot, topPivotPrice, highLabel);
            }

            string lowLabel = null;
            double bottomPivotPrice = double.NaN;
            int bottomPivotBarIndex = -1;
            double bottomPivotPacHigh = double.NaN;
            double bottomPivotPacLow = double.NaN;
            double bottomPivotMediumEma = double.NaN;
            double bottomPivotAtr = double.NaN;
            if (bottom)
            {
                bottomPivotPrice = _recentRawLows[pivotSlot];
                bottomPivotBarIndex = pivot;
                bottomPivotPacHigh = _recentPacHigh[pivotSlot];
                bottomPivotPacLow = _recentPacLow[pivotSlot];
                bottomPivotMediumEma = _recentMediumEma[pivotSlot];
                bottomPivotAtr = _recentAtr[pivotSlot];
                lowLabel = ScalpingMath.ClassifyLow(bottomPivotPrice, _lastBottom, _secondBottom);
                _secondBottom = _lastBottom;
                _lastBottom = bottomPivotPrice;
                _lastBottomBarIndex = pivot;
                RecordSwing(_recentBottomSwings, pivot, bottomPivotPrice, lowLabel);
            }

            return new FractalUpdateResult(
                highLabel,
                lowLabel,
                top,
                bottom,
                topPivotPrice,
                topPivotBarIndex,
                topPivotPacHigh,
                topPivotPacLow,
                topPivotMediumEma,
                topPivotAtr,
                bottomPivotPrice,
                bottomPivotBarIndex,
                bottomPivotPacHigh,
                bottomPivotPacLow,
                bottomPivotMediumEma,
                bottomPivotAtr);
        }

        private static void RecordSwing(List<SwingPoint> swings, int pivotBarIndex, double price, string label)
        {
            swings.Add(new SwingPoint(pivotBarIndex, price, label));
            if (swings.Count > MaxStoredSwings)
                swings.RemoveAt(0);
        }
    }
}
