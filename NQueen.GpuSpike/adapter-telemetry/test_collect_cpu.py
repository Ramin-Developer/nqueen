import copy
from datetime import datetime
import subprocess
import unittest
from unittest.mock import MagicMock, patch

import collect_cpu
from collect_cpu import validate


PID = 123
LUID = '0x00000000_0x0000ff52'
NOW = datetime.fromisoformat('2026-01-01T00:00:05+00:00')


def record(engine=0):
    return {'instance': f'pid_{PID}_luid_{LUID}_phys_0_eng_{engine}_engtype_3d',
            'physical': 0, 'engine': engine, 'kind': '3d', 'status': 0, 'value': 12.5}


def document():
    return {'identity': {'uuid': 'gpu-id', 'pci': 'pci-id', 'luid': LUID, 'physical': 0},
            'queryStartUtc': '2026-01-01T00:00:00+00:00', 'queryEndUtc': '2026-01-01T00:00:04+00:00',
            'queryStartTicks': 100, 'queryEndTicks': 4100, 'tickFrequency': 1000,
            'samples': [{'utc': f'2026-01-01T00:00:0{i}+00:00', 'arrivalTicks': i * 1000 + 200,
                         'selectedCount': 3, 'added': None if i == 1 else 0,
                         'removed': None if i == 1 else 0, 'owned': []} for i in range(1, 4)]}


def check(data, before=123456, after=123456):
    return validate(data, PID, before, after, NOW)


class CollectorTests(unittest.TestCase):
    def test_missing_owner_is_not_zero(self):
        result = check(document())
        self.assertEqual('CPU_ONLY_NO_GPU_AUTHORIZATION', result['status'])
        self.assertEqual('UNVERIFIED_FIXED_PATH_EXPANSION', result['dynamicDiscovery'])
        self.assertEqual([], result['samples'][0]['owned'])
        self.assertIn('no observation', result['interpretation'])
        self.assertIn('may miss instances', result['interpretation'])
        self.assertIn('returned paths only', result['interpretation'])

    def test_synthetic_instance_start_and_exit_are_reported(self):
        data = document()
        data['samples'][1].update(selectedCount=4, added=1, owned=[record()])
        data['samples'][2].update(selectedCount=3, removed=1)
        result = check(data)
        self.assertEqual([{'added': 1, 'removed': 0}, {'added': 0, 'removed': 1}], result['ownedInstanceChanges'])
        self.assertIn('lack a verified baseline', result['interpretation'])

    def test_adapter_churn_counts(self):
        data = document()
        data['samples'][1].update(selectedCount=4, added=2, removed=1)
        data['samples'][2].update(selectedCount=3, added=0, removed=1)
        self.assertEqual(4, check(data)['samples'][1]['selectedCount'])
        data['samples'][2]['removed'] = 0
        with self.assertRaisesRegex(ValueError, 'inconsistent instance churn'):
            check(data)

    def test_rejects_owner_churn_exceeding_adapter_churn(self):
        for transition, change in ((1, 'added'), (2, 'removed')):
            with self.subTest(transition=transition, change=change):
                data = document()
                data['samples'][1]['owned'] = [record()]
                other = 2 if transition == 1 else 1
                data['samples'][other].update(added=1, removed=1)
                with self.assertRaisesRegex(ValueError, 'owner churn exceeds adapter churn'):
                    check(data)

    def test_owner_replacement_with_matching_adapter_churn(self):
        data = document()
        data['samples'][0]['owned'] = [record(0)]
        data['samples'][1].update(added=1, removed=1, owned=[record(1)])
        data['samples'][2]['owned'] = [record(1)]
        result = check(data)
        self.assertEqual([{'added': 1, 'removed': 1}, {'added': 0, 'removed': 0}], result['ownedInstanceChanges'])

    def test_owner_churn_can_be_less_than_adapter_churn(self):
        data = document()
        first = record()
        differently_cased = record()
        differently_cased['instance'] = differently_cased['instance'].upper()
        data['samples'][0]['owned'] = [first]
        data['samples'][1].update(added=1, removed=1, owned=[differently_cased])
        data['samples'][2]['owned'] = [first]
        result = check(data)
        self.assertEqual([{'added': 0, 'removed': 0}, {'added': 0, 'removed': 0}], result['ownedInstanceChanges'])

    def test_owner_churn_cannot_exceed_nonzero_adapter_churn(self):
        for transition in (1, 2):
            with self.subTest(transition=transition):
                data = document()
                data['samples'][1].update(added=1, removed=1, owned=[record(0), record(1)])
                data['samples'][2].update(added=2, removed=2)
                if transition == 2:
                    data['samples'][1].update(added=2, removed=2)
                    data['samples'][2].update(added=1, removed=1)
                with self.assertRaisesRegex(ValueError, 'owner churn exceeds adapter churn'):
                    check(data)

    def test_rejects_reused_or_missing_owner_identity(self):
        for before, after in ((1, 2), (0, 0)):
            with self.subTest(before=before, after=after), self.assertRaises(ValueError):
                check(document(), before, after)

    def test_rejects_invalid_owner_samples(self):
        for field, value in (('status', 1), ('status', True), ('value', float('nan')),
                             ('value', -1), ('value', 101), ('physical', 1), ('engine', 2),
                             ('kind', 'copy'), ('instance', 'pid_999_luid_bad_phys_0_eng_0_engtype_3d')):
            with self.subTest(field=field, value=value):
                data = document()
                item = record()
                item[field] = value
                data['samples'][1]['owned'] = [item]
                with self.assertRaises((ValueError, KeyError, TypeError)):
                    check(data)

    def test_rejects_duplicate_owner_instance(self):
        data = document()
        data['samples'][1]['owned'] = [record(), record()]
        with self.assertRaisesRegex(ValueError, 'duplicate owner instance'):
            check(data)

    def test_rejects_missing_stale_future_or_overlapping_samples(self):
        mutations = [lambda d: d['samples'].pop(),
                     lambda d: d['samples'][0].update(selectedCount=0),
                     lambda d: d['samples'][1].update(utc=d['samples'][0]['utc']),
                     lambda d: d['samples'][0].update(utc='2025-12-31T23:59:59+00:00'),
                     lambda d: d['samples'][2].update(utc='2026-01-01T00:00:06+00:00'),
                     lambda d: d['samples'][1].update(arrivalTicks=d['samples'][0]['arrivalTicks']),
                     lambda d: d.update(queryEndUtc='2026-01-01T00:00:20+00:00'),
                     lambda d: d.update(queryEndTicks=100)]
        for mutate in mutations:
            data = document()
            mutate(data)
            with self.subTest(data=data), self.assertRaises((ValueError, KeyError, TypeError)):
                check(data)

    def test_sample_and_arrival_clocks(self):
        data = document()
        data['samples'][1]['arrivalTicks'] = 3100
        self.assertEqual(3100, check(data)['samples'][1]['arrivalTicks'])
        data['samples'][1]['arrivalTicks'] = 3101
        with self.assertRaisesRegex(ValueError, 'sample timestamp disagrees with arrival clock'):
            check(data)
        data = document()
        data['samples'][1].update(utc='2026-01-01T00:00:02.200+00:00', arrivalTicks=1201)
        with self.assertRaisesRegex(ValueError, 'sample timestamp disagrees with arrival clock'):
            check(data)

    def test_rejects_incomplete_adapter_identity(self):
        for key in ('uuid', 'pci', 'luid', 'physical'):
            with self.subTest(key=key):
                data = document()
                del data['identity'][key]
                with self.assertRaises(ValueError):
                    check(data)

    def test_does_not_mutate_input(self):
        data = document()
        original = copy.deepcopy(data)
        check(data)
        self.assertEqual(original, data)

    def test_owner_exit_stops_collection(self):
        for polls, message in (([0, 0], 'before sampling'), ([None, 0, 0], 'during sampling'),
                               ([None, None, 0, 0], 'during identity check')):
            with self.subTest(message=message):
                owner = MagicMock(pid=PID)
                owner.poll.side_effect = polls
                owner.__enter__.return_value = owner
                result = MagicMock(stderr='', stdout='{}')
                with patch.object(collect_cpu.subprocess, 'Popen', return_value=owner), \
                     patch.object(collect_cpu.subprocess, 'run', return_value=result), \
                     patch.object(collect_cpu, 'creation_ticks', return_value=123456), \
                     self.assertRaisesRegex(ValueError, message):
                    collect_cpu.main()
                owner.wait.assert_called_once_with(timeout=5)

    def test_query_timeout_propagates_and_cleans_up_child(self):
        owner = MagicMock(pid=PID)
        owner.poll.return_value = None
        owner.__enter__.return_value = owner
        with patch.object(collect_cpu.subprocess, 'Popen', return_value=owner), \
             patch.object(collect_cpu.subprocess, 'run', side_effect=subprocess.TimeoutExpired('pwsh', 12)), \
             patch.object(collect_cpu, 'creation_ticks', return_value=123456), \
             self.assertRaises(subprocess.TimeoutExpired):
            collect_cpu.main()
        owner.terminate.assert_called_once()
        owner.wait.assert_called_once_with(timeout=5)


if __name__ == '__main__':
    unittest.main()
