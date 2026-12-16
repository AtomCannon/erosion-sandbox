using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    public enum Work : byte { Camp, Gather, Hunt, Fish, Wood, Travel, Farm, Build, Prospect, Mine, Craft }

    /// <summary>Personality traits, 0..1. They tilt choices; they never override hunger.</summary>
    public enum Trait { Aggression, Caution, Industry, Trade, Curiosity, Tradition, Seafaring, Cohesion }

    public sealed class Person
    {
        public int id; public string name;
        public float age; public bool female;
        public float health = 1, energy = .9f, skill = .5f;
        public Household home; public Person partner, mother;
        public float lastBirth = -99;      // in years of the simulation
        public Work work; public Vector2 pos, site; public Herd quarry;
        public Journey trip;               // away from home: trading, carrying, raiding
        public Tech knows; public bool taught;   // crafts this person knows; whether they have learned their household's yet
        public Vector2 jitter;             // where around the camp this person sits
        public Bridge via; public Vector2 viaFor = new Vector2(-1, -1); public bool viaRev;   // the bridge on the way to work
        public bool alive = true;
        public bool Child => age < 14;
        public bool Elder => age >= 55;
        public bool Worker => !Child && !Elder || (age >= 9 && age < 14);   // the hungry and sick still go out; they just bring back less
        public float Need => age < 3 ? .35f : age < 10 ? .6f : age < 14 ? .85f : Elder ? .85f : 1f;
    }

    public sealed class Household
    {
        public readonly List<Person> members = new List<Person>();
        public Vector2 hutOffset;          // hut position relative to the camp (cells)
        public float hutYaw;
        public Building house;             // a farming family's longhouse, once raised
    }

    public sealed class Band
    {
        public Tribe tribe; public string name;
        public Vector2 camp, from;         // camp centre (cells); where a move started
        public readonly List<Household> households = new List<Household>();
        public float food = 60, wood = 20; // stores, person-days of food and days of firewood
        public float huntPressure;         // recent hunting nearby (animals grow wary)
        public int campSince, moveDay = -1, lastEval;
        public bool moving; public Vector2 nextCamp;
        public float lastYield;            // food brought in yesterday per worker
        // farming villages
        public bool settled;
        public readonly List<Building> buildings = new List<Building>();
        public readonly List<Field> fields = new List<Field>();
        public readonly List<Project> projects = new List<Project>();
        public float harvest; public int yearTurned = -999, harvestYear = -999;
        // goods and works
        public readonly float[] goods = new float[Society.GoodCount];
        public readonly List<Mine> mines = new List<Mine>();
        public int clayCheck; public bool clayNear;
        // defences
        public readonly List<WallPiece> walls = new List<WallPiece>();
        public readonly List<WallPiece> oldWalls = new List<WallPiece>();   // an outgrown ring, being taken down
        public readonly List<Tower> towers = new List<Tower>();
        public float wallRadius; public int raidsSuffered, raidsLost, wetDays;
        public int founded;                // day the band or village began
        public readonly List<int> popHist = new List<int>();   // people, month by month
        public readonly Dictionary<int, int> crossings = new Dictionary<int, int>();   // stream crossings noticed, and when
        public int sickDays, feverDead, immuneUntil;   // a fever running through the village, its toll, and how long survivors resist it
        public WallKind wallLevelBefore;   // while a wider ring is being built, the old one still stands
        public WallKind WallLevel { get { var k = WallKind.None; foreach (var w in walls) if (w.kind > k) k = w.kind; return walls.Count > 0 && k == WallKind.None ? wallLevelBefore : k; } }
        public int Count { get { int c = 0; foreach (var h in households) c += h.members.Count; return c; } }
        public IEnumerable<Person> People() { foreach (var h in households) foreach (var p in h.members) yield return p; }
    }

    public sealed class Tribe
    {
        public int id;                     // stable index, for relations and the territory map
        public string name; public Color color; public string era = "Foragers";
        public bool farming;               // knows how to sow and keep fields
        public int lastBegged = -999;      // day the tribe last went to strangers for food
        public Tech techs;                 // what someone alive among them knows
        public int oreNews;                // ores whose first find has been told
        public readonly Dictionary<int, Find> finds = new Dictionary<int, Find>();   // what they have found, or looked for in vain, by land block
        public readonly float[] traits = new float[8];
        public readonly Culture culture = new Culture();
        public readonly List<int> popHist = new List<int>();   // people, month by month
        public readonly List<Band> bands = new List<Band>();
        public Band capital;               // the seat of the leader and the council, once there are villages
        public bool[] known;               // blocks someone has seen
        public float[] floods;             // blocks where floods drove the tribe out
        public float T(Trait t) => (int)t < traits.Length ? traits[(int)t] : .5f;
        public void T_Add(Trait t, float d) => traits[(int)t] = Mathf.Clamp01(traits[(int)t] + d);   // temperament drifts with what happens to a people
        public int Count { get { int c = 0; foreach (var b in bands) c += b.Count; return c; } }
    }

    /// <summary>
    /// Forager bands: every person is simulated. Each day adults choose between gathering, hunting,
    /// fishing and fetching firewood by what they expect to bring home, children help near camp, and
    /// the band eats from its stores. People are born, marry, age and die; bands move camp with the
    /// seasons and the food, flee floods and fires, and split when they grow too big.
    /// </summary>
    public sealed partial class Society
    {
        public readonly List<Tribe> tribes = new List<Tribe>();
        readonly Land land; readonly Wildlife wild; readonly TerrariumSim sim; readonly Rng rng;
        int nextId;
        public int births, deaths, starved;
        public uint RandomState => rng.State;
        public double gatheredFood, fishFood, gameFood, grainFood, requiredFood, missingFood, spoilage;
        [NonSerialized] public Action<string> chronicle;

        public Society(TerrariumSim sim, Land land, Wildlife wild, int seed) { this.sim = sim; this.land = land; this.wild = wild; rng = new Rng(seed * 13 + 5); }

        public IEnumerable<Band> AllBands { get { foreach (var t in tribes) foreach (var b in t.bands) yield return b; } }
        public int Population { get { int c = 0; foreach (var t in tribes) c += t.Count; return c; } }
        public int BandCount { get { int c = 0; foreach (var t in tribes) c += t.bands.Count; return c; } }
        float R() => rng.Next();
        float Years => (float)(sim.LifeSeconds / sim.Climate.yearLength);
        int BlocksFor(float metres) => Mathf.Max(2, Mathf.RoundToInt(metres / land.BlockM));

        // ---------------------------------------------------------------- founding
        static readonly Color[] Palette =
        {
            new Color(.72f, .30f, .22f), new Color(.22f, .45f, .70f), new Color(.80f, .62f, .20f), new Color(.40f, .62f, .30f),
            new Color(.58f, .34f, .62f), new Color(.20f, .62f, .62f), new Color(.82f, .45f, .55f), new Color(.55f, .50f, .42f)
        };

        public void Found(int tribeCount, int farmingTribes = 0, bool fitToLand = true)
        {
            tribes.Clear(); births = deaths = starved = 0; relations.Clear(); journeys.Clear();
            int G = land.G;
            var taken = new List<Vector2>();
            // A family starts with two adults, dependents and sometimes an elder.
            // Allow 3.25 adult rations per household-day including dependents.
            // Budget one lean season of storage loss at the dried food rate.
            int foragers = Mathf.Max(1, tribeCount - farmingTribes);
            double kept = Math.Pow(DriedRetention, SeasonDayClock.DaysPerYear / 4.0);
            int families = Mathf.Max(1, (int)(land.AnnualWildFood() * kept /
                (SeasonDayClock.DaysPerYear * 3.25 * foragers)));
            for (int t = 0; t < tribeCount; t++)
            {
                var tr = new Tribe { id = t, name = Names.Tribe(rng), color = Palette[t % Palette.Length] };
                // farming peoples alternate with foragers, so the two meet
                if (farmingTribes > 0 && st != null && (t % 2 == 1 ? t / 2 < farmingTribes : (t / 2) + tribeCount / 2 < farmingTribes)) { tr.farming = true; tr.era = "Early farmers"; }
                for (int k = 0; k < tr.traits.Length; k++) tr.traits[k] = Mathf.Clamp01(.5f + (R() - .5f) * .8f);
                tr.known = new bool[G * G]; tr.floods = new float[G * G];
                // a homeland well away from the other tribes
                Vector2 home = Vector2.zero; float bestS = -1e9f;
                for (int s = 0; s < 220; s++)
                {
                    int i = (int)(R() * G * G); if (land.IsWater(i) || land.slope[i] > .45f) continue;
                    var c = land.Center(i);
                    float sep = 1e9f; foreach (var o in taken) sep = Mathf.Min(sep, Vector2.Distance(o, c));
                    float sc = (tr.farming ? FarmScore(tr, null, i) : CampScore(tr, null, i, false)) + Mathf.Min(sep, sim.N * .45f) / sim.N * 6;
                    if (sc > bestS) { bestS = sc; home = c; }
                }
                taken.Add(home);
                Reveal(tr, land.Index(home), BlocksFor(7000));
                tribes.Add(tr);
                int homeBlock = land.Index(home);
                // Avoid putting a second village on top of the first if its search
                // radius cannot fit on the map. The old founding pattern remains a stress fixture.
                int bands = fitToLand && ((!tr.farming && families < 8) ||
                    (sim.N - 1) * TerrariumSim.CellSize * Mathf.Sqrt(2) < 2500) ? 1 : 2;
                for (int b = 0; b < bands; b++)
                {
                    var band = new Band { tribe = tr };
                    int at = b == 0 ? land.Index(home) : tr.farming ? FarmSite(tr, band, land.Index(home), BlocksFor(5000), BlocksFor(2500)) : BestCamp(tr, band, land.Index(home), BlocksFor(5000), BlocksFor(2500));
                    if (at < 0 && fitToLand && b > 0) { BeginCulture(tr, homeBlock); break; }
                    if (at < 0) at = land.Index(home);
                    band.camp = land.Center(at) + new Vector2(R() - .5f, R() - .5f) * land.Cells * .5f;
                    band.name = BandName(tr, band, at);
                    int hh = 4 + (int)(R() * 3);
                    if (fitToLand && !tr.farming) hh = Mathf.Min(hh, families / bands);
                    for (int h = 0; h < hh; h++) band.households.Add(NewFamily(band));
                    foreach (var p in band.People()) p.pos = band.camp + p.jitter;
                    band.food = band.Count * 45;   // what is left of the winter stores
                    tr.bands.Add(band);
                    if (b == bands - 1) BeginCulture(tr, homeBlock);
                    if (tr.farming) { Settle(tr, band, at, true); band.food = band.Count * 170; foreach (var p in band.People()) if (p.age >= 12) p.knows |= Tech.Pottery; tr.techs |= Tech.Pottery; }   // last year's grain, to see them to harvest
                }
            }
        }

        Person NewPerson(float age, bool female, Household h)
        {
            var p = new Person { id = nextId++, age = age, female = female, home = h, skill = Mathf.Clamp01(.25f + age * .02f + (R() - .5f) * .3f) };
            p.name = Names.Person(rng, female);
            p.jitter = Jitter();
            h.members.Add(p); return p;
        }

        Vector2 Jitter() { float a = R() * 6.283f, r = 2 + R() * 5; return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r; }

        Household NewFamily(Band band)
        {
            var h = new Household(); PlaceHut(band, h);
            float ma = 18 + R() * 20, fa = Mathf.Max(16, ma - 2 + (R() - .5f) * 8);
            var man = NewPerson(ma, false, h); var woman = NewPerson(fa, true, h);
            man.partner = woman; woman.partner = man;
            int kids = (int)(R() * Mathf.Min(5, (fa - 16) / 3f + 1));
            for (int k = 0; k < kids; k++) { var c = NewPerson(R() * Mathf.Min(14, fa - 16), R() < .5f, h); c.mother = woman; }
            woman.lastBirth = Years - R() * 2;
            if (R() < .3f) NewPerson(55 + R() * 12, R() < .6f, h);
            return h;
        }

        void PlaceHut(Band band, Household h)
        {
            float a = R() * 6.283f, r = 3 + R() * 4 + band.households.Count * .6f;
            h.hutOffset = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            h.hutYaw = Mathf.Atan2(-h.hutOffset.x, -h.hutOffset.y);   // door toward the fire
        }

        void Reveal(Tribe t, int centre, int r)
        {
            int G = land.G, x0 = centre % G, y0 = centre / G;
            for (int y = Math.Max(0, y0 - r); y <= Math.Min(G - 1, y0 + r); y++)
                for (int x = Math.Max(0, x0 - r); x <= Math.Min(G - 1, x0 + r); x++)
                    if ((x - x0) * (x - x0) + (y - y0) * (y - y0) <= r * r) t.known[y * G + x] = true;
        }

        // ---------------------------------------------------------------- choosing a camp
        /// <summary>How good a block is for a camp, from what the tribe knows.</summary>
        float CampScore(Tribe t, Band self, int i, bool winter)
        {
            if (land.IsShallowWater(i) || land.fire[i] > .5f) return -99;
            float sl = land.slope[i];
            if (sl > .4f) return -50;
            int rg = BlocksFor(2000), rf = BlocksFor(2500), rh = BlocksFor(5000);
            float food = land.SumAround(land.plantFood, i, rg) * .5f
                       + land.SumAround(land.fish, i, rf) * (.25f + .5f * t.T(Trait.Seafaring)) * .3f
                       + land.SumAround(land.forage, i, rh) * 3f;
            float s = Mathf.Log(1 + food) * 2;
            s -= sl * 6;                                                      // flat ground
            s -= Mathf.Max(0, land.waterDist[i] - 3) * .25f;                  // water close by
            // flood risk: low ground right beside water, and places the tribe has been flooded out of
            float above = 99; int G = land.G, x0 = i % G, y0 = i / G;
            for (int y = Math.Max(0, y0 - 3); y <= Math.Min(G - 1, y0 + 3); y++)
                for (int x = Math.Max(0, x0 - 3); x <= Math.Min(G - 1, x0 + 3); x++)
                { int j = y * G + x; if (land.IsShallowWater(j)) above = Mathf.Min(above, land.height[i] - (land.height[j] + land.water[j])); }
            s -= Mathf.Clamp01((3 - above) / 3f) * (1.5f + 2 * t.T(Trait.Caution));
            s -= t.floods[i] * 3;
            // a little height over the surroundings for the cautious: a view of the approaches
            float rel = land.height[i] - (land.height[Math.Max(0, i - 4)] + land.height[Math.Min(G * G - 1, i + 4)]) * .5f;
            s += Mathf.Clamp(rel / 30f, -1, 1) * t.T(Trait.Caution) * .6f;
            s -= land.snow[i] * (winter ? 3 : 1);
            if (winter) s -= Mathf.Max(0, land.height[i] - sim.seaLevel - 300) * .004f;   // winter camps in the valleys
            s += (land.broad[i] + land.conifer[i]) * .6f;                    // shelter and firewood
            s -= Mathf.Max(0, -land.TempAt(i)) * .05f;
            // keep apart from other bands
            foreach (var b in AllBands)
            {
                if (b == self) continue;
                float d = Vector2.Distance(b.camp, land.Center(i)) * 6f / 1000f;
                if (d < 3) s -= (3 - d) * (b.tribe == t ? 1.2f : relations.Count > 0 && Rel(t, b.tribe).war ? 6f : 2.5f);
            }
            return s;
        }

        int BestCamp(Tribe t, Band self, int around, int radius, int minDist)
        {
            int G = land.G, x0 = around % G, y0 = around / G, best = -1; float bs = -1e9f;
            bool winter = sim.LifePhase > .66f;
            for (int s = 0; s < 90; s++)
            {
                float a = R() * 6.283f, r = minDist + R() * Mathf.Max(1, radius - minDist);
                int x = x0 + Mathf.RoundToInt(Mathf.Cos(a) * r), y = y0 + Mathf.RoundToInt(Mathf.Sin(a) * r);
                if (!land.Inside(x, y)) continue;
                int i = y * G + x; if (!t.known[i]) continue;
                float score = CampScore(t, self, i, winter);
                if (score <= -50) continue;
                float sc = score - r * .02f;
                if (sc > bs) { bs = sc; best = i; }
            }
            return best;
        }

        // ---------------------------------------------------------------- one day
        public void Day(int day, float phase)
        {
            float yrs = Years;
            bool winter = phase > .75f || phase < .03f;
            today = day; Now = day;
            Journeys();
            foreach (var t in tribes.ToArray())
            {
                foreach (var b in t.bands.ToArray()) BandDay(t, b, day, phase, winter, yrs);
                if (day % 5 == 0) ShareFood(t);
                if (day % 5 == 0) SeekHospitality(t, day);
                if (t.bands.Count == 0) { tribes.Remove(t); chronicle?.Invoke($"The {t.name} are no more"); }
            }
            if (day % 30 == 0) Marriages();
            if (day % 10 == 5) Diplomacy(day);
            if (day % 5 == 0) Territory();
            Floods();
            if (day % 365 == 180) SpreadFarming(day);
            UpdateKnowledge();
            if (day % 365 == 200) foreach (var t in tribes) Discover(t);
            if (day % 30 == 17) foreach (var t in tribes) CultureMonth(t, day);
            if (day % 30 == 23) { foreach (var t in tribes.ToArray()) PolityMonth(t, day); RoadsGrowOver(); }
            if (day % 30 == 11) Weather(day);
        }

        /// <summary>Kin look after kin: a band with food to spare carries some to a band of the same people that is going hungry.</summary>
        void ShareFood(Tribe t)
        {
            if (t.bands.Count < 2) return;
            foreach (var poor in t.bands)
            {
                if (poor.moving) continue;
                float need = 0; foreach (var p in poor.People()) need += p.Need;
                if (need <= 0 || poor.food > need * 4) continue;
                Band rich = null; float spare = 0;
                foreach (var o in t.bands)
                {
                    if (o == poor || o.moving) continue;
                    float on = 0; foreach (var p in o.People()) on += p.Need;
                    float s = o.food - (o.settled ? Reserve(o, on, sim.LifePhase) : on * 40);
                    if (s > spare && Vector2.Distance(o.camp, poor.camp) < 30000 / 6f) { spare = s; rich = o; }
                }
                if (rich == null) continue;
                float give = Mathf.Min(spare * .5f, need * 20);
                rich.food -= give;
                var to = poor;
                bool sent = !rich.moving && Send(JourneyKind.Kin, rich, poor, rich.camp, poor.camp, 2 + (int)(R() * 3), true, () => to.food += give * .9f) != null;   // a little is eaten on the way
                if (!sent) poor.food += give * .9f;
                if (R() < .25f) chronicle?.Invoke($"The {rich.name} carried food to their hungry kin, the {poor.name}");
            }
        }

        const float GrainRetention = .9993f;

        // Stores are depleted by spoilage before each meal. Sum the geometric
        // series backwards to budget the initial stock for a given eating period.
        static float StoredRations(float daily, float days) =>
            daily * (Mathf.Pow(GrainRetention, -days) - 1) / (1 - GrainRetention);

        static float Reserve(Band b, float need, float phase)
        {
            if (!b.settled) return need * 300;
            // Protect the lean season plus a month against a late harvest.
            // Until a substantial crop is actually growing, keep a full year.
            float crop = 0;
            foreach (var f in b.fields)
                if (f.stage == FieldStage.Growing || f.stage == FieldStage.Ripe)
                    crop += f.Ha * f.fert * f.health * PersonDaysPerHa;
            float days = phase < .66f && crop >= need * 180 ? (.66f - phase) * 365 + 30 : 365;
            return StoredRations(need, days);
        }

        /// <summary>Starving people go begging: a village of another people with a full granary may spare grain,
        /// the more readily the less warlike it is. Allow time for a reply before asking again.</summary>
        void SeekHospitality(Tribe t, int day)
        {
            if (day - t.lastBegged < 10) return;
            foreach (var poor in t.bands)
            {
                if (poor.moving) continue;
                float need = 0; foreach (var p in poor.People()) need += p.Need;
                if (need <= 0 || poor.food > need * 30) continue;
                Band host = null; float best = 0;
                foreach (var o in AllBands)
                {
                    if (o.tribe == t || !o.settled) continue;
                    float on = 0; foreach (var p in o.People()) on += p.Need;
                    float spare = o.food - Reserve(o, on, sim.LifePhase);
                    float d = Vector2.Distance(o.camp, poor.camp) * 6f / 1000f;
                    if (spare <= 0 || d > 20) continue;
                    var ro = Rel(t, o.tribe); if (ro.war) continue;
                    float sc = spare / (1 + d) * (1 + Mathf.Max(0, ro.standing) * 2 + (ro.trading ? 2 : 0));   // friends and trading partners first
                    if (sc > best) { best = sc; host = o; }
                }
                if (host == null) continue;
                t.lastBegged = day;
                var r = Rel(t, host.tribe);
                if (!r.met) { r.met = true; r.metDay = day; r.standing = 0; }
                var h2 = host; var pb = poor;
                float refuse = .85f - .6f * host.tribe.T(Trait.Aggression) + .4f * r.standing - (r.war ? 2 : 0);
                Send(JourneyKind.Begging, poor, host, poor.camp, host.camp, 2, true, () =>
                {
                    if (R() > refuse) { r.standing = Mathf.Max(-1, r.standing - .15f); Note(r, $"The {h2.name} turned away the starving {pb.name}"); return; }
                    if (h2.Count == 0 || pb.Count == 0 || r.war) return;
                    float hn = 0; foreach (var p in h2.People()) hn += p.Need;
                    float give = Mathf.Max(0, Mathf.Min((h2.food - Reserve(h2, hn, sim.LifePhase)) * .3f, need * 60));
                    if (give <= 0) return;
                    h2.food -= give; pb.food += give;
                    r.standing = Mathf.Min(1, r.standing + .2f);
                    Note(r, $"The {h2.name} gave grain to the starving {pb.name}");
                });
                return;
            }
        }

        /// <summary>A band is known by its people and its camp; two camps of one people by the same kind of place are told apart as upper and lower.</summary>
        string BandName(Tribe t, Band b, int block)
        {
            string place = Names.Place(land, block), name = t.name + " " + place;
            foreach (var o in t.bands)
                if (o != b && o.name != null && o.name.EndsWith(place))
                    return t.name + (land.height[block] > land.height[land.Index(o.camp)] ? " Upper " : " Lower ") + place;
            return name;
        }

        /// <summary>Where a fisher works: out on the water in a boat, or on the bank beside it.</summary>
        Vector2 FishSite(int block, bool boat)
        {
            var c0 = land.Center(block);
            if (st == null || st.plan == null) return c0 + new Vector2(R() - .5f, R() - .5f) * land.Cells;
            for (int k = 0; k < 16; k++)
            {
                var c = c0 + new Vector2(R() - .5f, R() - .5f) * land.Cells * 1.4f;
                bool w = st.Water(st.Cell(c));
                if (boat && w) return c;
                if (!boat && !w)
                    for (int d = 0; d < 4; d++)
                    {
                        float a = d * 1.5708f;
                        if (st.Water(st.Cell(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 2))) return c;
                    }
            }
            return c0 + new Vector2(R() - .5f, R() - .5f) * land.Cells;
        }

        // The original 2/3-block patches were calibrated on a 48 m grid.
        int GatherR => Mathf.Max(1, Mathf.RoundToInt(96f / land.BlockM));
        int FishR => Mathf.Max(1, Mathf.RoundToInt(144f / land.BlockM));
        const float GatherFrac = .08f, FishFrac = .05f;   // share of the patch one person can take in a day

        void BandDay(Tribe t, Band b, int day, float phase, bool winter, float yrs)
        {
            int here = land.Index(b.camp);
            b.huntPressure *= .96f;
            // danger: rising water or fire at the camp sends everyone off at once
            bool flood = land.water[here] > .15f, burning = false;
            for (int k = 0; k < 6 && !burning; k++)
            {
                int j = land.Index(b.camp + new Vector2(Mathf.Cos(k), Mathf.Sin(k)) * 60);
                if (land.fire[j] > 1) burning = true;
            }
            // a village under water for days gives up and rebuilds on higher ground, and remembers why
            if (b.settled && st != null)
            {
                b.wetDays = land.water[here] > .3f ? b.wetDays + 1 : Mathf.Max(0, b.wetDays - 1);
                if (b.wetDays > 10) { Abandon(t, b, day); return; }
            }
            if ((flood || burning) && !b.moving && !b.settled)
            {
                if (flood) t.floods[here] += 1;
                int to = BestCamp(t, b, here, BlocksFor(6000), BlocksFor(1500));
                if (to >= 0) { StartMove(b, to, day); chronicle?.Invoke(flood ? $"Floodwater drove the {b.name} from their camp" : $"Wildfire drove the {b.name} from their camp"); }
            }
            Sickness(t, b, day);
            if (b.moving)
            {
                if (day >= b.moveDay + 1) { b.moving = false; b.camp = b.nextCamp; b.campSince = day; b.name = BandName(t, b, land.Index(b.camp)); Reveal(t, land.Index(b.camp), BlocksFor(3000)); }
                Eat(b, winter); Life(t, b, yrs, phase);
                return;
            }

            // --- work: everyone able picks what should bring in the most today
            var workers = new List<Person>();
            foreach (var p in b.People()) { if (p.trip != null) { p.work = Work.Travel; continue; } p.work = Work.Camp; p.quarry = null; if (p.Worker && p.age >= 9) workers.Add(p); }
            if (b.settled && st != null) VillageDay(t, b, workers, day, phase);
            Industry(t, b, workers, day, phase);
            float tf = ToolFactor(b);
            int rg = BlocksFor(2200), rf = BlocksFor(2800);
            // a forager works a patch of several hectares in a day, and a fisher a reach of river or shore
            int gatherAt = BestSpot(t, land.plantFood, here, rg, GatherR, out float gatherStock);
            int fishAt = BestSpot(t, land.fish, here, rf, FishR, out float fishStock);
            float need = 0; foreach (var p in b.People()) need += p.Need;
            // Once grain covers the season, stop stripping wild patches for stores
            // that will spoil. Field work, wood, building and crafts still proceed.
            // A village that can feed itself until harvest should leave nearby
            // wild stocks to foragers. Keep the annual grain budget for planting.
            bool provisioned = b.settled && b.food >= Mathf.Min(Reserve(b, need, phase), need * 180);
            // A fresh carcass is costly to carry and store. Scarce, wary game is harder to encounter.
            Herd game = b.food < need * 30 ? wild.Nearest(b.camp, 6500 / TerrariumSim.CellSize, true) : null;
            float encounter = game == null ? 0 : Mathf.Clamp01(game.count / 12f) *
                (1 - .5f * Mathf.Clamp01(game.fear)) / (1 + Vector2.Distance(b.camp, game.pos) * TerrariumSim.CellSize / 2500f);
            float woodNeed = winter ? 1.2f : phase > .55f ? .6f : .25f;
            int woodWorkers = b.wood < 30 * woodNeed ? Mathf.Max(1, workers.Count / 8) : 0;
            float ind = .75f + .5f * t.T(Trait.Industry), sea = (.6f + .8f * t.T(Trait.Seafaring)) * ((t.techs & Tech.Boats) != 0 ? 1.35f : 1);   // boats reach the deeper water
            int hunters = 0; float brought = 0;
            workers.Sort((x, y) => y.skill.CompareTo(x.skill));
            foreach (var p in workers)
            {
                bool youth = p.age < 14;
                // expected returns, person-days of food
                float eg = gatherAt >= 0 ? Mathf.Min(gatherStock * GatherFrac, 3.5f) * (.5f + p.skill) * ind : 0;
                float ef = fishAt >= 0 ? Mathf.Min(fishStock * FishFrac, 3f) * (.4f + p.skill) * ind * sea * (land.snow[fishAt] > .5f ? .5f : 1) : 0;
                float eh = (game != null && !youth && hunters < 5) ? .1f * Wildlife.Meat(game.species) / 4f * (.4f + p.skill) * encounter : 0;   // a few stragglers are not worth the walk
                if (woodWorkers > 0 && !youth) { p.work = Work.Wood; p.site = b.camp + Jitter() * 25; woodWorkers--; continue; }
                if (provisioned) continue;
                if (youth) { eg *= .5f; ef *= .5f; }
                float m = Mathf.Max(eg, Mathf.Max(ef, eh)) * (.85f + R() * .3f);
                if (m <= .05f) continue;
                if (eh >= m * .95f && eh >= eg && eh >= ef) { p.work = Work.Hunt; p.quarry = game; hunters++; }
                else if (fishAt >= 0 && ef >= eg)
                {
                    p.work = Work.Fish;
                    p.site = FishSite(fishAt, (p.knows & Tech.Boats) != 0);
                    fishStock = Mathf.Max(0, fishStock - ef);
                }
                else if (gatherAt >= 0)
                {
                    p.work = Work.Gather;
                    p.site = land.Center(gatherAt) + new Vector2(R() - .5f, R() - .5f) * land.Cells * 1.5f;
                    gatherStock = Mathf.Max(0, gatherStock - eg);
                }
            }
            // --- the day's take
            float gathered = 0, fished = 0, hunted = 0, sk = 0;
            foreach (var p in workers)
            {
                if (b.settled && st != null && p.work != Work.Camp && p.work != Work.Hunt) WalkTo(b, p, HomeOf(b, p), p.site, .06f);
                float k = (.5f + p.skill) * ind * (p.age < 14 ? .5f : 1) * (.7f + .6f * R()) * (.35f + .65f * p.health) * tf;
                switch (p.work)
                {
                    case Work.Gather: { float g = land.TakeAround(land.plantFood, gatherAt, GatherR, Mathf.Min(land.SumAround(land.plantFood, gatherAt, GatherR) * GatherFrac, 3.5f) * k); gathered += g; p.skill = Mathf.Min(1, p.skill + .0008f); break; }
                    case Work.Fish: { float f = land.TakeAround(land.fish, fishAt, FishR, Mathf.Min(land.SumAround(land.fish, fishAt, FishR) * FishFrac, 3f) * k * sea); fished += f; p.skill = Mathf.Min(1, p.skill + .0008f); break; }
                    case Work.Hunt: sk += p.skill; break;
                    case Work.Wood: b.wood += 3.5f * k; break;
                }
            }
            if (hunters > 0 && game != null && game.count > 0)
            {
                float pHit = 1 - Mathf.Pow(1 - .08f * (sk / hunters + .3f), hunters);   // most days the hunters come home empty-handed
                pHit *= encounter;
                if (R() < pHit)
                {
                    if (game.species == Species.Deer) wild.deerHunted++;
                    game.count--; hunted = Wildlife.Meat(game.species);
                    game.fear = 1; game.fearFrom = b.camp; b.huntPressure += .35f;
                    foreach (var p in workers) if (p.work == Work.Hunt) p.skill = Mathf.Min(1, p.skill + .004f);
                }
            }
            brought = gathered + fished + hunted;
            b.lastYield = workers.Count > 0 ? brought / workers.Count : 0;
            gatheredFood += gathered; fishFood += fished; gameFood += hunted;
            b.food += brought;
            // the hearth, and the chance it gets away in a dry summer
            b.wood = Mathf.Max(0, b.wood - woodNeed);
            if (phase > .3f && phase < .65f && sim.Climate.precip < .1f && R() < .00015f * (1 + 3 * sim.Climate.dryYear))
            {
                sim.Spark(b.camp.x + (R() - .5f) * 30, b.camp.y + (R() - .5f) * 30, 2);   // catches only if the grass is tinder-dry
            }
            Eat(b, winter);
            Life(t, b, yrs, phase);
            Explore(t, b, here);
            Notice(t, b, workers, day);

            // --- farmers settle down; foragers move camp when the land nearby is worked out, or with the season
            // Knowledge of farming alone cannot feed a camp through winter. Retain mobility
            // until there is a sowing window or enough stored food to reach spring.
            bool canPrepare = phase < .25f || b.food >= need * (1 - phase + .02f) * 365f;
            if (!b.settled && t.farming && canPrepare && st?.plan != null && day - b.lastEval >= 12)
            {
                b.lastEval = day;
                int to = FarmSite(t, b, here, BlocksFor(5000), 0);
                if (to >= 0) { Settle(t, b, to, false); chronicle?.Invoke($"The {b.name} have settled to farm"); }
            }
            else if (!b.settled && day - b.lastEval >= 12)
            {
                b.lastEval = day;
                float now = CampScore(t, b, here, winter) + .8f * t.T(Trait.Tradition);
                int to = BestCamp(t, b, here, BlocksFor(9000 + 6000 * t.T(Trait.Curiosity)), BlocksFor(1200));
                bool hungry = b.food < need * 6;
                if (to >= 0 && CampScore(t, b, to, winter) > now + (hungry ? .3f : 1.1f) && day - b.campSince > 10) StartMove(b, to, day);
            }
            // --- a band grown too big splits; the new band camps a few kilometres away
            if (!b.settled && b.Count > 42 && b.households.Count >= 6 && !b.moving)
            {
                int to = BestCamp(t, b, here, BlocksFor(12000), BlocksFor(3500));
                if (to >= 0)
                {
                    var nb = new Band { tribe = t, campSince = day, founded = day };
                    int half = b.households.Count / 2;
                    for (int k = 0; k < half; k++) { var h = b.households[b.households.Count - 1]; b.households.RemoveAt(b.households.Count - 1); nb.households.Add(h); }
                    float share = b.food * half / (b.households.Count + half); b.food -= share; nb.food = share;
                    nb.camp = b.camp; nb.name = BandName(t, nb, to);
                    t.bands.Add(nb); StartMove(nb, to, day);
                    chronicle?.Invoke($"The {b.name} split: {nb.Count} people left to make camp by {Names.Place(land, to).ToLowerInvariant()}");
                }
            }
        }

        int BestSpot(Tribe t, float[] f, int around, int r, int patch, out float stock)
        {
            int G = land.G, x0 = around % G, y0 = around / G, best = -1; float bs = 0; stock = 0;
            for (int s = 0; s < 40; s++)
            {
                float a = R() * 6.283f, rr = R() * r;
                int x = x0 + Mathf.RoundToInt(Mathf.Cos(a) * rr), y = y0 + Mathf.RoundToInt(Mathf.Sin(a) * rr);
                if (!land.Inside(x, y)) continue;
                int i = y * G + x; if (!t.known[i]) continue;
                if (f[i] <= 0) continue;
                float available = land.SumAround(f, i, patch);
                float v = available / (1 + rr * land.BlockM / 1200f);
                if (v > bs) { bs = v; best = i; stock = available; }
            }
            return best;
        }

        void StartMove(Band b, int to, int day)
        {
            b.moving = true; b.moveDay = day; b.from = b.camp;
            b.nextCamp = land.Center(to) + new Vector2(R() - .5f, R() - .5f) * land.Cells * .5f;
            foreach (var p in b.People()) if (p.trip == null) p.work = Work.Travel;
            Send(JourneyKind.Move, b, b, b.from, b.nextCamp, 0, false, null);
        }

        void Explore(Tribe t, Band b, int here)
        {
            Reveal(t, here, BlocksFor(2500));
            // a scout now and then goes further, more often in a curious tribe
            if (R() < .05f + .15f * t.T(Trait.Curiosity))
            {
                float a = R() * 6.283f, r = BlocksFor(3000) + R() * BlocksFor(9000);
                int G = land.G, x = here % G + Mathf.RoundToInt(Mathf.Cos(a) * r), y = here / G + Mathf.RoundToInt(Mathf.Sin(a) * r);
                if (land.Inside(x, y)) Reveal(t, y * G + x, BlocksFor(2000));
            }
        }

        const float DriedRetention = .998f;

        void Eat(Band b, bool winter)
        {
            float need = 0; foreach (var p in b.People()) need += p.Need;
            float keep = b.settled ? GrainRetention : winter ? DriedRetention : .994f;    // grain keeps; dried nuts and smoked meat keep; fresh food spoils
            keep = Mathf.Lerp(keep, 1, Mathf.Clamp01(b.goods[(int)Good.Pots] / Mathf.Max(1, b.Count)) * .5f);   // sealed jars halve the losses
            // A foraging camp can maintain a drying fire for stores beyond a week.
            // One hearth-day of wood tends 1,000 stored ration-days for one day.
            // Protect heating fuel first. Unprocessed stock still spoils at the fresh rate.
            if (!b.settled && !winter && need > 0 && b.food > 7 * need)
            {
                float dried = Mathf.Min(b.food - 7 * need, Mathf.Max(0, b.wood - 2) * 1000f);
                b.wood -= dried / 1000f;
                keep = Mathf.Lerp(keep, Mathf.Max(keep, DriedRetention), dried / b.food);
            }
            spoilage += b.food * (1 - keep);
            b.food *= keep;
            requiredFood += need; missingFood += Mathf.Max(0, need - b.food);
            float ratio = need > 0 ? Mathf.Clamp01(b.food / need) : 1;
            b.food = Mathf.Max(0, b.food - need);
            bool cold = winter && b.wood <= .1f;
            foreach (var p in b.People())
            {
                p.energy = Mathf.Clamp01(p.energy + (ratio - .97f) * .12f + (ratio >= 1 ? .03f : 0));
                p.health = Mathf.Clamp01(p.health + (p.energy > .5f ? .01f : -(.5f - p.energy) * .05f) - (cold ? .01f : 0));
            }
        }

        // ---------------------------------------------------------------- births, deaths, marriages
        static float Hazard(float age)
        {
            // yearly chance of dying for well-fed foragers (high in infancy, low in youth, rising with age)
            if (age < 1) return .18f; if (age < 5) return .035f; if (age < 15) return .008f;
            if (age < 40) return .011f;
            return .011f * Mathf.Exp(.085f * (age - 40));
        }

        void Life(Tribe t, Band b, float yrs, float phase)
        {
            foreach (var h in b.households.ToArray())
            {
                foreach (var p in h.members.ToArray())
                {
                    p.age += 1f / 365f;
                    if (!p.taught && p.age >= 12) Teach(p);
                    float hz = Hazard(p.age) + (p.energy < .3f ? (.3f - p.energy) * 6f : 0) + (p.health < .3f ? (.3f - p.health) * 4f : 0);
                    if (R() < hz / 365f) { Die(p, h, p.energy < .3f); continue; }
                    if (p.female && p.partner != null && p.partner.alive && p.age >= 16 && p.age < 45 && yrs - p.lastBirth > (b.settled ? 1.9f : 2.2f))   // settled mothers wean sooner
                    {
                        float fert = Mathf.Clamp01((p.energy - .35f) * 2f) * Mathf.Clamp01(p.health * 1.3f);
                        if (R() < fert / (365f * (b.settled ? .7f : 1.1f)))   // grain and a roof: about 2.6 years between children, 3.3 for foragers
                        {
                            var c = NewPerson(0, R() < .49f, h); c.mother = p; c.pos = p.pos; p.lastBirth = yrs; births++;
                        }
                    }
                }
                if (h.members.Count == 0) b.households.Remove(h);
                else if (!h.members.Exists(m => m.age >= 14))
                {
                    // orphans are taken in by another family
                    Household other = null; foreach (var o in b.households) if (o != h && o.members.Exists(m => m.age >= 16)) { other = o; break; }
                    if (other != null) { foreach (var m in h.members) { m.home = other; other.members.Add(m); } h.members.Clear(); b.households.Remove(h); }
                }
            }
            if (b.households.Count == 0) Retire(t, b);
        }

        void Die(Person p, Household h, bool hunger)
        {
            p.alive = false; h.members.Remove(p); deaths++; if (hunger) starved++;
            if (p.partner != null) { p.partner.partner = null; }
        }

        // Young adults pair up within the tribe, preferring someone from another band; a new household
        // goes up in the husband's camp.
        void Marriages()
        {
            foreach (var t in tribes)
            {
                var women = new List<Person>(); var men = new List<Person>();
                foreach (var b in t.bands) foreach (var p in b.People())
                    if (p.partner == null && p.age >= (p.female ? 16 : 18) && p.age < 45) (p.female ? women : men).Add(p);
                foreach (var w in women)
                {
                    Person best = null; float bs = -1;
                    foreach (var m in men)
                    {
                        if (m.partner != null || m.home == w.home || m.mother == w.mother && w.mother != null) continue;
                        float s = 1 - Mathf.Abs(m.age - w.age - 3) / 20f + R() * .3f;
                        if (s > bs) { bs = s; best = m; }
                    }
                    if (best == null || bs < .2f) continue;
                    w.partner = best; best.partner = w;
                    w.knows |= best.knows; best.knows |= w.knows;   // husband and wife teach each other their crafts
                    Band mb = BandOf(best), wb = BandOf(w);
                    if (mb == null || wb == null) continue;
                    var nh = new Household(); PlaceHut(mb, nh);
                    best.home.members.Remove(best); w.home.members.Remove(w);
                    if (best.home.members.Count == 0) mb.households.Remove(best.home);
                    if (w.home.members.Count == 0) wb.households.Remove(w.home);
                    best.home = nh; w.home = nh; nh.members.Add(best); nh.members.Add(w);
                    mb.households.Add(nh);
                    if (wb != mb) w.pos = mb.camp;
                    w.lastBirth = Years - 1.2f;
                }
            }
            foreach (var t in tribes) foreach (var b in t.bands.ToArray()) if (b.households.Count == 0) Retire(t, b);
        }

        Band BandOf(Person p) { foreach (var b in AllBands) if (b.households.Contains(p.home)) return b; return null; }

        // ---------------------------------------------------------------- where everyone is right now
        /// <summary>Move people through the day: out to work in the morning, back at dusk, around the fire at night.</summary>
        public void Animate(float dayFrac, float dts, float day)
        {
            Now = today + dayFrac;
            foreach (var b in AllBands)
            {
                foreach (var p in b.People())
                {
                    Vector2 home = p.home?.house != null && p.home.house.built ? p.home.house.pos + p.jitter * .35f : b.camp + p.jitter, want = home;
                    if (p.trip != null)
                    {
                        // on the road: walking in a loose file along the route
                        var j = p.trip; float s = Mathf.SmoothStep(0, 1, j.Along(Now));
                        want = Vector2.Lerp(j.a, j.b, s) + p.jitter * .5f;
                    }
                    else if (b.moving)
                    {
                        float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01((dayFrac - .2f) / .6f));
                        want = Vector2.Lerp(b.from, b.nextCamp, k) + p.jitter * 1.5f;
                    }
                    else if (p.work != Work.Camp)
                    {
                        Vector2 site = p.work == Work.Hunt && p.quarry != null ? p.quarry.pos + p.jitter * 3 : p.work == Work.Fish ? p.site + p.jitter * .2f : p.site + p.jitter;   // a boat stays on its water
                        // out after dawn, at work through the day, home by dusk
                        float go = Mathf.Clamp01((dayFrac - .26f) / .12f), back = Mathf.Clamp01((dayFrac - .7f) / .12f);
                        float f = Mathf.SmoothStep(0, 1, go) * (1 - Mathf.SmoothStep(0, 1, back));
                        var via = p.work != Work.Hunt ? Route(p, b, home, p.site, out bool rev) : null;
                        want = Along(home, site, via, p.viaRev, f);
                    }
                    else if (p.Child && dayFrac > .3f && dayFrac < .75f)
                        want = home + new Vector2(Mathf.Sin(dayFrac * 40 + p.id), Mathf.Cos(dayFrac * 33 + p.id * 1.7f)) * 6;
                    var d = want - p.pos; float len = d.magnitude;
                    float maxStep = 4000f / day * dts;   // fast enough to keep up with the time-lapse
                    p.pos = len > maxStep ? p.pos + d / len * maxStep : want;
                }
            }
        }
    }
}
