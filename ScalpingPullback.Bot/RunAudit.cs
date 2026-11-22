using System;
using System.Collections.Generic;

namespace ScalpingPullbackBot.Trading
{
    internal sealed class DayAudit
    {
        public DateTime DayUtc { get; set; }
        public double FirstEquity { get; set; }
        public double LastEquity { get; set; }
        public double MinEquity { get; set; }
        public double MaxEquity { get; set; }
        public double MaxDrawdown { get; set; }
        public double DayStartBalance { get; set; }
        public bool FtmoBreachSeen { get; set; }
        public long Samples { get; set; }
    }

    internal sealed class RunAudit
    {
        internal DateTime StartedUtc { get; private set; }
        internal DateTime EndedUtc { get; private set; }
        internal double MaxDrawdown { get; private set; }
        internal bool FtmoBreachSeen { get; private set; }
        internal long Samples { get; private set; }
        internal readonly Dictionary<DateTime, DayAudit> Days = new Dictionary<DateTime, DayAudit>();
        private double _peak;
        internal void Observe(DateTime utc, double equity, double dayBalance, double initial)
        {
            if (!double.IsFinite(equity) || !double.IsFinite(dayBalance)) throw new ArgumentException("Non-finite account equity.");
            if (Samples == 0) { StartedUtc = utc; _peak = initial; }
            EndedUtc = utc; Samples++;
            _peak = Math.Max(_peak, equity); MaxDrawdown = Math.Max(MaxDrawdown, _peak - equity);
            bool breach = equity < initial * .9 || equity < dayBalance - initial * .05;
            FtmoBreachSeen |= breach;
            DateTime day = TradingClock.DayStart(utc);
            if (!Days.TryGetValue(day, out var d))
            {
                d = new DayAudit { DayUtc = day, FirstEquity = equity, MinEquity = equity,
                    MaxEquity = Math.Max(dayBalance, equity), DayStartBalance = dayBalance };
                Days.Add(day, d);
            }
            d.LastEquity = equity; d.MinEquity = Math.Min(d.MinEquity, equity); d.MaxEquity = Math.Max(d.MaxEquity, equity);
            d.MaxDrawdown = Math.Max(d.MaxDrawdown, d.MaxEquity - equity);
            d.FtmoBreachSeen |= breach; d.Samples++;
        }
    }
}
