using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// Keeps GPU lists of every tree on the map, rebuilt from the plant-cover texture a few times a
    /// second by TerrariumTrees.compute, plus the indirect draw arguments that say how many there are.
    /// </summary>
    public sealed class TreePlacer : System.IDisposable
    {
        const int Spacing = 2;              // cells between candidate tree spots (12 m)
        const float Interval = 0.25f;       // seconds between rebuilds

        readonly TerrariumSim sim;
        readonly ComputeShader cs;
        readonly int kPlace, perRow;
        readonly uint broadIdx, conIdx;
        float timer = 999;
        GraphicsBuffer countReadback;

        public GraphicsBuffer Broadleaf { get; }
        public GraphicsBuffer Conifer { get; }
        public GraphicsBuffer BroadleafArgs { get; }
        public GraphicsBuffer ConiferArgs { get; }
        public int LastCount { get; private set; }

        public TreePlacer(TerrariumSim sim, Mesh broadleaf, Mesh conifer)
        {
            this.sim = sim;
            cs = Resources.Load<ComputeShader>("TerrariumTrees");
            kPlace = cs.FindKernel("Place");
            perRow = sim.N / Spacing;
            int cap = perRow * perRow;
            Broadleaf = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap, 32);
            Conifer = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap, 32);
            BroadleafArgs = Args(broadleaf);
            ConiferArgs = Args(conifer);
            countReadback = new GraphicsBuffer(GraphicsBuffer.Target.Raw, 2, 4);
        }

        static GraphicsBuffer Args(Mesh m)
        {
            var b = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            b.SetData(new[] { new GraphicsBuffer.IndirectDrawIndexedArgs { indexCountPerInstance = m.GetIndexCount(0), instanceCount = 0, startIndex = m.GetIndexStart(0), baseVertexIndex = m.GetBaseVertex(0), startInstance = 0 } });
            return b;
        }

        public void Update(float dt)
        {
            timer += dt;
            if (timer < Interval || sim.PlantTex == null) return;
            timer = 0;
            Broadleaf.SetCounterValue(0); Conifer.SetCounterValue(0);
            cs.SetBuffer(kPlace, "Broadleaf", Broadleaf);
            cs.SetBuffer(kPlace, "Conifer", Conifer);
            cs.SetTexture(kPlace, "V", sim.PlantTex);
            cs.SetTexture(kPlace, "D", sim.DerivedTex);
            cs.SetTexture(kPlace, "L2", sim.Layer2Tex);
            cs.SetInt("N", sim.N); cs.SetInt("Spacing", Spacing); cs.SetInt("PerRow", perRow);
            cs.SetFloat("VEX", TerrariumSim.VEX);
            cs.SetVector("Sun", Shader.GetGlobalVector("_TSun"));
            int g = (perRow + 7) / 8;
            cs.Dispatch(kPlace, g, g, 1);
            GraphicsBuffer.CopyCount(Broadleaf, BroadleafArgs, 4);
            GraphicsBuffer.CopyCount(Conifer, ConiferArgs, 4);
            GraphicsBuffer.CopyCount(Broadleaf, countReadback, 0);
            GraphicsBuffer.CopyCount(Conifer, countReadback, 4);
            UnityEngine.Rendering.AsyncGPUReadback.Request(countReadback, r =>
            {
                if (r.hasError) return;
                var d = r.GetData<int>(); LastCount = d[0] + d[1];
            });
        }

        public void Dispose()
        {
            Broadleaf?.Release(); Conifer?.Release(); BroadleafArgs?.Release(); ConiferArgs?.Release(); countReadback?.Release();
        }
    }
}
