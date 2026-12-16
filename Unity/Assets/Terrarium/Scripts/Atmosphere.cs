using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Terrarium
{
    /// <summary>
    /// The atmosphere over the map on a 256 x 256 grid (TerrariumAir.compute): vapour carried on the
    /// wind, clouds that form where air is lifted (mountains, fronts, convection), rain that falls only
    /// under them, rain shadows in the lee. Weather runs as a time-lapse of TimeLapse times the water
    /// clock, so a storm crosses the map in a few minutes at real-time speed.
    /// </summary>
    public sealed class Atmosphere : System.IDisposable
    {
        public const int M = 256;
        public const float TimeLapse = 3f;

        readonly ComputeShader cs;
        readonly int kAir;
        RenderTexture a, b; int i;
        public RenderTexture Cur => i == 0 ? a : b;
        RenderTexture Next => i == 0 ? b : a;
        public float WeatherTime { get; private set; }
        /// <summary>How far the wind has carried the air since the start, in metres.</summary>
        public Vector2 Offset { get; private set; }
        public float[] Data { get; private set; }   // last readback: vapour, cloud, rain, lift per air cell
        public float MeanRain { get; private set; }  // mm/h over the map
        public float RainCover { get; private set; } // share of the map under rain
        public bool Pending { get; private set; }
        int generation;
        float timer;
        const float SampleInterval = 2f;

        // Lightning reads the most recent sample. Do not cross its next use or skip a sample.
        internal bool CanAdvance(float dt, float strikeTimer) =>
            !Pending || (timer + dt < SampleInterval && strikeTimer > dt);

        internal void Save(System.IO.BinaryWriter w)
        {
            w.Write(WeatherTime); w.Write(Offset.x); w.Write(Offset.y); w.Write(timer);
            w.Write(MeanRain); w.Write(RainCover);
            TerrariumSim.SaveSample(w, Data);
        }

        internal void Load(System.IO.BinaryReader r)
        {
            WeatherTime = r.ReadSingle(); Offset = new Vector2(r.ReadSingle(), r.ReadSingle()); timer = r.ReadSingle();
            MeanRain = r.ReadSingle(); RainCover = r.ReadSingle();
            Data = TerrariumSim.LoadSample(r, M);
        }

        public Atmosphere()
        {
            cs = Resources.Load<ComputeShader>("TerrariumAir");
            kAir = cs.FindKernel("Air");
            a = Make(); b = Make();
        }

        static RenderTexture Make()
        {
            var rt = new RenderTexture(M, M, 0, GraphicsFormat.R32G32B32A32_SFloat) { enableRandomWrite = true, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            rt.Create();
            return rt;
        }

        /// <summary>Fill the sky with air of the given humidity (no clouds yet).</summary>
        public void Reset(float rh, float tempSea)
        {
            float qs = 40 * Mathf.Exp(.06f * (tempSea - 20)) * rh;
            var t = new Texture2D(M, M, GraphicsFormat.R32G32B32A32_SFloat, TextureCreationFlags.None);
            var px = new float[M * M * 4];
            for (int c = 0; c < M * M; c++) px[c * 4] = qs;
            t.SetPixelData(px, 0); t.Apply(false, false);
            Graphics.CopyTexture(t, a); Graphics.CopyTexture(t, b);
            Object.Destroy(t);
            WeatherTime = 0; Offset = Vector2.zero; Data = null; Pending = false; generation++; timer = 0; MeanRain = 0; RainCover = 0;
        }

        /// <summary>Advance the weather by dt seconds of the water clock.</summary>
        public void Step(float dt, TerrariumSim sim)
        {
            var cl = sim.Climate;
            float dtA = dt * TimeLapse;
            // keep each sub-step short enough for the cloud physics; one is usually enough
            int sub = Mathf.Clamp(Mathf.CeilToInt(dtA / 6f), 1, 8);
            dtA /= sub;
            cs.SetInt("M", M); cs.SetInt("N", sim.N);
            cs.SetFloat("uCellA", sim.N * TerrariumSim.CellSize / M);
            cs.SetFloat("uDtA", dtA);
            cs.SetVector("uWindA", new Vector4(cl.windDir.x, cl.windDir.y, cl.windSpeed, 0));
            cs.SetFloat("uTempA", cl.temp); cs.SetFloat("uLapseA", .0065f); cs.SetFloat("uSeaA", sim.seaLevel);
            cs.SetFloat("uRelief", sim.Relief);
            cs.SetFloat("uRH", Mathf.Clamp01(cl.rh + sim.extraRain * .25f));
            cs.SetFloat("uFront", Mathf.Clamp01(cl.front + sim.extraRain * .5f));
            cs.SetFloat("uConv", cl.conv);
            cs.SetFloat("uLapseK", TimeLapse);
            cs.SetTexture(kAir, "D", sim.DerivedTex);
            cs.SetTexture(kAir, "V", sim.PlantTex);
            cs.SetTexture(kAir, "W", sim.WaterTex);
            int g = M / 8;
            for (int s = 0; s < sub; s++)
            {
                WeatherTime += dtA;
                Offset += cl.windDir * cl.windSpeed * dtA;
                cs.SetFloat("uTimeA", WeatherTime);
                cs.SetVector("uOffsetA", Offset);
                cs.SetTexture(kAir, "A", Cur); cs.SetTexture(kAir, "oA", Next);
                cs.Dispatch(kAir, g, g, 1);
                i ^= 1;
            }
            timer += dt;
            if (timer >= SampleInterval && !Pending)
            {
                timer -= SampleInterval; Pending = true; int request = generation;
                AsyncGPUReadback.Request(Cur, 0, r =>
                {
                    if (generation != request) return;
                    Pending = false;
                    if (r.hasError) { Debug.LogError("Atmosphere readback failed."); return; }
                    var d = r.GetData<float>();
                    if (Data == null || Data.Length != d.Length) Data = new float[d.Length];
                    d.CopyTo(Data);
                    float sum = 0; int wet = 0;
                    for (int c = 0; c < M * M; c++) { float rr = Data[c * 4 + 2]; sum += rr; if (rr > .5f) wet++; }
                    MeanRain = sum / (M * M); RainCover = wet / (float)(M * M);
                });
            }
        }

        /// <summary>Air state over a map cell: vapour (mm), cloud (mm), rain (mm/h), lift (m/s).</summary>
        public Vector4 At(int N, float cellX, float cellZ)
        {
            if (Data == null) return Vector4.zero;
            int x = Mathf.Clamp((int)(cellX / N * M), 0, M - 1), z = Mathf.Clamp((int)(cellZ / N * M), 0, M - 1);
            int c = (z * M + x) * 4;
            return new Vector4(Data[c], Data[c + 1], Data[c + 2], Data[c + 3]);
        }

        /// <summary>The air cell (in map cells) with the strongest convective rain, or false if none.</summary>
        public bool StormCell(int N, Rng rng, out Vector2 cell)
        {
            cell = default;
            if (Data == null) return false;
            float best = 0;
            for (int t = 0; t < 400; t++)
            {
                int c = Mathf.Min(M * M - 1, (int)(rng.Next() * M * M));
                float score = Data[c * 4 + 2] * Mathf.Max(0, Data[c * 4 + 3] - .8f);
                if (score > best) { best = score; cell = new Vector2((c % M + .5f) * N / M, (c / M + .5f) * N / M); }
            }
            return best > 4;
        }

        public void Dispose() { if (a) a.Release(); if (b) b.Release(); }
    }
}
