using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using cAlgo.Strategies;

namespace cAlgo.Backtesting
{
    /// <summary>Holds synchronized historical bar series for MTF backtesting.</summary>
    public sealed class MarketDataSet
    {
        public BarData[] H1Bars { get; init; } = Array.Empty<BarData>();
        public BarData[] M15Bars { get; init; } = Array.Empty<BarData>();
        public BarData[] M5Bars { get; init; } = Array.Empty<BarData>();
        public BarData[] M1Bars { get; init; } = Array.Empty<BarData>();
    }

    /// <summary>Reads FTMO historical OHLCV CSV files and provides optional M1 resampling.</summary>
    public static class CsvBarLoader
    {
        /// <summary>Loads all available timeframe CSVs from <paramref name="dataDir"/>.</summary>
        public static MarketDataSet LoadFromDirectory(string dataDir)
        {
            if (string.IsNullOrWhiteSpace(dataDir) || !Directory.Exists(dataDir))
                throw new DirectoryNotFoundException($"Data directory not found: {dataDir}");

            string m1Path = Path.Combine(dataDir, "ftmo_xauusd_m1.csv");
            string m5Path = Path.Combine(dataDir, "ftmo_xauusd_m5.csv");
            string m15Path = Path.Combine(dataDir, "ftmo_xauusd_m15.csv");
            string h1Path = Path.Combine(dataDir, "ftmo_xauusd_h1.csv");

            BarData[] m1 = File.Exists(m1Path) ? LoadCsv(m1Path) : Array.Empty<BarData>();
            BarData[] m5 = File.Exists(m5Path) ? LoadCsv(m5Path) : ResampleBars(m1, TimeSpan.FromMinutes(5));
            BarData[] m15 = File.Exists(m15Path) ? LoadCsv(m15Path) : ResampleBars(m5.Length > 0 ? m5 : m1, TimeSpan.FromMinutes(15));
            BarData[] h1 = File.Exists(h1Path) ? LoadCsv(h1Path) : ResampleBars(m15.Length > 0 ? m15 : m5, TimeSpan.FromHours(1));

            return new MarketDataSet
            {
                H1Bars = h1,
                M15Bars = m15,
                M5Bars = m5,
                M1Bars = m1
            };
        }

        /// <summary>Loads an OHLCV CSV with header timestamp_utc,open,high,low,close,volume.</summary>
        public static BarData[] LoadCsv(string path)
        {
            var bars = new List<BarData>();
            DateTime? prev = null;

            using var reader = new StreamReader(path);
            string header = reader.ReadLine();
            if (header == null)
                return Array.Empty<BarData>();

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string[] parts = line.Split(',');
                if (parts.Length < 5)
                    throw new InvalidDataException($"Invalid OHLC row in {path}: {line}");

                DateTime ts = DateTime.Parse(
                    parts[0],
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                ts = DateTime.SpecifyKind(ts, DateTimeKind.Utc);

                if (prev.HasValue && ts <= prev.Value)
                    throw new InvalidDataException($"Non-ascending timestamp in {path}: {prev.Value:O} -> {ts:O}");
                prev = ts;

                double open = double.Parse(parts[1], CultureInfo.InvariantCulture);
                double high = double.Parse(parts[2], CultureInfo.InvariantCulture);
                double low = double.Parse(parts[3], CultureInfo.InvariantCulture);
                double close = double.Parse(parts[4], CultureInfo.InvariantCulture);

                bars.Add(new BarData(ts, open, high, low, close));
            }

            return bars.ToArray();
        }

        /// <summary>Aggregates finer bars into larger fixed-duration UTC OHLC buckets.</summary>
        public static BarData[] ResampleBars(IReadOnlyList<BarData> source, TimeSpan bucketDuration)
        {
            if (source == null || source.Count == 0)
                return Array.Empty<BarData>();

            long bucketTicks = bucketDuration.Ticks;
            var result = new List<BarData>();
            DateTime? curBucket = null;
            double open = 0, high = 0, low = 0, close = 0;

            for (int i = 0; i < source.Count; i++)
            {
                BarData b = source[i];
                DateTime bucketTime = new DateTime((b.TimeUtc.Ticks / bucketTicks) * bucketTicks, DateTimeKind.Utc);

                if (!curBucket.HasValue)
                {
                    curBucket = bucketTime;
                    open = b.Open;
                    high = b.High;
                    low = b.Low;
                    close = b.Close;
                }
                else if (bucketTime != curBucket.Value)
                {
                    result.Add(new BarData(curBucket.Value, open, high, low, close));
                    curBucket = bucketTime;
                    open = b.Open;
                    high = b.High;
                    low = b.Low;
                    close = b.Close;
                }
                else
                {
                    if (b.High > high) high = b.High;
                    if (b.Low < low) low = b.Low;
                    close = b.Close;
                }
            }

            if (curBucket.HasValue)
                result.Add(new BarData(curBucket.Value, open, high, low, close));

            return result.ToArray();
        }
    }
}
