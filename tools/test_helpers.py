import datetime as dt
import json
import pathlib
import tempfile
import unittest

from audit_run import assess, instant, metrics, read_log, profit_milestones


class EvidenceAuditTests(unittest.TestCase):
    def test_partial_exits_are_one_trade_idea_and_net_losses_stay_losses(self):
        deals = [{'PositionId': 1, 'Net': 125, 'EntryUtc': '2026-11-09T09:00:00Z'},
                 {'PositionId': 1, 'Net': -200, 'EntryUtc': '2026-11-09T09:00:00Z'}]
        m = metrics(deals, [])
        self.assertEqual(1, m['completed_trade_ideas']); self.assertEqual(-75, m['net_profit'])
        self.assertEqual(0, m['profit_factor'])

    def synthetic_segment(self):
        start = dt.datetime(2026, 9, 1, tzinfo=dt.timezone.utc)
        deals, days = [], []
        equity = 100000
        for i in range(60):
            time = start + dt.timedelta(days=i // 3, minutes=i % 3)
            net = -100 if i % 3 == 2 else 100
            deals.append({'DealId': i, 'PositionId': i, 'EntryUtc': time.isoformat(), 'CloseUtc': (time + dt.timedelta(seconds=30)).isoformat(), 'Net': net, 'Volume': 1})
            equity += net
        for i in range(20):
            days.append({'DayUtc': (start + dt.timedelta(days=i)).isoformat(), 'FirstEquity': 100000 + 100*i,
                         'MinEquity': 100000 + 100*i, 'MaxEquity': 100200 + 100*i,
                         'MaxDrawdown': 100, 'FtmoBreachSeen': False})
        summary = {'StartedUtc': start.isoformat(), 'EndedUtc': (start + dt.timedelta(days=20)).isoformat(),
                   'ExitModel': 'PartialAndTrail', 'Phase': 'Funded', 'CommissionPerLot': 7, 'SlipAtr': .05,
                   'OpenPositions': 0, 'StartingOpenPositions': 0, 'StartingBalance': 100000, 'EndingBalance': equity,
                   'RunAccount': 123, 'Fault': False, 'FtmoBreachSeen': False}
        return {'STATS': [summary], 'DAY': days, 'DEAL': deals}

    def test_synthetic_forward_fixture_checks_sample_and_slippage_gates(self):
        # This validates the audit tool, not trading performance.
        r = self.synthetic_segment()
        result = assess([r], 'forward')
        self.assertEqual('PASS_FOR_REVIEW', result['gate'])
        r['STATS'][0]['SlipAtr'] = 0
        self.assertEqual('NOT_READY', assess([r], 'forward')['gate'])

    def test_old_account_history_cannot_pad_the_forward_sample(self):
        r = self.synthetic_segment()
        r['STATS'][0]['StartedUtc'] = '2026-09-19T00:00:00Z'
        self.assertEqual('NOT_READY', assess([r], 'forward')['gate'])

    def test_runtime_faults_and_open_positions_prevent_readiness(self):
        for key in ('Fault', 'OpenPositions'):
            r = self.synthetic_segment(); r['STATS'][0][key] = True
            self.assertEqual('NOT_READY', assess([r], 'forward')['gate'])

    def test_historical_gate_does_not_accept_a_short_or_used_holdout(self):
        r = self.synthetic_segment()
        result = assess([r], 'historical', '2026-09-10T00:00:00Z')
        self.assertEqual('NOT_READY', result['gate'])
        self.assertIn('untouched holdout has not been confirmed', result['issues'])

    def test_export_parser_rejects_damaged_evidence(self):
        with tempfile.TemporaryDirectory() as directory:
            p = pathlib.Path(directory) / 'log.txt'; p.write_text('Info | FTMO_STATS,{broken}\n')
            with self.assertRaises(ValueError): read_log(p)

    def test_duplicate_partial_rows_across_exports_are_not_double_counted(self):
        r = self.synthetic_segment(); r['DEAL'].append(dict(r['DEAL'][0]))
        self.assertEqual(60, assess([r], 'forward')['metrics']['completed_trade_ideas'])
        self.assertEqual(2000, assess([r], 'forward')['metrics']['net_profit'])

    def test_identical_partial_values_with_distinct_broker_deal_ids_are_preserved(self):
        r = self.synthetic_segment()
        duplicate_value = dict(r['DEAL'][0]); duplicate_value['DealId'] = 999
        r['DEAL'].append(duplicate_value)
        self.assertEqual(2100, assess([r], 'forward')['metrics']['net_profit'])

    def test_profit_milestone_is_not_claimed_as_passing_before_four_days(self):
        start = instant('2026-11-09T08:00:00Z')
        deals = [{'PositionId': 1, 'Net': 10000, 'EntryUtc': '2026-11-09T09:00:00Z', 'CloseUtc': '2026-11-09T10:00:00Z'}]
        milestone = profit_milestones(deals, start)['10000']
        self.assertEqual(1, milestone['entry_days'])
        self.assertFalse(milestone['four_entry_days_met'])


if __name__ == '__main__':
    unittest.main()
