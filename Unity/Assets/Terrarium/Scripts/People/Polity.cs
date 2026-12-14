using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>What the player chooses when founding a civilization by hand.</summary>
    public sealed class SpawnSpec
    {
        public string name; public Color color = new Color(.85f, .45f, .30f);
        public int age;                  // 0 foragers, 1 early farmers, 2 copper, 3 bronze, 4 iron
        public int faith = -1;           // -1: whatever fits the land
        public int people = 30;
        public readonly float[] traits = { .5f, .5f, .5f, .5f, .5f, .5f, .5f, .5f };
    }

    /// <summary>
    /// How a civilization holds together: its capital, whether it gathers into one great town or
    /// spreads into many villages (the cohesion trait), villages of one civilization that grow into each
    /// other becoming one town, walls that are taken down stone by stone or left to fall into ruin, and
    /// founding a civilization by hand.
    /// </summary>
    public sealed partial class Society
    {
        public readonly List<WallPiece> ruins = new List<WallPiece>();   // walls nobody keeps any more

        /// <summary>How many people a village holds before families leave to found another.</summary>
        int DaughterAt(Tribe t, Band b)
        {
            float c = t.T(Trait.Cohesion);
            float k = 60 * (1 + 4 * c * c);                 // a cohesive people builds one big town
            if (t.capital == b) k *= 1.5f;
            return Mathf.RoundToInt(k);
        }

        float VillageRadius(Band b) => 8 + 2.4f * Mathf.Sqrt(b.Count);   // cells

        /// <summary>Monthly: the capital, families moving to it, villages that have grown together, and walls.</summary>
        void PolityMonth(Tribe t, int day)
        {
            // the capital: the largest village, kept unless another has grown well past it
            Band big = null; foreach (var b in t.bands) if (b.settled && (big == null || b.Count > big.Count)) big = b;
            if (t.capital != null && !t.bands.Contains(t.capital)) t.capital = null;
            if (big != null && (t.capital == null || !t.capital.settled || big != t.capital && big.Count > t.capital.Count * 1.5f))
            {
                bool first = t.capital == null;
                t.capital = big;
                if (Villages(t) > 1)
                {
                    string news = first ? $"{big.name} has become the capital of the {t.name}" : $"The {t.name} have moved their capital to {big.name}";
                    Hist(t, news); Say(news, big.camp);
                }
            }
            // a cohesive people draws its families into the capital
            var cap = t.capital;
            if (cap != null && t.T(Trait.Cohesion) > .55f)
                foreach (var b in t.bands.ToArray())
                {
                    if (b == cap || !b.settled || b.households.Count < 2 || b.Count > cap.Count / 2) continue;
                    float need = 0; foreach (var p in cap.People()) need += p.Need;
                    if (cap.food < need * 120 || R() > (t.T(Trait.Cohesion) - .5f) * .5f) continue;
                    var h = b.households[b.households.Count - 1];
                    MoveHousehold(h, b, cap);
                    if (b.households.Count == 0) Retire(t, b);
                }
            // villages of one people that have grown into each other become one town
            for (int i = 0; i < t.bands.Count; i++)
                for (int j = i + 1; j < t.bands.Count; j++)
                {
                    Band a = t.bands[i], c = t.bands[j];
                    if (!a.settled || !c.settled) continue;
                    if (Vector2.Distance(a.camp, c.camp) > (VillageRadius(a) + VillageRadius(c)) * .85f) continue;
                    if (a.Count >= c.Count) Merge(t, c, a); else Merge(t, a, c);
                    return;   // the list changed; more next month
                }
            foreach (var b in t.bands) { KeepWalls(b); TidyTown(b); }
            MarketDays(t);
        }

        /// <summary>Townsfolk level their lanes and yards: a little smoothing in the core each month, so a
        /// lived-in town grows gentler rather than rougher with the years.</summary>
        void TidyTown(Band b)
        {
            if (!b.settled || b.Count < 12) return;
            float r = VillageRadius(b) * .7f;
            int n = b.Count > 60 ? 3 : b.Count > 30 ? 2 : 1;
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.2831853f, d = Mathf.Sqrt(R()) * r;
                var c = b.camp + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d;
                if (st.Water(st.Cell(c))) continue;
                digs.Add(new Dig { cell = c, radius = 2.6f, metres = .2f, mode = 2 });
            }
        }

        static int Villages(Tribe t) { int v = 0; foreach (var b in t.bands) if (b.settled) v++; return v; }

        void MoveHousehold(Household h, Band from, Band to)
        {
            from.households.Remove(h);
            if (h.house != null) { h.house.home = null; h.house = null; }
            foreach (var f in from.fields) if (f.owner == h && from.households.Count > 0) f.owner = from.households[(int)(R() * from.households.Count)];
            float share = from.food * h.members.Count / Mathf.Max(1, from.Count + h.members.Count);
            from.food -= share; to.food += share;
            PlaceHut(to, h);
            to.households.Add(h);
            foreach (var p in h.members) { p.via = null; p.viaFor = new Vector2(-1, -1); }
        }

        /// <summary>The smaller village joins the larger: its people, houses, fields, works and stores.</summary>
        void Merge(Tribe t, Band small, Band big)
        {
            foreach (var h in small.households.ToArray()) { big.households.Add(h); foreach (var p in h.members) { p.via = null; p.viaFor = new Vector2(-1, -1); } }
            small.households.Clear();
            big.buildings.AddRange(small.buildings); small.buildings.Clear();
            foreach (var f in small.fields) { f.village = big; big.fields.Add(f); } small.fields.Clear();
            foreach (var m in small.mines) { m.band = big; big.mines.Add(m); } small.mines.Clear();
            foreach (var br in bridges) if (br.band == small) br.band = big;
            big.towers.AddRange(small.towers); small.towers.Clear();
            big.oldWalls.AddRange(small.walls); big.oldWalls.AddRange(small.oldWalls); small.walls.Clear(); small.oldWalls.Clear();
            big.food += small.food; big.wood += small.wood;
            for (int g = 0; g < GoodCount; g++) big.goods[g] += small.goods[g];
            big.raidsSuffered += small.raidsSuffered; big.raidsLost += small.raidsLost;
            big.founded = Mathf.Min(big.founded, small.founded);
            foreach (var j in journeys) { if (j.from == small) j.from = big; if (j.to == small) j.to = big; }
            if (t.capital == small) t.capital = big;
            t.bands.Remove(small);
            string news = $"{small.name} and {big.name} have grown into one town, {big.name}";
            Hist(t, news); Say(news, big.camp);
        }

        /// <summary>A settlement that is left: its walls stay standing, unkept.</summary>
        void Retire(Tribe t, Band b)
        {
            foreach (var w in b.walls) if (w.kind != WallKind.None && !w.gate) ruins.Add(w);
            foreach (var w in b.oldWalls) ruins.Add(w);
            b.walls.Clear(); b.oldWalls.Clear();
            if (t.capital == b) t.capital = null;
            t.bands.Remove(b);
        }

        /// <summary>Walls in use are kept up while there is danger and neglected when there is none; neglected
        /// stretches sag and fall. Old rings are taken down a few pieces at a time, stone slowest.</summary>
        void KeepWalls(Band b)
        {
            if (b.walls.Count > 0 && b.WallLevel != WallKind.None)
            {
                float threat = Threat(b);
                float worst = 1;
                foreach (var w in b.walls)
                {
                    if (w.kind == WallKind.None) continue;
                    if (threat > .3f) w.cond = Mathf.Min(1, w.cond + .08f);
                    else w.cond -= w.kind == WallKind.Palisade ? .012f : w.kind == WallKind.Bank ? .004f : .0015f;
                    worst = Mathf.Min(worst, w.cond);
                }
                if (worst < .3f)
                {
                    // fallen into ruin: what stands is left to the weather
                    foreach (var w in b.walls) if (w.kind != WallKind.None && !w.gate) ruins.Add(w);
                    b.walls.Clear(); b.wallLevelBefore = WallKind.None; b.wallRadius = 0;
                    chronicle?.Invoke($"The walls of {b.name} have been let go and are falling into ruin");
                }
            }
            if (b.oldWalls.Count > 0 && b.settled)
            {
                // a month of spare hands takes down a few stretches; banks are left as low earthworks
                int hands = 0; foreach (var p in b.People()) if (p.Worker && p.age >= 14) hands++;
                float work = hands * .6f;
                for (int k = b.oldWalls.Count - 1; k >= 0 && work > 0; k--)
                {
                    var w = b.oldWalls[k];
                    if (w.kind == WallKind.None) { b.oldWalls.RemoveAt(k); continue; }
                    if (w.kind == WallKind.Bank)
                    {
                        // an old bank inside the town is thrown back into its ditch; one out in the fields is left as a low earthwork
                        if (Vector2.Distance(w.Mid, b.camp) < VillageRadius(b))
                        {
                            var outward = (w.Mid - b.camp).normalized;
                            digs.Add(new Dig { cell = w.Mid - outward * .2f, radius = 1.0f, metres = .4f, mode = 1 });
                            digs.Add(new Dig { cell = w.Mid + outward * 1.2f, radius = 1.1f, metres = .55f, mode = 0, mat = 1 });
                            work -= 2;
                        }
                        else ruins.Add(w);
                        b.oldWalls.RemoveAt(k); continue;
                    }
                    float cost = w.kind == WallKind.Stone ? 6 : 2;
                    w.cond -= Mathf.Min(work, cost) / cost; work -= cost;
                    if (w.cond <= .05f) b.oldWalls.RemoveAt(k);
                }
            }
        }

        /// <summary>Ruins weather away: timber rots, banks slump to low mounds, stone falls to rubble and stays.</summary>
        void Weather(int day)
        {
            for (int k = ruins.Count - 1; k >= 0; k--)
            {
                var w = ruins[k];
                float floor = w.kind == WallKind.Stone ? .22f : w.kind == WallKind.Bank ? .3f : 0;
                w.cond = Mathf.Max(floor, w.cond - (w.kind == WallKind.Palisade ? .006f : w.kind == WallKind.Bank ? .0025f : .003f));
                if (w.cond <= .01f) ruins.RemoveAt(k);
            }
            if (ruins.Count > 6000) ruins.RemoveRange(0, ruins.Count - 6000);
        }

        // ---------------------------------------------------------------- founding a civilization by hand
        public static readonly string[] AgeNames = { "Foragers", "Early farmers", "Copper Age", "Bronze Age", "Iron Age" };

        /// <summary>A new civilization at a place the player picked. Returns null if the ground is water.</summary>
        public Tribe Spawn(SpawnSpec s, Vector2 cell)
        {
            int G = land.G, at = land.Index(cell);
            if (land.IsWater(at)) return null;
            int id = 0; foreach (var o in tribes) id = Mathf.Max(id, o.id + 1);
            if (id >= 63) return null;
            var tr = new Tribe { id = id, name = string.IsNullOrWhiteSpace(s.name) ? Names.Tribe(rng) : s.name.Trim(), color = s.color };
            for (int k = 0; k < tr.traits.Length && k < s.traits.Length; k++) tr.traits[k] = Mathf.Clamp01(s.traits[k]);
            tr.known = new bool[G * G]; tr.floods = new float[G * G];
            tr.farming = s.age >= 1;
            Tech techs = Tech.None;
            if (s.age >= 1) techs |= Tech.Pottery;
            if (s.age >= 2) techs |= Tech.Charcoal | Tech.Mining | Tech.Copper;
            if (s.age >= 3) techs |= Tech.Bronze | Tech.Masonry;
            if (s.age >= 4) techs |= Tech.Iron;
            if (tr.T(Trait.Seafaring) > .5f && s.age >= 1) techs |= Tech.Boats;
            tr.techs = techs; tr.era = EraOf(tr);
            Reveal(tr, at, BlocksFor(7000));
            tribes.Add(tr);
            var band = new Band { tribe = tr, campSince = today, founded = today };
            band.camp = cell;
            band.name = BandName(tr, band, at);
            int hh = Mathf.Max(2, s.people / 5);
            for (int h = 0; h < hh; h++) band.households.Add(NewFamily(band));
            foreach (var p in band.People()) { p.pos = band.camp + p.jitter; if (p.age >= 12) p.knows |= techs; }
            band.food = band.Count * (tr.farming ? 200 : 60);
            if (s.age >= 2) { band.goods[(int)Good.CopperTools] = band.Count * .3f; band.goods[(int)Good.Copper] = 6; }
            if (s.age >= 3) band.goods[(int)Good.BronzeTools] = band.Count * .3f;
            if (s.age >= 4) band.goods[(int)Good.IronTools] = band.Count * .3f;
            tr.bands.Add(band);
            BeginCulture(tr, at);
            if (s.faith >= 0) { tr.culture.faith = (Faith)s.faith; FitCustoms(tr); }
            if (tr.farming) Settle(tr, band, at, true);
            string news = $"A new people, the {tr.name}, have come into the valley at {band.name}";
            Hist(tr, $"The {tr.name} arrived in the valley as {AgeNames[Mathf.Clamp(s.age, 0, 4)].ToLowerInvariant()}");
            Say(news, band.camp);
            territoryVersion++;
            return tr;
        }
    }
}
