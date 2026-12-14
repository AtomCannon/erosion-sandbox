using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Terrarium
{
    /// <summary>
    /// Owns the GPU simulation: layered ground, water, sediment, snow and ice, plus the climate.
    /// Everything heavy runs in compute shaders; the CPU only reads a small ecology summary
    /// back asynchronously, so the frame never waits on the GPU.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class TerrariumSim : MonoBehaviour
    {
        public const float CellSize = WorldGen.CellSize;   // metres per grid cell
        public const float Exaggeration = 1.15f;            // heights drawn a little taller than true
        public const float VEX = Exaggeration / CellSize;   // drawing units (one per cell) per metre of height
        public const float DT = 0.15f;                      // simulated seconds per step
        const float TidePeriod = 600f;

        [Header("World")]
        public int size = 1024;
        public Scenario scenario = Scenario.RiverDelta;
        public int seed = 0;

        [Header("Time")]
        [Tooltip("How much faster than real time the water runs. 1 = real time.")]
        [Range(1, 400)] public float speed = 30;
        [Tooltip("Most simulation steps in one rendered frame.")]
        [Range(1, 64)] public int maxStepsPerFrame = 48;
        public bool paused;

        [Header("Physics")]
        [Range(0, 3)] public float erosion = 1f;
        [Range(0, 3)] public float growth = 1f;
        [Range(0, 1)] public float extraRain;
        public float seaLevel = WorldGen.Sea;
        public float tide = .4f, wave = .25f;

        [Header("Ecology readback")]
        public float ecoInterval = 1.5f;

        public int N { get; private set; }
        public float SimTime { get; private set; }
        public WorldState World { get; private set; }
        public float Relief => relief;
        public Climate Climate { get; } = new Climate();
        public int EcoSize { get; private set; }
        public float[] Eco { get; private set; }     // height, water, veg or turbidity, material + cover
        public float[] Eco2 { get; private set; }    // rock type, exposed ore type, ore richness seen, placer gold
        public float[] Eco3 { get; private set; }    // plant cover: grass, shrubs, broadleaf, conifer (block means)
        public int EcoVersion { get; private set; }
        public event Action Generated;
        /// <summary>Steps actually run this frame (the frame budget may lower the requested speed).</summary>
        public int StepsThisFrame { get; private set; }
        float budget = 6, smoothDt = 1f / 60f, stepDebt, flowRate;
        /// <summary>Simulated seconds per real second actually achieved (smoothed).</summary>
        public float ActualSpeed => flowRate;

        ComputeShader cs;
        int kFlux, kWater, kErode, kThermal, kBrush, kDerive, kEco, kHeights, kEcoInit, kGround;
        PingPong L1, L2, W, S, P, V, Q;   // Q = groundwater   // V = plant cover (grass, shrubs, broadleaf, conifer)
        public RenderTexture PlantTex => V?.Cur;
        public RenderTexture DerivedTex => D;
        public RenderTexture Layer2Tex => L2?.Cur;
        RenderTexture F, D, E, E2, E3, Hs;
        Texture2D G1, G2, G3;
        readonly Vector4[] springs = new Vector4[8];
        float ecoTimer; bool ecoPending; int stepCount;
        float relief = 20;   // highest ground above the sea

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
            if (seed == 0) seed = UnityEngine.Random.Range(1, 999999);
            if (started) Generate();
        }

        bool started;
        void Start() { started = true; Generate(); }   // after every component has subscribed to Generated

        void OnDisable() => ReleaseAll();

        void ReleaseAll()
        {
            L1?.Release(); L2?.Release(); W?.Release(); S?.Release(); P?.Release(); V?.Release(); Q?.Release();
            if (G1) Destroy(G1); if (G2) Destroy(G2); if (G3) Destroy(G3); if (E2) E2.Release(); if (E3) E3.Release();
            if (F) F.Release(); if (D) D.Release(); if (E) E.Release(); if (Hs) Hs.Release();
            L1 = L2 = W = S = P = V = Q = null; F = D = E = E2 = E3 = Hs = null; G1 = G2 = G3 = null;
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
            ReleaseAll();
            N = size;
            L1 = MakePP(N); L2 = MakePP(N); W = MakePP(N); S = MakePP(N); P = MakePP(N); V = MakePP(N); Q = MakePP(N);
            F = MakeRT(N, GraphicsFormat.R32G32B32A32_SFloat);
            Hs = MakeRT(N, GraphicsFormat.R32G32_SFloat);
            D = MakeRT(N, GraphicsFormat.R16G16B16A16_SFloat, FilterMode.Bilinear);
            int ecoStep = Mathf.Max(2, N / 256); EcoSize = N / ecoStep;
            E = MakeRT(EcoSize, GraphicsFormat.R32G32B32A32_SFloat);
            E2 = MakeRT(EcoSize, GraphicsFormat.R32G32B32A32_SFloat);
            E3 = MakeRT(EcoSize, GraphicsFormat.R32G32B32A32_SFloat);
            G1 = StaticTex(World.G1); G2 = StaticTex(World.G2); G3 = StaticTex(World.G3);
            Upload(L1.Cur, World.L1); Upload(L2.Cur, World.L2); Upload(W.Cur, World.W); Upload(Q.Cur, World.Q);
            Clear(S.Cur); Clear(F); Clear(P.Cur);
            cs.SetInt("uEcoStep", ecoStep);
            tide = World.tide; wave = World.wave;
            SimTime = 0; Eco = null; Eco2 = null; Eco3 = null; EcoVersion = 0; ecoPending = false; ecoTimer = 0;
            Climate.Reset();
            SetUniforms();
            Heights();
            // start from a mature landscape: woods, scrub and meadows where the land suits them
            Bind(kEcoInit); cs.SetTexture(kEcoInit, "oV", V.Next); cs.SetTexture(kEcoInit, "oL2", L2.Next);
            cs.Dispatch(kEcoInit, Groups, Groups, 1);
            V.Swap(); L2.Swap();
            // let the water find its level before the first frame: flows, lakes and springs settle
            for (int i = 0; i < SettleSteps; i++) Step(settling: true);
            SimTime = 0;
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
            float frameDt = Mathf.Min(Time.deltaTime, 0.1f);
            // Frame budget: never let the simulation drag the frame rate below about 30 fps.
            // Uses a smoothed frame time so one-off hitches (a screenshot, a regenerate) don't stall it.
            float raw = Mathf.Min(Time.unscaledDeltaTime, .25f);
            smoothDt = Mathf.Lerp(smoothDt, raw, .1f);
            if (smoothDt > 1f / 30f) budget = Mathf.Max(1, budget * .93f);
            else if (smoothDt < 1f / 40f) budget = Mathf.Min(maxStepsPerFrame, budget + .5f);
            budget = Mathf.Min(budget, maxStepsPerFrame);
            // speed is a multiple of real time: at 1 the water moves exactly as fast as real water
            if (paused) { StepsThisFrame = 0; stepDebt = 0; }
            else
            {
                stepDebt += speed * Mathf.Min(Time.unscaledDeltaTime, .1f) / DT;
                StepsThisFrame = Mathf.Min(Mathf.FloorToInt(stepDebt), Mathf.Max(1, Mathf.FloorToInt(budget)));
                stepDebt = Mathf.Min(stepDebt - StepsThisFrame, 2);   // don't bank steps the budget refused
            }
            flowRate = Mathf.Lerp(flowRate, StepsThisFrame * DT / Mathf.Max(1e-3f, Time.unscaledDeltaTime), .05f);
            if (StepsThisFrame > 0)
            {
                Climate.Step(DT * StepsThisFrame, SimTime);
                for (int i = 0; i < StepsThisFrame; i++) Step();
                Derive();
            }
            Climate.Animate(frameDt);
            ecoTimer += Time.unscaledDeltaTime;
            if (ecoTimer >= ecoInterval && !ecoPending) { ecoTimer = 0; RequestEco(); }
            PublishGlobals();
        }

        int Groups => (N + 7) / 8;

        void SetUniforms()
        {
            var e = World.edges;
            cs.SetInt("N", N);
            cs.SetFloat("uT", SimTime);
            cs.SetFloat("uSea", seaLevel);
            cs.SetFloat("uTide", tide * Mathf.Sin(SimTime / TidePeriod * Mathf.PI * 2));
            cs.SetFloat("uWave", wave + Climate.wave);
            cs.SetFloat("uDt", DT);
            cs.SetFloat("uTemp", Climate.temp);
            // Air cools about 6.5 C for every 1000 m of height (the standard lapse rate).
            cs.SetFloat("uLapse", .0065f);
            cs.SetFloat("uCell", CellSize);
            cs.SetFloat("uTMean", Climate.meanTemp);
            cs.SetFloat("uRelief", relief);
            cs.SetFloat("uOro", 1.5f);
            cs.SetFloat("uPrecip", Climate.precip + extraRain * .0015f);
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
        }

        void Heights()
        {
            Bind(kHeights); cs.SetTexture(kHeights, "oHs", Hs);
            cs.Dispatch(kHeights, Groups, Groups, 1);
        }

        /// <summary>Advance the physical world by one fixed step.</summary>
        public void Step() => Step(false);
        const int SettleSteps = 240;
        void Step(bool settling)
        {
            SetUniforms();
            int g = Groups;
            // 1. outflow flux (in place)
            Bind(kFlux); cs.SetTexture(kFlux, "RWF", F);
            cs.Dispatch(kFlux, g, g, 1);
            // 2. water depth, velocity, suspended sediment, foam, ice
            Bind(kWater); cs.SetTexture(kWater, "F", F);
            cs.SetTexture(kWater, "oW", W.Next); cs.SetTexture(kWater, "oS", S.Next); cs.SetTexture(kWater, "oP", P.Next);
            cs.SetFloat("uEvap", .00004f);
            cs.Dispatch(kWater, g, g, 1);
            W.Swap(); S.Swap(); P.Swap();
            // 3. erosion, deposition, vegetation, snow
            Bind(kErode);
            cs.SetTexture(kErode, "oL1", L1.Next); cs.SetTexture(kErode, "oL2", L2.Next); cs.SetTexture(kErode, "oS", S.Next); cs.SetTexture(kErode, "oW", W.Next); cs.SetTexture(kErode, "oP", P.Next); cs.SetTexture(kErode, "oV", V.Next);
            cs.SetFloat("uKc", .022f); cs.SetFloat("uEro", settling ? 0 : erosion); cs.SetFloat("uGrow", growth * Climate.grow);
            cs.SetFloat("uWeather", settling ? 0 : .00006f * erosion);   // bare rock: about 15 cm of soil a year
            cs.Dispatch(kErode, g, g, 1);
            L1.Swap(); L2.Swap(); S.Swap(); W.Swap(); P.Swap(); V.Swap();
            // 3b. groundwater: soaking in, creeping downhill underground, seeping out as springs
            Bind(kGround);
            cs.SetTexture(kGround, "oW", W.Next); cs.SetTexture(kGround, "oQ", Q.Next);
            cs.SetFloat("uGwK", settling ? .6f : .15f);
            cs.Dispatch(kGround, g, g, 1);
            W.Swap(); Q.Swap();
            // 4. slumping of steep slopes (slow process: every other step, twice as strong)
            if ((stepCount++ & 1) == 0)
            {
                Bind(kThermal);
                cs.SetTexture(kThermal, "oL1", L1.Next); cs.SetTexture(kThermal, "oL2", L2.Next);
                cs.SetFloat("uK", .85f);
                cs.Dispatch(kThermal, g, g, 1);
                L1.Swap(); L2.Swap();
            }
            // 5. cache terrain and water-surface heights for the next step's neighbour reads
            Heights();
            SimTime += DT;
        }

        void Derive()
        {
            Bind(kDerive); cs.SetTexture(kDerive, "oD", D);
            cs.Dispatch(kDerive, Groups, Groups, 1);
        }

        /// <summary>Apply a brush. Modes: 0 add material, 1 dig, 2 smooth, 4 add water, 5 remove water, 6 plant, 7 clear plants.</summary>
        public void Brush(int mode, float amount, int material, float cellX, float cellZ, float radius)
        {
            if (L1 == null) return;
            SetUniforms();
            Bind(kBrush, s: false);
            cs.SetTexture(kBrush, "oL1", L1.Next); cs.SetTexture(kBrush, "oL2", L2.Next); cs.SetTexture(kBrush, "oW", W.Next);
            cs.SetVector("uB", new Vector4(cellX, cellZ, radius, amount));
            cs.SetInt("uMode", mode); cs.SetInt("uMat", material);
            cs.Dispatch(kBrush, Groups, Groups, 1);
            L1.Swap(); L2.Swap(); W.Swap();
            Heights();
            Derive();
        }

        void RequestEco()
        {
            Bind(kEco); cs.SetTexture(kEco, "oE", E); cs.SetTexture(kEco, "oE2", E2); cs.SetTexture(kEco, "oE3", E3);
            int g = (EcoSize + 7) / 8;
            cs.Dispatch(kEco, g, g, 1);
            ecoPending = true;
            int n = N;
            AsyncGPUReadback.Request(E, 0, req =>
            {
                ecoPending = false;
                if (req.hasError || n != N || E == null) return;
                var data = req.GetData<float>();
                if (Eco == null || Eco.Length != data.Length) Eco = new float[data.Length];
                data.CopyTo(Eco);
                EcoVersion++;
            });
            AsyncGPUReadback.Request(E2, 0, req =>
            {
                if (req.hasError || n != N || E2 == null) return;
                var data = req.GetData<float>();
                if (Eco2 == null || Eco2.Length != data.Length) Eco2 = new float[data.Length];
                data.CopyTo(Eco2);
            });
            AsyncGPUReadback.Request(E3, 0, req =>
            {
                if (req.hasError || n != N || E3 == null) return;
                var data = req.GetData<float>();
                if (Eco3 == null || Eco3.Length != data.Length) Eco3 = new float[data.Length];
                data.CopyTo(Eco3);
            });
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
