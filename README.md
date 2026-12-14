# Erosion sandbox

A real-time isometric erosion sandbox that runs in the browser on WebGL2.

The ground is a stack of layers: rock, clay, gravel, sand and silt. Water is simulated with a shallow-water (virtual pipe) model on the GPU. It carries three classes of sediment and drops them where it slows down. Steep banks slump at each material's angle of repose, and vegetation grows and holds the soil.

Open `index.html` in a recent browser to run it. There is no build step.

## Living world

`world.js` adds a CPU layer on top of the simulation:

- **Seasons and weather.** There is a yearly temperature cycle and a weather system (clear, cloudy, rain and storm). Water freezes into ice in the cold, and snowpack melts into spring floods.
- **Wildlife.** Deer herds follow grazing and avoid snow and settlements. Fish schools run upstream in spring and move to deeper water in winter.
- **Tribes.** Each tribe has a personality: aggression, defense, wanderlust, fishing, farming, mining and building ambition. Tribes score sites on the map for water, food, stone, ore, defensibility and flood risk. They gather resources, build and upgrade (tents, then huts, timber houses, stone houses and a castle keep), research technology, and go to war.
- **Feedback into the terrain.** Logging, quarrying, mining and building change the terrain in the GPU simulation. Floods and erosion destroy buildings.
