using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using cAlgo.Indicators;

namespace ScalpingPullbackBot.Trading
{
    public enum EvaluationPhase { Challenge, Verification, Funded }
    public enum ExitModel { PartialAndTrail, FixedTwoRBaseline }

    internal readonly struct Candle
    {
        internal Candle(DateTime time, double open, double high, double low, double close)
        { Time = DateTime.SpecifyKind(time, DateTimeKind.Utc); Open = open; High = high; Low = low; Close = close; }
        internal DateTime Time { get; }
        internal double Open { get; }
        internal double High { get; }
        internal double Low { get; }
        internal double Close { get; }
    }

    internal sealed class SignalSettings
    {
        internal int Pac = 34, Fast = 89, Medium = 200, Lookback = 3;
        internal bool HeikinAshi, IdealFractals = false;
        internal int Warmup => 5 * Math.Max(Medium, Math.Max(Fast, Pac));
    }

    internal sealed class Frame
    {
        internal Candle Raw;
        internal int Index, Trend, Trade, Recovery;
        internal double HaOpen, HaClose, Fast, Medium, Upper, Lower, Center, Atr;
        internal int SinceBelow, SinceAbove;
    }

    internal readonly struct Pivot
    {
        internal Pivot(int index, int confirmed, double price) { Index = index; Confirmed = confirmed; Price = price; }
        internal int Index { get; }
        internal int Confirmed { get; }
        internal double Price { get; }
    }

    // Streaming, closed-candle calculations. Chart rendering and broker execution stay outside this class.
    internal sealed class SignalEngine
    {
        private readonly SignalSettings _settings;
        internal readonly List<Frame> Frames = new List<Frame>();
        internal readonly List<Pivot> Highs = new List<Pivot>();
        internal readonly List<Pivot> Lows = new List<Pivot>();
        internal SignalEngine(SignalSettings settings) { _settings = settings; }
        internal bool Ready => Frames.Count >= _settings.Warmup;

        internal Frame Add(Candle raw)
        {
            if (!double.IsFinite(raw.Open) || !double.IsFinite(raw.High) || !double.IsFinite(raw.Low) ||
                !double.IsFinite(raw.Close) || raw.Low <= 0 || raw.Low > Math.Min(raw.Open, raw.Close) ||
                raw.High < Math.Max(raw.Open, raw.Close) || (Frames.Count > 0 && raw.Time <= Frames[^1].Raw.Time))
                throw new ArgumentException("Invalid or unordered candle.");
            int n = Frames.Count;
            Frame p = n == 0 ? null : Frames[^1];
            var f = new Frame { Raw = raw, Index = n };
            f.HaClose = ScalpingMath.HaClose(raw.Open, raw.High, raw.Low, raw.Close);
            f.HaOpen = p == null ? ScalpingMath.FirstHaOpen(raw.Open, raw.Close) : ScalpingMath.HaOpen(p.HaOpen, p.HaClose);
            double open = _settings.HeikinAshi ? f.HaOpen : raw.Open;
            double close = _settings.HeikinAshi ? f.HaClose : raw.Close;
            double high = _settings.HeikinAshi ? Math.Max(raw.High, Math.Max(f.HaOpen, f.HaClose)) : raw.High;
            double low = _settings.HeikinAshi ? Math.Min(raw.Low, Math.Min(f.HaOpen, f.HaClose)) : raw.Low;
            f.Fast = ScalpingMath.Ema(p?.Fast ?? double.NaN, close, _settings.Fast);
            f.Medium = ScalpingMath.Ema(p?.Medium ?? double.NaN, close, _settings.Medium);
            f.Upper = ScalpingMath.Ema(p?.Upper ?? double.NaN, high, _settings.Pac);
            f.Lower = ScalpingMath.Ema(p?.Lower ?? double.NaN, low, _settings.Pac);
            f.Center = ScalpingMath.Ema(p?.Center ?? double.NaN, close, _settings.Pac);
            f.Trend = ScalpingMath.Trend(f.Fast, f.Medium, f.Upper, f.Lower);
            f.SinceBelow = ScalpingMath.BarsSince(close < f.Center, p?.SinceBelow ?? -1);
            f.SinceAbove = ScalpingMath.BarsSince(close > f.Center, p?.SinceAbove ?? -1);
            bool buy = f.Trend == 1 && ScalpingMath.PacExitUp(open, close, f.Upper, f.SinceBelow, _settings.Lookback);
            bool sell = f.Trend == -1 && ScalpingMath.PacExitDown(open, close, f.Lower, f.SinceAbove, _settings.Lookback);
            f.Trade = ScalpingMath.AdvanceTrade(p?.Trade ?? 0, close, f.Center, buy, sell);
            f.Recovery = ScalpingMath.ArrowDirection(p?.Trade ?? 0, f.Trade);
            double tr = p == null ? raw.High - raw.Low : Math.Max(raw.High - raw.Low,
                Math.Max(Math.Abs(raw.High - p.Raw.Close), Math.Abs(raw.Low - p.Raw.Close)));
            f.Atr = p == null ? tr : p.Atr + (tr - p.Atr) / 14.0;
            Frames.Add(f);
            if (n >= 4)
            {
                if (ScalpingMath.IsTop(i => Frames[i].Raw.High, n, _settings.IdealFractals))
                    Highs.Add(new Pivot(n - 2, n, Frames[n - 2].Raw.High));
                if (ScalpingMath.IsBottom(i => Frames[i].Raw.Low, n, _settings.IdealFractals))
                    Lows.Add(new Pivot(n - 2, n, Frames[n - 2].Raw.Low));
            }
            return f;
        }

        internal string EntryReason(Frame signal, double bid, double ask, double bufferAtr, out double stop)
        {
            stop = double.NaN;
            if (!Ready) return "history warmup";
            int d = signal.Recovery;
            if (d == 0 || signal.Index != Frames.Count - 1) return "no new closed recovery arrow";
            double atr = signal.Atr, spread = ask - bid;
            if (!double.IsFinite(atr) || atr <= 0 || !double.IsFinite(bid) || !double.IsFinite(ask) ||
                bid <= 0 || spread < 0) return "invalid quote/ATR";
            int sinceCross = d == 1 ? signal.SinceBelow : signal.SinceAbove;
            if (sinceCross < 0 || sinceCross > _settings.Lookback || signal.Index < sinceCross)
                return "missing PAC center cross";
            int start = signal.Index - sinceCross;
            double extreme = d == 1 ? Frames.Skip(start).Min(x => x.Raw.Low) : Frames.Skip(start).Max(x => x.Raw.High);
            double buffer = Math.Max(2 * spread, bufferAtr * atr);
            stop = extreme - d * buffer;
            return null;
        }

    }

    internal static class TradingClock
    {
        internal static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
        internal static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
        internal static DateTime Day(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(Utc(utc), Prague).Date;
        internal static DateTime DayStart(DateTime utc) => TimeZoneInfo.ConvertTimeToUtc(Day(utc), Prague);
    }

    internal static class TradeMath
    {
        internal static double WidenStop(double structural, int direction, double exitQuote, double minimumDistance, double tick)
        {
            if (!double.IsFinite(structural) || !double.IsFinite(exitQuote) || !double.IsFinite(minimumDistance) ||
                direction != 1 && direction != -1 || tick <= 0 || minimumDistance < 0) return double.NaN;
            double brokerLimit = exitQuote - direction * (Math.Max(minimumDistance, tick) + tick);
            return direction == 1 ? Math.Min(structural, brokerLimit) : Math.Max(structural, brokerLimit);
        }
        internal static double NormalizeDown(double volume, double step) => Math.Floor((volume + step * 1e-9) / step) * step;
        internal static double Size(double budget, double distance, double valuePerPriceUnit, double roundTripCostPerUnit,
            double slipPrice, double step, double min, double max)
        {
            double perUnit = (distance + slipPrice) * valuePerPriceUnit + roundTripCostPerUnit;
            if (!double.IsFinite(perUnit) || perUnit <= 0 || step <= 0 || distance <= 0 || budget <= 0) return 0;
            double size = NormalizeDown(Math.Min(max, budget / perUnit), step);
            double half = NormalizeDown(size / 2, step);
            return half >= min && size - half >= min ? size : 0;
        }
        internal static double EstimatedRisk(double volume, double distance, double valuePerPriceUnit, double costPerUnit, double slipPrice)
            => volume * ((distance + slipPrice) * valuePerPriceUnit + costPerUnit);
        internal static double BreakEven(int direction, double entry, double costPerUnit, double valuePerPriceUnit)
            => entry + direction * costPerUnit / valuePerPriceUnit;
        internal static bool NotWidened(int direction, double current, double original, double tick)
            => (current - original) * direction >= -tick / 2;
        internal static bool Tightens(int direction, double? current, double next, double bid, double ask)
            => double.IsFinite(next) && (direction == 1 ? next < bid && (!current.HasValue || next > current.Value) :
                next > ask && (!current.HasValue || next < current.Value));
    }

    internal sealed class TradeMetadata
    {
        internal double OriginalVolume, InitialStop, PlannedRisk, OriginalQuote;
        internal DateTime SignalUtc;
        internal string Encode() => string.Join("|", "SPF1", SignalUtc.Ticks.ToString(CultureInfo.InvariantCulture),
            F(OriginalVolume), F(InitialStop), F(PlannedRisk), F(OriginalQuote));
        private static string F(double x) => x.ToString("R", CultureInfo.InvariantCulture);
        internal static bool TryParse(string text, out TradeMetadata metadata)
        {
            metadata = null;
            var p = (text ?? "").Split('|');
            if (p.Length != 6 || p[0] != "SPF1" || !long.TryParse(p[1], out long ticks) || ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return false;
            var n = new double[4];
            for (int i = 0; i < 4; i++)
                if (!double.TryParse(p[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]) || !double.IsFinite(n[i]) || n[i] <= 0) return false;
            metadata = new TradeMetadata { SignalUtc = new DateTime(ticks, DateTimeKind.Utc), OriginalVolume = n[0],
                InitialStop = n[1], PlannedRisk = n[2], OriginalQuote = n[3] };
            return true;
        }
    }

    internal static class PositionRecovery
    {
        // cTrader may publish a closing deal before its open-position snapshot is updated.
        internal static bool SettlementLag(string comment, double remaining, double closed, double step, out bool fullyClosed)
        {
            fullyClosed = false;
            if (!TradeMetadata.TryParse(comment, out var metadata) || closed <= 0 || step <= 0) return false;
            if (remaining + closed <= metadata.OriginalVolume + step / 2) return false;
            fullyClosed = closed >= metadata.OriginalVolume - step / 2;
            return true;
        }

        internal static bool Reconcile(string comment, DateTime entryTime, double entry, int direction,
            double remaining, double closed, double budget, double step, double minimum,
            out TradeMetadata metadata, out bool partialDone)
        {
            partialDone = false;
            if (!TradeMetadata.TryParse(comment, out metadata) || metadata.SignalUtc > entryTime ||
                metadata.PlannedRisk > budget + .01 || (entry - metadata.InitialStop) * direction <= 0 ||
                Math.Abs(metadata.OriginalVolume - remaining - closed) > step / 2) return false;
            double half = TradeMath.NormalizeDown(metadata.OriginalVolume / 2, step);
            if (half < minimum || metadata.OriginalVolume - half < minimum) return false;
            if (Math.Abs(closed) < step / 2) return true;
            partialDone = Math.Abs(closed - half) < step / 2;
            return partialDone;
        }
    }

    internal sealed class LedgerRow
    {
        internal long PositionId, DealId = 0;
        internal DateTime EntryUtc, CloseUtc;
        internal double Net, Volume;
        internal string Label, Symbol, Comment = null;
    }
    internal sealed class OpenTrade
    {
        internal long Id;
        internal DateTime EntryUtc;
        internal string Label, Symbol, Comment = null;
    }

    internal sealed class AccountSnapshot
    {
        internal double DayBalance, HistoryNet;
        internal int EntriesToday, TradingDays, ConsecutiveLosses;
        internal bool LossPauseToday, ForeignActivity, ReviewSeen;
        internal static AccountSnapshot Build(DateTime now, double balance, double initial, double reviewLoss,
            IEnumerable<LedgerRow> history, IEnumerable<OpenTrade> open, string label, string symbol)
        {
            var rows = history.OrderBy(x => x.CloseUtc).ToArray();
            var positions = open.ToArray();
            DateTime day = TradingClock.Day(now);
            var s = new AccountSnapshot { DayBalance = balance - rows.Where(x => TradingClock.Day(x.CloseUtc) == day).Sum(x => x.Net), HistoryNet = rows.Sum(x => x.Net) };
            s.ForeignActivity = rows.Any(x => x.Label != label || x.Symbol != symbol) || positions.Any(x => x.Label != label || x.Symbol != symbol);
            var all = rows.Select(x => (x.PositionId, x.EntryUtc)).Concat(positions.Select(x => (x.Id, x.EntryUtc))).Distinct().ToArray();
            s.EntriesToday = all.Count(x => TradingClock.Day(x.EntryUtc) == day);
            s.TradingDays = all.Select(x => TradingClock.Day(x.EntryUtc)).Distinct().Count();
            var openIds = new HashSet<long>(positions.Select(x => x.Id));
            var ideas = rows.GroupBy(x => x.PositionId).Where(g => !openIds.Contains(g.Key))
                .Select(g => new { Close = g.Max(x => x.CloseUtc), Net = g.Sum(x => x.Net) }).OrderBy(x => x.Close);
            int streak = 0;
            foreach (var idea in ideas)
            {
                streak = idea.Net < -1e-8 ? streak + 1 : 0;
                if (streak >= 3 && TradingClock.Day(idea.Close) == day) s.LossPauseToday = true;
            }
            s.ConsecutiveLosses = streak;
            double running = initial;
            foreach (var row in rows) { running += row.Net; if (running <= initial - reviewLoss) s.ReviewSeen = true; }
            return s;
        }
    }

    internal sealed class RiskPolicy
    {
        internal double Initial = 100000, DailyCap = 1000, ReviewLoss = 4000, Safety = 250, TargetBuffer = 100;
        internal int MaxEntries = 4;
        internal EvaluationPhase Phase;
        internal double Target => Phase == EvaluationPhase.Challenge ? 10000 : Phase == EvaluationPhase.Verification ? 5000 : double.PositiveInfinity;
        internal bool PhaseTargetReached(double netLiquidationEquity, double balance, bool flat)
            => netLiquidationEquity >= Initial + Target + TargetBuffer || flat && balance >= Initial + Target;
        internal string Emergency(AccountSnapshot a, double equity)
        {
            if (equity <= Initial - ReviewLoss || a.ReviewSeen) return "total drawdown review lock";
            if (equity <= a.DayBalance - DailyCap) return "internal daily equity loss cap";
            if (equity <= Math.Max(Initial * .90, a.DayBalance - Initial * .05) + Safety) return "FTMO safety floor";
            return null;
        }
        internal string EntryBlock(AccountSnapshot a, double equity, double proposedRisk)
        {
            string emergency = Emergency(a, equity);
            if (emergency != null) return emergency;
            if (a.ForeignActivity) return "account is not dedicated to this bot";
            if (a.LossPauseToday) return "three consecutive losing ideas";
            if (a.EntriesToday >= MaxEntries) return "daily entry count";
            if (equity - proposedRisk < a.DayBalance - DailyCap) return "projected internal daily cap";
            if (equity - proposedRisk < Math.Max(Initial * .90, a.DayBalance - Initial * .05) + Safety) return "projected FTMO safety margin";
            if (equity - proposedRisk <= Initial - ReviewLoss) return "projected review threshold";
            return null;
        }
    }

    internal static class RecoveryRules
    {
        internal static DateTime BlockedDay(DateTime now, AccountSnapshot account, IEnumerable<LedgerRow> rows, int openCount)
            => account.EntriesToday > 0 || rows.Any(r => TradingClock.Day(r.CloseUtc) == TradingClock.Day(now)) || openCount > 0
                ? TradingClock.Day(now) : DateTime.MinValue;
    }

    internal sealed class RetryBudget
    {
        private readonly Dictionary<string, (int Failures, DateTime Next)> _attempts = new Dictionary<string, (int, DateTime)>();
        internal bool CanAttempt(string key, DateTime now) => !_attempts.TryGetValue(key, out var a) || a.Failures < 3 && now >= a.Next;
        internal void Failed(string key, DateTime now)
        { _attempts.TryGetValue(key, out var a); _attempts[key] = (a.Failures + 1, now.AddSeconds(10)); }
        internal void Succeeded(string key) { _attempts.Remove(key); }
        internal bool Exhausted(string key) => _attempts.TryGetValue(key, out var a) && a.Failures >= 3;
    }
}
