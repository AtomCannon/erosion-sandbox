# Phase 00 | Simulation baseline and integrity

**Closed on 2026-12-15 · Signed off at `f1b3da0`.** Continue with [Phase 01](PHASE_1.md). The [backlog](docs/BACKLOG.md) assigns the remaining work. Earlier open-status notes below describe individual experiments and are superseded by this decision.

## Sign-off

The original [completion evidence](#completion-evidence) is satisfied. The isolated Unity baseline, scheduling and save tests, multiple speeds and grid sizes, rendered review and reproducible diagnostics are recorded below. Five final inhabited worlds covered 108 coupled world-years across three seeds. All passed the late wildlife screen at their tested endpoints. Four missed rations, three recorded low-energy deaths and one earlier wolf trend check failed at year 16. These remain visible in the [final results](#coupled-validation-and-handoff) and backlog.

No more Phase 00 experiments are scheduled. Release 0.2 also requires Phase 01. This sign-off does not merge the draft or deploy to a player world. For reproduction see the [coupled trials](#reproducing-the-coupled-trials), [vision](docs/VISION.md), [roadmap](docs/ROADMAP.md) and [engine map](docs/ENGINE.md).

## Starting point

The Unity source is under `Unity/Assets/Terrarium`. The root browser prototype is historical. The repository is an asset tree, so validation requires a Unity host project. The baseline is the unity branch at ea5d064. Draft PR #1 at eec2fb7 retains overdue daily work, exposes pending seconds and completed days, and adds an editor clock check. A clean compile and clock check passed in an isolated Unity 6000.7.0f1 host. The active project is a separate installation. A branch change does not deploy it.

## Dependencies and invariants

1. WorldGen and Hydrology create seeded geology and drainage. TerrariumSim owns GPU textures, physical time, Climate, Atmosphere and asynchronous summaries. Preserve generator compatibility because saves regenerate bedrock from the seed.
2. PeopleWorld waits for the first land and planning summaries before founding. Land, Wildlife and Society consume day boundaries. Daily work includes callbacks, path wear, planning requests, records and annual snapshots. Structures and dig requests feed physical edits back to the GPU. A queued day does not imply a stored historical environment.
3. Rendering and observer UI depend on published simulation state. Keep camera and UI work separate from authoritative time. Profile the effects of readback cadence, frame budget and generation separately.
4. SaveSystem combines a versioned header, compressed graph and GPU state. SaveRoot stores day and fractional or overdue seconds. GraphSerializer uses field names and compiler-generated delegate names. Renaming methods containing callbacks may invalidate pending work. Annual map samples provide a view of the past, not a restorable checkpoint.

## Completion evidence

- Reconcile version and dependencies, protect the original, measure a reproducible isolated baseline and check the console.
- Prove whole and fractional daily work survive caps, idle frames and serialization. Track invalid values and performance. Verify actual runtime callers.
- Measure multiple speeds and sizes. Check population and resource accounting, memory, timing and save continuity. Report unsupported or unmeasured values explicitly.
- Run for at least three simulated years, compare several seeds, visually review the rendered scene and document remaining risks. Keep longer roadmap tests separate.
- Preserve working changes in Git. Any live deployment is a separate operation. Never interrupt an active world.

## 2026-12-14 | Isolated Unity validation

**Initial findings.** The clock, pause, restore and accounting checks passed. Histories still diverge with identical settings. At this point reproducibility and profiling were still pending. The active editor was connected through Unity MCP and in paused Play Mode during inspection. Its Assets, scene and saves were left alone. No live deployment or merge.

### What changed

- [SeasonDayClock](Unity/Assets/Terrarium/Scripts/People/SeasonDayClock.cs) owns the 40-day frame budget. It accumulates simulated seconds in double precision scaled by 365, subtracts one year-length per daily update and keeps fractional and overdue work. Pause suspends consumption. The old float field remains readable. New graphs also store the rounding residual. Invalid clock data is checked before applying a saved world.
- [PeopleWorld](Unity/Assets/Terrarium/Scripts/People/PeopleWorld.cs) dates each completed day from physical time minus its outstanding queue. Seasonal food, camp and field decisions, elapsed years and notices use the day being processed. Physical time continues independently. Current weather and asynchronous land data are still current samples. This does not replay the missing environmental history of an overdue day.
- [SaveSystem](Unity/Assets/Terrarium/Scripts/Save/SaveSystem.cs) replaces an existing file only after the new file is complete. The graphics-free clock test checks initial creation, a missing replacement and a successful replacement. Batch saves skip the Game View thumbnail. Interactive saves retain it.
- [Clock checks](Unity/Assets/Terrarium/Editor/SeasonDayClockChecks.cs) cover fractions, exact boundaries, idle catch-up, invalid inputs, calendar rollover, delayed notices, old and new field layouts and replacement safety. The 1,000-year test exercises **scheduler arithmetic only**. An independent graph from eec2fb7 restored at day 1,095 with 38 people and 0.10945797 seconds pending. That fixture came from a generated test world.
- [SimulationSmoke](Unity/Assets/Terrarium/Editor/SimulationSmoke.cs) creates a fresh scene, waits at time zero for the founding maps, then unpauses the simulation. It checks daily time accounting within 0.001 seconds and the work cap each sampled frame. At founding, every 30 days and at the end it checks unique living IDs, births minus deaths and finite, nonnegative band food, wood and goods with a 0.0001 tolerance. It tests a three-frame pause, graph serialization, GPU state reload and living IDs. An optional compressed-file test saves through the regular API, deliberately changes the birth counter, then checks header fields, object replacement, clock and living population after loading.

### Reproduction

Use a **disposable** independent Unity 6000.7.0f1 Windows host with matching settings, URP 17.7, Input System 6.7, Direct3D 12, compute support and the project's fonts and resources. The Git repository contains an asset tree. Preserve the host's Unity metadata and dependencies, overlay the tracked Terrarium files under Assets and keep its Saves separate. The test host omitted the MCP package. Allow imports to complete. Run one editor process at a time.

```text
Unity -batchmode -nographics -quit -projectPath "<test host>" -executeMethod Terrarium.EditorTools.SeasonDayClockChecks.Run -logFile "<clock log>"
Unity -batchmode -projectPath "<test host>" -executeMethod Terrarium.EditorTools.SimulationSmoke.Run -terrariumSize 256 -terrariumDays 1095 -terrariumSpeed 400 -terrariumSeed 16180 -terrariumRender 0 -terrariumDisk 1 -logFile "<smoke log>"
Unity -batchmode -projectPath "<test host>" -executeMethod Terrarium.EditorTools.SimulationSmoke.Run -terrariumSize 2048 -terrariumDays 5 -terrariumSpeed 4 -terrariumSeed 31415 -terrariumRender 1 -logFile "<render log>"
```

The runtime test needs graphics even without a camera. It enters Play Mode and exits itself. Omit both `-quit` and `-nographics` for it. Require exit code 0 and the final pass message. It times out after 600 seconds of editor updates. The opt-in disk test requires an empty Saves folder and leaves one synthetic save. The optional camera writes `Library/TerrariumSmoke.png` at 1024 × 576. Preserve each image before the next rendered run.

### Measurements

River delta coast, 2,400 simulated seconds per year, 12 physical steps per frame maximum, adaptive step, no observer UI. The original eec2fb7 build passed its editor check. With an earlier harness, 256² seed 31415 at 400× took 18.733 seconds for 1,095 days (58.45 days/s), ending at 38 people and zero deer. Startup was unconstrained. These observations do not establish a speedup or a demographic effect of the patch.

The controlled runs below all started at zero simulated seconds. Rows A and B repeat the same settings. The disk row adds the full compressed round trip after measurement. The other rows use the in-memory checks. CPU is sampled frame time in milliseconds. Allocated MiB is a single Unity allocation reading before serialization. Throughput includes the pause check and excludes generation and save work.

| Grid | Seed | Days | Requested | Camera | Start + births − deaths = end | Starved | Deer at end | Days/s | CPU ms | MiB |
|---|---|---|---|---|---|---:|---:|---:|---:|---:|
| 256² A | 31415 | 1,095 | 400× | Off | 150 + 9 − 114 = 45 | 106 | 0 | 59.08 | 0.519 | 446 |
| 256² B | 31415 | 1,095 | 400× | Off | 150 + 13 − 113 = 50 | 102 | 0 | 59.07 | 0.561 | 444 |
| 256² disk | 16180 | 1,095 | 400× | Off | 153 + 19 − 82 = 90 | 65 | 0 | 58.59 | 0.525 | 445 |
| 512² | 27182 | 1,095 | 400× | Off | 161 + 20 − 90 = 91 | 76 | 0 | 42.02 | 1.053 | 456 |
| 512² | 27182 | 8 | 8× | On | 161 + 0 − 0 = 161 | 0 | 101 | 1.23 | 1.871 | 503 |
| 2048² | 31415 | 5 | 4× | On | 159 + 0 − 0 = 159 | 0 | 1,662 | 0.61 | 8.726 | 684 |

The compressed test wrote 3,215,484 bytes and restored through the file API. GPU frame timing was unavailable. Allocation excludes peak process and GPU memory. The rendered tests show the terrain, exposed strata, vegetation and surface water, with visible speckling at outer water edges. They do not measure interactive 4K FPS or verify UI, thumbnail quality or sustained high-resolution performance. Existing compute shader warnings include a possibly uninitialized flux variable and integer divisions in the ecological kernel.

### Original investigation queue

1. **Locate the first divergent day.** At 512² seed 27182 an unconstrained 8× camera run and a 400× camera-free run started with 161 and 172 people. Holding the test clock through founding brought both to 161. The 256² repeats still diverge. Compare daily digests of random states, populations, stocks, ecological sample versions, plan delivery dates and physical step counts. Change one variable at a time. Test fixed physical scheduling and controlled map delivery independently. The production startup path remains unchanged.
2. **Trace scarcity.** Every controlled three-year run here ended with no deer and heavy starvation. These small worlds differ in habitat and area. Track forage, herd births, hunting, predation, yield, travel and consumption by season. Compare uninhabited and inhabited controls and larger maps before changing rates. No forced replenishment or target survivor counts.
3. **Profile and review.** Collect GPU timing, memory peaks, readback latency, UI frame percentiles and a longer 2048² run. Inspect the water edge and flux warning independently. Test full resource and boundary budgets beyond the stock checks.
4. **Continue integrity work.** Test resumed execution through a season transition, pending delegates, old full-file fixtures, interrupted writes and platform support for replacement. Preserve stable identities and date environmental inputs. Keep the draft open until evidence and visual review support deployment. The [long-run suite](docs/ROADMAP.md#benchmark-program) remains ahead.

## Investigation | Divergence and food pressure

Added daily population, random state, climate, stock flow and deer mortality diagnostics to the isolated runner. On 256² seed 31415 at 400×, the two baseline histories agreed at day zero (9AE78742A2648124). Their first day landed at 6.6596756 and 6.839197 simulated seconds, with different temperatures despite identical society and wildlife random states. Physical step size, climate grouping and the real-time sampling schedule all depended on rendering.

In the inhabited baseline, 27 founders plus one calf were lost to 23 human hunts and five wolf kills by day 150. With people disabled the same seed had 13 deer after a year, including five births and 19 wolf kills. The model placed eight wolves even on 2.36 km². During the first 30 days all bands combined gathered only 12.2 person-days of plants against 3,748.5 person-days of demand. The 12 m ecology grid gave workers one sixteenth the patch area assumed by the 48 m calibration. At day 1,095 there were 106 deaths classified as starvation and 10,737.6 person-days of unmet demand. The original classifier uses low energy at death as a proxy.

### Separating corrections

- Gathering and fishing now cover the original physical radii of 96 and 144 metres. Spot choice compares the available patch and travel distance. A hunt must actually encounter the herd. Rarity, fear and distance affect the attempt as well as its predicted value. A wolf attack uses metres consistently and a tiny domain no longer gets a mandatory resident pack. No survival floor was added. On the previous clock these changes plus low-store labor priority kept 12 and 67 deer alive in the 256² and 512² runs. The smaller world still lost 103 people to low energy.
- Fixed steps, seeded weather, map delivery barriers and a common founding boundary gave the same daily history through day 90 at 400× without a camera and 180× with one. The crowded 256² run still recorded 93 low-energy deaths. Timing alone did not explain the food crisis.
- The two-camp startup could put both camps on the same location when its minimum separation exceeded the entire map. A first land-aware placement experiment preserved all four peoples and started 70 and 65 people on the two 256² seeds. It reduced low-energy deaths to 19 and 20. Annual inspections showed villages accumulating thousands of person-days of grain while neighboring foragers exhausted their supplies. The next comparison changes labor allocation and checks the donor's projected reserve at delivery.

### Physical time and resource accounting | 2026-12-15

- Each 0.15 s tick advances the weather stream, physics, derived maps, atmosphere and motion. Only the number of ticks requested depends on the frame. An accumulator in double precision feeds the existing seconds interface. The engine stops the batch at day boundaries and waits for founding and scheduled map requests. Ecology version advances after all five maps and the ice observation complete. Map requests carry a generation check to prevent callbacks from a previous world affecting a new one. Atmosphere and ice sampling now use physical time. Weather draws have their own saved stream. Old saves without it begin a fresh weather sequence from the world seed.
- Daily traces record sampled state, not every GPU cell. The cumulative 64-bit fingerprint covers days, random streams, map versions, weather temperature, herd positions and energy, deer flows, food flows, births and deaths, band locations and stores, and individual IDs, work, health and energy. The runner checks deer balance every day and finite, nonnegative fish, forage and plant stocks at the regular audit. At this milestone the food and deer counters reset on restore. The continuation work below preserves them.
- The new default **changes the founding population**, never culls an existing world. Preserve the requested tribes. Give each a separate second site only where the search succeeds. Estimate forager families from the seasonal integral of plant regrowth and potential fish production shared across foraging tribes, allowing one season of storage loss and 3.25 adult rations per household per day. Retain at least one family. This is an initial-condition estimate, not a carrying capacity enforced during play. The original two-band placement is available with `-terrariumCrowded 1`.
- Adequately provisioned farmers leave wild food unharvested. Gatherers and fishers account for other workers' planned take. Hungry camps ask for help earlier. Donors reserve food for their own future needs, considering planted fields, time to harvest and storage loss. The transfer debits the donor. Trade no longer credits both bands with imaginary calories. Unsettled groups can spend surplus wood on drying stores above seven days. The current assumed cost is one hearth-day per 1,000 ration-days tended each day, using the existing winter retention rate. These are simulation assumptions for calibration.
- A young worker at the end of a list could prevent every eligible adult from clearing land or crafting. Work allocation now searches for an eligible adult. A new village prioritizes its first field and defers construction under food pressure. It can still lose crops or abandon a site. Small maps can support fewer resident wolf packs because the existing area rule no longer forces at least one. Existing open-boundary immigration is recorded separately from births.

### Transition to farming

The first full 1,095-day comparison at 256² seed 31415 produced byte-identical daily CSVs with no camera at 400× and with a camera at 180×. Both small seeds finished with zero recorded low-energy deaths. On 512² seed 27182 the run still recorded 32. Two neighboring bands that learned to farm late in the year had no food by day 365. A different founding village had started with zero hectares. Site selection could rank an invalid location highest if all candidates were invalid. A new village could also assign 40% of available hands to building immediately before winter, without ever harvesting a crop.

The follow-up rejects unusable sites in the search, lets mobile bands wait for a planting window or enough winter stores, and limits non-harvest building labor while the first crop and a season of reserves are both missing. First sowing still needs land, labor and time. No grain is issued when knowledge spreads.

## Current validation and handoff

Use the isolated [batch setup](#reproduction) above. All final runs below use the revised source at `898cedb`, the River delta coast scenario, a 6 s ecology interval, 12 maximum ticks per frame and freshly generated worlds. These settings are part of the experiment. A matching seed by itself is insufficient. Keep the same build, shader platform, world parameters and input events.

**Replay procedure.** Run the following commands in separate editor processes. Copy `Library/TerrariumDays.csv` to `first.csv` before starting the next test and to `second.csv` afterward. The optional Python 3 utility needs only the standard library. The expected fingerprint belongs to this build and test environment. For an intentional model revision, compare two fresh traces before adopting a new reference.

```text
Unity -batchmode -projectPath "<test host>" -executeMethod Terrarium.EditorTools.SimulationSmoke.Run -terrariumSize 256 -terrariumDays 1095 -terrariumSpeed 400 -terrariumSeed 31415 -terrariumRender 0 -logFile "<first log>"
Unity -batchmode -projectPath "<test host>" -executeMethod Terrarium.EditorTools.SimulationSmoke.Run -terrariumSize 256 -terrariumDays 1095 -terrariumSpeed 180 -terrariumSeed 31415 -terrariumRender 1 -terrariumExpect 47753924757E36BA -logFile "<second log>"
python tools/compare_phase0.py first.csv second.csv
```

The [comparison tool](tools/compare_phase0.py) reports the first differing day and fields and independently checks row counts, cumulative quantities and deer balance. It flagged the original day-one time and temperature discrepancy. For controls, run with `-terrariumCrowded 1` to retain two founding camps per tribe, or `-terrariumPeople 0` for wildlife alone. Neither option changes fertility, mortality or harvest rates. The runtime test exits nonzero on an accounting error or an expected fingerprint mismatch. Demographic outcomes have no prescribed pass count.

### Three-year results

The last column measures unmet demand in adult daily rations. Low energy counts deaths for which the model recorded energy below 0.3. The three default starts are separate scenarios. The crowded run retains the original placement pattern so changes to founding conditions can be distinguished from changes to daily behavior.

| Grid and seed | Start + births − deaths = end | Low energy | Deer start → end | Unmet / required |
|---|---|---:|---|---|
| 256² 31415, earlier baseline | 150 + 11 − 116 = 45 | 106 | 27 → 0 | 10,737.6 / 55,111.9 |
| 256² 31415, default | 45 + 14 − 3 = 56 | 0 | 27 → 20 | 0 / 43,972.7 |
| 256² 16180, default | 52 + 8 − 6 = 54 | 0 | 41 → 26 | 0 / 46,347.4 |
| 512² 27182, default | 83 + 20 − 7 = 96 | 0 | 114 → 47 | 83.5 / 80,281.2 |
| 256² 31415, crowded | 150 + 10 − 121 = 39 | 104 | 27 → 7 | 7,633.5 / 60,044.5 |

The 512² shortage accrued on 19 days from day 440 to 471, about 0.104% of all ration demand. Neither 256² default recorded a deficit. All three default deer balances closed with **zero immigration**. Seed 31415 had six births, one hunt and 12 other losses. Seed 16180 had no births, one hunt and 14 other losses. Seed 27182 had 21 births, seven hunts and 81 other losses. These small domains had no resident packs. Deer survival here does not establish long-run stability, especially for the seed with zero recruitment.

**Do not attribute the survival difference to daily rules alone.** The original 150-person stress setup still had a substantial food deficit of 12.71% and severe mortality. There were fewer survivors than the earlier baseline. The preceding intermediate version recorded 94 low-energy deaths in this stress case. The final revision recorded 104. Fitting initial households to food and space is central to the default result. A previously crowded world remains vulnerable. No user save was modified.

### Repeatability and limits

The final 256² seed 31415 comparison matched all 1,096 observations byte for byte across 400× camera-free and 180× rendered runs. The cumulative fingerprint was 47753924757E36BA. The CSV SHA-256 was ae74f96acc5e1d0a3c22b398f1600920b772d05c769922d204372198e5931c0e. The recorded rates were 50.00 and 26.74 simulation days/s respectively. The camera-free 512² run reached 26.17 days/s. Runtime now pays for fixed tick ordering and more frequent readbacks. Measure the cost against matched starts before optimizing. The render still shows speckling near the outer water edge.

Clock and calendar checks, the weather isolation test, graph checks, replacement safety, the earlier 1,095-day graph and a new 3,145,409-byte compressed save passed. The comparison utility rejected an altered deer balance and a truncated interval. At this milestone exact continuation after loading a compressed save was unproven. Half precision layers, reset atmospheric state and transient scheduling state remain relevant. Cross-platform and cross-GPU bit identity are also unproven.

Two controls on the build immediately before the final farm-site and labor changes provide context. A 256² no-human run kept 21 deer through three years with six births and 12 other losses. A 1024² run with resident wolves had 172 + 8 − 4 = 176 people after one year with no observed low-energy deaths. Its deer balance was 416 + 69 births − 3 hunts − 59 wolf kills − 42 other losses = 381. The pack itself had disappeared by day 365. Recheck predator viability over larger habitats and more seeds.

### Ten-year extension and next tests

On 256² seed 31415 at 400× the first three years of the longer run matched the daily baseline byte for byte. At day 3,650 the population was 45 + 43 − 21 = 67. No low-energy deaths or unmet rations were recorded against 160,913.3 person-days of demand. Deer fell from 27 to 11, with 22 births, seven hunts, 31 other losses and no arrivals. The fingerprint was 9ACE11DD390421AA. The decline warrants a longer viability study.

The next experiments at this stage were to compare several larger habitats with and without people and predators. Separate calf recruitment, crowding, low energy and other natural mortality. Record what happens to individual households before shortage, especially when farming begins. Test an occupied save branch across a season boundary using a disposable fixture. Measure readback latency, GPU costs, allocation peaks and visual motion at low speeds. Continue to protect user worlds and keep experimental changes isolated from the live host.

## Continuation and scaling investigation

A production disk round trip after day 90 of the 256 river delta, seed 31415, 400x, failed the deer ledger on day 91. Cumulative counters were excluded from the graph. Independently, v1 quantizes eight layers and rebuilds weather, flux, microclimate and sampling state. A successful load or a matching population on the load screen cannot establish continuation. Keep a v1 compatibility path and compare uninterrupted daily traces against real mid-run disk loads.

Pre-change camera-free samples with fitted founders, 400x, include 1024 seed 27182 over 180 days (19.701 s, 9.14 days/s, 496 MiB reported allocation) and 2048 seed 31415 over 90 days (27.826 s, 3.23 days/s, 652 MiB). Compare identical horizons and histories after optimization.

### Continuation checkpoint

The engine payload is now v2 inside the existing container. Save native texture precision including flow and atmospheric state, physical time, fire, weather and sampling timers, the last CPU observations, planning state and food and wildlife totals. Resolve outstanding GPU requests at capture. Restore field data without requesting a new planning map on v2. Legacy v1 files retain reconstruction of omitted state. SnapshotBuffer stages the body in 4 MiB blocks instead of growing and duplicating one contiguous byte array. It still holds a full uncompressed body in memory.

An occupied 256 seed 31415 disk reload on day 328 reproduced the uninterrupted day 0–1095 CSV (47753924757E36BA). A second occupied reload on day 730 at 512 seed 27182 reproduced FA650DA89615AFBC at day 1095 and passed an immediate SHA-256 comparison of the serialized engine payload. The latter save occupied 23,436,820 bytes. Daily fingerprints sample outcomes and do not cover every byte of the evolving world. Scope is one machine, Unity version and graphics backend.

Weather sampling now overlaps independent physical ticks until another sample or a possible lightning lookup. Weather tables and the land water-distance queue are reused. In the first matched runs the 1024 sample took 16.737 s (10.75 days/s, 3.174 ms CPU frame) and the 2048 sample took 26.914 s (3.34 days/s, 10.558 ms). All 181 and 91 CSV observations matched respectively. The larger map used fewer frames but individual frames were slower. Single-run wall times are noisy and GPU timings were unavailable.

The 20-year extension on 256 seed 31415 ended at 45 + 58 − 60 = 43 residents, 27 deaths at low energy, 2,678.8 unmet of 313,510.6 ration-days. Deer ended at 27 + 42 − 24 hunts − 37 other losses = 8 with no arrivals. This falsifies an inference of stable provisioning from the first decade alone.

### Predator, grazing and food controls

Use the same disposable Unity batch command above. All runs here are fitted river deltas at 400x without a camera unless specified. The editor accepts these independent controls.

| Option | Effect |
|---|---|
| `-terrariumClosed 1` | Suppress incoming deer and wolf packs. A zero population can persist. |
| `-terrariumWolves 0` | Remove founder wolves before the first decision and exclude later wolf arrivals. The usual founder draws still occur. |
| `-terrariumPeople 0` | Omit people while retaining weather, land and wildlife dynamics. |
| `-terrariumProvisioning 1` | Log each band's food coverage, residents below 0.3 energy and hectares growing or ripe and fallow every 30 days. |
| `-terrariumResumeDay N` | Pause after day N, save to disk, perturb the old society, restore through SaveSystem and resume. Use a fresh empty Saves folder and omit the end-only disk flag. |

Compare two runs at exactly the same settings, varying only the resume option. Save Library/TerrariumDays.csv separately after each run and use `python tools/compare_phase0.py full.csv resumed.csv --days 7300`. The new columns validate wolf births, losses and arrivals, deer hunger and acute crowding losses and deaths at low energy. Other deer losses include background mortality whose probability also depends on crowding. Older CSVs remain comparable in pairs with the older columns. A change of species can change later draws on the shared wildlife random stream.

| Closed run | People | Deer accounting | Interpretation |
|---|---|---|---|
| 256 seed 31415, 20 years without people | 0 | 27 + 44 births − 52 losses = 19 | Minimum 16, no losses from low energy or acute crowding. |
| 256 seed 16180, 10 years | 52 + 32 − 33 = 51 | 41 + 16 births − 18 hunts − 27 losses = 12 | 14 deaths at low energy and 1,069.4 unmet ration-days despite near-flat headcount. |
| 1024 seed 27182, two years without people | 0 | 428 + 92 births − 70 kills − 117 losses = 333 | All seven wolves lost by day 396. Thirty deer losses attributed to low energy. |
| Same settings without wolves | 0 | 428 + 69 births − 140 losses = 357 | 32 low-energy losses. Removing predators did not end deer decline. |
| 2048 seed 31415, one year | 159 + 10 − 4 = 165 | 1,667 + 264 births − 88 kills − 188 losses = 1,655 | No missing rations or low-energy human deaths. All 18 wolves lost by day 218. |

Wolf losses occur when pack energy runs out. Neither large-map run recruited pups. Test the effect of following a shrinking herd, encounter distance, pack size and time between kills before recalibrating rates. No animals or food were added to meet a target.

On 256 seed 31415 the first unmet ration occurred on day 3,714. By day 3,750 three bands had no stored food and all 50 of their remaining residents had low energy. They still had 7.07, 3.53 and 5.76 hectares of standing crops. The fourth had 110.5 days of food for ten people. By day 3,810 all four again had food. Investigate reserves across the pre-harvest gap, fallow scheduling, spoilage, labor and travel time for relief. The death counter records energy at death, not a unique medical cause.

### Performance and long continuation regression

The final terrain kernel computes the full physical surface and the tapered visible ice surface in one pass per ordinary tick. The initial settling loop and glacier substeps retain the height-only kernel. A duplicated write during settling was removed. Comparison with the pre-change baselines used identical river deltas without a camera. Measured simulation times exclude initial generation and final checkpoint verification.

| Size and days | Before → after in days/s | CPU frame ms | Reported allocation MiB | Matching history |
|---|---|---|---|---|
| 1024, 180 | 9.14 → 11.34 | 4.103 → 3.639 | 496 → 497 | EC7D53AE22DA254A |
| 2048, 90 | 3.23 → 3.46 | 9.137 → 7.897 | 652 → 654 | 397FEBF4B791020D |

The same original columns matched each day, including day 0. The gains in these samples were 24% and 7%. Allocation is a point sample before saving, not a peak or a GPU memory estimate. The full-year 2048 and two-year 1024 experiments above preceded kernel fusion. Repeat timings across machines and measure p95 frame time and peak memory during large saves before claiming a hardware budget. 4096 remains unvalidated.

The v1 loader reopened a synthetic day-90 save with 46 people in the isolated MCP editor. A v2 day-90 reload at 400x and a rendered uninterrupted 180x run matched all 1,096 daily rows through year three. Earlier precision losses cannot be undone on v1. V2 checkpoints are larger and should be opened with a compatible reader.

A longer comparison found a second problem. On the same build at 256 seed 31415 with closed borders, the day-1801 branch matched all twenty years. The day-3650 branch first diverged in its fingerprint on day 5224 and in reported gathering on day 5563. The year-20 endpoints were 43 versus 48 people. The old graph captured set membership but compacted removed slots. A Unity test removing cell 2 from {1, 2, 3}, rebuilding and adding 4 yielded iteration orders 1, 4, 3 and 1, 3, 4. The road budget and decay draws depended on that order. Allocate work to the most worn cells first, resolve ties by cell index and apply decay draws in cell order. This deliberately changes road selection for new simulations and continued saves. Do not reuse long historical fingerprints across that change.

### Road ordering results and handoff

The revised road order passed the same twenty-year pair with and without the day-3650 production disk reload. All 7,301 observations matched, including the three shortage years. The final history was `9EF30F314D01127E`. The day-3650 save was 6,023,398 bytes. For the regression use `-terrariumSize 256 -terrariumSeed 31415 -terrariumDays 7300 -terrariumSpeed 400 -terrariumRender 0 -terrariumClosed 1 -terrariumProvisioning 1 -terrariumExpect 9EF30F314D01127E` and add `-terrariumResumeDay 3650` only on the second run. The change in work assignment first altered the older uninterrupted fingerprint on day 2503.

The final inhabited trajectory was 45 + 59 births − 68 deaths = 36 people. There were 34 deaths at low energy. Missing rations were 1,575.0, 706.9 and 636.7 person-days in years 11, 17 and 18 respectively, totaling 2,918.6 against 305,784.7 demanded. Deer fell as low as five and ended at 27 + 45 births − 22 hunts − 37 background losses = 13. No deer arrivals, low-energy losses or acute crowding losses were recorded. The separate no-human control reached 19. These trajectories show recovery from a low point and repeated pre-harvest stress. They do not establish long-term equilibrium.

The clock suite, weather isolation, replacement safety, multi-block buffer check, old 1,095-day CPU graph and rejection of corrupted wolf and deer accounts passed. The larger world runs and alternate seed measurements above describe the builds at those milestones, before the final road ordering change. No live scenes or player saves were used.

A second final-build pair at 512 seed 27182, 400x, 1,095 days with a day-730 disk reload matched all 1,096 observations (FA650DA89615AFBC). Both ended with 96 people, no deaths at low energy and 47 deer. Of 81 non-hunting losses, 38 were attributed to hunger and three to acute crowding.

The following investigation covered pack viability, pre-harvest shortages and larger-world checkpoints. Repeat across more seeds and independent launches. The current paired tests exercise the real compressed load path in an existing process on one graphics backend. They do not certify cold-start replay, migrations between future builds or cross-device determinism.

## Predator and harvest investigation

Start from 7a72ee2. Keep immigration disabled in viability tests. At 1024 seed 27182 the original pack killed 70 deer yet all seven wolves died by day 396. At 2048 seed 31415 there were 88 kills and 18 wolf deaths by day 218. A wolf could retain a depleted target until 1.7 km away, pursue yesterday's position, and discard nearly a whole carcass at the energy ceiling. An energy reset after each death then added food value without a kill. Instrument real encounters, kills, time without food and recruitment. Require living prey to supply every meal.

The farm planner counted all fallow land at full area, even after declining fertility. At the initial 0.32 ha per person, a half-fertile planted hectare budget can yield only 200 rations per resident per year before drought, storage loss or fallow. Earlier tests showed empty stores in front of standing crops. Test changes to field planning, labor and reserves without raising yields, adding food, shrinking the starting population or preventing genuine deaths.

### Diagnostic experiments

The first pack correction revisits available prey daily, follows actual movement, retains a finite remainder from each kill and removes the energy reset on death. Initial 1024 no-human seed 27182 closed run at 400x, 1,825 days, ended with four of seven wolves and 213 of 428 deer. There were 229 deer kills in 819 attack opportunities. That is a continuing decline. A successful first winter is insufficient.

The first yield-aware acreage trial on 256 seed 31415 converted annual ration demand to field projects and protected stores. Over twenty years it recorded 956 missing ration-days and 13 deaths at low energy. The first failures shifted to the foragers. By day 2,190 two foraging groups held only 88 and 175 rations while the villages held 12,791 and 8,457. Test a separate wild-gathering threshold, keep hands available when stores are low and ask for help before the last ten days. Protect the donor at delivery and keep the existing travel, refusal and relationship rules.

For a controlled stress test use `-terrariumWildYears 30` on a run of at least 365 days. Retain 25 habitat samples at 15-day intervals from year one. A separate local population starts from the same seed, repeats that seasonal sequence with the normal grazing, predation, regrowth and movement rules, and carries depleted forage and surviving herds through every year. It has no human take, immigration, new weather, terrain evolution or settlement expansion. Its annual results go to Library/TerrariumWild.csv. Treat these as a sensitivity test alongside full GPU runs. They cannot replace them.

### Limits exposed by longer trials

Using more of a kill alone left 1024 seed 27182 without wolves in year 9 of a repeated-habitat test. Limiting detection to 2.5 km, requiring a pair and limiting recruits to available territories still led to extinction by years 7 and 6 on seeds 27182 and 31415. Initial packs could take 57 deer a year with almost no adult turnover. Applying the grazer background hazard to packs and accounting for territorial pressure delayed collapse to years 16 and 26. Packs then lost all members while prey still existed. Test adjacent grazing, density-dependent calf recruitment and additional hunting effort under hunger. These model assumptions still need independent calibration.

Earlier relief requests, rechecking donor need at delivery and leaving wild resources for foragers once villages have six months of food produced no missing rations on 256 seeds 31415 and 16180 over twenty years. Both were closed. But the first seed lost 170,656 ration-days to spoilage while producing 638,187 from grain. Test carrying stored grain into spring planting decisions, resting more fields and counting surplus grain before clearing new ground. Keep initial farms, grain yield, founder counts, crop labor, travel, frost, spoilage and donor debits in place.

### Closed-world results

The [mechanics and units](docs/ENGINE.md#stored-food-and-field-decisions) cover finite kill energy, grazing, recruitment, food storage and sowing. The change to grazing makes a hungry animal prefer a patch that can cover today's needs. In the previous version, both species disappeared by year 24 in the 1024 seed 27182 uninhabited habitat replay. With the revised search, hungry deer losses over the first 50 years dropped from 232 to 130. Deer and wolves survived all 50 years. A separate empty-range control consumed its three cached rations once and lost all three wolves to starvation within 60 more days with zero kills, births or arrivals.

**Food.** Neither 256² map started with wolves. Each inhabited river delta ran for 7,300 days without immigration. No missing rations or low-energy deaths appeared on either map. Ordinary deaths continued. The historical comparison on 16180 covers only the first ten years.

| Seed | Previous years | Previous unmet rations | Previous low-energy deaths | People at founding → year 20 | Births / deaths | Deer minimum → final | Spoiled rations | Final history |
| --- | ---: | ---: | ---: | --- | --- | --- | ---: | --- |
| 31415 | 20 | 2,918.6 | 34 | 45 → 91 | 87 / 41 | 15 → 19 | 57,576.4 | `2EF0278DC36B40E9` |
| 16180 | 10 | 1,069.4 | 14 | 52 → 97 | 83 / 38 | 14 → 18 | 60,077.3 | `CC5A40DDCA03E9BF` |

Accounting for carryover cut spoilage by 66% and 57% respectively against the intermediate twenty-year reserve trials. Absolute spoilage on 31415 still exceeds the earlier, smaller and underfed population's 30,409. These outcomes remain sensitive to fertile land, mouths to feed and access to neighbors. The food counter reports tenths of a ration. The low-energy counter describes condition at death and cannot establish a unique medical cause.

**Wildlife sensitivity before adjusting small-pack hunting.** Each row repeats first-year habitat with no people in the replay. The source column indicates whether the original GPU world had people. The two 27182 rows share a seed. All four rows passed daily closed-population checks. Values separated by an arrow compare mean year-end counts in years 31–40 and 41–50.

| Size | Seed | Source | Deer means | Wolf means | Daily minimum deer / wolves | Final deer / wolves | Wolf starvation deaths |
| --- | --- | --- | --- | --- | --- | --- | ---: |
| 1024 | 27182 | inhabited | 185.3 → 178.6 | 2.9 → 2.7 | 164 / 2 | 170 / 3 | 0 |
| 1024 | 27182 | uninhabited | 163.5 → 134.9 | 2.9 → 2.7 | 124 / 2 | 141 / 3 | 0 |
| 1024 | 31415 | inhabited | 211.3 → 213.1 | 2.7 → 2.7 | 194 / 2 | 221 / 3 | 0 |
| 2048 | 31415 | inhabited | 834.0 → 851.8 | 10.6 → 11.2 | 789 / 9 | 790 / 12 | 1 |

A stable-looking average can hide a low endpoint. The 2048 replay ended one deer above its daily minimum. Two wolves are also the smallest reproducing pack. The uninhabited 27182 replay had the largest late relative decline in deer, about 17.5%. A 100-year extension matched all 50 annual rows, then lost both species during year 72. Between years 60 and 70, wolves took another 251 deer while the deer population fell from 105 to 23. The annual kill rate barely responded as prey declined. This invalidated a conclusion of equilibrium based on half a century alone.

**Inhabited controls before adjusting small-pack hunting.** The 1024² worlds with people and changing weather completed ten years with no food shortages, low-energy deaths or arrivals. Seed 27182 ended at 210 people, 206 deer and three wolves. Seed 31415 ended at 181 people, 238 deer and three wolves. On 27182 the day-1,095 production disk reload in a separate eight-year run matched the uninterrupted run through all 2,921 observations, including five years after loading. The saved physical state matched on restore. Reload took 9.17 s. On 31415 the first five years matched all 1,826 observations of an independent shorter run. At 2048² seed 31415, 172 people, 1,346 deer and 13 wolves remained on day 730. The 256² food and renderer tests above are from this build. Those worlds have no packs and closed borders, so they do not execute the subsequent hunting change.

### Small-pack investigation

With the same 0.85 hunting threshold for every pack, a pair starting to hunt at 17 reserve days could store only about 24 of the 45 wolf-days in a deer after an immediate kill in warm weather. A three-wolf pack could store about 36. That wasted meat and maintained unnecessary pressure on the last herds. Let demand and usable storage set the next hunt. A pack of three starts searching at 14 days of reserves, a pair at ten, and packs of four or more retain the original 17. The lead time is a decision threshold. An unsuccessful search can still exhaust the pack. Keep the same prey energy, daily cost, cache limit, detection range, mortality, recruitment, forage and borders.

The uninhabited source for seed 27182 at 1024² generated the same 366 daily observations through the first year. The revised habitat replay reached 100 years. From the end of year 60 to the end of year 70 the previous run lost 82 deer net. The revised run gained 11 over that interval and recorded 234 kills instead of 251. The changed rule lets a small pack defer hunting while it can live on reserves. At year 100 the revised deer ledger was 428 + 4,964 births − 2,380 wolf kills − 2,800 other losses = 212. The wolf ledger was 7 + 32 births − 36 losses = 3. Two wolf losses came from starvation. The minimum counts were 178 deer and two wolves.

### Reproduce the ecology checks

Use Unity 6000.7.0f1 and a disposable host with the current asset tree. Run each case in a fresh editor process. The earlier fingerprints in this record belong to earlier model versions. This example captures the ten-year checkpoint case and a separate century of repeated habitat.

```text
Unity -batchmode -projectPath "<test host>" -executeMethod Terrarium.EditorTools.SimulationSmoke.Run -terrariumSize 1024 -terrariumDays 3650 -terrariumSeed 27182 -terrariumPeople 1 -terrariumSpeed 400 -terrariumClosed 1 -terrariumProvisioning 1 -terrariumRender 0 -terrariumResumeDay 1095 -terrariumWildYears 100 -logFile "<smoke log>"
```

Copy `Library/TerrariumDays.csv` and, when requested, `Library/TerrariumWild.csv` before the next run. Use a separate empty save folder for checkpoint tests. Omit `-terrariumResumeDay` for uninterrupted play. Omit `-terrariumWildYears` for daily traces alone. The optional experiment retains 25 land samples and writes annual rows after the coupled run. The last five days of a year use the day-360 sample.

Run the five [validator tests](tools/test_ecology_phase0.py) without Unity to check missing days, immigration, cause accounting, food expectations and whether an extinction can be detected in a balanced ledger. The [ecology checker](tools/ecology_phase0.py) uses the standard library. It checks annual or daily counts, reports late changes and can enforce specific expectations for known scenarios. Habitat files summarize daily minima. For daily traces supply a run made with closed borders. The checker can detect arrivals but cannot infer whether a migration opportunity was enabled. Enforcing coexistence on a map founded without wolves will fail.

```text
python -B tools/test_ecology_phase0.py
python tools/ecology_phase0.py settlement31415.csv settlement16180.csv --years 20 --require-food
python tools/ecology_phase0.py checkpoint.csv --years 10 --require-food --require-coexistence
python tools/ecology_phase0.py habitat.csv --years 100 --habitat --require-coexistence
python tools/compare_phase0.py uninterrupted.csv resumed.csv --days 3650
```

For the 256² cases set 7,300 days and the indicated seed. Omit the replay and reload switches on those food runs. For the other inhabited habitat samples omit the reload and use 3,650 days at 1024² and 730 days at 2048², both seed 31415. For the uninhabited source set `-terrariumPeople 0` at 1024² seed 27182 for 365 days with no reload. To compare two different durations, retain the header, founding and exactly the same number of days in both input copies. A match concerns sampled state and the recorded history on this backend. It cannot establish bitwise equality of every object or transfer to another device.

The food and coexistence checks rejected the earlier 31415 shortage run and 27182 wolf extinction. A deliberate wolf-starvation count greater than total deaths was rejected on the edited day. Clock, graph, calendar, save replacement and legacy day-1,095 graph checks passed. A separate 256² seed 31415 rendered run at 180x with a day-730 production reload matched the 400x uninterrupted run through all 1,096 observations, ending at `019FF963A9D6A9E7`. The pre-meal storage formula agreed with daily depletion to within 0.00014 ration for unit demand over 1, 30, 180, 365 and 630 days.

### Final ecology results and handoff

**Historical handoff.** The revised rules resolved the observed early pack loss and pre-harvest food deficits in these closed scenarios. All four century replays maintained both species. In the inhabited worlds deer continued to fall. An equilibrium under changing habitat and human pressure is still unconfirmed.

All three final inhabited runs used the river delta at 400x with no camera, closed borders, ordinary human activity, evolving physical conditions and 100 years of separate habitat replay. All passed the daily accounting checks with zero unmet rations, low-energy human deaths, wolf starvation deaths or arrivals. The daily deer minimum was the ending count in every row.

| Size | Seed | Coupled years | People start → end | Deer start → end | Wolves start → minimum → end | Kills | Final history |
| --- | --- | ---: | --- | --- | --- | ---: | --- |
| 1024 | 27182 | 10 | 157 → 204 | 428 → 204 | 7 → 2 → 3 | 279 | `C40862732C7367EC` |
| 1024 | 31415 | 10 | 172 → 181 | 416 → 226 | 7 → 2 → 3 | 279 | `D10CED6D772BEF45` |
| 2048 | 31415 | 2 | 159 → 172 | 1,667 → 1,353 | 18 → 13 → 13 | 255 | `AD796FAE515727F5` |

At 1024² each pack recruited two pups and lost six wolves. The year-end deer counts for 27182 were 357, 279, 261, 251, 246, 239, 228, 212, 210 and 204. The counts for 31415 were 400, 330, 272, 264, 262, 255, 252, 245, 239 and 226. Humans took four and zero deer respectively. Non-predation losses excluding hunting were 398 and 334, including 65 and zero hunger deaths. Separate winter access to forage from background attrition and calf recruitment when diagnosing further decline.

Seed 27182 passed the day-1,095 production load including the physical digest and continued for seven more years. Its 78,013,836-byte save took 9.14 s to round-trip. A full uninterrupted comparison for this final ten-year case remains outstanding. The 256² rendered checkpoint comparison passed again on the final build. During overlapping editor tests, the inhabited runs above measured 8.28, 8.42 and 2.32 days per second respectively. The samples exclude the subsequent replay. They cannot establish isolated frame performance.

**Separate 100-year experiments.** Year-end means compare years 81–90 with 91–100. All four runs used 25 repeating seasonal samples, no people in the replay, no arrivals and no population floors. Source worlds differ in size, seed or human presence. These four trajectories share two seeds.

| Size | Seed | Source | Deer means | Wolf means | Daily minimum deer / wolves | Final deer / wolves | Wolf starvation deaths |
| --- | --- | --- | --- | --- | --- | --- | ---: |
| 1024 | 27182 | inhabited | 177.1 → 177.2 | 2.8 → 2.7 | 149 / 2 | 151 / 3 | 0 |
| 1024 | 27182 | uninhabited | 211.9 → 204.1 | 2.7 → 2.8 | 178 / 2 | 212 / 3 | 2 |
| 1024 | 31415 | inhabited | 206.6 → 225.3 | 2.8 → 2.6 | 177 / 2 | 213 / 3 | 1 |
| 2048 | 31415 | inhabited | 886.0 → 874.4 | 10.4 → 10.8 | 799 / 7 | 855 / 11 | 11 |

The smallest packs repeatedly reached the pair required for recruitment. The inhabited 27182 source ended its replay just two deer above its minimum despite nearly equal late means. Track these low points as well as the averages.

**Next experiment.** Compare the ten-year 27182 checkpoint history against a fresh uninterrupted run with the same settings. Extend the fully coupled 1024² pair beyond the initial decline and the 2048² run beyond year two. For longer runs the smoke harness currently has a 600-second wall-clock timeout. Use an explicit longer test timeout or audited checkpoints while retaining the daily checks. Include additional seeds, contrasting terrain and a matched no-human control. Track recruitment, predation, winter losses and annual stores before making another calibration change. Keep the live installation separate until review.

## Coupled deer investigation

Baseline c345423. All three inhabited traces had no recorded deer births in year two. On 1024² seed 31415, there were no human kills or hunger losses across ten years. During years 6–10 there were 236 births, 155 other losses and 117 kills by wolves. Inspect the density response before changing food, predators or founding counts. The former formula suppresses all births at estimated range capacity and then applies ordinary mortality as well. Test whether normal turnover at capacity explains the missing cohorts. Do not add arrivals, restore dead animals, guarantee survival or grant forage.

Extend the fully coupled 27182 baseline uninterrupted and compare the first ten years to the recorded day-1,095 reload. For long tests use the new bounded `-terrariumTimeoutSeconds` option with a 7,200-second allowance. The default remains 600. Keep daily stock and demographic checks, ordinary fixed physics ticks, weather, regrowth and human activity enabled. Compare late multi-year windows after year ten, within-window trajectories and each cause of loss. A stable average alone can hide continued decline.

### Before evaluating late results

Keep the 0.32 low-density potential, existing age/accident hazard, food limits, founders, prey choice and closed borders. In a well-fed herd at range capacity, use an annual calf fraction of (1 − 0.0003)^−365 − 1, about 0.11574. This balances expected ordinary losses only in the simple case of one annual pulse with no other pressures. Subtract the cubic crowding penalty from the surplus above this fraction and clamp at zero. Competition can still stop recruitment. Round the spring total across herds using a fractional remainder within that day. Count full calves only. No food, animals or fractional credits carry over from the calculation.

**Screen for long runs.** Choose the following provisional engineering checks before evaluating late outcomes, independently of any population target. Use a daily closed trace of at least 16 years. Ignore the first decade for trend estimates and compare equal windows at the end, each up to ten whole years. Check that year-end deer means differ by at most 10% of the earlier mean and the fitted linear change across those windows stays within 15% of the overall mean. Flag a continuous year-end deer decline even when small. Apply the same mean and trend checks to wolves with a one-animal tolerance for integer jumps in small packs. Check daily survival throughout and report the actual series and net causes. Treat food coverage separately. These thresholds are diagnostics for this project. They have no role in the runtime, do not prove stationarity and do not establish field-calibrated rates. The shorter 2048² test is especially sensitive to a single harsh year.

### First comparison

The fresh uninterrupted 27182 baseline matched all 3,651 observations through year ten, ending at `C40862732C7367EC` as in the earlier disk-reloaded run. Day 402 in the revised run produced 14 calves on 1024² seed 27182, 32 on 1024² seed 31415 and 52 on 2048² seed 31415. Corresponding pre-calving crowding ratios were about 1.116, 1.053 and 1.122. The old rate at those ratios would have been zero. Earlier births also changed the populations entering spring. The paired worlds started with the same founders and had already diverged by day 402.

The first decade includes a substantial drop in the range estimate. At 1024² on seed 31415 it moved from about 557 at first calving to 374 in year two and the existing lower bound of 340 in year three. This component of the initial decline may be appropriate given changing forage. Preserve it and check whether later cohorts can recover.

### Twenty-year control

The unchanged ecology on 1024² seed 27182 stabilized after year ten under the stated screen. It ended year ten with 204 deer and year twenty with 206. Year-end counts from year eleven were 206, 217, 220, 212, 214, 214, 210, 207, 207 and 206. Across that decade 491 births balanced 227 wolf kills, eight human kills and 254 other losses within two animals. There were no further deaths attributed to hunger. This contradicts a prediction of inevitable collapse on this seed. The correction addresses lost calf cohorts and the model of ordinary turnover. This control itself maintained a deer population.

The same control had 319.2 missed rations and two deaths at low energy. The first missed ration was on day 5,451. On day 5,460 a band of 38 had 14.85 hectares of growing or ripe crops and zero days of food stored. Its tribe also had a band with 180 days of food. That is a seasonal distribution problem to monitor, even in a world with stable wildlife. Final counts were 249 people, 206 deer and three wolves. History `08B7747C11545C00` across 7,301 observations. The prior ten-year food result did not cover that first shortage.

### First long trials and a predator failure

At 1024² the revised deer counts rose after the initial adjustment. The pack counts exposed a separate threshold problem. On seed 31415 there were 20 unsuccessful attack days from 5,513 through 5,532. The pack lost a wolf to starvation on day 5,523 and another on day 5,529, leaving a lone wolf unable to breed. The last wolf died on day 8,786. Deer ended at 318. The same run had 3,164.4 unmet rations and 25 low-energy human deaths by year twenty. Seed 27182 also saw 20 failed attack days in a row, from 6,055 through 6,074. On day 6,070 it fell to one wolf with 313 deer in the world.

Body reserves are per wolf, while exposure was summed across the pack and compared to a single threshold of twelve wolf-days. A pack of three lost a member after only four days at zero reserve. Test the first loss at twelve elapsed days of exhaustion for the pack. Remove the lost member's exposure from the surviving total. Retain the subsequent cost of twelve more wolf-days until the next death if the pack still has no food. A meal restoring positive reserves clears exposure. The no-prey test checks the timeline and extinction. This changes neither detection nor attack probability. It is a model assumption about exhaustion and the distribution of condition within a pack.

The late screen now also rejects a wolf minimum below two. Under closed borders the last wolf has no way to breed. This necessary condition alone cannot establish that a breeding pair shares a territory when more than one pack exists.

### First post-exposure check

The new 1024² histories on seeds 27182 and 31415 matched the first exposure version through days 5,253 and 5,522 respectively, immediately before each first starvation death. The 27182 comparison also spans a day-1,095 disk reload in the first version. The 31415 run then lost one wolf on day 5,531, leaving a pair. It finished 25 years with 283 deer and two wolves. Years 12–18 averaged 279.71 deer, years 19–25 averaged 282.71. The fitted change was +6.37 animals. In year 19 and early year 20 the settlement bands missed 2,832.2 rations. Twenty-eight deaths were recorded at low energy. On day 6,900 a band of 29 and a band of 31 had zero days of food with 13.92 and 21.09 hectares of growing or ripe crops respectively.

An independent 20-year 1024² seed 27182 no-human control used the revised deer rules before the starvation change. It ended at 294 deer and three wolves with no wolf starvation deaths. Late deer means were 274.6 and 289.0 in years 11–15 and 16–20. Year-20 history `CFC2660AA574746E`. This world still had ordinary evolving physics, climate and predation. Human presence changes land use and random histories, so a paired difference cannot be attributed solely to direct hunting.

### Larger-world check before the final replay

The 2048² seed 31415 world with revised calving and the earlier exposure rule completed 5,840 coupled days. Eleven wolves remained with no wolf starvation deaths. There were 1,110 deer, 254 people, 1,062 missing rations and 13 low-energy human deaths. Total wolf counts by year end from year 11 were 12, 12, 12, 11, 10 and 11. The shift from 12 to 10.67 exceeded the prescribed 10% tolerance. The fitted change of −1.71 also narrowly exceeded 15% of the mean. The deer series of 1,142, 1,138, 1,110, 1,113, 1,112 and 1,110 passed. Keep the joint failure at 16 years. Repeat with the final rules for 22 years and compare the shared prefix directly before interpreting longer windows. History at 16 years `1724F7732127AD4F`.

### Reproducing the coupled trials

Use a disposable Unity 6000.7.0f1 host and a fresh process per run. Use the default river delta, no immigration and no seasonal replay. The following command runs 25 years for seed 27182.

```text
Unity -batchmode -projectPath "<test host>" -executeMethod Terrarium.EditorTools.SimulationSmoke.Run -terrariumSize 1024 -terrariumSeed 27182 -terrariumDays 9125 -terrariumSpeed 400 -terrariumPeople 1 -terrariumClosed 1 -terrariumProvisioning 1 -terrariumRender 0 -terrariumTimeoutSeconds 7200 -logFile "<test log>"
```

Copy `Library/TerrariumDays.csv` after each successful process. Keep the daily file and final history together. Swap the grid and seed as indicated in the results. Use 5,840 days for 16 years, 7,300 for 20 years or 8,030 for 22 years. The timeout is wall time, independent of simulated time. The batch editor writes the estimated range, crowding and energy-unadjusted rate at calving. The year audit uses cumulative counts, including all years since founding. The `-terrariumPeople 0` control turns off people only.

```text
python -B tools/test_ecology_phase0.py
python -B tools/ecology_phase0.py coupling25A.csv coupling25B.csv --years 25 --require-stability
python -B tools/ecology_phase0.py coupling20C.csv --years 20 --require-stability
python -B tools/ecology_phase0.py coupling16A.csv --years 16 --require-stability
python -B tools/ecology_phase0.py coupling22B.csv --years 22 --require-stability
python -B tools/ecology_phase0.py local20.csv local20C.csv --years 20 --require-food
```

The [validator](tools/ecology_phase0.py) checks each daily balance. For `--require-stability` let W = min(10, floor((years − 10)/2)). Compare the last 2W year ends, split into adjacent windows. The fitted change is the least-squares slope times 2W − 1. At 25 years this means years 12–18 and 19–25. The separate first/last decade summaries in the tool include the founding adjustment. Do not confuse them with the acceptance windows. Apply `--require-food` independently to detect any unmet demand or low-energy human deaths. An inhabited run can pass one check and fail another. Do not use `--habitat` with the coupled screen.

The smoke checks now test twenty well-fed deer in groups of one, four and twenty with survivor counts held in the calculation. Each must yield the same rounded expectation for its surviving population. The zero-reserve pack test starts with one cached ration per wolf. After consuming it, three exhausted wolves must survive eleven days, lose one member on day twelve and ultimately disappear in the absence of prey. Fresh Unity compilation, the editor clock suite, both ecological controls and the seven Python tests are separate checks.

### Inhabited 1024² results

The post-exposure runs cover three seeds with active humans, weather, terrain, plants, grazing and predators. Every run retained at least two wolves. The late screen passed on all three. Seed 16180 was added after the corrections as an independent check.

| Seed | Years | People at end | Deer minimum / end | Late deer means | Fitted change | Wolves at end | Missed rations | Low-energy deaths | History |
| --- | ---: | ---: | --- | --- | ---: | ---: | ---: | ---: | --- |
| 27182 | 25 | 292 | 249 / 294 | 280.86 → 297.00 | +28.26 | 3 | 0 | 0 | `010B3BA6CB6D35A0` |
| 31415 | 25 | 162 | 264 / 283 | 279.71 → 282.71 | +6.37 | 2 | 2,832.2 | 28 | `02C8C15E52A67E37` |
| 16180 | 20 | 221 | 274 / 282 | 291.80 → 286.60 | −6.76 | 3 | 79.5 | 0 | `A766D523E7A58C06` |

During the measured late windows, net deer changes were +25, −8 and −11 respectively. Birth totals of 796, 810 and 566 faced wolf kills of 332, 325 and 242, human takes of 7, 12 and 0, hunger losses of 10, 0 and 0 and other losses of 422, 481 and 335. These are flows in an evolving population. The approximate balance does not require constant annual counts.

Both 256² regression cases ran for twenty years without wolves. On 31415 and 16180 respectively, deer ended at 20 and 21, residents at 91 and 97. No missed rations or low-energy deaths were recorded. Histories were `42F58461B54E064C` and `A6517672299B7AB6`. Their lack of founding wolves precludes a predator stability check.

### Coupled food and hunting pressure

Seed 27182 at 2048² completed 16 years on the revised exposure rule. The year ends after the first decade were 1,103, 1,097, 1,100, 1,084, 1,036 and 1,055 deer. Both wildlife checks passed, with deer means of 1,100.0 and 1,058.33 and wolf means of 10.67 and 11.0. The fitted change was −62.71 deer. The six years saw 1,410 calves, 585 wolf kills, 122 human kills, 20 hunger losses and 770 other losses. The net change of −87 and the short window still warrant a longer follow-up. The population reached a daily low of 1,009. The run ended with 200 people and ten wolves. History `0DB39BCCACE36A5F`.

| Year | Grain rations harvested | Human deer kills | Wolf deer kills | Net deer change | Missed rations | Low-energy deaths |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 13 | 46,528.4 | 9 | 100 | +3 | 0 | 0 |
| 14 | 33,988.1 | 22 | 103 | −16 | 116.6 | 0 |
| 15 | 2,033.8 | 63 | 99 | −48 | 3,395.9 | 44 |
| 16 | 39,425.5 | 15 | 94 | +19 | 786.3 | 17 |

The human hunting decision looks for game when a band's stocks fall below thirty days of demand. The year-15 ledger balances as 237 births − 123 other losses − 99 wolf kills − 63 human kills = −48. It shows one way a crop shock can affect deer without a rise in predation by wolves. The cumulative shortfall including earlier years was 4,317.8. On 1024² seed 31415 annual grain was zero in year 19 and 66,034.9 in year 20. Trace crop maturity, dry-year growth, snow, frost, harvest labor and actual delivery dates before attributing missed harvests to any one cause. No changes to food availability or human decisions were used to pass these trials.

### Coupled validation and handoff

**Five of five final inhabited worlds passed the late deer and wolf checks at their tested endpoints.** The total is 108 fully coupled world-years on three seeds across two grid sizes. All five included ordinary weather, water, terrain, vegetation, settlement dynamics and predation every year, with no immigration. No repeated seasonal experiment contributes to these totals. The result supports coexistence over the measured windows. It does not prove permanent equilibrium. The initial range adjustment remains observable.

| Size | Seed | Years | Deer at end | Late deer means | Late wolf means | Wolves at end | Unmet rations | Low-energy deaths |
| --- | --- | ---: | ---: | --- | --- | ---: | ---: | ---: |
| 1024² | 27182 | 25 | 294 | 280.86 → 297.00 | 2.71 → 2.86 | 3 | 0 | 0 |
| 1024² | 31415 | 25 | 283 | 279.71 → 282.71 | 2.71 → 2.57 | 2 | 2,832.2 | 28 |
| 1024² | 16180 | 20 | 282 | 291.80 → 286.60 | 2.60 → 3.00 | 3 | 79.5 | 0 |
| 2048² | 27182 | 16 | 1,055 | 1,100.00 → 1,058.33 | 10.67 → 11.00 | 10 | 4,317.8 | 61 |
| 2048² | 31415 | 22 | 1,122 | 1,120.83 → 1,112.33 | 11.33 → 10.83 | 11 | 1,923.5 | 21 |

The 22-year seed 31415 run matched all 5,841 observations from the earlier 2048² run through day 5,840. The 16-year wolf trend check still fails at that endpoint. At 22 years, comparing years 11–16 with 17–22, the fitted changes were −15.42 deer and −1.04 wolves. The 12-year deer ledger balances as 2,794 births − 1,217 wolf kills − 1,605 other losses = −28. There were no human deer kills during that interval. Daily minimum counts across the whole run were 1,077 deer and ten wolves. Final human population 278, history `03694FAC3DC4D118`. The difference in verdict between endpoints shows why the test window matters.

Measured rates were 7.83–8.81 days per second for the final 1024² tests and 2.71–4.67 for 2048². Test processes overlapped for part of these runs, so these values are useful for scheduling and unsuitable for attributing speed changes to the code. The isolated editor compiled cleanly and passed the clock checks. The final five runs passed demographic, food stock, daily clock, graph round-trip, empty habitat, calving and physical restore checks. The seven Python regression tests passed. No live player world was loaded, changed or deployed.

**Historical handoff.** Four final worlds missed rations and three had human deaths at low energy. Do not infer human food security from stable wildlife. Next trace the crop failures and food transfers around the two severe episodes in the [food and hunting record](#coupled-food-and-hunting-pressure). Compare the harvest calendar to local field growth, temperature, snow and labor. Keep the failed 16-year wolf check as a short-window sensitivity case. Extend seed 27182 past the year-15 crop shock at 2048² and test different landscape types before generalizing beyond the river delta. Keep the initial decline, finite stocks, genuine starvation, human hunting and closed-border controls visible in future comparisons.
