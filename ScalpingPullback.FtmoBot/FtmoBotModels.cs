using System;
using System.Globalization;

namespace cAlgo.Robots
{
    /// <summary>Broker symbol specification values required for sizing and stop validation.</summary>
    public sealed class BrokerSymbolSpec
    {
        public double TickSize { get; init; } = 0.01;
        public double TickValuePerUnit { get; init; } = 0.01;
        public double PipSize { get; init; } = 0.01;
        public double VolumeStep { get; init; } = 1.0;
        public double MinVolume { get; init; } = 1.0;
        public double MaxVolume { get; init; } = 10000.0;
        public double MinStopDistancePrice { get; init; } = 0.01;
    }

    /// <summary>Live account and quote snapshot passed into the coordinator.</summary>
    public sealed class MarketAccountState
    {
        public double Balance { get; init; }
        public double Equity { get; init; }
        public double FreeMargin { get; init; }
        public double Bid { get; init; }
        public double Ask { get; init; }
        public bool IsMarketOpen { get; init; } = true;
    }

    /// <summary>Result of submitting a market entry order through the broker gateway.</summary>
    public sealed class ExecutionOrderResult
    {
        public bool IsSuccessful { get; init; }
        public long PositionId { get; init; }
        public double EntryPrice { get; init; }
        public double VolumeInUnits { get; init; }
        public double? StopLoss { get; init; }
        public double? TakeProfit { get; init; }
        public string Error { get; init; }
    }

    /// <summary>Result of a position modification, partial close, or full close action.</summary>
    public sealed class ExecutionActionResult
    {
        public bool IsSuccessful { get; init; }
        public bool PositionAlreadyClosed { get; init; }
        public double RealizedNetProfit { get; init; }
        public string Error { get; init; }
    }

    /// <summary>Abstraction over cTrader order and logging APIs for deterministic testing.</summary>
    public interface IBotExecutionGateway
    {
        ExecutionOrderResult OpenMarketPosition(
            int direction,
            double volumeInUnits,
            double stopLossPrice,
            double? takeProfitPrice,
            string label,
            string comment);

        ExecutionActionResult ClosePositionFull(long positionId, string reason);

        ExecutionActionResult ClosePositionPartial(long positionId, double volumeInUnits, string reason);

        ExecutionActionResult ModifyPositionStopLoss(
            long positionId,
            double newStopLossPrice,
            double? takeProfitPrice,
            string reason);

        bool HasSufficientMargin(int direction, double volumeInUnits);

        void Log(string message);
    }

    /// <summary>Encodes and decodes initial risk levels in cTrader position comments for restart recovery.</summary>
    public sealed class PositionCommentMetadata
    {
        public double InitialStopLoss { get; init; }
        public double TakeProfit1 { get; init; }
        public double TakeProfit2 { get; init; }
        public double InitialVolumeUnits { get; init; }

        public string Encode()
        {
            double tp1Out = IsPositiveFinite(TakeProfit1) ? TakeProfit1 : 0.0;
            double tp2Out = IsPositiveFinite(TakeProfit2) ? TakeProfit2 : 0.0;
            return string.Format(
                CultureInfo.InvariantCulture,
                "SL={0:G17}|TP1={1:G17}|TP2={2:G17}|V0={3:G17}",
                InitialStopLoss,
                tp1Out,
                tp2Out,
                InitialVolumeUnits);
        }

        public static bool TryParse(string comment, out PositionCommentMetadata metadata)
        {
            metadata = null;
            if (string.IsNullOrWhiteSpace(comment))
                return false;

            double sl = double.NaN;
            double tp1 = double.NaN;
            double tp2 = double.NaN;
            double v0 = double.NaN;

            string[] parts = comment.Split('|', StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                int eq = part.IndexOf('=');
                if (eq <= 0 || eq >= part.Length - 1)
                    continue;

                string key = part.Substring(0, eq).Trim();
                string rawVal = part.Substring(eq + 1).Trim();
                if (!double.TryParse(rawVal, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
                    continue;

                switch (key)
                {
                    case "SL":
                        sl = val;
                        break;
                    case "TP1":
                        tp1 = val;
                        break;
                    case "TP2":
                        tp2 = val;
                        break;
                    case "V0":
                        v0 = val;
                        break;
                }
            }

            if (!IsPositiveFinite(sl) || !IsNonNegativeFinite(tp1) || !IsNonNegativeFinite(tp2) || !IsPositiveFinite(v0))
                return false;

            metadata = new PositionCommentMetadata
            {
                InitialStopLoss = sl,
                TakeProfit1 = tp1 > 0 ? tp1 : double.NaN,
                TakeProfit2 = tp2 > 0 ? tp2 : double.NaN,
                InitialVolumeUnits = v0
            };
            return true;
        }

        private static bool IsPositiveFinite(double value)
        {
            return double.IsFinite(value) && value > 0;
        }

        private static bool IsNonNegativeFinite(double value)
        {
            return double.IsFinite(value) && value >= 0;
        }
    }

    /// <summary>Helpers for closed-bar validation, tick rounding, and broker stop constraints.</summary>
    public static class BarFeedHelper
    {
        private const double TickEpsilon = 1e-9;

        /// <summary>Returns true only when the bar at <paramref name="index"/> is fully closed at <paramref name="nowUtc"/>.</summary>
        public static bool IsBarClosed(int index, int totalBars, DateTime barOpenUtc, TimeSpan duration, DateTime nowUtc)
        {
            if (index < 0 || index >= totalBars)
                return false;

            if (index < totalBars - 1)
                return true;

            DateTime utcOpen = DateTime.SpecifyKind(barOpenUtc, DateTimeKind.Utc);
            DateTime utcNow = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            return utcOpen + duration <= utcNow;
        }

        /// <summary>Rounds a stop loss outward to the nearest valid price tick.</summary>
        public static double NormalizeStopLoss(int direction, double stopPrice, double tickSize)
        {
            if (tickSize <= 0 || !double.IsFinite(tickSize) || !double.IsFinite(stopPrice))
                return stopPrice;

            double ticks = stopPrice / tickSize;
            double roundedTicks = direction == 1
                ? Math.Floor(ticks + TickEpsilon)
                : Math.Ceiling(ticks - TickEpsilon);
            return roundedTicks * tickSize;
        }

        /// <summary>Rounds a take-profit target to the nearest valid price tick.</summary>
        public static double NormalizeTakeProfit(int direction, double tpPrice, double tickSize)
        {
            if (tickSize <= 0 || !double.IsFinite(tickSize) || !double.IsFinite(tpPrice))
                return tpPrice;

            _ = direction;
            return Math.Round(tpPrice / tickSize, MidpointRounding.AwayFromZero) * tickSize;
        }

        /// <summary>Returns true only if <paramref name="candidateSl"/> tightens protection by at least half a tick.</summary>
        public static bool IsMoreProtectiveByTick(int direction, double candidateSl, double currentSl, double tickSize)
        {
            if (!double.IsFinite(candidateSl) || !double.IsFinite(currentSl))
                return false;

            double minGain = tickSize > 0 ? tickSize * 0.5 : TickEpsilon;
            return direction == 1
                ? candidateSl >= currentSl + minGain
                : candidateSl <= currentSl - minGain;
        }

        /// <summary>Checks whether <paramref name="stopPrice"/> satisfies the broker's minimum stop distance from <paramref name="exitPrice"/>.</summary>
        public static bool IsBrokerStopValid(
            int direction,
            double stopPrice,
            double exitPrice,
            double minStopDistancePrice,
            double tickSize)
        {
            if (!double.IsFinite(stopPrice) || !double.IsFinite(exitPrice) || direction == 0)
                return false;

            double minDistance = Math.Max(minStopDistancePrice, tickSize > 0 ? tickSize : 0.0);
            double distance = (exitPrice - stopPrice) * direction;
            return distance >= minDistance - TickEpsilon;
        }
    }
}
