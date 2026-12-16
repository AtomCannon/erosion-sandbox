# Phase 00 | Simulation baseline and integrity

**In progress.** Start with the [latest results](#continuation-and-scaling-investigation) and [replay instructions](#current-validation-and-handoff). The dated entries below preserve earlier experiments. Read [Vision](docs/VISION.md), [Roadmap](docs/ROADMAP.md) and the [Earth system map](docs/ENGINE.md). The release goal is 0.2, spanning phases 00 and 01.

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

**Initial findings.** The clock, pause, restore and accounting checks passed. Histories still diverge with identical settings. Phase 00 stays open for reproducibility and profiling. The active editor was connected through Unity MCP and in paused Play Mode during inspection. Its Assets, scene and saves were left alone. No live deployment or merge.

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

Keep Phase 00 open. Next compare several larger habitats with and without people and predators. Separate calf recruitment, crowding, low energy and other natural mortality. Record what happens to individual households before shortage, especially when farming begins. Test an occupied save branch across a season boundary using a disposable fixture. Measure readback latency, GPU costs, allocation peaks and visual motion at low speeds. Continue to protect user worlds and keep experimental changes isolated from the live host.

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

### Latest acceptance results and handoff

The revised road order passed the same twenty-year pair with and without the day-3650 production disk reload. All 7,301 observations matched, including the three shortage years. The final history was `9EF30F314D01127E`. The day-3650 save was 6,023,398 bytes. For the regression use `-terrariumSize 256 -terrariumSeed 31415 -terrariumDays 7300 -terrariumSpeed 400 -terrariumRender 0 -terrariumClosed 1 -terrariumProvisioning 1 -terrariumExpect 9EF30F314D01127E` and add `-terrariumResumeDay 3650` only on the second run. The change in work assignment first altered the older uninterrupted fingerprint on day 2503.

The final inhabited trajectory was 45 + 59 births − 68 deaths = 36 people. There were 34 deaths at low energy. Missing rations were 1,575.0, 706.9 and 636.7 person-days in years 11, 17 and 18 respectively, totaling 2,918.6 against 305,784.7 demanded. Deer fell as low as five and ended at 27 + 45 births − 22 hunts − 37 background losses = 13. No deer arrivals, low-energy losses or acute crowding losses were recorded. The separate no-human control reached 19. These trajectories show recovery from a low point and repeated pre-harvest stress. They do not establish long-term equilibrium.

The clock suite, weather isolation, replacement safety, multi-block buffer check, old 1,095-day CPU graph and rejection of corrupted wolf and deer accounts passed. The larger world runs and alternate seed measurements above describe the builds at those milestones, before the final road ordering change. No live scenes or player saves were used.

A second final-build pair at 512 seed 27182, 400x, 1,095 days with a day-730 disk reload matched all 1,096 observations (FA650DA89615AFBC). Both ended with 96 people, no deaths at low energy and 47 deer. Of 81 non-hunting losses, 38 were attributed to hunger and three to acute crowding.

Keep Phase 00 open for pack viability, pre-harvest shortage and larger-world checkpoint and frame-time measurements. Repeat across more seeds and independent launches. The current paired tests exercise the real compressed load path in an existing process on one graphics backend. They do not certify cold-start replay, migrations between future builds or cross-device determinism.
