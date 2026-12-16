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


def check_stability(rows):
    """Screen closed, fully coupled year ends after the first ten years."""
    window = min(10, (len(rows) - 10) // 2)
    if window < 3:
        raise ValueError("Stability requires at least 16 complete coupled years")
    start = len(rows) - 2 * window
    late = rows[start:]
    print(f"  Year ends {start + 1}-{start + window} versus {start + window + 1}-{len(rows)}")
    failures = []
    for key in ("deer", "wolves"):
        counts = [int(r[key]) for r in late]
        early, recent = mean(counts[:window]), mean(counts[window:])
        # Least-squares slope across evenly spaced year ends, expressed as
        # the fitted change from first to last. Also show the actual sequence.
        x = [i - (len(counts) - 1) / 2 for i in range(len(counts))]
        slope = sum(t * v for t, v in zip(x, counts)) / sum(t * t for t in x)
        change = slope * (len(counts) - 1)
        tolerance = 1 if key == "wolves" else 0
        print(f"  {key} {counts} means {early:.2f} to {recent:.2f}, fitted change {change:+.2f}")
        if abs(recent - early) > max(tolerance, .10 * early):
            failures.append(key + " window shift")
        if abs(change) > max(tolerance, .15 * mean(counts)):
            failures.append(key + " fitted trend")
        if key == "deer" and all(b < a for a, b in zip(counts, counts[1:])):
            failures.append("continuous deer decline")
    # Include the previous year end as the boundary for cumulative events.
    first, last = rows[start - 1], rows[-1]

    def delta(key):
        return int(last[key]) - int(first[key])

    other = delta("lost") - delta("hungerLoss") - delta("crowdLoss")
    print(f"  Deer net {delta('deer'):+}, births {delta('born')}, predation {delta('predated')}, "
          f"human hunting {delta('hunted')}, hunger {delta('hungerLoss')}, "
          f"crowding {delta('crowdLoss')}, other losses {other}")
    if failures:
        raise ValueError("Late stability screen failed - " + ", ".join(failures))


def summarize(path, years, repeated, require_food=False, require_coexistence=False,
              require_stability=False):
    if require_stability and repeated:
        raise ValueError("Stability requires a fully coupled daily trace")
    if require_stability:
        require_coexistence = True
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
        if require_stability and key == "wolves" and minimum < 2:
            raise ValueError("No breeding pair can remain with fewer than two wolves")
    if not repeated:
        last = rows[-1]
        print(f"  people {last['people']}, unmet rations {last['shortfall']}, "
              f"low-energy deaths {last['starved']}, spoilage {last['spoilage']}")
        if require_stability:
            check_stability(rows)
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
    parser.add_argument("--require-stability", action="store_true",
                        help="Check daily coexistence and post-decade drift in 16+ coupled years")
    args = parser.parse_args()
    if args.habitat and args.require_food:
        parser.error("Habitat replays have no residents")
    for trace in args.traces:
        try:
            summarize(trace, args.years, args.habitat, args.require_food, args.require_coexistence,
                      args.require_stability)
        except (ValueError, KeyError, OSError, csv.Error) as error:
            parser.exit(1, f"{trace.name} - {error}\n")
