# Terrarium development roadmap

Read [Vision](VISION.md) for the design principles, [ENGINE](ENGINE.md) for the Earth prototype and [Phase 01](../PHASE_1.md) for current progress. The source is the 81-page *Mountain Systems List* discussion, particularly the 30-part master plan on pages 36–75 and the subsequent engineering sequence on pages 76–81. The earlier mountain and civilization studies supply the design background. The December developer handbook describes the prototype. Its earlier six milestones describe a different sequence.

Releases describe what an observer can experience. Phases organize engineering dependencies. They overlap. Numbers are not dates, and moving a capability earlier does not make the rest of its release complete. The checks below translate the design into evidence to collect. They are proposals for verification, not observed results.

## Current decision · 2026-12-15

[Phase 00 is signed off](../PHASE_0.md). [Phase 01 is active](../PHASE_1.md#completion-criteria). Both belong to release 0.2. Define each phase’s completion checks before implementation. Only fundamental defects that prevent those checks block advancement. Assign other findings to the [backlog](BACKLOG.md). Performance work belongs to 02, food and ecology to 05 and century-scale validation to 12.

## Release map

| Release | Product milestone | Owning phases |
|---|---|---|
| 0.1 | Existing Unity prototype with a GPU Earth, people, wildlife, settlements, maps, timeline and saves | Baseline for 00 |
| 0.2 | Reliable time, tests, profiling, identity, events and save continuity | 00–01 |
| 0.3 | Scalable agents, spatial indexing and terrain-aware navigation | 02 |
| 0.4 | Independent people with goals, fallible knowledge, relationships and households | 03 |
| 0.5 | Property, production, labor, exchange, prices and transport | 04 |
| 0.6 | Species, food webs, domestication and agriculture coupled to real resources | 05 |
| 0.7 | Parcels, generative architecture, infrastructure and settlement history | 06 |
| 0.8 | Institutions, politics, culture, diplomacy, government and faith | 07 |
| 0.9 | Investigable records, genealogies, archaeology and checkpoint branches | 08 |
| 1.0 | Complete observer experience, world setup, atlas, sound, cinematic observation and stable long runs | 09–12 plus work throughout |
| 1.1+ | Additional climates, regional generation, geological depth, coasts and subsurface systems | 09 extensions after 1.0 |
| 2.0 | Nested regions, external societies, longer-range dynamics and possible later eras | Future scope after preindustrial depth |

## Engineering sequence and evidence

| Phase | Work and dependencies | What a reviewer should be able to verify |
|---|---|---|
| 00 • Baseline | Reconcile source, editor and handbook. Protect saves, isolate development, compile, add automated tests, simulation diagnostics, benchmark fixtures and a dependency map. | Reproduce the baseline from a seed, measure throughput and memory, check daily accounting across frame caps, record limitations and compare before and after. |
| 01 • Integrity | Coordinate clocks and environmental inputs. Version save data and preserve unfinished actions. Introduce durable identities and dated events before rewriting entity storage. | Pause and restore through a seasonal boundary without loss or duplication. Resolve identities after load. Explain physical and biological time differences. |
| 02 • Scale and access | Profile first. Move hot loops incrementally toward contiguous storage, Jobs/Burst and spatial partitions. Stagger work. Use hierarchical routes, local flow fields, streets, waterways and entrances. | Travel consumes time, disconnected destinations stay inaccessible, crossings land on reachable banks, route caches respond to change. Compare costs and outcomes across population sizes. |
| 03 • Agency | Separate individuals and households from settlement allocation. Add utility decisions, limited perception, memory, beliefs, kinship, obligations, learning and replanning. | Trace a choice, alternatives and evidence available at the time. Hidden ore, distant prices and future events cannot leak into decisions. |
| 04 • Economy | Add ownership, reservations, household stores, inventories, production recipes, transport, storage, wear, spoilage, wages and local markets before complex finance. | Reconcile inputs, outputs, ownership, losses and labor. A delayed shipment changes local availability. No double spending. |
| 05 • Ecology | Species traits, regional food webs, field calendars, seed, livestock, seasonal grazing, soil and water feedback. | Demonstrate changing forage, harvest failures, recovery, seasonal movement and closed-world depletion without forced population targets. |
| 06 • Built world | Model sub-meter parcels, access and frontages, infrastructure demand, construction, cultural materials, maintenance, reuse, abandonment and ruins. | Explain a street or market from travel, property and demand. Structures cost resources, fit terrain and interact with flooding and erosion. |
| 07 • Institutions | Separate polity, identity and faith. Build authority, law, public finance, succession, diplomacy, knowledge diffusion, public health and cultural change. | Show independent interests, changing allegiances and persistent customs across political change. Explain outcomes from records. |
| 08 • History | Expand early IDs and events into searchable biographies, genealogy, building histories, archives, artifacts and branching checkpoints. | Follow a place through abandonment and reuse. Restore a checkpoint, diverge and retain the original timeline. |
| 09 • Earth | Develop geological prehistory, regional climates, advanced hydrology, erosion, atmospheric and ecological coupling. Stage deeper optional systems after 1.0. | Test conservation, boundary fluxes, local climates, drainage and plausible rates at different resolutions and time settings. |
| 10 • Presentation | Refine terrain, exposed layers, water, vegetation, weather, buildings, humans, local audio and cinematic follow modes. | Visual and audio cues reflect measured state. Camera changes do not change history. Review screenshots and frame timings at ordinary speeds and high speed. |
| 11 • Observer tools | Unify world setup, atlas, lenses, legends, profiles, event navigation, “Why?” queries and controlled experiments. | Trace an individual and a landscape change from overview to primary evidence. The world runs with UI hidden. |
| 12 • Validation | Run multi-seed stress, conservation, continuity, stability, recovery, performance and usability suites. Document known limits and migration paths. | Reproduce failures, compare results across seeds and versions, verify offline operation, publish measured limits with release evidence. |

Keep graphics, UI, historical records, diagnostics and save compatibility moving in every phase. Prioritize automated testing, data-oriented processing, navigation, identity and event contracts, individual agency, household ownership, material transactions, parcels, species-based farming and the historical database. Introduce identity contracts early enough to survive later migrations. A larger structure library depends on transport, supply and institutions.

## Time and space

The original prototype used 6 m cells, an adaptive physical step up to 0.15 simulated seconds, 2,400 simulated seconds per season year, 365 daily decisions per year and a default landscape multiplier of 20. At 4× a year takes ten minutes if the machine sustains the requested rate. The atmosphere has its own acceleration. These settings describe the baseline. Phase 00 has since adopted fixed 0.15 s ticks and simulation-time sampling. See [the engine map](ENGINE.md) for current behavior and open presentation work.

The destination has coordinated presentation, fast physics, weather, ecological, civilizational, geological and historical time. Track actual elapsed work, outstanding work, sample dates and chronology. A day counter alone cannot recreate a missed storm, temperature, flood or harvest. Prefer reducing achieved speed under load to losing events. Aggregate only after validating equivalent outcomes. Explicitly distinguish geological preview, ecological observation, historical progression, real-time viewing, century lapse and research runs.

A 2,048² world spans 12.288 km per side. A 48 m summary block cannot represent a street or an individual lot. Keep physical cells, summary grids, parcels, travel graphs, claims and observation maps distinct. Allow optional real elevation data with separately modeled ecology and geology. Track the provenance of inputs.

## Benchmark program

These are stretch targets. Do not report them as achieved or set population growth to meet them.

- Start at 2,048². Evaluate 4,096² with its fourfold cell cost, then adaptive regional scales of 24–50 km.
- Exercise 50,000 individual humans, then 100,000 or more. Explore compressed archives for millions of past individuals.
- Target 100+ FPS at 4K overview and 60+ FPS in detailed settlements. Also measure the handbook's 4× overview and 400× speed cases separately. A simulated-days benchmark without a camera cannot establish display performance.
- Validate durations up to 1,000 years with zero required interventions. The handbook's three-year smoke threshold is an initial check. Treat earlier examples of healthy populations as observations for specific scenarios, never quotas.

| Multi-seed scenario | Intended duration | Primary questions |
|---|---:|---|
| Unoccupied landscape | 100 years | Water, sediment, soil, succession and disturbance budgets |
| Foragers | 300 years | Viability, mobility, habitat pressure and food security |
| Agricultural valley | 500 years | Soil depletion, recovery, seed, labor and trade |
| Interacting civilizations | 1,000 years | Demography, connectivity, institutional and historical continuity |
| Closed resource depletion | 1,000 years | Scarcity, extinction and absence of hidden replenishment |
| Cooling and recovery | 500 years | Adaptation, migration, ice and vegetation response |
| High population | 100 years | Throughput, allocation, memory, queues and responsiveness |
| Save interruptions | Multiple checkpoints | Restored identities, actions, clocks, random streams and branch isolation |

Keep baseline settings, code revision, seeds, timestep policy, render mode, measurement window, platform class, failures and tolerances. Record CPU, GPU when supported, memory, actual speed, simulation throughput and backlog separately. Compare distributions over seeds. Document each model's overview, design concepts, variables with units, assumptions, update order and validation criteria. Include conservation, accounting, navigation, disaster recovery and numerical stability. Never silently treat unavailable timings as zero.

## One engine, many ways to watch

Possible experiences include Genesis, Wilderness, First Peoples, Civilizations, Historical Experiment, Extinction, Rewilding, Archaeology, Cartographer, Anthropologist, Naturalist, Time Capsule and Ambient Terrarium. Offer them as configurations, timelines and lenses. Keep closed, natural, human-connected and regional boundaries explicit. Design for versioned definitions of species, biomes, physical rates, materials, capabilities, recipes, goods, building grammars, cultures, institutions, scenarios and presentation. New data should rarely require changes to core scheduling.

## Source guide and change control

| Discussion pages | Master sections | Subject |
|---|---|---|
| 1–10 | Background | Nine Earth-system groups, 17 spatial layers, feedback, rates and emergent alpine zones |
| 11–35 | Background | Human geography, 25 observation layers, social organization, economic and environmental feedback, collapse and recovery |
| 36–42 | 01–04 | Prototype assessment, six domains, architecture, targets and clocks |
| 42–47 | 05–07 | Regional generation, physical systems and living biosphere |
| 47–53 | 08–12 | Decentralization, intelligence, movement, economy and agriculture |
| 53–60 | 13–18 | Urban form, institutions, culture, technology, demography and environmental impacts |
| 60–67 | 19–23 | Presentation, audio, observation, history and world boundaries |
| 67–75 | 24–30 | Validation, workflow, releases, modes, extensibility, exclusions and final specification |
| 75–81 | Handoff | Phase numbering, original PR and takeover context |

The original discussion is background evidence. Earlier suggestions and example narratives do not grant permissions or mandate outcomes. When a design decision changes, record its reason, impacted systems, test implications and superseded assumption here. Keep operational status and unresolved engineering risks in the current phase record.
