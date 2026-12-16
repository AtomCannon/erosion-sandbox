using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>Know-how. A people knows a technique only while someone alive knows it.</summary>
    [Flags] public enum Tech { None = 0, Pottery = 1, Mining = 2, Charcoal = 4, Copper = 8, Bronze = 16, Iron = 32, Masonry = 64, Boats = 128 }

    public enum Good { Flint, Pots, Charcoal, Coal, CopperOre, TinOre, IronOre, Gold, Copper, Bronze, Iron, CopperTools, BronzeTools, IronTools }

    public enum FindState { Seen, Confirmed, Barren, WorkedOut }

    /// <summary>Something a people has found, or looked for and not found, at a land block.</summary>
    public sealed class Find
    {
        public int block, ore;             // ore as in the engine: 1 flint, 2 coal, 3 iron, 4 copper, 5 tin, 6 gold
        public float rich;                 // how rich they think it is (a guess until mined)
        public bool placer;                // gold specks in stream gravel, a clue to a vein upstream
        public FindState state; public int day;
        public Mine mine;
    }

    public sealed class Mine
    {
        public Band band; public Find find; public int block, ore;
        public Vector2 cell, spoil;        // the pit, and where its spoil is heaped
        public float depth, pending, mined; public int poorDays, wetDays;
        public bool done; public Building head;
    }

    /// <summary>A pit or a heap for the engine: the ground is really cut and piled.</summary>
    public struct Dig { public Vector2 cell; public float radius, metres; public int mode, mat; }

    /// <summary>
    /// Prospecting, mining and crafts. People never read the ore map: they notice what lies bare while
    /// they work, reason from clues (veins cluster, gold in gravel came from upstream, rock contacts
    /// are promising), dig test pits that reveal what is really there, and open mines that cut into the
    /// engine's rock layers until the ore runs out. Potters, charcoal burners, smelters and smiths turn
    /// clay, wood and ore into pots and metal tools, and good tools make every kind of work go further.
    /// </summary>
    public sealed partial class Society
    {
        public readonly List<Dig> digs = new List<Dig>();
        public static readonly string[] OreNames = { "", "flint", "coal", "iron ore", "copper ore", "tin ore", "gold" };
        static readonly Good[] OreGood = { Good.Flint, Good.Flint, Good.Coal, Good.IronOre, Good.CopperOre, Good.TinOre, Good.Gold };
        public static readonly int GoodCount = Enum.GetValues(typeof(Good)).Length;

        public static string TechName(Tech t) => t switch
        {
            Tech.Pottery => "pottery", Tech.Mining => "mining", Tech.Charcoal => "charcoal burning", Tech.Copper => "copper smelting",
            Tech.Bronze => "bronze casting", Tech.Iron => "iron smelting", Tech.Masonry => "masonry", Tech.Boats => "boat building", _ => "?"
        };

        public static string EraOf(Tribe t) => (t.techs & Tech.Iron) != 0 ? "Iron Age" : (t.techs & Tech.Bronze) != 0 ? "Bronze Age"
            : (t.techs & Tech.Copper) != 0 ? "Copper Age" : t.farming ? "Early farmers" : "Foragers";

        /// <summary>How much further work goes with the tools the band has: stone 1, copper +10%, bronze +20%, iron +35%.</summary>
        public float ToolFactor(Band b)
        {
            int workers = 0; foreach (var p in b.People()) if (p.Worker) workers++;
            if (workers == 0) return 1;
            float left = workers, f = 0;
            float[] tier = { b.goods[(int)Good.IronTools], b.goods[(int)Good.BronzeTools], b.goods[(int)Good.CopperTools] };
            float[] gain = { .35f, .2f, .1f };
            for (int k = 0; k < 3 && left > 0; k++) { float use = Mathf.Min(left, tier[k]); f += use * gain[k]; left -= use; }
            return 1 + f / workers;
        }

        // ---------------------------------------------------------------- noticing and prospecting
        /// <summary>Anyone out working may notice ore lying bare, or gold glinting in a stream.</summary>
        void Notice(Tribe t, Band b, List<Person> workers, int day)
        {
            foreach (var p in workers)
            {
                if (p.work == Work.Camp || p.work == Work.Craft) continue;
                int i = land.Index(p.site);
                if (t.finds.ContainsKey(i)) continue;
                float eye = (.5f + p.skill) * (.6f + t.T(Trait.Curiosity));
                if (land.ore[i] > 0 && land.bare[i] > .3f && R() < .006f * eye)
                {
                    var f = new Find { block = i, ore = land.ore[i], rich = land.oreRich[i] * (.7f + .6f * R()), state = FindState.Confirmed, day = day };
                    t.finds[i] = f;
                    if (!News(t, f.ore, f.rich)) continue;
                    string what = land.ore[i] switch { 1 => "flint nodules weathering out of the chalk", 2 => "a black seam that burns", 3 => "rusty red stone", 4 => "green stains on the rocks", 5 => "heavy dark pebbles", _ => "a glint of gold in a quartz vein" };
                    Say($"{WhoNoticed(p)} of the {b.name} noticed {what} near {Names.Place(land, i).ToLowerInvariant()}", land.Center(i));
                }
                else if (land.placer[i] > .02f && (p.work == Work.Fish || p.work == Work.Gather) && R() < .004f * eye)
                {
                    t.finds[i] = new Find { block = i, ore = 6, rich = land.placer[i], placer = true, state = FindState.Seen, day = day };
                    if (News(t, 7, 0)) chronicle?.Invoke($"{WhoNoticed(p)} of the {b.name} saw specks of gold in the gravel of the stream; it must come from somewhere upstream");
                }
            }
        }

        static string WhoNoticed(Person p) => p.work switch { Work.Hunt => "A hunter", Work.Fish => "A fisher", Work.Farm => "A farmer", Work.Wood => "A woodcutter", _ => "A forager" };

        /// <summary>Where a prospector would dig next, from what the people believe, not from what is there.</summary>
        int ChooseProspect(Tribe t, Band b)
        {
            int G = land.G, here = land.Index(b.camp), x0 = here % G, y0 = here / G, best = -1; float bs = -1e9f;
            int r = BlocksFor(4000 + 3000 * t.T(Trait.Curiosity));
            for (int s = 0; s < 60; s++)
            {
                float a = R() * 6.283f, rr = R() * r;
                int x = x0 + Mathf.RoundToInt(Mathf.Cos(a) * rr), y = y0 + Mathf.RoundToInt(Mathf.Sin(a) * rr);
                if (!land.Inside(x, y)) continue;
                int i = y * G + x;
                if (!t.known[i] || t.finds.ContainsKey(i) || land.IsShallowWater(i)) continue;
                float sc = R() * .5f - rr * land.BlockM / 1000f * .08f;
                foreach (var f in t.finds.Values)
                {
                    float d = Vector2.Distance(land.Center(i), land.Center(f.block)) * TerrariumSim.CellSize / 1000f;
                    if (d > 5) continue;
                    if (f.state == FindState.Barren) { if (d < .5f) sc -= .6f; continue; }
                    if (f.placer) { if (land.height[i] > land.height[f.block] + 15) sc += .9f * Mathf.Exp(-d / 2.5f); }   // the gold came down the stream
                    else sc += Mathf.Exp(-d / .8f);                                                                       // veins come in clusters
                }
                // rock contacts and bare, rocky slopes look promising to anyone who has looked before
                int kinds = 0, seenMask = 0;
                for (int k = 0; k < 4; k++)
                {
                    int nx = Mathf.Clamp(x + (k == 0 ? 3 : k == 1 ? -3 : 0), 0, G - 1), ny = Mathf.Clamp(y + (k == 2 ? 3 : k == 3 ? -3 : 0), 0, G - 1);
                    int bit = 1 << land.rock[ny * G + nx]; if ((seenMask & bit) == 0) { seenMask |= bit; kinds++; }
                }
                sc += (kinds - 1) * .35f + Mathf.Clamp01(land.slope[i] * 4) * .2f + land.bare[i] * .3f;
                if (sc > bs) { bs = sc; best = i; }
            }
            return best;
        }

        void TestPit(Tribe t, Band b, Person p, int i, int day)
        {
            bool hit = land.ore[i] > 0 && land.oreRich[i] > .05f;
            var f = new Find { block = i, ore = hit ? land.ore[i] : 0, rich = hit ? land.oreRich[i] * (.8f + .4f * R()) : 0, state = hit ? FindState.Confirmed : FindState.Barren, day = day };
            t.finds[i] = f;
            var c = p.site;
            digs.Add(new Dig { cell = c, radius = 1.3f, metres = .8f, mode = 1 });
            digs.Add(new Dig { cell = c + new Vector2(2.2f, .8f), radius = 1.2f, metres = .45f, mode = 0, mat = 2 });
            if (hit && News(t, f.ore, f.rich)) Say($"A test pit of the {b.name} struck {OreNames[f.ore]} near {Names.Place(land, i).ToLowerInvariant()}", land.Center(i));
        }

        /// <summary>Worth telling: the first find of an ore, or an unusually rich one.</summary>
        bool News(Tribe t, int ore, float rich)
        {
            int bit = 1 << ore;
            if ((t.oreNews & bit) == 0) { t.oreNews |= bit; return true; }
            return rich > .8f && ore >= 3 && R() < .3f;
        }

        /// <summary>How much of an ore the band wants in store before it digs more.</summary>
        float Want(Tribe t, Band b, int ore) => ore switch
        {
            1 => b.Count * 2f,                                                      // flint for blades and sickles
            4 => (t.techs & Tech.Copper) != 0 ? 40 : 12,
            5 => (t.techs & Tech.Copper) != 0 ? 15 : 2,
            3 => (t.techs & Tech.Bronze) != 0 ? 40 : 4,
            2 => (t.techs & Tech.Copper) != 0 ? 30 : 0,
            _ => 20
        };

        // ---------------------------------------------------------------- mines
        float OreValue(Tribe t, Band b, int ore)
        {
            bool metal = (t.techs & Tech.Copper) != 0;
            switch (ore)
            {
                case 1: return metal ? .2f : .7f;                                      // flint, until metal does better
                case 4: return 1f;                                                     // copper: wanted even before anyone can smelt it, for its colour
                case 5: return (t.techs & Tech.Copper) != 0 ? .9f : .15f;
                case 3: return (t.techs & Tech.Bronze) != 0 ? .85f : .1f;
                case 6: return (t.techs & Tech.Mining) != 0 ? .6f : 0;
                case 2: return (t.techs & Tech.Copper) != 0 ? .4f : 0;
            }
            return 0;
        }

        void PlanMine(Tribe t, Band b)
        {
            if (!b.settled) return;
            int active = 0; foreach (var m in b.mines) if (!m.done) active++;
            if (active >= 1 + b.Count / 40) return;
            foreach (var pr in b.projects) if (pr.what == "mine") return;
            Find best = null; float bs = .15f;
            foreach (var f in t.finds.Values)
            {
                if (f.state != FindState.Confirmed || f.mine != null || f.ore == 0) continue;
                if (f.ore != 1 && (t.techs & Tech.Mining) == 0) continue;            // flint can be dug from a pit; real ore needs miners
                float km = Vector2.Distance(land.Center(f.block), b.camp) * TerrariumSim.CellSize / 1000f;
                if (km > 6) continue;
                float sc = OreValue(t, b, f.ore) * (.4f + f.rich) - km * .06f;
                bool have = false; foreach (var m in b.mines) if (!m.done && m.ore == f.ore) have = true;
                if (have) sc *= .3f;
                if (b.goods[(int)OreGood[f.ore]] >= Want(t, b, f.ore)) continue;
                if (sc > bs) { bs = sc; best = f; }
            }
            if (best == null) return;
            var find = best; var site = land.Center(best.block) + new Vector2(R() - .5f, R() - .5f) * land.Cells * .5f;
            b.projects.Add(new Project { what = "mine", labour = 20 + 25 * (1 - t.T(Trait.Industry)), site = site, done = () =>
            {
                var m = new Mine { band = b, find = find, block = find.block, ore = find.ore, cell = site, spoil = site + new Vector2(R() - .5f, R() - .5f).normalized * 4.5f };
                m.head = new Building { type = BuildingType.MineHead, pos = site - (m.spoil - site).normalized * 3.4f, yaw = R() * 6.283f, lengthM = 6, built = true };   // on the rim, across from the spoil
                b.buildings.Add(m.head);
                find.mine = m; b.mines.Add(m);
                Say($"The {b.name} opened a {(m.ore == 1 ? "flint pit" : OreNames[m.ore] + " mine")} near {Names.Place(land, m.block).ToLowerInvariant()}", m.cell);
            } });
        }

        void WorkMine(Band b, Mine m, List<Person> miners)
        {
            if (miners.Count == 0) return;
            bool same = land.ore[m.block] == m.ore;
            float rich = same ? land.oreRich[m.block] : 0, tf = ToolFactor(b), got = 0;
            foreach (var p in miners) got += .6f * rich * (.5f + p.skill) * tf * (.35f + .65f * p.health);
            b.goods[(int)OreGood[m.ore]] += got; m.mined += got;
            m.pending += .014f * miners.Count * tf;   // a crew sinks a shaft a few metres a season
            if (m.pending >= .5f)
            {
                digs.Add(new Dig { cell = m.cell, radius = 2.6f, metres = m.pending, mode = 1 });
                digs.Add(new Dig { cell = m.spoil, radius = 2.2f, metres = m.pending * .55f, mode = 0, mat = 2 });
                m.depth += m.pending; m.pending = 0;
            }
            m.poorDays = rich < .04f ? m.poorDays + 1 : 0;
            // a deep pit fills with rain and ground water; bailing keeps up only so long
            m.wetDays = m.depth > 3 && land.water[m.block] > .2f ? m.wetDays + 1 : Mathf.Max(0, m.wetDays - 1);
            if (m.wetDays > 25)
            {
                m.done = true; m.find.state = FindState.WorkedOut;
                Say($"The {b.name}'s {OreNames[m.ore]} {(m.ore == 1 ? "pit" : "mine")} flooded and was left", m.cell);
                return;
            }
            float maxDepth = m.ore == 1 && (b.tribe.techs & Tech.Mining) == 0 ? 12 : 30;   // without propped shafts a pit stops at about 40 ft
            if (m.poorDays > 30 || m.depth > maxDepth)
            {
                m.done = true; m.find.state = FindState.WorkedOut;
                Say(m.depth > maxDepth ? $"The {b.name}'s {OreNames[m.ore]} mine is too deep to drain and has been left" : $"The {b.name}'s {OreNames[m.ore]} mine is worked out", m.cell);
            }
        }

        // ---------------------------------------------------------------- the working day
        /// <summary>Takes the hands for prospecting, mining and crafts from today's workers, before food work.</summary>
        void Industry(Tribe t, Band b, List<Person> workers, int day, float phase)
        {
            if (workers.Count == 0) return;
            float need = 0; foreach (var p in b.People()) need += p.Need;
            float days = need > 0 ? b.food / need : 99;
            bool busy = b.settled && ((phase > .02f && phase < .3f) || (phase > .5f && phase < .68f));
            int spare = days > 60 ? Mathf.Max(1, Mathf.FloorToInt(workers.Count * (busy ? .1f : .3f))) : days > 20 ? 1 : 0;
            Person Take(Work w, Vector2 site)
            {
                if (spare <= 0 || workers.Count == 0) return null;
                int adult = workers.FindLastIndex(worker => worker.age >= 14);
                if (adult < 0) return null;
                var p = workers[adult];
                workers.RemoveAt(adult); spare--;
                p.work = w; p.site = site; return p;
            }

            // a prospector goes out on promising days
            int unworked = 0; foreach (var f in t.finds.Values) if (f.state == FindState.Confirmed && f.mine == null) unworked++;
            if (day % 6 == 0 && days > 30 && R() < (.15f + .4f * t.T(Trait.Curiosity)) / (1 + unworked * .25f))
            {
                int target = ChooseProspect(t, b);
                if (target >= 0)
                {
                    var p = Take(Work.Prospect, land.Center(target) + new Vector2(R() - .5f, R() - .5f) * land.Cells * .6f);
                    if (p != null) TestPit(t, b, p, target, day);
                }
            }
            if (!b.settled) return;
            if (day % 15 == 3) PlanMine(t, b);
            var g = b.goods; float tf = ToolFactor(b);
            Vector2 home = b.camp;
            // potter: jars keep the grain dry and the mice out
            if ((t.techs & Tech.Pottery) != 0 && ClayNear(b) && g[(int)Good.Pots] < b.Count * 1.5f)
            {
                var kiln = Workshop(b, BuildingType.Kiln);   // a proper kiln fires hotter and loses fewer pots
                var p = Take(Work.Craft, kiln != null ? kiln.pos + Jitter() * .3f : home + Jitter());
                if (p != null) g[(int)Good.Pots] += .4f * (.5f + p.skill) * tf * (kiln != null ? 1.6f : 1);
            }
            float ore = g[(int)Good.CopperOre] + g[(int)Good.TinOre] + g[(int)Good.IronOre];
            // charcoal burner: a stack of wood smouldering under turf for days
            if ((t.techs & Tech.Charcoal) != 0 && ore > 1 && g[(int)Good.Charcoal] < 20)
            {
                var p = Take(Work.Wood, b.camp + Jitter() * 22);
                if (p != null) { g[(int)Good.Charcoal] += 1.2f * (.5f + p.skill) * tf; st?.Walk(b.camp, p.site, .05f); }
            }
            float fuel = g[(int)Good.Charcoal] + g[(int)Good.Coal];
            // smelter
            int hands = 0; foreach (var q in b.People()) if (q.Worker) hands++;
            var smithy = Workshop(b, BuildingType.Smithy);
            float metalStock = g[(int)Good.Copper] + g[(int)Good.Bronze] + g[(int)Good.Iron];
            if ((t.techs & Tech.Copper) != 0 && fuel >= 1 && ore >= 1 && metalStock < 12 + hands * .6f)   // smelt what the smiths and traders can use
            {
                var p = Take(Work.Craft, smithy != null ? smithy.pos + Jitter() * .4f : home + Jitter() * 1.5f);
                if (p != null)
                {
                    float burn = 0;
                    if ((t.techs & Tech.Iron) != 0 && g[(int)Good.IronOre] >= 2 && fuel >= 3) { g[(int)Good.IronOre] -= 2; g[(int)Good.Iron] += .5f; burn = 3; }
                    else if (g[(int)Good.CopperOre] >= 1) { float o = Mathf.Min(2, g[(int)Good.CopperOre]); g[(int)Good.CopperOre] -= o; g[(int)Good.Copper] += o * .45f; burn = o; }
                    if ((t.techs & Tech.Bronze) != 0 && g[(int)Good.Copper] >= .9f && g[(int)Good.TinOre] >= .5f) { g[(int)Good.Copper] -= .9f; g[(int)Good.TinOre] -= .5f; g[(int)Good.Bronze] += 1; }
                    float fc = Mathf.Min(burn, g[(int)Good.Charcoal]); g[(int)Good.Charcoal] -= fc; g[(int)Good.Coal] = Mathf.Max(0, g[(int)Good.Coal] - (burn - fc));
                }
            }
            // smith: metal into tools for the hands that have none
            float tools = g[(int)Good.CopperTools] + g[(int)Good.BronzeTools] + g[(int)Good.IronTools];
            Good metal = g[(int)Good.Iron] >= 1 ? Good.Iron : g[(int)Good.Bronze] >= 1 ? Good.Bronze : g[(int)Good.Copper] >= 1 ? Good.Copper : Good.Flint;
            if (metal != Good.Flint && tools < hands * 1.1f)
            {
                var p = Take(Work.Craft, smithy != null ? smithy.pos + Jitter() * .4f : home + Jitter());
                if (p != null)
                {
                    g[(int)metal] -= 1;
                    g[(int)(metal == Good.Iron ? Good.IronTools : metal == Good.Bronze ? Good.BronzeTools : Good.CopperTools)] += 2.5f * (.6f + p.skill) * (smithy != null ? 1.4f : 1);
                }
            }
            // miners, for the ores still wanted
            foreach (var m in b.mines)
            {
                if (m.done || g[(int)OreGood[m.ore]] >= Want(t, b, m.ore)) continue;
                var crew = new List<Person>();
                for (int k = 0; k < 3; k++) { var p = Take(Work.Mine, m.cell + new Vector2(R() - .5f, R() - .5f) * 3); if (p != null) crew.Add(p); }
                WorkMine(b, m, crew);
            }
            // flint is used up as blades break; tools wear out and break, about 40% a year
            g[(int)Good.Flint] = Mathf.Max(0, g[(int)Good.Flint] - b.Count * .004f);
            g[(int)Good.CopperTools] *= .9985f; g[(int)Good.BronzeTools] *= .9987f; g[(int)Good.IronTools] *= .999f;
        }

        bool ClayNear(Band b)
        {
            if (b.clayCheck > 0 && today - b.clayCheck < 120) return b.clayNear;
            b.clayCheck = Mathf.Max(1, today);
            int G = land.G, c = land.Index(b.camp), cx = c % G, cy = c / G, r = BlocksFor(1500);
            b.clayNear = false;
            for (int y = Math.Max(0, cy - r); y <= Math.Min(G - 1, cy + r) && !b.clayNear; y++)
                for (int x = Math.Max(0, cx - r); x <= Math.Min(G - 1, cx + r); x++)
                    if (land.mat[y * G + x] == 1 || land.mat[y * G + x] == 4) { b.clayNear = true; break; }
            return b.clayNear;
        }

        // ---------------------------------------------------------------- know-how
        /// <summary>Daily: what each people knows, from the living.</summary>
        void UpdateKnowledge()
        {
            foreach (var t in tribes)
            {
                Tech k = Tech.None;
                foreach (var b in t.bands) foreach (var p in b.People()) k |= p.knows;
                if ((t.techs & ~k) != 0)
                    for (int bit = 1; bit <= (int)Tech.Boats; bit <<= 1)
                        if (((int)t.techs & bit) != 0 && ((int)k & bit) == 0) chronicle?.Invoke($"No one left among the {t.name} knows {TechName((Tech)bit)}; the craft is lost");
                t.techs = k;
                t.era = EraOf(t);
            }
        }

        /// <summary>Once a year: someone working near the right materials may work out a new technique.</summary>
        void Discover(Tribe t)
        {
            float cur = .5f + t.T(Trait.Curiosity), trad = 1.25f - t.T(Trait.Tradition);
            foreach (var b in t.bands)
            {
                if (b.Count == 0) continue;
                var g = b.goods;
                bool anyMetalFind = false, anyFind = false; foreach (var f in t.finds.Values) if (f.state == FindState.Confirmed) { anyFind = true; if (f.ore >= 3) anyMetalFind = true; }
                Try(t, b, Tech.Pottery, b.settled && ClayNear(b), .35f * cur * trad);
                Try(t, b, Tech.Mining, b.settled && anyFind && anyMetalFind, .4f * (.5f + t.T(Trait.Industry)) * trad);
                Try(t, b, Tech.Charcoal, (t.techs & Tech.Pottery) != 0 && b.settled, .3f * cur);
                Try(t, b, Tech.Copper, (t.techs & (Tech.Pottery | Tech.Charcoal)) == (Tech.Pottery | Tech.Charcoal) && g[(int)Good.CopperOre] > 1, .5f * cur * trad);
                Try(t, b, Tech.Bronze, (t.techs & Tech.Copper) != 0 && g[(int)Good.TinOre] > .5f, .3f * cur * trad);
                Try(t, b, Tech.Iron, (t.techs & Tech.Bronze) != 0 && g[(int)Good.IronOre] > 2, .12f * cur * trad);
                bool stone = false; int c = land.Index(b.camp); for (int k = 0; k < 9 && !stone; k++) { int j = Mathf.Clamp(c + (k % 3 - 1) * 4 + (k / 3 - 1) * 4 * land.G, 0, land.rock.Length - 1); if (land.bare[j] > .5f) stone = true; }
                Try(t, b, Tech.Masonry, (t.techs & Tech.Copper) != 0 && stone && b.settled, .1f * (.5f + t.T(Trait.Industry)));
                Try(t, b, Tech.Boats, land.waterDist[c] < 2 && t.T(Trait.Seafaring) > .4f, .08f * t.T(Trait.Seafaring));
            }
        }

        void Try(Tribe t, Band b, Tech tech, bool possible, float p)
        {
            if (!possible || (t.techs & tech) != 0 || R() > p) return;
            Person who = null; foreach (var q in b.People()) if (q.age >= 16 && !q.Elder && (who == null || q.skill > who.skill)) who = q;
            if (who == null) return;
            foreach (var q in who.home.members) if (q.age >= 12) q.knows |= tech;    // a household works together
            t.techs |= tech; t.era = EraOf(t);
            Hist(t, $"Worked out {TechName(tech)} for themselves, at {b.name}");
            chronicle?.Invoke(tech switch
            {
                Tech.Pottery => $"Women of the {b.name} have learned to fire clay into pots",
                Tech.Mining => $"The {b.name} have learned to sink shafts and prop them with timber",
                Tech.Charcoal => $"The {b.name} have learned to burn charcoal under turf",
                Tech.Copper => $"In a hot kiln of the {b.name}, green stone melted into copper",
                Tech.Bronze => $"Smiths of the {b.name} have mixed tin into copper: bronze",
                Tech.Iron => $"Smiths of the {b.name} have smelted iron from red stone",
                Tech.Masonry => $"The {b.name} have learned to dress and lay stone",
                _ => $"The {b.name} have learned to build boats"
            });
        }

        /// <summary>Children learn their household's crafts; a trade partner may pick one up.</summary>
        void Teach(Person child)
        {
            child.taught = true;
            if (child.home == null) return;
            foreach (var a in child.home.members) if (a != child && a.age >= 16) child.knows |= a.knows;
        }

        void LearnFrom(Band learner, Tribe from)
        {
            Tech missing = from.techs & ~learner.tribe.techs;
            if (missing == Tech.None) return;
            for (int bit = 1; bit <= (int)Tech.Boats; bit <<= 1)
            {
                if (((int)missing & bit) == 0 || R() > .15f * (.5f + learner.tribe.T(Trait.Curiosity)) * (1.25f - learner.tribe.T(Trait.Tradition))) continue;
                Person who = null; foreach (var q in learner.People()) if (q.age >= 16 && !q.Elder) { who = q; break; }
                if (who == null) return;
                foreach (var q in who.home.members) if (q.age >= 12) q.knows |= (Tech)bit;
                learner.tribe.techs |= (Tech)bit; learner.tribe.era = EraOf(learner.tribe);
                chronicle?.Invoke($"The {learner.name} learned {TechName((Tech)bit)} from the {from.name}");
                Hist(learner.tribe, $"Learned {TechName((Tech)bit)} from the {from.name}");
                return;
            }
        }

        /// <summary>Goods travel with traders: each side sends what it has spare and the other lacks.</summary>
        void SwapGoods(Band a, Band b)
        {
            Good[] traded = { Good.Pots, Good.CopperOre, Good.TinOre, Good.IronOre, Good.Copper, Good.Bronze, Good.Iron, Good.Gold, Good.Flint };
            foreach (var g in traded)
            {
                float x = a.goods[(int)g], y = b.goods[(int)g];
                float move = (x - y) * .25f;
                move = Mathf.Clamp(move, -6, 6);
                a.goods[(int)g] -= move; b.goods[(int)g] += move;
            }
        }
    }
}
