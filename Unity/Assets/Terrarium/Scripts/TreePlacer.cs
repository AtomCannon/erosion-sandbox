using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// Keeps GPU lists of every tree, snag and boulder on the map, rebuilt from the simulation
    /// textures a few times a second by TerrariumTrees.compute, plus the indirect draw arguments
    /// that say how many there are.
    /// </summary>
    public sealed class TreePlacer : System.IDisposable
    {
        const int Spacing = 2;              // cells between candidate spots (12 m)
        const float Interval = 0.25f;       // seconds between rebuilds

        readonly TerrariumSim sim;
        readonly ComputeShader cs;
        readonly int kPlace, perRow;
        float timer = 999;
        GraphicsBuffer countReadback;

        public GraphicsBuffer Broadleaf { get; }
        public GraphicsBuffer Conifer { get; }
        public GraphicsBuffer Boulders { get; }
        public GraphicsBuffer BroadleafArgs { get; }
        public GraphicsBuffer ConiferArgs { get; }
        public GraphicsBuffer BoulderArgs { get; }
        // what is drawn this frame: trees in view, split into full and simple meshes by their size on screen
        public GraphicsBuffer BroadleafNear { get; }
        public GraphicsBuffer BroadleafFar { get; }
        public GraphicsBuffer ConiferNear { get; }
        public GraphicsBuffer ConiferFar { get; }
        public GraphicsBuffer BouldersSeen { get; }
        public GraphicsBuffer BroadleafNearArgs { get; }
        public GraphicsBuffer BroadleafFarArgs { get; }
        public GraphicsBuffer ConiferNearArgs { get; }
        public GraphicsBuffer ConiferFarArgs { get; }
        public GraphicsBuffer BouldersSeenArgs { get; }
        GraphicsBuffer dummy;
        readonly int kCull; float lod;
        readonly Vector4[] planeVecs = new Vector4[6];
        readonly Plane[] planes = new Plane[6];
        public int LastCount { get; private set; }
        public int LastBoulders { get; private set; }

        public TreePlacer(TerrariumSim sim, Mesh broadleaf, Mesh conifer, Mesh boulder, Mesh broadleafFar, Mesh coniferFar)
        {
            this.sim = sim;
            cs = Resources.Load<ComputeShader>("TerrariumTrees");
            kPlace = cs.FindKernel("Place");
            perRow = sim.N / Spacing;
            int cap = perRow * perRow;
            Broadleaf = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap, 32);
            Conifer = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap, 32);
            Boulders = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap * 3, 32);
            BroadleafArgs = Args(broadleaf);
            ConiferArgs = Args(conifer);
            BoulderArgs = Args(boulder);
            countReadback = new GraphicsBuffer(GraphicsBuffer.Target.Raw, 3, 4);
            kCull = cs.FindKernel("Cull");
            BroadleafNear = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap, 32);
            BroadleafFar = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap, 32);
            ConiferNear = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap, 32);
            ConiferFar = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap, 32);
            BouldersSeen = new GraphicsBuffer(GraphicsBuffer.Target.Append, cap * 3, 32);
            dummy = new GraphicsBuffer(GraphicsBuffer.Target.Append, 1, 32);
            BroadleafNearArgs = Args(broadleaf); BroadleafFarArgs = Args(broadleafFar);
            ConiferNearArgs = Args(conifer); ConiferFarArgs = Args(coniferFar);
            BouldersSeenArgs = Args(boulder);
        }

        /// <summary>Every frame: keep what the camera sees, and send small trees to the simple meshes.</summary>
        public void Cull(Camera cam, float lodPx, bool boulders)
        {
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            for (int i = 0; i < 6; i++) planeVecs[i] = new Vector4(planes[i].normal.x, planes[i].normal.y, planes[i].normal.z, planes[i].distance);
            cs.SetVectorArray("Planes", planeVecs);
            cs.SetVector("CamPos", cam.transform.position);
            float h = Mathf.Max(1, cam.pixelHeight);
            cs.SetInt("Ortho", cam.orthographic ? 1 : 0);
            cs.SetFloat("PxPerUnit", cam.orthographic ? h / (2 * cam.orthographicSize) : h / (2 * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad)));
            lod = lodPx;
            float vex = TerrariumSim.VEX;
            Sift(Broadleaf, BroadleafArgs, BroadleafNear, BroadleafFar, BroadleafNearArgs, BroadleafFarArgs, 20f * vex, perRow * perRow);
            Sift(Conifer, ConiferArgs, ConiferNear, ConiferFar, ConiferNearArgs, ConiferFarArgs, 26f * vex, perRow * perRow);
            if (boulders) Sift(Boulders, BoulderArgs, BouldersSeen, null, BouldersSeenArgs, null, 3f * vex, perRow * perRow * 3);
        }

        void Sift(GraphicsBuffer src, GraphicsBuffer srcArgs, GraphicsBuffer near, GraphicsBuffer far, GraphicsBuffer nearArgs, GraphicsBuffer farArgs, float hPerSize, int cap)
        {
            near.SetCounterValue(0);
            if (far != null) far.SetCounterValue(0);
            cs.SetFloat("HPerSize", hPerSize);
            cs.SetFloat("LodPx", far != null ? lod : 0);
            cs.SetBuffer(kCull, "Src", src);
            cs.SetBuffer(kCull, "SrcArgs", srcArgs);
            cs.SetBuffer(kCull, "Near", near);
            cs.SetBuffer(kCull, "Far", far ?? dummy);
            cs.Dispatch(kCull, (cap + 63) / 64, 1, 1);
            GraphicsBuffer.CopyCount(near, nearArgs, 4);
            if (far != null) GraphicsBuffer.CopyCount(far, farArgs, 4);
        }

        static GraphicsBuffer Args(Mesh m)
        {
            var b = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Raw, 1, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            b.SetData(new[] { new GraphicsBuffer.IndirectDrawIndexedArgs { indexCountPerInstance = m.GetIndexCount(0), instanceCount = 0, startIndex = m.GetIndexStart(0), baseVertexIndex = m.GetBaseVertex(0), startInstance = 0 } });
            return b;
        }

        public void Update(float dt)
        {
            timer += dt;
            if (timer < Interval || sim.PlantTex == null) return;
            timer = 0;
            Broadleaf.SetCounterValue(0); Conifer.SetCounterValue(0); Boulders.SetCounterValue(0);
            cs.SetBuffer(kPlace, "Broadleaf", Broadleaf);
            cs.SetBuffer(kPlace, "Conifer", Conifer);
            cs.SetBuffer(kPlace, "Boulders", Boulders);
            cs.SetTexture(kPlace, "V", sim.PlantTex);
            cs.SetTexture(kPlace, "D", sim.DerivedTex);
            cs.SetTexture(kPlace, "L2", sim.Layer2Tex);
            cs.SetTexture(kPlace, "O", sim.SoilTex);
            cs.SetTexture(kPlace, "X", sim.FireTex);
            cs.SetTexture(kPlace, "C", sim.IceTex);
            cs.SetTexture(kPlace, "Tm", sim.MicroTex);
            cs.SetInt("N", sim.N); cs.SetInt("Spacing", Spacing); cs.SetInt("PerRow", perRow);
            cs.SetFloat("VEX", TerrariumSim.VEX);
            cs.SetFloat("TMean", sim.Climate.meanTemp); cs.SetFloat("Sea", sim.seaLevel); cs.SetFloat("Lapse", .0065f);
            cs.SetVector("Sun", Shader.GetGlobalVector("_TSun"));
            int g = (perRow + 7) / 8;
            cs.Dispatch(kPlace, g, g, 1);
            GraphicsBuffer.CopyCount(Broadleaf, BroadleafArgs, 4);
            GraphicsBuffer.CopyCount(Conifer, ConiferArgs, 4);
            GraphicsBuffer.CopyCount(Boulders, BoulderArgs, 4);
            GraphicsBuffer.CopyCount(Broadleaf, countReadback, 0);
            GraphicsBuffer.CopyCount(Conifer, countReadback, 4);
            GraphicsBuffer.CopyCount(Boulders, countReadback, 8);
            UnityEngine.Rendering.AsyncGPUReadback.Request(countReadback, r =>
            {
                if (r.hasError) return;
                var d = r.GetData<int>(); LastCount = d[0] + d[1]; LastBoulders = d[2];
            });
        }

        public void Dispose()
        {
            Broadleaf?.Release(); Conifer?.Release(); Boulders?.Release();
            BroadleafArgs?.Release(); ConiferArgs?.Release(); BoulderArgs?.Release(); countReadback?.Release();
            BroadleafNear?.Release(); BroadleafFar?.Release(); ConiferNear?.Release(); ConiferFar?.Release(); BouldersSeen?.Release(); dummy?.Release();
            BroadleafNearArgs?.Release(); BroadleafFarArgs?.Release(); ConiferNearArgs?.Release(); ConiferFarArgs?.Release(); BouldersSeenArgs?.Release();
        }
    }
}
