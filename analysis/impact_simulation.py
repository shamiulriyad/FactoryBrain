"""Before / after simulation of machine breakdowns on a sewing floor.

It answers one question: if the same machines break down at the same moments,
how much production time does the floor lose when people find and report
breakdowns by hand, and how much when a sensor alert starts the agent and an
approved draft maintenance record?

Every breakdown (machine, minute, kind of fault, repair work) is drawn once and
played through both ways of working, so the difference comes only from the
response time. The inputs in ASSUMPTIONS are assumptions, not measurements from
a factory. Only the standard library is used:

    python analysis/impact_simulation.py            # prints the results
    python analysis/impact_simulation.py --write    # also rewrites analysis/IMPACT.md
"""
import argparse
import heapq
import random
import statistics
from pathlib import Path

RUNS = 200
SEED = 2026

FLOOR = {
    "machines": 96,            # as registered in the demo factory (6 lines)
    "technicians": 3,
    "shift_minutes": 540 - 60,  # 08:00-17:00 without the lunch hour
    "days": 26,                # one working month
    "mtbf_hours": 160.0,       # mean running time between breakdowns of one machine
    "pieces_per_machine_hour": 60.0,  # pieces one operation passes per hour
    "performance": 0.80,       # same in both cases: the simulation doesn't change it
    "quality": 0.95,           # same in both cases
}

# (low, most likely, high) in minutes, triangular
ASSUMPTIONS = {
    "before": {
        "notice": (3, 10, 25),     # operator waits, supervisor walks by
        "report": (3, 8, 15),      # finding and telling the technician
        "diagnose": (8, 15, 30),   # looking for the cause without a history or manual at hand
    },
    "after": {
        "notice": (0.2, 0.5, 1),   # sensor message every 30-60 s, alert rule
        "report": (1, 3, 8),       # agent answer + a person reads and approves it
        "diagnose": (5, 10, 25),   # manual pages and readings are in the draft record
    },
    "repair": (10, 25, 60),        # the same repair work in both cases
}
MISSED_BY_SENSOR = 0.20            # share of faults the sensors don't see: handled as before


def tri(rng, low_mode_high):
    low, mode, high = low_mode_high
    return rng.triangular(low, high, mode)


def breakdowns(rng):
    """One month of faults: (minute, machine, seen by sensor, uniform seeds for the durations)."""
    horizon = FLOOR["shift_minutes"] * FLOOR["days"]
    events = []
    for machine in range(FLOOR["machines"]):
        t = rng.expovariate(1 / (FLOOR["mtbf_hours"] * 60))
        while t < horizon:
            events.append((t, machine, rng.random() >= MISSED_BY_SENSOR, rng.getrandbits(32)))
            t += rng.expovariate(1 / (FLOOR["mtbf_hours"] * 60))
    return sorted(events)


def play(events, way, assumptions=ASSUMPTIONS):
    """Downtime of every fault with a limited number of technicians, first come first served."""
    calls = []
    for t, machine, seen, seed in events:
        rng = random.Random(seed)  # the same draws in both ways of working
        steps = assumptions["after" if way == "after" and seen else "before"]
        notice, report, diagnose = (tri(rng, steps[k]) for k in ("notice", "report", "diagnose"))
        calls.append((t + notice + report, t, diagnose + tri(rng, assumptions["repair"])))
    free = [0.0] * FLOOR["technicians"]
    heapq.heapify(free)
    down = []
    for called, broke, work in sorted(calls):
        end = max(called, heapq.heappop(free)) + work
        heapq.heappush(free, end)
        down.append(end - broke)
    return down


def month(rng, assumptions=ASSUMPTIONS):
    events = breakdowns(rng)
    total = FLOOR["machines"] * FLOOR["shift_minutes"] * FLOOR["days"]
    row = {}
    for way in ("before", "after"):
        down = play(events, way, assumptions)
        availability = 1 - sum(down) / total
        row[way] = {
            "faults": len(down),
            "downtime_h": sum(down) / 60,
            "mttr_min": statistics.fmean(down) if down else 0.0,
            "availability": availability * 100,
            "oee": availability * FLOOR["performance"] * FLOOR["quality"] * 100,
            "lost_pieces": sum(down) / 60 * FLOOR["pieces_per_machine_hour"] * FLOOR["performance"],
        }
    return row


def simulate(runs=RUNS, seed=SEED, assumptions=ASSUMPTIONS):
    rng = random.Random(seed)
    return [month(rng, assumptions) for _ in range(runs)]


def spread(values):
    v = sorted(values)
    return statistics.fmean(v), v[int(0.05 * (len(v) - 1))], v[int(0.95 * (len(v) - 1))]


def saving(rows):
    return [(1 - r["after"]["downtime_h"] / r["before"]["downtime_h"]) * 100 for r in rows]


def pessimistic():
    """The sensor way only wins the noticing time: reporting and diagnosis stay as they are today."""
    a = dict(ASSUMPTIONS)
    a["after"] = dict(ASSUMPTIONS["before"], notice=ASSUMPTIONS["after"]["notice"])
    return a


LABELS = [
    ("downtime_h", "Machine downtime, hours a month", 1),
    ("mttr_min", "Time from fault to running again, minutes", 1),
    ("availability", "Availability, %", 2),
    ("oee", "OEE, %", 2),
    ("lost_pieces", "Lost operation passes a month", 0),
]


def report(rows, careful):
    def cell(way, key, d):
        mean, low, high = spread([r[way][key] for r in rows])
        return f"{mean:,.{d}f} ({low:,.{d}f} to {high:,.{d}f})"

    m, lo, hi = spread(saving(rows))
    cm, clo, chi = spread(saving(careful))
    faults = spread([r["before"]["faults"] for r in rows])[0]
    steps = [("Noticing the fault", "notice"), ("Reporting / approving", "report"), ("Finding the cause", "diagnose")]
    show = lambda t: " / ".join(f"{x:g}" for x in t)
    out = [
        "# Before / after: what a faster response to breakdowns could save",
        "",
        "**This is a simulation, not a result measured in a factory.** The input times are our assumptions; a pilot has to measure the real ones.",
        "",
        f"With these assumptions, machine downtime falls by **{m:.0f} %** (90 % of the runs: {lo:.0f} to {hi:.0f} %).",
        f"If the sensors only save the noticing time and nothing else gets faster, it falls by {cm:.0f} % ({clo:.0f} to {chi:.0f} %).",
        "",
        f"## Results ({len(rows)} simulated months, about {faults:.0f} breakdowns each)",
        "",
        "Mean, with the range that holds 90 % of the runs.",
        "",
        "| | Found and reported by hand | Sensor alert, agent, approved record |",
        "|---|---|---|",
    ]
    out += [f"| {label} | {cell('before', k, d)} | {cell('after', k, d)} |" for k, label, d in LABELS]
    out += [
        "",
        "Availability and OEE move little because one machine rarely breaks down. OEE here changes only through availability; performance and quality are held equal.",
        "A lost operation pass is one piece not passing one machine. It is not a lost finished garment.",
        "",
        "## Assumptions",
        "",
        f"- {FLOOR['machines']} machines, {FLOOR['technicians']} technicians, {FLOOR['days']} working days of {FLOOR['shift_minutes'] / 60:g} hours.",
        f"- A machine breaks down once in {FLOOR['mtbf_hours']:g} running hours on average, at random.",
        f"- {MISSED_BY_SENSOR * 100:.0f} % of the faults are not seen by the sensors and are handled by hand.",
        f"- Repair work takes the same time in both cases: {show(ASSUMPTIONS['repair'])} minutes.",
        f"- Performance {FLOOR['performance'] * 100:g} %, quality {FLOOR['quality'] * 100:g} %, {FLOOR['pieces_per_machine_hour']:g} pieces per machine-hour.",
        "",
        "Minutes per step (lowest / most likely / highest):",
        "",
        "| Step | By hand | Sensor and agent |",
        "|---|---|---|",
    ]
    out += [f"| {label} | {show(ASSUMPTIONS['before'][k])} | {show(ASSUMPTIONS['after'][k])} |" for label, k in steps]
    out += [
        "",
        "## Method",
        "",
        "Each run draws one month of breakdowns and plays the same breakdowns through both ways of working, with the same repair work.",
        "Faults wait when all technicians are busy. The simulation leaves out faults that a warning would prevent, false alarms and the cost of the sensors.",
        "",
        f"Run it again with `python analysis/impact_simulation.py --write` (seed {SEED}).",
        "",
    ]
    return "\n".join(out)


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--write", action="store_true")
    text = report(simulate(), simulate(assumptions=pessimistic()))
    if p.parse_args().write:
        Path(__file__).with_name("IMPACT.md").write_text(text, encoding="utf-8")
    print(text)
