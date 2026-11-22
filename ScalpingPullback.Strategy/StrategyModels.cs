using System;

namespace cAlgo.Strategies
{
    /// <summary>Represents a single completed OHLC price bar in UTC.</summary>
    public readonly struct BarData
    {
        public BarData(DateTime timeUtc, double open, double high, double low, double close)
        {
            TimeUtc = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc);
            Open = open;
            High = high;
            Low = low;
            Close = close;
        }

        public DateTime TimeUtc { get; }
        public double Open { get; }
        public double High { get; }
        public double Low { get; }
        public double Close { get; }
    }

    /// <summary>Captures the computed indicator state at the latest closed bar.</summary>
    public sealed class IndicatorState
    {
        public int BarIndex { get; init; } = -1;
        public DateTime TimeUtc { get; init; }
        public double RawOpen { get; init; }
        public double RawHigh { get; init; }
        public double RawLow { get; init; }
        public double RawClose { get; init; }
        public double CalcOpen { get; init; }
        public double CalcHigh { get; init; }
        public double CalcLow { get; init; }
        public double CalcClose { get; init; }
        public double PacHigh { get; init; }
        public double PacLow { get; init; }
        public double PacClose { get; init; }
        public double FastEma { get; init; }
        public double MediumEma { get; init; }
        public double SlowEma { get; init; }
        public double Atr { get; init; }
        public int Trend { get; init; }
        public int Trade { get; init; }
        public int ArrowDirection { get; init; }
        public double LastFractalTop { get; init; } = double.NaN;
        public double LastFractalBottom { get; init; } = double.NaN;
        public int LastFractalTopBarIndex { get; init; } = -1;
        public int LastFractalBottomBarIndex { get; init; } = -1;
        public string LastHighStructure { get; init; }
        public string LastLowStructure { get; init; }
    }

    /// <summary>Defines FTMO challenge phase targets.</summary>
    public enum FtmoChallengeStep
    {
        Step1 = 1,
        Step2 = 2
    }

    /// <summary>Defines how H1 higher-timeframe trend alignment is evaluated.</summary>
    public enum H1AlignmentMode
    {
        Off = 0,
        FastMediumBias = 1,
        StrictTrend = 2
    }

    /// <summary>Defines how the runner leg trails its stop loss after TP1.</summary>
    public enum TrailingStopMode
    {
        None = 0,
        PacOppositeBand = 1,
        ConfirmedFractal = 2,
        TightestOfPacAndFractal = 3
    }

    /// <summary>Describes an entry evaluation outcome on a closed M5 bar.</summary>
    public sealed class EntryDecision
    {
        public bool ShouldEnter { get; init; }
        public int Direction { get; init; }
        public double EntryPrice { get; init; }
        public double StopLoss { get; init; }
        public double TakeProfit1 { get; init; }
        public double TakeProfit2 { get; init; }
        public double RiskPercent { get; init; }
        public string Reason { get; init; }

        public static EntryDecision Reject(string reason)
        {
            return new EntryDecision { ShouldEnter = false, Reason = reason };
        }
    }

    /// <summary>Represents the live state of an open position tracked by the strategy.</summary>
    public sealed class OpenPositionState
    {
        public int Direction { get; init; }
        public double EntryPrice { get; init; }
        public double InitialStopLoss { get; init; }
        public double CurrentStopLoss { get; init; }
        public double TakeProfit1 { get; init; }
        public double TakeProfit2 { get; init; }
        public bool Tp1Hit { get; init; }
        public int EntryBarIndex { get; init; }

        public double RiskDistance => Math.Abs(EntryPrice - InitialStopLoss);
    }

    /// <summary>Type of management action returned for an open position.</summary>
    public enum PositionActionType
    {
        Hold = 0,
        TakePartialAndBreakeven = 1,
        UpdateStopLoss = 2,
        CloseFull = 3
    }

    /// <summary>Describes the position management instruction on a bar or price update.</summary>
    public sealed class PositionAction
    {
        public PositionActionType Action { get; init; }
        public double NewStopLoss { get; init; }
        public double CloseFraction { get; init; }
        public string Reason { get; init; }

        public static PositionAction Hold(string reason = "Hold")
        {
            return new PositionAction { Action = PositionActionType.Hold, Reason = reason };
        }
    }
}
