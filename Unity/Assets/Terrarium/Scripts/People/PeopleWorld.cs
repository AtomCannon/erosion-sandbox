using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Terrarium
{
    /// <summary>
    /// The living layer on top of the Earth engine: forager bands, farming villages and wild animals.
    /// Runs on the season clock (one day is a 365th of the simulated year), reads the land from the
    /// simulation's summaries, writes fields, floors and paths into its structure map, and draws every
    /// person, hut, house, campfire and animal on the live terrain.
    /// </summary>
    [RequireComponent(typeof(TerrariumSim))]
    public sealed partial class PeopleWorld : MonoBehaviour
    {
        public bool people = true, wildlife = true;
        [Tooltip("Size founding camps from renewable food and space for distinct villages.")]
        public bool fitFoundersToLand = true;
        [System.NonSerialized] public bool hideAgents;   // the strategic map shows places, not people and herds
        [Range(0, 8)] public int tribeCount = 4;     // used when a world is generated
        [Range(0, 8)] public int farmingTribes = 2;  // how many of them start as farmers

        TerrariumSim sim;
        public Land Land { get; private set; }
        public Wildlife Wild { get; private set; }
        public Society Society { get; private set; }
        public Structures Structures { get; private set; }
        public bool Ready { get; private set; }
        public int CompletedDays => day;
        public uint LandRandomState => rng.State;
        public float PendingDaySeconds => (float)clock.PendingSeconds;
        public int DaysProcessedThisFrame => clock.ProcessedThisFrame;
        Rng rng; float lastT; SeasonDayClock clock; int day; bool waiting;

        [StructLayout(LayoutKind.Sequential)] struct Agent { public Vector4 a, b; }
        sealed class Layer
        {
            public Mesh mesh; public Material mat; public GraphicsBuffer buf, args; public readonly List<Agent> list = new List<Agent>();
            public MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            public float kind, minPx, maxBoost;
        }
        Layer persons, huts, fires, animals, houses, granaries, mineheads, banks, palisades, stoneWalls, gates, watchtowers, stoneTowers,
              timberBridges, stoneBridges, kilns, smithies, markets, boats, sailships, boatyards, barrows, circles, shrines, temples, idols, pyres, ships, rows, platforms;
        readonly List<Layer> layers = new List<Layer>();
        readonly Vector4[] bridgeEnds = new Vector4[64];

        void OnEnable()
        {
            sim = GetComponent<TerrariumSim>();
            sim.Generated += OnGenerated;
            var shader = Resources.Load<Shader>("TerrariumAgent");
            persons = MakeLayer(AgentMeshes.Person(), shader, 0, 6f, 24);
            huts = MakeLayer(AgentMeshes.Hut(), shader, 1, 9f, 10);
            animals = MakeLayer(AgentMeshes.Quadruped(.36f, .24f, .22f, false), shader, 2, 5f, 16);
            fires = MakeLayer(AgentMeshes.Fire(), shader, 3, 5f, 8);
            houses = MakeLayer(AgentMeshes.Longhouse(), shader, 4, 10f, 6);
            granaries = MakeLayer(AgentMeshes.Granary(), shader, 4, 6f, 6);
            mineheads = MakeLayer(AgentMeshes.MineHead(), shader, 4, 6f, 6);
            banks = MakeLayer(AgentMeshes.Wall(WallKind.Bank), shader, 1, 0f, 1);
            palisades = MakeLayer(AgentMeshes.Wall(WallKind.Palisade), shader, 1, 0f, 1);
            stoneWalls = MakeLayer(AgentMeshes.Wall(WallKind.Stone), shader, 1, 0f, 1);
            gates = MakeLayer(AgentMeshes.Gate(), shader, 1, 0f, 1);
            watchtowers = MakeLayer(AgentMeshes.Tower(false), shader, 4, 6f, 4);
            stoneTowers = MakeLayer(AgentMeshes.Tower(true), shader, 1, 6f, 4);
            timberBridges = MakeLayer(AgentMeshes.Bridge(false), shader, 5, 0f, 1);
            stoneBridges = MakeLayer(AgentMeshes.Bridge(true), shader, 5, 0f, 1);
            kilns = MakeLayer(AgentMeshes.Kiln(), shader, 4, 6f, 6);
            smithies = MakeLayer(AgentMeshes.Smithy(), shader, 4, 6f, 6);
            markets = MakeLayer(AgentMeshes.Market(), shader, 1, 10f, 4);
            boats = MakeLayer(AgentMeshes.Boat(), shader, 1, 6f * 5f / 1.7f, 24);   // grows with the people in it
            sailships = MakeLayer(AgentMeshes.Ship(), shader, 1, 10f, 8);
            boatyards = MakeLayer(AgentMeshes.Boatyard(), shader, 1, 8f, 5);
            barrows = MakeLayer(AgentMeshes.Barrow(), shader, 1, 8f, 4);
            circles = MakeLayer(AgentMeshes.StoneCircle(), shader, 1, 10f, 4);
            shrines = MakeLayer(AgentMeshes.Shrine(), shader, 4, 7f, 5);
            temples = MakeLayer(AgentMeshes.Temple(), shader, 1, 9f, 5);
            idols = MakeLayer(AgentMeshes.Idol(), shader, 1, 3f, 6);
            pyres = MakeLayer(AgentMeshes.PyreGround(), shader, 1, 8f, 4);
            ships = MakeLayer(AgentMeshes.ShipSetting(), shader, 1, 10f, 4);
            rows = MakeLayer(AgentMeshes.StoneRow(), shader, 1, 10f, 4);
            platforms = MakeLayer(AgentMeshes.SkyPlatform(), shader, 1, 6f, 5);
            if (sim.N > 0) OnGenerated();
        }

        Layer MakeLayer(Mesh m, Shader s, float kind, float minPx, float maxBoost)
        {
            var L = new Layer { mesh = m, mat = new Material(s), kind = kind, minPx = minPx, maxBoost = maxBoost };
            L.args = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            layers.Add(L); return L;
        }

        void OnDisable()
        {
            if (sim != null) sim.Generated -= OnGenerated;
            foreach (var L in layers) { L.buf?.Release(); L.args?.Release(); if (L.mat) Destroy(L.mat); if (L.mesh) Destroy(L.mesh); }
            layers.Clear();
        }

        void OnGenerated()
        {
            Ready = false; waiting = true; day = 0; clock = default; Log.Clear(); Stats.Clear();
            rng = new Rng(sim.seed * 31 + 7);
            Land = new Land(sim);
            Wild = new Wildlife(Land, sim.N, sim.seed);
            Society = new Society(sim, Land, Wild, sim.seed);
            Society.chronicle = Chronicle;
            Structures = new Structures(sim); Society.st = Structures;
            planAsked = false;
            lastT = sim.SimTime;
        }

        /// <summary>What has happened to the people and animals, newest last: "Year 3, autumn: ...".</summary>
        public readonly List<string> Log = new List<string>();
        void Chronicle(string s)
        {
            sim.Climate.Event(s, sim.LifeSeconds, PlaceOf(s));
            float ph = sim.LifePhase;
            string season = ph < .25f ? "spring" : ph < .5f ? "summer" : ph < .75f ? "autumn" : "winter";
            Log.Add($"Year {sim.Climate.YearAt(sim.LifeSeconds)}, {season}: {s}");
            if (Log.Count > 300) Log.RemoveAt(0);
        }

        /// <summary>Where a piece of news happened: the place the society named, or else the settlement (or
        /// the largest settlement of the people) the text speaks of first.</summary>
        Vector2? PlaceOf(string s)
        {
            if (Society == null) return null;
            if (Society.focus.HasValue) return Society.focus;
            Band best = null; int at = int.MaxValue, len = 0;
            foreach (var b in Society.AllBands)
            {
                if (string.IsNullOrEmpty(b.name)) continue;
                int i = s.IndexOf(b.name, System.StringComparison.Ordinal);
                if (i >= 0 && (i < at || i == at && b.name.Length > len)) { at = i; len = b.name.Length; best = b; }
            }
            if (best != null) return best.camp;
            foreach (var t in Society.tribes)
                if (t.bands.Count > 0 && s.Contains(t.name)) { Band big = t.bands[0]; foreach (var b in t.bands) if (b.Count > big.Count) big = b; return big.camp; }
            return null;
        }

        // Stop a batch at the first day boundary. No subsequent tick may overtake daily work.
        internal bool DayDue => clock.DueAfter(sim.SimTime - lastT, sim.Climate.yearLength);

        internal void MoveTick(float dt)
        {
            float length = sim.Climate.yearLength / SeasonDayClock.DaysPerYear;
            if (!(length > 0)) return;
            if (wildlife) Wild.Move(dt, length);
            if (people)
            {
                float part = Mathf.Clamp01((float)((clock.PendingSeconds + (sim.SimTime - lastT)) / length));
                Society.Animate(part, dt, length);
            }
        }

        bool planAsked;
        bool AskPlan()
        {
            var st = Structures;
            return sim.RequestPlan(data =>
            {
                if (Structures != st) return;
                if (data == null) { planAsked = false; return; }
                st.plan = data;
                st.planVersion++;
            });
        }

        /// <summary>A line of numbers every fifteen days, for tuning: people, their condition, stores, herds, and the land's food.</summary>
        public readonly List<string> Stats = new List<string>();
        void Record(float phase)
        {
            int n = 0; float en = 0, hl = 0, food = 0, worstE = 2; string worst = "";
            if (Society != null) foreach (var b in Society.AllBands)
            {
                food += b.food; int bn = 0; float be = 0;
                foreach (var p in b.People()) { n++; bn++; be += p.energy; en += p.energy; hl += p.health; }
                if (bn > 0 && be / bn < worstE) { worstE = be / bn; worst = $"{b.name} n{bn} e{be / bn:F2} f{b.food:F0} y{b.lastYield:F2} T{Land.MeanTempAt(Land.Index(b.camp)):F1}"; }
            }
            double pf = 0, fo = 0, sn = 0; for (int i = 0; i < Land.plantFood.Length; i++) { pf += Land.plantFood[i]; fo += Land.forage[i]; sn += Land.snow[i]; }
            float k = 1f / Land.plantFood.Length;
            Stats.Add($"d{day} ph{phase:F2} ppl {n} en {en / Mathf.Max(1, n):F2} hl {hl / Mathf.Max(1, n):F2} food {food:F0} | deer {Wild.Count(Species.Deer)} ibex {Wild.Count(Species.Ibex)} wolf {Wild.Count(Species.Wolf)} | plant {pf * k:F2} forage {fo * k:F2} snow {sn * k:F2} | worst {worst}");
            if (Stats.Count > 400) Stats.RemoveAt(0);
        }

        void Update()
        {
            if (Land == null) return;
            if (waiting)
            {
                // wait for the first summaries of the land and the first planning map
                if (!planAsked) planAsked = AskPlan();
                if (Structures.plan == null) return;
                if (Land.version < 0 && !Land.Refresh(true)) return;
                waiting = false;
                if (wildlife) Wild.Populate();
                if (people && tribeCount > 0) Society.Found(tribeCount, Mathf.Min(farmingTribes, tribeCount), fitFoundersToLand);
                Structures.Flush();
                Ready = true; lastT = sim.SimTime;
                History = new History();
                Snapshot(true);
                return;
            }
            Land.Refresh(false);
            float dts = Mathf.Max(0, sim.SimTime - lastT); lastT = sim.SimTime;
            float year = sim.Climate.yearLength;
            float dayLen = year / SeasonDayClock.DaysPerYear;
            clock.BeginFrame(dts);
            if (sim.paused || !(dayLen > 0) || float.IsInfinity(dayLen)) return;
            try
            {
                while (clock.TryConsume(year))
                {
                    // The remaining debt includes the fraction after the last completed day.
                    sim.ProcessingDaySeconds = sim.SimTime - clock.PendingSeconds;
                    day++;
                    float phase = sim.LifePhase;
                    Land.Day(phase, rng);
                    if (wildlife) Wild.Day(phase, Society, Chronicle);
                    if (people) Society.Day(day, phase);
                    if (day % 15 == 0) Record(phase);
                    if (day % 365 == 240) Snapshot();   // late summer, so the land shows rather than snow
                    Structures.DecayWear(day);
                    if (day % 10 == 0) AskPlan();
                }
            }
            finally { sim.ProcessingDaySeconds = null; }
            if (clock.ProcessedThisFrame == 0) return;
            Structures.Flush();
            // Apply a bounded amount of queued ground work per daily update.
            for (int nd = 0; nd < 3 && Society.digs.Count > 0; nd++)
            {
                var d = Society.digs[0]; Society.digs.RemoveAt(0);
                sim.Brush(d.mode, d.metres, d.mat, d.cell.x, d.cell.y, d.radius);
            }
        }

        // ---------------------------------------------------------------- drawing
        /// <summary>A stretch of wall; its height follows its condition (flag 4..5 in the shader), ruins weathered grey-green.</summary>
        void DrawWall(WallPiece w, bool ruin)
        {
            if (w.kind == WallKind.None) return;
            var m = w.Mid; float yaw = w.Yaw;
            float cond = Mathf.Clamp(w.cond, .05f, 1);
            float flag = cond >= .999f ? 0 : 4 + cond * .999f;
            if (w.gate) { if (!ruin) gates.list.Add(new Agent { a = new Vector4(m.x, m.y, yaw, 4.5f), b = new Vector4(.45f, .36f, .26f, flag) }); return; }
            Color wc = w.kind == WallKind.Bank ? new Color(.42f, .36f, .26f) : w.kind == WallKind.Palisade ? new Color(.50f, .40f, .29f) : new Color(.62f, .60f, .56f);
            if (ruin || cond < .7f) wc = Color.Lerp(wc, w.kind == WallKind.Stone ? new Color(.50f, .52f, .46f) : new Color(.34f, .36f, .24f), ruin ? .5f : .25f);
            (w.kind == WallKind.Bank ? banks : w.kind == WallKind.Palisade ? palisades : stoneWalls).list.Add(new Agent { a = new Vector4(m.x, m.y, yaw, 4.1f), b = new Vector4(wc.r, wc.g, wc.b, flag) });
        }

        static uint Hash(int a, int b) { uint h = (uint)a * 747796405u + (uint)b * 2891336453u; h ^= h >> 16; h *= 2246822519u; h ^= h >> 13; return h; }
        static float H01(int a, int b) => (Hash(a, b) & 0xffff) / 65535f;

        void LateUpdate()
        {
            if (!Ready) return;
            foreach (var L in layers) L.list.Clear();
            float t = sim.SimTime;
            if (people) foreach (var w in Society.ruins) DrawWall(w, true);
            if (people)
                foreach (var b in Society.AllBands)
                {
                    var tc = b.tribe.color;
                    if (!b.moving)
                    {
                        foreach (var h in b.households)
                        {
                            if (h.house != null && h.house.built) continue;   // farmers who have raised their longhouse
                            var hp = b.camp + h.hutOffset;
                            var hide = Color.Lerp(new Color(.62f, .52f, .38f), tc, .22f);
                            huts.list.Add(new Agent { a = new Vector4(hp.x, hp.y, h.hutYaw, 4.2f), b = new Vector4(hide.r, hide.g, hide.b, 0) });
                        }
                        fires.list.Add(new Agent { a = new Vector4(b.camp.x, b.camp.y, 0, 1.3f), b = new Vector4(.4f, .38f, .35f, 0) });
                    }
                    foreach (var bl in b.buildings)
                    {
                        if (!bl.built) continue;
                        // timber and daub, a touch of the tribe's colour in the paint
                        var wall = Color.Lerp(new Color(.55f, .45f, .34f), tc, .12f);
                        if (bl.type == BuildingType.Monument)
                        {
                            var mk = (MonumentKind)bl.sub;
                            var mc = mk == MonumentKind.Barrow ? new Color(.36f, .42f, .24f) : mk == MonumentKind.Shrine || mk == MonumentKind.SkyPlatform ? new Color(.52f, .41f, .30f)
                                   : mk == MonumentKind.Temple ? new Color(.74f, .71f, .64f) : new Color(.62f, .61f, .58f);
                            (mk switch { MonumentKind.Barrow => barrows, MonumentKind.StoneCircle => circles, MonumentKind.Shrine => shrines, MonumentKind.Temple => temples,
                                         MonumentKind.PyreGround => pyres, MonumentKind.ShipSetting => ships, MonumentKind.StoneRow => rows, _ => platforms })
                                .list.Add(new Agent { a = new Vector4(bl.pos.x, bl.pos.y, bl.yaw, bl.lengthM), b = new Vector4(mc.r, mc.g, mc.b, 0) });
                            if (bl.material != null)
                            {
                                // the image stands in front of the door, catching the light
                                var ic = bl.material == "gold" ? new Color(1f, .78f, .25f) : bl.material == "bronze" ? new Color(.78f, .55f, .28f) : new Color(.80f, .45f, .30f);
                                var front = bl.pos + new Vector2(Mathf.Sin(bl.yaw), Mathf.Cos(bl.yaw)) * (bl.lengthM * .62f / TerrariumSim.CellSize);
                                idols.list.Add(new Agent { a = new Vector4(front.x, front.y, bl.yaw + Mathf.PI, 1.6f), b = new Vector4(ic.r, ic.g, ic.b, 0) });
                            }
                            continue;
                        }
                        var L = bl.type switch
                        {
                            BuildingType.Granary => granaries, BuildingType.MineHead => mineheads, BuildingType.Kiln => kilns,
                            BuildingType.Smithy => smithies, BuildingType.Market => markets, BuildingType.Boatyard => boatyards, _ => houses
                        };
                        if (bl.type == BuildingType.Market) wall = Color.Lerp(new Color(.78f, .70f, .55f), tc, .25f);   // canvas, dyed a little
                        if (bl.type == BuildingType.Kiln) wall = new Color(.62f, .42f, .30f);                            // fired clay
                        L.list.Add(new Agent { a = new Vector4(bl.pos.x, bl.pos.y, bl.yaw, bl.lengthM), b = new Vector4(wall.r, wall.g, wall.b, 0) });
                        if (bl.type == BuildingType.Smithy)
                        {
                            var hearth = bl.pos - new Vector2(Mathf.Sin(bl.yaw), Mathf.Cos(bl.yaw)) * (.18f * bl.lengthM / TerrariumSim.CellSize);
                            fires.list.Add(new Agent { a = new Vector4(hearth.x, hearth.y, 0, .7f), b = new Vector4(.4f, .38f, .35f, 0) });
                        }
                    }
                    // walls a piece at a time, coloured by what they are made of; gates where paths leave
                    foreach (var w in b.walls) DrawWall(w, false);
                    foreach (var w in b.oldWalls) DrawWall(w, false);
                    foreach (var tw in b.towers)
                    {
                        var tcol = tw.stone ? new Color(.63f, .61f, .57f) : new Color(.50f, .40f, .29f);
                        (tw.stone ? stoneTowers : watchtowers).list.Add(new Agent { a = new Vector4(tw.pos.x, tw.pos.y, 0, tw.stone ? 11 : 9), b = new Vector4(tcol.r, tcol.g, tcol.b, 0) });
                    }
                    if (!hideAgents) foreach (var p in b.People())
                    {
                        float size = p.age < 14 ? .75f + p.age * .065f : 1.7f + (p.female ? -.1f : 0);
                        var c = p.Elder ? Color.Lerp(tc, new Color(.6f, .58f, .55f), .4f) : tc;
                        float yaw = H01(p.id, 3) * 6.283f;
                        if (p.work != Work.Camp) { var w = (p.work == Work.Hunt && p.quarry != null ? p.quarry.pos : p.site) - p.pos; if (w.sqrMagnitude > 1) yaw = Mathf.Atan2(w.x, w.y); }
                        // on the water: in a boat, on a bridge, or wading
                        float flag = 3; var at = p.pos;
                        int onBridge = p.work == Work.Fish ? -1 : Society.BridgeAt(p.pos);
                        if (onBridge >= 0 && onBridge < 64) flag = 10 + onBridge;                       // walking over the deck
                        else if (p.work == Work.Fish && (p.knows & Tech.Boats) != 0 && Structures.Water(Structures.Cell(p.pos)))
                        {
                            flag = 2;
                            int cr = Mathf.Min(2, Society.Craft(b.tribe));   // fishermen use the smaller boats
                            boats.list.Add(new Agent { a = new Vector4(p.pos.x, p.pos.y, yaw + 1.5708f, Society.CraftLength(cr)), b = new Vector4(.42f, .32f, .22f, 2) });
                        }
                        else if (p.trip != null && p.trip.craft > 0 && Structures.Water(Structures.Cell(p.trip.people.Count > 0 ? p.trip.people[0].pos : p.pos)))
                        {
                            // on a trip by water: the first of the party draws the boat, everyone sits in it
                            flag = 2;
                            var lead = p.trip.people.Count > 0 ? p.trip.people[0] : p;
                            var dir = p.trip.b - p.trip.a; float tyaw = Mathf.Atan2(dir.x, dir.y) + (p.trip.returns && p.trip.Progress(Society.Now) > .5f ? Mathf.PI : 0);   // homeward on the way back
                            {
                                // the crew sit in a line along the hull, not strung out behind it
                                int idx = p.trip.people.IndexOf(p), cnt = p.trip.people.Count;
                                float len = Society.CraftLength(Mathf.Min(3, p.trip.craft)) / TerrariumSim.CellSize * .6f;
                                at = lead.pos + dir.normalized * ((idx - (cnt - 1) * .5f) * len / Mathf.Max(1, cnt)); yaw = tyaw;
                            }
                            if (lead == p)
                            {
                                var hull = Color.Lerp(new Color(.42f, .32f, .22f), tc, .15f);
                                if (p.trip.craft >= 3) sailships.list.Add(new Agent { a = new Vector4(p.pos.x, p.pos.y, tyaw, Society.CraftLength(3)), b = new Vector4(hull.r, hull.g, hull.b, 2) });
                                else boats.list.Add(new Agent { a = new Vector4(p.pos.x, p.pos.y, tyaw, Society.CraftLength(p.trip.craft)), b = new Vector4(hull.r, hull.g, hull.b, 2) });
                            }
                        }
                        persons.list.Add(new Agent { a = new Vector4(at.x, at.y, yaw, size), b = new Vector4(c.r, c.g, c.b, flag) });
                    }
                }
            if (people)
            {
                for (int k = 0; k < bridgeEnds.Length; k++)
                    bridgeEnds[k] = k < Society.bridges.Count ? new Vector4(Society.bridges[k].a.x, Society.bridges[k].a.y, Society.bridges[k].b.x, Society.bridges[k].b.y) : Vector4.zero;
                Shader.SetGlobalVectorArray("_TBridgeEnds", bridgeEnds);
            }
            if (people)
                foreach (var br in Society.bridges)
                {
                    // pieces about 4 m long; the shader lays them as one deck from bank to bank
                    float lenM = Vector2.Distance(br.a, br.b) * TerrariumSim.CellSize; int n = Mathf.Max(1, Mathf.CeilToInt(lenM / 4f));
                    for (int k = 0; k < n; k++)
                        (br.stone ? stoneBridges : timberBridges).list.Add(new Agent { a = new Vector4(br.a.x, br.a.y, br.b.x, br.b.y), b = new Vector4((k + .5f) / n, lenM / n + .08f, br.stone ? 1 : 0, 0) });
                }
            if (wildlife && !hideAgents)
                foreach (var h in Wild.herds)
                {
                    Color c = h.species == Species.Deer ? new Color(.47f, .31f, .19f) : h.species == Species.Ibex ? new Color(.58f, .53f, .45f) : new Color(.44f, .43f, .42f);
                    float spread = (h.species == Species.Wolf ? 2f : 3f) + 1.5f * Mathf.Sqrt(h.count);
                    for (int k = 0; k < h.count; k++)
                    {
                        float a = H01(h.id, k * 2) * 6.283f, r = Mathf.Sqrt(H01(h.id, k * 2 + 1)) * spread;
                        float wob = Mathf.Sin(t * .05f + k * 1.3f) * .8f;
                        var p = h.pos + new Vector2(Mathf.Cos(a + wob * .1f), Mathf.Sin(a + wob * .1f)) * r;
                        float yaw = h.heading + (H01(h.id, k + 99) - .5f) * 2.2f;
                        float sz = Wildlife.SizeM(h.species) * (.8f + .35f * H01(h.id, k + 7));
                        animals.list.Add(new Agent { a = new Vector4(p.x, p.y, yaw, sz), b = new Vector4(c.r, c.g, c.b, 0) });
                    }
                }

            var cam = Camera.main; if (!cam) return;
            float cpp = cam.orthographic ? 2 * cam.orthographicSize / Mathf.Max(1, cam.pixelHeight)
                                         : 2 * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) * 600f / Mathf.Max(1, cam.pixelHeight);
            var wb = new Bounds(Vector3.up * (sim.Relief * .5f) * TerrariumSim.VEX, new Vector3(sim.N + 40, (sim.Relief + 200) * TerrariumSim.VEX, sim.N + 40));
            foreach (var L in layers)
            {
                if (L.list.Count == 0) continue;
                if (L.buf == null || L.buf.count < L.list.Count)
                {
                    L.buf?.Release();
                    L.buf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(L.list.Count + 16), 32);
                }
                L.buf.SetData(L.list);
                L.args.SetData(new[] { new GraphicsBuffer.IndirectDrawIndexedArgs { indexCountPerInstance = L.mesh.GetIndexCount(0), instanceCount = (uint)L.list.Count, startIndex = L.mesh.GetIndexStart(0), baseVertexIndex = L.mesh.GetBaseVertex(0), startInstance = 0 } });
                L.mpb.SetBuffer("_Agents", L.buf);
                L.mpb.SetFloat("_Kind", L.kind); L.mpb.SetFloat("_MinPixels", L.minPx); L.mpb.SetFloat("_MaxBoost", L.maxBoost); L.mpb.SetFloat("_AgentCPP", cpp);
                Graphics.RenderMeshIndirect(new RenderParams(L.mat) { matProps = L.mpb, worldBounds = wb, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, L.mesh, L.args);
            }
        }

        // ---------------------------------------------------------------- for the inspector and status bar
        public string Summary()
        {
            if (!Ready) return "";
            var parts = new List<string>();
            if (people)
            {
                int villages = 0; float ha = 0;
                foreach (var b in Society.AllBands) if (b.settled) { villages++; foreach (var f in b.fields) ha += f.Ha; }
                int camps = Society.BandCount - villages;
                parts.Add($"{Society.Population} people in {Society.tribes.Count} civilizations: {villages} villages" + (camps > 0 ? $", {camps} camps" : "") + (villages > 0 ? $", {ha * 2.471f:0} acres of fields" : ""));
            }
            if (wildlife) parts.Add($"{Wild.Count(Species.Deer)} deer, {Wild.Count(Species.Ibex)} ibex, {Wild.Count(Species.Wolf)} wolves");
            return string.Join("  ·  ", parts);
        }

        public void Describe(Vector3 hit, List<string> lines)
        {
            if (!Ready) return;
            var at = new Vector2(hit.x, hit.z);
            Band near = null; float bd = 70;
            foreach (var b in Society.AllBands) { float d = Vector2.Distance(b.camp, at); if (d < bd) { bd = d; near = b; } }
            if (near != null)
            {
                int kids = 0, elders = 0; foreach (var p in near.People()) { if (p.Child) kids++; else if (p.Elder) elders++; }
                float need = 0; foreach (var p in near.People()) need += p.Need;
                lines.Add($"{near.name}, {(near.settled ? "a village" : "a band")} of the {near.tribe.name} ({near.tribe.era.ToLowerInvariant()})");
                lines.Add($"{near.Count} people in {near.households.Count} families: {kids} children, {elders} elders");
                lines.Add(near.moving ? "Moving camp" : $"{(near.settled ? "Grain and food" : "Food")} stored for {(need > 0 ? near.food / need : 0):0} days, firewood {near.wood:0} days");
                if (near.settled)
                {
                    int houses = 0; foreach (var bl in near.buildings) if (bl.built && bl.type == BuildingType.Longhouse) houses++;
                    float ha = 0, sown = 0; foreach (var f in near.fields) { ha += f.Ha; if (f.stage == FieldStage.Growing || f.stage == FieldStage.Ripe) sown += f.Ha; }
                    lines.Add($"{houses} longhouses, {ha:0.0} ha of fields ({sown:0.0} ha under crop)" + (near.projects.Count > 0 ? $", working on a {near.projects[0].what}" : ""));
                    if (near.WallLevel != WallKind.None || near.towers.Count > 0)
                        lines.Add((near.WallLevel != WallKind.None ? (near.WallLevel == WallKind.Bank ? "Ditch and bank" : near.WallLevel == WallKind.Palisade ? "Palisade" : "Stone wall") : "No wall")
                                  + (near.towers.Count > 0 ? $", {near.towers.Count} {(near.towers.Count == 1 ? "tower" : "towers")}" : "") + (near.raidsSuffered > 0 ? $"; raided {near.raidsSuffered} times" : ""));
                }
                lines.Add(TraitLine(near.tribe));
                if (near.tribe.techs != Tech.None)
                {
                    var known = new List<string>();
                    for (int bit = 1; bit <= (int)Tech.Boats; bit <<= 1) if (((int)near.tribe.techs & bit) != 0) known.Add(Society.TechName((Tech)bit));
                    lines.Add("Know " + string.Join(", ", known));
                }
                var works = new List<string>();
                foreach (var bl in near.buildings) if (bl.built && (bl.type == BuildingType.Kiln || bl.type == BuildingType.Smithy || bl.type == BuildingType.Market || bl.type == BuildingType.Boatyard))
                        works.Add(bl.type == BuildingType.Kiln ? "a pottery kiln" : bl.type == BuildingType.Smithy ? "a smithy" : bl.type == BuildingType.Market ? "a market"
                                  : $"a boatyard ({Society.CraftNames[Mathf.Max(1, Society.Craft(near.tribe))]})");
                int nb = 0; foreach (var br in Society.bridges) if (br.band == near) nb++;
                if (nb > 0) works.Add(nb == 1 ? "a bridge" : $"{nb} bridges");
                if (works.Count > 0) lines.Add("Has " + string.Join(", ", works));
                if (near.sickDays > 0) lines.Add($"A fever is going round" + (near.feverDead > 0 ? $"; {near.feverDead} dead so far" : ""));
                else if (near.immuneUntil > Society.Today) lines.Add("Recovering from a fever");
                string stores = Stores(near);
                if (stores.Length > 0) lines.Add(stores);
            }
            foreach (var b in Society.AllBands)
                foreach (var m in b.mines)
                    if (Vector2.Distance(m.cell, at) < 25)
                        lines.Add($"{(m.ore == 1 ? "A flint pit" : "A " + Society.OreNames[m.ore] + " mine")} of the {b.name}, {m.depth * 3.281f:0} ft deep, {m.mined:0} loads won" + (m.done ? ", abandoned" : ""));
            foreach (var br in Society.bridges)
                if (Society.DistToSegment(at, br.a, br.b) < 12)
                    lines.Add($"A {(br.stone ? "stone" : "timber")} bridge of the {br.band.name}, {Vector2.Distance(br.a, br.b) * TerrariumSim.CellSize * 3.281f:0} ft long" + (br.floodDays > 0 ? ", the flood is over its piers" : ""));
            var herd = Wild.Nearest(at, 30, false);
            if (herd != null) lines.Add(herd.species == Species.Wolf ? $"A pack of {herd.count} wolves" : $"A herd of {herd.count} {Wildlife.Names[(int)herd.species]}" + (herd.energy < .35f ? ", thin and hungry" : ""));
            int ci = Structures.Cell(at), fid = Structures.fieldOf[ci];
            if (Structures.kind[ci] == (byte)Ground.Field && fid > 0 && Structures.fields[fid] != null)
            {
                var f = Structures.fields[fid];
                string what = f.stage switch
                {
                    FieldStage.Fallow => "resting under grass and weeds",
                    FieldStage.Ploughed => "being hoed and sown",
                    FieldStage.Growing => f.growth < .3f ? "green with young grain" : f.growth < .8f ? "grain growing tall" : "grain turning gold",
                    FieldStage.Ripe => "ripe, waiting for the sickle",
                    _ => "stubble"
                };
                lines.Add($"A field of {f.Ha:0.0} ha, {what}; soil {(f.fert > .75f ? "rich" : f.fert > .5f ? "fair" : "worn out")}, cropped {f.cropYears} years");
            }
            int i = Land.Index(at);
            if (Land.IsShallowWater(i))
            {
                float k = Land.FishCapacity(i), f = Land.fish[i];
                if (k > .5f) lines.Add(f > k * .6f ? "Plenty of fish" : f > k * .25f ? "Some fish" : "Few fish left");
            }
            else if (Land.plantFood[i] > Land.AreaHa * 2) lines.Add("Berries, nuts and roots to gather");
        }

        public static string Stores(Band b)
        {
            var g = b.goods; var parts = new List<string>();
            void Add(Good k, string name) { if (g[(int)k] >= 1) parts.Add($"{g[(int)k]:0} {name}"); }
            Add(Good.Pots, "pots"); Add(Good.Flint, "loads of flint"); Add(Good.CopperOre, "of copper ore"); Add(Good.TinOre, "of tin ore"); Add(Good.IronOre, "of iron ore");
            Add(Good.Charcoal, "of charcoal"); Add(Good.Copper, "ingots of copper"); Add(Good.Bronze, "of bronze"); Add(Good.Iron, "of iron"); Add(Good.Gold, "of gold");
            float tools = g[(int)Good.CopperTools] + g[(int)Good.BronzeTools] + g[(int)Good.IronTools];
            if (tools >= 1) parts.Add($"{tools:0} metal tools");
            return parts.Count > 0 ? "Stores: " + string.Join(", ", parts) : "";
        }

        public static string TraitLine(Tribe t)
        {
            var words = new List<string>();
            if (t.T(Trait.Aggression) > .65f) words.Add("fierce"); else if (t.T(Trait.Aggression) < .35f) words.Add("peaceable");
            if (t.T(Trait.Caution) > .65f) words.Add("wary");
            if (t.T(Trait.Industry) > .65f) words.Add("hard-working");
            if (t.T(Trait.Trade) > .65f) words.Add("open to strangers");
            if (t.T(Trait.Curiosity) > .65f) words.Add("restless explorers");
            if (t.T(Trait.Tradition) > .65f) words.Add("bound to old ways");
            if (t.T(Trait.Seafaring) > .65f) words.Add("people of the water");
            if (t.T(Trait.Cohesion) > .65f) words.Add("gathered in one great town"); else if (t.T(Trait.Cohesion) < .3f) words.Add("scattered in small villages");
            return words.Count > 0 ? "Known as " + string.Join(", ", words) : "An even-tempered people";
        }
    }
}
