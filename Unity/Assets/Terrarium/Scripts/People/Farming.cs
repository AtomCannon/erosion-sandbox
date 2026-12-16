using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    public enum BuildingType { Longhouse, Granary, MineHead, Kiln, Smithy, Market, Monument, Boatyard }

    public sealed class Building
    {
        public BuildingType type;
        public Vector2 pos; public float yaw, lengthM;
        public Household home;
        public bool built;
        public int sub; public string material;   // monuments: what kind, and the precious metal of its image
        public readonly List<int> cells = new List<int>();
    }

    /// <summary>Work that takes many days: clearing a field, raising a house.</summary>
    public sealed class Project
    {
        public string what; public float labour; public Vector2 site;
        public Action done;
    }

    /// <summary>
    /// Farming villages. A farming band settles for good: it raises longhouses and a granary on the best
    /// dry, flat ground near water, clears fields over the best soil nearby, sows in spring, harvests in
    /// late summer, and rests worn-out fields. Every field, floor and path is written into the
    /// structure map, so the land under the village changes with it. Hands are limited: in sowing and
    /// harvest time most work the fields, the rest of the year they clear land, build, hunt, fish and
    /// gather as their forager neighbours do.
    /// </summary>
    public sealed partial class Society
    {
        public Structures st;

        // Per person: about a third of a hectare of fields, a third of it resting in any year.
        const float HaPerPerson = .32f;
        const float SowHaPerDay = .08f, ReapHaPerDay = .06f;   // hoe and sickle work, per worker-day
        const float PersonDaysPerHa = 1250;                    // emmer and barley at about 1.2 t/ha, after seed and losses

        // ---------------------------------------------------------------- where to settle
        float FarmScore(Tribe t, Band self, int i)
        {
            if (land.IsShallowWater(i) || land.slope[i] > .3f || land.MeanTempAt(i) < 4) return -99;
            int r = BlocksFor(900), G = land.G, x0 = i % G, y0 = i / G;
            float arable = 0;
            for (int y = Math.Max(0, y0 - r); y <= Math.Min(G - 1, y0 + r); y++)
                for (int x = Math.Max(0, x0 - r); x <= Math.Min(G - 1, x0 + r); x++)
                {
                    if ((x - x0) * (x - x0) + (y - y0) * (y - y0) > r * r) continue;
                    int j = y * G + x;
                    if (land.IsShallowWater(j) || land.slope[j] > .2f || land.MeanTempAt(j) < 4.5f) continue;
                    if (st != null && st.kind[st.Cell(land.Center(j))] != 0 && !OwnField(self, j)) continue;
                    arable += (.4f + .6f * Mathf.Clamp01(land.organic[j])) * (1 - .4f * (land.broad[j] + land.conifer[j])) * (1 - land.slope[j] * 3);
                }
            if (arable <= 0) return -99;
            float above = 99; for (int y = Math.Max(0, y0 - 3); y <= Math.Min(G - 1, y0 + 3); y++) for (int x = Math.Max(0, x0 - 3); x <= Math.Min(G - 1, x0 + 3); x++)
                { int j = y * G + x; if (land.IsShallowWater(j)) above = Mathf.Min(above, land.height[i] - land.height[j] - land.water[j]); }
            float flood = Mathf.Clamp01((6 - above) / 6f) * 4 + t.floods[i] * 3;   // a village lasts generations: it wants to sit well above the water
            return CampScore(t, self, i, false) * .5f + Mathf.Log(1 + arable) * 3f - flood;
        }
        /// <summary>Floodwater has taken the village: its houses and fields are left to the water and it starts
        /// again on higher ground, with whatever grain was saved.</summary>
        void Abandon(Tribe t, Band b, int day)
        {
            int here = land.Index(b.camp);
            int G = land.G, x0 = here % G, y0 = here / G, r = BlocksFor(1200);
            for (int y = Math.Max(0, y0 - r); y <= Math.Min(G - 1, y0 + r); y++)
                for (int x = Math.Max(0, x0 - r); x <= Math.Min(G - 1, x0 + r); x++)
                    t.floods[y * G + x] += Mathf.Clamp01((land.height[here] + 8 - land.height[y * G + x]) / 8f);   // this ground and anything as low
            foreach (var bl in b.buildings)
            {
                int bx = (int)bl.pos.x, by = (int)bl.pos.y;
                for (int y = by - 3; y <= by + 3; y++) for (int x = bx - 3; x <= bx + 3; x++)
                {
                    if (x < 0 || y < 0 || x >= st.N || y >= st.N) continue;
                    int j = y * st.N + x; if (st.kind[j] == (byte)Ground.Floor || st.kind[j] == (byte)Ground.Yard) st.SetKind(j, Ground.Wild);
                }
            }
            foreach (var f in b.fields) st.RemoveField(f);
            foreach (var h in b.households) h.house = null;
            foreach (var w in b.walls) if (w.kind != WallKind.None && !w.gate) ruins.Add(w);
            ruins.AddRange(b.oldWalls); b.oldWalls.Clear();
            b.buildings.Clear(); b.fields.Clear(); b.projects.Clear(); b.walls.Clear(); b.towers.Clear(); b.wetDays = 0;
            b.food *= .6f;
            string old = b.name;
            int to = FarmSite(t, b, here, BlocksFor(5000), BlocksFor(600));
            if (to < 0) to = BestCamp(t, b, here, BlocksFor(6000), BlocksFor(800));
            if (to < 0) { b.settled = false; return; }
            Settle(t, b, to, false);
            chronicle?.Invoke($"Floodwater drowned the village of the {old}; they rebuilt on higher ground as the {b.name}");
        }

        bool OwnField(Band self, int block) => self != null && st.fieldOf[st.Cell(land.Center(block))] is ushort f && f > 0 && st.fields[f]?.village == self;

        int FarmSite(Tribe t, Band self, int around, int radius, int minDist)
        {
            int G = land.G, x0 = around % G, y0 = around / G, best = -1; float bs = -1e9f;
            for (int s = 0; s < 120; s++)
            {
                float a = R() * 6.283f, r = minDist + R() * Mathf.Max(1, radius - minDist);
                int x = x0 + Mathf.RoundToInt(Mathf.Cos(a) * r), y = y0 + Mathf.RoundToInt(Mathf.Sin(a) * r);
                if (!land.Inside(x, y)) continue;
                int i = y * G + x; if (!t.known[i]) continue;
                float score = FarmScore(t, self, i);
                if (score <= -99) continue; // even the least bad flooded or frozen site is unusable
                float sc = score - r * .01f;
                if (sc > bs) { bs = sc; best = i; }
            }
            return best;
        }

        /// <summary>A band settles at a block and becomes a village. With instant, the houses and fields
        /// are already there (a village founded before the story starts).</summary>
        void Settle(Tribe t, Band b, int block, bool instant)
        {
            b.settled = true; b.moving = false;
            var oldCamp = b.camp;
            // the exact spot: the flattest dry cell near the block's middle
            Vector2 c = land.Center(block); int bestC = st.Cell(c); float bs = -1e9f;
            for (int k = 0; k < 60; k++)
            {
                var q = c + new Vector2(R() - .5f, R() - .5f) * land.Cells * 2;
                int i = st.Cell(q); if (st.Water(i) || !st.Free(i)) continue;
                float s = -st.Slope(i) * 10 - st.Woods(i) * .5f - (q - c).magnitude * .02f;
                if (s > bs) { bs = s; bestC = i; }
            }
            b.camp = st.Pos(bestC);
            b.name = BandName(t, b, land.Index(b.camp));
            if (!instant && (oldCamp - b.camp).sqrMagnitude > 400) Send(JourneyKind.Settlers, b, b, oldCamp, b.camp, 0, false, null);
            if (instant)
                foreach (var h in b.households)
                {
                    var bl = PlaceBuilding(b, BuildingType.Longhouse, h); if (bl != null) Finish(b, bl);
                    foreach (var p in h.members) p.pos = HomeOf(b, p);
                }
            if (instant)
            {
                if (b.Count > 12) { var g = PlaceBuilding(b, BuildingType.Granary, null); if (g != null) Finish(b, g); }
                foreach (var h in b.households)
                {
                    float need = HaPerPerson * h.members.Count;
                    for (int tries = 0; tries < 4 && need > .15f; tries++)
                    {
                        var f = PlanField(b, h, Mathf.Min(need, 1.2f));
                        if (f == null) continue;
                        var made = MakeField(b, f); need -= made.Ha;
                        made.stage = FieldStage.Stubble; made.fert = .65f + R() * .3f;   // worked last year, ready to sow
                    }
                }
            }
        }

        // ---------------------------------------------------------------- buildings
        Building PlaceBuilding(Band b, BuildingType type, Household h)
        {
            int len = type == BuildingType.Longhouse ? 3 : type == BuildingType.Market || type == BuildingType.Boatyard ? 2 : 1;
            int existing = b.buildings.Count;
            float r = 10 + 5 * Mathf.Sqrt(existing + 1);     // cells: the village grows outward
            if (type == BuildingType.Boatyard) r = Mathf.Max(r, 60);   // down to the shore
            if (type == BuildingType.Market) r *= 1.3f;
            Building best = null; float bs = -1e9f;
            for (int k = 0; k < (type == BuildingType.Boatyard || type == BuildingType.Market ? 160 : 90); k++)
            {
                float a = R() * 6.283f, rr = Mathf.Sqrt(R()) * r;
                var pos = b.camp + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rr;
                int ci = st.Cell(pos);
                if (st.Water(ci)) continue;
                float sl = st.Slope(ci); if (sl > .2f) continue;
                // long side along the contour, so the floor needs little digging
                float yaw = -st.Aspect(ci) + (R() < .5f ? 0 : Mathf.PI) + (R() - .5f) * .3f;
                var dir = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
                var cells = new List<int>(); bool ok = true;
                for (int s = 0; s < len && ok; s++)
                {
                    int j = st.Cell(pos + dir * (s - (len - 1) * .5f));
                    if (!st.Free(j) || st.Water(j) || reserved.Contains(j)) ok = false; else if (!cells.Contains(j)) cells.Add(j);
                }
                if (!ok) continue;
                // a little room between houses, but close to the neighbours
                float nearest = 99;
                foreach (var o in b.buildings) nearest = Mathf.Min(nearest, (o.pos - pos).magnitude);
                float sc = SpotScore(b, type, pos, ci, rr, r, nearest, existing);
                if (sc > bs) { bs = sc; best = new Building { type = type, pos = pos, yaw = yaw, home = h, lengthM = type == BuildingType.Longhouse ? 17 + R() * 5 : type == BuildingType.Market ? 18 : type == BuildingType.Boatyard ? 12 : type == BuildingType.Smithy ? 7 : type == BuildingType.Kiln ? 5.5f : 5 }; best.cells.Clear(); best.cells.AddRange(cells); }
            }
            if (best == null) return null;
            foreach (int c in best.cells) reserved.Add(c);
            b.buildings.Add(best);
            if (h != null) h.house = best;
            return best;
        }

        readonly HashSet<int> reserved = new HashSet<int>();

        void Finish(Band b, Building bl)
        {
            bl.built = true;
            foreach (int c in bl.cells) { reserved.Remove(c); st.SetKind(c, Ground.Floor); }
            // a trodden yard around it
            int x0 = (int)bl.pos.x, y0 = (int)bl.pos.y;
            for (int y = y0 - 1; y <= y0 + 1; y++)
                for (int x = x0 - 1; x <= x0 + 1; x++)
                {
                    if (x < 0 || y < 0 || x >= st.N || y >= st.N) continue;
                    int j = y * st.N + x;
                    if (st.Free(j) && !st.Water(j) && !reserved.Contains(j)) st.SetKind(j, Ground.Yard);
                }
        }

        // ---------------------------------------------------------------- fields
        /// <summary>Find ground for a new field: start from good soil near the village and spread cell by
        /// cell over ground like it, stopping at slope breaks, water, thick woods, paths and other fields.</summary>
        Field PlanField(Band b, Household h, float ha)
        {
            if (st.plan == null) return null;
            int target = Mathf.Max(40, Mathf.RoundToInt(ha * 10000 / (TerrariumSim.CellSize * TerrariumSim.CellSize)));
            float R0 = 1000f / TerrariumSim.CellSize;   // a kilometre's walk
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int seed = -1; float bs = -1e9f;
                for (int k = 0; k < 70; k++)
                {
                    float a = R() * 6.283f, rr = (.15f + .85f * Mathf.Sqrt(R())) * R0 * (.4f + .2f * attempt + .1f * b.fields.Count / Mathf.Max(1, b.households.Count));
                    var pos = b.camp + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rr;
                    int i = st.Cell(pos);
                    if (!st.Free(i) || st.Water(i) || reserved.Contains(i) || st.Slope(i) > .2f) continue;
                    float sc = st.Fert(i) * 2 - st.Slope(i) * 6 - st.Woods(i) * .8f - rr / R0 * 1.5f;
                    if (sc > bs) { bs = sc; seed = i; }
                }
                if (seed < 0) continue;
                float s0 = st.Slope(seed), f0 = st.Fert(seed); bool wooded = st.Woods(seed) > .5f;
                float maxR = Mathf.Sqrt(target) * 1.1f + 2;
                // fields run along the contour: distance across the slope counts double
                float asp = st.Aspect(seed);
                var up = new Vector2(Mathf.Cos(asp), Mathf.Sin(asp)) * (s0 > .03f ? 1 : 0);
                float Dist(int j) { var d = st.Pos(j) - st.Pos(seed); float a = Vector2.Dot(d, up); return Mathf.Sqrt(d.sqrMagnitude + 3 * a * a); }
                var cells = new List<int> { seed }; var inSet = new HashSet<int> { seed };
                var frontier = new List<int>(); var seedPos = st.Pos(seed);
                AddNeighbours(seed, frontier, inSet);
                while (cells.Count < target && frontier.Count > 0)
                {
                    int bi = 0; float bv = -1e9f;
                    for (int k = 0; k < frontier.Count; k++)
                    {
                        int j = frontier[k];
                        float v = st.Fert(j) - st.Slope(j) * 3 - Dist(j) / maxR * .8f;
                        if (v > bv) { bv = v; bi = k; }
                    }
                    int c = frontier[bi]; frontier.RemoveAt(bi);
                    if (!st.Free(c) || st.Water(c) || reserved.Contains(c)) continue;
                    if (Mathf.Abs(st.Slope(c) - s0) > .1f || st.Slope(c) > .25f) continue;     // a slope break
                    if (st.Fert(c) < f0 * .5f) continue;                                          // poor ground
                    if (!wooded && st.Woods(c) > .75f) continue;                                    // the wood's edge
                    if (Dist(c) > maxR) continue;
                    cells.Add(c); AddNeighbours(c, frontier, inSet);
                }
                if (cells.Count < target * .4f) continue;
                var f = new Field { owner = h, village = b };
                f.cells.AddRange(cells);
                Vector2 sum = Vector2.zero; float woods = 0;
                foreach (int c in cells) { sum += st.Pos(c); woods += st.Woods(c); reserved.Add(c); }
                f.centre = sum / cells.Count;
                f.furrow = st.Aspect(seed) + Mathf.PI * .5f;
                f.work = woods / cells.Count;   // stash: how wooded, for the clearing cost
                return f;
            }
            return null;
        }

        void AddNeighbours(int c, List<int> frontier, HashSet<int> inSet)
        {
            int N = st.N, x = c % N, y = c / N;
            for (int k = 0; k < 4; k++)
            {
                int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                if (nx < 0 || ny < 0 || nx >= N || ny >= N) continue;
                int j = ny * N + nx;
                if (inSet.Add(j)) frontier.Add(j);
            }
        }

        Field MakeField(Band b, Field plan)
        {
            var f = st.NewField();
            f.owner = plan.owner; f.village = b; f.centre = plan.centre; f.furrow = plan.furrow;
            f.cells.AddRange(plan.cells); f.work = 0;
            f.stage = FieldStage.Fallow; f.fert = .9f;
            foreach (int c in f.cells) { reserved.Remove(c); st.SetKind(c, Ground.Field, f.id); }
            b.fields.Add(f);
            return f;
        }

        // ---------------------------------------------------------------- the farming year
        /// <summary>Crops grow, fields are sown and reaped, and the village plans its next works.
        /// Takes the workers it needs out of the list; the rest forage as usual.</summary>
        void VillageDay(Tribe t, Band b, List<Person> workers, int day, float phase)
        {
            bool spring = phase > .02f && phase < .3f;
            // the year turns: decide which fields to sow and which to rest
            if (phase >= .02f && phase < .02f + 1.5f / 365f && day - b.yearTurned > 200)
            {
                b.yearTurned = day;
                // Aim to reach the harvest after this one, allowing a month of
                // delay. Carry-over grain can spare both soil and sowing labor.
                float daily = 0;
                foreach (var p in b.People()) daily += p.Need;
                float sowBudget = StoredRations(daily, (1 + .66f - phase) * 365 + 30) - b.food;
                foreach (var f in b.fields)
                {
                    if (f.fert < .5f || sowBudget <= 0)
                    {
                        f.stage = FieldStage.Fallow; f.work = -1;
                        continue;
                    }
                    sowBudget -= f.Ha * f.fert * f.health * PersonDaysPerHa;
                    f.work = 0;
                    if (f.stage == FieldStage.Fallow || f.stage == FieldStage.Stubble || f.stage == FieldStage.Ripe)
                        f.stage = FieldStage.Stubble;
                }
            }
            // crops grow with warmth and are set back by frost and drought
            foreach (var f in b.fields)
            {
                int fb = land.Index(f.centre);
                float tf = land.TempAt(fb);
                if (f.stage == FieldStage.Growing)
                {
                    float rate = Mathf.Clamp01((tf - 3) / 12f) / 95f * (1 - .45f * Mathf.Clamp01(sim.Climate.dryYear));
                    if (land.snow[fb] > .3f) rate = 0;
                    f.growth = Mathf.Min(1, f.growth + rate);
                    if (tf < -1.5f && f.growth > .15f && f.growth < .9f) f.health *= .97f;       // a late frost
                    if (f.growth >= 1) { f.stage = FieldStage.Ripe; f.work = 0; }
                }
                else if (f.stage == FieldStage.Fallow) f.fert = Mathf.Min(1, f.fert + .15f / 365f);
                else f.fert = Mathf.Min(1, f.fert + .02f / 365f);
                if (f.stage == FieldStage.Ripe && phase > .82f)
                {
                    f.stage = FieldStage.Stubble; f.work = -1;
                    chronicle?.Invoke($"Snow came before the {b.name} had their harvest in; a field was lost");
                }
            }
            // --- field work: sowing in spring, reaping when the crop is ripe
            var sowing = new List<Field>(); var reaping = new List<Field>();
            foreach (var f in b.fields)
            {
                if (spring && f.work >= 0 && (f.stage == FieldStage.Stubble || f.stage == FieldStage.Ploughed)) sowing.Add(f);
                if (f.stage == FieldStage.Ripe) reaping.Add(f);
            }
            if (sowing.Count + reaping.Count > 0)
            {
                int take = Mathf.CeilToInt(workers.Count * .85f);
                for (int k = 0; k < take && workers.Count > 0; k++)
                {
                    bool reap = reaping.Count > 0;
                    var list = reap ? reaping : sowing; if (list.Count == 0) break;
                    var f = list[k % list.Count];
                    var p = workers[workers.Count - 1]; workers.RemoveAt(workers.Count - 1);
                    float kk = (.5f + p.skill) * (p.age < 14 ? .5f : 1) * (.35f + .65f * p.health);
                    p.work = Work.Farm; p.site = st.Pos(f.cells[(int)(R() * f.cells.Count)]);
                    WalkTo(b, p, HomeOf(b, p), p.site, .15f);
                    if (reap)
                    {
                        f.work += ReapHaPerDay * kk / Mathf.Max(.05f, f.Ha);
                        if (f.work >= 1)
                        {
                            float yield = f.Ha * PersonDaysPerHa * f.fert * f.health * (1 - .4f * Mathf.Clamp01(sim.Climate.dryYear)) * (1 + (ToolFactor(b) - 1) * .6f);   // metal sickles and hoes help a little
                            b.food += yield; b.harvest += yield; grainFood += yield;
                            f.stage = FieldStage.Stubble; f.work = -1; f.growth = 0; f.cropYears++;
                            f.fert = Mathf.Max(0, f.fert - .09f); f.health = 1;
                            reaping.Remove(f);
                        }
                    }
                    else
                    {
                        f.stage = FieldStage.Ploughed;
                        f.work += SowHaPerDay * kk / Mathf.Max(.05f, f.Ha);
                        if (f.work >= 1) { f.stage = FieldStage.Growing; f.growth = 0; f.work = -1; sowing.Remove(f); }
                    }
                }
            }
            else if (b.projects.Count > 0 && b.food > b.Count * 10)
            {
                // --- the slack season: clearing and building
                float tfB = ToolFactor(b);
                // Prioritize field clearing at new or poorly provisioned villages.
                bool scarce = b.food < b.Count * 365f / 4;
                int index = b.fields.Count == 0 || scarce ? b.projects.FindIndex(project => project.what == "field") : 0;
                if (index < 0) index = 0;
                var pr = b.projects[index];
                int take = Mathf.CeilToInt(workers.Count * .4f);
                // Under pressure prioritize food work and field clearing.
                // Keep most hands gathering while reserves are below one season.
                if (scarce)
                    take = Mathf.Min(take, pr.what == "field" ? Mathf.Max(1, workers.Count / 6) : 0);
                for (int k = 0; k < take && workers.Count > 0 && pr.labour > 0; k++)
                {
                    int adult = workers.FindLastIndex(worker => worker.age >= 14);
                    if (adult < 0) break;
                    var p = workers[adult];
                    workers.RemoveAt(adult);
                    p.work = Work.Build; p.site = pr.site + Jitter() * .6f;
                    pr.labour -= (.5f + p.skill) * (.35f + .65f * p.health) * tfB;
                }
                if (pr.labour <= 0) { b.projects.RemoveAt(index); pr.done(); }
            }
            if (phase > .66f && phase < .66f + 1.5f / 365f && day - b.harvestYear > 200)
            {
                b.harvestYear = day;
                if (b.harvest > 0) chronicle?.Invoke($"The {b.name} brought in {b.harvest / 365f:F0} people's bread for a year from {FieldHa(b):F1} ha");
                b.harvest = 0;
            }
            if (day % 10 == 0) PlanVillage(t, b, day);
            if (day % 20 == 7) PlanDefence(t, b, day);
            if (day % 30 == 13) PlanBridge(t, b);
            if (day % 30 == 23) PlanWorkshops(t, b);
            if (day % 30 == 27) { PlanRoads(t, b); PlanBoatyard(t, b); }
            if (day % 30 == 3) PlanMonument(t, b, day);
        }

        float FieldHa(Band b) { float a = 0; foreach (var f in b.fields) a += f.Ha; return a; }

        Vector2 HomeOf(Band b, Person p) => p.home?.house != null && p.home.house.built ? p.home.house.pos : b.camp + p.jitter;

        /// <summary>What the village should build or clear next.</summary>
        void PlanVillage(Tribe t, Band b, int day)
        {
            if (st.plan == null) return;
            bool hasProject(string w) { foreach (var p in b.projects) if (p.what == w) return true; return false; }
            // a roof for every family
            foreach (var h in b.households)
            {
                if (h.house != null || hasProject("house")) continue;
                var bl = PlaceBuilding(b, BuildingType.Longhouse, h);
                if (bl == null) break;
                b.projects.Add(new Project { what = "house", labour = 70, site = bl.pos, done = () => { Finish(b, bl); } });
                break;
            }
            // a granary once there is grain worth keeping
            bool hasGranary = false; foreach (var bl in b.buildings) if (bl.type == BuildingType.Granary) hasGranary = true;
            if (!hasGranary && b.Count > 12 && !hasProject("granary"))
            {
                var g = PlaceBuilding(b, BuildingType.Granary, null);
                if (g != null) b.projects.Add(new Project { what = "granary", labour = 30, site = g.pos, done = () => { Finish(b, g); } });
            }
            // Plan next year's grain in rations. Resting land, depleted fields and
            // failed crops cannot be counted as full-yield hectares. Use the same
            // storage loss as Eat and retain the normal clearing and labor costs.
            float daily = 0;
            foreach (var p in b.People()) daily += p.Need;
            float demand = StoredRations(daily, 365);
            float supply = Mathf.Max(0, b.food - demand);
            foreach (var f in b.fields)
            {
                bool planted = f.stage == FieldStage.Growing || f.stage == FieldStage.Ripe;
                float fertility = f.fert - (planted ? .09f : 0);
                if (fertility >= .5f) supply += f.Ha * fertility * PersonDaysPerHa;
            }
            if (supply < demand && !hasProject("field"))
            {
                Household owner = null; float least = 1e9f;
                foreach (var h in b.households) { float a = 0; foreach (var f in b.fields) if (f.owner == h) a += f.Ha; a /= Mathf.Max(1, h.members.Count); if (a < least) { least = a; owner = h; } }
                var plan = PlanField(b, owner, Mathf.Clamp((demand - supply) / (.9f * PersonDaysPerHa), .4f, 1.2f));
                if (plan != null)
                {
                    float labour = plan.Ha * (8 + 60 * plan.work);   // felling and burning off the wood takes longest
                    b.projects.Add(new Project { what = "field", labour = labour, site = plan.centre, done = () => { var f = MakeField(b, plan); if (sim.LifePhase < .25f) f.stage = FieldStage.Stubble; } });
                }
            }
            // a daughter village when this one is crowded or has no more good land near
            if (b.Count > DaughterAt(t, b) && b.households.Count >= 8 && day - b.campSince > 365)
            {
                int to = FarmSite(t, b, land.Index(b.camp), BlocksFor(6000), BlocksFor(2500));
                if (to >= 0)
                {
                    var nb = new Band { tribe = t, campSince = day, founded = day };
                    int half = b.households.Count / 2;
                    for (int k = 0; k < half; k++)
                    {
                        var h = b.households[b.households.Count - 1]; b.households.RemoveAt(b.households.Count - 1);
                        if (h.house != null) h.house.home = null; h.house = null;
                        nb.households.Add(h);
                    }
                    float share = b.food * half / (b.households.Count + half); b.food -= share; nb.food = share;
                    for (int g = 0; g < GoodCount; g++) { float s2 = b.goods[g] * half / (b.households.Count + half); b.goods[g] -= s2; nb.goods[g] += s2; }
                    // fields of the families who left go to those who stayed
                    foreach (var f in b.fields) if (!b.households.Contains(f.owner)) f.owner = b.households[(int)(R() * b.households.Count)];
                    t.bands.Add(nb);
                    nb.camp = b.camp;
                    Settle(t, nb, to, false);
                    chronicle?.Invoke($"{nb.Count} people of the {b.name} left to found a new village, {nb.name}");
                    Hist(t, $"People of the {b.name} founded a new village, {nb.name}");
                }
            }
        }

        /// <summary>Foragers who live near farmers may take up farming themselves.</summary>
        void SpreadFarming(int day)
        {
            foreach (var t in tribes)
            {
                if (t.farming) continue;
                bool near = false;
                foreach (var b in t.bands)
                    foreach (var o in AllBands)
                        if (o.settled && o.tribe != t && (Vector2.Distance(o.camp, b.camp) * TerrariumSim.CellSize < 4000 || Rel(t, o.tribe).trading)) near = true;
                if (!near) continue;
                float p = .3f * (.4f + t.T(Trait.Curiosity)) * (1.3f - t.T(Trait.Tradition));
                if (R() < p)
                {
                    t.farming = true; t.era = "Early farmers";
                    Hist(t, "They learned to sow grain from farming neighbours");
                    chronicle?.Invoke($"The {t.name} have learned to sow grain from their farming neighbours");
                }
            }
        }
    }
}
