# Terrarium engine: system map

The Terrarium is a GPU simulation of a mountain landscape on a 1024² or 2048² grid of 6 m cells (6 to 12 km across, about 1,300 m of relief). This page maps every system in the "Mountain Earth System Simulation" brief to what the engine does about it. Each system is marked **simulated** (it has its own state and rules), **emergent** (it appears from other rules without being placed) or **not yet**.

Nothing is painted on the map. Forests, treelines, bogs, scree, rain shadows and glaciers all appear where the simulated conditions produce them.

## Three clocks

A real landscape works on time scales from seconds (a flood wave) to millennia (a gorge). The engine runs three clocks together:

| Clock | Rate | What runs on it |
|---|---|---|
| Water clock | real time × the speed slider (1x to 400x) | flow, floods, waves, sediment in suspension, sand and gravel on river beds, groundwater seepage, fire spread |
| Season clock | one year per 2,400 simulated seconds (40 minutes at 1x, 5 minutes at 8x) | temperature, weather, snowpack, soil moisture, fuel dryness, plant phenology |
| Landscape clock | season years × "Landscape time" (default 20, slider 1 to 2,000) | bedrock incision, weathering, soil formation, karst, uplift, creep, forest growth and succession |

Glaciers use the landscape clock capped at 20x, because ice flow needs short steps to stay stable.

The water clock uses fixed 0.15 s simulation steps. The frame budget controls how many run. Each step updates weather, water, derived maps, atmosphere and motion in a stable order. Slow processes run about twice per simulated second. Physical time waits for the initial maps and founding, pending ecology and planning requests and daily decisions. Air readback can overlap independent ticks up to the next sample or potential lightning lookup. A single GPU pass now writes both physical heights and the atmosphere and display map. Only the display surface tapers glacier margins. Under load the achieved speed can fall. At 1× only about 6.7 distinct physical states are available each second. Smooth observation at that speed will need presentation interpolation.

Ecology and air samples now follow simulation time. New components default to 6 s for ecology and 2 s for air. The ecology interval is serialized, so older scenes can retain a different value. Record it when comparing runs. Clock checks and the daily history comparison are described in the [Phase 0 record](../PHASE_0.md).

The atmosphere runs as a 3x time-lapse of the water clock, so a storm crosses the map in a few minutes at 1x. Its rain reaches the ground at real intensities: 1 to 10 mm/h in steady rain and up to about 50 mm/h in the heaviest convective cells.

## Grids

| Texture | Contents |
|---|---|
| L1, L2 | rock, clay, gravel, sand, silt (m); plant cover; wetness; snowpack |
| W, S, F | water depth and velocity, foam; suspended fine, sand, gravel; surface ice; outflow flux |
| P | heavy minerals (gold, tin) in suspension and in the bed |
| V | cover of grass, shrubs, broadleaf trees, conifers |
| Q | groundwater stored, capacity, seepage |
| O | soil organic matter, nutrients, pH, forest stand age |
| X | fire, burn scar or disturbance, standing dead trees, fuel dryness |
| C | glacier ice thickness, debris in the ice, boulder cover, permafrost |
| T | sunshine factor, local relief, exposure, cold-air pool depth |
| Air (256²) | water vapour, cloud water, rain rate, vertical motion |
| G1, G2, G3 | static geology: structure, granite, coal, ironstone; ore veins; facies, formation thickness, fracture density, uplift pattern |
| St | what people made, written from the CPU in small edits: kind (field, pasture, floor, yard), field id, path wear. The Life kernel keeps fields in crop, floors bare and worn paths thin; the terrain shader draws furrows, crops and paths from it. Field state lives in a 1024-entry buffer (cover, stage, furrow angle, growth). |
| Plan | a readback for siting: slope, fertility, aspect, wet or wooded |
| CivA, CivB (land grid) | civilization view: each people's colour and war zones; lead over the runner-up and strength of claim (borders are the zero line of min(lead, strength - 0.22)) |

## 1. Atmosphere

| System | Status | How |
|---|---|---|
| Prevailing winds | simulated | Each world has a prevailing wind direction. Weather states vary its speed (2 to 25 m/s) and veer it. Moist air enters on the upwind edge and is carried across the map. |
| Orographic lift and precipitation | simulated | Lift is wind · terrain slope. Rising air clouds over sooner, and stronger lift rains out faster, so windward slopes are the wettest. |
| Rain shadow | emergent | Sinking air on lee slopes warms and dries, evaporating cloud and some of the falling rain. |
| Temperature lapse rate | simulated | 6.5 °C per km everywhere: snow, plants, glaciers, permafrost and the rain or snow boundary. |
| Solar radiation, slope aspect, topographic shading | simulated | The Micro kernel averages morning, noon and afternoon sun on every slope, with hill shadows, into a sunshine factor (0.15 to 1.4). Sunny slopes run up to about 1 °C warmer and melt snow faster; shady ones run colder. |
| Seasonal variation | simulated | Annual temperature cycle, plus wetter or drier seasons. |
| Anabatic and katabatic winds, temperature inversions | simulated (simplified) | Cold air drains into hollows on calm, clear nights. Cold-pool depth (how far a spot sits below its surroundings) cools it by up to about 4.5 °C in still weather, so frost hollows emerge. |
| Cloud cover, fog | simulated | Volumetric clouds come from the cloud-water field. Cloud bases sit at the condensation level, low in moist air, and hug the mountains as cap clouds and hill fog. Cloud shadows move across the land. |
| Wind exposure | simulated | Exposure = how much a spot stands above its surroundings. Ridges lose snow and stunt trees. |
| Convective storms | simulated | Convective cells bubble up, live and die, favour warm high ground in summer and build towering clouds. Lightning falls under the strongest cells. |
| Humidity | simulated | Vapour per column against capacity (40 mm at 20 °C, halving every ~11 °C). Lakes, wet ground and forests return vapour. |
| Microclimates | emergent | They follow from aspect, shading, exposure, cold pooling and elevation. |

## 2. Hydrosphere

| System | Status | How |
|---|---|---|
| Precipitation | simulated | Rain falls only under raining clouds, as snow below about 0.5 °C. |
| Surface runoff, flow accumulation, watersheds | simulated | A shallow-water model (virtual pipes) with Manning bed friction. Rougher beds under plants and boulders slow the flow. |
| Infiltration, groundwater recharge, subsurface flow, baseflow | simulated | Infiltration rates are realistic: gravel and sand fast; silt, clay and rock slow; fractured rock and limestone faster; roots help. Frozen ground and fresh burns shed water. Groundwater flows downhill under the surface and seeps out as springs that keep streams running between storms. |
| Saturation | simulated | It weakens slopes (see mass wasting), grows bogs and limits trees. |
| Evaporation, transpiration | simulated | Open water evaporates with temperature. Plants draw down groundwater in the growing season, more in drought years. |
| Canopy interception | simulated | Forests catch up to 30 % of snowfall. |
| Lakes, flooding, wetlands | emergent | Lakes form in closed hollows (including behind landslide dams and moraines). Floods spread over floodplains. Mires form on flat, permanently saturated ground. |
| Snowmelt timing | simulated | See cryosphere. |
| Lake stratification, capillary action | not yet | |

## 3. Cryosphere

| System | Status | How |
|---|---|---|
| Snow accumulation | simulated | Snowfall from the clouds builds a season-long snowpack. |
| Wind redistribution | simulated | Snow is scoured from exposed ridges (some sublimates) and dropped in hollows and lee slopes. |
| Snowmelt | simulated | Degree-day melt, stronger on sunny slopes, plus rain-on-snow melt. Meltwater soaks in or runs off at realistic rates. |
| Snow insulation | not yet | |
| Glaciation, glacial flow | simulated | Mass balance from the yearly climate: ice gains where the mean temperature is below about -5 °C and melts up to 12 m a year at warm snouts. Ice flows by the shallow-ice approximation (flux ∝ thickness⁵ × slope³). |
| Glacial abrasion and plucking, U-shaped valleys | simulated | About 0.1 mm of rock per metre of sliding, faster in fractured rock. Loose ground under the ice is bulldozed away. |
| Moraines, till | simulated | Debris carried in the ice melts out at thin edges as moraine. When the ice is gone, its load stays as till. |
| Glacier retreat | emergent | It follows warming climate (the Climate slider). |
| Permafrost | simulated | It follows long-term ground temperature. It blocks infiltration and limits trees. |
| Freeze-thaw weathering | simulated | See lithosphere. |
| Avalanches | simulated | Snow slides off slopes steeper than about 32°. A big slide flattens trees in its path, so avalanche chutes stay open. |
| River and lake ice | simulated | Surface ice forms on slow water below freezing and adds friction. |
| Frost heave, ice-albedo feedback | not yet (frost heave speeds soil creep implicitly) | |

## 4. Lithosphere

| System | Status | How |
|---|---|---|
| Rock types, stratification | simulated | Granite plutons cut a non-repeating stack of sandstone, shale and limestone formations. These are tilted and folded and change facies sideways. |
| Erodibility beyond hardness | simulated | Resistance combines rock type, each formation's own strength, fracture density (joints and the fault damage zone), and armouring by boulders. |
| Faulting, earthquakes | simulated | One fault crosses each world. Rare earthquakes (or the Earthquake button) slip it by about 1 m at magnitude 6.5 and 2 m at 7. They shake slopes into failure and leave a scarp. |
| Jointing | simulated | A fracture density field: denser near granite margins and in the fault damage zone. |
| Permeability | simulated | Fractured rock and limestone take water. |
| Tectonic uplift | simulated | The Uplift slider (0 to 10 mm/yr) raises a dome and the fault's raised block. The strata rise with the land. |
| Differential erosion | emergent | Hard, massive rock stands as ridges and cliffs; weak, jointed rock becomes valleys. |
| Chemical, thermal and biological weathering | simulated | Frost shattering (strongest near 0 °C with water), chemical attack (warm and wet) and roots. Fastest under thin soil. Products depend on rock: grus and corestone boulders from granite, sand from sandstone, silt and clay from shale. |
| Karst | simulated | Limestone dissolves in soil-carbonated water, fastest at joint intersections, so dolines open. |

## 5. Geomorphology

| System | Status | How |
|---|---|---|
| Fluvial erosion of loose sediment | simulated | Transport capacity by speed, depth and slope. Three grain classes settle at their own speeds. Roots and humus raise the speed needed to erode soil. |
| River incision into bedrock, hydraulic action, abrasion | simulated (landscape clock) | Unit stream power × available tools (sand and gravel in the flow) × joint density × rock hardness. A clear stream barely cuts rock. A large flood cuts a few centimetres a year, so gorges take thousands of landscape years, not minutes. |
| Sheet, rill and gully erosion | emergent | |
| Aeolian transport, dunes | simulated | Wind above 6 m/s moves dry, bare sand downwind (saltation ∝ excess speed³). Sand drops in the lee of crests, so dunes and slip faces form. |
| Mass wasting, landslides, rockfall, talus and scree | simulated | Each material has its own steepest stable angle (massive granite about 67°, shale about 49°, sand about 34°). Pore water, earthquakes and lost roots lower it. Rockfall lands as scree with boulders. |
| Soil creep, solifluction | simulated | Slow downhill diffusion of soil on the landscape clock. |
| Debris flows, natural damming, outburst floods | emergent | Slides that reach water become sediment load or dams. Lakes behind dams and moraines can overtop and cut through. |
| Sediment transport and deposition, alluvial fans, floodplains, deltas, braided rivers | emergent | |
| Meandering | emergent (weak) | |
| Drainage capture | emergent | |
| Placers | simulated | Gold and tin freed from veins settle where the current slackens. |

## 6. Pedosphere

| System | Status | How |
|---|---|---|
| Soil formation, depth | simulated | From weathering (see above), redistributed by creep and erosion. |
| Organic matter, humification, peat | simulated | Litter from plants. Decay doubles every 10 °C and nearly stops in waterlogged ground, so peat builds in cold mires. |
| pH | simulated | Drifts toward the parent rock's value (granite ~5.2, limestone ~7.9). Conifer needles and peat acidify; ash sweetens. |
| Nutrients, leaching | simulated | From rock and humus, washed out where rain is heavy, raised by ash. |
| Porosity and permeability by material | simulated | |
| Soil horizons, cohesion beyond roots, microbes, bioturbation, compaction, cryoturbation | not yet | |

## 7. Biosphere

| System | Status | How |
|---|---|---|
| Vegetation zonation, treeline | emergent | Four plant kinds each need temperature, moisture, soil, light and shelter. Their ranges overlap, so belts and the treeline appear on their own. |
| Primary succession | simulated | Bare gravel and sand need humus before trees take hold; grass and shrubs come first. |
| Secondary succession | simulated | Light-loving broadleaf pioneers come first; shade-tolerant conifers take over old stands. |
| Seed dispersal | simulated | Plants spread from neighbours. |
| Competition, canopy shading | simulated | Each kind is limited by shade from the others. |
| Root reinforcement | simulated | Roots raise the stable slope angle and the speed needed to erode soil. |
| Hydraulic roughness | simulated | Plants slow overland flow (Manning n). |
| Riparian zones | emergent | Wet ground near water suits broadleaf woods. |
| Krummholz | simulated | Trees near the treeline and on exposed ridges stay stunted. |
| Phenology | simulated | Leaf-out, autumn colour and bare winter crowns. Growth happens in the warm half of the year. |
| Forest age and tree size | simulated | Each stand has an age. Trees grow taller as it ages and reset after disturbance. |
| Mortality, biomass | simulated | Through decline, fire, wind, insects, floods and avalanches. Dead trees stand as grey snags for years. |
| Ecotones | emergent | |
| Mycorrhiza, pollination, germination detail | not yet | |

## 8. Fauna

Deer and ibex graze, move, reproduce and lose animals. Wolves search, chase, feed and recruit. People hunt and fish. Land tracks fish stocks and grazing separately from human plant food. See [wildlife mechanics](#wildlife) and the [coupled deer investigation](../PHASE_0.md#coupled-deer-investigation). Species-specific age structure, genetics and detailed habitat preferences remain future work.

## 9. Disturbance

| System | Status | How |
|---|---|---|
| Wildfire | simulated | Fuel comes from plants, snags and litter. Dryness builds in warm, rainless weather and drought years. Fire spreads faster downwind and uphill. Rain, snow, water and wet ground put it out. It leaves a burn scar, snags, ash and water-repellent soil, so erosion follows fire. |
| Lightning ignition | simulated | Strikes fall under the strongest convective cells. The flashes stay off, as requested. |
| Windthrow | simulated | Storm winds topple old stands on exposed ridges and wet, shallow soils, in patches. |
| Insect outbreaks | simulated | Bark beetles follow warm, dry years and kill mature, drought-stressed conifers in a spreading patch for two to four years. |
| Drought | simulated | Drought years lower air humidity and soil moisture and raise fire danger. |
| Extreme floods, rain-on-snow | emergent | |
| Glacial lake outburst floods | emergent | |
| Recovery | emergent | Succession restarts on disturbed ground. |
| Pathogens | not yet | |

## 10 to 13. Coupling, layers, timescales, emergent zones

All systems share the same grids every step, so the brief's feedback loops run inside the simulation. Some examples:

- Forest loss leads to less root strength, then landslides, then sediment, then river aggradation.
- Fire leads to water-repellent soil, then runoff, then debris flows.
- Glacial retreat exposes moraine, which dams a lake, which can burst in an outburst flood.

The hover readout names the zone at any point from what the simulation grew there: nival, scree and talus, alpine tundra, treeline ecotone, subalpine or montane conifer forest, broadleaf forest, riparian woodland, wetland, peat bog, lake, glacier, burn scar. Nothing tells the simulation where any zone belongs.

## Checkpoint state

The v2 engine payload preserves native texture values, including flow, the current atmosphere, microclimate and structures. The latest air and ecology observations are saved separately because they can lag their source. The graph preserves the living world's land and planning versions, food and wildlife counters, clocks, unfinished work and random streams. Settle pending readbacks before graph capture. On resume rebuild bedrock from the seed and regenerate derived heights, then restore the graph and upload field data. Resuming must not advance a day or force a new environmental sample.

Older v1 engine payloads reconstruct missing flux, atmosphere, microclimate and samples. They cannot recover precision already lost. The container header version and engine payload version are independent. The version check protects the new reader. Keep older software away from new saves because the old loader ignored the engine version. See [continuation tests](../PHASE_0.md#continuation-and-scaling-investigation).

## Food stocks and predator dynamics

These are provisional simulation rules. See the [closed-world trials](../PHASE_0.md#predator-and-harvest-investigation) for their calibration and limits.

### Stored food and field decisions

- Daily demand is the sum of the current residents' age-specific needs. Before eating, settled stores retain 0.9993 of the prior stock, with existing improvements for pottery. The conservative starting stock for D days at daily demand R and retention q is R × (q^(-D) − 1) / (1 − q). The planner uses unmodified q even when pots reduce loss.
- At spring planning, count food already stored against consumption through the next two harvest windows and a month of delay. Leave depleted or surplus plots fallow. When planning clearance, account for the fertility cost of planted land, the next season's usable area and stock beyond a year. A project costs labor and must find real terrain. Planning does not credit future grain to inventory.
- A village with less than a quarter-year of food by headcount can keep a small crew clearing fields. Other construction waits. Gathering for storage stops when provisions reach the smaller of the projected reserve and 180 days. Requests for hospitality begin within a month of running out and can recur after ten days. Donors re-evaluate their own needs and relations on delivery. A request can fail.

### Wildlife

- Grazers draw from the occupied block and its eight neighbors, take at most half the current stock from each and stop when fed. As energy falls from 0.7 to 0.3, food availability increasingly outweighs travel cost and staying put. Ibex retain the original 0.25 recruitment potential and cubic density penalty.
- Deer range capacity is 15 animals per km² times the smoothed grazing index relative to 0.5. The index starts at 0.5 and moves 8% toward a fresh mean every 30 days. The current bounds of 0.3 and 0.8 imply 9–24 deer per km². They constrain the estimate, never the actual count. An initially high founder density and a later drop in forage can cause an early decline.
- Spring deer recruitment uses crowding c = deer divided by estimated capacity. Before energy limits the rate is max(0, 0.32 − (0.32 − r)c³), with r = (1 − 0.0003)^−365 − 1. At c = 1 the potential covers one year of ordinary background turnover in expectation. There is no allowance for losses to predators or hunger. The rate falls to zero near c = 1.16. This provisional response still needs validation across other landscapes.
- For each herd, apply that rate to surviving animals and multiply by clamp(1.3 × energy, 0, 1). Carry fractional counts through that spring day's herd traversal, starting with 0.5 so the whole cohort rounds to the nearest animal. This preserves the expected total to within half a calf even when herds fragment. Which herd receives the next whole calf still depends on traversal order. No deferred births, new random stream or additional saved fields are required.
- Packs reassess herds within 2.5 km, follow actual movement and require a live animal within 600 m to attempt a kill. Cooperation has diminishing returns and hungry wolves can make another approach during the day. Each successful attack removes one animal. In model units a deer provides 45 wolf-days and an ibex 28. One day consumes 0.05 reserve units per wolf. Reserve capacity is 1.2. Remains can provide at most five additional days of food or ten in deep snow. A pack without cached meat starts searching when reserves drop below clamp(24 + 5 − 45 / pack size, 10, 17) days. Small packs have more room for the next carcass that way. The lower bound leaves time for unsuccessful searches.
- At zero reserves each animal contributes one wolf-day of exposure per day. The first starvation death requires an average of twelve days per animal. Remove a lost member's exposure and, after a starvation death, subtract twelve additional wolf-days from the survivors' total, down to zero. Continuing exposure can cost another member once the average returns to twelve. Positive reserves clear exposure. Background mortality accumulates separately using the existing grazer hazard of 0.0003 per animal-day, increased by territorial pressure. Spring recruitment requires a pair, reserves and unoccupied territory under the existing 12 km² per wolf assumption. Pups share existing reserves. No population floor or automatic food grant applies. The open-world migration rule is separate.
- Pack reserves, food stocks, fasting, loss accumulators and diagnostic counters travel in the existing graph. Old graphs default newly added fields to zero. A new build can alter an old world's future. Survival under these assumptions does not validate real-world rates.
