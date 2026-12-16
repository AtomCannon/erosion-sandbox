# Terrarium development backlog

Phase 00 closed on 2026-12-15. These issues remain open in their owning phases. They do not delay the [Phase 01 integrity work](../PHASE_1.md). The [original measurements](../PHASE_0.md#coupled-validation-and-handoff) are preserved for comparison.

| ID | Phase | Evidence and next action | Evidence for resolution |
| --- | --- | --- | --- |
| PERF-01 | 02 · Performance | The 2048² editor runs overlapped other tests. GPU frame timing was unavailable. Profile one isolated world, including CPU work, GPU readback, save memory peaks and queue latency. Target measured hotspots for Jobs or Burst. | Compare the same seed and duration before and after, report timing and memory, and verify daily histories and outstanding work. |
| FOOD-01 | 05 · Farming and food distribution | **Highest priority within Phase 05.** Four of five inhabited worlds missed rations. On 1024² seed 31415, year 19 yielded no grain. On 2048² seed 27182, year 15 yielded 2,033.8 rations and hunters took 63 deer. Trace maturity, weather damage, labor, relief journeys and spoilage. [Annual ledger](../PHASE_0.md#coupled-food-and-hunting-pressure) | Account for crop losses and delivery timing in both cases. Correct any accounting or scheduling defect and rerun the failing interval. Retain genuine scarcity and finite donor stocks. |
| ECO-01 | 05 · Ecology | Examine the initial range adjustment, forage bounds, calf allocation between herds, small-pack viability and the response to harvest shocks. The 2048² seed 31415 wolf screen failed at 16 years and passed at 22. | Compare recruitment, hunting, predation, hunger and other losses under matched conditions. Retain both windows, the no-human control and an empty habitat that can go extinct. |
| VIEW-01 | 10 · Presentation | Outer water edges showed speckling. Review shoreline rendering, low-speed motion, interface and thumbnails on the target display. | Capture representative before and after views and verify observer changes preserve the simulation history. |
| LONG-01 | 12 · Long-run validation | The century trials repeated first-year habitat without people. Fully coupled trials covered 16–25 years in river deltas. Extend the post-shock 27182 case and test other landscapes, seeds and century-scale coupled runs. | Publish test settings, failures, resource balances, population minima, late trends and recovery. Keep repeated habitat and evolving worlds separate. |
| PORT-01 | 12 · Release validation | Single-host results do not establish cross-device replay, GPU performance or filesystem replacement support. Check different backends, cold launches and target platforms. | Record the supported combinations and first divergence or failure for exceptions. Keep the Phase 01 local replay as the reference. |

## Triage rule

Record a new finding with its owner, evidence, smallest useful reproduction and completion check. Only a fundamental defect that prevents the active phase from meeting a written criterion blocks it. Keep other work here. Reserve expensive simulations for the scheduled validation milestone. A larger backlog does not extend a phase by itself.
