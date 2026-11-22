using System;

namespace cAlgo.Strategies
{
    /// <summary>Evaluates XAUUSD M5 pullback entries with M15/H1 confluence and manages FTMO-compliant exits.</summary>
    public sealed class PullbackFtmoStrategy
    {
        private readonly StrategyConfig _config;

        public PullbackFtmoStrategy(StrategyConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _config.Validate();
        }

        /// <summary>Returns true when the UTC time falls inside the configured trading window (default 09:00-17:00 ICT).</summary>
        public bool IsWithinTradingSession(DateTime timeUtc)
        {
            TimeSpan tod = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc).TimeOfDay;
            TimeSpan start = _config.SessionStartUtc;
            TimeSpan end = _config.SessionEndUtc;

            return start < end
                ? tod >= start && tod < end
                : tod >= start || tod < end;
        }

        /// <summary>Evaluates whether a newly closed M5 bar produces a valid FTMO-compliant entry signal.</summary>
        public EntryDecision EvaluateClosedBar(
            IndicatorState m5,
            IndicatorState m15,
            IndicatorState h1,
            FtmoRiskManager riskManager,
            DateTime evaluationTimeUtc,
            double balance,
            double equity,
            double entryBid,
            double entryAsk,
            bool hasOpenPosition,
            int lastClosedBarIndex)
        {
            if (m5 == null || riskManager == null)
                return EntryDecision.Reject("Missing indicator or risk state");

            riskManager.UpdateClockAndEquity(evaluationTimeUtc, equity, balance);

            if (m5.BarIndex + 1 < _config.MinPrimaryWarmupBars)
                return EntryDecision.Reject($"M5 warmup incomplete ({m5.BarIndex + 1}/{_config.MinPrimaryWarmupBars})");

            if (_config.RequireM15Trend && (m15 == null || m15.BarIndex + 1 < _config.MinHtfWarmupBars))
                return EntryDecision.Reject("M15 warmup incomplete");

            if (_config.H1Mode != H1AlignmentMode.Off && (h1 == null || h1.BarIndex + 1 < _config.MinHtfWarmupBars))
                return EntryDecision.Reject("H1 warmup incomplete");

            if (hasOpenPosition)
                return EntryDecision.Reject("Position already open");

            if (lastClosedBarIndex >= 0 && (m5.BarIndex - lastClosedBarIndex) < _config.CooldownBarsAfterClose)
                return EntryDecision.Reject("Post-trade cooldown active");

            if (!riskManager.CanOpenNewTrade(evaluationTimeUtc, balance, equity, out string riskReason))
                return EntryDecision.Reject(riskReason);

            if (!IsWithinTradingSession(evaluationTimeUtc))
                return EntryDecision.Reject("Outside Vietnam 09:00-17:00 session (02:00-10:00 UTC)");

            if (entryBid <= 0 || entryAsk <= 0 || entryAsk < entryBid)
                return EntryDecision.Reject("Invalid bid/ask quote");

            double spread = entryAsk - entryBid;
            if (_config.MaxSpreadPrice > 0 && spread > _config.MaxSpreadPrice)
                return EntryDecision.Reject($"Spread {spread:F2} exceeds max {_config.MaxSpreadPrice:F2}");

            if (m5.Atr <= 0 || double.IsNaN(m5.Atr))
                return EntryDecision.Reject("ATR unavailable");

            if (_config.MaxSpreadToAtrRatio > 0 && spread > m5.Atr * _config.MaxSpreadToAtrRatio)
                return EntryDecision.Reject($"Spread {spread:F2} exceeds {_config.MaxSpreadToAtrRatio:P0} of ATR {m5.Atr:F2}");

            int dir = m5.ArrowDirection;
            if (dir == 0)
                return EntryDecision.Reject("No closed-bar recovery arrow");

            if (m5.Trend != dir)
                return EntryDecision.Reject("M5 trend not aligned with arrow");

            if (_config.RequireSlowEmaFilter)
            {
                bool macroAligned = dir == 1 ? m5.CalcClose > m5.SlowEma : m5.CalcClose < m5.SlowEma;
                if (!macroAligned)
                    return EntryDecision.Reject("Counter Slow EMA 600 macro filter");
            }

            double emaGap = Math.Abs(m5.FastEma - m5.MediumEma);
            if (emaGap < m5.Atr * _config.MinEmaGapAtr)
                return EntryDecision.Reject($"Ribbon gap {emaGap:F2} below min ATR threshold");

            if (!IsHtfAligned(dir, m15, h1, out string htfReason))
                return EntryDecision.Reject(htfReason);

            if (_config.RequireDirectionalRawCandle)
            {
                bool candleAligned = dir == 1 ? m5.RawClose > m5.RawOpen : m5.RawClose < m5.RawOpen;
                if (!candleAligned)
                    return EntryDecision.Reject("Raw M5 candle not directional");
            }

            double extension = Math.Abs(m5.RawClose - m5.PacClose);
            if (extension > m5.Atr * _config.MaxExtensionAtr)
                return EntryDecision.Reject($"Overextended {extension:F2} from PAC Close");

            double entryPrice = dir == 1 ? entryAsk : entryBid;
            double stopLoss = ComputeInitialStopLoss(dir, entryPrice, m5);
            double slDistance = Math.Abs(entryPrice - stopLoss);
            if (slDistance <= 0)
                return EntryDecision.Reject("Invalid SL distance");

            return new EntryDecision
            {
                ShouldEnter = true,
                Direction = dir,
                EntryPrice = entryPrice,
                StopLoss = stopLoss,
                TakeProfit1 = entryPrice + dir * slDistance * _config.Tp1R,
                TakeProfit2 = entryPrice + dir * slDistance * _config.Tp2R,
                RiskPercent = riskManager.GetEffectiveRiskPercent(equity),
                Reason = dir == 1 ? "Long PAC recovery aligned with M15/H1" : "Short PAC recovery aligned with M15/H1"
            };
        }

        /// <summary>Evaluates partial profit-taking, breakeven, trailing stops, pre-US-news flatten, and trend-flip exits.</summary>
        public PositionAction ManageOpenPosition(
            OpenPositionState position,
            IndicatorState m5,
            double currentPrice,
            DateTime? currentTimeUtc = null)
        {
            if (position == null || m5 == null || position.Direction == 0)
                return PositionAction.Hold();

            if (ShouldForceFlattenForTime(currentTimeUtc))
            {
                return new PositionAction
                {
                    Action = PositionActionType.CloseFull,
                    CloseFraction = 1.0,
                    Reason = "Pre-US-news flatten time reached"
                };
            }

            int dir = position.Direction;

            if (HasReachedTarget(dir, currentPrice, position.TakeProfit2))
            {
                return new PositionAction
                {
                    Action = PositionActionType.CloseFull,
                    CloseFraction = 1.0,
                    Reason = "TP2 runner target reached"
                };
            }

            if (!position.Tp1Hit && HasReachedTarget(dir, currentPrice, position.TakeProfit1))
            {
                double beStop = _config.MoveToBreakevenAtTp1
                    ? position.EntryPrice + dir * position.RiskDistance * _config.BreakevenOffsetR
                    : position.CurrentStopLoss;

                double nextStop = IsMoreProtective(dir, beStop, position.CurrentStopLoss)
                    ? beStop
                    : position.CurrentStopLoss;

                return new PositionAction
                {
                    Action = PositionActionType.TakePartialAndBreakeven,
                    CloseFraction = _config.PartialCloseFraction,
                    NewStopLoss = nextStop,
                    Reason = "TP1 reached: partial close and move SL to breakeven"
                };
            }

            if (_config.ExitOnOppositeTrend && m5.Trend == -dir)
            {
                return new PositionAction
                {
                    Action = PositionActionType.CloseFull,
                    CloseFraction = 1.0,
                    Reason = "M5 trend flipped opposite"
                };
            }

            if (_config.TrailMode != TrailingStopMode.None && (!_config.TrailAfterTp1Only || position.Tp1Hit))
            {
                double candidate = ComputeTrailingCandidate(dir, m5);
                bool validSide = !double.IsNaN(candidate) && (dir == 1 ? candidate < currentPrice : candidate > currentPrice);
                if (validSide && IsMoreProtective(dir, candidate, position.CurrentStopLoss))
                {
                    return new PositionAction
                    {
                        Action = PositionActionType.UpdateStopLoss,
                        NewStopLoss = candidate,
                        Reason = "Trail runner stop loss"
                    };
                }
            }

            return PositionAction.Hold();
        }

        private bool IsHtfAligned(int dir, IndicatorState m15, IndicatorState h1, out string reason)
        {
            if (_config.RequireM15Trend && m15.Trend != dir)
            {
                reason = $"M15 trend ({m15.Trend}) misaligned";
                return false;
            }

            if (_config.H1Mode == H1AlignmentMode.StrictTrend && h1.Trend != dir)
            {
                reason = $"H1 strict trend ({h1.Trend}) misaligned";
                return false;
            }

            if (_config.H1Mode == H1AlignmentMode.FastMediumBias)
            {
                bool biasOk = dir == 1 ? h1.FastEma > h1.MediumEma : h1.FastEma < h1.MediumEma;
                if (!biasOk)
                {
                    reason = "H1 Fast/Medium EMA bias misaligned";
                    return false;
                }
            }

            reason = null;
            return true;
        }

        private bool ShouldForceFlattenForTime(DateTime? currentTimeUtc)
        {
            if (!_config.ForceFlattenUtc.HasValue || !currentTimeUtc.HasValue)
                return false;

            TimeSpan tod = DateTime.SpecifyKind(currentTimeUtc.Value, DateTimeKind.Utc).TimeOfDay;
            TimeSpan flatten = _config.ForceFlattenUtc.Value;
            TimeSpan start = _config.SessionStartUtc;

            return start < flatten
                ? tod >= flatten || tod < start
                : tod >= flatten && tod < start;
        }

        private double ComputeInitialStopLoss(int dir, double entryPrice, IndicatorState m5)
        {
            double buffer = m5.Atr * _config.SlBufferAtr;
            double fractalValue = dir == 1 ? m5.LastFractalBottom : m5.LastFractalTop;
            int fractalBarIndex = dir == 1 ? m5.LastFractalBottomBarIndex : m5.LastFractalTopBarIndex;
            bool fractalFresh = !double.IsNaN(fractalValue) &&
                                (fractalBarIndex < 0 || (m5.BarIndex - fractalBarIndex) <= _config.MaxFractalAgeBars);

            double anchor = dir == 1
                ? (fractalFresh ? Math.Min(fractalValue, m5.PacLow) : m5.PacLow)
                : (fractalFresh ? Math.Max(fractalValue, m5.PacHigh) : m5.PacHigh);

            double rawSl = anchor - dir * buffer;
            double rawDistance = dir == 1 ? entryPrice - rawSl : rawSl - entryPrice;
            double clampedDistance = Math.Max(m5.Atr * _config.MinSlAtr, Math.Min(m5.Atr * _config.MaxSlAtr, rawDistance));
            return entryPrice - dir * clampedDistance;
        }

        private double ComputeTrailingCandidate(int dir, IndicatorState m5)
        {
            double buffer = m5.Atr * _config.SlBufferAtr;
            double pacBand = dir == 1 ? m5.PacLow - buffer : m5.PacHigh + buffer;
            double fractalBand = dir == 1
                ? (double.IsNaN(m5.LastFractalBottom) ? double.NaN : m5.LastFractalBottom - buffer)
                : (double.IsNaN(m5.LastFractalTop) ? double.NaN : m5.LastFractalTop + buffer);

            switch (_config.TrailMode)
            {
                case TrailingStopMode.PacOppositeBand:
                    return pacBand;
                case TrailingStopMode.ConfirmedFractal:
                    return fractalBand;
                case TrailingStopMode.TightestOfPacAndFractal:
                    if (double.IsNaN(fractalBand))
                        return pacBand;
                    return dir == 1 ? Math.Max(pacBand, fractalBand) : Math.Min(pacBand, fractalBand);
                default:
                    return double.NaN;
            }
        }

        private static bool HasReachedTarget(int dir, double price, double target)
        {
            return dir == 1 ? price >= target : price <= target;
        }

        private static bool IsMoreProtective(int dir, double candidate, double currentSl)
        {
            const double epsilon = 1e-9;
            return dir == 1 ? candidate > currentSl + epsilon : candidate < currentSl - epsilon;
        }
    }
}
