using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    public enum Species { Deer, Ibex, Wolf }

    /// <summary>A herd of grazers or a pack of wolves. Drawn as its individual animals.</summary>
    public sealed class Herd
    {
        public Species species;
        public Vector2 pos, target;          // world cells
        public int count;
        public float energy = .8f;           // 0 starving .. 1 well fed
        public float heading;
        public Vector2 fearFrom; public float fear;   // where the last attack came from, and how afraid
        public Herd prey;                    // wolves: the herd being followed
        public int id;
    }

    /// <summary>
    /// Wild animals. Grazers follow fresh grass and browse, move downhill out of deep snow in winter and
    /// back up in summer, keep near water, and avoid wolves and people who have hunted them. Wolves follow
    /// the herds. Numbers rise with good years and spring births and fall with hunger, hard winters and
    /// predation. The map is a window on a wider land, so animals wander in at the edges when numbers
    /// run low.
    /// </summary>
    public sealed class Wildlife
    {
        public readonly List<Herd> herds = new List<Herd>();
        readonly Land land; readonly int N; readonly Rng rng; int nextId;
        public static readonly string[] Names = { "red deer", "ibex", "wolves" };
        public static float Meat(Species s) => s == Species.Deer ? 45 : s == Species.Ibex ? 28 : 0;   // person-days of food
        public static float SizeM(Species s) => s == Species.Deer ? 2.0f : s == Species.Ibex ? 1.4f : 1.35f;

        public Wildlife(Land land, int N, int seed) { this.land = land; this.N = N; rng = new Rng(seed * 7 + 11); }

        public int deerBorn, deerHunted, deerPredated, deerLost, deerArrived;
        public int deerHungry, deerCrowded, wolfBorn, wolfLost, wolfArrived;
        public bool closedBorders, excludeWolves;
        public uint RandomState => rng.State;
        public int Count(Species s) { int c = 0; foreach (var h in herds) if (h.species == s) c += h.count; return c; }

        public void Populate()
        {
            herds.Clear();
            float km2 = (float)N * N * 36f / 1e6f;
            // densities typical of temperate mountain forest and alpine pasture
            int deer = Mathf.RoundToInt(km2 * 11), ibex = Mathf.RoundToInt(km2 * 2.5f), wolves = Mathf.RoundToInt(km2 / 55f);
            for (int placed = 0, guard = 0; placed < deer && guard < 5000; guard++)
            {
                int i = RandomBlock(b => land.forage[b] > .35f && land.slope[b] < .6f && !land.IsWater(b));
                if (i < 0) break;
                int c = 4 + (int)(rng.Next() * 18); Spawn(Species.Deer, land.Center(i), c); placed += c;
            }
            for (int placed = 0, guard = 0; placed < ibex && guard < 5000; guard++)
            {
                int i = RandomBlock(b => land.slope[b] > .45f && land.forage[b] > .1f && land.MeanTempAt(b) < 4 && !land.IsWater(b));
                if (i < 0) break;
                int c = 4 + (int)(rng.Next() * 10); Spawn(Species.Ibex, land.Center(i), c); placed += c;
            }
            for (int k = 0; k < wolves; k++)
            {
                int i = RandomBlock(b => !land.IsWater(b) && land.slope[b] < .7f);
                if (i >= 0) Spawn(Species.Wolf, land.Center(i), 4 + (int)(rng.Next() * 5));
            }
        }

        Herd Spawn(Species s, Vector2 at, int count)
        {
            var h = new Herd { species = s, pos = at, target = at, count = count, id = nextId++, heading = rng.Next() * 6.283f };
            herds.Add(h); return h;
        }

        int RandomBlock(Func<int, bool> ok)
        {
            int G = land.G;
            for (int t = 0; t < 400; t++) { int i = (int)(rng.Next() * G * G); if (ok(i)) return i; }
            return -1;
        }

        float Value(Herd h, int b, bool winter)
        {
            if (land.IsWater(b) || land.fire[b] > 1) return -9;
            float v = land.forage[b] * 2;
            float sl = land.slope[b];
            if (h.species == Species.Ibex) v += 1.2f * Mathf.Clamp01((sl - .35f) * 2) - 1.2f * Mathf.Clamp01((.25f - sl) * 4);
            else v -= 2.5f * Mathf.Clamp01((sl - .55f) * 2);
            v -= 1.5f * land.snow[b] * (h.species == Species.Ibex ? .5f : 1);
            v -= .03f * Mathf.Max(0, land.waterDist[b] - 15);
            if (winter) v -= .002f * Mathf.Max(0, land.height[b] - 600);   // down to the valleys
            if (h.fear > 0)
            {
                float d = Vector2.Distance(land.Center(b), h.fearFrom) / land.Cells;
                v -= h.fear * 2.5f * Mathf.Clamp01(1 - d / 30f);
            }
            return v;
        }

        /// <summary>One day of life for every herd and pack.</summary>
        public void Day(float phase, Society people, Action<string> chronicle)
        {
            bool winter = phase > .75f, birth = phase > .2f && phase < .2f + 1f / 365f;
            int G = land.G;
            // the land carries only so many: red deer about 15 a km² in good mixed country, ibex about 4.
            // Crowding cuts the calf crop, and past the limit hunger and disease take the surplus.
            float km2 = (float)N * N * 36f / 1e6f;
            float crowdDeer = Count(Species.Deer) / Mathf.Max(1, km2 * 15f * MeanForage() / .5f);
            float crowdIbex = Count(Species.Ibex) / Mathf.Max(1, km2 * 4f);
            for (int k = herds.Count - 1; k >= 0; k--)
            {
                var h = herds[k];
                h.fear = Mathf.Max(0, h.fear - .04f);
                int here = land.Index(h.pos);
                if (h.species == Species.Wolf) { WolfDay(h, phase, chronicle); continue; }
                // people's camps are frightening; animals remember the camps where hunters came from
                foreach (var b in people.AllBands)
                    if (Vector2.Distance(b.camp, h.pos) < 25 * land.Cells && b.huntPressure > .2f) { h.fearFrom = b.camp; h.fear = Mathf.Max(h.fear, .6f); }
                // choose where to graze today: look around, pick the best spot within a day's walk
                int x0 = here % G, y0 = here / G, best = here; float bv = Value(h, here, winter) + .15f;
                int reach = Mathf.Max(4, Mathf.RoundToInt(2500f / land.BlockM));
                for (int s = 0; s < 14; s++)
                {
                    float a = rng.Next() * 6.283f, r = 2 + rng.Next() * reach;
                    int x = x0 + Mathf.RoundToInt(Mathf.Cos(a) * r), y = y0 + Mathf.RoundToInt(Mathf.Sin(a) * r);
                    if (!land.Inside(x, y)) continue;
                    int b = y * G + x; float v = Value(h, b, winter) - .01f * r;
                    if (v > bv) { bv = v; best = b; }
                }
                h.target = land.Center(best) + new Vector2(rng.Next() - .5f, rng.Next() - .5f) * land.Cells;
                // graze: each animal eats a little of the block's grass and browse
                float need = .004f * h.count * (winter ? .5f : 1);   // in winter deer and ibex slow down and live partly off their fat
                float got = Mathf.Min(need, land.forage[here] * .5f);
                land.forage[here] -= got;
                float fed = need > 0 ? got / need : 1;
                h.energy = Mathf.Clamp01(h.energy + .05f * (fed - .45f) - (winter ? .008f * land.snow[here] : 0));
                // hunger and cold kill the weak
                int before = h.count;
                float crowd = h.species == Species.Deer ? crowdDeer : crowdIbex;
                if (h.energy < .3f && rng.Next() < .25f)
                {
                    h.count -= Mathf.Max(1, Mathf.RoundToInt(h.count * .03f));
                    if (h.species == Species.Deer) deerHungry += before - Mathf.Max(0, h.count);
                }
                if (rng.Next() < .0003f * h.count * (1 + 3 * Mathf.Max(0, crowd - 1))) h.count--;   // old age, accidents, disease: about one in ten a year, more when crowded
                if (crowd > 1.2f && rng.Next() < .02f * (crowd - 1.2f))
                {
                    int remaining = Mathf.Max(0, h.count);
                    h.count -= Mathf.Max(1, Mathf.RoundToInt(h.count * .1f));
                    if (h.species == Species.Deer) deerCrowded += remaining - Mathf.Max(0, h.count);
                }
                if (h.species == Species.Deer) deerLost += before - Mathf.Max(0, h.count);
                before = h.count;
                // the calves: crowding and a poor summer mean fewer
                if (birth) h.count += Mathf.RoundToInt(h.count * (h.species == Species.Deer ? .32f : .25f) * Mathf.Clamp01(h.energy * 1.3f) * Mathf.Clamp01(1.25f - crowd));
                if (h.species == Species.Deer) deerBorn += h.count - before;
                // big herds split
                if (h.count > (h.species == Species.Deer ? 32 : 20))
                {
                    int half = h.count / 2; h.count -= half;
                    var nh = Spawn(h.species, h.pos + new Vector2(rng.Next() - .5f, rng.Next() - .5f) * 20, half);
                    nh.energy = h.energy;
                }
                if (h.count <= 0) herds.RemoveAt(k);
            }
            // newcomers wander in from the wider land when numbers run low
            if (!closedBorders && phase > .3f && phase < .3f + 1f / 365f)
            {
                if (Count(Species.Deer) < km2 * 2) { int i = EdgeBlock(); if (i >= 0) { Spawn(Species.Deer, land.Center(i), 8); deerArrived += 8; chronicle?.Invoke("Red deer wandered in from beyond the hills"); } }
                if (!excludeWolves && km2 >= 3 * 12f && Count(Species.Wolf) < 3 && rng.Next() < .5f) { int i = EdgeBlock(); if (i >= 0) { Spawn(Species.Wolf, land.Center(i), 3); wolfArrived += 3; chronicle?.Invoke("A wolf pack came over the passes"); } }
            }
        }

        float meanForage = -1; int meanForageDay;
        float MeanForage()
        {
            // the land's grazing, averaged now and then (cheap enough every 30 days)
            // a year-long running mean, so the lean months of winter do not count as a famine
            if (meanForage < 0 || ++meanForageDay % 30 == 0)
            {
                double f = 0; for (int i = 0; i < land.forage.Length; i++) f += land.forage[i];
                float now = (float)(f / land.forage.Length);
                meanForage = meanForage < 0 ? .5f : meanForage + (now - meanForage) * .08f;
            }
            return Mathf.Clamp(meanForage, .3f, .8f);
        }

        int EdgeBlock()
        {
            int G = land.G;
            for (int t = 0; t < 100; t++)
            {
                int side = (int)(rng.Next() * 4), p = (int)(rng.Next() * G);
                int x = side == 0 ? 1 : side == 1 ? G - 2 : p, y = side == 2 ? 1 : side == 3 ? G - 2 : p;
                int b = y * G + x;
                if (!land.IsWater(b) && land.slope[b] < .6f && land.forage[b] > .2f) return b;
            }
            return -1;
        }

        void WolfDay(Herd w, float phase, Action<string> chronicle)
        {
            w.energy -= .1f;    // a pack needs a kill every few days: about fifteen deer per wolf a year
            if (w.prey == null || w.prey.count <= 0 || !herds.Contains(w.prey) || Vector2.Distance(w.prey.pos, w.pos) > 1700 / 6f)
            {
                w.prey = null; float bestScore = 0;
                foreach (var h in herds)
                {
                    if (h.species == Species.Wolf) continue;
                    float d = Vector2.Distance(h.pos, w.pos) * 6f / 1000f;   // km
                    if (d > 12) continue;
                    float sc = h.count * (1.4f - h.energy) / (1 + d);
                    if (sc > bestScore) { bestScore = sc; w.prey = h; }
                }
            }
            if (w.prey != null)
            {
                w.target = w.prey.target + new Vector2(rng.Next() - .5f, rng.Next() - .5f) * 10;   // head them off where they are going
                if (w.energy < 1f && Vector2.Distance(w.prey.pos, w.pos) * TerrariumSim.CellSize < 600 && rng.Next() < .6f * Mathf.Clamp01(w.count / 4f) * (1.5f - w.prey.energy) * Mathf.Clamp01(w.prey.count / 6f) * (1 + land.snow[land.Index(w.prey.pos)]))   // deer flounder in deep snow
                {
                    if (w.prey.species == Species.Deer) deerPredated++;
                    w.prey.count--; w.prey.fear = 1; w.prey.fearFrom = w.pos;
                    w.energy = Mathf.Min(1.2f, w.energy + 4.5f / Mathf.Max(1, w.count));
                }
            }
            else w.target = w.pos + new Vector2(rng.Next() - .5f, rng.Next() - .5f) * 200;
            if (w.energy < 0) { wolfLost++; w.count--; w.energy = .3f; }
            // Wolves hold territories, about one per 12 km².
            if (phase > .2f && phase < .2f + 1f / 365f && w.energy > .4f &&
                Count(Species.Wolf) < (float)N * N * 36f / 1e6f / 12f)
            {
                int pups = 2 + (int)(rng.Next() * 3);
                w.count += pups; wolfBorn += pups;
            }
            if (w.count > 10) { int half = w.count / 2; w.count -= half; var nw = Spawn(Species.Wolf, w.pos + new Vector2(80, 0), half); nw.energy = .6f; }
            if (w.count <= 0) herds.Remove(w);
        }

        /// <summary>Walk toward today's target (cells per simulated second).</summary>
        public void Move(float dts, float day)
        {
            foreach (var h in herds)
            {
                var d = h.target - h.pos; float len = d.magnitude;
                float speed = (h.species == Species.Wolf ? 900f : 350f) / day;   // cells per sim second
                if (len > .5f)
                {
                    float stepLen = Mathf.Min(len, speed * dts);
                    h.pos += d / len * stepLen;
                    float want = Mathf.Atan2(d.x, d.y);
                    h.heading = Mathf.LerpAngle(h.heading * Mathf.Rad2Deg, want * Mathf.Rad2Deg, Mathf.Clamp01(dts * 3)) * Mathf.Deg2Rad;
                }
                h.pos.x = Mathf.Clamp(h.pos.x, 2, N - 3); h.pos.y = Mathf.Clamp(h.pos.y, 2, N - 3);
            }
        }

        /// <summary>The herd nearest a point (cells), or null if none within range.</summary>
        public Herd Nearest(Vector2 p, float range, bool grazersOnly)
        {
            Herd best = null; float bd = range;
            foreach (var h in herds)
            {
                if (h.count <= 0 || (grazersOnly && h.species == Species.Wolf)) continue;
                float d = Vector2.Distance(h.pos, p); if (d < bd) { bd = d; best = h; }
            }
            return best;
        }
    }
}
