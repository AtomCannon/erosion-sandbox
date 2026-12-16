"""Regression cases for the Phase 0 CSV checks. No Unity host required."""
import csv
import io
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path

from ecology_phase0 import check_stability, summarize


class EcologyTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.trace = Path(folder.name, "test.csv")

    def check(self, rows, years=1, habitat=False, **expectations):
        with self.trace.open("w", newline="", encoding="utf-8") as target:
            writer = csv.DictWriter(target, fieldnames=rows[0].keys())
            writer.writeheader()
            writer.writerows(rows)
        with redirect_stdout(io.StringIO()):
            summarize(self.trace, years, habitat, **expectations)

    @staticmethod
    def daily():
        counters = dict.fromkeys(
            "born arrived hunted predated lost gather fish meat grain shortfall spoilage "
            "hungerLoss crowdLoss wolfBorn wolfLost wolfArrived starved packDays attackDays "
            "wolfKills longestFast wolfStarved".split(), 0)
        return [dict(counters, day=d, history="A", people=1, need=d, wolves=2, deer=10)
                for d in range(366)]

    def test_food_expectation(self):
        rows = self.daily()
        self.check(rows, require_food=True, require_coexistence=True)
        for key in ("shortfall", "starved"):
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, "demand"):
                rows[-1][key] = 1
                self.check(rows, require_food=True)
            rows[-1][key] = 0

    def test_invalid_cause_even_if_totals_balance(self):
        rows = self.daily()
        rows[8]["wolfStarved"] = 1
        with self.assertRaisesRegex(ValueError, "hunt balance on day 8"):
            self.check(rows)

    def test_late_screen(self):
        # Founding overshoot is outside the measured windows. A small
        # breeding pack can alternate between two and three animals.
        rows = self.daily()[:16]
        for i, row in enumerate(rows):
            row.update(deer=410 - i * 10 if i < 10 else 200 + i % 2, wolves=2 + i % 2)
        with redirect_stdout(io.StringIO()):
            check_stability(rows)
            with self.assertRaisesRegex(ValueError, "16 complete"):
                check_stability(rows[:-1])
            for i, row in enumerate(rows):
                row["deer"] = 220 - i
            with self.assertRaisesRegex(ValueError, "continuous deer decline"):
                check_stability(rows)
            for i, row in enumerate(rows):
                row["deer"] = 200 if i < 13 else 145
            with self.assertRaisesRegex(ValueError, "deer window shift"):
                check_stability(rows)
            with self.assertRaisesRegex(ValueError, "fully coupled"):
                summarize(self.trace, 100, True, require_stability=True)

    def test_lone_wolf_is_not_viable(self):
        rows = self.daily()
        rows[-1].update(wolfLost=1, wolves=1)
        self.check(rows, require_coexistence=True)
        with self.assertRaisesRegex(ValueError, "breeding pair"):
            self.check(rows, require_stability=True)

    def test_missing_final_day(self):
        with self.assertRaisesRegex(ValueError, "complete years"):
            self.check(self.daily()[:-1])

    def test_arrivals_in_closed_run(self):
        rows = self.daily()
        rows[-1].update(wolves=3, wolfArrived=1)
        with self.assertRaisesRegex(ValueError, "Immigration"):
            self.check(rows)

    def test_annual_accounting_and_extinction(self):
        first = dict(year=1, deer=10, wolves=2, minDeer=10, minWolves=2, ibex=0,
                     born=1, predated=1, lost=0, hungry=0, wolfBorn=0, wolfLost=0,
                     wolfStarved=0, kills=1, attacks=1, packDays=365, longestFast=10)
        second = dict(first, year=2, wolves=0, minWolves=0, wolfLost=2, wolfStarved=2)
        self.check([first, second], 2, habitat=True)
        with self.assertRaisesRegex(ValueError, "continuous wolves"):
            self.check([first, second], 2, habitat=True, require_coexistence=True)
        second["deer"] += 1
        with self.assertRaisesRegex(ValueError, "Unbalanced wildlife"):
            self.check([first, second], 2, habitat=True)


if __name__ == "__main__":
    unittest.main()
