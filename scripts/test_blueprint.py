"""Exercise the actual YAML decision templates, not a separate reimplementation."""
from pathlib import Path
from datetime import datetime, timezone, timedelta
import unittest
import yaml
from jinja2 import Environment

class Loader(yaml.SafeLoader):
    pass
Loader.add_constructor('!input', lambda loader, node: {'input': loader.construct_scalar(node)})
BLUEPRINT = yaml.load((Path(__file__).resolve().parents[1] / 'blueprints/laptop_charging.yaml').read_text(), Loader=Loader)

class BlueprintTests(unittest.TestCase):
    def decide(self, battery='60', age=0, override='off', lower=40, upper=80):
        now = datetime.now(timezone.utc)
        values = {'sensor.battery': str(battery), 'sensor.timestamp': (now - timedelta(seconds=age)).isoformat(), 'input_boolean.override': override}
        env = Environment()
        def as_timestamp(value, fallback=0):
            try:
                return value.timestamp() if isinstance(value, datetime) else datetime.fromisoformat(value).timestamp()
            except (ValueError, TypeError):
                return fallback
        def is_number(value):
            try:
                import math
                return math.isfinite(float(value))
            except (ValueError, TypeError):
                return False
        env.globals.update(states=lambda entity: values[entity], now=lambda: now, as_timestamp=as_timestamp, is_number=is_number)
        context = {'battery_entity': 'sensor.battery', 'timestamp_entity': 'sensor.timestamp', 'override_entity': 'input_boolean.override', 'lower': lower, 'upper': upper, 'max_age': 180}
        for choice in BLUEPRINT['actions'][0]['choose']:
            if all(env.from_string(condition['value_template']).render(**context).strip() == 'True' for condition in choice['conditions']):
                return choice['sequence'][0]['action']
        return 'keep'
    def test_lower_boundary(self): self.assertEqual('switch.turn_on', self.decide('40'))
    def test_upper_boundary(self): self.assertEqual('switch.turn_off', self.decide('80'))
    def test_middle_band(self): self.assertEqual('keep', self.decide('60'))
    def test_unavailable(self): self.assertEqual('switch.turn_on', self.decide('unavailable'))
    def test_unknown(self): self.assertEqual('switch.turn_on', self.decide('unknown'))
    def test_stale(self): self.assertEqual('switch.turn_on', self.decide('85', age=181))
    def test_future_timestamp(self): self.assertEqual('switch.turn_on', self.decide('85', age=-10))
    def test_override_above_upper(self): self.assertEqual('switch.turn_on', self.decide('100', override='on'))
    def test_override_unavailable(self): self.assertEqual('switch.turn_on', self.decide('85', override='unavailable'))
    def test_invalid_threshold_order(self): self.assertEqual('switch.turn_on', self.decide('85', lower=90, upper=40))
    def test_nan(self): self.assertEqual('switch.turn_on', self.decide('nan'))
    def test_invalid_range(self): self.assertEqual('switch.turn_on', self.decide('101'))
    def test_restart_and_periodic_triggers(self):
        self.assertTrue(any(t['trigger'] == 'homeassistant' for t in BLUEPRINT['triggers']))
        self.assertTrue(any(t['trigger'] == 'time_pattern' for t in BLUEPRINT['triggers']))

if __name__ == '__main__': unittest.main(verbosity=2)
