using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using cAlgo.Strategies;

namespace cAlgo.Backtesting
{
    /// <summary>Metadata fields stored alongside strategy settings in a cTrader .cbotset preset.</summary>
    public sealed class PresetMetadata
    {
        public string Symbol { get; set; } = "XAUUSD";
        public string Period { get; set; } = "m5";
        public bool EnableTrading { get; set; } = true;
        public bool EnforceXauUsdM5 { get; set; } = true;
        public string InstanceLabel { get; set; } = "SP_FTMO_M5";
        public bool LogRejections { get; set; }
    }

    /// <summary>Loaded strategy config paired with cBot-wrapper metadata from a .cbotset file.</summary>
    public sealed class LoadedPreset
    {
        public StrategyConfig Config { get; init; }
        public PresetMetadata Metadata { get; init; }
    }

    /// <summary>Bidirectional serializer for cTrader .cbotset preset files and StrategyConfig.</summary>
    public static class PresetSerializer
    {
        private sealed class CbotsetDocument
        {
            public Dictionary<string, string> Chart { get; set; }
            public Dictionary<string, string> Parameters { get; set; }
        }

        /// <summary>Loads a cTrader .cbotset file into a validated StrategyConfig and wrapper metadata.</summary>
        public static LoadedPreset LoadCbotset(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Preset path is required.", nameof(path));

            string json = File.ReadAllText(path);
            CbotsetDocument doc = JsonSerializer.Deserialize<CbotsetDocument>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException($"Failed to parse preset JSON: {path}");

            Dictionary<string, string> p = doc.Parameters != null
                ? new Dictionary<string, string>(doc.Parameters, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var meta = new PresetMetadata
            {
                Symbol = doc.Chart != null && doc.Chart.TryGetValue("Symbol", out string sym) ? sym : "XAUUSD",
                Period = doc.Chart != null && doc.Chart.TryGetValue("Period", out string per) ? per : "m5",
                EnableTrading = GetBool(p, "EnableTrading", true),
                EnforceXauUsdM5 = GetBool(p, "EnforceXauUsdM5", true),
                InstanceLabel = GetString(p, "InstanceLabel", "SP_FTMO_M5"),
                LogRejections = GetBool(p, "LogRejections", false)
            };

            bool enablePreNewsFlatten = GetBool(p, "EnablePreNewsFlatten", true);
            int forceFlattenHourUtc = GetInt(p, "ForceFlattenHourUtc", 12);
            bool enableWeekendFlatten = GetBool(p, "EnableWeekendFlatten", false);
            int weekendFlattenHourUtc = GetInt(p, "WeekendFlattenHourUtc", 20);
            int sessionStartHourUtc = GetInt(p, "SessionStartHourUtc", 2);
            int sessionEndHourUtc = GetInt(p, "SessionEndHourUtc", 10);
            double initialBalance = GetDouble(p, "InitialAccountBalance", 100000.0);

            var config = new StrategyConfig
            {
                ChallengeStep = GetEnum(p, "ChallengeStep", FtmoChallengeStep.Step1),
                InitialAccountBalance = initialBalance > 0 ? initialBalance : 100000.0,
                BaseRiskPercent = GetDouble(p, "BaseRiskPercent", 0.50),
                DrawdownThrottlePct = GetDouble(p, "DrawdownThrottlePct", 3.00),
                DrawdownRiskMultiplier = GetDouble(p, "DrawdownRiskMultiplier", 0.50),
                InternalDailyLossLimitPct = GetDouble(p, "InternalDailyLossLimitPct", 2.50),
                DailyEmergencyFlattenPct = GetDouble(p, "DailyEmergencyFlattenPct", 3.50),
                InternalMaxLossLimitPct = GetDouble(p, "InternalMaxLossLimitPct", 6.50),
                DailyProfitLockPct = GetDouble(p, "DailyProfitLockPct", 2.00),
                MaxTradesPerDay = GetInt(p, "MaxTradesPerDay", 4),
                MaxConsecutiveLossesPerDay = GetInt(p, "MaxConsecutiveLossesPerDay", 2),
                StopOnChallengeTargetReached = GetBool(p, "StopOnChallengeTargetReached", true),
                ChallengeTargetBufferPct = GetDouble(p, "ChallengeTargetBufferPct", 0.10),
                SessionStartUtc = TimeSpan.FromHours(sessionStartHourUtc),
                SessionEndUtc = TimeSpan.FromHours(sessionEndHourUtc),
                ForceFlattenUtc = enablePreNewsFlatten ? TimeSpan.FromHours(forceFlattenHourUtc) : (TimeSpan?)null,
                EnableWeekendFlatten = enableWeekendFlatten,
                WeekendFlattenUtc = TimeSpan.FromHours(weekendFlattenHourUtc),
                MaxSpreadPrice = GetDouble(p, "MaxSpreadPrice", 0.60),
                MaxSpreadToAtrRatio = GetDouble(p, "MaxSpreadToAtrRatio", 0.25),
                CooldownBarsAfterClose = GetInt(p, "CooldownBarsAfterClose", 2),
                EntryMode = GetEnum(p, "EntryMode", EntrySignalMode.FractalPullback),
                TargetSlMode = GetEnum(p, "TargetSlMode", TargetSlMode.SwingHighLow),
                M15Mode = GetEnum(p, "M15Mode", M15AlignmentMode.FastMediumBias),
                H1Mode = GetEnum(p, "H1Mode", H1AlignmentMode.Off),
                RequireSlowEmaFilter = GetBool(p, "RequireSlowEmaFilter", false),
                RequireDirectionalRawCandle = GetBool(p, "RequireDirectionalRawCandle", false),
                RequirePullbackToPac = GetBool(p, "RequirePullbackToPac", true),
                MaxPivotBelowMediumEmaAtr = GetDouble(p, "MaxPivotBelowMediumEmaAtr", 0.50),
                MinEmaGapAtr = GetDouble(p, "MinEmaGapAtr", 0.20),
                MaxExtensionAtr = GetDouble(p, "MaxExtensionAtr", 1.80),
                HiLoLen = GetInt(p, "HiLoLen", 34),
                FastEmaLength = GetInt(p, "FastEmaLength", 89),
                MediumEmaLength = GetInt(p, "MediumEmaLength", 200),
                SlowEmaLength = GetInt(p, "SlowEmaLength", 600),
                Lookback = GetInt(p, "Lookback", 3),
                UseHaCandles = GetBool(p, "UseHaCandles", true),
                FilterIdealFractals = GetBool(p, "FilterIdealFractals", false),
                AtrLength = GetInt(p, "AtrLength", 14),
                MinPrimaryWarmupBars = GetInt(p, "MinPrimaryWarmupBars", 250),
                MinHtfWarmupBars = GetInt(p, "MinHtfWarmupBars", 200),
                MaxFractalAgeBars = GetInt(p, "MaxFractalAgeBars", 20),
                SlBufferAtr = GetDouble(p, "SlBufferAtr", 0.20),
                MinSlAtr = GetDouble(p, "MinSlAtr", 0.60),
                MaxSlAtr = GetDouble(p, "MaxSlAtr", 2.80),
                TpBufferAtr = GetDouble(p, "TpBufferAtr", 0.10),
                MinTp1R = GetDouble(p, "MinTp1R", 1.00),
                MaxTp1R = GetDouble(p, "MaxTp1R", 1.60),
                Tp1R = GetDouble(p, "Tp1R", 1.25),
                EnableTp1Partial = GetBool(p, "EnableTp1Partial", true),
                PartialCloseFraction = GetDouble(p, "PartialCloseFraction", 0.50),
                BreakevenTriggerR = GetDouble(p, "BreakevenTriggerR", 1.00),
                MoveToBreakevenAtTp1 = GetBool(p, "MoveToBreakevenAtTp1", true),
                BreakevenOffsetR = GetDouble(p, "BreakevenOffsetR", 0.05),
                EnableHardTp2 = GetBool(p, "EnableHardTp2", true),
                MinTp2R = GetDouble(p, "MinTp2R", 2.00),
                MaxTp2R = GetDouble(p, "MaxTp2R", 4.00),
                Tp2R = GetDouble(p, "Tp2R", 3.00),
                MaxSwingTargetLookbackBars = GetInt(p, "MaxSwingTargetLookbackBars", 60),
                MaxM15SwingTargetLookbackBars = GetInt(p, "MaxM15SwingTargetLookbackBars", 40),
                TrailMode = GetEnum(p, "TrailMode", TrailingStopMode.ConfirmedFractal),
                TrailAfterTp1Only = GetBool(p, "TrailAfterTp1Only", true),
                ExitOnOppositeTrend = GetBool(p, "ExitOnOppositeTrend", true)
            };

            config.Validate();
            return new LoadedPreset { Config = config, Metadata = meta };
        }

        /// <summary>Serializes a StrategyConfig to an exact cTrader .cbotset JSON file.</summary>
        public static void SaveCbotset(string path, StrategyConfig config, PresetMetadata metadata = null)
        {
            if (config == null)
                throw new ArgumentNullException(nameof(config));
            config.Validate();

            PresetMetadata meta = metadata ?? new PresetMetadata();
            var parameters = new Dictionary<string, string>
            {
                ["EnableTrading"] = FmtBool(meta.EnableTrading),
                ["ChallengeStep"] = ((int)config.ChallengeStep).ToString(CultureInfo.InvariantCulture),
                ["InitialAccountBalance"] = FmtDouble(config.InitialAccountBalance),
                ["BaseRiskPercent"] = FmtDouble(config.BaseRiskPercent),
                ["DrawdownThrottlePct"] = FmtDouble(config.DrawdownThrottlePct),
                ["DrawdownRiskMultiplier"] = FmtDouble(config.DrawdownRiskMultiplier),
                ["InternalDailyLossLimitPct"] = FmtDouble(config.InternalDailyLossLimitPct),
                ["DailyEmergencyFlattenPct"] = FmtDouble(config.DailyEmergencyFlattenPct),
                ["InternalMaxLossLimitPct"] = FmtDouble(config.InternalMaxLossLimitPct),
                ["DailyProfitLockPct"] = FmtDouble(config.DailyProfitLockPct),
                ["MaxTradesPerDay"] = config.MaxTradesPerDay.ToString(CultureInfo.InvariantCulture),
                ["MaxConsecutiveLossesPerDay"] = config.MaxConsecutiveLossesPerDay.ToString(CultureInfo.InvariantCulture),
                ["StopOnChallengeTargetReached"] = FmtBool(config.StopOnChallengeTargetReached),
                ["ChallengeTargetBufferPct"] = FmtDouble(config.ChallengeTargetBufferPct),
                ["EnforceXauUsdM5"] = FmtBool(meta.EnforceXauUsdM5),
                ["InstanceLabel"] = string.IsNullOrWhiteSpace(meta.InstanceLabel) ? "SP_FTMO_M5" : meta.InstanceLabel,
                ["SessionStartHourUtc"] = ((int)config.SessionStartUtc.TotalHours).ToString(CultureInfo.InvariantCulture),
                ["SessionEndHourUtc"] = ((int)config.SessionEndUtc.TotalHours).ToString(CultureInfo.InvariantCulture),
                ["EnablePreNewsFlatten"] = FmtBool(config.ForceFlattenUtc.HasValue),
                ["ForceFlattenHourUtc"] = (config.ForceFlattenUtc.HasValue ? (int)config.ForceFlattenUtc.Value.TotalHours : 12).ToString(CultureInfo.InvariantCulture),
                ["EnableWeekendFlatten"] = FmtBool(config.EnableWeekendFlatten),
                ["WeekendFlattenHourUtc"] = ((int)config.WeekendFlattenUtc.TotalHours).ToString(CultureInfo.InvariantCulture),
                ["MaxSpreadPrice"] = FmtDouble(config.MaxSpreadPrice),
                ["MaxSpreadToAtrRatio"] = FmtDouble(config.MaxSpreadToAtrRatio),
                ["CooldownBarsAfterClose"] = config.CooldownBarsAfterClose.ToString(CultureInfo.InvariantCulture),
                ["EntryMode"] = ((int)config.EntryMode).ToString(CultureInfo.InvariantCulture),
                ["TargetSlMode"] = ((int)config.TargetSlMode).ToString(CultureInfo.InvariantCulture),
                ["M15Mode"] = ((int)config.M15Mode).ToString(CultureInfo.InvariantCulture),
                ["H1Mode"] = ((int)config.H1Mode).ToString(CultureInfo.InvariantCulture),
                ["RequireSlowEmaFilter"] = FmtBool(config.RequireSlowEmaFilter),
                ["RequireDirectionalRawCandle"] = FmtBool(config.RequireDirectionalRawCandle),
                ["RequirePullbackToPac"] = FmtBool(config.RequirePullbackToPac),
                ["MaxPivotBelowMediumEmaAtr"] = FmtDouble(config.MaxPivotBelowMediumEmaAtr),
                ["MinEmaGapAtr"] = FmtDouble(config.MinEmaGapAtr),
                ["MaxExtensionAtr"] = FmtDouble(config.MaxExtensionAtr),
                ["HiLoLen"] = config.HiLoLen.ToString(CultureInfo.InvariantCulture),
                ["FastEmaLength"] = config.FastEmaLength.ToString(CultureInfo.InvariantCulture),
                ["MediumEmaLength"] = config.MediumEmaLength.ToString(CultureInfo.InvariantCulture),
                ["SlowEmaLength"] = config.SlowEmaLength.ToString(CultureInfo.InvariantCulture),
                ["Lookback"] = config.Lookback.ToString(CultureInfo.InvariantCulture),
                ["UseHaCandles"] = FmtBool(config.UseHaCandles),
                ["FilterIdealFractals"] = FmtBool(config.FilterIdealFractals),
                ["AtrLength"] = config.AtrLength.ToString(CultureInfo.InvariantCulture),
                ["MinPrimaryWarmupBars"] = config.MinPrimaryWarmupBars.ToString(CultureInfo.InvariantCulture),
                ["MinHtfWarmupBars"] = config.MinHtfWarmupBars.ToString(CultureInfo.InvariantCulture),
                ["MaxFractalAgeBars"] = config.MaxFractalAgeBars.ToString(CultureInfo.InvariantCulture),
                ["SlBufferAtr"] = FmtDouble(config.SlBufferAtr),
                ["MinSlAtr"] = FmtDouble(config.MinSlAtr),
                ["MaxSlAtr"] = FmtDouble(config.MaxSlAtr),
                ["TpBufferAtr"] = FmtDouble(config.TpBufferAtr),
                ["MinTp1R"] = FmtDouble(config.MinTp1R),
                ["MaxTp1R"] = FmtDouble(config.MaxTp1R),
                ["Tp1R"] = FmtDouble(config.Tp1R),
                ["EnableTp1Partial"] = FmtBool(config.EnableTp1Partial),
                ["PartialCloseFraction"] = FmtDouble(config.PartialCloseFraction),
                ["BreakevenTriggerR"] = FmtDouble(config.BreakevenTriggerR),
                ["MoveToBreakevenAtTp1"] = FmtBool(config.MoveToBreakevenAtTp1),
                ["BreakevenOffsetR"] = FmtDouble(config.BreakevenOffsetR),
                ["EnableHardTp2"] = FmtBool(config.EnableHardTp2),
                ["MinTp2R"] = FmtDouble(config.MinTp2R),
                ["MaxTp2R"] = FmtDouble(config.MaxTp2R),
                ["Tp2R"] = FmtDouble(config.Tp2R),
                ["MaxSwingTargetLookbackBars"] = config.MaxSwingTargetLookbackBars.ToString(CultureInfo.InvariantCulture),
                ["MaxM15SwingTargetLookbackBars"] = config.MaxM15SwingTargetLookbackBars.ToString(CultureInfo.InvariantCulture),
                ["TrailMode"] = ((int)config.TrailMode).ToString(CultureInfo.InvariantCulture),
                ["TrailAfterTp1Only"] = FmtBool(config.TrailAfterTp1Only),
                ["ExitOnOppositeTrend"] = FmtBool(config.ExitOnOppositeTrend),
                ["LogRejections"] = FmtBool(meta.LogRejections)
            };

            var doc = new CbotsetDocument
            {
                Chart = new Dictionary<string, string>
                {
                    ["Symbol"] = string.IsNullOrWhiteSpace(meta.Symbol) ? "XAUUSD" : meta.Symbol,
                    ["Period"] = string.IsNullOrWhiteSpace(meta.Period) ? "m5" : meta.Period
                },
                Parameters = parameters
            };

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            string json = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json + Environment.NewLine);
        }

        /// <summary>Creates a deep copy of StrategyConfig for safe grid sweeps.</summary>
        public static StrategyConfig CloneConfig(StrategyConfig src)
        {
            if (src == null)
                throw new ArgumentNullException(nameof(src));

            return new StrategyConfig
            {
                HiLoLen = src.HiLoLen,
                FastEmaLength = src.FastEmaLength,
                MediumEmaLength = src.MediumEmaLength,
                SlowEmaLength = src.SlowEmaLength,
                Lookback = src.Lookback,
                UseHaCandles = src.UseHaCandles,
                FilterIdealFractals = src.FilterIdealFractals,
                AtrLength = src.AtrLength,
                EntryMode = src.EntryMode,
                TargetSlMode = src.TargetSlMode,
                MinPrimaryWarmupBars = src.MinPrimaryWarmupBars,
                MinHtfWarmupBars = src.MinHtfWarmupBars,
                M15Mode = src.M15Mode,
                H1Mode = src.H1Mode,
                RequireSlowEmaFilter = src.RequireSlowEmaFilter,
                RequireDirectionalRawCandle = src.RequireDirectionalRawCandle,
                RequirePullbackToPac = src.RequirePullbackToPac,
                MaxPivotBelowMediumEmaAtr = src.MaxPivotBelowMediumEmaAtr,
                MinEmaGapAtr = src.MinEmaGapAtr,
                MaxExtensionAtr = src.MaxExtensionAtr,
                MaxFractalAgeBars = src.MaxFractalAgeBars,
                SlBufferAtr = src.SlBufferAtr,
                MinSlAtr = src.MinSlAtr,
                MaxSlAtr = src.MaxSlAtr,
                TpBufferAtr = src.TpBufferAtr,
                MinTp1R = src.MinTp1R,
                MaxTp1R = src.MaxTp1R,
                Tp1R = src.Tp1R,
                EnableTp1Partial = src.EnableTp1Partial,
                PartialCloseFraction = src.PartialCloseFraction,
                BreakevenTriggerR = src.BreakevenTriggerR,
                MoveToBreakevenAtTp1 = src.MoveToBreakevenAtTp1,
                BreakevenOffsetR = src.BreakevenOffsetR,
                EnableHardTp2 = src.EnableHardTp2,
                MinTp2R = src.MinTp2R,
                MaxTp2R = src.MaxTp2R,
                Tp2R = src.Tp2R,
                MaxSwingTargetLookbackBars = src.MaxSwingTargetLookbackBars,
                MaxM15SwingTargetLookbackBars = src.MaxM15SwingTargetLookbackBars,
                TrailMode = src.TrailMode,
                TrailAfterTp1Only = src.TrailAfterTp1Only,
                ExitOnOppositeTrend = src.ExitOnOppositeTrend,
                SessionStartUtc = src.SessionStartUtc,
                SessionEndUtc = src.SessionEndUtc,
                ForceFlattenUtc = src.ForceFlattenUtc,
                EnableWeekendFlatten = src.EnableWeekendFlatten,
                WeekendFlattenUtc = src.WeekendFlattenUtc,
                MaxSpreadPrice = src.MaxSpreadPrice,
                MaxSpreadToAtrRatio = src.MaxSpreadToAtrRatio,
                CooldownBarsAfterClose = src.CooldownBarsAfterClose,
                ChallengeStep = src.ChallengeStep,
                InitialAccountBalance = src.InitialAccountBalance,
                BaseRiskPercent = src.BaseRiskPercent,
                DrawdownThrottlePct = src.DrawdownThrottlePct,
                DrawdownRiskMultiplier = src.DrawdownRiskMultiplier,
                InternalDailyLossLimitPct = src.InternalDailyLossLimitPct,
                DailyEmergencyFlattenPct = src.DailyEmergencyFlattenPct,
                InternalMaxLossLimitPct = src.InternalMaxLossLimitPct,
                DailyProfitLockPct = src.DailyProfitLockPct,
                MaxTradesPerDay = src.MaxTradesPerDay,
                MaxConsecutiveLossesPerDay = src.MaxConsecutiveLossesPerDay,
                StopOnChallengeTargetReached = src.StopOnChallengeTargetReached,
                ChallengeTargetBufferPct = src.ChallengeTargetBufferPct
            };
        }

        private static string GetString(Dictionary<string, string> p, string key, string fallback) =>
            p.TryGetValue(key, out string raw) && raw != null ? raw : fallback;

        private static bool GetBool(Dictionary<string, string> p, string key, bool fallback) =>
            p.TryGetValue(key, out string raw) && bool.TryParse(raw, out bool val) ? val : fallback;

        private static int GetInt(Dictionary<string, string> p, string key, int fallback) =>
            p.TryGetValue(key, out string raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val)
                ? val
                : fallback;

        private static double GetDouble(Dictionary<string, string> p, string key, double fallback) =>
            p.TryGetValue(key, out string raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)
                ? val
                : fallback;

        private static TEnum GetEnum<TEnum>(Dictionary<string, string> p, string key, TEnum fallback) where TEnum : struct, Enum
        {
            if (!p.TryGetValue(key, out string raw) || string.IsNullOrWhiteSpace(raw))
                return fallback;

            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int numeric) &&
                Enum.IsDefined(typeof(TEnum), numeric))
            {
                return (TEnum)Enum.ToObject(typeof(TEnum), numeric);
            }

            if (Enum.TryParse<TEnum>(raw, ignoreCase: true, out TEnum parsed))
                return parsed;

            return fallback;
        }

        private static string FmtBool(bool v) => v ? "True" : "False";

        private static string FmtDouble(double v) => v.ToString("0.##########", CultureInfo.InvariantCulture);
    }
}
