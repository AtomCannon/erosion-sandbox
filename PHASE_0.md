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
