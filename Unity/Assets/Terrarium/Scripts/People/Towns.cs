using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// How towns take shape and how people get about: every building picks its spot by what that kind of
    /// building wants (homes near neighbours and water and away from smoke, workshops on the lanes and
    /// downwind, the market at the busiest crossing, the boatyard on the shore), trodden tracks become
    /// gravel and then paved roads that speed travel and grow over when no one uses them, markets draw
    /// their own people in on market days, and boats grow from dugouts to plank boats to sailing ships
    /// that carry trade across the water.
    /// </summary>
    public sealed partial class Society
    {
        public readonly HashSet<int> roads = new HashSet<int>();     // cells of gravel or paved road

        // ---------------------------------------------------------------- boats and ships
        /// <summary>0 none, 1 dugout canoes, 2 plank boats (metal tools), 3 sailing ships (iron fittings, sail cloth).</summary>
        public static int Craft(Tribe t) => (t.techs & Tech.Boats) == 0 ? 0 : (t.techs & Tech.Iron) != 0 ? 3 : (t.techs & (Tech.Copper | Tech.Bronze)) != 0 ? 2 : 1;
        public static readonly string[] CraftNames = { "no boats", "dugout canoes", "plank boats", "sailing ships" };
        public static float CraftLength(int craft) => craft >= 3 ? 16f : craft == 2 ? 8f : 5f;   // metres

        /// <summary>How much of the straight way from a to b lies over open water (0..1).</summary>
        float WaterShare(Vector2 a, Vector2 b)
        {
            if (st == null || st.plan == null) return 0;
            int n = 24, wet = 0;
            for (int k = 0; k < n; k++) if (st.Water(st.Cell(Vector2.Lerp(a, b, (k + .5f) / n)))) wet++;
            return wet / (float)n;
        }

        /// <summary>How much of the way from a to b runs on made road (0..1).</summary>
        float RoadShare(Vector2 a, Vector2 b)
        {
            if (roads.Count == 0) return 0;
            int n = 24, on = 0;
            for (int k = 0; k < n; k++)
            {
                var p = Vector2.Lerp(a, b, (k + .5f) / n); int c = st.Cell(p);
                // a road a cell or two to the side still counts: the straight line is only an estimate of the way
                if (roads.Contains(c) || roads.Contains(c + 1) || roads.Contains(c - 1) || roads.Contains(c + st.N) || roads.Contains(c - st.N)) on++;
            }
            return on / (float)n;
        }

        // ---------------------------------------------------------------- town layout
        /// <summary>What a spot is worth for a building of this kind. Every kind wants flat, dry, open ground;
        /// beyond that each wants its own things, so a town grows an old core of homes, workshops strung along
        /// the lanes on the downwind side, a market where the paths meet and a boatyard on the shore.</summary>
        float SpotScore(Band b, BuildingType type, Vector2 pos, int ci, float rr, float r, float nearest, int existing)
        {
            float sl = st.Slope(ci);
            float sc = -sl * 8 - st.Woods(ci) * .6f;
            int blk = land.Index(pos);
            sc -= b.tribe.floods != null ? b.tribe.floods[blk] * 2 : 0;
            float waterBlocks = land.waterDist[blk];
            float lane = WearAround(ci, 2);                       // footfall within a dozen metres
            var wind = sim.Climate.windDir;                       // the wind blows toward windDir
            float downwind = Vector2.Dot((pos - b.camp).normalized, wind.normalized);
            float smoke = 99; foreach (var o in b.buildings) if (o.type == BuildingType.Kiln || o.type == BuildingType.Smithy) smoke = Mathf.Min(smoke, (o.pos - pos).magnitude);
            switch (type)
            {
                case BuildingType.Longhouse:
                    sc -= rr / r * 1.2f;                                        // near the heart of the village
                    sc -= Mathf.Clamp01((waterBlocks - 2) / 6f) * 1.2f;         // water within a short walk
                    sc += Mathf.Min(lane, 30) / 30f * .8f;                      // along a lane, not out in the grass
                    sc -= smoke < 8 ? (8 - smoke) * .3f : 0;                    // away from kiln and forge smoke
                    if (existing > 0) sc -= nearest < 3.2f ? 3 : Mathf.Max(0, nearest - 6) * .2f;
                    break;
                case BuildingType.Granary:
                    sc -= rr / r * 2.5f;                                        // in the middle, where it is guarded
                    sc -= sl * 6;                                               // dry and level
                    sc -= Mathf.Clamp01((2 - waterBlocks) / 2f) * 1.5f;         // not by the damp
                    if (existing > 0) sc -= nearest < 3 ? 3 : 0;
                    break;
                case BuildingType.Kiln:
                case BuildingType.Smithy:
                    sc += rr / r * 1.0f;                                        // at the edge of the village
                    sc += downwind * 1.2f;                                      // smoke blows away from the homes
                    sc += Mathf.Min(lane, 40) / 40f * 1.2f;                     // on a road, for the carts of clay and ore
                    if (type == BuildingType.Smithy && b.mines.Count > 0)
                    {
                        float md = 1e9f; Vector2 toward = Vector2.zero;
                        foreach (var m in b.mines) { float d = (m.cell - b.camp).sqrMagnitude; if (d < md) { md = d; toward = (m.cell - b.camp).normalized; } }
                        sc += Vector2.Dot((pos - b.camp).normalized, toward) * .8f;   // toward the ore road
                    }
                    if (existing > 0) sc -= nearest < 3 ? 3 : 0;
                    break;
                case BuildingType.Market:
                    // where the most feet pass: the busiest crossing near the village, a bridge foot or the shore
                    sc += Mathf.Min(WearAround(ci, 4), 400) / 400f * 4;
                    foreach (var br in bridges) if (!br.gone && br.band == b) { float d = Mathf.Min((br.a - pos).magnitude, (br.b - pos).magnitude); if (d < 10) sc += (10 - d) * .15f; }
                    if (waterBlocks < 1.5f && Craft(b.tribe) > 0) sc += .8f;
                    sc -= rr / r * .5f;
                    if (existing > 0) sc -= nearest < 3.5f ? 3 : 0;
                    break;
                case BuildingType.Boatyard:
                    sc += ShoreAt(pos, 4) ? 3 : -20;                            // it must stand on the water's edge
                    sc -= rr / r * .5f;
                    break;
                case BuildingType.Monument:
                    sc += rr / r * .8f;                                         // a little apart, on rising ground
                    sc += Mathf.Clamp01((land.height[blk] - land.height[land.Index(b.camp)]) / 20f) * 1.2f;
                    if (existing > 0) sc -= nearest < 4 ? 3 : 0;
                    break;
                default:
                    if (existing > 0) sc -= nearest < 3.2f ? 3 : 0;
                    break;
            }
            return sc;
        }

        float WearAround(int ci, int rad)
        {
            int N = st.N, x0 = ci % N, y0 = ci / N; float s = 0;
            for (int y = y0 - rad; y <= y0 + rad; y++)
                for (int x = x0 - rad; x <= x0 + rad; x++)
                    if (x >= 0 && y >= 0 && x < N && y < N) { int j = y * N + x; s += st.wear[j] + (roads.Contains(j) ? 30 : 0); }
            return s;
        }

        bool ShoreAt(Vector2 pos, int rad)
        {
            int ci = st.Cell(pos); if (st.Water(ci)) return false;
            int N = st.N, x0 = ci % N, y0 = ci / N;
            for (int y = y0 - rad; y <= y0 + rad; y++)
                for (int x = x0 - rad; x <= x0 + rad; x++)
                    if (x >= 0 && y >= 0 && x < N && y < N && st.Water(y * N + x)) return true;
            return false;
        }

        // HashSet holes are lost on graph restore. Later insertions can change which
        // cells get scarce labour or which cell receives each random decay draw.
        [System.NonSerialized] List<int> orderedCells;

        List<int> OrderedCells(HashSet<int> cells, bool busiestFirst)
        {
            var result = orderedCells ??= new List<int>();
            result.Clear();
            result.AddRange(cells);
            if (busiestFirst) result.Sort(CompareWear);
            else result.Sort();
            return result;
        }

        int CompareWear(int a, int b)
        {
            int byWear = st.wear[b].CompareTo(st.wear[a]);
            return byWear != 0 ? byWear : a.CompareTo(b);
        }

        // ---------------------------------------------------------------- roads
        /// <summary>Monthly for a settled village: spare hands gravel the busiest tracks near it, and a people
        /// who dress stone pave the ones in town. A road is only made where people already walk.</summary>
        void PlanRoads(Tribe t, Band b)
        {
            var beaten = st.worn;
            if (!b.settled || b.Count < 20) return;
            int hands = 0; foreach (var p in b.People()) if (p.Worker && p.age >= 14) hands++;
            float budget = hands * .25f * (.6f + .8f * t.T(Trait.Industry));   // labour-days a month for roads
            float reach = 2000f / TerrariumSim.CellSize, town = VillageRadius(b);
            bool masons = (t.techs & Tech.Masonry) != 0;
            var done = new List<int>();
            foreach (int i in OrderedCells(beaten, true))
            {
                if (budget <= 0) break;
                var p = st.Pos(i); float d = (p - b.camp).magnitude;
                if (d > reach || st.kind[i] != 0 || st.Water(i)) { if (st.kind[i] != 0 || st.wear[i] < 20) done.Add(i); continue; }
                bool paved = masons && d < town * 1.2f && st.wear[i] > 45;
                budget -= paved ? 2f : .5f;
                st.SetKind(i, paved ? Ground.Paved : Ground.Road);
                roads.Add(i); done.Add(i);
            }
            foreach (int i in done) beaten.Remove(i);
            // a cart track to the nearest sister village, laid on purpose a stretch each month and kept up while both stand
            Band sister = null; float best = 9000f / TerrariumSim.CellSize;
            foreach (var o in t.bands)
            {
                if (o == b || !o.settled || o.moving) continue;
                float d = (o.camp - b.camp).magnitude; if (d < best) { best = d; sister = o; }
            }
            if (sister != null && WaterShare(b.camp, sister.camp) < .2f)
            {
                // both villages walk the same line, from the westerly end, so they meet in one track
                bool west = b.camp.x < sister.camp.x || (b.camp.x == sister.camp.x && b.camp.y < sister.camp.y);
                Vector2 a0 = west ? b.camp : sister.camp, a1 = west ? sister.camp : b.camp;
                float ra = VillageRadius(west ? b : sister) * .5f, rb = VillageRadius(west ? sister : b) * .5f;
                int steps = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(a1.x - a0.x), Mathf.Abs(a1.y - a0.y)));
                for (int k = 0; k <= steps; k++)
                {
                    var p = Vector2.Lerp(a0, a1, k / (float)steps);
                    if ((p - a0).magnitude < ra || (p - a1).magnitude < rb) continue;   // in town the lanes are the people's own
                    int c = st.Cell(p);
                    if (roads.Contains(c)) { st.wear[c] = Mathf.Max(st.wear[c], 4); continue; }   // kept up
                    if (budget <= 0 || st.kind[c] != 0 || st.Water(c) || st.Slope(c) > .6f) continue;
                    st.SetKind(c, Ground.Road); roads.Add(c); st.wear[c] = Mathf.Max(st.wear[c], 10); budget -= .5f;
                }
            }
            // in town, old gravel is paved once the people can dress stone
            if (masons && budget > 0)
                foreach (int i in OrderedCells(roads, true))
                {
                    if (budget <= 0) break;
                    if (st.kind[i] != (byte)Ground.Road || (st.Pos(i) - b.camp).magnitude > town * 1.2f || st.wear[i] < 40) continue;
                    st.SetKind(i, Ground.Paved); budget -= 1.5f;
                }
        }

        /// <summary>Monthly: roads no one walks grow over, gravel within a few years, paving far slower.</summary>
        void RoadsGrowOver()
        {
            if (roads.Count == 0) return;
            var gone = new List<int>();
            foreach (int i in OrderedCells(roads, false))
            {
                if (st.wear[i] > 2) continue;
                bool paved = st.kind[i] == (byte)Ground.Paved;
                if (st.kind[i] != (byte)Ground.Road && !paved) { gone.Add(i); continue; }
                if (R() < (paved ? .01f : .08f)) { st.SetKind(i, Ground.Wild); gone.Add(i); }
            }
            foreach (int i in gone) roads.Remove(i);
        }

        // ---------------------------------------------------------------- market days and boatyards
        /// <summary>Monthly: the villages of a people within a day's walk of one of its markets send people
        /// to market, where goods and grain change hands and news (and fevers) travel.</summary>
        void MarketDays(Tribe t)
        {
            foreach (var m in t.bands)
            {
                if (!HasMarket(m)) continue;
                foreach (var v in t.bands.ToArray())
                {
                    if (v == m || v.moving || m.moving || Km(v.camp, m.camp) > 14) continue;
                    var to = m; var from = v;
                    Send(JourneyKind.Trade, from, to, from.camp, to.camp, 1 + (int)(R() * 2), true, () =>
                    {
                        if (to.households.Count == 0 || from.households.Count == 0) return;
                        SwapGoods(from, to);
                        // grain evens out a little between the market town and the villages that come to it
                        float nf = 0, nt = 0; foreach (var p in from.People()) nf += p.Need; foreach (var p in to.People()) nt += p.Need;
                        float df = nf > 0 ? from.food / nf : 0, dt = nt > 0 ? to.food / nt : 0;
                        if (df > dt * 1.5f && df > 120) { float g = Mathf.Min(from.food * .05f, nt * 30); from.food -= g; to.food += g; }
                        else if (dt > df * 1.5f && dt > 120) { float g = Mathf.Min(to.food * .05f, nf * 30); to.food -= g; from.food += g; }
                    });
                }
            }
        }

        /// <summary>A lakeside or riverside village of boat builders keeps a boatyard, and its craft grows with its tools.</summary>
        void PlanBoatyard(Tribe t, Band b)
        {
            int craft = Craft(t);
            if (craft == 0 || !b.settled || b.Count < 18) return;
            foreach (var bl in b.buildings) if (bl.type == BuildingType.Boatyard) return;
            foreach (var pr in b.projects) if (pr.what == "boatyard") return;
            if (land.waterDist[land.Index(b.camp)] > 6) return;   // no water worth a boat within about 300 m
            var y = PlaceBuilding(b, BuildingType.Boatyard, null); if (y == null) return;
            string kind = CraftNames[craft];
            b.projects.Add(new Project { what = "boatyard", labour = 30 + 15 * craft, site = y.pos, done = () => { Finish(b, y); Say($"The {b.name} built a boatyard on the shore and launch {kind} from it", y.pos); } });
        }

        bool HasBoatyard(Band b) { foreach (var bl in b.buildings) if (bl.type == BuildingType.Boatyard && bl.built) return true; return false; }
    }
}
