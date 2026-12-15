using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Terrarium
{
    /// <summary>
    /// The quiet frame around the world. Nothing sits on the land itself: a lens name at the top left, the
    /// day's conditions at the top right, a rail of line icons down the left edge that opens one drawer at
    /// a time, a ruler of years along the bottom with the present marked on it, and a small layers panel in
    /// the bottom right corner. Type is Inter, set in widely spaced capitals; panels are smoked glass. Every
    /// panel fades and slides rather than popping. A faint mist at the top and bottom edges keeps the dark
    /// type legible over land.
    /// </summary>
    public sealed partial class TerrariumUI
    {
        // ---------------------------------------------------------------- theme
        static readonly Color ChromeInk = new Color(.16f, .17f, .16f), ChromeQuiet = new Color(.27f, .28f, .26f), Ember = new Color(.66f, .36f, .20f);
        static Font fontLight, fontReg, fontMed;
        static GUIStyle glassStyle;

        /// <summary>Inter, by weight: 0 light, 1 regular, 2 medium (falls back to the system sans serif).</summary>
        public static Font UiFont(int weight)
        {
            if (fontReg == null)
            {
                var os = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Helvetica Neue", "Arial" }, 14);
                fontLight = Resources.Load<Font>("Fonts/Inter-Light") ?? os;
                fontReg = Resources.Load<Font>("Fonts/Inter-Regular") ?? os;
                fontMed = Resources.Load<Font>("Fonts/Inter-Medium") ?? os;
            }
            return weight <= 0 ? fontLight : weight == 1 ? fontReg : fontMed;
        }

        /// <summary>The smoked glass panel, shared with the civilization overlay.</summary>
        public static GUIStyle Glass(float alpha = .66f)
        {
            if (glassStyle != null && glassStyle.normal.background && Mathf.Approximately(alpha, .66f)) return glassStyle;   // survives a play without a domain reload only while its texture does
            var st = new GUIStyle { border = new RectOffset(24, 24, 24, 24), overflow = new RectOffset(16, 16, 14, 18), padding = new RectOffset(20, 18, 16, 14) };
            st.normal.background = GlassTex(new Color(.165f, .158f, .148f, alpha), new Color(1, 1, 1, .11f));
            if (Mathf.Approximately(alpha, .66f)) glassStyle = st;
            return st;
        }

        /// <summary>A rounded panel (radius 7) with a hairline rim and a soft shadow falling below it, all in
        /// one nine-slice texture: the shadow lives in a 16-pixel margin drawn through GUIStyle.overflow.</summary>
        static Texture2D GlassTex(Color fill, Color rim)
        {
            const int S = 64, M = 16; const float R = 7;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var px = new Color[S * S];
            float half = S * .5f - M;   // the panel's half size inside the margin
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float d = RoundBox(x + .5f - S * .5f, y + .5f - S * .5f, half, R);
                    float ds = RoundBox(x + .5f - S * .5f, y + .5f - S * .5f + 3.5f, half, R);   // shadow, a little lower (y up)
                    float sh = .20f * Mathf.Exp(-Mathf.Max(ds, 0) * Mathf.Max(ds, 0) / 50f) * (ds < 0 ? 1 : 1);
                    float inside = Mathf.Clamp01(.5f - d);
                    float rimA = Mathf.Clamp01(1 - Mathf.Abs(d + .8f)) * rim.a;
                    var body = Color.Lerp(fill, new Color(rim.r, rim.g, rim.b, 1), rimA / Mathf.Max(1e-4f, rimA + fill.a));
                    float bodyA = Mathf.Max(fill.a, rimA) * inside;
                    // the panel over its own shadow
                    float a = bodyA + sh * (1 - bodyA);
                    var c = a > 1e-4f ? (body * bodyA + new Color(0, 0, 0, 1) * sh * (1 - bodyA)) / a : Color.clear;
                    c.a = a;
                    px[y * S + x] = c;
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        static float RoundBox(float x, float y, float half, float r)
        {
            float qx = Mathf.Abs(x) - (half - r), qy = Mathf.Abs(y) - (half - r);
            return new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0) - r;
        }

        // Widely spaced capitals: two hair spaces between letters, a wider gap between words.
        readonly Dictionary<string, string> capsCache = new Dictionary<string, string>();
        string Caps(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (capsCache.TryGetValue(s, out var c)) return c;
            var sb = new System.Text.StringBuilder(s.Length * 3);
            string up = s.ToUpperInvariant();
            for (int i = 0; i < up.Length; i++)
            {
                char ch = up[i];
                if (ch == ' ') { sb.Append("  "); continue; }
                sb.Append(ch);
                if (i < up.Length - 1 && up[i + 1] != ' ') sb.Append("  ");
            }
            c = sb.ToString();
            if (capsCache.Count > 600) capsCache.Clear();
            capsCache[s] = c;
            return c;
        }

        // ---------------------------------------------------------------- fades: every panel eases in and out
        readonly Dictionary<int, float> fades = new Dictionary<int, float>();
        readonly Dictionary<int, int> fadeFrame = new Dictionary<int, int>();
        float Fade(int id, bool on, float tauIn = .14f, float tauOut = .09f)
        {
            fades.TryGetValue(id, out float a);
            if (!fadeFrame.TryGetValue(id, out int f) || f != Time.frameCount)
            {
                fadeFrame[id] = Time.frameCount;
                float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
                a = Mathf.Lerp(a, on ? 1 : 0, 1 - Mathf.Exp(-dt / (on ? tauIn : tauOut)));
                if (on && a > .995f) a = 1; if (!on && a < .005f) a = 0;
                fades[id] = a;
            }
            return a;
        }

        // ---------------------------------------------------------------- line icons, drawn from distance fields
        Texture2D icWorld, icShape, icCiv, icViews, icClock, icChron, icSave, icEye, icPlay, icPause, icClose, icCheck, icLeft, icRight, veilTop, veilBottom, veilLeft, hair;
        GUIStyle cCaps, cCapsQuiet, cCapsRight, cCapsQuietRight, cYear, cWord, cTag, railTip, cardCaps, rowLabel, subTab, iconBtn, glassSmall, rowOff, cTagC, cFaintRight, cSpeed, cSpeedSmall, cLinkQuiet, cLinkHot, cardCapsHot, cTool;

        delegate float Dist(Vector2 p);
        static Texture2D Icon(Dist d, float stroke = 1.15f)
        {
            const int S = 64; const float units = 22;     // drawn at 22 interface units
            float halfW = stroke * .5f * S / units;      // half the stroke, in texture pixels
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    var p = new Vector2((x + .5f) / S * 2 - 1, (y + .5f) / S * 2 - 1);
                    float dd = d(p) * S * .5f;
                    px[y * S + x] = new Color(1, 1, 1, Mathf.Clamp01(halfW - dd + .5f));
                }
            t.SetPixels(px); t.Apply();
            return t;
        }
        static float Seg(Vector2 p, Vector2 a, Vector2 b)
        {
            var pa = p - a; var ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
            return (pa - ba * h).magnitude;
        }
        static float Poly(Vector2 p, params Vector2[] pts)
        {
            float d = 1e9f;
            for (int i = 0; i + 1 < pts.Length; i++) d = Mathf.Min(d, Seg(p, pts[i], pts[i + 1]));
            return d;
        }
        static float Ring(Vector2 p, Vector2 c, float r) => Mathf.Abs((p - c).magnitude - r);
        static float Disc(Vector2 p, Vector2 c, float r) => Mathf.Max((p - c).magnitude - r, 0);
        static float Arc(Vector2 p, Vector2 c, float r, float a0, float a1)
        {
            var q = p - c; float a = Mathf.Atan2(q.y, q.x);
            if (a >= a0 && a <= a1) return Mathf.Abs(q.magnitude - r);
            var e0 = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r; var e1 = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r;
            return Mathf.Min((p - e0).magnitude, (p - e1).magnitude);
        }
        static float Tri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float e = Mathf.Min(Seg(p, a, b), Mathf.Min(Seg(p, b, c), Seg(p, c, a)));
            float s1 = Cross(b - a, p - a), s2 = Cross(c - b, p - b), s3 = Cross(a - c, p - c);
            bool inside = (s1 >= 0 && s2 >= 0 && s3 >= 0) || (s1 <= 0 && s2 <= 0 && s3 <= 0);
            return inside ? 0 : e;
        }
        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        static float Bar(Vector2 p, Vector2 c, Vector2 h)
        {
            float qx = Mathf.Abs(p.x - c.x) - h.x, qy = Mathf.Abs(p.y - c.y) - h.y;
            return new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude;
        }
        static Vector2 V(float x, float y) => new Vector2(x, y);

        void ChromeStyles()
        {
            if (icWorld) return;
            // the world block: a cube with one stratum line round its two visible sides
            icWorld = Icon(p => Mathf.Min(Poly(p, V(0, .82f), V(.74f, .43f), V(.74f, -.43f), V(0, -.82f), V(-.74f, -.43f), V(-.74f, .43f), V(0, .82f)),
                                 Mathf.Min(Poly(p, V(-.74f, .43f), V(0, .04f), V(.74f, .43f)), Mathf.Min(Seg(p, V(0, .04f), V(0, -.82f)),
                                 Poly(p, V(-.74f, -.05f), V(0, -.44f), V(.74f, -.05f))))));
            icShape = Icon(p => Mathf.Min(Poly(p, V(-.86f, -.56f), V(-.32f, .34f), V(-.05f, -.06f), V(.3f, .52f), V(.86f, -.56f)), Seg(p, V(-.86f, -.56f), V(.86f, -.56f))));
            icCiv = Icon(p => Mathf.Min(Poly(p, V(-.62f, -.64f), V(-.62f, .06f), V(0, .62f), V(.62f, .06f), V(.62f, -.64f), V(-.62f, -.64f)),
                                        Poly(p, V(-.17f, -.64f), V(-.17f, -.2f), V(.17f, -.2f), V(.17f, -.64f))));
            icViews = Icon(p =>
            {
                float d = Poly(p, V(-.8f, .38f), V(0, .74f), V(.8f, .38f), V(0, .02f), V(-.8f, .38f));
                d = Mathf.Min(d, Poly(p, V(-.8f, .02f), V(0, -.34f), V(.8f, .02f)));
                return Mathf.Min(d, Poly(p, V(-.8f, -.34f), V(0, -.70f), V(.8f, -.34f)));
            });
            icClock = Icon(p => Mathf.Min(Ring(p, Vector2.zero, .76f), Mathf.Min(Seg(p, Vector2.zero, V(0, .46f)), Seg(p, Vector2.zero, V(.32f, -.2f)))));
            icChron = Icon(p => Mathf.Min(Mathf.Min(Seg(p, V(-.62f, .52f), V(.62f, .52f)), Seg(p, V(-.62f, .17f), V(.62f, .17f))),
                                          Mathf.Min(Seg(p, V(-.62f, -.18f), V(.42f, -.18f)), Seg(p, V(-.62f, -.53f), V(.12f, -.53f)))));
            icSave = Icon(p => Poly(p, V(-.46f, .78f), V(.46f, .78f), V(.46f, -.78f), V(0, -.4f), V(-.46f, -.78f), V(-.46f, .78f)));
            icEye = Icon(p => Mathf.Min(Mathf.Min(Arc(p, V(0, -.62f), 1.04f, .66f, 2.48f), Arc(p, V(0, .62f), 1.04f, -2.48f, -.66f)),
                                        Mathf.Min(Ring(p, Vector2.zero, .26f), Disc(p, Vector2.zero, .07f))));
            icPlay = Icon(p => Tri(p, V(-.42f, .62f), V(-.42f, -.62f), V(.62f, 0)), .6f);
            icPause = Icon(p => Mathf.Min(Bar(p, V(-.3f, 0), V(.1f, .6f)), Bar(p, V(.3f, 0), V(.1f, .6f))), .6f);
            icClose = Icon(p => Mathf.Min(Seg(p, V(-.5f, -.5f), V(.5f, .5f)), Seg(p, V(-.5f, .5f), V(.5f, -.5f))));
            icCheck = Icon(p => Poly(p, V(-.62f, .02f), V(-.2f, -.42f), V(.66f, .5f)), 1.35f);
            icLeft = Icon(p => Poly(p, V(.2f, .55f), V(-.3f, 0), V(.2f, -.55f)));
            icRight = Icon(p => Poly(p, V(-.2f, .55f), V(.3f, 0), V(-.2f, -.55f)));
            veilTop = Veil(0); veilBottom = Veil(1); veilLeft = Veil(2);
            hair = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave }; hair.SetPixel(0, 0, Color.white); hair.Apply();

            Font L = UiFont(0), R = UiFont(1), M = UiFont(2);
            cCaps = new GUIStyle { font = M, fontSize = 11, alignment = TextAnchor.UpperLeft, normal = { textColor = ChromeInk } };
            cCapsQuiet = new GUIStyle(cCaps) { font = R, fontSize = 10, normal = { textColor = ChromeQuiet } };
            cCapsRight = new GUIStyle(cCaps) { alignment = TextAnchor.UpperRight };
            cCapsQuietRight = new GUIStyle(cCapsQuiet) { alignment = TextAnchor.UpperRight };
            cYear = new GUIStyle { font = L, fontSize = 30, alignment = TextAnchor.LowerCenter, normal = { textColor = ChromeInk } };
            cWord = new GUIStyle { font = L, fontSize = 17, normal = { textColor = ChromeInk } };
            cTag = new GUIStyle(cCapsQuiet) { fontSize = 9 };
            railTip = new GUIStyle(cCaps) { fontSize = 10, alignment = TextAnchor.MiddleLeft };
            cardCaps = new GUIStyle { font = M, fontSize = 10, normal = { textColor = new Color(.80f, .78f, .72f) } };
            rowLabel = new GUIStyle { font = R, fontSize = 12, alignment = TextAnchor.MiddleLeft, normal = { textColor = Ink } };
            rowOff = new GUIStyle(rowLabel) { normal = { textColor = Quiet } };
            cTagC = new GUIStyle(cTag) { alignment = TextAnchor.UpperCenter };
            cFaintRight = new GUIStyle(cCapsQuietRight) { normal = { textColor = new Color(ChromeQuiet.r, ChromeQuiet.g, ChromeQuiet.b, .6f) } };
            cSpeed = new GUIStyle(cCaps) { alignment = TextAnchor.UpperCenter }; cSpeedSmall = new GUIStyle(cSpeed) { fontSize = 9 };
            cLinkQuiet = new GUIStyle(cCapsQuiet); cLinkHot = new GUIStyle(cCapsQuiet) { normal = { textColor = ChromeInk } };
            cardCapsHot = new GUIStyle(cardCaps) { normal = { textColor = Color.white } };
            cTool = new GUIStyle(cCaps) { fontSize = 10 };
            iconBtn = new GUIStyle { imagePosition = ImagePosition.ImageOnly, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(5, 5, 5, 5) };
            glassSmall = new GUIStyle(Glass()) { padding = new RectOffset(16, 16, 12, 12) };
            // tabs inside a drawer: plain words, the open one underlined
            subTab = new GUIStyle { font = M, fontSize = 10, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(4, 4, 6, 8), margin = new RectOffset(0, 14, 0, 0),
                                    border = new RectOffset(2, 2, 0, 3), fixedHeight = 30 };
            subTab.normal.textColor = Quiet; subTab.hover.textColor = Ink;
            var ul = new Texture2D(4, 8, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave, filterMode = FilterMode.Point };
            for (int y = 0; y < 8; y++) for (int x = 0; x < 4; x++) ul.SetPixel(x, y, y < 1 ? new Color(Accent.r, Accent.g, Accent.b, .9f) : Color.clear);
            ul.Apply();
            subTab.onNormal.background = ul; subTab.onHover.background = ul; subTab.onActive.background = ul;
            subTab.onNormal.textColor = Color.white; subTab.onHover.textColor = Color.white; subTab.onActive.textColor = Color.white;
        }

        // Mist along an edge of the screen: 0 top, 1 bottom, 2 left. Strong at the very edge, gone a little in.
        static Texture2D Veil(int side)
        {
            const int S = 128;
            bool horiz = side == 2;
            var t = new Texture2D(horiz ? S : 1, horiz ? 1 : S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            for (int i = 0; i < S; i++)
            {
                float u = i / (S - 1f);
                float edge = side == 0 ? u : 1 - u;                  // 1 at the screen edge (texture rows run bottom to top)
                float a = .86f * Mathf.SmoothStep(0, 1, Mathf.Pow(edge, 1.2f));
                var c = new Color(.905f, .9f, .885f, a);
                if (horiz) t.SetPixel(i, 0, c); else t.SetPixel(0, i, c);
            }
            t.Apply();
            return t;
        }

        // Type on the open frame: over land it gets a soft pale halo so it reads on dark forest as well as on mist.
        float mist;
        void CLabel(Rect r, string text, GUIStyle st)
        {
            if (mist > .01f && Event.current.type == EventType.Repaint)
            {
                var keep = st.normal.textColor; var c = GUI.color;
                st.normal.textColor = new Color(.93f, .925f, .91f, .42f * mist);
                const float o = .7f;
                GUI.Label(new Rect(r.x - o, r.y, r.width, r.height), text, st); GUI.Label(new Rect(r.x + o, r.y, r.width, r.height), text, st);
                GUI.Label(new Rect(r.x, r.y - o, r.width, r.height), text, st); GUI.Label(new Rect(r.x, r.y + o, r.width, r.height), text, st);
                st.normal.textColor = keep; GUI.color = c;
            }
            GUI.Label(r, text, st);
        }

        void Hairline(Rect r, Color c) { var o = GUI.color; GUI.color = c * o; GUI.DrawTexture(r, hair); GUI.color = o; }
        void Glyph(Rect r, Texture2D tex, Color c) { var o = GUI.color; GUI.color = c * o; GUI.DrawTexture(r, tex); GUI.color = o; }

        // ---------------------------------------------------------------- the frame, drawn first
        Rect railRect, rulerRect, cornerRect;
        float cornerTop;

        void Chrome(float W, float H)
        {
            ChromeStyles();
            if (Event.current.type == EventType.Repaint)
            {
                // the mist is only there when land reaches the edges, so the overview stays clean
                float m = mist = Fade(3300, LandAtEdges(), .6f, .6f);
                if (m > .01f)
                {
                    var c = GUI.color; GUI.color = new Color(1, 1, 1, m);
                    GUI.DrawTexture(new Rect(0, 0, W, 170), veilTop);
                    GUI.DrawTexture(new Rect(0, H - 190, W, 190), veilBottom);
                    GUI.DrawTexture(new Rect(0, 0, 120, H), veilLeft);
                    GUI.color = c;
                }
            }
            LensTitle();
            Status(W);
            Wordmark(H);
            Rail(H);
            Ruler(W, H);
            Corner(W, H);
            ToolChip(H);
        }

        // Whether the world block reaches past the screen's edges (zoomed in), from the camera's ortho size.
        bool LandAtEdges()
        {
            var cam = orbit ? orbit.GetComponent<Camera>() : Camera.main;
            if (!cam || sim.N == 0) return false;
            float span = cam.orthographic ? cam.orthographicSize * 2 : 2 * Vector3.Distance(cam.transform.position, orbit ? orbit.target : Vector3.zero) * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad);
            return span * cam.aspect < sim.N * 1.35f;   // the block's diagonal is about 1.4 N across the screen
        }

        static readonly string[] LensNames = { "Landscape", "Geology", "Soil acidity", "Soil fertility", "Forest age", "Tree types", "Elevation", "Strategic map" };

        void LensTitle()
        {
            string lens = Caps(LensNames[Mathf.Clamp(mapView, 0, LensNames.Length - 1)]);
            float tw = cCaps.CalcSize(new GUIContent(lens)).x;
            float x = 36, y = 34;
            Hairline(new Rect(x, y + 7, 26, 1), new Color(ChromeInk.r, ChromeInk.g, ChromeInk.b, .55f));
            CLabel(new Rect(x + 38, y, tw + 4, 18), lens, cCaps);
            Hairline(new Rect(x + 38 + tw + 12, y + 7, 26, 1), new Color(ChromeInk.r, ChromeInk.g, ChromeInk.b, .55f));
            string place = $"{WorldGen.Name(sim.scenario)} · {sim.N * 6 / 1609.34f:0.#} miles across";
            CLabel(new Rect(x + 38, y + 20, 400, 16), Caps(place), cCapsQuiet);
        }

        void Status(float W)
        {
            var cl = sim.Climate;
            float peakC = cl.temp - .0065f * sim.Relief;
            float x = W - 36 - 420, y = 34, lh = 17;
            Hairline(new Rect(W - 36 - 26, y + 7, 26, 1), new Color(ChromeInk.r, ChromeInk.g, ChromeInk.b, .55f));
            CLabel(new Rect(x, y, 420 - 38, 18), Caps($"{cl.SeasonName} · day {cl.DayOfYear}"), cCapsRight);
            y += lh + 3;
            CLabel(new Rect(x, y, 420, 16), Caps($"{F(cl.temp)}°F · peaks {F(peakC)}°F"), cCapsQuietRight); y += lh;
            CLabel(new Rect(x, y, 420, 16), Caps($"{cl.WeatherName} · wind {Mathf.RoundToInt(cl.windSpeed * 2.237f)} mph {Compass(-cl.windDir)}"), cCapsQuietRight); y += lh;
            if (life && life.Ready && life.Society != null && life.people)
            {
                var soc = life.Society;
                CLabel(new Rect(x, y, 420, 16), Caps($"{soc.Population:#,0} people · {Plural(soc.tribes.Count, "civilization", "civilizations")} · {Plural(soc.BandCount, "settlement", "settlements")}"), cCapsQuietRight);
                y += lh;
            }
            CLabel(new Rect(x, y, 420, 16), Caps($"{Mathf.RoundToInt(fps)} fps"), cFaintRight);
        }

        void Wordmark(float H)
        {
            float x = 36, y = H - 62;
            CLabel(new Rect(x, y, 300, 24), "T E R R A R I U M".Replace(" ", " "), cWord);
            CLabel(new Rect(x + 1, y + 26, 340, 14), Caps("a slice of earth, over centuries"), cTag);
        }

        // ---------------------------------------------------------------- the rail of icons on the left
        struct RailItem { public string name, key; public int tab, sub; public Texture2D icon; }
        RailItem[] rail;
        void Rail(float H)
        {
            if (rail == null) rail = new[]
            {
                new RailItem { name = "World", tab = 1, sub = 0, icon = icWorld },
                new RailItem { name = "Shape the land", key = "1–9", tab = 1, sub = 1, icon = icShape },
                new RailItem { name = "Civilizations", key = "C map", tab = 2, sub = -1, icon = icCiv },
                new RailItem { name = "Views", key = "V", tab = 4, sub = -1, icon = icViews },
                new RailItem { name = "Timeline", key = "T", tab = -1, sub = -1, icon = icClock },
                new RailItem { name = "Chronicle", tab = 5, sub = -1, icon = icChron },
                new RailItem { name = "Saves", tab = 3, sub = -1, icon = icSave },
                new RailItem { name = "Hide the interface", key = "H", tab = -2, sub = -1, icon = icEye },
            };
            const float step = 46, size = 44;
            float total = rail.Length * step + 14, top = Mathf.Round(H / 2 - total / 2), x = 22;
            railRect = new Rect(x - 4, top - 6, size + 8, total + 12);
            var mp = Event.current.mousePosition;
            float y = top;
            for (int i = 0; i < rail.Length; i++)
            {
                if (i == rail.Length - 1) { Hairline(new Rect(x + 14, y + 4, 16, 1), new Color(ChromeInk.r, ChromeInk.g, ChromeInk.b, .3f)); y += 14; }
                var it = rail[i];
                var r = new Rect(x, y, size, size);
                bool active = it.tab == -1 ? timelineOpen : it.tab == 1 ? tab == 1 && (it.sub == 1) == (worldSub == 1) : it.tab > 0 && tab == it.tab;
                bool hover = r.Contains(mp) && !Covered(r);
                float h = Fade(2000 + i, hover, .08f, .12f), on = Fade(2100 + i, active, .1f, .14f);
                // a soft disc of light behind the icon on hover or when open
                if (h + on > .01f) Glyph(new Rect(r.x + 4, r.y + 4, size - 8, size - 8), RoundDisc(), new Color(1, 1, 1, .45f * Mathf.Max(h, on)));
                Glyph(new Rect(r.x + 11, r.y + 11, 22, 22), it.icon, new Color(ChromeInk.r, ChromeInk.g, ChromeInk.b, .52f + .43f * Mathf.Max(h, on)));
                if (on > .01f) Hairline(new Rect(r.x - 8, r.y + 14, 2, 16 * on), new Color(Ember.r, Ember.g, Ember.b, on));
                if (h > .01f)
                {
                    string tip = Caps(it.name) + (it.key != null ? "   " + Caps(it.key) : "");
                    var c = GUI.color; GUI.color = new Color(1, 1, 1, h);
                    float tw = railTip.CalcSize(new GUIContent(tip)).x;
                    if (tab == 0 || !(it.tab > 0 && tab != 0))   // the tip shows unless a drawer already covers that spot
                        CLabel(new Rect(r.xMax + 6 + 8 * h, r.y, tw + 8, size), tip, railTip);
                    GUI.color = c;
                }
                if (GUI.Button(r, GUIContent.none, GUIStyle.none)) RailClick(it);
                y += step;
            }
        }

        Texture2D roundDisc;
        Texture2D RoundDisc() => roundDisc ? roundDisc : (roundDisc = Round(48, 23.5f, Color.white, new Color(0, 0, 0, 0)));

        void RailClick(RailItem it)
        {
            if (it.tab == -2) { hidden = true; return; }
            if (it.tab == -1) { timelineOpen = !timelineOpen; return; }
            if (it.tab == 1)
            {
                bool shape = it.sub == 1;
                if (tab == 1 && (worldSub == 1) == shape) { tab = 0; return; }
                tab = 1; worldSub = shape ? 1 : worldSub == 1 ? 0 : worldSub; drawerScroll = Vector2.zero; return;
            }
            if (tab == it.tab) tab = 0; else { tab = it.tab; drawerScroll = Vector2.zero; }
            if (tab == 5) picked = null;
        }

        // ---------------------------------------------------------------- the ruler of years along the bottom
        static readonly float[] SpeedSteps = { 1, 2, 4, 8, 16, 32, 64, 128, 256, 400 };
        float rulerHoverA;

        void Ruler(float W, float H)
        {
            var cl = sim.Climate;
            float rw = Mathf.Min(920, W * .46f), rx = Mathf.Round(W / 2 - rw / 2), yB = H - 58;
            rulerRect = new Rect(rx - 150, yB - 70, rw + 260, 96);
            float now = cl.simTime / cl.yearLength + .1f + 1;      // in years, year 1 starting at 1
            float end = NiceEnd(Mathf.Max(12, now * 1.18f));
            float start = 1;
            float X(float yr) => rx + rw * Mathf.Clamp01((yr - start) / (end - start));
            var ink = new Color(ChromeInk.r, ChromeInk.g, ChromeInk.b, 1);

            // baseline, ticks and labels
            Hairline(new Rect(rx, yB, rw, 1), ink * new Color(1, 1, 1, .35f));
            float major = TickStep(end - start), minor = major / 5;
            for (float t = Mathf.Ceil(start / minor) * minor; t <= end + 1e-3f; t += minor)
            {
                bool big = Mathf.Abs(t / major - Mathf.Round(t / major)) < 1e-3f;
                float x = Mathf.Round(X(t));
                Hairline(new Rect(x, yB - (big ? 8 : 4), 1, big ? 8 : 4), ink * new Color(1, 1, 1, big ? .45f : .25f));
                if (big) CLabel(new Rect(x - 30, yB + 7, 60, 14), Caps(t.ToString("0")), cTagC);
            }
            // the snapshots the timeline can show, as faint dots on the line
            var hist = life ? life.History : null;
            if (hist != null)
                foreach (var s in hist.years)
                {
                    float x = X(s.year <= 0 ? 1 : s.year + .66f);
                    Glyph(new Rect(x - 2, yB - 2, 4, 4), RoundDisc(), ink * new Color(1, 1, 1, .4f));
                }

            // the present: a fine ember line with the year above it
            float nx = Mathf.Round(X(now));
            Hairline(new Rect(nx, yB - 20, 1, 22), Ember);
            Glyph(new Rect(nx - 2.5f, yB - 2.5f, 6, 6), RoundDisc(), Ember);
            float lx = Mathf.Clamp(nx, rx + 40, rx + rw - 40);
            CLabel(new Rect(lx - 80, yB - 64, 160, 36), cl.Year.ToString(), cYear);
            CLabel(new Rect(lx - 80, yB - 32, 160, 12), Caps("year"), cTagC);

            // hovering the ruler: a ghost line and the year under the cursor; a click opens the timeline there
            var mp = Event.current.mousePosition;
            var hot = new Rect(rx - 6, yB - 26, rw + 12, 44);
            bool over = hot.Contains(mp) && !Covered(hot);
            rulerHoverA = Fade(3000, over, .08f, .12f);
            float hy = Mathf.Lerp(start, end, Mathf.Clamp01((mp.x - rx) / rw));
            if (rulerHoverA > .01f && Mathf.Abs(X(hy) - nx) > 14)
            {
                float gx = Mathf.Round(X(hy));
                Hairline(new Rect(gx, yB - 12, 1, 14), ink * new Color(1, 1, 1, .4f * rulerHoverA));
                var c = GUI.color; GUI.color = new Color(1, 1, 1, rulerHoverA);
                bool past = hy <= now;
                CLabel(new Rect(gx - 70, yB - 30, 140, 14), Caps(past ? $"year {Mathf.FloorToInt(hy)}" : "to come"), cTagC);
                GUI.color = c;
            }
            if (over && GUI.Button(hot, GUIContent.none, GUIStyle.none) && hist != null && hist.years.Count > 0)
            {
                int best = hist.years.Count - 1; float bd = 1e9f;
                for (int i = 0; i < hist.years.Count; i++) { float d = Mathf.Abs((hist.years[i].year <= 0 ? 1 : hist.years[i].year + .66f) - hy); if (d < bd) { bd = d; best = i; } }
                timelineYear = best == hist.years.Count - 1 ? -1 : best; timelineOpen = true; timelinePlay = false;
            }

            // to the left: play or pause, and the speed with steps either side
            float px = rx - 140, py = yB - 15;
            var pr = new Rect(px, py - 11, 30, 30);
            bool ph = pr.Contains(mp);
            Glyph(new Rect(pr.x + 7, pr.y + 7, 16, 16), sim.paused ? icPlay : icPause, ink * new Color(1, 1, 1, ph ? .95f : .7f));
            if (GUI.Button(pr, GUIContent.none, GUIStyle.none)) sim.paused = !sim.paused;
            int si = 0; for (int i = 0; i < SpeedSteps.Length; i++) if (sim.speed >= SpeedSteps[i] - .5f) si = i;
            var lr = new Rect(px + 36, py - 6, 20, 20); var rr = new Rect(px + 104, py - 6, 20, 20);
            Glyph(new Rect(lr.x + 4, lr.y + 4, 12, 12), icLeft, ink * new Color(1, 1, 1, lr.Contains(mp) ? .9f : .45f));
            Glyph(new Rect(rr.x + 4, rr.y + 4, 12, 12), icRight, ink * new Color(1, 1, 1, rr.Contains(mp) ? .9f : .45f));
            if (GUI.Button(lr, GUIContent.none, GUIStyle.none)) sim.speed = SpeedSteps[Mathf.Max(0, si - 1)];
            if (GUI.Button(rr, GUIContent.none, GUIStyle.none)) sim.speed = SpeedSteps[Mathf.Min(SpeedSteps.Length - 1, si + 1)];
            string spd = sim.paused ? "paused" : sim.speed < 1.5f ? "real time" : $"{sim.speed:0}×";
            CLabel(new Rect(px + 56, py - 4, 48, 16), Caps(spd), sim.paused || sim.speed < 1.5f ? cSpeedSmall : cSpeed);
            if (!sim.paused && sim.ActualSpeed < sim.speed * .8f)
                CLabel(new Rect(px + 36, py + 14, 92, 14), Caps($"runs {SpeedText(sim.ActualSpeed)}"), cTagC);
            var sr = new Rect(px + 36, py - 8, 88, 24);
            if (Event.current.type == EventType.ScrollWheel && sr.Contains(mp))
            {
                si = Mathf.Clamp(si + (Event.current.delta.y < 0 ? 1 : -1), 0, SpeedSteps.Length - 1);
                sim.speed = SpeedSteps[si]; Event.current.Use();
            }

            // to the right: open the timeline
            var tr = new Rect(rx + rw + 22, py - 6, 110, 20);
            bool th = tr.Contains(mp);
            CLabel(tr, Caps(timelineOpen ? "close timeline" : "timeline") + "  ›", th ? cLinkHot : cLinkQuiet);
            if (GUI.Button(tr, GUIContent.none, GUIStyle.none)) { timelineOpen = !timelineOpen; timelineYear = -1; }
        }

        static float TickStep(float span)
        {
            foreach (var s in new[] { 1f, 2f, 5f, 10f, 20f, 25f, 50f, 100f, 200f, 250f, 500f, 1000f }) if (span / s <= 10) return s;
            return 2000;
        }
        static float NiceEnd(float y)
        {
            float s = TickStep(y);
            return Mathf.Ceil(y / s) * s + 1;
        }

        // ---------------------------------------------------------------- the small layers panel, bottom right
        readonly List<(string name, System.Func<bool> get, System.Action<bool> set)> layerRows = new List<(string, System.Func<bool>, System.Action<bool>)>();
        void Corner(float W, float H)
        {
            var view = GetComponent<TerrariumView>();
            if (Event.current.type == EventType.Layout || layerRows.Count == 0) BuildLayerRows(view);
            CornerPanel(W, H);
        }

        void BuildLayerRows(TerrariumView view)
        {
            layerRows.Clear();
            if (view && mapView == 0)
            {
                layerRows.Add(("Forests", () => view.drawTrees, v => view.drawTrees = v));
                layerRows.Add(("Clouds", () => view.drawClouds, v => view.drawClouds = v));
            }
            if (life) layerRows.Add(("People and animals", () => !agentsHidden, v => agentsHidden = !v));
            if (civ)
            {
                layerRows.Add(("Civilization map", () => civ.visible, v => civ.visible = v));
                if (civ.visible)
                {
                    layerRows.Add(("Names", () => civ.showNames, v => civ.showNames = v));
                    layerRows.Add(("Civilization cards", () => civ.showCards, v => civ.showCards = v));
                }
            }
            layerRows.Add(("Map key", () => showKey, v => showKey = v));
        }

        void CornerPanel(float W, float H)
        {
            const float pw = 236, rh = 24;
            float ph = 44 + layerRows.Count * rh + 30;
            var r = new Rect(W - pw - 30, H - ph - 30, pw, ph);
            cornerRect = r; cornerTop = r.y;
            Cover(r);
            GUI.Box(r, GUIContent.none, Glass());
            GUI.Label(new Rect(r.x + 18, r.y + 15, pw - 36, 16), Caps("layers"), cardCaps);
            Hairline(new Rect(r.x + 18, r.y + 36, pw - 36, 1), new Color(1, 1, 1, .10f));
            var mp = Event.current.mousePosition;
            float y = r.y + 42;
            for (int i = 0; i < layerRows.Count; i++)
            {
                var row = layerRows[i];
                var rr = new Rect(r.x + 12, y, pw - 24, rh);
                bool on = row.get(), hov = rr.Contains(mp);
                if (hov) Glyph(rr, RowHover(), new Color(1, 1, 1, .06f));
                Glyph(new Rect(rr.x + 6, rr.y + 6, 12, 12), icCheck, on ? new Color(Accent.r, Accent.g, Accent.b, .95f) : new Color(1, 1, 1, .16f));
                GUI.Label(new Rect(rr.x + 28, rr.y, rr.width - 28, rh), row.name, on ? rowLabel : rowOff);
                if (GUI.Button(rr, GUIContent.none, GUIStyle.none)) row.set(!on);
                y += rh;
            }
            var vr = new Rect(r.x + 18, y + 6, pw - 36, 18);
            bool vh = vr.Contains(mp);
            GUI.Label(vr, Caps("all views") + "  ›", vh ? cardCapsHot : cardCaps);
            if (GUI.Button(vr, GUIContent.none, GUIStyle.none)) { tab = tab == 4 ? 0 : 4; drawerScroll = Vector2.zero; }
        }
        Texture2D rowHover;
        Texture2D RowHover() => rowHover ? rowHover : (rowHover = Round(24, 4, Color.white, new Color(0, 0, 0, 0)));

        // ---------------------------------------------------------------- the tool in hand, bottom left
        void ToolChip(float H)
        {
            float a = Fade(3100, tool != Tool.Look || placing, .12f, .1f);
            if (a < .01f) return;
            string what = placing ? "placing a civilization · click the map · esc cancels"
                : tool <= Tool.Water ? $"{ToolNames[(int)tool]} · brush {brushSize * 6 * 3.281f:0} ft · [ ] size · esc puts it down"
                : $"{ToolNames[(int)tool]} · click the map · esc puts it down";
            var c = GUI.color; GUI.color = new Color(1, 1, 1, a);
            Glyph(new Rect(36, H - 96, 6, 6), RoundDisc(), Ember);
            CLabel(new Rect(50, H - 100, 600, 16), Caps(what), cTool);
            GUI.color = c;
        }

        // ---------------------------------------------------------------- the inspector: appears where the cursor rests
        Vector2 restAt, inspAt; float restT, inspA;
        void TrackRest(Vector2 gp, Mouse m)
        {
            if ((gp - restAt).sqrMagnitude > 9 || (m != null && (m.leftButton.isPressed || m.rightButton.isPressed || m.middleButton.isPressed)) || Mathf.Abs(m != null ? m.scroll.ReadValue().y : 0) > 0)
            { restAt = gp; restT = 0; }
            else restT += Time.unscaledDeltaTime;
        }
    }
}
