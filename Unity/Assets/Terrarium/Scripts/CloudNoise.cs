using System.Threading.Tasks;
using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// A tiling 3D noise for cloud billows: smooth value noise for the broad shapes, mixed with
    /// inverted cellular (Worley) noise that gives the cauliflower look of cumulus.
    /// </summary>
    public static class CloudNoise
    {
        public static Texture3D Make(int n = 64, int seed = 1)
        {
            var data = new byte[n * n * n];
            int cellsW = 6;   // Worley cells per side
            var rng = new System.Random(seed);
            var pts = new Vector3[cellsW * cellsW * cellsW];
            for (int i = 0; i < pts.Length; i++) pts[i] = new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble());
            var lat = new float[16 * 16 * 16];
            for (int i = 0; i < lat.Length; i++) lat[i] = (float)rng.NextDouble();
            Parallel.For(0, n, z =>
            {
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        var p = new Vector3(x + .5f, y + .5f, z + .5f) / n;
                        float v = Value(lat, p, 4) * .5f + Value(lat, p, 8) * .3f + Value(lat, p, 16) * .2f;
                        float w = 1 - Worley(pts, cellsW, p) * 1.6f;
                        float w2 = 1 - Worley(pts, cellsW, Frac(p * 2 + Vector3.one * .31f)) * 1.6f;
                        float c = Mathf.Clamp01(v * .45f + Mathf.Clamp01(w) * .38f + Mathf.Clamp01(w2) * .17f);
                        data[(z * n + y) * n + x] = (byte)(c * 255);
                    }
            });
            var t = new Texture3D(n, n, n, TextureFormat.R8, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "Cloud noise" };
            t.SetPixelData(data, 0); t.Apply(false, true);
            return t;
        }

        static Vector3 Frac(Vector3 v) => new Vector3(v.x - Mathf.Floor(v.x), v.y - Mathf.Floor(v.y), v.z - Mathf.Floor(v.z));

        static float Value(float[] lat, Vector3 p, int f)
        {
            var q = p * f;
            int x0 = Mathf.FloorToInt(q.x), y0 = Mathf.FloorToInt(q.y), z0 = Mathf.FloorToInt(q.z);
            float tx = S(q.x - x0), ty = S(q.y - y0), tz = S(q.z - z0);
            float L(int x, int y, int z) => lat[(((z % f) & 15) * 16 + ((y % f) & 15)) * 16 + ((x % f) & 15)];
            float a = Mathf.Lerp(L(x0, y0, z0), L(x0 + 1, y0, z0), tx), b = Mathf.Lerp(L(x0, y0 + 1, z0), L(x0 + 1, y0 + 1, z0), tx);
            float c = Mathf.Lerp(L(x0, y0, z0 + 1), L(x0 + 1, y0, z0 + 1), tx), d = Mathf.Lerp(L(x0, y0 + 1, z0 + 1), L(x0 + 1, y0 + 1, z0 + 1), tx);
            return Mathf.Lerp(Mathf.Lerp(a, b, ty), Mathf.Lerp(c, d, ty), tz);
        }
        static float S(float t) => t * t * (3 - 2 * t);

        static float Worley(Vector3[] pts, int c, Vector3 p)
        {
            var q = p * c;
            int cx = Mathf.FloorToInt(q.x), cy = Mathf.FloorToInt(q.y), cz = Mathf.FloorToInt(q.z);
            float best = 9;
            for (int k = -1; k <= 1; k++)
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        int x = cx + i, y = cy + j, z = cz + k;
                        int wx = ((x % c) + c) % c, wy = ((y % c) + c) % c, wz = ((z % c) + c) % c;
                        var f = pts[(wz * c + wy) * c + wx] + new Vector3(x, y, z);
                        best = Mathf.Min(best, (f - q).sqrMagnitude);
                    }
            return Mathf.Sqrt(best);
        }
    }
}
