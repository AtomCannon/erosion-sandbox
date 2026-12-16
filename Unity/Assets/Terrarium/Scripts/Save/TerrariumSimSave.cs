using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Terrarium
{
    /// <summary>
    /// Saving and restoring the engine's own state: every layer of ground, the water, sediment, plants,
    /// soils, fire, ice and groundwater, the structure map, and the clocks and settings. Version 2 stores the
    /// native bits and the last CPU samples separately. Regenerate only seed geology and derived maps.
    /// </summary>
    public sealed partial class TerrariumSim
    {
        const int GpuVersion = 2;
        internal bool ExactRestore { get; private set; }

        internal void FinishReadbacks()
        {
            if (ecoPending != 0 || planPending || Air.Pending)
                AsyncGPUReadback.WaitAllRequests();
            if (ecoPending != 0 || planPending || Air.Pending)
                throw new IOException("World samples are still pending.");
        }

        PingPong Saved(int i) => i switch { 0 => L1, 1 => L2, 2 => W, 3 => S, 4 => P, 5 => V, 6 => Q, 7 => O, 8 => X, _ => C };
        const int SavedCount = 10;

        static void SaveTexture(BinaryWriter w, RenderTexture rt)
        {
            var req = AsyncGPUReadback.Request(rt, 0);
            req.WaitForCompletion();
            if (req.hasError) throw new IOException("World layer readback failed.");
            var data = req.GetData<byte>().ToArray();
            w.Write(data.Length);
            w.Write(data);
        }

        // A sample can lag its source texture by several ticks.
        internal static void SaveSample(BinaryWriter w, float[] sample)
        {
            w.Write(sample != null);
            if (sample == null) return;
            var bytes = new byte[sample.Length * sizeof(float)];
            System.Buffer.BlockCopy(sample, 0, bytes, 0, bytes.Length);
            w.Write(bytes);
        }

        internal static float[] LoadSample(BinaryReader r, int size)
        {
            if (!r.ReadBoolean()) return null;
            var result = new float[size * size * 4];
            int length = result.Length * sizeof(float);
            var bytes = r.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            System.Buffer.BlockCopy(bytes, 0, result, 0, length);
            return result;
        }

        static void Restore(BinaryReader r, RenderTexture rt, bool legacyHalf = false)
        {
            var fmt = legacyHalf ? GraphicsFormat.R16G16B16A16_SFloat : rt.graphicsFormat;
            int length = rt.width * rt.height * (int)GraphicsFormatUtility.GetBlockSize(fmt);
            if (r.ReadInt32() != length) throw new InvalidDataException("Invalid world layer size.");
            var data = r.ReadBytes(length);
            if (data.Length != length) throw new EndOfStreamException();
            var t = new Texture2D(rt.width, rt.height, fmt, TextureCreationFlags.None);
            t.SetPixelData(data, 0); t.Apply(false, false);
            if (fmt == rt.graphicsFormat) Graphics.CopyTexture(t, rt);
            else Graphics.Blit(t, rt);
            Destroy(t);
        }

        public void SaveState(BinaryWriter w)
        {
            FinishReadbacks();
            w.Write(GpuVersion);
            w.Write(N); w.Write((int)scenario); w.Write(seed);
            w.Write(SimTime); w.Write(relief); w.Write(upTot); w.Write(slowAcc); w.Write(microTimer);
            w.Write(speed); w.Write(landscapeTime); w.Write(upliftMm); w.Write(erosion); w.Write(growth); w.Write(extraRain);
            w.Write(seaLevel); w.Write(tide); w.Write(wave);
            w.Write(World.springs.Count);
            foreach (var s in World.springs) { w.Write(s.x); w.Write(s.z); w.Write(s.radius); w.Write(s.rate); }
            for (int e = 0; e < 4; e++) w.Write((int)World.edges[e]);
            for (int i = 0; i < SavedCount; i++)
            {
                w.Write(true);
                SaveTexture(w, Saved(i).Cur);
            }
            SaveTexture(w, St);
            SaveTexture(w, F);
            SaveTexture(w, Tm);
            SaveTexture(w, Air.Cur);
            Air.Save(w);
            w.Write(physicalTime); w.Write(strikeTimer); w.Write(iceSeenAt);
            w.Write(ignite.x); w.Write(ignite.y); w.Write(ignite.z); w.Write(ignite.w);
            w.Write(snowGain); w.Write(gwGain);
            w.Write(ecoTimer); w.Write(ecoInterval); w.Write(EcoVersion);
            SaveSample(w, Eco); SaveSample(w, Eco2); SaveSample(w, Eco3);
            SaveSample(w, Eco4); SaveSample(w, Eco5);
        }

        public static (int n, Scenario sc, int seed, int version) PeekState(BinaryReader r)
        {
            int version = r.ReadInt32(), n = r.ReadInt32();
            if (version < 1 || version > GpuVersion || n < 256 || n > 4096 || !Mathf.IsPowerOfTwo(n))
                throw new InvalidDataException("Unsupported world version or size.");
            return (n, (Scenario)r.ReadInt32(), r.ReadInt32(), version);
        }

        /// <summary>Rebuild the world from a save (after PeekState on the same reader). Raises Generated when done,
        /// so views and trees rebuild; the people are restored by their own component right after.</summary>
        public void LoadState(BinaryReader r, int n, Scenario sc, int sd, int version)
        {
            size = n; scenario = sc; seed = sd;
            World = WorldGen.Generate(scenario, size, seed);   // for the bedrock geology
            float simTime = r.ReadSingle(); relief = r.ReadSingle(); upTot = r.ReadSingle(); slowAcc = r.ReadSingle(); microTimer = r.ReadSingle();
            speed = r.ReadSingle(); landscapeTime = r.ReadSingle(); upliftMm = r.ReadSingle(); erosion = r.ReadSingle(); growth = r.ReadSingle(); extraRain = r.ReadSingle();
            seaLevel = r.ReadSingle(); tide = r.ReadSingle(); wave = r.ReadSingle();
            World.springs.Clear();
            int ns = r.ReadInt32();
            for (int i = 0; i < ns; i++) World.springs.Add(new Spring { x = r.ReadSingle(), z = r.ReadSingle(), radius = r.ReadSingle(), rate = r.ReadSingle() });
            for (int e = 0; e < 4; e++) World.edges[e] = (EdgeMode)r.ReadInt32();
            Allocate();
            for (int i = 0; i < SavedCount; i++)
            {
                bool full = r.ReadBoolean();
                if (!full && version >= 2) throw new InvalidDataException("Lossy world layer.");
                Restore(r, Saved(i).Cur, !full);
            }
            Restore(r, St);
            SimTime = simTime;
            ResetPacing();
            Climate.weather ??= new Rng(seed * 47 + 23);
            ecoPending = 0;
            Air.Reset(Climate.rh, Climate.temp);
            ExactRestore = version >= 2;
            if (ExactRestore)
            {
                Restore(r, F);
                Restore(r, Tm);
                Restore(r, Air.Cur);
                Air.Load(r);
                physicalTime = r.ReadDouble(); strikeTimer = r.ReadSingle(); iceSeenAt = r.ReadSingle();
                ignite = new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                snowGain = r.ReadSingle(); gwGain = r.ReadSingle();
                ecoTimer = r.ReadSingle(); ecoInterval = r.ReadSingle(); EcoVersion = r.ReadInt32();
                Eco = LoadSample(r, EcoSize); Eco2 = LoadSample(r, EcoSize); Eco3 = LoadSample(r, EcoSize);
                Eco4 = LoadSample(r, EcoSize); Eco5 = LoadSample(r, EcoSize);
            }
            else
            {
                Clear(F); Clear(Tm);
                Eco = Eco2 = Eco3 = Eco4 = Eco5 = null;
                EcoVersion = 0; ecoTimer = 0; ignite = Vector4.zero;
            }
            SetUniforms(DT);
            Derive();
            if (!ExactRestore) { Micro(); RequestEco(); }
            PublishGlobals();
            Generated?.Invoke();
        }
    }
}
