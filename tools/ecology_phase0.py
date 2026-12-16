"""Validate a closed Phase 0 daily trace or repeated-habitat annual trace."""
import argparse
import csv
from pathlib import Path
from statistics import mean

from compare_phase0 import observations


def habitat(path):
    previous = None
    with path.open(encoding="utf-8-sig", newline="") as source:
        for year, data in enumerate(csv.DictReader(source), 1):
            if None in data or None in data.values():
                raise ValueError(f"Malformed year {year}")
            row = {k: int(v) for k, v in data.items()}
            if row["year"] != year or min(row.values()) < 0:
                raise ValueError(f"Invalid year {year}")
            for k in ("born", "predated", "lost", "hungry", "wolfBorn", "wolfLost",
                      "wolfStarved", "kills", "attacks", "packDays", "longestFast"):
                if previous and row[k] < previous[k]:
                    raise ValueError(f"Decreasing {k} in year {year}")
            deer = row["deer"] - row["born"] + row["predated"] + row["lost"]
            wolves = row["wolves"] - row["wolfBorn"] + row["wolfLost"]
            if previous is None:
                founders = deer, wolves
            if (min(deer, wolves) < 0 or (deer, wolves) != founders or
                    row["minDeer"] > row["deer"] or row["minWolves"] > row["wolves"] or
                    row["hungry"] > row["lost"] or row["wolfStarved"] > row["wolfLost"] or
                    not row["predated"] <= row["kills"] <= row["attacks"] <= row["packDays"] or
                    row["longestFast"] > year * 365):
                raise ValueError(f"Unbalanced wildlife in year {year}")
            yield row
            previous = row


def summarize(path, years, repeated, require_food=False, require_coexistence=False):
    if years < 1:
        raise ValueError("Provide a positive year count")
    minima = {"deer": float("inf"), "wolves": float("inf")}
    if repeated:
        rows = list(habitat(path))
        for row in rows:
            for key in minima:
                minima[key] = min(minima[key], row["min" + key.title()])
        mode = "repeated habitat"
    else:
        # Keep one row per year even for a trace spanning many centuries.
        rows = []
        day = -1
        for day, row in enumerate(observations(path)):
            for key in minima:
                minima[key] = min(minima[key], int(row[key]))
            if day and day % 365 == 0:
                rows.append(row)
        if day != years * 365:
            raise ValueError(f"Expected {years} complete years including founding")
        if int(rows[-1]["arrived"]) or int(rows[-1]["wolfArrived"]):
            raise ValueError("Immigration recorded in closed run")
        mode = "coupled"
    if len(rows) != years:
        raise ValueError(f"Expected {years} complete years")
    print(f"{path.name} | {mode} | {years} {'year' if years == 1 else 'years'}")
    for key, minimum in minima.items():
        ends = [int(row[key]) for row in rows]
        window = max(1, min(10, years // 2))
        print(f"  {key} minimum {minimum}, final {ends[-1]}, first/last {window} "
              f"year-end means {mean(ends[:window]):.1f} / {mean(ends[-window:]):.1f}")
        if years > 20:
            # Compare adjacent late windows so that the founding surge does
            # not mask a decline near the end of a long experiment.
            print(f"    previous/last {window} means {mean(ends[-2 * window:-window]):.1f} / "
                  f"{mean(ends[-window:]):.1f}, last range {min(ends[-window:])} to {max(ends[-window:])}")
        if require_coexistence and minimum == 0:
            raise ValueError(f"No continuous {key} population")
    if not repeated:
        last = rows[-1]
        print(f"  people {last['people']}, unmet rations {last['shortfall']}, "
              f"low-energy deaths {last['starved']}, spoilage {last['spoilage']}")
        if require_food and (int(last["people"]) <= 0 or float(last["need"]) <= 0 or
                             float(last["shortfall"]) or int(last["starved"])):
            raise ValueError("Expected residents with all demand met and no low-energy deaths")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("traces", nargs="+", type=Path)
    parser.add_argument("--years", type=int, required=True)
    parser.add_argument("--habitat", action="store_true", help="Read annual TerrariumWild.csv files")
    parser.add_argument("--require-food", action="store_true", help="Require fed, surviving residents")
    parser.add_argument("--require-coexistence", action="store_true", help="Require deer and wolves every day")
    args = parser.parse_args()
    if args.habitat and args.require_food:
        parser.error("Habitat replays have no residents")
    for trace in args.traces:
        try:
            summarize(trace, args.years, args.habitat, args.require_food, args.require_coexistence)
        except (ValueError, KeyError, OSError, csv.Error) as error:
            parser.exit(1, f"{trace.name} - {error}\n")
