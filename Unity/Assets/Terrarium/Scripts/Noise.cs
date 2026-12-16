using System;

namespace Terrarium
{
    /// <summary>Deterministic xorshift random numbers (same sequence as the browser version).</summary>
    public sealed class Rng
    {
        uint s;
        public uint State => s;
        public Rng(int seed) { s = (uint)seed; if (s == 0) s = 1; }
        public float Next()
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return s / 4294967296f;
        }
    }

    /// <summary>Seeded 2D gradient noise with fractal sums. Thread-safe after construction.</summary>
    public sealed class Noise
    {
        readonly byte[] perm = new byte[512];
        readonly float[] gx = new float[256], gy = new float[256];

        public Noise(int seed)
        {
            var r = new Rng(seed);
            var p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;
            for (int i = 255; i > 0; i--) { int j = (int)Math.Floor(r.Next() * (i + 1)); (p[i], p[j]) = (p[j], p[i]); }
            for (int i = 0; i < 512; i++) perm[i] = (byte)p[i & 255];
            for (int i = 0; i < 256; i++) { double a = r.Next() * Math.PI * 2; gx[i] = (float)Math.Cos(a); gy[i] = (float)Math.Sin(a); }
        }

        static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);

        float G(int X, int Y, int i, int j, float dx, float dy)
        {
            int h = perm[perm[X + i] + Y + j];
            return gx[h] * dx + gy[h] * dy;
        }

        public float N(float x, float y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float xf = x - xi, yf = y - yi;
            int X = xi & 255, Y = yi & 255;
            float u = Fade(xf), v = Fade(yf);
            float g00 = G(X, Y, 0, 0, xf, yf), g10 = G(X, Y, 1, 0, xf - 1, yf);
            float g01 = G(X, Y, 0, 1, xf, yf - 1), g11 = G(X, Y, 1, 1, xf - 1, yf - 1);
            float a = g00 + (g10 - g00) * u, b = g01 + (g11 - g01) * u;
            return (a + (b - a) * v) * 1.4f;
        }

        public float Fbm(float x, float y, int oct = 5)
        {
            float s = 0, a = 1, f = 1, t = 0;
            for (int i = 0; i < oct; i++) { s += a * N(x * f + i * 17.3f, y * f - i * 9.1f); t += a; a *= .5f; f *= 2.03f; }
            return s / t;
        }

        public static float Sm(float a, float b, float x)
        {
            float t = Math.Min(1, Math.Max(0, (x - a) / (b - a)));
            return t * t * (3 - 2 * t);
        }
    }
}
