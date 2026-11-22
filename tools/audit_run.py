#!/usr/bin/env python3
"""Audit exported cBot text logs. A passing report is evidence for review, never account activation."""
import argparse
import calendar
import csv
import datetime as dt
import json
import math
import pathlib

def instant(value):
    if not isinstance(value, str):
        raise ValueError('timestamps must be ISO 8601 strings with an explicit offset')
    parsed = dt.datetime.fromisoformat(value.replace('Z', '+00:00'))
    if parsed.tzinfo is None:
        raise ValueError('timestamp requires an explicit UTC offset')
    return parsed.astimezone(dt.timezone.utc)


def add_months(value, months):
    y, m = divmod(value.year * 12 + value.month - 1 + months, 12)
    return value.replace(year=y, month=m + 1, day=min(value.day, calendar.monthrange(y, m + 1)[1]))


def read_log(path):
    records = {'STATS': [], 'DAY': [], 'DEAL': []}
    for line in pathlib.Path(path).read_text().splitlines():
        for kind in records:
            marker = 'FTMO_' + kind + ','
            if marker not in line:
                continue
            candidates = [line]
            try:
                candidates.extend(next(csv.reader([line])))
            except csv.Error:
                pass
            for candidate in candidates:
                if marker not in candidate:
                    continue
                try:
                    obj, _ = json.JSONDecoder().raw_decode(candidate.split(marker, 1)[1].lstrip())
                    if not isinstance(obj, dict):
                        raise ValueError('audit record is not an object')
                    records[kind].append(obj)
                    break
                except json.JSONDecodeError:
                    continue
            else:
                raise ValueError(f'malformed {kind} record in {path}')
    if len(records['STATS']) != 1 or not records['DAY']:
        raise ValueError(f'{path}: require exactly one completed run summary and daily observations')
    return records


def metrics(deals, days):
    ideas = {}
    for deal in deals:
        idea = ideas.setdefault(deal['PositionId'], {'net': 0, 'entry': instant(deal['EntryUtc'])})
        idea['net'] += float(deal['Net'])
    profits = sum(max(0, i['net']) for i in ideas.values())
    losses = -sum(min(0, i['net']) for i in ideas.values())
    peak = None
    drawdown = 0
    for day in days:
        if peak is None:
            peak = float(day['FirstEquity'])
        drawdown = max(drawdown, float(day['MaxDrawdown']), peak - float(day['MinEquity']))
        peak = max(peak, float(day['MaxEquity']))
    pf = profits / losses if losses else math.inf if profits else 0
    # Group by FTMO entry day, not partial close dates or the workstation's timezone.
    from zoneinfo import ZoneInfo
    trading_days = len({i['entry'].astimezone(ZoneInfo('Europe/Prague')).date() for i in ideas.values()})
    return {'completed_trade_ideas': len(ideas), 'entry_days': trading_days,
            'net_profit': round(profits - losses, 2), 'profit_factor': None if math.isinf(pf) else pf,
            'profit_factor_infinite': math.isinf(pf), 'max_equity_drawdown': round(max(0, drawdown), 2),
            'ftmo_breach_seen': any(d['FtmoBreachSeen'] for d in days)}


def profit_milestones(deals, started):
    """Observed closed-profit milestones, not a two-phase FTMO simulation."""
    ideas = {}
    for d in deals:
        idea = ideas.setdefault(d['PositionId'], {'net': 0, 'entry': instant(d['EntryUtc']), 'close': instant(d['CloseUtc'])})
        idea['net'] += float(d['Net'])
        idea['close'] = max(idea['close'], instant(d['CloseUtc']))
    result = {'5000': None, '10000': None}
    total = 0
    dates = set()
    from zoneinfo import ZoneInfo
    for idea in sorted(ideas.values(), key=lambda i: i['close']):
        total += idea['net']
        dates.add(idea['entry'].astimezone(ZoneInfo('Europe/Prague')).date())
        for target in result:
            if total >= float(target) and result[target] is None:
                result[target] = {'utc': idea['close'].isoformat(),
                                  'elapsed_calendar_days': (idea['close'] - started).total_seconds() / 86400,
                                  'entry_days': len(dates), 'four_entry_days_met': len(dates) >= 4}
    return result


def assess(records, kind, holdout=None, untouched=False):
    segments = sorted(records, key=lambda r: instant(r['STATS'][0]['StartedUtc']))
    summaries = [r['STATS'][0] for r in segments]
    if any(instant(a['EndedUtc']) > instant(b['StartedUtc']) for a, b in zip(summaries, summaries[1:])):
        raise ValueError('run segments overlap; export each uninterrupted run separately')
    if len({(s['ExitModel'], s['Phase'], s['CommissionPerLot'], s['SlipAtr'], s['RunAccount']) for s in summaries}) != 1:
        raise ValueError('do not combine different accounts, strategy modes, phases or cost settings')
    for before, after in zip(summaries, summaries[1:]):
        if abs(float(before['EndingBalance']) - float(after['StartingBalance'])) > .05:
            raise ValueError('account balance changed between segments; reconcile missing trading or cash movements')
    unique = {}
    for r in segments:
        for deal in r['DEAL']:
            key = (deal['PositionId'], deal['DealId'])
            if key in unique and unique[key] != deal:
                raise ValueError('conflicting records for the same broker closing deal')
            unique[key] = deal
    first, last = instant(summaries[0]['StartedUtc']), instant(summaries[-1]['EndedUtc'])
    deals = [d for d in unique.values() if instant(d['EntryUtc']) >= first and instant(d['CloseUtc']) <= last]
    days = sorted([d for r in segments for d in r['DAY']], key=lambda d: instant(d['DayUtc']))
    first, last = instant(summaries[0]['StartedUtc']), instant(summaries[-1]['EndedUtc'])
    issues = []
    if any(s['OpenPositions'] or s['StartingOpenPositions'] for s in summaries):
        issues.append('a segment ended with open exposure; do not treat its trade ideas or transition as validated')
    if any(s['Fault'] for s in summaries):
        issues.append('a runtime fault occurred')
    if not all(float(s['SlipAtr']) > 0 for s in summaries):
        issues.append('positive slippage allowance is required')
    if any(s['FtmoBreachSeen'] for s in summaries):
        issues.append('FTMO breach occurred')
    selected_days = days
    evaluated_deals = deals
    if kind == 'historical':
        if not holdout:
            raise ValueError('--holdout-start is required for historical evaluation')
        holdout = instant(holdout)
        if last < add_months(first, 12):
            issues.append('less than 12 calendar months of observations')
        if holdout < add_months(first, 9) or last < add_months(holdout, 3):
            issues.append('need at least nine training months and three untouched final months')
        if not untouched:
            issues.append('untouched holdout has not been confirmed')
        selection = [d for d in deals if instant(d['EntryUtc']) >= holdout]
        selected_days = [d for d in days if instant(d['DayUtc']) >= holdout]
        evaluated_deals = selection
        result = metrics(selection, selected_days)
        if result['completed_trade_ideas'] < 100:
            issues.append('holdout contains fewer than 100 completed trade ideas')
    else:
        result = metrics(deals, days)
        if result['entry_days'] < 20 or result['completed_trade_ideas'] < 50:
            issues.append('forward sample needs at least 20 entry days and 50 completed trade ideas')
    if result['net_profit'] <= 0:
        issues.append('net profit must be positive')
    if not result['profit_factor_infinite'] and result['profit_factor'] < 1.2:
        issues.append('profit factor below 1.2')
    if result['max_equity_drawdown'] >= 4000:
        issues.append('equity drawdown reached $4,000')
    if not selected_days:
        issues.append('no daily equity observations in evaluation period')
    return {'kind': kind, 'exit_model': summaries[0]['ExitModel'], 'phase': summaries[0]['Phase'],
            'started_utc': first.isoformat(), 'ended_utc': last.isoformat(), 'metrics': result,
            'observed_closed_profit_milestones_usd': profit_milestones(evaluated_deals, holdout if kind == 'historical' else first),
            'gate': 'PASS_FOR_REVIEW' if not issues else 'NOT_READY', 'issues': issues,
            'limitations': ['Requires authentic tick backtests/demo logs and realistic costs.',
                            'Does not prove data quality, an untouched holdout, or a probability of passing.',
                            'Cost stress, gap/restart/order-failure exercises and baseline comparison must also be reviewed.']}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--logs', nargs='+', required=True, type=pathlib.Path)
    parser.add_argument('--kind', choices=['historical', 'forward'], required=True)
    parser.add_argument('--holdout-start')
    parser.add_argument('--untouched-confirmed', action='store_true')
    parser.add_argument('--output', type=pathlib.Path)
    args = parser.parse_args()
    try:
        result = assess([read_log(p) for p in args.logs], args.kind, args.holdout_start, args.untouched_confirmed)
        text = json.dumps(result, indent=2, allow_nan=False)
        if args.output:
            args.output.write_text(text + '\n')
        else:
            print(text)
        return 0 if result['gate'] == 'PASS_FOR_REVIEW' else 1
    except (ValueError, OSError, KeyError, TypeError) as exc:
        parser.exit(2, f'Invalid run evidence: {exc}\n')


if __name__ == '__main__':
    raise SystemExit(main())
