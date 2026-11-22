using System;
using System.Collections.Generic;
using System.IO;
using cAlgo.Backtesting;
using cAlgo.Robots;
using cAlgo.Strategies;
using Xunit;

public class BacktesterTests
{
    private static string LocatePresetsDirectory()
    {
        DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "ScalpingPullback.FtmoBot", "presets");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ScalpingPullback.FtmoBot/presets from test base directory.");
    }

    [Fact]
    public void PresetSerializerRoundTripsAllCheckedInPresetsAndV22Fields()
    {
        string presetsDir = LocatePresetsDirectory();
        string[] files = Directory.GetFiles(presetsDir, "*.cbotset");
        Assert.NotEmpty(files);

        string tempDir = Path.Combine(Path.GetTempPath(), "sp_preset_roundtrip_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (string file in files)
            {
                LoadedPreset loaded = PresetSerializer.LoadCbotset(file);
                string copyPath = Path.Combine(tempDir, Path.GetFileName(file));
                PresetSerializer.SaveCbotset(copyPath, loaded.Config, loaded.Metadata);
                LoadedPreset reloaded = PresetSerializer.LoadCbotset(copyPath);

                Assert.Equal(loaded.Metadata.Symbol, reloaded.Metadata.Symbol);
                Assert.Equal(loaded.Metadata.Period, reloaded.Metadata.Period);
                Assert.Equal(loaded.Metadata.InstanceLabel, reloaded.Metadata.InstanceLabel);
                Assert.Equal(loaded.Metadata.EnforceXauUsdM5, reloaded.Metadata.EnforceXauUsdM5);
                Assert.Equal(loaded.Config.EntryMode, reloaded.Config.EntryMode);
                Assert.Equal(loaded.Config.TargetSlMode, reloaded.Config.TargetSlMode);
                Assert.Equal(loaded.Config.M15Mode, reloaded.Config.M15Mode);
                Assert.Equal(loaded.Config.H1Mode, reloaded.Config.H1Mode);
                Assert.Equal(loaded.Config.TrailMode, reloaded.Config.TrailMode);
                Assert.Equal(loaded.Config.EnableTp1Partial, reloaded.Config.EnableTp1Partial);
                Assert.Equal(loaded.Config.EnableHardTp2, reloaded.Config.EnableHardTp2);
                Assert.Equal(loaded.Config.EnableWeekendFlatten, reloaded.Config.EnableWeekendFlatten);
                Assert.Equal(loaded.Config.WeekendFlattenUtc, reloaded.Config.WeekendFlattenUtc);
                Assert.Equal(loaded.Config.ForceFlattenUtc, reloaded.Config.ForceFlattenUtc);
                Assert.Equal(loaded.Config.SessionStartUtc, reloaded.Config.SessionStartUtc);
                Assert.Equal(loaded.Config.SessionEndUtc, reloaded.Config.SessionEndUtc);
                Assert.Equal(loaded.Config.SlBufferAtr, reloaded.Config.SlBufferAtr, 6);
                Assert.Equal(loaded.Config.MinSlAtr, reloaded.Config.MinSlAtr, 6);
                Assert.Equal(loaded.Config.MaxSlAtr, reloaded.Config.MaxSlAtr, 6);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SimulatedBrokerGatewayHandlesNullTp2PartialsPrecedenceAndWickVsGapFills()
    {
        var costs = new SimulationCostModel
        {
            FixedSpreadPrice = 0.50,
            AdverseSlippagePrice = 0.15,
            CommissionUsdPerMillionPerSide = 30.0,
            StopFillMode = StopFillMode.FillAtMarketOnGap
        };
        var gw = new SimulatedBrokerGateway(100000.0, costs);
        DateTime t0 = new DateTime(2026, 11, 16, 4, 0, 0, DateTimeKind.Utc);
        gw.UpdateQuote(t0, 4000.00, 4000.50);

        Assert.True(gw.HasSufficientMargin(1, 25));
        Assert.False(gw.HasSufficientMargin(1, 5000));

        // Open uncapped position with null broker TP2
        var meta = new PositionCommentMetadata
        {
            InitialStopLoss = 3980.00,
            TakeProfit1 = double.NaN,
            TakeProfit2 = double.NaN,
            InitialVolumeUnits = 20
        };
        ExecutionOrderResult open = gw.OpenMarketPosition(1, 20, 3980.00, null, "SP_TEST", meta.Encode());
        Assert.True(open.IsSuccessful);
        Assert.Null(open.TakeProfit);
        Assert.Equal(4000.65, open.EntryPrice, 6); // Ask + slippage

        // Synthetic intrabar wick fills SL at exact stop - slippage, not at the extreme wick low
        gw.UpdateQuote(t0.AddMinutes(1), 3960.00, 3960.50);
        Assert.True(gw.CheckBrokerStopOrTakeProfit(isSyntheticIntrabarWick: true));
        Assert.Single(gw.Trades);
        Assert.Equal(3979.85, gw.Trades[0].FinalExitPrice, 6);

        // True open gap fills SL at exitQuote - slippage, and SL beats TP if both cross simultaneously
        gw.UpdateQuote(t0.AddMinutes(5), 4000.00, 4000.50);
        var meta2 = new PositionCommentMetadata
        {
            InitialStopLoss = 3990.00,
            TakeProfit1 = 4010.00,
            TakeProfit2 = 4030.00,
            InitialVolumeUnits = 10
        };
        ExecutionOrderResult open2 = gw.OpenMarketPosition(1, 10, 3990.00, 4030.00, "SP_TEST", meta2.Encode());
        Assert.True(open2.IsSuccessful);

        ExecutionActionResult partial = gw.ClosePositionPartial(open2.PositionId, 5, "TP1 partial");
        Assert.True(partial.IsSuccessful);

        // Bar Open gapped past SL
        gw.UpdateQuote(t0.AddMinutes(10), 3985.00, 3985.50);
        Assert.True(gw.CheckBrokerStopOrTakeProfit(isSyntheticIntrabarWick: false));
        Assert.Equal(2, gw.Trades.Count);
        Assert.Equal(3984.85, gw.Trades[1].FinalExitPrice, 6);
        Assert.Equal("TP1+BE", gw.Trades[1].ExitCategory);
    }

    [Fact]
    public void BacktestEngineRunsDeterministicM5AndM15SmokeWithZeroLookaheadAndWeekendFlatten()
    {
        // Build continuous Mon 2026-11-16 00:00Z .. Fri 2026-11-20 22:00Z synthetic dataset (M5, M15, H1)
        DateTime seedStart = new DateTime(2026, 10, 12, 0, 0, 0, DateTimeKind.Utc);
        DateTime endUtc = new DateTime(2026, 11, 20, 22, 0, 0, DateTimeKind.Utc);

        var m5List = new List<BarData>();
        var price = 3900.0;
        for (DateTime t = seedStart; t < endUtc; t = t.AddMinutes(5))
        {
            if (t.DayOfWeek == DayOfWeek.Saturday ||
                (t.DayOfWeek == DayOfWeek.Friday && t.Hour >= 22) ||
                (t.DayOfWeek == DayOfWeek.Sunday && t.Hour < 22))
                continue;

            int mod = (int)((t - seedStart).TotalMinutes / 5) % 30;
            double delta = mod is >= 18 and <= 20 ? -2.2 : 0.45;
            double open = price;
            double close = Math.Max(3000.0, price + delta);
            double high = Math.Max(open, close) + 1.1;
            double low = Math.Min(open, close) - 1.1;
            m5List.Add(new BarData(t, open, high, low, close));
            price = close;
        }

        BarData[] m5Bars = m5List.ToArray();
        BarData[] m15Bars = CsvBarLoader.ResampleBars(m5Bars, TimeSpan.FromMinutes(15));
        BarData[] h1Bars = CsvBarLoader.ResampleBars(m5Bars, TimeSpan.FromHours(1));

        var data = new MarketDataSet
        {
            M1Bars = Array.Empty<BarData>(),
            M5Bars = m5Bars,
            M15Bars = m15Bars,
            H1Bars = h1Bars
        };

        DateTime simStart = new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc);
        DateTime simEnd = new DateTime(2026, 11, 20, 21, 0, 0, DateTimeKind.Utc);

        StrategyConfig m5Cfg = StrategyConfig.CreateXauUsdM5Ftmo();
        BacktestResult m5Res = BacktestEngine.Run(
            data,
            m5Cfg,
            simStart,
            simEnd,
            SimulationCostModel.FtmoDefault,
            SimulationMode.M5OhlcConservative,
            primaryTimeFrame: PrimaryTimeFrame.M5);
        Assert.Equal("m5", m5Res.Summary.TimeFrame);
        Assert.Equal(0, m5Res.Summary.OpenPositionsAtStop);

        StrategyConfig m15Cfg = OptimizationRunner.CreateM15BaseConfig();
        m15Cfg.SessionStartUtc = TimeSpan.FromHours(0);
        m15Cfg.SessionEndUtc = TimeSpan.FromHours(20);
        m15Cfg.ForceFlattenUtc = null;
        m15Cfg.EnableWeekendFlatten = true;
        m15Cfg.WeekendFlattenUtc = TimeSpan.FromHours(20);
        m15Cfg.TrailMode = TrailingStopMode.FastEma;
        m15Cfg.MinPrimaryWarmupBars = 250;

        BacktestResult m15Res = BacktestEngine.Run(
            data,
            m15Cfg,
            simStart,
            simEnd,
            SimulationCostModel.FtmoDefault,
            SimulationMode.M5OhlcConservative,
            primaryTimeFrame: PrimaryTimeFrame.M15);
        Assert.Equal("m15", m15Res.Summary.TimeFrame);
        Assert.Equal(0, m15Res.Summary.OpenPositionsAtStop);
        Assert.True(m15Res.Summary.SignalsEvaluated > 0);
    }
}
