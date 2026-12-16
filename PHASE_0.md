# Phase 00 | Simulation baseline and integrity

**In progress.** Read [Vision](docs/VISION.md), [Roadmap](docs/ROADMAP.md) and the [Earth system map](docs/ENGINE.md). The release goal is 0.2, spanning phases 00 and 01.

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

**Status.** The clock, pause, restore and accounting checks passed. Histories still diverge with identical settings. Phase 00 stays open for reproducibility and profiling. The active editor was connected through Unity MCP and in paused Play Mode during inspection. Its Assets, scene and saves were left alone. No live deployment or merge.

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

### Resume here

1. **Locate the first divergent day.** At 512² seed 27182 an unconstrained 8× camera run and a 400× camera-free run started with 161 and 172 people. Holding the test clock through founding brought both to 161. The 256² repeats still diverge. Compare daily digests of random states, populations, stocks, ecological sample versions, plan delivery dates and physical step counts. Change one variable at a time. Test fixed physical scheduling and controlled map delivery independently. The production startup path remains unchanged.
2. **Trace scarcity.** Every controlled three-year run here ended with no deer and heavy starvation. These small worlds differ in habitat and area. Track forage, herd births, hunting, predation, yield, travel and consumption by season. Compare uninhabited and inhabited controls and larger maps before changing rates. No forced replenishment or target survivor counts.
3. **Profile and review.** Collect GPU timing, memory peaks, readback latency, UI frame percentiles and a longer 2048² run. Inspect the water edge and flux warning independently. Test full resource and boundary budgets beyond the stock checks.
4. **Continue integrity work.** Test resumed execution through a season transition, pending delegates, old full-file fixtures, interrupted writes and platform support for replacement. Preserve stable identities and date environmental inputs. Keep the draft open until evidence and visual review support deployment. The [long-run suite](docs/ROADMAP.md#benchmark-program) remains ahead.

## Investigation | Divergence and food pressure

Added daily population, random state, climate, stock flow and deer mortality diagnostics to the isolated runner. On 256² seed 31415 at 400×, the two baseline histories agreed at day zero (9AE78742A2648124). Their first day landed at 6.6596756 and 6.839197 simulated seconds, with different temperatures despite identical society and wildlife random states. Physical step size, climate grouping and the real-time sampling schedule all depended on rendering.

In the inhabited baseline, 27 founders plus one calf were lost to 23 human hunts and five wolf kills by day 150. With people disabled the same seed had 13 deer after a year, including five births and 19 wolf kills. The model placed eight wolves even on 2.36 km². During the first 30 days all bands combined gathered only 12.2 person-days of plants against 3,748.5 person-days of demand. The 12 m ecology grid gave workers one sixteenth the patch area assumed by the 48 m calibration. At day 1,095 there were 106 deaths classified as starvation and 10,737.6 person-days of unmet demand. The original classifier uses low energy at death as a proxy.
