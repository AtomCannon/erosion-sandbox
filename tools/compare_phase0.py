"""Compare two SimulationSmoke daily CSV files. No third-party packages required."""
import argparse
import csv
import math
from itertools import zip_longest
from pathlib import Path


def observations(path):
    with path.open(encoding="utf-8-sig", newline="") as source:
        previous = None
        causes = ("hungerLoss", "crowdLoss", "wolfBorn", "wolfLost", "wolfArrived", "starved")
        hunt = ("packDays", "attackDays", "wolfKills", "longestFast", "wolfStarved")
        for day, row in enumerate(csv.DictReader(source)):
            if None in row or None in row.values() or int(row["day"]) != day:
                raise ValueError(f"{path.name} has a missing or malformed day {day}")
            if not row["history"] or not all(math.isfinite(float(v)) for k, v in row.items() if k != "history"):
                raise ValueError(f"{path.name} invalid sample on day {day}")
            if previous is None:
                founders = int(row["deer"])
                wolves = int(row["wolves"])
                extended = any(key in row for key in causes)
                if extended and not all(key in row for key in causes):
                    raise ValueError(f"{path.name} incomplete wildlife diagnostics")
                tracking = any(key in row for key in hunt)
                if tracking and (not extended or not all(key in row for key in hunt)):
                    raise ValueError(f"{path.name} incomplete hunt diagnostics")
            if tracking:
                packs, attacks, kills, fast, deaths = (int(row[key]) for key in hunt)
                if not (0 <= int(row["predated"]) <= kills <= attacks <= packs
                        and 0 <= fast <= day and 0 <= deaths <= int(row["wolfLost"])):
                    raise ValueError(f"{path.name} invalid hunt balance on day {day}")
                for key in hunt:
                    if previous and int(row[key]) < int(previous[key]):
                        raise ValueError(f"{path.name} decreasing {key} on day {day}")
            if extended:
                for key in causes:
                    if int(row[key]) < (int(previous[key]) if previous else 0):
                        raise ValueError(f"{path.name} decreasing {key} on day {day}")
                pack = wolves + int(row["wolfBorn"]) + int(row["wolfArrived"]) - int(row["wolfLost"])
                if pack < 0 or int(row["wolves"]) != pack:
                    raise ValueError(f"{path.name} wolf balance on day {day}")
                if int(row["hungerLoss"]) + int(row["crowdLoss"]) > int(row["lost"]):
                    raise ValueError(f"{path.name} excess deer losses on day {day}")
            for key in ("born", "arrived", "hunted", "predated", "lost", "need", "shortfall",
                        "grain", "gather", "fish", "meat", "spoilage"):
                if float(row[key]) < (float(previous[key]) if previous else 0):
                    raise ValueError(f"{path.name} decreasing {key} on day {day}")
            deer = (founders + int(row["born"]) + int(row["arrived"])
                    - int(row["hunted"]) - int(row["predated"]) - int(row["lost"]))
            if deer < 0 or int(row["deer"]) != deer or float(row["shortfall"]) > float(row["need"]):
                raise ValueError(f"{path.name} unbalanced accounts on day {day}")
            yield row
            previous = row


def compare(a, b, days):
    total = 0
    for day, (left, right) in enumerate(zip_longest(observations(a), observations(b))):
        if left is None or right is None:
            raise ValueError(f"One trace ends before day {day}")
        if left != right:
            changes = [f"{k} {left.get(k)} vs {right.get(k)}" for k in sorted(left.keys() | right.keys())
                       if left.get(k) != right.get(k)]
            raise ValueError(f"First difference on day {day} - " + ", ".join(changes))
        total += 1
    if days < 1 or total != days + 1:
        raise ValueError(f"Expected founding and {days} days, found {total} observations")
    print(f"All {total} observations match. Final history {left['history']}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("first", type=Path)
    parser.add_argument("second", type=Path)
    parser.add_argument("--days", type=int, default=1095)
    args = parser.parse_args()
    try:
        compare(args.first, args.second, args.days)
    except (ValueError, KeyError, OSError, csv.Error) as error:
        parser.exit(1, str(error) + "\n")
