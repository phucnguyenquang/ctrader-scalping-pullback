using System;

namespace cAlgo.Strategies
{
    /// <summary>Holds all indicator, filter, exit, session, and FTMO risk parameters.</summary>
    public sealed class StrategyConfig
    {
        // Indicator core settings (matching ScalpingPullback.algo.cs)
        public int HiLoLen { get; set; } = 34;
        public int FastEmaLength { get; set; } = 89;
        public int MediumEmaLength { get; set; } = 200;
        public int SlowEmaLength { get; set; } = 600;
        public int Lookback { get; set; } = 3;
        public bool UseHaCandles { get; set; } = true;
        public bool FilterIdealFractals { get; set; } = false;
        public int AtrLength { get; set; } = 14;

        // Warmup & Higher-Timeframe alignment
        public int MinPrimaryWarmupBars { get; set; } = 600;
        public int MinHtfWarmupBars { get; set; } = 200;
        public bool RequireM15Trend { get; set; } = true;
        public H1AlignmentMode H1Mode { get; set; } = H1AlignmentMode.FastMediumBias;

        // Entry quality filters
        public bool RequireSlowEmaFilter { get; set; } = true;
        public bool RequireDirectionalRawCandle { get; set; } = true;
        public double MinEmaGapAtr { get; set; } = 0.25;
        public double MaxExtensionAtr { get; set; } = 1.80;

        // Structural SL & Two-stage TP / Trailing
        public int MaxFractalAgeBars { get; set; } = 20;
        public double SlBufferAtr { get; set; } = 0.25;
        public double MinSlAtr { get; set; } = 1.00;
        public double MaxSlAtr { get; set; } = 2.50;
        public double Tp1R { get; set; } = 1.50;
        public double PartialCloseFraction { get; set; } = 0.50;
        public bool MoveToBreakevenAtTp1 { get; set; } = true;
        public double BreakevenOffsetR { get; set; } = 0.05;
        public double Tp2R { get; set; } = 3.00;
        public TrailingStopMode TrailMode { get; set; } = TrailingStopMode.PacOppositeBand;
        public bool TrailAfterTp1Only { get; set; } = true;
        public bool ExitOnOppositeTrend { get; set; } = true;

        // Session & Spread controls (09:00-17:00 Vietnam time ICT = 02:00-10:00 UTC)
        public TimeSpan SessionStartUtc { get; set; } = TimeSpan.FromHours(2);
        public TimeSpan SessionEndUtc { get; set; } = TimeSpan.FromHours(10);
        public TimeSpan? ForceFlattenUtc { get; set; } = TimeSpan.FromHours(12);
        public double MaxSpreadPrice { get; set; } = 0.60;
        public double MaxSpreadToAtrRatio { get; set; } = 0.25;
        public int CooldownBarsAfterClose { get; set; } = 2;

        // FTMO 2-step risk controls
        public FtmoChallengeStep ChallengeStep { get; set; } = FtmoChallengeStep.Step1;
        public double InitialAccountBalance { get; set; } = 100000.0;
        public double BaseRiskPercent { get; set; } = 0.50;
        public double DrawdownThrottlePct { get; set; } = 3.00;
        public double DrawdownRiskMultiplier { get; set; } = 0.50;
        public double InternalDailyLossLimitPct { get; set; } = 2.50;
        public double DailyEmergencyFlattenPct { get; set; } = 3.50;
        public double InternalMaxLossLimitPct { get; set; } = 6.50;
        public double DailyProfitLockPct { get; set; } = 2.00;
        public int MaxTradesPerDay { get; set; } = 4;
        public int MaxConsecutiveLossesPerDay { get; set; } = 2;
        public bool StopOnChallengeTargetReached { get; set; } = true;
        public double ChallengeTargetBufferPct { get; set; } = 0.10;

        /// <summary>Creates the default XAUUSD M5 FTMO 2-step strategy preset.</summary>
        public static StrategyConfig CreateXauUsdM5Ftmo(
            FtmoChallengeStep step = FtmoChallengeStep.Step1,
            double initialBalance = 100000.0)
        {
            return new StrategyConfig
            {
                ChallengeStep = step,
                InitialAccountBalance = initialBalance
            };
        }

        /// <summary>Returns the challenge profit target percent including buffer.</summary>
        public double ChallengeTargetPercent =>
            (ChallengeStep == FtmoChallengeStep.Step1 ? 10.0 : 5.0) + ChallengeTargetBufferPct;

        /// <summary>Validates that configuration ranges are safe for live and simulated execution.</summary>
        public void Validate()
        {
            if (InitialAccountBalance <= 0)
                throw new ArgumentOutOfRangeException(nameof(InitialAccountBalance), "Initial account balance must be > 0.");
            if (HiLoLen < 2 || FastEmaLength < 2 || MediumEmaLength < 2 || SlowEmaLength < 2 || AtrLength < 2)
                throw new ArgumentOutOfRangeException(nameof(HiLoLen), "Indicator lengths must be >= 2.");
            if (Lookback < 1)
                throw new ArgumentOutOfRangeException(nameof(Lookback), "Lookback must be >= 1.");
            if (MaxFractalAgeBars < 1)
                throw new ArgumentOutOfRangeException(nameof(MaxFractalAgeBars), "Max fractal age bars must be >= 1.");
            if (MinSlAtr <= 0 || MaxSlAtr < MinSlAtr)
                throw new ArgumentOutOfRangeException(nameof(MinSlAtr), "Invalid SL ATR bounds.");
            if (Tp1R <= 0 || Tp2R < Tp1R)
                throw new ArgumentOutOfRangeException(nameof(Tp1R), "TP2R must be >= TP1R > 0.");
            if (PartialCloseFraction <= 0 || PartialCloseFraction >= 1)
                throw new ArgumentOutOfRangeException(nameof(PartialCloseFraction), "Partial close fraction must be in (0, 1).");
            if (BaseRiskPercent <= 0 || BaseRiskPercent > 2.0)
                throw new ArgumentOutOfRangeException(nameof(BaseRiskPercent), "Base risk percent must be in (0, 2.0].");
            if (InternalDailyLossLimitPct <= 0 || InternalDailyLossLimitPct >= 5.0)
                throw new ArgumentOutOfRangeException(nameof(InternalDailyLossLimitPct), "Internal daily loss limit must be inside FTMO 5% limit.");
            if (DailyEmergencyFlattenPct <= InternalDailyLossLimitPct || DailyEmergencyFlattenPct >= 5.0)
                throw new ArgumentOutOfRangeException(nameof(DailyEmergencyFlattenPct), "Emergency flatten must sit between daily entry block and 5%.");
            if (InternalMaxLossLimitPct <= 0 || InternalMaxLossLimitPct >= 10.0)
                throw new ArgumentOutOfRangeException(nameof(InternalMaxLossLimitPct), "Internal max loss limit must be inside FTMO 10% limit.");
            if (SessionStartUtc == SessionEndUtc)
                throw new ArgumentException("Session start and end UTC times cannot be equal.");
        }
    }
}
