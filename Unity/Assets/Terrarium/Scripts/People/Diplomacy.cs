using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>How two peoples stand with each other, from the first meeting on.</summary>
    public enum Stance { Strangers, AtWar, Hostile, Wary, Neutral, Friendly, Allied }

    public sealed class Relation
    {
        public Tribe a, b;
        public bool met, trading, war;
        public float standing;             // -1 bitter enemies .. 1 close allies
        public int metDay, warSince = -1, lastTrade = -999, lastRaid = -999;
        public int dead;                   // lives lost between them in this war
        public int grudge;                 // days the standing has stayed bitter
        public Tribe aggressor;
        public string last = "";           // the latest thing that happened between them
        public Stance Stance => !met ? Stance.Strangers : war ? Stance.AtWar : standing > .6f ? Stance.Allied : standing > .25f ? Stance.Friendly
                              : standing > -.1f ? Stance.Neutral : standing > -.4f ? Stance.Wary : Stance.Hostile;
        public Tribe Other(Tribe t) => t == a ? b : a;
    }

    public enum JourneyKind { Move, Settlers, Kin, Begging, Trade, Raid }

    /// <summary>People sent from one place to another: carriers, traders, beggars, settlers, raiders.</summary>
    public sealed class Journey
    {
        public JourneyKind kind; public Tribe tribe;
        public Band from, to;
        public Vector2 a, b;               // cells
        public float start, days;          // in days of the simulation
        public bool returns, resolved;
        public int craft;                  // by water: the kind of boat they go in (0 on foot)
        public readonly List<Person> people = new List<Person>();
        public Action arrive;              // what happens when they get there
        public float Progress(float now) => Mathf.Clamp01((now - start) / Mathf.Max(.01f, days));
        /// <summary>0 at home, 1 at the far end (out and back for a round trip).</summary>
        public float Along(float now) { float f = Progress(now); return returns ? (f < .5f ? f * 2 : 2 - f * 2) : f; }
    }

    public sealed partial class Society
    {
        readonly Dictionary<int, Relation> relations = new Dictionary<int, Relation>();
        public readonly List<Journey> journeys = new List<Journey>();
        public float Now { get; private set; }   // today, with the time of day, in days
        int today;

        public Relation Rel(Tribe x, Tribe y)
        {
            int i = Mathf.Min(x.id, y.id), j = Mathf.Max(x.id, y.id), key = i * 64 + j;
            if (!relations.TryGetValue(key, out var r)) { r = new Relation { a = x.id < y.id ? x : y, b = x.id < y.id ? y : x }; relations[key] = r; }
            return r;
        }
        public IEnumerable<Relation> Relations => relations.Values;

        // ---------------------------------------------------------------- journeys
        Journey Send(JourneyKind kind, Band from, Band to, Vector2 a, Vector2 b, int n, bool returns, Action arrive)
        {
            var j = new Journey { kind = kind, tribe = from.tribe, from = from, to = to, a = a, b = b, start = Now, returns = returns, arrive = arrive };
            float km = Vector2.Distance(a, b) * TerrariumSim.CellSize / 1000f;
            // about 22 km a day on foot, a third more on made roads; by water a boat is faster still
            float speed = 22f * (1 + .35f * RoadShare(a, b));
            int craft = Craft(from.tribe);
            if (craft > 0 && kind != JourneyKind.Move && kind != JourneyKind.Settlers && WaterShare(a, b) > .25f) { j.craft = craft; speed = 22f * (craft >= 3 ? 2.6f : craft == 2 ? 1.8f : 1.3f); }
            j.days = Mathf.Max(1, km / speed * (returns ? 2 : 1) * (j.craft > 0 ? 1 : RouteFactor(from, a, b))) + (returns ? .6f : 0);   // and a night there
            if (n > 0)
            {
                var pick = new List<Person>();
                foreach (var p in from.People()) if (p.trip == null && p.age >= 16 && !p.Elder && (kind != JourneyKind.Raid || !p.female)) pick.Add(p);
                pick.Sort((x, y) => (x.id * 7919 % 13).CompareTo(y.id * 7919 % 13));
                for (int k = 0; k < pick.Count && j.people.Count < n; k++) { pick[k].trip = j; pick[k].work = Work.Travel; j.people.Add(pick[k]); }
                if (j.people.Count == 0 && kind != JourneyKind.Move && kind != JourneyKind.Settlers) return null;
            }
            journeys.Add(j);
            return j;
        }

        void Journeys()
        {
            for (int k = journeys.Count - 1; k >= 0; k--)
            {
                var j = journeys[k];
                float f = j.Progress(Now);
                if (!j.resolved && f >= (j.returns ? .5f : 1f))
                {
                    j.resolved = true; j.arrive?.Invoke();
                    if (j.kind != JourneyKind.Move && j.kind != JourneyKind.Settlers) Contact(j.from, j.to);   // strangers bring their sicknesses with them
                }
                if (f >= 1)
                {
                    foreach (var p in j.people) if (p.trip == j) { p.trip = null; p.work = Work.Camp; }
                    j.people.Clear();
                }
                if (Now > j.start + j.days + 4) journeys.RemoveAt(k);   // the overlay shows a finished trip fading for a few days
            }
        }

        static float Km(Vector2 a, Vector2 b) => Vector2.Distance(a, b) * TerrariumSim.CellSize / 1000f;

        void Closest(Tribe x, Tribe y, out Band bx, out Band by, out float km)
        {
            bx = by = null; km = 1e9f;
            foreach (var p in x.bands) foreach (var q in y.bands) { float d = Km(p.camp, q.camp); if (d < km) { km = d; bx = p; by = q; } }
        }

        static int Men(Band b) { int n = 0; foreach (var p in b.People()) if (!p.female && p.age >= 16 && !p.Elder && p.trip == null) n++; return n; }

        // ---------------------------------------------------------------- between peoples
        /// <summary>Every ten days: who has met whom, how crowding and temperament move their standing,
        /// when they start to trade, and when a quarrel becomes a war (and the war a weary peace).</summary>
        void Diplomacy(int day)
        {
            for (int i = 0; i < tribes.Count; i++)
                for (int k = i + 1; k < tribes.Count; k++)
                {
                    Tribe A = tribes[i], B = tribes[k];
                    Closest(A, B, out var ba, out var bb, out float km);
                    if (ba == null) continue;
                    var r = Rel(A, B);
                    float aggr = (A.T(Trait.Aggression) + B.T(Trait.Aggression)) * .5f, trade = (A.T(Trait.Trade) + B.T(Trait.Trade)) * .5f;
                    float caution = (A.T(Trait.Caution) + B.T(Trait.Caution)) * .5f, curious = (A.T(Trait.Curiosity) + B.T(Trait.Curiosity)) * .5f;
                    if (!r.met)
                    {
                        if (km > 8 + 6 * curious) continue;
                        r.met = true; r.metDay = day;
                        r.standing = Mathf.Clamp((trade - aggr) * .7f + (curious - .5f) * .3f + (R() - .5f) * .3f, -.5f, .5f);
                        Note(r, $"The {A.name} and the {B.name} met for the first time" + (r.standing > .2f ? ", and parted friends" : r.standing < -.2f ? ", and did not trust each other" : ""));
                    }
                    // temperament pulls the standing toward where these two peoples naturally sit
                    float natural = (trade - aggr) * .6f + .05f + (A.culture.faith == B.culture.faith ? .08f : 0);   // one faith draws peoples together
                    r.standing += (natural - r.standing) * .025f;
                    // crowding: camps and fields close to the other people's breed quarrels over game, wood and land
                    float press = 0;
                    foreach (var p in A.bands) foreach (var q in B.bands) press += Mathf.Clamp01((4f - Km(p.camp, q.camp)) / 4f);
                    r.standing -= press * .009f * (.4f + aggr) * (r.trading ? .6f : 1);
                    if (press > .3f && R() < .05f) Note(r, $"The {A.name} and the {B.name} quarrel over " + (ba.settled && bb.settled ? "fields and woodland" : ba.settled || bb.settled ? "game and woodland" : "hunting grounds"));
                    r.standing = Mathf.Clamp(r.standing, -1, 1);

                    // trade: friendly, open-handed peoples within a few days' walk
                    // boats carry trade farther: plank boats and ships reach partners across the water
                    float reach = 20 + 8 * Mathf.Max(Craft(A), Craft(B)) * Mathf.Clamp01(WaterShare(ba.camp, bb.camp) * 3);
                    bool canTrade = !r.war && r.standing > .12f && Mathf.Min(A.T(Trait.Trade), B.T(Trait.Trade)) > .28f && km < reach;
                    if (canTrade && !r.trading) { r.trading = true; Note(r, $"The {A.name} and the {B.name} began to trade"); }
                    else if (r.trading && (r.war || r.standing < -.05f || km > reach + 6)) { r.trading = false; Note(r, $"Trade between the {A.name} and the {B.name} has ceased"); }
                    bool market = HasMarket(ba) || HasMarket(bb);
                    if (r.trading && day - r.lastTrade > (55 - 30 * trade) / (market ? 1.6f : 1)) SendTraders(r, ba, bb, day);

                    // war: bitter standing and a fierce people
                    var hot = A.T(Trait.Aggression) >= B.T(Trait.Aggression) ? A : B;
                    r.grudge = r.standing < -.55f ? r.grudge + 10 : 0;   // a war needs a grudge that has lasted a season or more
                    if (!r.war && r.grudge >= 90 && hot.T(Trait.Aggression) > .5f && R() < .08f + .2f * hot.T(Trait.Aggression))
                    {
                        r.war = true; r.warSince = day; r.dead = 0; r.aggressor = hot; r.trading = false;
                        Note(r, $"The {hot.name} have taken up arms against the {r.Other(hot).name}");
                    }
                    else if (r.war && day - r.warSince > 240 && R() < .04f + .12f * caution + .02f * r.dead)
                    {
                        r.war = false; r.standing = -.3f;
                        A.T_Add(Trait.Caution, .05f); B.T_Add(Trait.Caution, .05f);
                        Note(r, $"The {A.name} and the {B.name} have made peace after {r.dead} deaths");
                    }
                    if (r.war && day - r.lastRaid > 70 - 40 * r.aggressor.T(Trait.Aggression))
                    {
                        // the aggressor raids most, but the wronged side hits back too
                        var from = R() < .7f ? r.aggressor : r.Other(r.aggressor);
                        SendRaid(r, from == A ? ba : bb, from == A ? bb : ba, day);
                    }
                }
        }

        void Note(Relation r, string s)
        {
            r.last = s; chronicle?.Invoke(s);
            if (s.Contains("first time") || s.Contains("began to trade") || s.Contains("taken up arms") || s.Contains("made peace") || s.Contains("has ceased") || s.Contains("gave grain") || s.Contains("turned away"))
            { Hist(r.a, s); Hist(r.b, s); }
        }

        void SendTraders(Relation r, Band x, Band y, int day)
        {
            r.lastTrade = day;
            // the more open-handed people goes to the other
            Band from = x.tribe.T(Trait.Trade) >= y.tribe.T(Trait.Trade) ? x : y, to = from == x ? y : x;
            if (from.moving || to.moving) return;
            Send(JourneyKind.Trade, from, to, from.camp, to.camp, 2 + (int)(R() * 2), true, () =>
            {
                if (to.households.Count == 0 || from.households.Count == 0) return;
                // grain for meat and hides: each side ends up with a little more than it gave
                bool market = HasMarket(from) || HasMarket(to);
                float swap = Mathf.Min(180, Mathf.Min(from.food, to.food) * .04f) * (market ? 1.5f : 1);
                from.food += swap * .5f; to.food += swap * .5f;
                r.standing = Mathf.Min(1, r.standing + .04f);
                SwapGoods(from, to); if (market) SwapGoods(from, to);
                // partners look after each other: a full granary sends grain home with traders from a hungry place
                Band rich = from.food >= to.food ? from : to, poor = rich == from ? to : from;
                float pn = 0; foreach (var p in poor.People()) pn += p.Need;
                float rn = 0; foreach (var p in rich.People()) rn += p.Need;
                if (pn > 0 && poor.food < pn * 20 && rich.food > rn * 200)
                {
                    float give = Mathf.Min((rich.food - rn * 200) * .15f, pn * 40);
                    rich.food -= give; poor.food += give; r.standing = Mathf.Min(1, r.standing + .05f);
                    Note(r, $"The {rich.name} sent grain to their hungry trading partners, the {poor.name}");
                }
                LearnFrom(to, from.tribe); LearnFrom(from, to.tribe);
                bool fromFarms = from.settled, toFarms = to.settled;
                string goods = fromFarms && !toFarms ? "grain for meat and hides" : !fromFarms && toFarms ? "hides and meat for grain" : "flint and hides";
                if (R() < .1f) Note(r, $"Traders of the {from.name} exchanged {goods} with the {to.name}");
                else r.last = $"Traders of the {from.name} visited the {to.name}";
            });
        }

        void SendRaid(Relation r, Band from, Band to, int day)
        {
            if (from.moving || to.moving) return;
            r.lastRaid = day;
            int men = Men(from); if (men < 2) return;
            int n = Mathf.Clamp(Mathf.RoundToInt(men * (.3f + .3f * from.tribe.T(Trait.Aggression))), 2, 10);
            var j = Send(JourneyKind.Raid, from, to, from.camp, to.camp, n, true, null);
            if (j == null) return;
            j.arrive = () =>
            {
                if (to.households.Count == 0) return;
                float att = j.people.Count * (.6f + from.tribe.T(Trait.Aggression)) * (.8f + .4f * R());
                float def = Men(to) * (.6f + to.tribe.T(Trait.Caution)) * (to.settled ? 1.25f : 1f) * DefenceFactor(to) * (.8f + .4f * R());
                bool won = att > def;
                int theirDead = won ? 1 + (int)(R() * 2.5f) : (int)(R() * 1.6f), ourDead = won ? (int)(R() * 1.3f) : 1 + (int)(R() * 2);
                theirDead = Kill(to, theirDead, false); ourDead = KillRaiders(j, ourDead);
                r.dead += theirDead + ourDead; r.standing = Mathf.Max(-1, r.standing - .06f);
                if (won)
                {
                    float loot = Mathf.Min(to.food * .25f, j.people.Count * 60);
                    to.food -= loot; from.food += loot;
                    Note(r, $"Raiders of the {from.name} fell on the {to.name}, carried off food" + (theirDead > 0 ? $" and killed {theirDead}" : ""));
                }
                else Note(r, $"The {to.name} drove off raiders of the {from.name}" + (ourDead > 0 ? $"; {ourDead} raiders fell" : "") + (to.WallLevel >= WallKind.Palisade ? " at their walls" : ""));
                AfterRaid(r, from, to, won, today);
            };
        }

        int Kill(Band b, int n, bool hunger)
        {
            int k = 0;
            foreach (var h in b.households.ToArray())
                foreach (var p in h.members.ToArray())
                    if (k < n && !p.female && p.age >= 16 && p.trip == null && R() < .5f) { Die(p, h, hunger); k++; }
            return k;
        }

        int KillRaiders(Journey j, int n)
        {
            int k = 0;
            foreach (var p in j.people.ToArray())
                if (k < n && p.home != null) { j.people.Remove(p); p.trip = null; Die(p, p.home, false); k++; }
            return k;
        }

        // ---------------------------------------------------------------- territory, for the overlay
        /// <summary>Per land block: which people's ground it is (index + 1, 0 for nobody), how clearly
        /// (lead over the runner-up, 0..1), how strongly, and whether peoples at war both claim it.</summary>
        public byte[] terrOwner; public float[] terrMargin, terrStrength, terrWar;
        public int territoryVersion;

        void Territory()
        {
            int G = land.G, n = G * G;
            if (terrOwner == null || terrOwner.Length != n) { terrOwner = new byte[n]; terrMargin = new float[n]; terrStrength = new float[n]; terrWar = new float[n]; }
            var best = new float[n]; var second = new float[n]; var owner = new int[n]; var secondOwner = new int[n];
            var mine = new float[n];
            for (int i = 0; i < n; i++) owner[i] = secondOwner[i] = -1;
            foreach (var t in tribes)
            {
                Array.Clear(mine, 0, n);
                foreach (var b in t.bands)
                {
                    // a village holds its fields and woodlots; a band ranges further but more thinly
                    float km = b.settled ? 2.0f + .22f * Mathf.Sqrt(b.Count) : 2.7f + .03f * b.Count;
                    float strength = b.settled ? 1f : .8f;
                    int rb = Mathf.CeilToInt(km * 1000f / land.BlockM), c = land.Index(b.camp), cx = c % G, cy = c / G;
                    for (int y = Math.Max(0, cy - rb); y <= Math.Min(G - 1, cy + rb); y++)
                        for (int x = Math.Max(0, cx - rb); x <= Math.Min(G - 1, cx + rb); x++)
                        {
                            float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / rb;
                            if (d >= 1) continue;
                            float v = strength * Mathf.Sqrt(1 - d);
                            int i = y * G + x;
                            if (land.IsWater(i)) v *= .5f;
                            if (v > mine[i]) mine[i] = v;
                        }
                }
                for (int i = 0; i < n; i++)
                {
                    float v = mine[i]; if (v <= 0) continue;
                    if (v > best[i]) { second[i] = best[i]; secondOwner[i] = owner[i]; best[i] = v; owner[i] = t.id; }
                    else if (v > second[i]) { second[i] = v; secondOwner[i] = t.id; }
                }
            }
            var byId = new Tribe[64]; foreach (var t in tribes) byId[t.id & 63] = t;
            for (int i = 0; i < n; i++)
            {
                terrOwner[i] = (byte)(owner[i] + 1);
                terrMargin[i] = best[i] - second[i];
                terrStrength[i] = best[i];
                float w = 0;
                if (owner[i] >= 0 && secondOwner[i] >= 0)
                {
                    Tribe ta = byId[owner[i] & 63], tb = byId[secondOwner[i] & 63];
                    if (ta != null && tb != null && ta != tb && Rel(ta, tb).war) w = Mathf.Clamp01((second[i] - .3f) * 4f);   // the strip both sides really hold
                }
                terrWar[i] = w;
            }
            territoryVersion++;
        }
    }
}
