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
            var st = new WorldState { N = N, L1 = new float[N * N * 4], L2 = new float[N * N * 4], W = new float[N * N * 4] };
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
                    H[j * N + i] = Math.Max(.5f, hs);
                }
            });

            Parallel.For(0, N, j =>
            {
                for (int i = 0; i < N; i++)
                {
                    int c = j * N + i; float u = (float)i / N, v = (float)j / N, h = H[c], h0 = H0[c];
                    float cover = Cover(sc, u, v, h0, nz);
                    float sl = (i > 0 && j > 0 && i < N - 1 && j < N - 1) ? Mathf.Sqrt(Sq(H[c + 1] - H[c - 1]) + Sq(H[c + N] - H[c - N])) * .5f : 0;
                    cover *= 1 - .92f * Sm(.16f, .45f, sl + .12f * nr.N(u * 9, v * 9));
                    cover *= 1 - .8f * Sm(19, 27, h0);
                    if (nr.Fbm(u * 4, v * 4, 4) > .32f) cover *= .15f;
                    cover = Math.Max(.05f, Math.Min(cover, h - .3f));
                    float rem = cover, rock = h - rem;
                    float fc = .45f * Sm(.15f, .45f, nc.Fbm(u * 3.5f, v * 3.5f, 4));
                    float fg = .08f + .35f * Sm(.05f, .45f, ng.Fbm(u * 4, v * 4, 4)) + .45f * Sm(15, 21, h0);
                    float fs = .45f * Sm(0, .35f, ns.Fbm(u * 5, v * 5, 3)) * Sm(10.8f, 9, h0);
                    float t = fc + fg + fs; if (t > .9f) { fc *= .9f / t; fg *= .9f / t; fs *= .9f / t; }
                    st.L1[c * 4] = rock; st.L1[c * 4 + 1] = rem * fc; st.L1[c * 4 + 2] = rem * fg; st.L1[c * 4 + 3] = rem * (1 - fc - fg - fs);
                    st.L2[c * 4] = rem * fs;
                    if (sc != Scenario.SandFlats && i > 0 && j > 0 && i < N - 1 && j < N - 1)
                    {
                        float n = nv.Fbm(u * 5, v * 5, 4);
                        st.L2[c * 4 + 1] = Sm(Sea + .8f, Sea + 2.5f, h) * Sm(.9f, .4f, sl) * Sm(.02f, .35f, n);
                    }
                }
            });

            st.edges = sc == Scenario.MountainRiver
                ? new[] { EdgeMode.Wall, EdgeMode.Open, EdgeMode.Wall, EdgeMode.Wall }
                : new[] { EdgeMode.Wall, EdgeMode.Wall, EdgeMode.Sea, EdgeMode.Wall };
            (st.tide, st.wave) = sc switch
            {
                Scenario.RiverDelta => (.4f, .25f),
                Scenario.MountainRiver => (0f, 0f),
                Scenario.BarrierLagoon => (1f, .3f),
                _ => (.5f, .3f),
            };

            FloodOcean(st, H);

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
