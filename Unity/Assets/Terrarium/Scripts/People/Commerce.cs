using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>A crossing: deck pieces about four metres long from bank to bank.</summary>
    public sealed class Bridge
    {
        public Band band; public Vector2 a, b; public bool stone; public float builtLevel; public int floodDays;
        public bool gone;
        public Vector2 Mid => (a + b) * .5f;
    }

    /// <summary>
    /// Bridges, boats, markets, workshops and disease. A village bridges a stream where its own paths or
    /// a trade route cross it, at the narrowest place nearby, and a flood bigger than the one it was
    /// built for can carry a timber bridge away. People who know boats fish further out and trade along
    /// the water. A village with several trading partners holds a market; potters and smiths get
    /// their own workshops at the edge of the village. Crowding and contact bring fevers, which
    /// travel with traders and carriers and leave survivors resistant for some years.
    /// </summary>
    public sealed partial class Society
    {
        public readonly List<Bridge> bridges = new List<Bridge>();
        public Vector2? focus;   // where the news being told happened, while it is told
        void Say(string s, Vector2 at) { focus = at; chronicle?.Invoke(s); focus = null; }

        // ---------------------------------------------------------------- bridges
        /// <summary>Water cells crossed along a straight line, as runs: (first cell index along, length in cells).</summary>
        List<Vector2Int> WaterRuns(Vector2 a, Vector2 b)
        {
            var runs = new List<Vector2Int>();
            int n = Mathf.CeilToInt(Vector2.Distance(a, b)); int start = -1;
            for (int i = 0; i <= n; i++)
            {
                bool w = st.Water(st.Cell(Vector2.Lerp(a, b, i / (float)Mathf.Max(1, n))));
                if (w && start < 0) start = i;
                if (!w && start >= 0) { runs.Add(new Vector2Int(start, i - start)); start = -1; }
            }
            if (start >= 0) runs.Add(new Vector2Int(start, n + 1 - start));
            return runs;
        }

        bool Bridged(Vector2 p, float within)
        {
            foreach (var br in bridges) if (!br.gone && DistToSeg(p, br.a, br.b) < within) return true;
            return false;
        }

        public static float DistToSegment(Vector2 p, Vector2 a, Vector2 b) => DistToSeg(p, a, b);
        public int Today => today;
        public bool OnBridge(Vector2 p) => Bridged(p, 1.2f);
        /// <summary>Index of the bridge whose deck a point is on, or -1.</summary>
        public int BridgeAt(Vector2 p) { for (int i = 0; i < bridges.Count; i++) if (DistToSeg(p, bridges[i].a, bridges[i].b) < 1.5f) return i; return -1; }

        static float DistToSeg(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>Looks along the village's busiest routes for a stream worth bridging.</summary>
        void PlanBridge(Tribe t, Band b)
        {
            if (!b.settled || st?.plan == null) return;
            foreach (var pr in b.projects) if (pr.what.Contains("bridge")) return;
            // a village keeps a bridge or two, more as it grows; most streams are waded
            int own = 0; foreach (var br in bridges) if (br.band == b) own++;
            if (own >= 1 + b.Count / 30 || b.Count < 15) return;
            // the routes that matter most: out to the fields (grain comes home on backs and sledges), then the
            // roads to kin and trading partners, then the mines
            var targets = new List<Vector2>();
            foreach (var f in b.fields) targets.Add(f.centre);
            foreach (var o in AllBands) if (o != b && (o.tribe == t || Rel(t, o.tribe).trading) && Km(o.camp, b.camp) < 12) targets.Add(o.camp);
            foreach (var m in b.mines) if (!m.done) targets.Add(m.cell);
            foreach (var target in targets)
            {
                var runs = WaterRuns(b.camp, target);
                foreach (var r in runs)
                {
                    if (r.y > 16 || r.y < 3) continue;                                       // a stream, not a lake or a ditch
                    var probe = b.camp + (target - b.camp).normalized * (r.x + r.y * .5f);
                    if (Depth(probe) > 2.5f) continue;                                       // a lake bay: walk round it
                    var dir = (target - b.camp).normalized; var side = new Vector2(-dir.y, dir.x);
                    Vector2 mid = b.camp + dir * (r.x + r.y * .5f);
                    if (Bridged(mid, 30)) continue;
                    if (!st.Flowing(st.Cell(mid))) continue;                                // a river, not a pond or a flooded meadow
                    // the narrowest crossing within a stone's throw either side
                    Vector2 bestA = default, bestB = default; float bestLen = 1e9f;
                    for (int off = -10; off <= 10; off += 2)
                    {
                        var c = mid + side * off;
                        // walk out from the water both ways along the route's direction to find the banks
                        if (!st.Flowing(st.Cell(c))) continue;
                        float s0 = 0, s1 = 0;
                        while (s0 < 20 && st.Water(st.Cell(c - dir * s0))) s0 += .5f;
                        while (s1 < 20 && st.Water(st.Cell(c + dir * s1))) s1 += .5f;
                        float len = s0 + s1;
                        if (len < bestLen) { bestLen = len; bestA = c - dir * (s0 + 1); bestB = c + dir * (s1 + 1); }
                    }
                    if (bestLen > 16) continue;
                    // only water that stays: the crossing must still be there a season after it was first noticed
                    var key = st.Cell((bestA + bestB) * .5f) / (st.N * 4) * 1000 + (st.Cell((bestA + bestB) * .5f) % st.N) / 4;
                    if (!b.crossings.TryGetValue(key, out int seen)) { b.crossings[key] = today; continue; }
                    if (today - seen < 90) continue;
                    bool stone = (t.techs & Tech.Masonry) != 0 && b.Count > 30;
                    float metres = Vector2.Distance(bestA, bestB) * TerrariumSim.CellSize;
                    var A = bestA; var B = bestB;
                    b.projects.Add(new Project { what = stone ? "stone bridge" : "bridge", labour = metres * (stone ? 6 : 1.6f) * (1.2f - .4f * t.T(Trait.Industry)), site = (A + B) * .5f, done = () =>
                    {
                        var br = new Bridge { band = b, a = A, b = B, stone = stone, builtLevel = Depth((A + B) * .5f) + .8f };   // set well above the water they built it over
                        bridges.Add(br);
                        Say($"The {b.name} built a {(stone ? "stone" : "timber")} bridge over the river near {Names.Place(land, land.Index((A + B) * .5f)).ToLowerInvariant()}", (A + B) * .5f);
                    } });
                    return;
                }
            }
        }

        float Depth(Vector2 cell) => land.water[land.Index(cell)];

        // ---------------------------------------------------------------- roads over the bridges
        /// <summary>The bridge a person takes from home to work, if the way crosses a river and a bridge of
        /// their people is not far out of the way. Worked out again only when the person's work site changes.</summary>
        public Bridge Route(Person p, Band b, Vector2 home, Vector2 site, out bool reversed)
        {
            reversed = p.viaRev;
            if ((p.viaFor - site).sqrMagnitude < .01f && (p.via == null || !p.via.gone)) return p.via;
            p.viaFor = site; p.via = null;
            float direct = Vector2.Distance(home, site);
            if (direct < 8 || bridges.Count == 0) return null;
            Bridge best = null; float bestLen = 1e9f; bool rev = false;
            foreach (var br in bridges)
            {
                if (br.gone || br.band.tribe != b.tribe && !Rel(b.tribe, br.band.tribe).trading) continue;
                var mid = (br.a + br.b) * .5f;
                if (DistToSeg(mid, home, site) > direct * .45f + 12) continue;
                float l0 = Vector2.Distance(home, br.a) + Vector2.Distance(br.a, br.b) + Vector2.Distance(br.b, site);
                float l1 = Vector2.Distance(home, br.b) + Vector2.Distance(br.b, br.a) + Vector2.Distance(br.a, site);
                float l = Mathf.Min(l0, l1);
                if (l < direct * 1.6f + 20 && l < bestLen) { bestLen = l; best = br; rev = l1 < l0; }
            }
            if (best == null || WaterRuns(home, site).Count == 0) return null;   // only when the straight way would mean wading
            p.via = best; p.viaRev = rev; reversed = rev;
            return best;
        }

        /// <summary>A point along the way from home to work: over the bridge when there is one.</summary>
        public Vector2 Along(Vector2 home, Vector2 site, Bridge via, bool rev, float f)
        {
            if (via == null) return Vector2.Lerp(home, site, f);
            Vector2 p1 = rev ? via.b : via.a, p2 = rev ? via.a : via.b;
            float l0 = Vector2.Distance(home, p1), l1 = Vector2.Distance(p1, p2), l2 = Vector2.Distance(p2, site), L = l0 + l1 + l2, d = f * L;
            if (d <= l0) return Vector2.Lerp(home, p1, l0 > 0 ? d / l0 : 1);
            d -= l0; if (d <= l1) return Vector2.Lerp(p1, p2, l1 > 0 ? d / l1 : 1);
            d -= l1; return Vector2.Lerp(p2, site, l2 > 0 ? d / l2 : 1);
        }

        /// <summary>Wears the path a person takes to work: over the bridge if the way crosses the river.</summary>
        void WalkTo(Band b, Person p, Vector2 home, Vector2 site, float amount)
        {
            var via = Route(p, b, home, site, out bool rev);
            if (via == null) { st.Walk(home, site, amount); return; }
            Vector2 p1 = rev ? via.b : via.a, p2 = rev ? via.a : via.b;
            st.Walk(home, p1, amount); st.Walk(p2, site, amount);
        }

        /// <summary>Daily: a flood well above what the bridge was built for, for days, takes a timber bridge.</summary>
        void Floods()
        {
            foreach (var br in bridges)
            {
                if (br.gone) continue;
                float d = Depth((br.a + br.b) * .5f);
                br.floodDays = d > br.builtLevel + 1f ? br.floodDays + 1 : 0;
                if (br.floodDays > (br.stone ? 20 : 6) && R() < (br.stone ? .1f : .2f))
                {
                    br.gone = true;
                    Say($"The flood carried away the {(br.stone ? "stone" : "timber")} bridge of the {br.band.name}", (br.a + br.b) * .5f);
                }
            }
            bridges.RemoveAll(x => x.gone);
        }

        /// <summary>Journeys over water go faster where there is a bridge, or for people with boats.</summary>
        float RouteFactor(Band from, Vector2 a, Vector2 b)
        {
            if (st == null) return 1;
            var runs = WaterRuns(a, b); if (runs.Count == 0) return 1;
            var dir = (b - a).normalized; float f = 1;
            foreach (var r in runs)
            {
                var mid = a + dir * (r.x + r.y * .5f);
                bool boats = (from.tribe.techs & Tech.Boats) != 0;
                if (Bridged(mid, 60)) continue;
                f *= r.y > 16 ? (boats ? 1.05f : 1.6f) : 1.25f;   // a lake to go round, or a ford to wade
            }
            return f;
        }

        // ---------------------------------------------------------------- markets and workshops
        void PlanWorkshops(Tribe t, Band b)
        {
            if (!b.settled) return;
            bool Has(BuildingType k) { foreach (var bl in b.buildings) if (bl.type == k) return true; foreach (var pr in b.projects) if (pr.what == Label(k)) return true; return false; }
            int partners = 0; foreach (var o in tribes) if (o != t && Rel(t, o).trading) partners++;
            void Want(BuildingType k, float labour, string news)
            {
                var bl = PlaceBuilding(b, k, null); if (bl == null) return;
                b.projects.Add(new Project { what = Label(k), labour = labour, site = bl.pos, done = () => { Finish(b, bl); Say(news, bl.pos); } });
            }
            if ((t.techs & Tech.Pottery) != 0 && !Has(BuildingType.Kiln) && b.Count > 14) Want(BuildingType.Kiln, 25, $"The {b.name} built a pottery kiln");
            else if ((t.techs & (Tech.Copper | Tech.Bronze | Tech.Iron)) != 0 && !Has(BuildingType.Smithy) && b.Count > 14) Want(BuildingType.Smithy, 40, $"The {b.name} built a smithy");
            else if (partners >= 2 && b.Count > 25 && !Has(BuildingType.Market)) Want(BuildingType.Market, 50, $"Traders now gather at a market in the {b.name}");
        }

        static string Label(BuildingType k) => k == BuildingType.Kiln ? "pottery kiln" : k == BuildingType.Smithy ? "smithy" : k == BuildingType.Market ? "market" : k.ToString().ToLowerInvariant();

        Building Workshop(Band b, BuildingType k) { foreach (var bl in b.buildings) if (bl.type == k && bl.built) return bl; return null; }

        bool HasMarket(Band b) { foreach (var bl in b.buildings) if (bl.type == BuildingType.Market && bl.built) return true; return false; }

        // ---------------------------------------------------------------- disease
        /// <summary>Daily for each band: a fever runs its course, and may start in crowded, well-connected places.</summary>
        void Sickness(Tribe t, Band b, int day)
        {
            if (b.sickDays > 0)
            {
                b.sickDays--;
                foreach (var h in b.households.ToArray())
                    foreach (var p in h.members.ToArray())
                    {
                        float frail = p.age < 5 ? 2f : p.Elder ? 2.2f : .8f;
                        p.health = Mathf.Max(.15f, p.health - .016f * frail);   // against about .01 a day of mending
                        if (R() < .0006f * frail * (1.3f - p.health)) { Die(p, h, false); b.feverDead++; }
                    }
                if (b.sickDays == 0)
                {
                    b.immuneUntil = day + 365 * 4;
                    if (b.feverDead >= 2) Hist(t, $"A fever at {b.name} killed {b.feverDead}");
                    chronicle?.Invoke(b.feverDead > 0 ? $"The fever has passed from the {b.name}; {b.feverDead} died of it" : $"The fever has passed from the {b.name}");
                    b.feverDead = 0;
                }
                return;
            }
            if (day < b.immuneUntil) return;
            // crowding, dirty water near many people, and contact with strangers
            int partners = 0; foreach (var o in tribes) if (o != t && Rel(t, o).trading) partners++;
            float p0 = .00004f * Mathf.Max(0, b.Count - 12) * (1 + .5f * partners) * (b.settled ? 1.4f : .6f) * (HasMarket(b) ? 1.4f : 1);
            if (R() < p0) StartFever(b, day, null);
        }

        void StartFever(Band b, int day, Band from)
        {
            if (b.sickDays > 0 || day < b.immuneUntil) return;
            b.sickDays = 30 + (int)(R() * 40);
            chronicle?.Invoke(from == null ? $"A fever broke out among the {b.name}" : $"Travellers from the {from.name} brought a fever to the {b.name}");
        }

        /// <summary>When a party arrives from a sick village, the fever may come with it.</summary>
        void Contact(Band from, Band to)
        {
            if (from == null || to == null || from == to) return;
            if (from.sickDays > 0 && R() < .35f) StartFever(to, today, from);
            else if (to.sickDays > 0 && R() < .25f) StartFever(from, today, to);
        }
    }
}
