using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Terrarium
{
    /// <summary>
    /// Draws the simulated landscape. The map is split into square chunks; each chunk is drawn with a
    /// grid mesh whose vertex spacing follows how many cells fall on one screen pixel there, so a
    /// 2048 x 2048 world costs about the same to draw as the screen has pixels.
    /// Heights come straight from the simulation textures in the vertex shader.
    /// </summary>
    [RequireComponent(typeof(TerrariumSim))]
    [DefaultExecutionOrder(100)]   // after the camera has moved, so culling uses this frame's view
    public sealed class TerrariumView : MonoBehaviour
    {
        [Tooltip("Higher values use coarser meshes (faster). 1 = about one vertex per pixel.")]
        [Range(0.5f, 4f)] public float lodBias = 1.25f;
        [Range(1000, 30000)] public int rainStreaks = 14000;
        public bool drawTrees = true;
        public bool drawClouds = true;
        [Tooltip("Ray-march the clouds at half the screen resolution (they are soft, so it looks the same at a quarter of the cost).")]
        public bool halfResClouds = true;
        Material cloudComposite; RenderTexture cloudRT; CommandBuffer cloudCmd;
        [Range(16, 96)] public int cloudSteps = 56;
        [Range(0.005f, 0.2f)] public float cloudExtinction = 0.05f;   // lower = clouds more see-through
        public Camera viewCamera;

        TerrariumSim sim;
        Material terrainMat, waterMat, skirtEarth, skirtWater, rainMat, broadleafMat, coniferMat, boulderMat, cloudMat;
        Mesh broadleafMesh, coniferMesh, boulderMesh, cubeMesh, broadleafFarMesh, coniferFarMesh;
        MaterialPropertyBlock treePropsF, treePropsCF;
        [Tooltip("Trees shorter than this many pixels on screen are drawn with a simpler mesh.")]
        [Range(0, 40)] public float treeLodPx = 14;
        MaterialPropertyBlock treeProps, treePropsC, treePropsB;
        Texture3D cloudNoise;
        TreePlacer trees;
        public int TreeCount => trees != null ? trees.LastCount : 0;
        public int BoulderCount => trees != null ? trees.LastBoulders : 0;
        readonly Dictionary<int, Mesh> chunkMeshes = new Dictionary<int, Mesh>();
        Mesh skirtMesh, rainMesh;
        MaterialPropertyBlock mpb;
        int chunk, builtFor = -1;
        public int LastDrawCalls { get; private set; }
        public int LastStep { get; private set; }

        void OnEnable()
        {
            sim = GetComponent<TerrariumSim>();
            // the world floats in pale mist (TerrariumBackdrop); the clear colour matches its lower edge
            var bgCam = viewCamera ? viewCamera : Camera.main;
            if (bgCam) { bgCam.clearFlags = CameraClearFlags.SolidColor; bgCam.backgroundColor = new Color(.62f, .61f, .58f); }
            backdropMat = new Material(Resources.Load<Shader>("TerrariumBackdrop"));
            terrainMat = new Material(Resources.Load<Shader>("TerrariumTerrain"));
            waterMat = new Material(Resources.Load<Shader>("TerrariumWater"));
            skirtEarth = new Material(Resources.Load<Shader>("TerrariumSkirt"));
            skirtWater = new Material(skirtEarth); skirtWater.SetFloat("_Mode", 1); skirtWater.renderQueue = 3005;
            rainMat = new Material(Resources.Load<Shader>("TerrariumRain"));
            mpb = new MaterialPropertyBlock();
            rainMesh = BuildRain(rainStreaks);
            broadleafMat = new Material(Resources.Load<Shader>("TerrariumTree")); broadleafMat.SetFloat("_Kind", 0);
            coniferMat = new Material(broadleafMat); coniferMat.SetFloat("_Kind", 1);
            boulderMat = new Material(broadleafMat); boulderMat.SetFloat("_Kind", 2);
            broadleafMesh = TreeMeshes.Broadleaf(); coniferMesh = TreeMeshes.Conifer(); boulderMesh = TreeMeshes.Boulder();
            broadleafFarMesh = TreeMeshes.BroadleafFar(); coniferFarMesh = TreeMeshes.ConiferFar();
            treePropsF = new MaterialPropertyBlock(); treePropsCF = new MaterialPropertyBlock();
            treeProps = new MaterialPropertyBlock(); treePropsC = new MaterialPropertyBlock(); treePropsB = new MaterialPropertyBlock();
            cloudMat = new Material(Resources.Load<Shader>("TerrariumCloud"));
            cloudNoise = CloudNoise.Make(64, 7);
            cloudMat.SetTexture("_CloudNoise", cloudNoise);
            cloudComposite = new Material(Resources.Load<Shader>("TerrariumCloudComposite"));
            cloudComposite.SetFloat("_FlipY", 1);   // the half-size target comes back upside down in URP's frame
            cloudCmd = new CommandBuffer { name = "Terrarium clouds (half resolution)" };
            // nothing here samples the depth or colour copies, and nothing is lit by URP's lights, so
            // the full-screen copies URP would make at 4K every frame are pure cost
            if (GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp)
            { urp.supportsCameraDepthTexture = false; urp.supportsCameraOpaqueTexture = false; }
            cubeMesh = BuildCube();
        }

        void OnDisable()
        {
            foreach (var m in chunkMeshes.Values) Destroy(m);
            chunkMeshes.Clear();
            if (skirtMesh) Destroy(skirtMesh);
            if (rainMesh) Destroy(rainMesh);
            if (broadleafMesh) Destroy(broadleafMesh); if (coniferMesh) Destroy(coniferMesh); if (boulderMesh) Destroy(boulderMesh);
            if (broadleafFarMesh) Destroy(broadleafFarMesh); if (coniferFarMesh) Destroy(coniferFarMesh);
            if (cubeMesh) Destroy(cubeMesh); if (cloudNoise) Destroy(cloudNoise);
            if (cloudRT) { cloudRT.Release(); Destroy(cloudRT); } cloudCmd?.Release(); cloudCmd = null;
            trees?.Dispose(); trees = null;
            builtFor = -1;
        }

        void Rebuild()
        {
            foreach (var m in chunkMeshes.Values) Destroy(m);
            chunkMeshes.Clear();
            int N = sim.N;
            chunk = Mathf.Max(64, N / 16);
            if (skirtMesh) Destroy(skirtMesh);
            skirtMesh = BuildSkirt(N);
            trees?.Dispose();
            trees = new TreePlacer(sim, broadleafMesh, coniferMesh, boulderMesh, broadleafFarMesh, coniferFarMesh);
            builtFor = N;
        }

        Mesh ChunkMesh(int step)
        {
            if (chunkMeshes.TryGetValue(step, out var m)) return m;
            int n = chunk / step + 1;
            var v = new List<Vector3>(n * n + n * 4); var uv = new List<Vector2>(n * n + n * 4); var idx = new List<int>();
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { v.Add(new Vector3(i * step, 0, j * step)); uv.Add(Vector2.zero); }
            for (int j = 0; j < n - 1; j++)
                for (int i = 0; i < n - 1; i++)
                {
                    int a = j * n + i, b = a + 1, d = a + n, e = d + 1;
                    idx.Add(a); idx.Add(d); idx.Add(b); idx.Add(b); idx.Add(d); idx.Add(e);
                }
            // skirt ring around the chunk, double-sided, hides cracks where neighbours use another detail level
            void Edge(System.Func<int, int> at)
            {
                int start = v.Count;
                for (int t = 0; t < n; t++) { int k = at(t); v.Add(v[k]); uv.Add(new Vector2(1, 0)); }
                for (int t = 0; t < n - 1; t++)
                {
                    int a = at(t), b = at(t + 1), c = start + t, d = start + t + 1;
                    idx.AddRange(new[] { a, c, b, b, c, d, a, b, c, b, d, c });
                }
            }
            Edge(t => t); Edge(t => (n - 1) * n + t); Edge(t => t * n); Edge(t => t * n + n - 1);
            m = new Mesh { indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(idx, 0);
            m.bounds = new Bounds(new Vector3(chunk * .5f, 0, chunk * .5f), new Vector3(chunk, 2000, chunk));
            chunkMeshes[step] = m;
            return m;
        }

        /// <summary>The underside of the slab: deep enough that the cut faces read as a core of the earth.</summary>
        public static float SkirtBase(int N) => -N * .07f;

        static Mesh BuildSkirt(int N)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var nr = new List<Vector2>(); var idx = new List<int>();
            void Edge(System.Func<int, Vector2Int> at, Vector2 normal)
            {
                int start = v.Count;
                for (int t = 0; t < N; t++)
                {
                    var c = at(t);
                    v.Add(new Vector3(c.x, 0, c.y)); uv.Add(new Vector2(0, 0)); nr.Add(normal);
                    v.Add(new Vector3(c.x, 0, c.y)); uv.Add(new Vector2(1, 0)); nr.Add(normal);
                }
                for (int t = 0; t < N - 1; t++) { int a = start + t * 2; idx.AddRange(new[] { a, a + 1, a + 2, a + 2, a + 1, a + 3 }); }
            }
            Edge(t => new Vector2Int(t, 0), new Vector2(0, -1));
            Edge(t => new Vector2Int(t, N - 1), new Vector2(0, 1));
            Edge(t => new Vector2Int(0, t), new Vector2(-1, 0));
            Edge(t => new Vector2Int(N - 1, t), new Vector2(1, 0));
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetUVs(1, nr); m.SetTriangles(idx, 0);
            m.bounds = new Bounds(new Vector3(N * .5f, 0, N * .5f), new Vector3(N + 2, 4000, N + 2));
            return m;
        }

        // Broadleaf trees leaf out in spring, turn in autumn and stand bare through winter.
        void SetSeasonGlobals()
        {
            var cl = sim.Climate; float ph = cl.Phase;
            float leaf = Mathf.Clamp01(Mathf.InverseLerp(.03f, .17f, ph)) * (1 - Mathf.Clamp01(Mathf.InverseLerp(.66f, .79f, ph)));
            float autumn = Mathf.Clamp01(Mathf.InverseLerp(.50f, .65f, ph));
            var green = Color.Lerp(new Color(.46f, .63f, .24f), new Color(.24f, .42f, .16f), Mathf.Clamp01(Mathf.InverseLerp(.12f, .3f, ph)));
            Shader.SetGlobalVector("_TLeaf", new Vector4(green.r, green.g, green.b, leaf));
            Shader.SetGlobalFloat("_TAutumn", autumn);
        }

        static Mesh BuildCube()
        {
            var v = new Vector3[8];
            for (int i = 0; i < 8; i++) v[i] = new Vector3((i & 1) - .5f, ((i >> 1) & 1) - .5f, ((i >> 2) & 1) - .5f);
            int[] t = { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 };
            var m = new Mesh { vertices = v, triangles = t };
            m.bounds = new Bounds(Vector3.zero, Vector3.one);
            return m;
        }

        static Mesh BuildRain(int count)
        {
            var v = new Vector3[count * 4]; var uv = new Vector2[count * 4]; var rw = new Vector2[count * 4]; var idx = new int[count * 6];
            var r = new Rng(9137);
            for (int s = 0; s < count; s++)
            {
                var p = new Vector3(r.Next(), r.Next(), r.Next()); float w = r.Next();
                for (int c = 0; c < 4; c++)
                {
                    v[s * 4 + c] = p; rw[s * 4 + c] = new Vector2(w, 0);
                    uv[s * 4 + c] = new Vector2(c % 2 == 0 ? -1 : 1, c < 2 ? 0 : 1);
                }
                int b = s * 4;
                idx[s * 6] = b; idx[s * 6 + 1] = b + 2; idx[s * 6 + 2] = b + 1;
                idx[s * 6 + 3] = b + 1; idx[s * 6 + 4] = b + 2; idx[s * 6 + 5] = b + 3;
            }
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.uv = uv; m.uv2 = rw; m.triangles = idx;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 100000);
            return m;
        }

        float CellsPerPixel(Camera cam, Vector3 at)
        {
            float h = Mathf.Max(1, cam.pixelHeight);
            if (cam.orthographic) return 2 * cam.orthographicSize / h;
            float dist = Vector3.Distance(cam.transform.position, at);
            return dist * 2 * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) / h;
        }

        void LateUpdate()
        {
            if (sim == null || sim.N == 0) return;
            if (builtFor != sim.N) Rebuild();
            var cam = viewCamera ? viewCamera : Camera.main;
            if (!cam) return;
            int N = sim.N, nc = N / chunk;
            float half = N * .5f, VEX = TerrariumSim.VEX;
            Shader.SetGlobalVector("_TView", -cam.transform.forward);

            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            var rpT = new RenderParams(terrainMat) { matProps = mpb, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            var rpW = new RenderParams(waterMat) { matProps = mpb, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            SetSeasonGlobals();
            int calls = 0, minStep = 999;
            for (int cz = 0; cz < nc; cz++)
                for (int cx = 0; cx < nc; cx++)
                {
                    var center = new Vector3(cx * chunk + chunk * .5f - half, sim.seaLevel * VEX, cz * chunk + chunk * .5f - half);
                    var b = new Bounds(center + Vector3.up * (sim.Relief * .5f) * VEX, new Vector3(chunk, (sim.Relief + 80) * VEX, chunk));
                    if (!GeometryUtility.TestPlanesAABB(planes, b)) continue;
                    float cpp = CellsPerPixel(cam, b.ClosestPoint(cam.transform.position));
                    int step = Mathf.Clamp(Mathf.ClosestPowerOfTwo(Mathf.Max(1, Mathf.FloorToInt(cpp * lodBias))), 1, chunk / 8);
                    if (step > cpp * lodBias * 1.5f && step > 1) step /= 2;
                    minStep = Mathf.Min(minStep, step);
                    var mesh = ChunkMesh(step);
                    mpb.SetVector("_Chunk", new Vector4(cx * chunk, cz * chunk, step, 0));
                    rpT.worldBounds = b; rpW.worldBounds = b;
                    Graphics.RenderMesh(rpT, mesh, 0, Matrix4x4.identity);
                    Graphics.RenderMesh(rpW, mesh, 0, Matrix4x4.identity);
                    calls += 2;

                }
            // Trees: only once they would be more than a couple of pixels tall.
            bool treesOn = drawTrees && minStep <= 4 && trees != null;
            Shader.SetGlobalFloat("_TTrees", treesOn ? 1 : 0);
            if (treesOn)
            {
                trees.Update(Time.unscaledDeltaTime);
                bool rocks = minStep <= 2;
                trees.Cull(cam, treeLodPx, rocks);
                var wb = new Bounds(Vector3.up * (sim.Relief * .5f) * VEX, new Vector3(N + 20, (sim.Relief + 120) * VEX, N + 20));
                DrawTrees(broadleafMat, treeProps, trees.BroadleafNear, broadleafMesh, trees.BroadleafNearArgs, wb);
                DrawTrees(broadleafMat, treePropsF, trees.BroadleafFar, broadleafFarMesh, trees.BroadleafFarArgs, wb);
                DrawTrees(coniferMat, treePropsC, trees.ConiferNear, coniferMesh, trees.ConiferNearArgs, wb);
                DrawTrees(coniferMat, treePropsCF, trees.ConiferFar, coniferFarMesh, trees.ConiferFarArgs, wb);
                calls += 4;
                if (rocks)
                {
                    DrawTrees(boulderMat, treePropsB, trees.BouldersSeen, boulderMesh, trees.BouldersSeenArgs, wb);
                    calls++;
                }
            }
            LastDrawCalls = calls; LastStep = minStep == 999 ? 0 : minStep;

            float baseY = SkirtBase(N);
            skirtEarth.SetFloat("_SkirtBase", baseY);
            var sb = new Bounds(Vector3.up * ((sim.Relief * VEX + baseY) * .5f), new Vector3(N + 2, sim.Relief * VEX - baseY + 40, N + 2));
            Graphics.RenderMesh(new RenderParams(skirtEarth) { worldBounds = sb, shadowCastingMode = ShadowCastingMode.Off }, skirtMesh, 0, Matrix4x4.identity);
            Graphics.RenderMesh(new RenderParams(skirtWater) { worldBounds = sb, shadowCastingMode = ShadowCastingMode.Off }, skirtMesh, 0, Matrix4x4.identity);

            DrawRain(cam);
            if (drawClouds) DrawClouds(cam);
            DrawBackdrop();
        }

        // Pale gallery mist behind the world: warm at the bottom, cooler and lighter above, a soft pool of
        // light behind the middle. It dims a touch under heavy cloud and leans cool in winter, warm in summer.
        void DrawBackdrop()
        {
            if (!backdropMat) return;
            var cl = sim.Climate;
            float light = cl != null ? Mathf.Lerp(.9f, 1f, cl.light) : 1;
            float warm = cl != null ? Mathf.Clamp((cl.temp - 8f) / 20f, -1, 1) : 0;   // -1 deep winter, +1 high summer
            var top = new Color(.905f - .010f * warm, .912f - .004f * warm, .915f + .012f * -warm) * light;
            var bottom = new Color(.800f + .012f * warm, .786f + .004f * warm, .760f - .010f * warm) * light;
            var glow = new Color(.965f, .955f, .935f, .55f);
            backdropMat.SetColor("_BackTop", top); backdropMat.SetColor("_BackBottom", bottom);
            backdropMat.SetColor("_BackGlow", glow * new Color(light, light, light, 1));
            backdropMat.SetFloat("_BackTime", Time.unscaledTime);
            Graphics.RenderPrimitives(new RenderParams(backdropMat) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e6f), shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, MeshTopology.Triangles, 3);
        }
        Material backdropMat;

        static void DrawTrees(Material mat, MaterialPropertyBlock props, GraphicsBuffer list, Mesh mesh, GraphicsBuffer args, Bounds wb)
        {
            props.SetBuffer("_Trees", list);
            Graphics.RenderMeshIndirect(new RenderParams(mat) { matProps = props, worldBounds = wb, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, mesh, args);
        }

        // Clouds live in a box over the whole map, from just above the sea to the top of the tallest towers.
        void DrawClouds(Camera cam)
        {
            int N = sim.N; float VEX = TerrariumSim.VEX;
            float y0 = (sim.seaLevel + 250) * VEX, y1 = (sim.seaLevel + Mathf.Max(4200, sim.Relief + 3000)) * VEX;
            var min = new Vector3(-N * .5f, y0, -N * .5f); var max = new Vector3(N * .5f, y1, N * .5f);
            cloudMat.SetVector("_BoxMin", min); cloudMat.SetVector("_BoxMax", max);
            cloudMat.SetFloat("_Steps", cloudSteps); cloudMat.SetFloat("_Extinct", cloudExtinction);
            var mtx = Matrix4x4.TRS((min + max) * .5f, Quaternion.identity, max - min);
            if (!halfResClouds || cloudCmd == null)
            {
                Graphics.RenderMesh(new RenderParams(cloudMat) { worldBounds = new Bounds((min + max) * .5f, max - min), shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, cubeMesh, 0, mtx);
                return;
            }
            int w = Mathf.Max(1, cam.pixelWidth / 2), h = Mathf.Max(1, cam.pixelHeight / 2);
            if (cloudRT == null || cloudRT.width != w || cloudRT.height != h)
            {
                if (cloudRT) { cloudRT.Release(); Destroy(cloudRT); }
                cloudRT = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf) { name = "Terrarium clouds", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                cloudRT.Create();
                cloudComposite.SetTexture("_CloudRT", cloudRT);
            }
            // march the clouds into the small target with this frame's camera, then lay them over the frame
            cloudCmd.Clear();
            cloudCmd.SetRenderTarget(cloudRT);
            cloudCmd.ClearRenderTarget(false, true, Color.clear);
            cloudCmd.SetViewProjectionMatrices(cam.worldToCameraMatrix, GL.GetGPUProjectionMatrix(cam.projectionMatrix, true));
            cloudCmd.SetGlobalVector("_WorldSpaceCameraPos", cam.transform.position);
            cloudCmd.SetGlobalVector("unity_OrthoParams", new Vector4(cam.orthographicSize * cam.aspect, cam.orthographicSize, 0, cam.orthographic ? 1 : 0));
            cloudCmd.DrawMesh(cubeMesh, mtx, cloudMat, 0, 0);
            Graphics.ExecuteCommandBuffer(cloudCmd);
            Graphics.RenderPrimitives(new RenderParams(cloudComposite) { worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e6f), shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, MeshTopology.Triangles, 3);
        }

        void DrawRain(Camera cam)
        {
            var cl = sim.Climate;
            // rain falls only under raining clouds: the shader looks up the rain rate for every streak
            float amount = sim.Air.Data == null || sim.Air.RainCover > .0005f ? 1 : 0;
            if (amount < .01f) return;
            bool snow = cl.temp < -2;
            // put the volume where the camera looks, sized to what is on screen
            var orbit = cam.GetComponent<OrbitCamera>();
            Vector3 target = orbit ? orbit.target : cam.transform.position + cam.transform.forward * 200;
            float view = cam.orthographic ? cam.orthographicSize : Vector3.Distance(cam.transform.position, target) * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad);
            float size = view * 2.6f, height = Mathf.Max(30, view * 1.3f);
            rainMat.SetVector("_RainBox", new Vector4(target.x, target.y + height * .35f, target.z, size));
            rainMat.SetVector("_RainParam", new Vector4(amount, snow ? 1 : 0, Time.time, height));
            float wk = snow ? 1.5f + cl.windSpeed * .25f : .6f + cl.windSpeed * .2f;
            float windX = cl.windDir.x * wk, windZ = cl.windDir.y * wk;
            // sizes are in 1080p pixels, so drops look the same on a 4K screen
            float refH = Mathf.Min(Mathf.Max(1, cam.pixelHeight), 1080);
            float pxPersp = 2 * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) / refH;
            float pxOrtho = cam.orthographic ? 2 * cam.orthographicSize / refH : 0;
            rainMat.SetVector("_RainWind", new Vector4(windX, windZ, pxPersp, pxOrtho));
            Graphics.RenderMesh(new RenderParams(rainMat) { worldBounds = new Bounds(target, Vector3.one * size * 2), shadowCastingMode = ShadowCastingMode.Off }, rainMesh, 0, Matrix4x4.identity);
        }
    }
}
