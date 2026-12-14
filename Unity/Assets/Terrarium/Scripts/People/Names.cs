using UnityEngine;

namespace Terrarium
{
    /// <summary>Made-up names: tribes and people from a small syllable set, places from the land itself.</summary>
    public static class Names
    {
        static readonly string[] On = { "a", "e", "i", "o", "u", "ka", "ta", "na", "ra", "sa", "ma", "la", "vo", "dru", "ke", "ash", "el", "or", "un", "thi", "bri", "go", "ha", "ye", "zu", "mer", "tal", "wen", "sk", "ul" };
        static readonly string[] Mid = { "r", "n", "l", "th", "sh", "k", "m", "v", "d", "s", "nd", "rk", "lw", "g" };
        static readonly string[] End = { "a", "i", "o", "en", "ar", "un", "eth", "is", "ka", "wa", "ir", "an", "u", "os" };

        static string Pick(string[] a, Rng r) => a[Mathf.Min(a.Length - 1, (int)(r.Next() * a.Length))];

        public static string Tribe(Rng r)
        {
            string s = Pick(On, r) + Pick(Mid, r) + Pick(End, r);
            if (r.Next() < .35f) s += Pick(Mid, r) + Pick(End, r);
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        static Rng ui;
        /// <summary>A civilization name for the founding screen, from its own random stream.</summary>
        public static string TribeName() { if (ui == null) ui = new Rng(System.Environment.TickCount); return Tribe(ui); }

        public static string Person(Rng r, bool female)
        {
            string s = Pick(On, r) + Pick(Mid, r) + (female ? Pick(new[] { "a", "i", "e", "ia", "wen", "ys" }, r) : Pick(new[] { "o", "an", "ek", "ur", "as", "orn" }, r));
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        /// <summary>A short name for a place from what is there: lake, river, forest, ridge, meadow.</summary>
        public static string Place(Land land, int i)
        {
            int G = land.G, x0 = i % G, y0 = i / G; float lake = 0, river = 0;
            for (int y = Mathf.Max(0, y0 - 4); y <= Mathf.Min(G - 1, y0 + 4); y++)
                for (int x = Mathf.Max(0, x0 - 4); x <= Mathf.Min(G - 1, x0 + 4); x++)
                {
                    int j = y * G + x;
                    if (land.water[j] > 1.5f) lake++; else if (land.water[j] > .03f) river++;
                }
            if (lake > 6) return "Lakeshore";
            if (river > 3) return land.slope[i] > .2f ? "Stream" : "Riverside";
            if (land.conifer[i] > .4f) return "Pinewood";
            if (land.broad[i] > .4f) return "Oakwood";
            if (land.slope[i] > .25f) return "Ridge";
            if (land.grass[i] > .4f) return "Meadow";
            return "Hollow";
        }
    }
}
