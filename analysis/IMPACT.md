# Before / after: what a faster response to breakdowns could save

**This is a simulation, not a result measured in a factory.** The input times are our assumptions; a pilot has to measure the real ones.

With these assumptions, machine downtime falls by **24 %** (90 % of the runs: 22 to 26 %).
If the sensors only save the noticing time and nothing else gets faster, it falls by 14 % (12 to 15 %).

## Results (200 simulated months, about 126 breakdowns each)

Mean, with the range that holds 90 % of the runs.

| | Found and reported by hand | Sensor alert, agent, approved record |
|---|---|---|
| Machine downtime, hours a month | 148.7 (125.6 to 169.2) | 113.2 (95.9 to 129.6) |
| Time from fault to running again, minutes | 71.0 (69.3 to 72.9) | 54.0 (51.9 to 56.0) |
| Availability, % | 99.26 (99.15 to 99.37) | 99.43 (99.35 to 99.52) |
| OEE, % | 75.43 (75.36 to 75.52) | 75.57 (75.51 to 75.63) |
| Lost operation passes a month | 7,140 (6,031 to 8,124) | 5,432 (4,602 to 6,220) |

Availability and OEE move little because one machine rarely breaks down. OEE here changes only through availability; performance and quality are held equal.
A lost operation pass is one piece not passing one machine. It is not a lost finished garment.

## Assumptions

- 96 machines, 3 technicians, 26 working days of 8 hours.
- A machine breaks down once in 160 running hours on average, at random.
- 20 % of the faults are not seen by the sensors and are handled by hand.
- Repair work takes the same time in both cases: 10 / 25 / 60 minutes.
- Performance 80 %, quality 95 %, 60 pieces per machine-hour.

Minutes per step (lowest / most likely / highest):

| Step | By hand | Sensor and agent |
|---|---|---|
| Noticing the fault | 3 / 10 / 25 | 0.2 / 0.5 / 1 |
| Reporting / approving | 3 / 8 / 15 | 1 / 3 / 8 |
| Finding the cause | 8 / 15 / 30 | 5 / 10 / 25 |

## Method

Each run draws one month of breakdowns and plays the same breakdowns through both ways of working, with the same repair work.
Faults wait when all technicians are busy. The simulation leaves out faults that a warning would prevent, false alarms and the cost of the sensors.

Run it again with `python analysis/impact_simulation.py --write` (seed 2026).
