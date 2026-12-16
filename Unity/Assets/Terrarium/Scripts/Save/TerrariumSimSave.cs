using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Terrarium
{
    /// <summary>
    /// Saving and restoring the engine's own state: every layer of ground, the water, sediment, plants,
    /// soils, fire, ice and groundwater, the structure map, and the clocks and settings. Ground layers are
    /// kept at full precision (half floats would terrace the hills); the rest at half precision. The
    /// bedrock geology is not stored: it is made again from the seed.
    /// </summary>
    public sealed partial class TerrariumSim
    {
        const int GpuVersion = 1;
        PingPong Saved(int i) => i switch { 0 => L1, 1 => L2, 2 => W, 3 => S, 4 => P, 5 => V, 6 => Q, 7 => O, 8 => X, _ => C };
        const int SavedCount = 10;

        static byte[] ReadBack(RenderTexture rt)
        {
            var req = AsyncGPUReadback.Request(rt, 0);
            req.WaitForCompletion();
            return req.GetData<byte>().ToArray();
        }

        static byte[] ReadBackHalf(RenderTexture rt)
        {
            var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, GraphicsFormat.R16G16B16A16_SFloat);
            Graphics.Blit(rt, tmp);
            var data = ReadBack(tmp);
            RenderTexture.ReleaseTemporary(tmp);
            return data;
        }

        static void Restore(RenderTexture rt, byte[] data, GraphicsFormat fmt)
        {
            var t = new Texture2D(rt.width, rt.height, fmt, TextureCreationFlags.None);
            t.SetPixelData(data, 0); t.Apply(false, false);
            if (fmt == rt.graphicsFormat) Graphics.CopyTexture(t, rt);
            else Graphics.Blit(t, rt);
            Destroy(t);
        }

        public void SaveState(BinaryWriter w)
        {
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
                bool full = i < 2;   // the ground layers
                var data = full ? ReadBack(Saved(i).Cur) : ReadBackHalf(Saved(i).Cur);
                w.Write(full); w.Write(data.Length); w.Write(data);
            }
            var st = ReadBack(St);
            w.Write(st.Length); w.Write(st);
        }

        /// <summary>Peek at a save's world size, scenario and seed.</summary>
        public static (int n, Scenario sc, int seed) PeekState(BinaryReader r)
        {
            r.ReadInt32();
            return (r.ReadInt32(), (Scenario)r.ReadInt32(), r.ReadInt32());
        }

        /// <summary>Rebuild the world from a save (after PeekState on the same reader). Raises Generated when done,
        /// so views and trees rebuild; the people are restored by their own component right after.</summary>
        public void LoadState(BinaryReader r, int n, Scenario sc, int sd)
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
                bool full = r.ReadBoolean(); int len = r.ReadInt32(); var data = r.ReadBytes(len);
                Restore(Saved(i).Cur, data, full ? GraphicsFormat.R32G32B32A32_SFloat : GraphicsFormat.R16G16B16A16_SFloat);
            }
            int sl = r.ReadInt32(); Restore(St, r.ReadBytes(sl), GraphicsFormat.R8G8B8A8_UNorm);
            Clear(F); Clear(Tm);
            SimTime = simTime;
            ResetPacing();
            Climate.weather ??= new Rng(seed * 47 + 23);
            Eco = null; Eco2 = null; Eco3 = null; Eco4 = null; Eco5 = null; EcoVersion = 0; ecoPending = 0; ecoTimer = 0; ignite = Vector4.zero;
            Air.Reset(Climate.rh, Climate.temp);
            SetUniforms(DT);
            Heights();
            Derive();
            Micro();
            RequestEco();
            PublishGlobals();
            Generated?.Invoke();
        }
    }
}
