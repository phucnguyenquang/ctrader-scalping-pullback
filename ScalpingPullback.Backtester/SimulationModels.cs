using System;
using System.Collections.Generic;
using cAlgo.Robots;

namespace cAlgo.Backtesting
{
    /// <summary>Controls intrabar simulation granularity.</summary>
    public enum SimulationMode
    {
        M1Open = 0,
        M1OhlcConservative = 1,
        M5OhlcConservative = 2
    }

    /// <summary>Primary execution chart timeframe simulated by BacktestEngine.</summary>
    public enum PrimaryTimeFrame
    {
        M5 = 0,
        M15 = 1
    }

    /// <summary>Controls how broker SL/TP fills are priced when a tick crosses the level.</summary>
    public enum StopFillMode
    {
        FillAtMarketOnGap = 0,
        FillAtExactStop = 1
    }

    /// <summary>Configurable FTMO broker execution costs and symbol specification.</summary>
    public sealed class SimulationCostModel
    {
        public double FixedSpreadPrice { get; init; } = 0.43;
        public double AdverseSlippagePrice { get; init; } = 0.0;
        public double CommissionUsdPerMillionPerSide { get; init; } = 30.0;
        public double Leverage { get; init; } = 30.0;
        public StopFillMode StopFillMode { get; init; } = StopFillMode.FillAtMarketOnGap;

        public BrokerSymbolSpec SymbolSpec { get; init; } = new BrokerSymbolSpec
        {
            TickSize = 0.01,
            TickValuePerUnit = 0.01,
            PipSize = 1.0,
            VolumeStep = 1.0,
            MinVolume = 1.0,
            MaxVolume = 10_000_000.0,
            MinStopDistancePrice = 0.01
        };

        public static SimulationCostModel FtmoDefault => new SimulationCostModel();

        public static SimulationCostModel FtmoStress => new SimulationCostModel
        {
            FixedSpreadPrice = 0.58,
            AdverseSlippagePrice = 0.15,
            CommissionUsdPerMillionPerSide = 45.0,
            Leverage = 30.0,
            StopFillMode = StopFillMode.FillAtMarketOnGap
        };
    }

    /// <summary>Detailed trade-level outcome record for diagnostics and regime auditing.</summary>
    public sealed class TradeLedgerEntry
    {
        public long PositionId { get; init; }
        public int Direction { get; init; }
        public DateTime EntryTimeUtc { get; init; }
        public DateTime ExitTimeUtc { get; init; }
        public double EntryPrice { get; init; }
        public double FinalExitPrice { get; init; }
        public double InitialStopLoss { get; init; }
        public double SlDistancePrice { get; init; }
        public double SlDistanceAtr { get; init; }
        public double EntryAtr { get; init; }
        public double EntryPacExtensionAtr { get; init; }
        public double TakeProfit1 { get; init; }
        public double TakeProfit2 { get; init; }
        public double InitialVolumeUnits { get; init; }
        public bool Tp1Hit { get; init; }
        public bool EarlyBeHit { get; init; }
        public double MfeR { get; init; }
        public double MaeR { get; init; }
        public double GrossProfit { get; init; }
        public double TotalCommission { get; init; }
        public double RealizedNetProfit { get; init; }
        public string ExitCategory { get; init; }
        public string CloseReason { get; init; }
        public int EntryHourUtc { get; init; }
        public string PragueEntryDate { get; init; }
    }

    /// <summary>Complete output of a single simulated backtest run.</summary>
    public sealed class BacktestResult
    {
        public FtmoRunSummary Summary { get; init; }
        public IReadOnlyList<TradeLedgerEntry> Trades { get; init; } = Array.Empty<TradeLedgerEntry>();
        public IReadOnlyList<FtmoDayAudit> Days { get; init; } = Array.Empty<FtmoDayAudit>();
        public double EndingBalance { get; init; }
        public double EndingEquity { get; init; }
        public int FallbackM5TicksWhileOpen { get; init; }
    }
}
