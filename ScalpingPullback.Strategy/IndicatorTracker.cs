using System;
using cAlgo.Indicators;

namespace cAlgo.Strategies
{
    /// <summary>Incrementally computes Scalping PullBack indicator values, ATR, and fractals per closed bar.</summary>
    public sealed class IndicatorTracker
    {
        private readonly StrategyConfig _config;
        private readonly double[] _recentRawHighs = new double[5];
        private readonly double[] _recentRawLows = new double[5];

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
            _recentRawHighs[_barIndex % 5] = bar.High;
            _recentRawLows[_barIndex % 5] = bar.Low;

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

            int trend = ScalpingMath.Trend(_fastEma, _mediumEma, _pacHigh, _pacLow);
            _sinceBelow = ScalpingMath.BarsSince(calcClose < _pacClose, _sinceBelow);
            _sinceAbove = ScalpingMath.BarsSince(calcClose > _pacClose, _sinceAbove);

            bool buy = trend == 1 && ScalpingMath.PacExitUp(calcOpen, calcClose, _pacHigh, _sinceBelow, _config.Lookback);
            bool sell = trend == -1 && ScalpingMath.PacExitDown(calcOpen, calcClose, _pacLow, _sinceAbove, _config.Lookback);
            int prevTrade = _trade;
            _trade = ScalpingMath.AdvanceTrade(prevTrade, calcClose, _pacClose, buy, sell);
            int arrow = ScalpingMath.ArrowDirection(prevTrade, _trade);

            (string highLabel, string lowLabel) = UpdateFractals();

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
                LastHighStructure = highLabel,
                LastLowStructure = lowLabel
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

        private (string highLabel, string lowLabel) UpdateFractals()
        {
            if (_barIndex < 4)
                return (null, null);

            bool top = ScalpingMath.IsTop(i => _recentRawHighs[i % 5], _barIndex, _config.FilterIdealFractals);
            bool bottom = ScalpingMath.IsBottom(i => _recentRawLows[i % 5], _barIndex, _config.FilterIdealFractals);

            string highLabel = null;
            if (top)
            {
                int pivot = ScalpingMath.FractalPivotIndex(_barIndex);
                double topValue = _recentRawHighs[pivot % 5];
                highLabel = ScalpingMath.ClassifyHigh(topValue, _lastTop, _secondTop);
                _secondTop = _lastTop;
                _lastTop = topValue;
                _lastTopBarIndex = pivot;
            }

            string lowLabel = null;
            if (bottom)
            {
                int pivot = ScalpingMath.FractalPivotIndex(_barIndex);
                double bottomValue = _recentRawLows[pivot % 5];
                lowLabel = ScalpingMath.ClassifyLow(bottomValue, _lastBottom, _secondBottom);
                _secondBottom = _lastBottom;
                _lastBottom = bottomValue;
                _lastBottomBarIndex = pivot;
            }

            return (highLabel, lowLabel);
        }
    }
}
