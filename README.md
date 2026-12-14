# Erosion sandbox

A real-time isometric erosion sandbox that runs in the browser on WebGL2.

The ground is a stack of layers: rock, clay, gravel, sand and silt. Water is simulated with a shallow-water (virtual pipe) model on the GPU. It carries three classes of sediment and drops them where it slows down. Steep banks slump at each material's angle of repose, and vegetation grows and holds the soil.

Open `index.html` in a recent browser to run it. There is no build step.
