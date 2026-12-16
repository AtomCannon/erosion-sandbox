# Terrarium | A living slice of Earth

A person can set initial conditions, hide the interface, leave for hours and come back to a world that still makes sense. It must be absorbing before the first person arrives and after the last settlement disappears. It runs offline. Observation, exploration and optional intervention are three ways into the same simulation.

**The test of a mature world** is whether an observer can ask why a place looks this way, follow evidence across centuries and discover a history nobody wrote in advance.

Read the [roadmap and success criteria](ROADMAP.md), the [current engine map](ENGINE.md) and the [active engineering record](../PHASE_1.md) alongside this document. This describes the intended product. The engineering record distinguishes verified behavior from proposals.

## A single causal world

Consider a river crossing. People learn where a ford is safe. Foot traffic wears paths. A mill, farms or a market may increase demand for a bridge. Builders must know how to build it, acquire materials and pay for labor. The bridge must connect traversable banks. Changed access alters prices, settlement patterns and pressure on nearby forests. Clearing slopes changes runoff and sediment downstream. A flood may shift traffic, damage a district or undermine the crossing. A generation later a surviving road, a family record and stone foundations could each tell part of that story.

This is an example of possible interactions. Never require that sequence, guarantee a bridge, or prescribe which society succeeds. A ferry, seasonal movement, abandonment or doing nothing may make more sense.

| Domain | State and responsibilities | Connections |
|---|---|---|
| Lithosphere | Regional geology, strata, ore, fractures, uplift, slope stability, weathering, soil parent material and sediment | Determines aquifers, fertility, building material, hazards and what a prospector could encounter |
| Hydrosphere and cryosphere | Catchments, surface and subsurface flow, snow, ice, glaciers, water quality, floods, lakes and coasts | Carries material, sustains organisms, constrains access and responds to land use |
| Atmosphere | Solar exposure, temperature, moisture, wind, clouds, local precipitation, climate variability and extremes | Terrain and vegetation influence weather, which affects water, crops, travel, health and heat demand |
| Biosphere | Soil life, plants, animals, fish, food webs, reproduction, disturbance, adaptation and succession | Roots stabilize slopes, vegetation returns moisture, grazing and harvesting change habitats |
| Anthroposphere | Individuals, households, firms, settlements, institutions, cultures, states and material exchange | People adapt to and physically reshape the other systems |
| Chronosphere | Dates, identities, events, inheritance, records, memory, artifacts and archaeology | Preserves consequences beyond a lifetime, a polity or a save session |

Soils and ice have their own state and rates even when grouped under broader domains. History belongs to all six domains. Record the migration of a river as carefully as the migration of a family.

## Rules for making decisions

1. **Explain what produced a result.** Change the process behind implausible outcomes. A sheltered hollow may sustain trees above a barren ridge. A city plan comes from access, land values, households and past construction.
2. **Account for scarce things.** Track sources, transfers, transformations, waste, storage, losses and boundary flows. Include distance, time, effort, spoilage, maintenance and opportunity cost. Population reflects births, deaths, household formation, housing, nutrition, health and migration. Stress-test capacity without setting a population quota.
3. **Separate truth from knowledge.** An observer may inspect real geology. A prospector has clues, experience, a fallible belief and a cost to investigate. Prices, dangers, rumors and orders travel. Preserve disagreements, imperfect information, learning and knowledge loss.
4. **Preserve individuals at every zoom.** Rendering detail and update frequency can vary. Identity, relationships, outstanding commitments and consequential events must survive speed changes, unloading and restoration.
5. **Let different histories remain viable.** An era supplies initial capabilities. A technology view explains acquired skills and possibilities. Materials, apprenticeships, need, trade and experiments determine which capabilities spread. Records and artifacts can outlive practitioners. A fishing society may remain prosperous without farming. Stone buildings and centralized government are possibilities.
6. **Physical consequences run both ways.** Mines remove actual rock and leave spoil. Roads affect drainage. Irrigation draws real water. Harvest reduces actual stock. Abandoned land can recover. A tradition described in a profile should agree with the structures and practices visible in the world.
7. **Keep claims inspectable.** Derive stories from records. Distinguish observed events, what participants believed, inferred causes and unresolved uncertainty. No invented biographies or authoritative generative narration.
8. **Keep the experience calm.** Preserve the unobstructed landscape, responsiveness at ordinary speeds and a usable hidden-interface mode. Player goals and intervention are optional.

## Earth with a past

Begin with latitude, regional climate, continentality and relief. Build a geological history of deposition, deformation, intrusion, faulting and uplift. Derive variable formations, fractures and mineral bodies, then ancient erosion, drainage, glacial landforms, aquifers, soils and mature ecosystems. Stabilize the physical state before human arrival. Preserve seed, parameters, generator version and boundary conditions. Imported elevations supply shape alone.

Regional possibilities include alpine valleys, temperate river basins, Mediterranean and fjord coasts, boreal forest, tundra, steppe, tropical basins, deltas, arid canyons, oases, volcanic islands, archipelagos and limestone karst. Climate, geology and ecology should differ in behavior as well as appearance.

- **Ground and slopes.** Vary thickness and composition laterally and at depth. Include weathering, rockfall, creep, groundwater pressure, root cohesion, slope failure, runout, depositional history, terraces, permafrost, moving ice and karst. Keep the heightfield and local geological columns. Evaluate sparse volumes for cavities and excavations where necessary.
- **Water and weather.** Test conservation and numerical stability before replacing the current solver. Track discharge, sediment classes, subsurface head, soil moisture, evaporation, infiltration, springs, flooding, snow redistribution, ice, aquatic conditions, tides and shoreline transport. Couple sunlight, aspect, terrain shadows, cold pools, orographic rain, wind, fog, convective storms, drought and long climate trends. Validate both gradual change and rapid disturbances.
- **Life.** Habitat follows temperature, water, chemistry, soil depth, light, exposure, food and disturbance history. Use regional functional traits, competition, succession, seed dispersal, pollination, decomposition, phenology and fire response. Statistical plant coverage can coexist with significant individual trees. Model migration, age, breeding, hunting, scavenging, prey availability, adaptation, local extinction and recolonization under the chosen boundaries.
- **Cultivation.** Track retained seed, local varieties, labor windows, crop calendars, harvest risk, storage, rotation, manure, irrigation, fallow, orchards, drainage and terraces. Fields follow contours and obstacles. Domestication takes generations. Herds require pasture, water and winter fodder and can damage their own carrying capacity.

## People with agency

Each person has a body, family history, skills, needs, preferences, relationships, memories, beliefs, resources and goals. Use bounded utility decisions, hierarchical plans and feedback from outcomes. Consider a would-be smith's apprenticeship, household support, local demand, knowledge, tools, supplies and competing livelihoods. A plan can fail or change. Simulate actual travel and elapsed work before granting economically significant results.

Households, clans, businesses, guilds, religious bodies, settlements, governments, states and cultural communities can have overlapping membership and conflicting interests. Distinguish identity, language, faith, property, jurisdiction, claims and effective control. A culture can survive the state that once governed it. Configurable founding traits bias choices and evolve with experience.

- **Mobility and exchange.** Use regional connections, local route costs, reusable flow fields, entrances, directed waterways and viable maritime routes. Consider slope, snow, water, cargo, season and abilities. Repeated journeys create infrastructure demand. Verify physical connectivity and the value of construction and upkeep.
- **Finite economy.** Begin with a small set of connected goods. Preserve ownership and custody through extraction, transport, processing, storage, sale, consumption, repair and recycling. Let scarcity, local prices, wages, credit, rent, inheritance, taxation, investment, inequality and business failure develop from transactions.
- **Settlements.** Use finer geometry for parcels, buildings, streets and courtyards than for environmental summaries. Project changes back onto the physical grid. Access, sunlight, water, risk, materials, wealth, custom and maintenance shape structures. Include subdivision, consolidation, infill, vertical growth, conversion, village mergers, migration, dismantling, decay, salvage and reuse. Generate related building forms through cultural construction rules. Preserve prior streets and foundations.
- **Social continuity.** Support kinship, caregiving, learning, changing occupations, reproduction, age-dependent abilities, food security, sanitation, health and demographic shocks. Develop authority, legitimacy, councils, succession, law, administration, factions, diplomacy, grievances and fragmentation from actual relationships and resources.
- **Culture.** Connect language, names, faith, sacred places, ceremonies, burial, architecture, dress, art and symbols to local materials, transmission, divergence, contact and collective memory. Allow political and cultural boundaries to diverge.

## Evidence, observation and atmosphere

The long-term historical store needs durable identifiers, dates, locations, participants, associations, consequences and defensible causal links. Biographies, genealogies, institutions, property, buildings, disasters and ecological changes should be searchable together. Distinguish aggregated map snapshots from restorable checkpoints. A branch from a checkpoint preserves the original world.

**Observe.** An elevated miniature landscape floats above pale mist with exposed, regionally coherent strata. Preserve smooth motion at 1×–8×, damped camera movement, restrained Inter typography, smoked glass, a narrow icon rail, an unobtrusive time ruler and optional layers. Keep lightning flashes off. Use metric units internally and °F, feet, miles and acres in the interface. Use “civilization” for a people and “settlement” for a place.

**Explore.** Start with the existing maps and timeline. Build a unified atlas with legends for physical geography, geology, watersheds, weather, ecology, hazards, agriculture, population, property, markets, access, political control, languages, belief, health and past occupation. Link notices to places. Give people, households, buildings, settlements, governments, forests, rivers and artifacts inspectors. A “Why?” view should trace a decline, journey, crossing or vegetation boundary to evidence. Pair quantities with plain English.

**Experiment.** Offer seeded world setup, differing initial capabilities and personalities, optional intervention, comparable runs and historical branches. Closed worlds permit no unconfigured arrivals. Natural boundaries allow configured physical and wildlife exchange. Human-connected worlds add migration and trade. A later regional model can simulate coarser surroundings and distant societies. Label every boundary assumption.

**Presentation follows state.** Ground detail, weathering, wetness, water color, current direction, foam, ice, fog, cloud shadows, smoke, leaf changes and deadwood reflect actual conditions. Buildings and figures show work, age, culture, use and neglect. Favor the landscape and settlements at normal viewing distances. Blend sound by distance, wind, discharge, rainfall, wildlife, active workshops, markets and ceremonies. Keep music sparse and optional.

## Scope discipline

Deepen prehistory through the late medieval period first. Preserve Unity, URP, the GPU Earth model and incremental measured CPU improvements. Avoid a wholesale rewrite, a voxel grid everywhere, language models driving every inhabitant, mandatory eras, scripted historical outcomes, preset city plans and simulation tied to rendering speed. Aesthetic refinement must leave enough capacity for a convincing world.

The master plan is a direction, not a claim that these systems already exist. Product changes belong to the owner. Record decisions and evidence so a later contributor can tell what changed and why.
