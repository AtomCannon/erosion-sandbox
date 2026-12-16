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
        public float meatDays;          // remaining wolf rations at the current kill
        public int fastDays;
        public int starvingDays;       // total exhausted wolf-days in the surviving pack
        public float mortalityDebt;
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
        public int packDays, attackDays, wolfKills, longestFast, wolfStarved;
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

        static float GrazingNeed(Herd h, bool winter) => .004f * h.count * (winter ? .5f : 1);

        float Value(Herd h, int b, bool winter)
        {
            if (land.IsWater(b) || land.fire[b] > 1) return -9;
            float v = land.forage[b] * 2;
            // When stores run low, rank a patch by the fraction of today's
            // ration it can supply. A small patch can matter in deep winter.
            float hunger = Mathf.Clamp01((.7f - h.energy) / .4f);
            if (hunger > 0 && h.count > 0)
                v += hunger * Mathf.Clamp01(.5f * land.forage[b] / GrazingNeed(h, winter));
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

        const float BackgroundHazard = .0003f;
        const float MaxDeerRecruitment = .32f;
        // Spring pulses precede a year of background mortality. At range
        // capacity a well-fed herd can replace that turnover. No allowance
        // is made for hunting, predators, hunger or excess crowding.
        static readonly float DeerTurnover = (float)(Math.Pow(1.0 - BackgroundHazard, -365) - 1);

        public static float DeerCalfRate(float crowd)
        {
            return Mathf.Max(0, MaxDeerRecruitment -
                (MaxDeerRecruitment - DeerTurnover) * crowd * crowd * crowd);
        }

        public float DeerRange => Mathf.Max(1, (float)N * N * 36f / 1e6f * 15f *
            Mathf.Clamp(meanForage < 0 ? .5f : meanForage, .3f, .8f) / .5f);

        /// <summary>One day of life for every herd and pack.</summary>
        public void Day(float phase, Society people, Action<string> chronicle)
        {
            bool winter = phase > .75f, birth = phase > .2f && phase < .2f + 1f / 365f;
            int G = land.G;
            // the land carries only so many: red deer about 15 a km² in good mixed country, ibex about 4.
            // Crowding cuts the calf crop, and past the limit hunger and disease take the surplus.
            float km2 = (float)N * N * 36f / 1e6f;
            UpdateMeanForage();
            float crowdDeer = Count(Species.Deer) / DeerRange;
            // Round the spring cohort once across herds. Carry only the
            // fractional remainder within this day's deterministic traversal.
            double calfRemainder = .5;
            float crowdIbex = Count(Species.Ibex) / Mathf.Max(1, km2 * 4f);
            for (int k = herds.Count - 1; k >= 0; k--)
            {
                var h = herds[k];
                h.fear = Mathf.Max(0, h.fear - .04f);
                int here = land.Index(h.pos);
                if (h.species == Species.Wolf) { WolfDay(h, phase); continue; }
                // people's camps are frightening; animals remember the camps where hunters came from
                foreach (var b in people.AllBands)
                    if (Vector2.Distance(b.camp, h.pos) < 25 * land.Cells && b.huntPressure > .2f) { h.fearFrom = b.camp; h.fear = Mathf.Max(h.fear, .6f); }
                // choose where to graze today: look around, pick the best spot within a day's walk
                int x0 = here % G, y0 = here / G, best = here;
                float comfort = Mathf.Clamp01((h.energy - .3f) / .4f);
                float bv = Value(h, here, winter) + .15f * comfort;
                int reach = Mathf.Max(4, Mathf.RoundToInt(2500f / land.BlockM));
                for (int s = 0; s < 14; s++)
                {
                    float a = rng.Next() * 6.283f, r = 2 + rng.Next() * reach;
                    int x = x0 + Mathf.RoundToInt(Mathf.Cos(a) * r), y = y0 + Mathf.RoundToInt(Mathf.Sin(a) * r);
                    if (!land.Inside(x, y)) continue;
                    int b = y * G + x; float v = Value(h, b, winter) - .01f * r * comfort;
                    if (v > bv) { bv = v; best = b; }
                }
                h.target = land.Center(best) + new Vector2(rng.Next() - .5f, rng.Next() - .5f) * land.Cells;
                // graze: each animal eats a little of the block's grass and browse
                float need = GrazingNeed(h, winter);   // in winter deer and ibex slow down and live partly off their fat
                float got = Mathf.Min(need, land.forage[here] * .5f);
                land.forage[here] -= got;
                // A herd can browse adjacent blocks while feeding. Debit every
                // patch used and leave half of each for regrowth.
                for (int y = y0 - 1; y <= y0 + 1 && got < need; y++)
                    for (int x = x0 - 1; x <= x0 + 1 && got < need; x++)
                    {
                        if (!land.Inside(x, y)) continue;
                        int patch = y * G + x;
                        if (patch == here || land.IsWater(patch) || land.fire[patch] > 1) continue;
                        float take = Mathf.Min(need - got, .5f * land.forage[patch]);
                        land.forage[patch] -= take;
                        got += take;
                    }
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
                if (rng.Next() < BackgroundHazard * h.count * (1 + 3 * Mathf.Max(0, crowd - 1))) h.count--;   // old age, accidents, disease: about one in ten a year, more when crowded
                if (crowd > 1.2f && rng.Next() < .02f * (crowd - 1.2f))
                {
                    int remaining = Mathf.Max(0, h.count);
                    h.count -= Mathf.Max(1, Mathf.RoundToInt(h.count * .1f));
                    if (h.species == Species.Deer) deerCrowded += remaining - Mathf.Max(0, h.count);
                }
                if (h.species == Species.Deer) deerLost += before - Mathf.Max(0, h.count);
                before = h.count;
                // the calves: crowding and a poor summer mean fewer
                if (birth)
                {
                    float condition = Mathf.Clamp01(h.energy * 1.3f);
                    if (h.species == Species.Deer)
                    {
                        calfRemainder += h.count * DeerCalfRate(crowd) * condition;
                        int calves = (int)calfRemainder;
                        calfRemainder -= calves;
                        h.count += calves;
                    }
                    else
                    {
                        float space = Mathf.Clamp01(1 - crowd * crowd * crowd);
                        h.count += Mathf.RoundToInt(h.count * .25f * condition * space);
                    }
                }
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
        void UpdateMeanForage()
        {
            // the land's grazing, averaged now and then (cheap enough every 30 days)
            // a year-long running mean, so the lean months of winter do not count as a famine
            if (meanForage < 0 || ++meanForageDay % 30 == 0)
            {
                double f = 0; for (int i = 0; i < land.forage.Length; i++) f += land.forage[i];
                float now = (float)(f / land.forage.Length);
                meanForage = meanForage < 0 ? .5f : meanForage + (now - meanForage) * .08f;
            }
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

        // One energy unit represents twenty days of body reserves. Preserve the old
        // 45 wolf-days per deer, but account for meals instead of clipping a whole kill.
        const float DailyCost = .05f;
        const float MaxEnergy = 1.2f;
        const float StrikeM = 600f;

        Herd ChoosePrey(Herd pack)
        {
            Herd best = null;
            float bestScore = 0;
            foreach (var h in herds)
            {
                if (h.species == Species.Wolf || h.count <= 0) continue;
                float metres = Vector2.Distance(h.pos, pack.pos) * TerrariumSim.CellSize;
                if (metres > 2500) continue;
                // Prefer vulnerable animals in reach. Break pursuit when a better
                // opportunity appears, even if the previous herd is still nearby.
                float score = Mathf.Min(12, h.count) * (1.4f - h.energy) / (1 + metres / 1000);
                if (metres < StrikeM) score *= 3;
                if (h == pack.prey) score *= 1.2f;
                if (score > bestScore) { bestScore = score; best = h; }
            }
            return best;
        }

        void WolfDay(Herd w, float phase)
        {
            packDays++;
            // Accumulate expected background losses across the pack. Use the
            // grazer hazard and the existing wolf territory area for crowding.
            float territories = (float)N * N * 36f / 1e6f / 12f;
            float pressure = Count(Species.Wolf) / Mathf.Max(1, territories);
            w.mortalityDebt += BackgroundHazard * w.count * (1 + 3 * Mathf.Max(0, pressure - 1));
            w.energy -= DailyCost;
            // Start hunting when there is room for a typical kill in body
            // reserves plus five days of cached food. Leave at least ten
            // days of search time even when a pair cannot use a whole deer.
            float mealDays = Meat(Species.Deer) / Mathf.Max(1f, w.count);
            float huntAt = Mathf.Clamp(MaxEnergy - (mealDays - 5) * DailyCost, 10 * DailyCost, .85f);
            if (w.meatDays <= 0 && w.energy < huntAt)
            {
                w.prey = ChoosePrey(w);
                if (w.prey == null)
                {
                    // With no scent, search up to a day's travel instead of
                    // wandering in place. Stay inside the simulated valley.
                    w.target = new Vector2(2 + rng.Next() * (N - 4), 2 + rng.Next() * (N - 4));
                }
                else if (Vector2.Distance(w.prey.pos, w.pos) * TerrariumSim.CellSize < StrikeM)
                {
                    attackDays++;
                    // Diminishing returns to cooperation. Pairs can still hunt.
                    float teamwork = Mathf.Min(1, Mathf.Sqrt(w.count / 4f));
                    float chance = .6f * teamwork * (1.5f - w.prey.energy)
                        * (.5f + .5f * Mathf.Clamp01(w.prey.count / 6f)) * (1 + land.snow[land.Index(w.prey.pos)]);
                    // Hungry packs spend more of the day on a second approach.
                    chance = Mathf.Clamp01(chance);
                    chance += (1 - chance) * chance * Mathf.Clamp01(1 - 2 * w.energy);
                    if (rng.Next() < chance)
                    {
                        if (w.prey.species == Species.Deer) deerPredated++;
                        wolfKills++;
                        w.meatDays = Meat(w.prey.species);
                        w.prey.count--; w.prey.fear = 1; w.prey.fearFrom = w.pos;
                    }
                }
            }
            if (w.meatDays > 0)
            {
                // Eat into reserves. Cold snow extends the five-day storage window.
                float eaten = Mathf.Min(w.meatDays, (MaxEnergy - w.energy) * w.count / DailyCost);
                w.energy += eaten * DailyCost / w.count;
                w.meatDays = Mathf.Min(w.meatDays - eaten, (land.snow[land.Index(w.pos)] > .5f ? 10f : 5f) * w.count);
                w.fastDays = 0;
                w.prey = null; w.target = w.pos;
            }
            else
            {
                longestFast = Mathf.Max(longestFast, ++w.fastDays);
                if (w.energy >= huntAt) { w.prey = null; w.target = w.pos; }
            }
            // Reserves are per wolf. Compare exposure with the same units:
            // two wolves exhausted for six days have each endured six days.
            // Count only days after the pack has exhausted its body reserves.
            if (w.energy > 0) w.starvingDays = 0;
            else
            {
                w.energy = 0;
                w.starvingDays += w.count;
            }
            const int ExposureDays = 12;
            bool starvation = w.starvingDays >= ExposureDays * w.count;
            if (starvation || w.mortalityDebt >= 1)
            {
                // Remove the lost animal's share. Once the weakest dies,
                // retain exposure among survivors and charge another twelve
                // wolf-days for the next loss if the fast continues.
                w.starvingDays -= w.starvingDays / w.count;
                if (starvation)
                {
                    w.starvingDays = Mathf.Max(0, w.starvingDays - ExposureDays);
                    wolfStarved++;
                }
                else w.mortalityDebt -= 1;
                wolfLost++; w.count--;
                if (w.count == 0) { herds.Remove(w); return; }
            }
            if (phase > .2f && phase < .2f + 1f / 365f && w.count >= 2 && w.energy > .4f)
            {
                // Only young with space to establish themselves join the pack.
                int space = Mathf.FloorToInt(territories) - Count(Species.Wolf);
                int pups = space > 0 ? Mathf.Min(space, 2 + (int)(rng.Next() * 3)) : 0;
                w.energy *= (float)w.count / (w.count + pups);
                w.count += pups; wolfBorn += pups;
            }
            if (w.count > 10)
            {
                int half = w.count / 2; w.count -= half;
                var nw = Spawn(Species.Wolf, w.pos + new Vector2(80, 0), half);
                nw.energy = w.energy;
            }
        }

        /// <summary>Walk toward today's target (cells per simulated second).</summary>
        public void Move(float dts, float day)
        {
            foreach (var h in herds)
            {
                // Follow current prey motion within the same movement budget as before.
                if (h.species == Species.Wolf && h.prey != null && h.prey.count > 0)
                    h.target = h.prey.pos;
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
