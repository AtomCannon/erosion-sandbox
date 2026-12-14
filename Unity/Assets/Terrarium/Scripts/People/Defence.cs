using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    public enum WallKind { None, Bank, Palisade, Stone }

    /// <summary>One stretch of a village's defences, about four metres long.</summary>
    public sealed class WallPiece
    {
        public Vector2 a, b; public WallKind kind; public bool gate;
        public float cond = 1;             // 1 standing and kept .. falling down, rubble
        public Vector2 Mid => (a + b) * .5f;
        public float Yaw => Mathf.Atan2(b.x - a.x, b.y - a.y);
    }

    public sealed class Tower { public Vector2 pos; public bool stone; public float sees; }

    /// <summary>
    /// Walls, towers and war. A village walls only its core, along the cheapest ring: open flat ground
    /// needs a wall, while cliffs, steep slopes and deep water already defend. Gates go where the worn
    /// paths leave. Walls start as a ditch and bank, become a palisade, then stone once masonry is
    /// known. Watchtowers are placed one at a time where they see the most approaches that are not
    /// yet watched, by real line of sight over the terrain. In war, walls and watchmen make raids
    /// fail; a village that keeps losing may submit and join its conqueror, and captives carry crafts.
    /// </summary>
    public sealed partial class Society
    {
        // ---------------------------------------------------------------- planning
        /// <summary>How worried a village is: wars, hostile neighbours close by, and its own temperament.</summary>
        float Threat(Band b)
        {
            float th = 0;
            foreach (var t in tribes)
            {
                if (t == b.tribe) continue;
                var r = Rel(b.tribe, t); if (!r.met) continue;
                float near = 0; foreach (var o in t.bands) near = Mathf.Max(near, Mathf.Clamp01((15f - Km(o.camp, b.camp)) / 12f));
                th += near * (r.war ? 1.4f : r.Stance == Stance.Hostile ? .7f : r.Stance == Stance.Wary ? .25f : 0) * (.5f + t.T(Trait.Aggression));
            }
            return th * (.5f + b.tribe.T(Trait.Caution)) + Mathf.Max(0, b.raidsSuffered * .3f);
        }

        void PlanDefence(Tribe t, Band b, int day)
        {
            if (!b.settled || b.buildings.Count < 2) return;
            foreach (var pr in b.projects) if (pr.what.StartsWith("wall") || pr.what.Contains("tower")) return;
            float threat = Threat(b);
            WallKind have = b.WallLevel;
            WallKind want = threat > 1.6f && (t.techs & Tech.Masonry) != 0 ? WallKind.Stone : threat > 1.0f ? WallKind.Palisade : threat > .5f ? WallKind.Bank : WallKind.None;
            bool outgrown = have != WallKind.None && b.wallRadius < CoreRadius(b) - 3;
            if (outgrown) want = (WallKind)Mathf.Max((int)want, (int)have);
            if (want > have || outgrown)
            {
                if (b.walls.Count == 0 || b.wallRadius < CoreRadius(b) - 3) PlanRing(b);
                int pieces = 0; foreach (var w in b.walls) if (!w.gate) pieces++;
                if (pieces == 0) return;
                float per = want == WallKind.Bank ? 3 : want == WallKind.Palisade ? 5 : 16;   // labour-days for 4 m of bank, palisade, stone
                var k = want;
                b.projects.Add(new Project { what = "wall: " + (k == WallKind.Bank ? "ditch and bank" : k == WallKind.Palisade ? "palisade" : "stone wall"), labour = pieces * per * (1.2f - .4f * t.T(Trait.Industry)), site = b.camp, done = () =>
                {
                    bool longer = b.WallLevel == k;
                    foreach (var w in b.walls) w.kind = k;
                    if (k == WallKind.Bank || longer) foreach (var w in b.walls) if (!w.gate) DitchAlong(b, w);
                    if (longer) { chronicle?.Invoke($"The {b.name} have outgrown their walls and built a wider ring"); return; }
                    chronicle?.Invoke(k == WallKind.Bank ? $"The {b.name} dug a ditch and bank around their village"
                        : k == WallKind.Palisade ? $"The {b.name} raised a timber palisade" : $"The {b.name} finished a stone wall around their village");
                } });
                return;
            }
            // watchtowers: as many as the threat warrants, each covering approaches the others cannot see
            int towersWanted = threat > 1.4f ? 3 : threat > .85f ? 2 : threat > .45f ? 1 : 0;
            if (b.towers.Count < towersWanted)
            {
                var tw = PlaceTower(b);
                if (tw == null) return;
                bool stone = (t.techs & Tech.Masonry) != 0 && threat > 1.2f;
                b.projects.Add(new Project { what = stone ? "stone tower" : "watchtower", labour = stone ? 120 : 35, site = tw.pos, done = () =>
                {
                    tw.stone = stone; b.towers.Add(tw);
                    st?.SetKind(st.Cell(tw.pos), Ground.Floor);
                    Say($"The {b.name} built a {(stone ? "stone tower" : "watchtower")} on {Names.Place(land, land.Index(tw.pos)).ToLowerInvariant()}", tw.pos);
                } });
            }
        }

        float CoreRadius(Band b)
        {
            float r = 6;
            foreach (var bl in b.buildings) if (bl.type != BuildingType.MineHead) r = Mathf.Max(r, Vector2.Distance(bl.pos, b.camp) + bl.lengthM / 6f * .6f + 3);
            return r;
        }

        /// <summary>The ring: for each bearing the radius (a little outside the core) where a wall is cheapest,
        /// then pieces between them. Steep or watery stretches need no wall; where a worn path crosses, a gate.</summary>
        void PlanRing(Band b)
        {
            b.wallLevelBefore = b.WallLevel;
            // the old ring stands until it is taken down, piece by piece
            foreach (var w in b.walls) if (w.kind != WallKind.None && !w.gate) b.oldWalls.Add(w);
            b.walls.Clear();
            float r0 = CoreRadius(b); b.wallRadius = r0;
            const int K = 40;
            var pts = new Vector2[K]; var natural = new bool[K];
            for (int k = 0; k < K; k++)
            {
                float a = k * 6.2831853f / K; var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                float best = 1e9f; Vector2 bp = b.camp + dir * r0; bool nat = false;
                for (float rr = r0; rr <= r0 + 6; rr += 1.5f)
                {
                    var p = b.camp + dir * rr; int c = st.Cell(p);
                    bool water = st.Water(c); float sl = st.Slope(c);
                    float cost = (water ? .1f : sl > .55f ? .2f : 1f) + (rr - r0) * .08f + sl * .6f + R() * .12f;   // following the lie of the land, never a perfect circle
                    if (cost < best) { best = cost; bp = p; nat = water || sl > .55f; }
                }
                pts[k] = bp; natural[k] = nat;
            }
            for (int k = 0; k < K; k++)
            {
                Vector2 a = pts[k], c = pts[(k + 1) % K];
                if (natural[k] && natural[(k + 1) % K]) continue;
                float len = Vector2.Distance(a, c) * TerrariumSim.CellSize;
                int n = Mathf.Max(1, Mathf.RoundToInt(len / 4f));
                for (int i = 0; i < n; i++)
                {
                    Vector2 pa = Vector2.Lerp(a, c, i / (float)n), pb = Vector2.Lerp(a, c, (i + 1f) / n);
                    int cell = st.Cell((pa + pb) * .5f);
                    if (st.Water(cell)) continue;
                    bool gate = st.wear[cell] > 8;
                    b.walls.Add(new WallPiece { a = pa, b = pb, gate = gate });
                }
            }
            // a path through a stretch of wall: one gate per crossing, not a row of them
            for (int i = 1; i < b.walls.Count; i++) if (b.walls[i].gate && b.walls[i - 1].gate) b.walls[i].gate = false;
            if (!b.walls.Exists(w => w.gate) && b.walls.Count > 0)
            {
                // no worn path yet: a gate toward the fields
                Vector2 toward = b.fields.Count > 0 ? b.fields[0].centre : b.camp + Vector2.right;
                WallPiece g = null; float bd = 1e9f; foreach (var w in b.walls) { float d = Vector2.Distance(w.Mid, toward); if (d < bd) { bd = d; g = w; } }
                g.gate = true;
            }
        }

        void DitchAlong(Band b, WallPiece w)
        {
            // the ditch outside, the bank thrown up inside it
            var outward = (w.Mid - b.camp).normalized;
            digs.Add(new Dig { cell = w.Mid + outward * 1.2f, radius = 1.1f, metres = .7f, mode = 1 });
            digs.Add(new Dig { cell = w.Mid - outward * .2f, radius = 1.0f, metres = .45f, mode = 0, mat = 1 });
        }

        /// <summary>The spot near the village that sees the most approach points nobody watches yet.</summary>
        Tower PlaceTower(Band b)
        {
            const int A = 24; float ringKm = 1.6f;
            var targets = new Vector2[A]; var watched = new bool[A];
            for (int k = 0; k < A; k++)
            {
                float a = k * 6.2831853f / A;
                targets[k] = b.camp + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (ringKm * 1000f / TerrariumSim.CellSize);
            }
            foreach (var tw in b.towers) for (int k = 0; k < A; k++) if (Sees(tw.pos, 12, targets[k])) watched[k] = true;
            Tower best = null; int bestN = 0;
            for (int s = 0; s < 40; s++)
            {
                float a = R() * 6.283f, rr = 4 + R() * (CoreRadius(b) + 30);
                var p = b.camp + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rr;
                int c = st.Cell(p); if (st.Water(c) || !st.Free(c) || st.Slope(c) > .5f) continue;
                int n = 0; for (int k = 0; k < A; k++) if (!watched[k] && Sees(p, 12, targets[k])) n++;
                if (n > bestN) { bestN = n; best = new Tower { pos = p, sees = n / (float)A }; }
            }
            return bestN >= 3 ? best : null;
        }

        /// <summary>Line of sight over the land grid from a point (eye height in metres) to the ground at another.</summary>
        bool Sees(Vector2 from, float eye, Vector2 to)
        {
            float h0 = land.height[land.Index(from)] + eye, h1 = land.height[land.Index(to)] + 2;
            float d = Vector2.Distance(from, to); int steps = Mathf.Max(4, Mathf.CeilToInt(d / land.Cells));
            for (int i = 1; i < steps; i++)
            {
                float f = i / (float)steps;
                float hg = land.height[land.Index(Vector2.Lerp(from, to, f))];
                if (hg > Mathf.Lerp(h0, h1, f)) return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- in battle
        /// <summary>How much the defences multiply a village's strength, and how often watchmen give warning.</summary>
        float DefenceFactor(Band b)
        {
            float f = 1;
            f *= b.WallLevel switch { WallKind.Bank => 1.35f, WallKind.Palisade => 1.9f, WallKind.Stone => 3.2f, _ => 1 };
            f *= 1 + .12f * b.towers.Count;
            return f;
        }

        /// <summary>After a raid: captives, and a beaten village may submit to its enemy.</summary>
        void AfterRaid(Relation r, Band from, Band to, bool won, int day)
        {
            if (!won) { from.raidsLost++; to.raidsLost = 0; return; }
            to.raidsSuffered++; to.raidsLost++;
            // a captive or two: young people taken home, who bring their crafts with them
            if (R() < .45f)
            {
                Person cap = null; Household ch = null;
                foreach (var h in to.households) foreach (var p in h.members) if (p.age >= 8 && p.age < 22 && p.partner == null && p.trip == null && (cap == null || R() < .3f)) { cap = p; ch = h; }
                if (cap != null && from.households.Count > 0)
                {
                    ch.members.Remove(cap);
                    var nh = from.households[(int)(R() * from.households.Count)];
                    nh.members.Add(cap); cap.home = nh; cap.pos = from.camp;
                    if ((cap.knows & ~from.tribe.techs) != 0) { from.tribe.techs |= cap.knows; chronicle?.Invoke($"A captive taken by the {from.name} knew crafts they did not"); }
                }
            }
            // submission: a village worn down by raids, much weaker than its enemy, gives in
            int fromStr = 0; foreach (var b2 in from.tribe.bands) fromStr += Men(b2);
            if (to.raidsLost >= 3 && Men(to) * DefenceFactor(to) < fromStr * .35f && day - r.warSince > 200 && R() < .5f)
            {
                var loser = to.tribe; var winner = from.tribe;
                loser.bands.Remove(to); winner.bands.Add(to);
                to.tribe = winner; to.raidsLost = 0;
                to.name = BandName(winner, to, land.Index(to.camp));
                foreach (var p in to.People()) p.knows |= winner.techs;
                loser.T_Add(Trait.Caution, .1f); loser.T_Add(Trait.Aggression, -.05f);
                Hist(loser, $"Beaten in war, the village at {Names.Place(land, land.Index(to.camp)).ToLowerInvariant()} submitted to the {winner.name}");
                Hist(winner, $"The village of the {loser.name} at {Names.Place(land, land.Index(to.camp)).ToLowerInvariant()} submitted to them");
                chronicle?.Invoke($"Beaten in war, the village of the {loser.name} at {Names.Place(land, land.Index(to.camp)).ToLowerInvariant()} has submitted to the {winner.name}");
                if (loser.bands.Count == 0) { r.war = false; }
            }
        }
    }
}
