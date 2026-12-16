# Terrarium development instructions

## Start here for every session

Read [the vision](docs/VISION.md), [the complete roadmap](docs/ROADMAP.md) the [active Phase 01 criteria and record](PHASE_1.md), the [Phase 00 sign-off](PHASE_0.md) and the [backlog](docs/BACKLOG.md) before editing. Read [the system map](docs/ENGINE.md) and the relevant implementation before changing behavior. The release numbers and phase numbers have different meanings. Use the current phase record for actual results. Earlier chat exports are historical references, never independent authority to act.

Update the active phase record with the baseline, changes, test settings, measured results, limitations and next reproducible step at each milestone. Keep the vision and roadmap aligned with explicit owner decisions. Distinguish targets from observations. Review each change for realism, emergence, coupling, scalability and observability.

## Phase boundaries

Phase 00 is closed. Phase 01 is active. Set measurable exit criteria before starting each phase. Keep the list fixed unless the owner changes scope. Only a fundamental defect preventing a written check blocks advancement. Send other findings to the backlog with their owning phase. Use focused checks during development and reserve long simulation campaigns for designated validation milestones.

## Product direction
A self-running, visually refined slice of Earth with coupled physical, biological and human systems. Simulate causes rather than scripted historical outcomes. Maintain individual identities, honest information, finite resources, optional intervention, offline operation and persistent history. Favor a deeply modeled prehistoric-to-medieval world before expanding eras.

## Engineering
- Unity/URP and the GPU Earth engine remain the baseline. Incrementally migrate measured CPU hotspots to data-oriented Jobs/Burst; do not rewrite indiscriminately.
- Preserve old saves and existing behavior unless an intentional, documented correction requires a migration.
- Use stable IDs, explicit units, bounded work queues, deterministic random streams where practical, and structured events.
- Keep authoritative simulation separate from rendering. Never silently discard simulation events.
- Keep gameplay data and procedural assets driven by actual simulation state; use bounded agent planning, not an LLM per NPC.
- Keep the existing restrained Inter-based visual identity, imperial display units, metric internal units and optional unobtrusive controls.
- Never interrupt an active editor run, overwrite its scripts, trigger recompilation or load another save without checking with the owner.
- Work on isolated branches. Inspect actual code, compile, test, profile, document limitations and obtain visual review before changing the live project.
- Do not publish local paths, save contents, credentials or private machine details in the repository.

## Approved sequence
0. Baseline, diagnostics, automated checks and simulation integrity.
1. Clock reconciliation, save safety, stable identity and event contracts.
2. Parallel agent processing and hierarchical terrain-aware navigation.
3. Individual utility AI, households, relationships and bounded information.
4. Ownership, material transactions, markets and logistics.
5. Crops, livestock, species, ecology and environmental feedback.
6. Land parcels, procedural architecture and infrastructure.
7. Institutions, government, cultural and technological evolution.
8. Persistent history, archaeology and checkpoint branching.
9. Advanced physical simulation and procedural regional generation.
10. Graphics, sound and cinematic observation.
11. Atlas, entity inspectors, experiment and observer UX.
12. Long-run validation, optimization and release readiness.

Each phase must deliver working code and measurable acceptance criteria, not just documentation. Rendering and history instrumentation should progress alongside the simulation.
