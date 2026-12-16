using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Terrarium
{
    /// <summary>
    /// Owns the GPU simulation: layered ground, water, sediment, snow, glaciers, soils, plants,
    /// fire, the atmosphere and the climate. Everything heavy runs in compute shaders; the CPU only
    /// reads small summaries back asynchronously, so the frame never waits on the GPU.
    ///
    /// Time: speed controls how many fixed steps are due. A frame may run zero or more steps
    /// of length <see cref="DT"/>. Slow
    /// processes run on a slower tick. Seasons follow the climate's year, and the land itself (rock,
    /// soil, forests, glaciers) evolves <see cref="landscapeTime"/> times faster than the seasons.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed partial class TerrariumSim : MonoBehaviour
    {
        public const float CellSize = WorldGen.CellSize;   // metres per grid cell
        public const float Exaggeration = 1.15f;            // heights drawn a little taller than true
        public const float VEX = Exaggeration / CellSize;   // drawing units (one per cell) per metre of height
        public const float DT = 0.15f;                      // longest simulated step (s)
        const float SlowTick = 0.5f;                        // simulated seconds between slow-process ticks
        const int GlacierSubsteps = 8;
        const float TidePeriod = 600f;

        [Header("World")]
        public int size = 1024;
        public Scenario scenario = Scenario.RiverDelta;
        public int seed = 0;

        [Header("Time")]
        [Tooltip("How much faster than real time the water runs. 1 = real time.")]
        [Range(1, 400)] public float speed = 4;
        [Tooltip("Landscape years per calendar year: how much faster rock, soil, forests and glaciers change than the seasons turn.")]
        [Range(1, 2000)] public float landscapeTime = 20;
        [Tooltip("Tectonic uplift in millimetres per landscape year, strongest on the raised side of the fault.")]
        [Range(0, 10)] public float upliftMm = 0;
        [Tooltip("Most simulation steps in one rendered frame.")]
        [Range(1, 64)] public int maxStepsPerFrame = 48;
        [Tooltip("At high speeds the simulation only takes the time left over above this frame rate.")]
        [Range(20, 120)] public float minFps = 50;
        public bool paused;

        [Header("Physics")]
        [Range(0, 3)] public float erosion = 1f;
        [Range(0, 3)] public float growth = 1f;
        [Range(0, 1)] public float extraRain;
        public float seaLevel = WorldGen.Sea;
        public float tide = .4f, wave = .25f;
        [Tooltip("Snowpack water gained per unit of snowfall: the snowpack is a season-long store.")]
        public float snowGain = 60;
        [Tooltip("Groundwater gained per unit soaked in: the aquifer is a season-long store.")]
        public float gwGain = 20;

        [Header("Ecology readback")]
        [Tooltip("Seconds of simulated time between ecological samples.")]
        public float ecoInterval = 6f;

        public int N { get; private set; }
        public float SimTime { get; private set; }

        // A daily decision may be older than the latest physical sample. Keep GPU time intact.
        internal double? ProcessingDaySeconds { get; set; }
        internal double LifeSeconds => ProcessingDaySeconds ?? SimTime;
        internal float LifePhase => Climate.PhaseAt(LifeSeconds);
        public WorldState World { get; private set; }
        public float Relief => relief;
        public Climate Climate { get; } = new Climate();
        public int EcoSize { get; private set; }
        public float[] Eco { get; private set; }     // height, water, veg or turbidity, material + cover
        public float[] Eco2 { get; private set; }    // rock type, exposed ore type, ore richness seen, placer gold
        public float[] Eco3 { get; private set; }    // plant cover: grass, shrubs, broadleaf, conifer (block means)
        public float[] Eco4 { get; private set; }    // glacier ice, groundwater saturation, organic matter, pH
        public float[] Eco5 { get; private set; }    // permafrost, fire or burn scar, stand age, boulders
        public Atmosphere Air { get; private set; }
        /// <summary>Total tectonic uplift so far, metres (times the uplift pattern).</summary>
        public float UpliftTotal => upTot;
        public int EcoVersion { get; private set; }
        public event Action Generated;
        /// <summary>Steps actually run this frame (the frame budget may lower the requested speed).</summary>
        public int StepsThisFrame { get; private set; }
        float budget = 6, smoothDt = 1f / 60f, flowRate;
        /// <summary>Simulated seconds per real second actually achieved (smoothed).</summary>
        public float ActualSpeed => flowRate;

        ComputeShader cs;
        int kFlux, kWater, kErode, kThermal, kBrush, kDerive, kEco, kHeights, kEcoInit, kGround, kLife, kGlacier, kMicro, kStructEdit, kPlan;
        // Q = groundwater, V = plant cover, O = soil, X = fire and disturbance, C = ice, debris, boulders, permafrost
        PingPong L1, L2, W, S, P, V, Q, O, X, C;
        public RenderTexture PlantTex => V?.Cur;
        public RenderTexture DerivedTex => D;
        public RenderTexture Layer2Tex => L2?.Cur;
        public RenderTexture WaterTex => W?.Cur;
        public RenderTexture IceTex => C?.Cur;
        public RenderTexture FireTex => X?.Cur;
        public RenderTexture SoilTex => O?.Cur;
        public RenderTexture MicroTex => Tm;
        RenderTexture F, D, E, E2, E3, E4, E5, Hs, Tm;
        Texture2D G1, G2, G3;
        readonly Vector4[] springs = new Vector4[8];
        float ecoTimer;
        int ecoPending, generation;
        double requestedSeconds, physicalTime;
        PeopleWorld living;

        void ResetPacing()
        {
            requestedSeconds = 0;
            physicalTime = SimTime;
            strikeTimer = 0;
            iceSeenAt = -999;
            living = GetComponent<PeopleWorld>();
        }
        float relief = 20;   // highest ground above the sea
        float slowAcc, microTimer, upTot, strikeTimer;
        Vector4 ignite;

        sealed class PingPong
        {
            public RenderTexture a, b; int i;
            public RenderTexture Cur => i == 0 ? a : b;
            public RenderTexture Next => i == 0 ? b : a;
            public void Swap() => i ^= 1;
            public void Release() { if (a) a.Release(); if (b) b.Release(); }
        }

        void OnEnable()
        {
            Application.runInBackground = true;   // keep simulating while another window has focus
            cs = Resources.Load<ComputeShader>("TerrariumSim");
            if (!SystemInfo.supportsComputeShaders || cs == null)
            {
                Debug.LogError("Terrarium needs compute shader support and Resources/TerrariumSim.compute.");
                enabled = false; return;
            }
            kFlux = cs.FindKernel("Flux"); kWater = cs.FindKernel("Water"); kErode = cs.FindKernel("Erode");
            kThermal = cs.FindKernel("Thermal"); kBrush = cs.FindKernel("Brush"); kDerive = cs.FindKernel("Derive"); kEco = cs.FindKernel("Eco"); kHeights = cs.FindKernel("Heights"); kEcoInit = cs.FindKernel("EcoInit"); kGround = cs.FindKernel("Ground");
            kLife = cs.FindKernel("Life"); kGlacier = cs.FindKernel("Glacier"); kMicro = cs.FindKernel("Micro");
            kStructEdit = cs.FindKernel("StructEdit"); kPlan = cs.FindKernel("Plan");
            Air = new Atmosphere();
            if (seed == 0) seed = UnityEngine.Random.Range(1, 999999);
            if (started) Generate();
        }

        bool started;
        void Start() { started = true; Generate(); }   // after every component has subscribed to Generated

        void OnDisable() { generation++; ReleaseAll(); Air?.Dispose(); Air = null; }

        void ReleaseAll()
        {
            L1?.Release(); L2?.Release(); W?.Release(); S?.Release(); P?.Release(); V?.Release(); Q?.Release(); O?.Release(); X?.Release(); C?.Release();
            if (G1) Destroy(G1); if (G2) Destroy(G2); if (G3) Destroy(G3); if (E2) E2.Release(); if (E3) E3.Release(); if (E4) E4.Release(); if (E5) E5.Release();
            if (F) F.Release(); if (D) D.Release(); if (E) E.Release(); if (Hs) Hs.Release(); if (Tm) Tm.Release();
            if (St) St.Release(); if (PlanRT) PlanRT.Release(); St = PlanRT = null;
            fieldBuf?.Release(); editBuf?.Release(); fieldBuf = editBuf = null; planPending = false;
            iceMaxBuf?.Release(); iceMaxBuf = null;
            L1 = L2 = W = S = P = V = Q = O = X = C = null; F = D = E = E2 = E3 = E4 = E5 = Hs = Tm = null; G1 = G2 = G3 = null;
        }

        static RenderTexture MakeRT(int n, GraphicsFormat fmt, FilterMode filter = FilterMode.Point)
        {
            var rt = new RenderTexture(n, n, 0, fmt) { enableRandomWrite = true, filterMode = filter, wrapMode = TextureWrapMode.Clamp, useMipMap = false };
            rt.Create();
            return rt;
        }

        static void Upload(RenderTexture rt, float[] data)
        {
            var t = new Texture2D(rt.width, rt.height, GraphicsFormat.R32G32B32A32_SFloat, TextureCreationFlags.None);
            t.SetPixelData(data, 0); t.Apply(false, false);
            Graphics.CopyTexture(t, rt);
            Destroy(t);
        }

        Texture2D StaticTex(float[] data)
        {
            var t = new Texture2D(N, N, GraphicsFormat.R32G32B32A32_SFloat, TextureCreationFlags.None) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.SetPixelData(data, 0); t.Apply(false, true);   // GPU only from here on
            return t;
        }

        static void Clear(RenderTexture rt)
        {
            var prev = RenderTexture.active; RenderTexture.active = rt;
            GL.Clear(false, true, Color.clear); RenderTexture.active = prev;
        }

        PingPong MakePP(int n) => new PingPong { a = MakeRT(n, GraphicsFormat.R32G32B32A32_SFloat), b = MakeRT(n, GraphicsFormat.R32G32B32A32_SFloat) };

        /// <summary>Every texture and buffer the engine runs on, sized for the current world.</summary>
        void Allocate()
        {
            generation++;
            ReleaseAll();
            N = size;
            L1 = MakePP(N); L2 = MakePP(N); W = MakePP(N); S = MakePP(N); P = MakePP(N); V = MakePP(N); Q = MakePP(N);
            O = MakePP(N); X = MakePP(N); C = MakePP(N);
            Tm = MakeRT(N, GraphicsFormat.R16G16B16A16_SFloat, FilterMode.Bilinear);
            F = MakeRT(N, GraphicsFormat.R32G32B32A32_SFloat);
            Hs = MakeRT(N, GraphicsFormat.R32G32_SFloat);
            D = MakeRT(N, GraphicsFormat.R32G32B32A32_SFloat, FilterMode.Bilinear);
            St = MakeRT(N, GraphicsFormat.R8G8B8A8_UNorm); PlanRT = MakeRT(N, GraphicsFormat.R8G8B8A8_UNorm);
            fieldBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1024, 16); fieldBuf.SetData(new Vector4[1024]);   // full float: half precision steps heights by 0.5 m up high, which drew terraces
            int ecoStep = Mathf.Max(2, N / 256); EcoSize = N / ecoStep;
            E = MakeRT(EcoSize, GraphicsFormat.R32G32B32A32_SFloat);
            E2 = MakeRT(EcoSize, GraphicsFormat.R32G32B32A32_SFloat);
            E3 = MakeRT(EcoSize, GraphicsFormat.R32G32B32A32_SFloat);
            E4 = MakeRT(EcoSize, GraphicsFormat.R32G32B32A32_SFloat);
            E5 = MakeRT(EcoSize, GraphicsFormat.R32G32B32A32_SFloat);
            G1 = StaticTex(World.G1); G2 = StaticTex(World.G2); G3 = StaticTex(World.G3);
            cs.SetInt("uEcoStep", ecoStep);
        }

        /// <summary>Build a fresh world with the current size, scenario and seed.</summary>
        public void Generate()
        {
            size = Mathf.Clamp(Mathf.ClosestPowerOfTwo(size), 256, 4096);
            var t0 = Time.realtimeSinceStartup;
            World = WorldGen.Generate(scenario, size, seed);
            float hmax = 0;
            for (int c = 0; c < size * size; c++)
            {
                int k = c * 4;
                hmax = Mathf.Max(hmax, World.L1[k] + World.L1[k + 1] + World.L1[k + 2] + World.L1[k + 3] + World.L2[k]);
            }
            relief = Mathf.Max(60f, hmax - seaLevel);
            Allocate();
            Upload(L1.Cur, World.L1); Upload(L2.Cur, World.L2); Upload(W.Cur, World.W); Upload(Q.Cur, World.Q);
            Clear(S.Cur); Clear(St); Clear(F); Clear(P.Cur); Clear(O.Cur); Clear(X.Cur); Clear(C.Cur); Clear(Tm);
            tide = World.tide; wave = World.wave;
            SimTime = 0; Eco = null; Eco2 = null; Eco3 = null; Eco4 = null; Eco5 = null; EcoVersion = 0; ecoPending = 0; ecoTimer = 0;
            slowAcc = 0; upTot = 0; microTimer = 0; ignite = Vector4.zero;
            ResetPacing();
            Climate.Reset(seed);
            Air.Reset(Climate.rh, Climate.temp);
            SetUniforms(DT);
            Heights();
            Micro();
            // start from a mature landscape: woods, scrub and meadows where the land suits them, soils,
            // permafrost and glaciers in balance with the climate
            Bind(kEcoInit);
            cs.SetTexture(kEcoInit, "oV", V.Next); cs.SetTexture(kEcoInit, "oL2", L2.Next);
            cs.SetTexture(kEcoInit, "oO", O.Next); cs.SetTexture(kEcoInit, "oX", X.Next); cs.SetTexture(kEcoInit, "oC", C.Next);
            cs.Dispatch(kEcoInit, Groups, Groups, 1);
            V.Swap(); L2.Swap(); O.Swap(); X.Swap(); C.Swap();
            Heights();
            // let the water find its level before the first frame: flows, lakes and springs settle
            for (int i = 0; i < SettleSteps; i++) Step(DT, settling: true);
            Micro();
            physicalTime = SimTime = 0;
            Derive();
            RequestEco();
            PublishGlobals();
            Debug.Log($"Terrarium: generated {WorldGen.Name(scenario)} at {N}x{N} (seed {seed}) in {(Time.realtimeSinceStartup - t0):0.00}s. " +
                      $"Ore cells: gold {World.goldCells}, copper {World.copperCells}, tin {World.tinCells}");
            Generated?.Invoke();
        }

        void Update()
        {
            if (L1 == null) return;
            // Frame budget: at high speeds the simulation takes whatever the frame rate can spare above
            // minFps, and no more. Each step costs about the same, so a few fewer steps a frame keeps the
            // picture fluid for only a small loss of speed. Uses a smoothed frame time so one-off hitches
            // (a screenshot, a regenerate) don't stall it, and adjusts gently so frame times stay even.
            float raw = Mathf.Min(Time.unscaledDeltaTime, .25f);
            smoothDt = Mathf.Lerp(smoothDt, raw, .08f);
            if (smoothDt > 1f / minFps) budget = Mathf.Max(1, budget * .96f);
            else if (smoothDt < 1f / (minFps + 12f)) budget = Mathf.Min(maxStepsPerFrame, budget + .25f);
            budget = Mathf.Min(budget, maxStepsPerFrame);
            // Wall time controls pacing only. The same ordered ticks run at every render rate.
            // Limit unserved speed requests under load. Already simulated time is never discarded.
            int limit = Mathf.Max(1, Mathf.FloorToInt(budget));
            bool hasLife = living && living.isActiveAndEnabled;
            StepsThisFrame = 0;
            if (!paused && (!hasLife || living.Ready))
            {
                requestedSeconds = System.Math.Min((maxStepsPerFrame + 1) * (double)DT,
                    requestedSeconds + speed * (double)Mathf.Min(Time.unscaledDeltaTime, .1f));
                while (requestedSeconds >= DT && StepsThisFrame < limit &&
                    ecoPending == 0 && !planPending && Air.CanAdvance(DT, strikeTimer) && (!hasLife || !living.DayDue))
                {
                    requestedSeconds -= DT;
                    Climate.Step(DT, SimTime, N, landscapeTime);
                    Lightning(DT);
                    Step(DT, false);
                    Air.Step(DT, this);
                    Climate.Animate(DT);
                    if (hasLife) living.MoveTick(DT);
                    StepsThisFrame++;
                    microTimer += DT;
                    if (microTimer >= 80) { microTimer -= 80; Micro(); }
                    ecoTimer += DT;
                    if (ecoTimer >= Mathf.Max(DT, ecoInterval)) { ecoTimer = 0; RequestEco(); }
                }
            }
            flowRate = Mathf.Lerp(flowRate, StepsThisFrame * DT / Mathf.Max(1e-3f, Time.unscaledDeltaTime), .1f);
            PublishGlobals();
        }

        int Groups => (N + 7) / 8;

        // Lightning: strikes fall under the strongest convective cells; in dry weather they start fires.
        void Lightning(float dts)
        {
            strikeTimer -= dts * Climate.conv;
            if (strikeTimer > 0) return;
            // strikes that can start a fire are rare: about one storm in this many seconds over a 12 km valley,
            // fewer over a smaller map (a 3 km map gets a sixteenth as many)
            strikeTimer = (40 + Climate.weather.Next() * 80) * Mathf.Pow(2048f / Mathf.Max(256, N), 2);
            if (Air.StormCell(N, Climate.weather, out var cell))
                ignite = new Vector4(cell.x + (Climate.weather.Next() * 40 - 20), cell.y + (Climate.weather.Next() * 40 - 20), 2.5f, 1);
        }

        void SetUniforms(float dt)
        {
            var e = World.edges;
            cs.SetInt("N", N);
            cs.SetFloat("uT", SimTime);
            cs.SetFloat("uSea", seaLevel);
            cs.SetFloat("uTide", tide * Mathf.Sin(SimTime / TidePeriod * Mathf.PI * 2));
            cs.SetFloat("uWave", wave + Climate.wave);
            cs.SetFloat("uDt", dt);
            cs.SetFloat("uTemp", Climate.temp);
            // Air cools about 6.5 C for every 1000 m of height (the standard lapse rate).
            cs.SetFloat("uLapse", .0065f);
            cs.SetFloat("uCell", CellSize);
            cs.SetFloat("uTMean", Climate.meanTemp);
            cs.SetFloat("uRelief", relief);
            cs.SetFloat("uOro", 1.5f);
            cs.SetFloat("uSeasonYr", 1f / Climate.yearLength);
            cs.SetFloat("uMorph", landscapeTime);
            cs.SetFloat("uUplift", upliftMm * .001f);
            cs.SetFloat("uQuake", Climate.Shaking);
            cs.SetFloat("uQuakeSlip", 0);
            cs.SetVector("uWind", new Vector4(Climate.windDir.x, Climate.windDir.y, Climate.windSpeed, 0));
            cs.SetVector("uIgnite", Vector4.zero);
            cs.SetFloat("uStormWind", Climate.stormWind);
            cs.SetVector("uInsect", Climate.insect);
            cs.SetFloat("uDry", Climate.dryYear);
            cs.SetFloat("uInversion", Climate.inversion);
            cs.SetFloat("uRainK", 1);
            cs.SetFloat("uExtraRain", extraRain * 4e-6f);
            cs.SetFloat("uSnowGain", snowGain);
            cs.SetFloat("uGwGain", gwGain);
            cs.SetVector("uSouth", new Vector4(-.55f, .42f, 0, 0));
            cs.SetFloat("uEvap", 3e-7f);
            cs.SetFloat("gUpTot", upTot);
            cs.SetVector("uEdge", new Vector4((int)e[0], (int)e[1], (int)e[2], (int)e[3]));
            int n = Mathf.Min(8, World.springs.Count);
            for (int i = 0; i < 8; i++)
                springs[i] = i < n ? new Vector4(World.springs[i].x, World.springs[i].z, World.springs[i].radius, World.springs[i].rate) : Vector4.zero;
            cs.SetVectorArray("uSrc", springs);
            cs.SetInt("uNSrc", n);
        }

        void Bind(int k, bool l1 = true, bool l2 = true, bool w = true, bool s = true)
        {
            if (l1) cs.SetTexture(k, "L1", L1.Cur);
            if (l2) cs.SetTexture(k, "L2", L2.Cur);
            if (w) cs.SetTexture(k, "W", W.Cur);
            if (s) cs.SetTexture(k, "S", S.Cur);
            cs.SetTexture(k, "Hs", Hs);
            cs.SetTexture(k, "P", P.Cur);
            cs.SetTexture(k, "G1", G1); cs.SetTexture(k, "G2", G2); cs.SetTexture(k, "G3", G3);
            cs.SetTexture(k, "Q", Q.Cur);
            cs.SetTexture(k, "V", V.Cur);
            cs.SetTexture(k, "O", O.Cur); cs.SetTexture(k, "X", X.Cur); cs.SetTexture(k, "C", C.Cur);
            cs.SetTexture(k, "T", Tm); cs.SetTexture(k, "Air", Air.Cur);
            cs.SetTexture(k, "St", St);
        }

        // ---------------------------------------------------------------- people's marks on the land
        RenderTexture St, PlanRT;
        GraphicsBuffer fieldBuf, editBuf;
        bool planPending;
        /// <summary>The structure map: fields, pasture, building floors and yards, path wear (see TerrariumSim.compute).</summary>
        public RenderTexture StructTex => St;

        /// <summary>Write changed cells of the structure map: x = cell index, y = packed RGBA8 (kind, field id low, high, wear).</summary>
        public void ApplyStructEdits(List<Vector2Int> edits)
        {
            if (St == null || edits.Count == 0) return;
            if (editBuf == null || editBuf.count < edits.Count) { editBuf?.Release(); editBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(edits.Count), 8); }
            editBuf.SetData(edits);
            cs.SetInt("uNEdits", edits.Count);
            cs.SetBuffer(kStructEdit, "Edits", editBuf); cs.SetTexture(kStructEdit, "oSt", St);
            cs.Dispatch(kStructEdit, (edits.Count + 63) / 64, 1, 1);
        }

        /// <summary>Per-field crop state read by the plants and drawn by the terrain: cover, stage, furrow direction, growth.</summary>
        public void SetFields(Vector4[] data, int count)
        {
            if (St == null) return;
            if (fieldBuf.count < count) { fieldBuf.Release(); fieldBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(count), 16); }
            fieldBuf.SetData(data, 0, 0, Mathf.Min(count, data.Length));
        }

        /// <summary>Ask for a fresh copy of the planning map (slope, fertility, aspect, water or woods per cell, RGBA8); the callback gets it when it arrives.</summary>
        public bool RequestPlan(Action<byte[]> done)
        {
            if (St == null || planPending) return false;
            Bind(kPlan); cs.SetTexture(kPlan, "oPlan", PlanRT);
            cs.Dispatch(kPlan, Groups, Groups, 1);
            planPending = true; int request = generation;
            AsyncGPUReadback.Request(PlanRT, 0, req =>
            {
                if (request != generation) return;
                planPending = false;
                if (req.hasError) { Debug.LogError("Planning readback failed."); done(null); return; }
                done(req.GetData<byte>().ToArray());
            });
            return true;
        }

        void Heights()
        {
            Bind(kHeights); cs.SetTexture(kHeights, "oHs", Hs);
            cs.Dispatch(kHeights, Groups, Groups, 1);
        }

        /// <summary>Advance the physical world by one step of the longest length.</summary>
        public void Step() => Step(DT, false);
        const int SettleSteps = 240;
        void Step(float dt, bool settling)
        {
            SetUniforms(dt);
            int g = Groups;
            // 1. outflow flux (in place)
            Bind(kFlux); cs.SetTexture(kFlux, "RWF", F);
            cs.Dispatch(kFlux, g, g, 1);
            // 2. water depth, velocity, suspended sediment, foam, ice, rain from the clouds
            Bind(kWater); cs.SetTexture(kWater, "F", F);
            cs.SetTexture(kWater, "oW", W.Next); cs.SetTexture(kWater, "oS", S.Next); cs.SetTexture(kWater, "oP", P.Next);
            cs.Dispatch(kWater, g, g, 1);
            W.Swap(); S.Swap(); P.Swap();
            // 3. erosion and deposition by flowing water
            Bind(kErode);
            cs.SetTexture(kErode, "oL1", L1.Next); cs.SetTexture(kErode, "oL2", L2.Next); cs.SetTexture(kErode, "oS", S.Next); cs.SetTexture(kErode, "oP", P.Next); cs.SetTexture(kErode, "oV", V.Next);
            cs.SetFloat("uKc", .016f); cs.SetFloat("uEro", settling ? 0 : erosion); cs.SetFloat("uGrow", growth * Climate.grow);
            cs.Dispatch(kErode, g, g, 1);
            L1.Swap(); L2.Swap(); S.Swap(); P.Swap(); V.Swap();
            // 4. groundwater: soaking in, creeping downhill underground, seeping out as springs
            Bind(kGround);
            cs.SetTexture(kGround, "oW", W.Next); cs.SetTexture(kGround, "oQ", Q.Next);
            cs.SetFloat("uGwK", settling ? .6f : .15f);
            cs.Dispatch(kGround, g, g, 1);
            W.Swap(); Q.Swap();
            // 5. slow processes, a couple of times per simulated second
            slowAcc += dt;
            if (slowAcc >= SlowTick || settling) { Slow(slowAcc, settling); slowAcc = 0; }
            // The normal tick writes physics heights and the atmosphere/view map in one pass.
            // During initial settling, only the height cache is needed.
            if (settling) Heights(); else Derive();
            // Avoid accumulating single-precision rounding error over years of short ticks.
            physicalTime += dt;
            SimTime = (float)physicalTime;
        }

        void Slow(float acc, bool settling)
        {
            int g = Groups;
            SetUniforms(acc);
            cs.SetFloat("uEro", settling ? 0 : erosion);
            cs.SetFloat("uGrow", growth * Climate.grow);
            // landslides, rockfall, creep, avalanches, blowing sand
            Bind(kThermal);
            cs.SetTexture(kThermal, "oL1", L1.Next); cs.SetTexture(kThermal, "oL2", L2.Next); cs.SetTexture(kThermal, "oC", C.Next);
            cs.SetTexture(kThermal, "oX", X.Next); cs.SetTexture(kThermal, "oV", V.Next);
            cs.SetFloat("uK", Mathf.Min(1, .85f * acc / .3f));
            cs.Dispatch(kThermal, g, g, 1);
            L1.Swap(); L2.Swap(); C.Swap(); X.Swap(); V.Swap();
            if (settling) return;
            // weathering, karst, uplift, snow, glacier balance, permafrost, soils, fire, plants
            float lyrs = acc / Climate.yearLength * landscapeTime;
            float slip = Climate.pendingSlip; Climate.pendingSlip = 0;
            cs.SetFloat("uQuakeSlip", slip);
            cs.SetVector("uIgnite", ignite); ignite = Vector4.zero;
            Bind(kLife); cs.SetBuffer(kLife, "Fields", fieldBuf);
            cs.SetTexture(kLife, "oL1", L1.Next); cs.SetTexture(kLife, "oL2", L2.Next); cs.SetTexture(kLife, "oW", W.Next);
            cs.SetTexture(kLife, "oV", V.Next); cs.SetTexture(kLife, "oO", O.Next); cs.SetTexture(kLife, "oX", X.Next); cs.SetTexture(kLife, "oC", C.Next);
            cs.Dispatch(kLife, g, g, 1);
            L1.Swap(); L2.Swap(); W.Swap(); V.Swap(); O.Swap(); X.Swap(); C.Swap();
            upTot += upliftMm * .001f * lyrs + slip;
            // glaciers flow, grind and leave moraines (in short sub-steps: ice flow is stiff); with no ice
            // anywhere on the map these sixteen passes would only copy the textures, so they are skipped
            cs.SetFloat("uDt", acc / GlacierSubsteps);
            for (int k = 0; k < (IceAnywhere ? GlacierSubsteps : 0); k++)
            {
                Heights();
                Bind(kGlacier);
                cs.SetTexture(kGlacier, "oC", C.Next); cs.SetTexture(kGlacier, "oL1", L1.Next); cs.SetTexture(kGlacier, "oL2", L2.Next);
                cs.Dispatch(kGlacier, g, g, 1);
                C.Swap(); L1.Swap(); L2.Swap();
            }
            cs.SetFloat("uQuakeSlip", 0);
            cs.SetVector("uIgnite", Vector4.zero);
        }

        /// <summary>Recompute sunshine, exposure and cold-air pooling (they change only as the land does).</summary>
        void Micro()
        {
            Bind(kMicro); cs.SetTexture(kMicro, "oT", Tm);
            cs.Dispatch(kMicro, Groups, Groups, 1);
        }

        /// <summary>Light a fire here (it only takes hold where there is fuel; damp ground puts it out).</summary>
        public void Ignite(float cellX, float cellZ, float radius) => ignite = new Vector4(cellX, cellZ, radius, 2);
        /// <summary>A spark that only catches where the fuel is dry enough to burn (a campfire, not the player's torch).</summary>
        public void Spark(float cellX, float cellZ, float radius) => ignite = new Vector4(cellX, cellZ, radius, 1);

        /// <summary>Set off an earthquake now.</summary>
        public void Earthquake(float magnitude) => Climate.Quake(magnitude, SimTime);

        void Derive()
        {
            // This kernel writes Hs, so do not bind it as an input here.
            cs.SetTexture(kDerive, "L1", L1.Cur); cs.SetTexture(kDerive, "L2", L2.Cur);
            cs.SetTexture(kDerive, "C", C.Cur); cs.SetTexture(kDerive, "W", W.Cur);
            cs.SetTexture(kDerive, "S", S.Cur);
            cs.SetTexture(kDerive, "oHs", Hs); cs.SetTexture(kDerive, "oD", D);
            cs.Dispatch(kDerive, Groups, Groups, 1);
        }

        /// <summary>Apply a brush. Modes: 0 add material, 1 dig, 2 smooth, 4 add water, 5 remove water, 6 plant, 7 clear plants.</summary>
        public void Brush(int mode, float amount, int material, float cellX, float cellZ, float radius)
        {
            if (L1 == null) return;
            SetUniforms(DT);
            Bind(kBrush, s: false);
            cs.SetTexture(kBrush, "oL1", L1.Next); cs.SetTexture(kBrush, "oL2", L2.Next); cs.SetTexture(kBrush, "oW", W.Next);
            cs.SetVector("uB", new Vector4(cellX, cellZ, radius, amount));
            cs.SetInt("uMode", mode); cs.SetInt("uMat", material);
            cs.Dispatch(kBrush, Groups, Groups, 1);
            L1.Swap(); L2.Swap(); W.Swap();
            Derive();
        }

        GraphicsBuffer iceMaxBuf; readonly uint[] zero1 = new uint[1];
        float iceSeenAt = -999;   // simulation time of the most recent ice sample
        /// <summary>True while there is glacier ice somewhere (or was in the last minute): otherwise the glacier substeps are skipped.</summary>
        public bool IceAnywhere => SimTime - iceSeenAt < 60f;

        void RequestEco()
        {
            if (iceMaxBuf == null) iceMaxBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, 4);
            iceMaxBuf.SetData(zero1);
            cs.SetBuffer(kEco, "IceMax", iceMaxBuf);
            Bind(kEco); cs.SetTexture(kEco, "oE", E); cs.SetTexture(kEco, "oE2", E2); cs.SetTexture(kEco, "oE3", E3);
            cs.SetTexture(kEco, "oE4", E4); cs.SetTexture(kEco, "oE5", E5);
            int g = (EcoSize + 7) / 8;
            cs.Dispatch(kEco, g, g, 1);
            // Publish all five grids together. A late callback from an earlier world cannot
            // complete this generation's request, even when both maps have the same dimensions.
            int request = generation;
            ecoPending = 6;
            bool failed = false;
            void Complete(bool error)
            {
                failed |= error;
                if (--ecoPending != 0) return;
                if (failed) { Debug.LogError("Ecology readback failed, retrying."); RequestEco(); }
                else EcoVersion++;
            }
            AsyncGPUReadback.Request(iceMaxBuf, req =>
            {
                if (request != generation) return;
                if (!req.hasError && System.BitConverter.Int32BitsToSingle((int)req.GetData<uint>()[0]) > 0)
                    iceSeenAt = SimTime;
                Complete(req.hasError);
            });
            void Read(RenderTexture texture, float[] target, Action<float[]> publish)
            {
                AsyncGPUReadback.Request(texture, 0, req =>
                {
                    if (request != generation) return;
                    if (!req.hasError)
                    {
                        var data = req.GetData<float>();
                        if (target == null || target.Length != data.Length) target = new float[data.Length];
                        data.CopyTo(target);
                        publish(target);
                    }
                    Complete(req.hasError);
                });
            }
            Read(E, Eco, v => Eco = v);
            Read(E2, Eco2, v => Eco2 = v);
            Read(E3, Eco3, v => Eco3 = v);
            Read(E4, Eco4, v => Eco4 = v);
            Read(E5, Eco5, v => Eco5 = v);
        }

        /// <summary>Mean plant cover around a cell: grass, shrubs, broadleaf, conifer (0..1 each).</summary>
        public Vector4 PlantsAt(float cellX, float cellZ)
        {
            if (Eco3 == null) return Vector4.zero;
            float s = (float)N / EcoSize;
            int i = Mathf.Clamp((int)(cellX / s), 0, EcoSize - 1), j = Mathf.Clamp((int)(cellZ / s), 0, EcoSize - 1);
            int c = (j * EcoSize + i) * 4;
            return new Vector4(Eco3[c], Eco3[c + 1], Eco3[c + 2], Eco3[c + 3]);
        }

        /// <summary>Soil and ice summaries at a cell: e4 = ice, groundwater saturation, organic, pH;
        /// e5 = permafrost, fire (over 1 = burning, else scar), stand age, boulders.</summary>
        public bool SoilAt(float cellX, float cellZ, out Vector4 e4, out Vector4 e5)
        {
            e4 = e5 = default;
            if (Eco4 == null || Eco5 == null) return false;
            float s = (float)N / EcoSize;
            int i = Mathf.Clamp((int)(cellX / s), 0, EcoSize - 1), j = Mathf.Clamp((int)(cellZ / s), 0, EcoSize - 1);
            int c = (j * EcoSize + i) * 4;
            e4 = new Vector4(Eco4[c], Eco4[c + 1], Eco4[c + 2], Eco4[c + 3]);
            e5 = new Vector4(Eco5[c], Eco5[c + 1], Eco5[c + 2], Eco5[c + 3]);
            return true;
        }

        /// <summary>The ecology summaries at a cell (nearest), or false before the first readback.</summary>
        public bool EcoAt(float cellX, float cellZ, out Vector4 e, out Vector4 e2)
        {
            e = e2 = default;
            if (Eco == null || Eco2 == null) return false;
            float s = (float)N / EcoSize;
            int i = Mathf.Clamp((int)(cellX / s), 0, EcoSize - 1), j = Mathf.Clamp((int)(cellZ / s), 0, EcoSize - 1);
            int c = (j * EcoSize + i) * 4;
            e = new Vector4(Eco[c], Eco[c + 1], Eco[c + 2], Eco[c + 3]);
            e2 = new Vector4(Eco2[c], Eco2[c + 1], Eco2[c + 2], Eco2[c + 3]);
            return true;
        }

        /// <summary>Terrain-plus-water height at a cell from the latest ecology summary (bilinear).</summary>
        public float SurfaceAt(float cellX, float cellZ)
        {
            if (Eco == null) return seaLevel;
            float s = (float)N / EcoSize;
            float x = Mathf.Clamp(cellX / s - .5f, 0, EcoSize - 1.001f), z = Mathf.Clamp(cellZ / s - .5f, 0, EcoSize - 1.001f);
            int i = (int)x, j = (int)z; float tx = x - i, tz = z - j;
            float H(int a, int b) { int c = (b * EcoSize + a) * 4; return Eco[c] + Eco[c + 1]; }
            return Mathf.Lerp(Mathf.Lerp(H(i, j), H(i + 1, j), tx), Mathf.Lerp(H(i, j + 1), H(i + 1, j + 1), tx), tz);
        }

        /// <summary>Intersect a world-space ray with the landscape. Returns the hit in cells (x, height, z).</summary>
        public bool Raycast(Ray ray, out Vector3 cell)
        {
            cell = default;
            if (Eco == null) return false;
            float half = N * .5f, stepLen = Mathf.Max(1f, N / 512f);
            float Above(Vector3 p) => p.y - SurfaceAt(p.x + half, p.z + half) * VEX;
            // start where the ray enters the map's bounding box
            var b = new Bounds(new Vector3(0, (relief + seaLevel) * .5f * VEX, 0), new Vector3(N, (relief + seaLevel + 40) * VEX, N));
            if (!b.IntersectRay(ray, out float t0)) return false;
            Vector3 prev = ray.GetPoint(t0); float fPrev = Above(prev);
            for (float t = t0 + stepLen; t < t0 + N * 4; t += stepLen)
            {
                var p = ray.GetPoint(t);
                if (Mathf.Abs(p.x) > half + 1 || Mathf.Abs(p.z) > half + 1) { if (t > t0 + 4) break; continue; }
                float f = Above(p);
                if (f <= 0)
                {
                    float lo = t - stepLen, hi = t;
                    for (int i = 0; i < 12; i++) { float m = (lo + hi) * .5f; if (Above(ray.GetPoint(m)) > 0) lo = m; else hi = m; }
                    var h = ray.GetPoint(hi);
                    cell = new Vector3(h.x + half, h.y / VEX, h.z + half);
                    return true;
                }
                prev = p; fPrev = f;
            }
            return false;
        }

        void PublishGlobals()
        {
            Shader.SetGlobalTexture("_TL1", L1.Cur); Shader.SetGlobalTexture("_TL2", L2.Cur);
            Shader.SetGlobalTexture("_TW", W.Cur); Shader.SetGlobalTexture("_TS", S.Cur);
            Shader.SetGlobalTexture("_TD", D);
            Shader.SetGlobalTexture("_TP", P.Cur);
            Shader.SetGlobalTexture("_TV", V.Cur); Shader.SetGlobalTexture("_TQ", Q.Cur);
            Shader.SetGlobalTexture("_TG3", G3);
            Shader.SetGlobalTexture("_TC", C.Cur); Shader.SetGlobalTexture("_TX", X.Cur); Shader.SetGlobalTexture("_TO", O.Cur);
            Shader.SetGlobalTexture("_TMicro", Tm); Shader.SetGlobalTexture("_TAir", Air.Cur);
            Shader.SetGlobalTexture("_TSt", St); Shader.SetGlobalBuffer("_TFields", fieldBuf);
            Shader.SetGlobalFloat("gUpTot", upTot);
            Shader.SetGlobalFloat("_TTempSea", Climate.temp);
            Shader.SetGlobalFloat("_TRelief", relief);
            Shader.SetGlobalVector("_TWind", new Vector4(Climate.windDir.x, Climate.windDir.y, Climate.windSpeed, Air.WeatherTime));
            Shader.SetGlobalVector("_TCloudOff", Air.Offset / CellSize);   // in cells
            Shader.SetGlobalFloat("_TFlowRate", paused ? 0 : flowRate);
            Shader.SetGlobalTexture("_TG1", G1); Shader.SetGlobalTexture("_TG2", G2);
            Shader.SetGlobalInt("_TN", N);
            Shader.SetGlobalFloat("_TSea", seaLevel);
            Shader.SetGlobalFloat("_TTide", tide * Mathf.Sin(SimTime / TidePeriod * Mathf.PI * 2));
            Shader.SetGlobalFloat("_TWave", wave + Climate.wave);
            Shader.SetGlobalFloat("_TT", Time.time);
            Shader.SetGlobalFloat("_TRT", Time.time);
            Shader.SetGlobalFloat("_TLight", Climate.light);
            Shader.SetGlobalFloat("_TCloud", Climate.cloud);
            Shader.SetGlobalFloat("_TFlash", 0);   // lightning off for now
            Shader.SetGlobalFloat("_TVEX", VEX);
            Shader.SetGlobalFloat("_TMaxY", (relief + seaLevel + 60f) * VEX);   // shadow rays stop once above every peak
            Shader.SetGlobalVector("_TSun", new Vector3(-.55f, .62f, .42f).normalized);
            Shader.SetGlobalVector("_TGrass", Climate.grass);
        }

        // ------------------------------------------------------------------ springs and edges
        public void AddSpring(float x, float z, float radius, float rate)
        {
            if (World.springs.Count >= 8) World.springs.RemoveAt(0);
            World.springs.Add(new Spring { x = x, z = z, radius = radius, rate = rate });
        }

        public bool RemoveSpringNear(float x, float z, float within)
        {
            for (int i = 0; i < World.springs.Count; i++)
                if (new Vector2(World.springs[i].x - x, World.springs[i].z - z).magnitude < within) { World.springs.RemoveAt(i); return true; }
            return false;
        }

        public void SetEdge(int side, EdgeMode mode) => World.edges[side] = mode;
    }
}
