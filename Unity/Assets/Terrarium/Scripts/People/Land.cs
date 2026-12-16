using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// What people and animals can know about the land, on the 256² ecology grid (one block is 8 cells,
    /// 48 m, on a 2048² world). Rebuilt from scheduled physical-time summaries, so everything that
    /// lives here reacts to the real water, snow, plants, fire and ground underneath.
    /// Also holds the food that grows on the land for foragers and grazers, which the simulation does
    /// not track: wild plant food (berries, nuts, roots) and grazing.
    /// </summary>
    public sealed class Land
    {
        public readonly int G;            // blocks per side
        public readonly int Cells;        // world cells per block
        public readonly float BlockM;     // metres per block
        public readonly float AreaHa;     // hectares per block
        readonly TerrariumSim sim;

        // from the simulation
        public readonly float[] height, water, slope, snow, grass, shrub, broad, conifer, gw, fire, boulders, turbid, organic;
        public readonly byte[] mat;
        // geology at the bedrock surface: rock type, ore in the block (truth, for test pits and mines),
        // its richness, how bare it lies (what a passer-by could notice), gold in the stream gravel
        public readonly byte[] rock, ore; public readonly float[] oreRich, bare, placer;
        public readonly float[] waterDist;   // blocks to the nearest open water (capped)
        // living food stocks kept here (person-days of food per block, or a 0..1 grazing index)
        public readonly float[] plantFood, forage, fish;
        public int version = -1;

        public Land(TerrariumSim sim)
        {
            this.sim = sim;
            G = sim.EcoSize; Cells = sim.N / G; BlockM = Cells * TerrariumSim.CellSize; AreaHa = BlockM * BlockM / 10000f;
            int n = G * G;
            height = new float[n]; water = new float[n]; slope = new float[n]; snow = new float[n];
            grass = new float[n]; shrub = new float[n]; broad = new float[n]; conifer = new float[n];
            gw = new float[n]; fire = new float[n]; boulders = new float[n]; turbid = new float[n]; organic = new float[n];
            mat = new byte[n]; waterDist = new float[n];
            rock = new byte[n]; ore = new byte[n]; oreRich = new float[n]; bare = new float[n]; placer = new float[n];
            plantFood = new float[n]; forage = new float[n]; fish = new float[n];
        }

        public int Index(Vector2 cell) => Mathf.Clamp((int)(cell.y / Cells), 0, G - 1) * G + Mathf.Clamp((int)(cell.x / Cells), 0, G - 1);
        public Vector2 Center(int i) => new Vector2((i % G + .5f) * Cells, (i / G + .5f) * Cells);
        public bool Inside(int x, int y) => x >= 0 && y >= 0 && x < G && y < G;
        public bool IsWater(int i) => water[i] > .25f;
        public bool IsShallowWater(int i) => water[i] > .03f;

        /// <summary>Air temperature at a block now (C).</summary>
        public float TempAt(int i) => sim.Climate.temp - .0065f * (height[i] - sim.seaLevel);
        /// <summary>Mean annual temperature at a block (C).</summary>
        public float MeanTempAt(int i) => sim.Climate.meanTemp - .0065f * (height[i] - sim.seaLevel);

        /// <summary>Copy the latest summaries. Returns false if nothing new has arrived.</summary>
        public bool Refresh(bool first)
        {
            if (sim.EcoVersion == 0 || sim.Eco == null || sim.Eco3 == null || sim.Eco4 == null || sim.Eco5 == null) return false;
            if (sim.EcoVersion == version) return false;
            version = sim.EcoVersion;
            int n = G * G;
            for (int i = 0; i < n; i++)
            {
                int c = i * 4;
                height[i] = sim.Eco[c]; water[i] = sim.Eco[c + 1];
                float mc = sim.Eco[c + 3]; int m = Mathf.Clamp(Mathf.FloorToInt(mc), 0, 4); mat[i] = (byte)m;
                snow[i] = Mathf.Clamp01((mc - m - .2f) * 1.6f);
                turbid[i] = water[i] > .03f ? sim.Eco[c + 2] : 0;
                grass[i] = sim.Eco3[c]; shrub[i] = sim.Eco3[c + 1]; broad[i] = sim.Eco3[c + 2]; conifer[i] = sim.Eco3[c + 3];
                gw[i] = sim.Eco4[c + 1]; organic[i] = sim.Eco4[c + 2]; fire[i] = sim.Eco5[c + 1]; boulders[i] = sim.Eco5[c + 3];
                if (sim.Eco2 != null)
                {
                    float rx = sim.Eco2[c]; rock[i] = (byte)Mathf.Clamp(Mathf.FloorToInt(rx), 0, 3); bare[i] = rx - Mathf.Floor(rx);
                    ore[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(sim.Eco2[c + 1]), 0, 6); oreRich[i] = sim.Eco2[c + 2]; placer[i] = sim.Eco2[c + 3];
                }
            }
            for (int y = 0; y < G; y++)
                for (int x = 0; x < G; x++)
                {
                    int i = y * G + x;
                    float hx = height[y * G + Math.Min(G - 1, x + 1)] - height[y * G + Math.Max(0, x - 1)];
                    float hy = height[Math.Min(G - 1, y + 1) * G + x] - height[Math.Max(0, y - 1) * G + x];
                    slope[i] = Mathf.Sqrt(hx * hx + hy * hy) * .5f / BlockM;   // rise over run
                }
            WaterDistance();
            if (first) SeedFood();
            return true;
        }

        [System.NonSerialized] Queue<int> waterQueue;

        // breadth-first distance to open water, in blocks (capped at 40)
        void WaterDistance()
        {
            int n = G * G;
            var q = waterQueue ??= new Queue<int>(n);
            q.Clear();
            for (int i = 0; i < n; i++) { waterDist[i] = IsShallowWater(i) ? 0 : 99; if (waterDist[i] == 0) q.Enqueue(i); }
            while (q.Count > 0)
            {
                int i = q.Dequeue(); float d = waterDist[i]; if (d >= 40) continue;
                int x = i % G, y = i / G;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (!Inside(nx, ny)) continue;
                    int j = ny * G + nx;
                    if (waterDist[j] > d + 1) { waterDist[j] = d + 1; q.Enqueue(j); }
                }
            }
        }

        // ---------------------------------------------------------------- wild food
        // Plant food a forager can gather, in person-days per hectare at its peak in late summer:
        // berry and hazel thickets and oak mast are rich, grassland roots and seeds poor, dark conifer forest poorest.
        float PlantCapacity(int i, float season)
        {
            if (IsWater(i) || fire[i] > 1) return 0;
            float warm = Mathf.Clamp01((MeanTempAt(i) + 2) / 8f);
            return AreaHa * warm * season * (shrub[i] * 26f + broad[i] * 18f + grass[i] * 3f + conifer[i] * 1.5f) * (1 - .8f * snow[i]);
        }
        // Estimate renewable person-days for founding only. Reserve half of peak plant
        // stocks for seasonal inaccessibility and competing use. Fish growth is logistic.
        public double AnnualWildFood()
        {
            double seasons = 0, plants = 0, fishery = 0;
            for (int d = 0; d < 365; d++) seasons += SeasonFood(d / 365f);
            for (int i = 0; i < G * G; i++)
            {
                plants += PlantCapacity(i, 1);
                fishery += FishCapacity(i);
            }
            return plants * seasons * .035 * .5 + fishery * (.8 / 4 + .0005 * 365);
        }

        // grazing index: fresh grass and browse, none under deep snow
        float ForageCapacity(int i)
        {
            if (IsWater(i)) return 0;
            float grow = Mathf.Clamp01((TempAt(i) - 2) / 8f);
            float stand = Mathf.Clamp01(grass[i] * 1.0f + shrub[i] * .7f + (broad[i] + conifer[i]) * .25f);
            return stand * (.25f + .75f * grow) * (1 - .85f * snow[i]) * (fire[i] > 1 ? 0 : 1);
        }
        /// <summary>How much of the year's plant food is on offer: roots in spring, berries and nuts late summer and autumn.</summary>
        public static float SeasonFood(float phase)
        {
            // phase 0 = start of spring
            float s = .15f + .25f * Smooth(.0f, .2f, phase) + .6f * Smooth(.3f, .5f, phase) * (1 - Smooth(.68f, .78f, phase));
            return s;
        }
        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

        void SeedFood()
        {
            float season = SeasonFood(sim.LifePhase);
            int n = G * G;
            for (int i = 0; i < n; i++)
            {
                plantFood[i] = PlantCapacity(i, season);
                forage[i] = ForageCapacity(i);
                // fish: lakes and slow rivers with clear cold water carry most
                fish[i] = IsShallowWater(i) ? FishCapacity(i) * .8f : 0;
            }
        }

        /// <summary>Fish in a block at carrying capacity, in person-days of food.</summary>
        public float FishCapacity(int i)
        {
            if (!IsShallowWater(i)) return 0;
            float depth = Mathf.Clamp01(water[i] / 2f);
            float clear = 1 - Mathf.Clamp01(turbid[i] * 6);
            float cold = 1 - Mathf.Clamp01((TempAt(i) - 18) / 8f);
            return AreaHa * (4f + 22f * depth) * (.4f + .6f * clear) * cold;
        }

        // Shared with the editor's seasonal habitat experiment. Regrowth replenishes
        // the depleted stock gradually, even when a new habitat sample arrives.
        public void RegrowForage(int i, float capacity)
        {
            forage[i] += (capacity - forage[i]) * (capacity > forage[i] ? .05f : .2f);
            if (fire[i] > 1) forage[i] = 0;
        }

        /// <summary>One day of regrowth for plant food and grazing; fish breed and move with the season.</summary>
        public void Day(float phase, Rng rng)
        {
            float season = SeasonFood(phase);
            int n = G * G;
            for (int i = 0; i < n; i++)
            {
                float k = PlantCapacity(i, season);
                plantFood[i] += (k - plantFood[i]) * (k > plantFood[i] ? .035f : .02f);
                RegrowForage(i, ForageCapacity(i));
                if (fire[i] > 1) plantFood[i] = 0;
            }
            FishDay(phase, rng);
        }

        // Fish grow toward what the water can carry and wander between connected water blocks.
        // In autumn they push upstream toward clean gravel to spawn; young fish drift down in spring.
        void FishDay(float phase, Rng rng)
        {
            bool run = phase > .52f && phase < .7f, drift = phase > .05f && phase < .2f;
            for (int i = 0; i < G * G; i++)
            {
                if (!IsShallowWater(i)) { fish[i] *= .5f; continue; }
                float k = FishCapacity(i);
                float growth = .8f / 365f * fish[i] * (1 - fish[i] / Mathf.Max(k, .01f)) + .0005f * k;
                fish[i] = Mathf.Max(0, fish[i] + growth);
                // spawning beds: clean gravel in flowing water, the year's young appear in late spring
                if (phase > .22f && phase < .23f && mat[i] == 2 && turbid[i] < .08f) fish[i] += .15f * k;
                if (!run && !drift && rng.Next() > .1f) continue;
                int x = i % G, y = i / G, best = -1; float bh = run ? -1e9f : 1e9f;
                for (int d = 0; d < 4; d++)
                {
                    int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (!Inside(nx, ny)) continue;
                    int j = ny * G + nx; if (!IsShallowWater(j)) continue;
                    float h = height[j] + (mat[j] == 2 ? 3 : 0) * (run ? 1 : 0);
                    if (run ? h > bh : h < bh) { bh = h; best = j; }
                }
                if (best >= 0) { float mv = fish[i] * (run || drift ? .08f : .02f); fish[i] -= mv; fish[best] += mv; }
            }
        }

        /// <summary>Take up to <paramref name="want"/> from the blocks within r of i, evenly in proportion to what each holds. Returns what was taken.</summary>
        public float TakeAround(float[] f, int i, int r, float want)
        {
            float sum = SumAround(f, i, r);
            if (sum <= 1e-4f || want <= 0) return 0;
            float take = Mathf.Min(want, sum), keep = 1 - take / sum;
            int x0 = i % G, y0 = i / G;
            for (int y = Math.Max(0, y0 - r); y <= Math.Min(G - 1, y0 + r); y++)
                for (int x = Math.Max(0, x0 - r); x <= Math.Min(G - 1, x0 + r); x++)
                    if ((x - x0) * (x - x0) + (y - y0) * (y - y0) <= r * r) f[y * G + x] *= keep;
            return take;
        }

        /// <summary>Total of a field over a disc of blocks (radius in blocks).</summary>
        public float SumAround(float[] f, int i, int r)
        {
            int x0 = i % G, y0 = i / G; float s = 0;
            for (int y = Math.Max(0, y0 - r); y <= Math.Min(G - 1, y0 + r); y++)
                for (int x = Math.Max(0, x0 - r); x <= Math.Min(G - 1, x0 + r); x++)
                    if ((x - x0) * (x - x0) + (y - y0) * (y - y0) <= r * r) s += f[y * G + x];
            return s;
        }
    }
}
