using System;
using System.Collections.Generic;

namespace cAlgo.Strategies
{
    /// <summary>Evaluates XAUUSD M5 fractal pullback and PAC recovery entries with HTF alignment and FTMO risk management.</summary>
    public sealed class PullbackFtmoStrategy
    {
        private readonly StrategyConfig _config;

        public PullbackFtmoStrategy(StrategyConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _config.Validate();
        }

        /// <summary>Returns the raw directional signal (+1 Buy, -1 Sell, 0 None/Ambiguous) for the active EntryMode.</summary>
        public int GetRawSignalDirection(IndicatorState m5)
        {
            if (m5 == null)
                return 0;

            if (_config.EntryMode == EntrySignalMode.PacRecoveryArrow)
                return m5.ArrowDirection;

            if (m5.NewBottomFractalConfirmed && m5.NewTopFractalConfirmed)
                return 0;

            return m5.NewBottomFractalConfirmed ? 1 : m5.NewTopFractalConfirmed ? -1 : 0;
        }

        /// <summary>Returns true if the closed M5 bar produced any raw signal candidate (including ambiguous simultaneous pivots).</summary>
        public bool HasRawSignalCandidate(IndicatorState m5)
        {
            if (GetRawSignalDirection(m5) != 0)
                return true;

            return _config.EntryMode == EntrySignalMode.FractalPullback &&
                   m5 != null &&
                   m5.NewTopFractalConfirmed &&
                   m5.NewBottomFractalConfirmed;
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

        /// <summary>Returns true when weekend flattening is enabled and UTC time is in the Friday-to-Sunday gap window.</summary>
        public bool IsInWeekendFlattenWindow(DateTime timeUtc)
        {
            if (!_config.EnableWeekendFlatten)
                return false;

            DateTime utc = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc);
            return (utc.DayOfWeek == DayOfWeek.Friday && utc.TimeOfDay >= _config.WeekendFlattenUtc) ||
                   utc.DayOfWeek == DayOfWeek.Saturday ||
                   (utc.DayOfWeek == DayOfWeek.Sunday && utc.TimeOfDay < TimeSpan.FromHours(22));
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

            int requiredM5Warmup = _config.RequireSlowEmaFilter
                ? Math.Max(_config.MinPrimaryWarmupBars, _config.SlowEmaLength)
                : _config.MinPrimaryWarmupBars;
            if (m5.BarIndex + 1 < requiredM5Warmup)
                return EntryDecision.Reject($"M5 warmup incomplete ({m5.BarIndex + 1}/{requiredM5Warmup})");

            if (_config.M15Mode != M15AlignmentMode.Off && (m15 == null || m15.BarIndex + 1 < _config.MinHtfWarmupBars))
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

            if (IsInWeekendFlattenWindow(evaluationTimeUtc))
                return EntryDecision.Reject("Weekend flatten window active");

            if (entryBid <= 0 || entryAsk <= 0 || entryAsk < entryBid)
                return EntryDecision.Reject("Invalid bid/ask quote");

            double spread = entryAsk - entryBid;
            if (_config.MaxSpreadPrice > 0 && spread > _config.MaxSpreadPrice)
                return EntryDecision.Reject($"Spread {spread:F2} exceeds max {_config.MaxSpreadPrice:F2}");

            if (m5.Atr <= 0 || double.IsNaN(m5.Atr))
                return EntryDecision.Reject("ATR unavailable");

            if (_config.MaxSpreadToAtrRatio > 0 && spread > m5.Atr * _config.MaxSpreadToAtrRatio)
                return EntryDecision.Reject($"Spread {spread:F2} exceeds {_config.MaxSpreadToAtrRatio:P0} of ATR {m5.Atr:F2}");

            if (!TryResolveDirection(m5, out int dir, out string signalReject))
                return EntryDecision.Reject(signalReject);

            if (!IsM5TrendAligned(dir, m5, out string m5TrendReject))
                return EntryDecision.Reject(m5TrendReject);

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

            if (!PassesEntryQualityGate(dir, m5, out string qualityReject))
                return EntryDecision.Reject(qualityReject);

            double entryPrice = dir == 1 ? entryAsk : entryBid;
            if (!TryComputeStopAndTargets(dir, entryPrice, m5, m15, out double stopLoss, out double tp1, out double tp2, out string slTpReject))
                return EntryDecision.Reject(slTpReject);

            return new EntryDecision
            {
                ShouldEnter = true,
                Direction = dir,
                EntryPrice = entryPrice,
                StopLoss = stopLoss,
                TakeProfit1 = tp1,
                TakeProfit2 = tp2,
                RiskPercent = riskManager.GetEffectiveRiskPercent(equity),
                Reason = BuildEntryReason(dir)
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

            if (currentTimeUtc.HasValue && IsInWeekendFlattenWindow(currentTimeUtc.Value))
            {
                return new PositionAction
                {
                    Action = PositionActionType.CloseFull,
                    CloseFraction = 1.0,
                    Reason = "Weekend flatten time reached"
                };
            }

            int dir = position.Direction;

            if (_config.EnableHardTp2 &&
                double.IsFinite(position.TakeProfit2) &&
                HasReachedTarget(dir, currentPrice, position.TakeProfit2))
            {
                return new PositionAction
                {
                    Action = PositionActionType.CloseFull,
                    CloseFraction = 1.0,
                    Reason = "TP2 runner target reached"
                };
            }

            if (_config.EnableTp1Partial &&
                !position.Tp1Hit &&
                double.IsFinite(position.TakeProfit1) &&
                HasReachedTarget(dir, currentPrice, position.TakeProfit1))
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

            if (!position.Tp1Hit && _config.BreakevenTriggerR > 0 && position.RiskDistance > 0)
            {
                double beTrigger = position.EntryPrice + dir * position.RiskDistance * _config.BreakevenTriggerR;
                if (HasReachedTarget(dir, currentPrice, beTrigger))
                {
                    double beStop = position.EntryPrice + dir * position.RiskDistance * _config.BreakevenOffsetR;
                    if (!_config.TrailAfterTp1Only && _config.TrailMode != TrailingStopMode.None)
                    {
                        double trailCandidate = ComputeTrailingCandidate(dir, m5);
                        if (!double.IsNaN(trailCandidate) &&
                            (dir == 1 ? trailCandidate < currentPrice : trailCandidate > currentPrice) &&
                            IsMoreProtective(dir, trailCandidate, beStop) &&
                            IsMoreProtective(dir, trailCandidate, position.CurrentStopLoss))
                        {
                            return new PositionAction
                            {
                                Action = PositionActionType.UpdateStopLoss,
                                NewStopLoss = trailCandidate,
                                Reason = "Trail runner stop loss"
                            };
                        }
                    }

                    bool validSide = dir == 1 ? beStop < currentPrice : beStop > currentPrice;
                    if (validSide && IsMoreProtective(dir, beStop, position.CurrentStopLoss))
                    {
                        return new PositionAction
                        {
                            Action = PositionActionType.UpdateStopLoss,
                            NewStopLoss = beStop,
                            Reason = "Breakeven trigger reached: move SL to breakeven"
                        };
                    }
                }
            }

            if (_config.TrailMode != TrailingStopMode.None &&
                (!_config.TrailAfterTp1Only || !_config.EnableTp1Partial || position.Tp1Hit))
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

        private bool TryResolveDirection(IndicatorState m5, out int dir, out string rejectReason)
        {
            if (_config.EntryMode == EntrySignalMode.FractalPullback)
            {
                if (m5.NewBottomFractalConfirmed && m5.NewTopFractalConfirmed)
                {
                    dir = 0;
                    rejectReason = "Ambiguous simultaneous top and bottom fractal";
                    return false;
                }

                dir = m5.NewBottomFractalConfirmed ? 1 : m5.NewTopFractalConfirmed ? -1 : 0;
                if (dir == 0)
                {
                    rejectReason = "No confirmed fractal pivot";
                    return false;
                }

                rejectReason = null;
                return true;
            }

            dir = m5.ArrowDirection;
            if (dir == 0)
            {
                rejectReason = "No closed-bar recovery arrow";
                return false;
            }

            rejectReason = null;
            return true;
        }

        private bool IsM5TrendAligned(int dir, IndicatorState m5, out string rejectReason)
        {
            if (_config.EntryMode == EntrySignalMode.FractalPullback)
            {
                bool aligned = dir == 1
                    ? m5.FastEma > m5.MediumEma && m5.PacClose > m5.MediumEma
                    : m5.FastEma < m5.MediumEma && m5.PacClose < m5.MediumEma;
                if (!aligned)
                {
                    rejectReason = "M5 mid-term trend misaligned";
                    return false;
                }

                rejectReason = null;
                return true;
            }

            if (m5.Trend != dir)
            {
                rejectReason = "M5 trend not aligned with arrow";
                return false;
            }

            rejectReason = null;
            return true;
        }

        private bool IsHtfAligned(int dir, IndicatorState m15, IndicatorState h1, out string reason)
        {
            if (_config.M15Mode == M15AlignmentMode.StrictTrend && m15.Trend != dir)
            {
                reason = $"M15 trend ({m15.Trend}) misaligned";
                return false;
            }

            if (_config.M15Mode == M15AlignmentMode.FastMediumBias)
            {
                bool m15BiasOk = dir == 1 ? m15.FastEma > m15.MediumEma : m15.FastEma < m15.MediumEma;
                if (!m15BiasOk)
                {
                    reason = "M15 Fast/Medium EMA bias misaligned";
                    return false;
                }
            }

            if (_config.H1Mode == H1AlignmentMode.StrictTrend && h1.Trend != dir)
            {
                reason = $"H1 strict trend ({h1.Trend}) misaligned";
                return false;
            }

            if (_config.H1Mode == H1AlignmentMode.FastMediumBias)
            {
                bool h1BiasOk = dir == 1 ? h1.FastEma > h1.MediumEma : h1.FastEma < h1.MediumEma;
                if (!h1BiasOk)
                {
                    reason = "H1 Fast/Medium EMA bias misaligned";
                    return false;
                }
            }

            reason = null;
            return true;
        }

        private bool PassesEntryQualityGate(int dir, IndicatorState m5, out string rejectReason)
        {
            if (_config.EntryMode == EntrySignalMode.FractalPullback)
            {
                (double pivotPrice, double pivotPacEdge, double pivotMedium, double pivotAtr) = ResolvePivotContext(dir, m5);
                if (double.IsNaN(pivotPrice))
                {
                    rejectReason = "Missing fractal pivot price";
                    return false;
                }

                if (_config.RequirePullbackToPac)
                {
                    bool pulledBack = dir == 1 ? pivotPrice <= pivotPacEdge : pivotPrice >= pivotPacEdge;
                    if (!pulledBack)
                    {
                        rejectReason = "Fractal pivot did not pull back to PAC";
                        return false;
                    }
                }

                bool heldMedium = dir == 1
                    ? pivotPrice >= pivotMedium - pivotAtr * _config.MaxPivotBelowMediumEmaAtr
                    : pivotPrice <= pivotMedium + pivotAtr * _config.MaxPivotBelowMediumEmaAtr;
                if (!heldMedium)
                {
                    rejectReason = "Fractal pivot breached Medium EMA boundary";
                    return false;
                }
            }

            if (_config.RequireDirectionalRawCandle)
            {
                bool candleAligned = dir == 1 ? m5.RawClose > m5.RawOpen : m5.RawClose < m5.RawOpen;
                if (!candleAligned)
                {
                    rejectReason = "Raw M5 candle not directional";
                    return false;
                }
            }

            if (_config.EntryMode == EntrySignalMode.PacRecoveryArrow)
            {
                double extension = Math.Abs(m5.RawClose - m5.PacClose);
                if (extension > m5.Atr * _config.MaxExtensionAtr)
                {
                    rejectReason = $"Overextended {extension:F2} from PAC Close";
                    return false;
                }
            }

            rejectReason = null;
            return true;
        }

        private bool TryComputeStopAndTargets(
            int dir,
            double entryPrice,
            IndicatorState m5,
            IndicatorState m15,
            out double stopLoss,
            out double tp1,
            out double tp2,
            out string rejectReason)
        {
            if (_config.TargetSlMode == TargetSlMode.SwingHighLow)
            {
                (double pivotPrice, _, _, _) = ResolvePivotContext(dir, m5);
                if (double.IsNaN(pivotPrice))
                {
                    stopLoss = double.NaN;
                    tp1 = double.NaN;
                    tp2 = double.NaN;
                    rejectReason = "Missing fractal pivot for structural SL";
                    return false;
                }

                stopLoss = pivotPrice - dir * (m5.Atr * _config.SlBufferAtr);
                double slDistance = (entryPrice - stopLoss) * dir;
                if (slDistance <= 0)
                {
                    tp1 = double.NaN;
                    tp2 = double.NaN;
                    rejectReason = "Invalid SL distance";
                    return false;
                }

                if (slDistance < m5.Atr * _config.MinSlAtr)
                {
                    tp1 = double.NaN;
                    tp2 = double.NaN;
                    rejectReason = $"Structural SL {slDistance:F2} below min ATR threshold";
                    return false;
                }

                if (slDistance > m5.Atr * _config.MaxSlAtr)
                {
                    tp1 = double.NaN;
                    tp2 = double.NaN;
                    rejectReason = $"Structural SL {slDistance:F2} exceeds max ATR threshold";
                    return false;
                }

                if (!TryComputeSwingHighLowTargets(dir, entryPrice, slDistance, m5, m15, out tp1, out tp2, out rejectReason))
                    return false;

                if (!_config.EnableTp1Partial)
                    tp1 = double.NaN;
                if (!_config.EnableHardTp2)
                    tp2 = double.NaN;
                return true;
            }

            stopLoss = ComputeInitialStopLoss(dir, entryPrice, m5);
            double fixedSlDistance = Math.Abs(entryPrice - stopLoss);
            if (fixedSlDistance <= 0)
            {
                tp1 = double.NaN;
                tp2 = double.NaN;
                rejectReason = "Invalid SL distance";
                return false;
            }

            tp1 = _config.EnableTp1Partial
                ? entryPrice + dir * fixedSlDistance * _config.Tp1R
                : double.NaN;
            tp2 = _config.EnableHardTp2
                ? entryPrice + dir * fixedSlDistance * _config.Tp2R
                : double.NaN;
            rejectReason = null;
            return true;
        }

        private bool TryComputeSwingHighLowTargets(
            int dir,
            double entryPrice,
            double slDistance,
            IndicatorState m5,
            IndicatorState m15,
            out double tp1,
            out double tp2,
            out string rejectReason)
        {
            double tpBuffer = m5.Atr * _config.TpBufferAtr;
            List<double> m5Targets = CollectTargetPrices(m5, dir, _config.MaxSwingTargetLookbackBars, entryPrice, tpBuffer);
            List<double> m15Targets = m15 != null
                ? CollectTargetPrices(m15, dir, _config.MaxM15SwingTargetLookbackBars, entryPrice, tpBuffer)
                : new List<double>();

            if (TryFindTargetInTp1Range(m5Targets, entryPrice, slDistance, out double m5Tp1, out bool hadM5SwingAtOrAboveMinR))
            {
                tp1 = m5Tp1;
            }
            else if (!hadM5SwingAtOrAboveMinR &&
                     TryFindTargetInTp1Range(m15Targets, entryPrice, slDistance, out double m15Tp1, out _))
            {
                tp1 = m15Tp1;
            }
            else
            {
                tp1 = entryPrice + dir * slDistance * _config.Tp1R;
            }

            double tp1R = Math.Abs(tp1 - entryPrice) / slDistance;
            double minTp2Dist = slDistance * Math.Max(_config.MinTp2R, tp1R + 0.50);
            double maxTp2Dist = slDistance * _config.MaxTp2R;

            var tp2Candidates = new List<double>();
            AddEligibleTp2Candidates(tp2Candidates, m5Targets, dir, entryPrice, tp1, minTp2Dist, maxTp2Dist);
            AddEligibleTp2Candidates(tp2Candidates, m15Targets, dir, entryPrice, tp1, minTp2Dist, maxTp2Dist);
            tp2Candidates.Sort((a, b) => Math.Abs(a - entryPrice).CompareTo(Math.Abs(b - entryPrice)));

            if (tp2Candidates.Count > 0)
            {
                tp2 = tp2Candidates[0];
            }
            else
            {
                double fallbackR = Math.Min(_config.MaxTp2R, Math.Max(_config.Tp2R, tp1R + 0.75));
                tp2 = entryPrice + dir * slDistance * fallbackR;
            }

            rejectReason = null;
            return true;
        }

        private bool TryFindTargetInTp1Range(
            List<double> targets,
            double entryPrice,
            double slDistance,
            out double target,
            out bool hadSwingAtOrAboveMinR)
        {
            const double epsilon = 1e-9;
            for (int i = 0; i < targets.Count; i++)
            {
                double candidate = targets[i];
                double r = Math.Abs(candidate - entryPrice) / slDistance;
                if (r < _config.MinTp1R - epsilon)
                    continue;

                hadSwingAtOrAboveMinR = true;
                if (r <= _config.MaxTp1R + epsilon)
                {
                    target = candidate;
                    return true;
                }

                target = double.NaN;
                return false;
            }

            hadSwingAtOrAboveMinR = false;
            target = double.NaN;
            return false;
        }

        private static List<double> CollectTargetPrices(
            IndicatorState state,
            int dir,
            int maxAgeBars,
            double entryPrice,
            double tpBuffer)
        {
            var results = new List<double>();
            if (state == null)
                return results;

            IReadOnlyList<SwingPoint> source = dir == 1 ? state.RecentFractalTops : state.RecentFractalBottoms;
            if (source != null && source.Count > 0)
            {
                for (int i = 0; i < source.Count; i++)
                    AddTargetIfEligible(results, source[i], state.BarIndex, maxAgeBars, dir, entryPrice, tpBuffer);
            }
            else
            {
                double fallbackPrice = dir == 1 ? state.LastFractalTop : state.LastFractalBottom;
                int fallbackIndex = dir == 1 ? state.LastFractalTopBarIndex : state.LastFractalBottomBarIndex;
                if (!double.IsNaN(fallbackPrice))
                    AddTargetIfEligible(results, new SwingPoint(fallbackIndex, fallbackPrice), state.BarIndex, maxAgeBars, dir, entryPrice, tpBuffer);
            }

            results.Sort((a, b) => Math.Abs(a - entryPrice).CompareTo(Math.Abs(b - entryPrice)));
            return results;
        }

        private static void AddTargetIfEligible(
            List<double> results,
            SwingPoint swing,
            int currentBarIndex,
            int maxAgeBars,
            int dir,
            double entryPrice,
            double tpBuffer)
        {
            if (double.IsNaN(swing.Price))
                return;

            if (swing.BarIndex >= 0 && currentBarIndex >= 0 && (currentBarIndex - swing.BarIndex) > maxAgeBars)
                return;

            double target = swing.Price - dir * tpBuffer;
            if ((target - entryPrice) * dir > 0)
                results.Add(target);
        }

        private static void AddEligibleTp2Candidates(
            List<double> destination,
            List<double> targets,
            int dir,
            double entryPrice,
            double tp1,
            double minDist,
            double maxDist)
        {
            const double epsilon = 1e-9;
            for (int i = 0; i < targets.Count; i++)
            {
                double t = targets[i];
                if ((t - tp1) * dir <= epsilon)
                    continue;

                double dist = Math.Abs(t - entryPrice);
                if (dist >= minDist - epsilon && dist <= maxDist + epsilon)
                    destination.Add(t);
            }
        }

        private static (double pivotPrice, double pivotPacEdge, double pivotMedium, double pivotAtr) ResolvePivotContext(
            int dir,
            IndicatorState m5)
        {
            if (dir == 1)
            {
                double price = !double.IsNaN(m5.ConfirmedBottomPivotPrice) ? m5.ConfirmedBottomPivotPrice : m5.LastFractalBottom;
                double pacEdge = !double.IsNaN(m5.ConfirmedBottomPivotPacHigh) ? m5.ConfirmedBottomPivotPacHigh : m5.PacHigh;
                double medium = !double.IsNaN(m5.ConfirmedBottomPivotMediumEma) ? m5.ConfirmedBottomPivotMediumEma : m5.MediumEma;
                double atr = !double.IsNaN(m5.ConfirmedBottomPivotAtr) && m5.ConfirmedBottomPivotAtr > 0
                    ? m5.ConfirmedBottomPivotAtr
                    : m5.Atr;
                return (price, pacEdge, medium, atr);
            }

            double topPrice = !double.IsNaN(m5.ConfirmedTopPivotPrice) ? m5.ConfirmedTopPivotPrice : m5.LastFractalTop;
            double topPacEdge = !double.IsNaN(m5.ConfirmedTopPivotPacLow) ? m5.ConfirmedTopPivotPacLow : m5.PacLow;
            double topMedium = !double.IsNaN(m5.ConfirmedTopPivotMediumEma) ? m5.ConfirmedTopPivotMediumEma : m5.MediumEma;
            double topAtr = !double.IsNaN(m5.ConfirmedTopPivotAtr) && m5.ConfirmedTopPivotAtr > 0
                ? m5.ConfirmedTopPivotAtr
                : m5.Atr;
            return (topPrice, topPacEdge, topMedium, topAtr);
        }

        private string BuildEntryReason(int dir)
        {
            if (_config.EntryMode == EntrySignalMode.FractalPullback)
            {
                return dir == 1
                    ? "Long fractal pullback with swing H/L targets"
                    : "Short fractal pullback with swing H/L targets";
            }

            return dir == 1
                ? "Long PAC recovery aligned with M15/H1"
                : "Short PAC recovery aligned with M15/H1";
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
                case TrailingStopMode.FastEma:
                    return dir == 1 ? m5.FastEma - buffer : m5.FastEma + buffer;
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
