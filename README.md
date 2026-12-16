# Terrarium

An autonomous Earth and civilization simulator in Unity. Start with the [vision](docs/VISION.md), [development roadmap](docs/ROADMAP.md), [active Phase 01 criteria](PHASE_1.md), [backlog](docs/BACKLOG.md) and [engine map](docs/ENGINE.md). Contributors should read [AGENTS.md](AGENTS.md). The current Unity source is under [Unity/Assets/Terrarium](Unity/Assets/Terrarium).

[Phase 00](PHASE_0.md) is closed. Phase 01 covers save compatibility, time and sample alignment, durable identity and dated events for release 0.2.

## Archived browser prototype

A real-time isometric erosion sandbox that runs in the browser on WebGL2.

The ground is a stack of layers: rock, clay, gravel, sand and silt. Water is simulated with a shallow-water (virtual pipe) model on the GPU. It carries three classes of sediment and drops them where it slows down. Steep banks slump at each material's angle of repose, and vegetation grows and holds the soil.

Open `index.html` in a recent browser to run it. There is no build step.

## Living world

`world.js` adds a CPU layer on top of the simulation:

- **Seasons and weather.** There is a yearly temperature cycle and a weather system (clear, cloudy, rain and storm). Water freezes into ice in the cold, and snowpack melts into spring floods.
- **Wildlife.** Deer herds follow grazing and avoid snow and settlements. Fish schools run upstream in spring and move to deeper water in winter.
- **Tribes.** Each tribe has a personality: aggression, defense, wanderlust, fishing, farming, mining and building ambition. Tribes score sites on the map for water, food, stone, ore, defensibility and flood risk. They gather resources, build and upgrade (tents, then huts, timber houses, stone houses and a castle keep), research technology, and go to war.
- **Feedback into the terrain.** Logging, quarrying, mining and building change the terrain in the GPU simulation. Floods and erosion destroy buildings.

## Unity version (Terrarium)

The terrarium is moving to Unity 6 (URP) so it can run 2048 x 2048 worlds without freezing.
The code lives in `Unity/Assets/Terrarium`:

- `Resources/TerrariumSim.compute`: the whole physical world on the GPU (water flux, sediment,
  layered erosion and deposition, slumping, snow, ice, infiltration) plus a small ecology summary.
- `Resources/Terrarium*.shader`: terrain, water, diorama sides and rain/snow.
- `Scripts/TerrariumSim.cs`: textures, fixed-step simulation, climate, async readback, picking.
- `Scripts/TerrariumView.cs`: chunked level-of-detail drawing straight from the simulation textures.
- `Scripts/WorldGen.cs`, `Noise.cs`, `Climate.cs`, `OrbitCamera.cs`, `TerrariumUI.cs`.

To use it, copy `Unity/Assets/Terrarium` into a Unity 6 URP project that has the Input System
package, then choose **Terrarium > Create Scene** and press Play. Press **H** to hide the UI.
