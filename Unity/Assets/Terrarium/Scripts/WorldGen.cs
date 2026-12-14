using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Terrarium
{
    public enum EdgeMode { Wall = 0, Open = 1, Sea = 2 }

    public struct Spring { public float x, z, radius, rate; }

    /// <summary>The starting state of a world: stacked layers, water and springs.</summary>
    public sealed class WorldState
    {
        public int N;
        public float[] L1, L2, W;          // RGBA per cell
        public float[] G1, G2, G3;         // bedrock geology and ore bodies (see TerrariumGeo.hlsl)
        public float[] Q;                  // groundwater: stored, capacity, 0, 0
        public int goldCells, copperCells, tinCells;
        public List<Spring> springs = new List<Spring>();
        public EdgeMode[] edges = new EdgeMode[4]; // north, east, south, west
        public float tide, wave;
    }

    public enum Scenario { RiverDelta, MountainRiver, BarrierLagoon, SandFlats }

    /// <summary>
    /// Generates the starting landscape. The shapes follow the browser version, scaled so that
    /// bigger maps get proportionally taller relief and stronger rivers.
    /// </summary>
    public static class WorldGen
    {
        public const float Sea = 10f;
        /// <summary>Metres per grid cell. A 2048 map is about 12 km across.</summary>
        public const float CellSize = 6f;
        /// <summary>Land shapes are drawn at browser-version scale, then stretched to real mountain heights.</summary>
        public const float VScale = 12f, VScaleBelow = 3f;
        static float Real(float h) => h > Sea ? Sea + (h - Sea) * VScale : Sea - (Sea - h) * VScaleBelow;
        static float Sm(float a, float b, float x) => Noise.Sm(a, b, x);

        public static string Name(Scenario s) => s switch
        {
            Scenario.RiverDelta => "River delta coast",
            Scenario.MountainRiver => "Mountain river",
            Scenario.BarrierLagoon => "Barrier island lagoon",
            _ => "Open sand flats",
        };

        public static WorldState Generate(Scenario sc, int N, int seed)
        {
            var nz = new Noise(seed); var nc = new Noise(seed + 101); var ng = new Noise(seed + 202);
            var ns = new Noise(seed + 303); var nr = new Noise(seed + 404); var nv = new Noise(seed + 505); var nd = new Noise(seed + 606);
            float ph = (seed % 1000) / 1000f * 6.28f;
            float k = Mathf.Pow(N / 384f, .7f);  // relief scale for larger maps
            var st = new WorldState { N = N, L1 = new float[N * N * 4], L2 = new float[N * N * 4], W = new float[N * N * 4], Q = new float[N * N * 4] };
            var H0 = new float[N * N];         // unscaled shape height
            var H = new float[N * N];          // final height

            Parallel.For(0, N, j =>
            {
                for (int i = 0; i < N; i++)
                {
                    float h = Math.Max(.5f, Height(sc, (float)i / N, (float)j / N, nz, ph, N));
                    H0[j * N + i] = h;
                    float hs = h > Sea ? Sea + (h - Sea) * k : h;
                    // finer relief that only bigger maps have room for: hummocks, gullies, old dunes
                    float u = (float)i / N, v = (float)j / N, f = N / 96f;
                    hs += (k - 1) * .9f * nd.Fbm(u * f, v * f, 4) * Sm(Sea + .3f, Sea + 3, hs);
                    H[j * N + i] = Real(Math.Max(.5f, hs));
                }
            });

            // Pre-simulation: let rivers cut their valleys into the land before anything else is laid down.
            // The map is a window onto a larger landscape: water can leave over any land edge.
            var edges0 = sc == Scenario.MountainRiver
                ? new[] { EdgeMode.Open, EdgeMode.Open, EdgeMode.Open, EdgeMode.Open }
                : new[] { EdgeMode.Open, EdgeMode.Open, EdgeMode.Sea, EdgeMode.Open };
            bool OpenEdge(int i, int j) => (edges0[0] != EdgeMode.Wall && j == 0) || (edges0[2] != EdgeMode.Wall && j >= N - 1 - Math.Max(1, N / 1024))
                                           || (edges0[3] != EdgeMode.Wall && i == 0) || (edges0[1] != EdgeMode.Wall && i >= N - 1 - Math.Max(1, N / 1024));
            Hydrology.Carve(H, N, CellSize, Sea, OpenEdge, 6, .008f);
            // Final drainage at full resolution: where rivers run, which basins hold lakes.
            var filled = new float[N * N]; var recv = new int[N * N]; var order = new int[N * N]; var area = new float[N * N];
            Hydrology.Flood(H, N, c => H[c] <= Sea || OpenEdge(c % N, c / N), filled, recv, order, 7);
            Hydrology.Accumulate(N, recv, order, area);

            Parallel.For(0, N, j =>
            {
                for (int i = 0; i < N; i++)
                {
                    int c = j * N + i; float u = (float)i / N, v = (float)j / N, h = H[c] <= Sea ? H[c] : Sea + (H[c] - Sea) / VScale, h0 = H0[c];
                    float hr = H[c];   // real height
                    float cover = Cover(sc, u, v, h0, nz);
                    float sl = (i > 0 && j > 0 && i < N - 1 && j < N - 1) ? Mathf.Sqrt(Sq(H[c + 1] - H[c - 1]) + Sq(H[c + N] - H[c - N])) * .5f / VScale : 0;
                    float slReal = sl * VScale / CellSize;   // true gradient, m per m
                    cover *= 1 - .92f * Sm(.16f, .45f, sl + .12f * nr.N(u * 9, v * 9));
                    cover *= 1 - .8f * Sm(19, 27, h0);
                    if (nr.Fbm(u * 4, v * 4, 4) > .32f) cover *= .15f;
                    cover = Math.Max(.05f, Math.Min(cover, h - .3f));
                    // rivers leave gravel and sand along their beds, and silt on the flats beside big ones
                    float A = area[c], alluv = 0;
                    if (hr > Sea && A > 150) alluv = Math.Min(4f, .6f * Mathf.Log(A / 150f)) * Sm(.25f, .05f, slReal);
                    cover += alluv;
                    float rem = cover, rock = hr - rem;
                    float fc = .45f * Sm(.15f, .45f, nc.Fbm(u * 3.5f, v * 3.5f, 4));
                    float fg = .08f + .35f * Sm(.05f, .45f, ng.Fbm(u * 4, v * 4, 4)) + .45f * Sm(15, 21, h0);
                    float fs = .45f * Sm(0, .35f, ns.Fbm(u * 5, v * 5, 3)) * Sm(10.8f, 9, h0);
                    float t = fc + fg + fs; if (t > .9f) { fc *= .9f / t; fg *= .9f / t; fs *= .9f / t; }
                    if (alluv > 0) { float af = alluv / rem; fg = Mathf.Lerp(fg, .45f, af); fs = Mathf.Lerp(fs, .2f, af); fc *= 1 - af; }
                    st.L1[c * 4] = rock; st.L1[c * 4 + 1] = rem * fc; st.L1[c * 4 + 2] = rem * fg; st.L1[c * 4 + 3] = rem * (1 - fc - fg - fs);
                    st.L2[c * 4] = rem * fs;
                    // standing water: lakes fill their basins to the spill point, rivers run where the drainage gathers
                    if (hr > Sea)
                    {
                        float lake = filled[c] - hr;
                        float river = A > 400 ? Mathf.Min(2.5f, .35f * Mathf.Log(A / 400f) + .05f) : 0;
                        st.W[c * 4] = lake > .3f ? lake : river;
                    }
                    // groundwater: full in valley bottoms, partly drained on ridges (topographic wetness)
                    float capG = (Math.Min(rem, 8) + 3) * .3f;
                    float twi = Mathf.Log(A * CellSize / Math.Max(slReal, .005f));
                    st.Q[c * 4] = capG * Mathf.Clamp01(.15f + .085f * (twi - 4)); st.Q[c * 4 + 1] = capG;
                    if (sc != Scenario.SandFlats && i > 0 && j > 0 && i < N - 1 && j < N - 1)
                    {
                        float n = nv.Fbm(u * 5, v * 5, 4);
                        st.L2[c * 4 + 1] = Sm(Sea + .8f, Sea + 2.5f, h) * Sm(.9f, .4f, sl) * Sm(.02f, .35f, n);
                        if (st.W[c * 4] > .3f) st.L2[c * 4 + 1] = 0;
                    }
                }
            });

            st.edges = edges0;
            (st.tide, st.wave) = sc switch
            {
                Scenario.RiverDelta => (.4f, .25f),
                Scenario.MountainRiver => (0f, 0f),
                Scenario.BarrierLagoon => (1f, .3f),
                _ => (.5f, .3f),
            };

            FloodOcean(st, H);
            Geology(st, H, seed);

            float rs = N / 384f, rr = Mathf.Sqrt(rs);
            switch (sc)
            {
                case Scenario.RiverDelta:
                    st.springs.Add(new Spring { x = (.42f + .1f * Mathf.Sin(ph) + .05f * nz.N(0, 7.7f)) * N, z = 3 * rr, radius = 5 * rr, rate = 34 * rs }); break;
                case Scenario.MountainRiver:
                    st.springs.Add(new Spring { x = 3 * rr, z = (.5f + .16f * Mathf.Sin(ph) + .05f * nz.N(0, 2.2f)) * N, radius = 5 * rr, rate = 30 * rs }); break;
                case Scenario.BarrierLagoon:
                    st.springs.Add(new Spring { x = .22f * N, z = 3 * rr, radius = 4 * rr, rate = 12 * rs }); break;
            }
            return st;
        }

        static float Sq(float x) => x * x;

        /// <summary>
        /// Lays out the bedrock: tilted and folded sedimentary bands, granite intrusions under the
        /// high ground, and ore bodies where they form in reality. Nothing here is visible until
        /// erosion strips the loose cover off the rock.
        /// </summary>
        static void Geology(WorldState st, float[] H, int seed)
        {
            int N = st.N;
            st.G1 = new float[N * N * 4]; st.G2 = new float[N * N * 4]; st.G3 = new float[N * N * 4];
            var r = new Rng(seed * 31 + 7);
            var nf = new Noise(seed + 701); var nb = new Noise(seed + 702); var ni = new Noise(seed + 703);
            var nCu = new Noise(seed + 704); var nSn = new Noise(seed + 705); var nAu = new Noise(seed + 706);
            var nAuP = new Noise(seed + 707); var nFl = new Noise(seed + 708); var nw = new Noise(seed + 709);
            var nFac = new Noise(seed + 710); var nTh = new Noise(seed + 711);
            float facAng = r.Next() * 6.283f;   // direction of the old shoreline: sea-laid rock on one side, river-laid on the other
            // One fault crosses the region: the rock along it is shattered (a damage zone that weathers
            // and erodes fast and lets water in), and the block on one side rises in earthquakes.
            // Joints (fractures) are denser in brittle rock near granite and vary regionally.
            var nJ = new Noise(seed + 712); var nFw = new Noise(seed + 713);
            float fAng = r.Next() * 3.1416f, fx = .3f + .4f * r.Next(), fz = .3f + .4f * r.Next();
            float fSin = Mathf.Sin(fAng), fCos = Mathf.Cos(fAng);
            float domeX = .3f + .4f * r.Next(), domeZ = .3f + .4f * r.Next();

            // Granite plutons: 2-3 bodies, centred on high ground (hard granite is why it stands high).
            int plutons = 2 + (r.Next() > .5f ? 1 : 0);
            var pc = new Vector3[plutons];
            for (int k = 0; k < plutons; k++)
            {
                Vector2 best = default; float bestH = -1;
                for (int t = 0; t < 24; t++)
                {
                    var c = new Vector2(.12f + .76f * r.Next(), .12f + .76f * r.Next());
                    float h = H[(int)(c.y * (N - 1)) * N + (int)(c.x * (N - 1))] + r.Next() * 4 * VScale;
                    if (h > bestH) { bestH = h; best = c; }
                }
                pc[k] = new Vector3(best.x, best.y, .07f + .07f * r.Next());
            }
            float dipX = (r.Next() - .5f) * .6f, dipZ = (r.Next() - .5f) * .6f;   // metres of tilt per cell (a few degrees)
            float veinF = N / 90f;   // about one vein every 90 cells
            int au = 0, cu = 0, sn = 0; float auLo = .21f;
            // gold is rare but every world has some: loosen the gold mask until there is a little
            for (int pass = 0; pass < 6; pass++, auLo -= .08f)
            {
            au = cu = sn = 0;
            object lk = new object();

            Parallel.For(0, N, j =>
            {
                int lau = 0, lcu = 0, lsn = 0;
                for (int i = 0; i < N; i++)
                {
                    int c = (j * N + i) * 4; float u = (float)i / N, v = (float)j / N;
                    // granite: 1 inside a pluton, falling to 0 across a ragged margin
                    float gran = 0;
                    for (int k = 0; k < plutons; k++)
                    {
                        float dd = Mathf.Sqrt(Sq(u - pc[k].x) + Sq(v - pc[k].y)) / (pc[k].z * (1 + .3f * ni.Fbm(u * 4 + k * 7, v * 4, 4)));
                        gran = Math.Max(gran, Sm(1.15f, .85f, dd));
                    }
                    float off = dipX * i + dipZ * j + 70 * nf.Fbm(u * 1.6f, v * 1.6f, 4);
                    // facies and thickness change slowly across the region
                    float fac = Mathf.Clamp01(.5f + .9f * ((u - .5f) * Mathf.Cos(facAng) + (v - .5f) * Mathf.Sin(facAng)) + .7f * (nFac.Fbm(u * 2.2f, v * 2.2f, 3) - .0f));
                    float th = .55f + 1.1f * Mathf.Clamp01(.5f + nTh.Fbm(u * 1.7f, v * 1.7f, 3));
                    float sd = (u - fx) * fSin - (v - fz) * fCos + .025f * nFw.Fbm(u * 5, v * 5, 3);   // wavy fault trace
                    float damage = Mathf.Exp(-Math.Abs(sd) * N / 18f);
                    float joints = Mathf.Clamp01(.3f + .35f * nJ.Fbm(u * 6, v * 6, 4) + .2f * Sm(.0f, .4f, gran));
                    float frac = Mathf.Clamp01(joints + .75f * damage);
                    float side = Sm(-.004f, .004f, sd);
                    float dome = Mathf.Clamp01(1 - Mathf.Sqrt(Sq(u - domeX) + Sq(v - domeZ)) / .7f);
                    st.G3[c] = fac; st.G3[c + 1] = th; st.G3[c + 2] = frac; st.G3[c + 3] = .5f * dome + .5f * side;
                    float coal = Sm(.08f, .35f, nb.Fbm(u * 1.3f + 3, v * 1.3f, 3));
                    float iron = Sm(.12f, .4f, nb.Fbm(u * 1.5f - 7, v * 1.5f + 2, 3));
                    st.G1[c] = off; st.G1[c + 1] = gran; st.G1[c + 2] = coal; st.G1[c + 3] = iron;

                    // veins: thin ridges of noise, gently warped so they wander like real fissures
                    float wu = u + .015f * nw.N(u * 6, v * 6), wv = v + .015f * nw.N(u * 6 + 9, v * 6);
                    float Vein(Noise n, float f) => Sm(.962f, .99f, 1 - Math.Abs(n.N(wu * f, wv * f)));
                    float aureole = Sm(.02f, .25f, gran) * Sm(.75f, .45f, gran);
                    float margin = Sm(.5f, .75f, gran) * Sm(1.001f, .93f, gran);
                    float near = Sm(.0f, .3f, gran) * Sm(1.001f, .8f, gran); // hydrothermal zone around the pluton, not its core
                    float cuV = Vein(nCu, veinF) * aureole * (.5f + .5f * Sm(-.2f, .3f, nCu.Fbm(u * 3, v * 3, 2)));
                    float snV = Vein(nSn, veinF * 1.2f) * margin;
                    float auV = Sm(.978f, .995f, 1 - Math.Abs(nAu.N(wu * veinF * 1.4f, wv * veinF * 1.4f))) * near * Sm(auLo, auLo + .19f, nAuP.Fbm(u * 2.5f, v * 2.5f, 3));
                    float fl = Sm(.55f, .7f, nFl.N(u * N / 7f, v * N / 7f));
                    st.G2[c] = cuV; st.G2[c + 1] = snV; st.G2[c + 2] = auV; st.G2[c + 3] = fl;
                    if (auV > .05f) lau++; if (cuV > .05f) lcu++; if (snV > .05f) lsn++;
                }
                lock (lk) { au += lau; cu += lcu; sn += lsn; }
            });
            if (au >= 350) break;
            }
            st.goldCells = au; st.copperCells = cu; st.tinCells = sn;
        }

        // Fill every connected cell below sea level that touches a sea edge.
        static void FloodOcean(WorldState st, float[] H)
        {
            int N = st.N; var seen = new bool[N * N]; var q = new Stack<int>();
            void Push(int i, int j) { int c = j * N + i; if (!seen[c] && H[c] < Sea) { seen[c] = true; q.Push(c); } }
            for (int t = 0; t < N; t++)
            {
                if (st.edges[0] == EdgeMode.Sea) Push(t, 0);
                if (st.edges[2] == EdgeMode.Sea) Push(t, N - 1);
                if (st.edges[3] == EdgeMode.Sea) Push(0, t);
                if (st.edges[1] == EdgeMode.Sea) Push(N - 1, t);
            }
            while (q.Count > 0)
            {
                int c = q.Pop(), i = c % N, j = c / N;
                st.W[c * 4] = Sea - H[c];
                st.L2[c * 4 + 1] = 0; st.L2[c * 4 + 2] = 1;
                if (i > 0) Push(i - 1, j); if (i < N - 1) Push(i + 1, j);
                if (j > 0) Push(i, j - 1); if (j < N - 1) Push(i, j + 1);
            }
        }

        static float Cover(Scenario sc, float u, float v, float h, Noise nz)
        {
            switch (sc)
            {
                case Scenario.MountainRiver: return .2f + .5f * Sm(.3f, -.3f, nz.N(u * 8, v * 8)) + 6 * Sm(.6f, 0, (h - 12.5f - 4 * (1 - u)) / 5);
                case Scenario.SandFlats: return 4;
                default: return 3 + 5 * (.5f + .5f * nz.Fbm(u * 3 + 9, v * 3, 3));
            }
        }

        static float Height(Scenario sc, float u, float v, Noise nz, float ph, int N)
        {
            switch (sc)
            {
                case Scenario.RiverDelta:
                {
                    float coast = .6f + .06f * nz.Fbm(u * 2.2f, 3.1f, 3) + .025f * Mathf.Sin(u * 9 + ph);
                    float dv = v - coast; float h;
                    if (dv < 0)
                    {
                        float l = -dv;
                        h = 10.7f + 13 * Mathf.Pow(l, 1.05f) + 5 * nz.Fbm(u * 3, v * 3, 5) * Math.Min(1, l * 5);
                        float rg = 1 - Math.Abs(nz.N(u * 4.3f + 5, v * 4.3f));
                        h += 10 * rg * rg * Sm(.3f, 0, v) * Sm(.15f, .5f, Math.Abs(u - .45f));
                    }
                    else h = 10.7f - 9 * (1 - Mathf.Exp(-dv * 6)) + .5f * Mathf.Sin(dv * 70 + nz.N(u * 6, v * 2) * 4) * Mathf.Exp(-dv * 9) + .8f * nz.Fbm(u * 5, v * 5, 3);
                    float xc = .42f + .1f * Mathf.Sin(v * 6.5f + ph) + .05f * nz.N(v * 3, 7.7f);
                    float dist = Math.Abs(u - xc) * 384;   // channel width in the original map's cells
                    if (v < coast + .04f) { float bed = 15.5f - 5.6f * Math.Min(1, v / coast); h = Math.Min(h, bed + .035f * dist * dist); }
                    return h;
                }
                case Scenario.MountainRiver:
                {
                    float yc = .5f + .16f * Mathf.Sin(u * 5 + ph) + .05f * nz.N(u * 3, 2.2f); float dist = Math.Abs(v - yc);
                    float h = 12.5f + 4 * (1 - u) + 28 * Sm(.035f, .42f, dist) * (.65f + .35f * nz.Fbm(u * 2, v * 2, 3)) + 2.5f * nz.Fbm(u * 6, v * 6, 4) * Sm(.02f, .15f, dist);
                    float rg = 1 - Math.Abs(nz.N(u * 5, v * 5 + 3)); h += 7 * rg * rg * Sm(.1f, .35f, dist);
                    return h;
                }
                case Scenario.BarrierLagoon:
                {
                    float vm = .33f + .06f * nz.Fbm(u * 2, 1.3f, 3); float h;
                    if (v < vm) h = 10.9f + 16 * Mathf.Pow(vm - v, .9f) + 4 * nz.Fbm(u * 3, v * 3, 5) * Sm(0, .1f, vm - v);
                    else h = 9.1f + .7f * nz.Fbm(u * 6, v * 6, 3) + 1.4f * Sm(.04f, 0, v - vm);
                    float vb = .68f + .03f * Mathf.Sin(u * 4 + ph), bw = .04f; float bd = (v - vb) / bw;
                    float inlet = Sm(.03f, 0, Math.Abs(u - .56f - .04f * Mathf.Sin(ph)));
                    if (Math.Abs(bd) < 1.6f) { float dune = Mathf.Exp(-bd * bd * 1.6f) * (3.6f + 1.6f * nz.Fbm(u * 9, v * 9, 3)) * (1 - inlet); h = Math.Max(h, 9.4f + dune); }
                    if (v > vb + .03f) h = Math.Min(h, 10.2f - 8 * (1 - Mathf.Exp(-(v - vb - .03f) * 7)) + .5f * nz.Fbm(u * 5, v * 5, 3));
                    h -= inlet * Sm(vb + .08f, vb - .08f, v) * Sm(vm, vm + .15f, v) * 3.2f;
                    return h;
                }
                default:
                    return v < .72f ? 11.2f + .35f * nz.Fbm(u * 6, v * 6, 4) + 1.5f * Sm(.3f, 0, v) : 11.2f - 5.5f * Sm(.72f, 1, v) + .3f * nz.Fbm(u * 6, v * 6, 3);
            }
        }
    }
}
