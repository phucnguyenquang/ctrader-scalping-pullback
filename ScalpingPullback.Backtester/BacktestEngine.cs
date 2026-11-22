using System;
using System.Collections.Generic;
using cAlgo.Robots;
using cAlgo.Strategies;

namespace cAlgo.Backtesting
{
    /// <summary>Executes exact StrategyConfig runs through FtmoBotCoordinator on historical market bars.</summary>
    public static class BacktestEngine
    {
        private static readonly TimeSpan H1Duration = TimeSpan.FromHours(1);
        private static readonly TimeSpan M15Duration = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan M5Duration = TimeSpan.FromMinutes(5);

        /// <summary>Runs a chronological simulation from <paramref name="startUtc"/> to <paramref name="endUtc"/>.</summary>
        public static BacktestResult Run(
            MarketDataSet data,
            StrategyConfig config,
            DateTime startUtc,
            DateTime endUtc,
            SimulationCostModel costModel = null,
            SimulationMode mode = SimulationMode.M1Open,
            string label = "SP_FTMO_M5",
            bool allowTrading = true,
            bool logRejections = false,
            int? maxWarmupBars = null,
            PrimaryTimeFrame primaryTimeFrame = PrimaryTimeFrame.M5)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));
            if (config == null)
                throw new ArgumentNullException(nameof(config));

            config.Validate();
            SimulationCostModel costs = costModel ?? SimulationCostModel.FtmoDefault;
            DateTime utcStart = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc);
            DateTime utcEnd = DateTime.SpecifyKind(endUtc, DateTimeKind.Utc);

            var gateway = new SimulatedBrokerGateway(config.InitialAccountBalance, costs);
            var coordinator = new FtmoBotCoordinator(
                config,
                gateway,
                label,
                allowTrading,
                logRejections,
                brokerTp2GracePeriod: TimeSpan.Zero);

            gateway.OnPositionClosedCallback = (posId, net, includesPartials, closeUtc, reason) =>
                coordinator.NotifyPositionClosed(posId, net, includesPartials, closeUtc, reason);

            int fallbackM5Ticks = 0;

            if (primaryTimeFrame == PrimaryTimeFrame.M15)
            {
                (List<BarData> h1Seed, int h1Idx) = SliceSeedBars(data.H1Bars, H1Duration, utcStart, maxWarmupBars);
                (List<BarData> m15Seed, int m15Idx) = SliceSeedBars(data.M15Bars, M15Duration, utcStart, maxWarmupBars);
                (_, int m5Idx) = SliceSeedBars(data.M5Bars, M5Duration, utcStart, maxWarmupBars: 0);

                coordinator.SeedHistory(m15Seed, Array.Empty<BarData>(), h1Seed);

                if (m15Seed.Count > 0)
                {
                    double initBid = m15Seed[m15Seed.Count - 1].Close;
                    gateway.UpdateQuote(utcStart, initBid, initBid + costs.FixedSpreadPrice);
                }

                if ((mode == SimulationMode.M1Open || mode == SimulationMode.M1OhlcConservative) && data.M1Bars.Length > 0)
                {
                    fallbackM5Ticks = RunM15HybridLoop(
                        data,
                        coordinator,
                        gateway,
                        costs,
                        utcStart,
                        utcEnd,
                        simulateM1Ohlc: mode == SimulationMode.M1OhlcConservative,
                        ref h1Idx,
                        ref m15Idx,
                        ref m5Idx);
                }
                else
                {
                    RunM15WithM5SubBarsLoop(
                        data,
                        coordinator,
                        gateway,
                        costs,
                        utcEnd,
                        ref h1Idx,
                        ref m15Idx,
                        ref m5Idx);
                }
            }
            else
            {
                // Partition history strictly before utcStart (zero lookahead) vs active simulation bars
                (List<BarData> h1Seed, int h1Idx) = SliceSeedBars(data.H1Bars, H1Duration, utcStart, maxWarmupBars);
                (List<BarData> m15Seed, int m15Idx) = SliceSeedBars(data.M15Bars, M15Duration, utcStart, maxWarmupBars);
                (List<BarData> m5Seed, int m5Idx) = SliceSeedBars(data.M5Bars, M5Duration, utcStart, maxWarmupBars);

                coordinator.SeedHistory(m5Seed, m15Seed, h1Seed);

                if (m5Seed.Count > 0)
                {
                    double initBid = m5Seed[m5Seed.Count - 1].Close;
                    gateway.UpdateQuote(utcStart, initBid, initBid + costs.FixedSpreadPrice);
                }

                if ((mode == SimulationMode.M1Open || mode == SimulationMode.M1OhlcConservative) && data.M1Bars.Length > 0)
                {
                    fallbackM5Ticks = RunM1Loop(
                        data,
                        coordinator,
                        gateway,
                        costs,
                        utcStart,
                        utcEnd,
                        simulateM1Ohlc: mode == SimulationMode.M1OhlcConservative,
                        ref h1Idx,
                        ref m15Idx,
                        ref m5Idx);
                }
                else
                {
                    RunM5OhlcConservativeLoop(
                        data,
                        coordinator,
                        gateway,
                        costs,
                        utcStart,
                        utcEnd,
                        ref h1Idx,
                        ref m15Idx,
                        ref m5Idx);
                }
            }

            double finalEquity = gateway.MarkToMarketAtEnd();
            int openAtEnd = gateway.HasOpenPosition ? 1 : 0;
            FtmoRunSummary summary = coordinator.Audit.BuildSummary(
                utcEnd,
                "XAUUSD",
                primaryTimeFrame == PrimaryTimeFrame.M15 ? "m15" : "m5",
                gateway.Balance,
                finalEquity,
                coordinator.RiskManager.TradingDaysCount,
                openAtEnd);

            return new BacktestResult
            {
                Summary = summary,
                Trades = gateway.Trades,
                Days = ExtractSortedDays(coordinator.Audit),
                EndingBalance = gateway.Balance,
                EndingEquity = finalEquity,
                FallbackM5TicksWhileOpen = fallbackM5Ticks
            };
        }

        private static int RunM1Loop(
            MarketDataSet data,
            FtmoBotCoordinator coordinator,
            SimulatedBrokerGateway gateway,
            SimulationCostModel costs,
            DateTime utcStart,
            DateTime utcEnd,
            bool simulateM1Ohlc,
            ref int h1Idx,
            ref int m15Idx,
            ref int m5Idx)
        {
            BarData[] m1Bars = data.M1Bars;
            BarData[] m5Bars = data.M5Bars;
            int m1Idx = LowerBoundByTime(m1Bars, utcStart);
            int fallbackM5Ticks = 0;
            DateTime lastEventUtc = utcStart;

            while (true)
            {
                DateTime nextM1 = m1Idx < m1Bars.Length && m1Bars[m1Idx].TimeUtc <= utcEnd
                    ? m1Bars[m1Idx].TimeUtc
                    : DateTime.MaxValue;
                DateTime nextM5Close = m5Idx < m5Bars.Length
                    ? m5Bars[m5Idx].TimeUtc + M5Duration
                    : DateTime.MaxValue;
                if (nextM5Close > utcEnd)
                    nextM5Close = DateTime.MaxValue;

                if (nextM1 == DateTime.MaxValue && nextM5Close == DateTime.MaxValue)
                    break;

                DateTime stepTime;
                double bid;
                bool consumeM1 = false;
                BarData? currentM1Bar = null;

                if (nextM1 <= nextM5Close)
                {
                    stepTime = nextM1;
                    currentM1Bar = m1Bars[m1Idx];
                    bid = currentM1Bar.Value.Open;
                    consumeM1 = true;
                }
                else
                {
                    // No M1 bar at or before nextM5Close: evaluate M5 intrabar conservatively if position open
                    stepTime = nextM5Close;
                    BarData m5Bar = m5Bars[m5Idx];
                    if (gateway.HasOpenPosition && lastEventUtc <= m5Bar.TimeUtc)
                    {
                        fallbackM5Ticks++;
                        EvaluateConservativeIntrabarPath(m5Bar, coordinator, gateway, costs);
                    }
                    bid = m5Bar.Close;
                }

                // 1. Update market quote and settle broker SL/TP triggers before bar-close logic
                gateway.UpdateQuote(stepTime, bid, bid + costs.FixedSpreadPrice);
                gateway.CheckBrokerStopOrTakeProfit();

                // 2. Feed closed H1 and M15 bars up to stepTime
                FeedClosedHigherTimeframes(data, coordinator, stepTime, ref h1Idx, ref m15Idx);

                // 3. Process closed M5 bars up to stepTime (matching OnBarClosed)
                while (m5Idx < m5Bars.Length && m5Bars[m5Idx].TimeUtc + M5Duration <= stepTime)
                {
                    BarData closedM5 = m5Bars[m5Idx];
                    if (coordinator.M5Tracker.Current != null)
                    {
                        double atr = coordinator.M5Tracker.Current.Atr;
                        double extAtr = atr > 0
                            ? Math.Abs(closedM5.Close - coordinator.M5Tracker.Current.PacClose) / atr
                            : 0.0;
                        gateway.SetPendingEntryContext(atr, extAtr);
                    }

                    coordinator.ProcessClosedM5Bar(
                        closedM5,
                        stepTime,
                        gateway.CaptureAccountState(),
                        costs.SymbolSpec);
                    m5Idx++;
                }

                // 4. Run OnTick check at bar open
                coordinator.ProcessTickOrTimer(stepTime, gateway.CaptureAccountState(), costs.SymbolSpec);

                // 5. In M1OhlcConservative mode, replay intra-minute adverse extreme -> favorable extreme -> close
                if (simulateM1Ohlc && currentM1Bar.HasValue && gateway.HasOpenPosition)
                {
                    BarData m1 = currentM1Bar.Value;
                    int dir = coordinator.ActivePosition?.Direction ?? 0;
                    double adverse = dir == 1 ? m1.Low : m1.High;
                    double favorable = dir == 1 ? m1.High : m1.Low;

                    StepQuote(m1.TimeUtc.AddSeconds(15), adverse, costs.FixedSpreadPrice, coordinator, gateway, costs, isSyntheticIntrabarWick: true);
                    if (gateway.HasOpenPosition)
                        StepQuote(m1.TimeUtc.AddSeconds(30), favorable, costs.FixedSpreadPrice, coordinator, gateway, costs, isSyntheticIntrabarWick: true);
                    if (gateway.HasOpenPosition)
                        StepQuote(m1.TimeUtc.AddSeconds(45), m1.Close, costs.FixedSpreadPrice, coordinator, gateway, costs, isSyntheticIntrabarWick: false);
                }

                if (consumeM1)
                    m1Idx++;
                lastEventUtc = stepTime;
            }

            return fallbackM5Ticks;
        }

        private static void RunM5OhlcConservativeLoop(
            MarketDataSet data,
            FtmoBotCoordinator coordinator,
            SimulatedBrokerGateway gateway,
            SimulationCostModel costs,
            DateTime utcStart,
            DateTime utcEnd,
            ref int h1Idx,
            ref int m15Idx,
            ref int m5Idx)
        {
            BarData[] m5Bars = data.M5Bars;
            while (m5Idx < m5Bars.Length)
            {
                BarData bar = m5Bars[m5Idx];
                DateTime closeTime = bar.TimeUtc + M5Duration;
                if (closeTime < utcStart)
                {
                    m5Idx++;
                    continue;
                }
                if (closeTime > utcEnd)
                    break;

                if (gateway.HasOpenPosition)
                {
                    EvaluateConservativeIntrabarPath(bar, coordinator, gateway, costs);
                }

                gateway.UpdateQuote(closeTime, bar.Close, bar.Close + costs.FixedSpreadPrice);
                gateway.CheckBrokerStopOrTakeProfit();
                FeedClosedHigherTimeframes(data, coordinator, closeTime, ref h1Idx, ref m15Idx);

                if (coordinator.M5Tracker.Current != null)
                {
                    double atr = coordinator.M5Tracker.Current.Atr;
                    double extAtr = atr > 0
                        ? Math.Abs(bar.Close - coordinator.M5Tracker.Current.PacClose) / atr
                        : 0.0;
                    gateway.SetPendingEntryContext(atr, extAtr);
                }

                coordinator.ProcessClosedM5Bar(bar, closeTime, gateway.CaptureAccountState(), costs.SymbolSpec);
                m5Idx++;
            }
        }

        private static void EvaluateConservativeIntrabarPath(
            BarData bar,
            FtmoBotCoordinator coordinator,
            SimulatedBrokerGateway gateway,
            SimulationCostModel costs)
        {
            int dir = coordinator.ActivePosition?.Direction ?? 0;
            double spread = costs.FixedSpreadPrice;

            // Worst-case ordering: Open -> Adverse extreme -> Favorable extreme -> Close
            double p1 = bar.Open;
            double p2 = dir == 1 ? bar.Low : bar.High;
            double p3 = dir == 1 ? bar.High : bar.Low;
            double p4 = bar.Close;

            DateTime t1 = bar.TimeUtc;
            DateTime t2 = bar.TimeUtc.AddMinutes(1);
            DateTime t3 = bar.TimeUtc.AddMinutes(3);
            DateTime t4 = bar.TimeUtc.AddMinutes(5);

            StepQuote(t1, p1, spread, coordinator, gateway, costs, isSyntheticIntrabarWick: false);
            if (gateway.HasOpenPosition)
                StepQuote(t2, p2, spread, coordinator, gateway, costs, isSyntheticIntrabarWick: true);
            if (gateway.HasOpenPosition)
                StepQuote(t3, p3, spread, coordinator, gateway, costs, isSyntheticIntrabarWick: true);
            if (gateway.HasOpenPosition)
                StepQuote(t4, p4, spread, coordinator, gateway, costs, isSyntheticIntrabarWick: false);
        }

        private static void StepQuote(
            DateTime utcNow,
            double bid,
            double spread,
            FtmoBotCoordinator coordinator,
            SimulatedBrokerGateway gateway,
            SimulationCostModel costs,
            bool isSyntheticIntrabarWick = false)
        {
            gateway.UpdateQuote(utcNow, bid, bid + spread);
            gateway.CheckBrokerStopOrTakeProfit(isSyntheticIntrabarWick);
            if (gateway.HasOpenPosition)
                coordinator.ProcessTickOrTimer(utcNow, gateway.CaptureAccountState(), costs.SymbolSpec);
        }

        private static void FeedClosedHigherTimeframes(
            MarketDataSet data,
            FtmoBotCoordinator coordinator,
            DateTime utcNow,
            ref int h1Idx,
            ref int m15Idx)
        {
            FeedClosedH1Only(data.H1Bars, coordinator, utcNow, ref h1Idx);

            BarData[] m15 = data.M15Bars;
            while (m15Idx < m15.Length && m15[m15Idx].TimeUtc + M15Duration <= utcNow)
            {
                coordinator.FeedClosedM15Bar(m15[m15Idx]);
                m15Idx++;
            }
        }

        private static void FeedClosedH1Only(
            BarData[] h1,
            FtmoBotCoordinator coordinator,
            DateTime utcNow,
            ref int h1Idx)
        {
            while (h1Idx < h1.Length && h1[h1Idx].TimeUtc + H1Duration <= utcNow)
            {
                coordinator.FeedClosedH1Bar(h1[h1Idx]);
                h1Idx++;
            }
        }

        private static int RunM15HybridLoop(
            MarketDataSet data,
            FtmoBotCoordinator coordinator,
            SimulatedBrokerGateway gateway,
            SimulationCostModel costs,
            DateTime utcStart,
            DateTime utcEnd,
            bool simulateM1Ohlc,
            ref int h1Idx,
            ref int m15Idx,
            ref int m5Idx)
        {
            BarData[] m1Bars = data.M1Bars;
            BarData[] m5Bars = data.M5Bars;
            BarData[] m15Bars = data.M15Bars;
            int m1Idx = LowerBoundByTime(m1Bars, utcStart);
            int fallbackM5Ticks = 0;
            DateTime lastEventUtc = utcStart;

            while (true)
            {
                DateTime nextM1 = m1Idx < m1Bars.Length && m1Bars[m1Idx].TimeUtc <= utcEnd
                    ? m1Bars[m1Idx].TimeUtc
                    : DateTime.MaxValue;
                DateTime nextM5Close = m5Idx < m5Bars.Length && m5Bars[m5Idx].TimeUtc + M5Duration <= utcEnd
                    ? m5Bars[m5Idx].TimeUtc + M5Duration
                    : DateTime.MaxValue;
                DateTime nextM15Close = m15Idx < m15Bars.Length && m15Bars[m15Idx].TimeUtc + M15Duration <= utcEnd
                    ? m15Bars[m15Idx].TimeUtc + M15Duration
                    : DateTime.MaxValue;

                if (nextM1 == DateTime.MaxValue && nextM5Close == DateTime.MaxValue && nextM15Close == DateTime.MaxValue)
                    break;

                DateTime stepTime;
                double bid;
                bool consumeM1 = false;
                BarData? currentM1Bar = null;

                if (nextM1 <= nextM5Close && nextM1 <= nextM15Close)
                {
                    stepTime = nextM1;
                    currentM1Bar = m1Bars[m1Idx];
                    bid = currentM1Bar.Value.Open;
                    consumeM1 = true;
                }
                else if (nextM5Close <= nextM15Close)
                {
                    stepTime = nextM5Close;
                    BarData m5Bar = m5Bars[m5Idx];
                    if (gateway.HasOpenPosition && lastEventUtc <= m5Bar.TimeUtc)
                    {
                        fallbackM5Ticks++;
                        EvaluateConservativeIntrabarPath(m5Bar, coordinator, gateway, costs);
                    }
                    bid = m5Bar.Close;
                    m5Idx++;
                }
                else
                {
                    stepTime = nextM15Close;
                    BarData m15Bar = m15Bars[m15Idx];
                    if (gateway.HasOpenPosition && lastEventUtc <= m15Bar.TimeUtc)
                    {
                        fallbackM5Ticks++;
                        EvaluateConservativeIntrabarPath(m15Bar, coordinator, gateway, costs);
                    }
                    bid = m15Bar.Close;
                }

                while (m5Idx < m5Bars.Length && m5Bars[m5Idx].TimeUtc + M5Duration <= stepTime)
                {
                    BarData missedM5 = m5Bars[m5Idx];
                    if (consumeM1 && gateway.HasOpenPosition && lastEventUtc <= missedM5.TimeUtc)
                    {
                        fallbackM5Ticks++;
                        EvaluateConservativeIntrabarPath(missedM5, coordinator, gateway, costs);
                    }
                    m5Idx++;
                }

                gateway.UpdateQuote(stepTime, bid, bid + costs.FixedSpreadPrice);
                gateway.CheckBrokerStopOrTakeProfit();
                FeedClosedH1Only(data.H1Bars, coordinator, stepTime, ref h1Idx);

                while (m15Idx < m15Bars.Length && m15Bars[m15Idx].TimeUtc + M15Duration <= stepTime)
                {
                    BarData closedM15 = m15Bars[m15Idx];
                    if (coordinator.M5Tracker.Current != null)
                    {
                        double atr = coordinator.M5Tracker.Current.Atr;
                        double extAtr = atr > 0
                            ? Math.Abs(closedM15.Close - coordinator.M5Tracker.Current.PacClose) / atr
                            : 0.0;
                        gateway.SetPendingEntryContext(atr, extAtr);
                    }

                    coordinator.ProcessClosedM5Bar(
                        closedM15,
                        stepTime,
                        gateway.CaptureAccountState(),
                        costs.SymbolSpec);
                    m15Idx++;
                }

                coordinator.ProcessTickOrTimer(stepTime, gateway.CaptureAccountState(), costs.SymbolSpec);

                if (simulateM1Ohlc && currentM1Bar.HasValue && gateway.HasOpenPosition)
                {
                    BarData m1 = currentM1Bar.Value;
                    int dir = coordinator.ActivePosition?.Direction ?? 0;
                    double adverse = dir == 1 ? m1.Low : m1.High;
                    double favorable = dir == 1 ? m1.High : m1.Low;

                    StepQuote(m1.TimeUtc.AddSeconds(15), adverse, costs.FixedSpreadPrice, coordinator, gateway, costs, isSyntheticIntrabarWick: true);
                    if (gateway.HasOpenPosition)
                        StepQuote(m1.TimeUtc.AddSeconds(30), favorable, costs.FixedSpreadPrice, coordinator, gateway, costs, isSyntheticIntrabarWick: true);
                    if (gateway.HasOpenPosition)
                        StepQuote(m1.TimeUtc.AddSeconds(45), m1.Close, costs.FixedSpreadPrice, coordinator, gateway, costs, isSyntheticIntrabarWick: false);
                }

                if (consumeM1)
                    m1Idx++;
                lastEventUtc = stepTime;
            }

            return fallbackM5Ticks;
        }

        private static void RunM15WithM5SubBarsLoop(
            MarketDataSet data,
            FtmoBotCoordinator coordinator,
            SimulatedBrokerGateway gateway,
            SimulationCostModel costs,
            DateTime utcEnd,
            ref int h1Idx,
            ref int m15Idx,
            ref int m5Idx)
        {
            BarData[] m5Bars = data.M5Bars;
            BarData[] m15Bars = data.M15Bars;

            while (true)
            {
                DateTime nextM5Close = m5Idx < m5Bars.Length && m5Bars[m5Idx].TimeUtc + M5Duration <= utcEnd
                    ? m5Bars[m5Idx].TimeUtc + M5Duration
                    : DateTime.MaxValue;
                DateTime nextM15Close = m15Idx < m15Bars.Length && m15Bars[m15Idx].TimeUtc + M15Duration <= utcEnd
                    ? m15Bars[m15Idx].TimeUtc + M15Duration
                    : DateTime.MaxValue;

                if (nextM5Close == DateTime.MaxValue && nextM15Close == DateTime.MaxValue)
                    break;

                DateTime stepTime;
                double bid;

                if (nextM5Close <= nextM15Close)
                {
                    stepTime = nextM5Close;
                    BarData m5Bar = m5Bars[m5Idx];
                    if (gateway.HasOpenPosition)
                        EvaluateConservativeIntrabarPath(m5Bar, coordinator, gateway, costs);
                    bid = m5Bar.Close;
                    m5Idx++;
                }
                else
                {
                    stepTime = nextM15Close;
                    BarData m15Bar = m15Bars[m15Idx];
                    if (gateway.HasOpenPosition)
                        EvaluateConservativeIntrabarPath(m15Bar, coordinator, gateway, costs);
                    bid = m15Bar.Close;
                }

                gateway.UpdateQuote(stepTime, bid, bid + costs.FixedSpreadPrice);
                gateway.CheckBrokerStopOrTakeProfit();
                FeedClosedH1Only(data.H1Bars, coordinator, stepTime, ref h1Idx);

                bool processedPrimary = false;
                while (m15Idx < m15Bars.Length && m15Bars[m15Idx].TimeUtc + M15Duration <= stepTime)
                {
                    BarData closedM15 = m15Bars[m15Idx];
                    if (coordinator.M5Tracker.Current != null)
                    {
                        double atr = coordinator.M5Tracker.Current.Atr;
                        double extAtr = atr > 0
                            ? Math.Abs(closedM15.Close - coordinator.M5Tracker.Current.PacClose) / atr
                            : 0.0;
                        gateway.SetPendingEntryContext(atr, extAtr);
                    }

                    coordinator.ProcessClosedM5Bar(
                        closedM15,
                        stepTime,
                        gateway.CaptureAccountState(),
                        costs.SymbolSpec);
                    m15Idx++;
                    processedPrimary = true;
                }

                if (!processedPrimary && gateway.HasOpenPosition)
                    coordinator.ProcessTickOrTimer(stepTime, gateway.CaptureAccountState(), costs.SymbolSpec);
            }
        }

        private static (List<BarData> seed, int nextIndex) SliceSeedBars(
            BarData[] bars,
            TimeSpan duration,
            DateTime utcStart,
            int? maxWarmupBars)
        {
            int closedCount = 0;
            while (closedCount < bars.Length && bars[closedCount].TimeUtc + duration <= utcStart)
                closedCount++;

            int seedStart = 0;
            if (maxWarmupBars.HasValue && closedCount > maxWarmupBars.Value)
                seedStart = closedCount - maxWarmupBars.Value;

            var seed = new List<BarData>(closedCount - seedStart);
            for (int i = seedStart; i < closedCount; i++)
                seed.Add(bars[i]);

            return (seed, closedCount);
        }

        private static int LowerBoundByTime(BarData[] bars, DateTime targetUtc)
        {
            int lo = 0;
            int hi = bars.Length;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (bars[mid].TimeUtc < targetUtc)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            return lo;
        }

        private static IReadOnlyList<FtmoDayAudit> ExtractSortedDays(FtmoRunAudit audit)
        {
            var list = new List<FtmoDayAudit>(audit.Days.Count);
            foreach (FtmoDayAudit day in audit.Days.Values)
                list.Add(day);
            list.Sort((a, b) => string.CompareOrdinal(a.PragueDate, b.PragueDate));
            return list;
        }
    }
}
