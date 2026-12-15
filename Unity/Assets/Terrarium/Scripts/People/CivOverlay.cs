using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Terrarium
{
    /// <summary>
    /// The civilization view (C): each people's ground tinted in its colour with borders, settlements
    /// marked by size, the journeys people are on (traders, carriers, settlers, raiders) as moving arcs,
    /// how every pair of peoples stands (friends, trading, wary, at war), and a card for each people
    /// with its temperament. Reads the society; changes nothing.
    /// </summary>
    [RequireComponent(typeof(PeopleWorld))]
    public sealed class CivOverlay : MonoBehaviour
    {
        public bool visible;
        // layers of the view, each one can be switched off
        public bool showNames = true, showRelations = true, showJourneys = true, showFinds = true, showDefences = true,
                    showCommerce = true, showFever = true, showFaith = true, showCards = true;
        public int colourBy;   // the land tinted by 0 people, 1 faith, 2 age (technology), 3 not at all
        public System.Action<Tribe> onProfile;   // "Profile" on a people's card
        [System.NonSerialized] public float maxBottom;   // the interface keeps the cards clear of the map key and the layers panel
        public Rect PanelRect => visible && showCards && life && life.Ready ? panelRect : default;
        bool wasVisible, cloudsBefore = true; int shownColour = -1;

        PeopleWorld life; TerrariumSim sim;
        Texture2D colTex, fieldTex; int shownVersion = -1;
        Material lineMat;
        readonly Vector4[] tribeCols = new Vector4[16];
        GUIStyle nameTag, tagSmall, cardHead, cardText, box, relWord, linkBtn;
        Vector2 cardScroll;
        Rect panelRect;

        static readonly Color Trade = new Color(1f, .80f, .30f), Kin = new Color(.55f, .92f, .58f), Beg = new Color(.86f, .86f, .72f), War = new Color(1f, .26f, .20f);
        static readonly Color Ink = new Color(.90f, .93f, .95f), Quiet = new Color(.62f, .68f, .72f), Fever = new Color(.80f, .92f, .25f);

        void OnEnable()
        {
            life = GetComponent<PeopleWorld>(); sim = GetComponent<TerrariumSim>();
        }

        void OnDisable()
        {
            Shader.SetGlobalFloat("_TCivView", 0);
            if (colTex) Destroy(colTex); if (fieldTex) Destroy(fieldTex); if (lineMat) Destroy(lineMat); if (white) Destroy(white);
        }

        void Update()
        {
            var k = Keyboard.current;
            if (k != null && k.cKey.wasPressedThisFrame) visible = !visible;
            // a map wants a clear sky: clouds are set aside while the view is open and come back after
            var view = GetComponent<TerrariumView>();
            if (view && visible != wasVisible)
            {
                if (visible) { cloudsBefore = view.drawClouds; view.drawClouds = false; }
                else view.drawClouds = cloudsBefore;
                wasVisible = visible;
            }
            bool on = visible && life && life.Ready && life.Society?.terrOwner != null;
            Shader.SetGlobalFloat("_TCivView", on && colourBy != 3 ? 1 : 0);
            if (!on) return;
            var soc = life.Society;
            if (soc.territoryVersion != shownVersion || colourBy != shownColour || (colourBy > 0 && Time.frameCount % 120 == 0)) Upload(soc);
        }

        // ---------------------------------------------------------------- the territory map
        void Upload(Society soc)
        {
            shownVersion = soc.territoryVersion; shownColour = colourBy;
            int G = life.Land.G, n = G * G;
            if (colTex == null || colTex.width != G)
            {
                if (colTex) Destroy(colTex); if (fieldTex) Destroy(fieldTex);
                colTex = new Texture2D(G, G, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                fieldTex = new Texture2D(G, G, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            }
            var byId = new Color[64]; foreach (var t in soc.tribes) byId[t.id & 63] = colourBy == 1 ? FaithColor(t.culture.faith) : colourBy == 2 ? EraColor(t) : t.color;
            var a = new Color32[n]; var b = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                int o = soc.terrOwner[i];
                Color c = o > 0 ? byId[(o - 1) & 63] : new Color(0, 0, 0, 0);
                a[i] = new Color32((byte)(c.r * 255), (byte)(c.g * 255), (byte)(c.b * 255), (byte)(Mathf.Clamp01(soc.terrWar[i]) * 255));
                b[i] = new Color32((byte)(Mathf.Clamp01(soc.terrMargin[i]) * 255), (byte)(Mathf.Clamp01(soc.terrStrength[i]) * 255), 0, 255);
            }
            colTex.SetPixels32(a); colTex.Apply(false);
            fieldTex.SetPixels32(b); fieldTex.Apply(false);
            Shader.SetGlobalTexture("_TCivA", colTex);
            Shader.SetGlobalTexture("_TCivB", fieldTex);
        }

        // ---------------------------------------------------------------- lines and marks, drawn over the frame
        Vector3 World(Vector2 cell, float lift = 0)
        {
            float h = life.Land.height[life.Land.Index(cell)];
            float half = sim.N * .5f;
            return new Vector3(cell.x - half, Mathf.Max(h, sim.seaLevel) * TerrariumSim.VEX + lift, cell.y - half);
        }

        bool Screen(Camera cam, Vector3 w, out Vector2 s)
        {
            var p = cam.WorldToScreenPoint(w); s = new Vector2(p.x, p.y);
            return p.z > 0;
        }

        Vector3 Arc(Vector2 a, Vector2 b, float t, float liftK)
        {
            var wa = World(a); var wb = World(b);
            var p = Vector3.Lerp(wa, wb, t);
            float lift = Vector2.Distance(a, b) * liftK;
            p.y += 4 * t * (1 - t) * lift + 2;
            return p;
        }

        float PxScale => Mathf.Max(1f, UnityEngine.Screen.height / 1080f);

        // drawn from OnGUI (on repaint), behind the interface's panels rather than over them
        void DrawLines(Camera cam)
        {
            if (!visible || !life || !life.Ready || !cam) return;
            var soc = life.Society; if (soc == null) return;
            if (!lineMat) lineMat = new Material(Resources.Load<Shader>("TerrariumOverlay")) { hideFlags = HideFlags.DontSave };
            float px = PxScale;
            GL.PushMatrix();
            lineMat.SetPass(0);
            GL.LoadPixelMatrix(0, cam.pixelWidth, 0, cam.pixelHeight);
            GL.Begin(GL.TRIANGLES);

            // how peoples stand: a line between their largest settlements
            if (showRelations) foreach (var r in soc.Relations)
            {
                if (!r.met || r.a.bands.Count == 0 || r.b.bands.Count == 0) continue;
                Band ba = Largest(r.a), bb = Largest(r.b);
                var st = r.Stance;
                Color c = st == Stance.AtWar ? War : st == Stance.Allied || st == Stance.Friendly ? Kin : st == Stance.Hostile ? new Color(1f, .55f, .25f) : new Color(.8f, .82f, .85f);
                float w = (st == Stance.AtWar ? 3.2f : st == Stance.Allied ? 2.6f : 1.6f) * px;
                c.a = st == Stance.AtWar ? .75f + .25f * Mathf.Sin(Time.unscaledTime * 5) : st == Stance.Neutral || st == Stance.Wary ? .38f : .6f;
                float dash = st == Stance.Wary || st == Stance.Hostile ? 9 * px : 0;
                ArcLine(cam, ba.camp, bb.camp, .06f, c, w, dash, 0);
                if (r.trading) { var tc = Trade; tc.a = .85f; ArcLine(cam, ba.camp, bb.camp, .06f, tc, 1.3f * px, 5 * px, Time.unscaledTime * 14 * px, 3.2f * px); }
            }

            // journeys: an arc from home to where they are going, with the party as a dot
            if (showJourneys) foreach (var j in soc.journeys)
            {
                float end = j.start + j.days, fade = 1 - Mathf.Clamp01((soc.Now - end) / 4f);
                if (fade <= 0) continue;
                Color c = j.kind == JourneyKind.Trade ? Trade : j.kind == JourneyKind.Kin ? Kin : j.kind == JourneyKind.Begging ? Beg
                        : j.kind == JourneyKind.Raid ? War : Color.Lerp(j.tribe.color, Color.white, .35f);
                c.a = .9f * fade;
                float lk = j.kind == JourneyKind.Move ? .08f : .16f;
                ArcLine(cam, j.a, j.b, lk, c, (j.kind == JourneyKind.Raid ? 2.6f : 2f) * px, 7 * px, Time.unscaledTime * 22 * px);
                // an arrowhead at the far end
                if (Screen(cam, Arc(j.a, j.b, .93f, lk), out var s0) && Screen(cam, Arc(j.a, j.b, 1f, lk), out var s1)) Arrow(s0, s1, c, 7 * px);
                if (soc.Now < end)
                {
                    float along = j.Along(soc.Now);
                    if (Screen(cam, Arc(j.a, j.b, along, lk), out var sp)) { Disc(sp, 4.5f * px, new Color(0, 0, 0, .55f * fade)); Disc(sp, 3.2f * px, c); }
                }
            }

            // what each people has found: ore as small triangles in its colour, mines ringed, empty test pits as grey specks
            if (showFinds) foreach (var t in soc.tribes)
                foreach (var f in t.finds.Values)
                {
                    if (!Screen(cam, World(life.Land.Center(f.block), 1), out var fp)) continue;
                    if (f.state == FindState.Barren) { Disc(fp, 1.6f * px, new Color(.75f, .75f, .72f, .55f)); continue; }
                    var oc = OreColor(f.ore); if (f.state == FindState.WorkedOut) oc.a = .45f;
                    float sz = (f.mine != null ? 6.5f : 4.5f) * px;
                    Tri(fp, sz + 1.6f * px, new Color(0, 0, 0, .6f)); Tri(fp, sz, oc);
                    if (f.mine != null && !f.mine.done) Ring(fp, sz + 3.5f * px, 1.6f * px, Color.Lerp(t.color, Color.white, .3f));
                }

            // bridges: a short bar across the water, timber brown or stone grey
            if (showCommerce) foreach (var br in soc.bridges)
                if (!br.gone && Screen(cam, World(br.a, 1), out var ba2) && Screen(cam, World(br.b, 1), out var bb2))
                {
                    var mid = (ba2 + bb2) * .5f; var dir = bb2 - ba2; if (dir.sqrMagnitude < 36 * px * px) dir = dir.normalized * 6 * px;
                    Seg2(mid - dir * .5f, mid + dir * .5f, 4.2f * px, new Color(0, 0, 0, .6f));
                    Seg2(mid - dir * .5f, mid + dir * .5f, 2.4f * px, br.stone ? new Color(.85f, .85f, .82f) : new Color(.80f, .60f, .38f));
                }

            // settlements: villages as diamonds, camps as rings, sized by their people
            foreach (var t in soc.tribes)
                foreach (var b in t.bands)
                {
                    if (!Screen(cam, World(b.camp, 1), out var sp)) continue;
                    float r = (4.5f + 1.4f * Mathf.Sqrt(b.Count)) * px;
                    var c = t.color; c.a = 1;
                    if (showFaith)
                        foreach (var bl in b.buildings)
                            if (bl.type == BuildingType.Monument && bl.built && Screen(cam, World(bl.pos, 1), out var mpos))
                            {
                                var mc = bl.material == "gold" ? new Color(1f, .82f, .2f) : bl.material == "bronze" ? new Color(.85f, .55f, .25f) : bl.material == "copper" ? new Color(.30f, .80f, .60f) : new Color(.92f, .90f, .84f);
                                Star(mpos, 6.5f * px, new Color(0, 0, 0, .6f)); Star(mpos, 4.8f * px, mc);
                            }
                    if (showDefences && b.settled && b.WallLevel != WallKind.None)
                    {
                        // walled: a heavier ring, stone light grey, timber brown
                        var wk = b.WallLevel; var wcol = wk == WallKind.Stone ? new Color(.85f, .85f, .82f) : wk == WallKind.Palisade ? new Color(.72f, .55f, .36f) : new Color(.55f, .48f, .38f);
                        Ring(sp, r + 6 * px, (wk == WallKind.Stone ? 3 : 2) * px, new Color(0, 0, 0, .55f)); Ring(sp, r + 6 * px, (wk == WallKind.Stone ? 2.2f : 1.4f) * px, wcol);
                    }
                    if (showDefences) foreach (var tw in b.towers) if (Screen(cam, World(tw.pos, 1), out var tp)) { Disc(tp, 3.2f * px, new Color(0, 0, 0, .6f)); Disc(tp, 2.2f * px, tw.stone ? new Color(.85f, .85f, .82f) : new Color(.72f, .55f, .36f)); }
                    if (showFever && b.sickDays > 0) { var fc = Fever; fc.a = .55f + .35f * Mathf.Sin(Time.unscaledTime * 3); Ring(sp, r + 11 * px, 2.2f * px, fc); }
                    bool market = false; foreach (var bl in b.buildings) if (bl.type == BuildingType.Market && bl.built) market = true;
                    if (market && showCommerce) { var mp = sp + new Vector2(r + 5 * px, r + 5 * px); Disc(mp, 4.6f * px, new Color(0, 0, 0, .6f)); Disc(mp, 3.4f * px, Trade); }
                    if (b.settled) { Diamond(sp, r + 2 * px, new Color(0, 0, 0, .6f)); Diamond(sp, r, c); Diamond(sp, r * .45f, Color.Lerp(c, Color.white, .6f)); }
                    else { Ring(sp, r + 1.5f * px, 3.5f * px, new Color(0, 0, 0, .55f)); Ring(sp, r, 2.2f * px, c); if (b.moving) Disc(sp, 2 * px, c); }
                }
            GL.End();
            GL.PopMatrix();
        }

        public static readonly Color[] FaithColors = { new Color(.55f, .85f, .35f), new Color(.40f, .60f, 1f), new Color(.25f, .80f, .90f), new Color(1f, .80f, .25f),
                                                       new Color(.70f, .50f, .85f), new Color(.20f, .55f, .30f), new Color(.75f, .72f, .68f) };
        public static Color FaithColor(Faith f) => FaithColors[(int)f];
        public static readonly string[] AgeNames = { "Foragers", "Early farmers", "Copper Age", "Bronze Age", "Iron Age" };
        public static readonly Color[] AgeColors = { new Color(.62f, .48f, .32f), new Color(.45f, .78f, .35f), new Color(.20f, .75f, .65f), new Color(.95f, .60f, .20f), new Color(.55f, .62f, .80f) };
        public static int AgeOf(Tribe t) => (t.techs & Tech.Iron) != 0 ? 4 : (t.techs & Tech.Bronze) != 0 ? 3 : (t.techs & Tech.Copper) != 0 ? 2 : t.farming ? 1 : 0;
        static Color EraColor(Tribe t) => AgeColors[AgeOf(t)];

        static Band Largest(Tribe t) { Band best = t.bands[0]; foreach (var b in t.bands) if (b.Count > best.Count) best = b; return best; }

        void ArcLine(Camera cam, Vector2 a, Vector2 b, float lk, Color c, float w, float dash, float offset, float gap = -1)
        {
            const int Seg = 28;
            Vector2 prev = default; bool havePrev = false; float run = 0; if (gap < 0) gap = dash;
            for (int i = 0; i <= Seg; i++)
            {
                if (!Screen(cam, Arc(a, b, i / (float)Seg, lk), out var s)) { havePrev = false; continue; }
                if (havePrev)
                {
                    float len = Vector2.Distance(prev, s);
                    if (dash <= 0) Seg2(prev, s, w, c);
                    else
                    {
                        // dashes that march toward the far end
                        float period = dash + gap, t0 = 0;
                        while (t0 < len)
                        {
                            float ph = Mathf.Repeat(run + t0 - offset, period);
                            float step = ph < dash ? Mathf.Min(dash - ph, len - t0) : Mathf.Min(period - ph, len - t0);
                            if (ph < dash) Seg2(Vector2.Lerp(prev, s, t0 / len), Vector2.Lerp(prev, s, (t0 + step) / len), w, c);
                            t0 += Mathf.Max(step, .5f);
                        }
                    }
                    run += len;
                }
                prev = s; havePrev = true;
            }
        }

        static void V(Vector2 p, Color c) { GL.Color(c); GL.Vertex3(p.x, p.y, 0); }
        static void Seg2(Vector2 a, Vector2 b, float w, Color c)
        {
            var d = b - a; if (d.sqrMagnitude < 1e-4f) return;
            var nrm = new Vector2(-d.y, d.x).normalized * w * .5f;
            V(a - nrm, c); V(a + nrm, c); V(b + nrm, c);
            V(a - nrm, c); V(b + nrm, c); V(b - nrm, c);
        }
        static void Disc(Vector2 p, float r, Color c)
        {
            const int K = 14;
            for (int i = 0; i < K; i++)
            {
                float a0 = i * 6.2831853f / K, a1 = (i + 1) * 6.2831853f / K;
                V(p, c); V(p + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, c); V(p + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r, c);
            }
        }
        static void Ring(Vector2 p, float r, float w, Color c)
        {
            const int K = 20;
            for (int i = 0; i < K; i++)
            {
                float a0 = i * 6.2831853f / K, a1 = (i + 1) * 6.2831853f / K;
                Vector2 d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)), d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
                Vector2 o0 = p + d0 * (r + w * .5f), i0 = p + d0 * (r - w * .5f), o1 = p + d1 * (r + w * .5f), i1 = p + d1 * (r - w * .5f);
                V(i0, c); V(o0, c); V(o1, c); V(i0, c); V(o1, c); V(i1, c);
            }
        }
        static void Diamond(Vector2 p, float r, Color c)
        {
            Vector2 u = new Vector2(0, r), rt = new Vector2(r, 0);
            V(p + u, c); V(p + rt, c); V(p - u, c);
            V(p + u, c); V(p - u, c); V(p - rt, c);
        }
        static Color OreColor(int ore) => ore switch
        {
            1 => new Color(.85f, .85f, .80f), 2 => new Color(.15f, .15f, .17f), 3 => new Color(.75f, .32f, .18f),
            4 => new Color(.25f, .80f, .55f), 5 => new Color(.45f, .50f, .62f), _ => new Color(1f, .82f, .2f)
        };
        static void Star(Vector2 p, float r, Color c)
        {
            // a four-pointed star: a monument
            Vector2 u = new Vector2(0, r), rt = new Vector2(r, 0), su = new Vector2(0, r * .32f), sr = new Vector2(r * .32f, 0);
            V(p + u, c); V(p + sr, c); V(p - sr, c); V(p - u, c); V(p - sr, c); V(p + sr, c);
            V(p + rt, c); V(p + su, c); V(p - su, c); V(p - rt, c); V(p - su, c); V(p + su, c);
        }
        static void Tri(Vector2 p, float r, Color c)
        {
            V(p + new Vector2(0, r), c); V(p + new Vector2(r * .9f, -r * .6f), c); V(p + new Vector2(-r * .9f, -r * .6f), c);
        }

        static void Arrow(Vector2 from, Vector2 tip, Color c, float size)
        {
            var d = tip - from; if (d.sqrMagnitude < 1e-3f) return; d.Normalize();
            var n = new Vector2(-d.y, d.x);
            V(tip, c); V(tip - d * size + n * size * .55f, c); V(tip - d * size - n * size * .55f, c);
        }

        // ---------------------------------------------------------------- names, stances and the peoples' cards
        void Styles()
        {
            if (nameTag != null) return;
            Font f = TerrariumUI.UiFont(1), fm = TerrariumUI.UiFont(2);
            nameTag = new GUIStyle { font = fm, fontSize = 12, alignment = TextAnchor.UpperCenter, normal = { textColor = Ink } };
            tagSmall = new GUIStyle(nameTag) { font = f, fontSize = 10, normal = { textColor = Quiet } };
            relWord = new GUIStyle(nameTag) { fontSize = 11, alignment = TextAnchor.MiddleCenter };
            cardHead = new GUIStyle { font = fm, fontSize = 13, normal = { textColor = Color.white } };
            cardText = new GUIStyle { font = f, fontSize = 11, wordWrap = true, normal = { textColor = new Color(.72f, .71f, .67f) } };
            linkBtn = new GUIStyle(cardText) { fontSize = 11, alignment = TextAnchor.MiddleRight, wordWrap = false, normal = { textColor = new Color(.95f, .87f, .66f) }, hover = { textColor = Color.white } };
            box = TerrariumUI.Glass();
        }

        Texture2D white;
        static Texture2D Solid(Color c) { var t = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave }; t.SetPixel(0, 0, c); t.Apply(); return t; }
        void Fill(Rect r, Color c) { if (!white) white = Solid(Color.white); var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }

        static void Shadowed(Rect r, string s, GUIStyle st)
        {
            var c = st.normal.textColor; st.normal.textColor = new Color(0, 0, 0, .85f);
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), s, st);
            st.normal.textColor = c; GUI.Label(r, s, st);
        }

        static string StanceWord(Relation r)
        {
            switch (r.Stance)
            {
                case Stance.AtWar: return "At war";
                case Stance.Allied: return r.trading ? "Allies, trading" : "Allies";
                case Stance.Friendly: return r.trading ? "Friendly, trading" : "Friendly";
                case Stance.Neutral: return r.trading ? "Trading" : "Neutral";
                case Stance.Wary: return "Wary";
                case Stance.Hostile: return "Hostile";
                default: return "Not yet met";
            }
        }
        static Color StanceColor(Relation r) => r.Stance == Stance.AtWar ? War : r.Stance == Stance.Hostile ? new Color(1f, .6f, .3f)
            : r.Stance == Stance.Allied || r.Stance == Stance.Friendly ? Kin : r.trading ? Trade : Quiet;

        static readonly string[] TraitShort = { "Fierce", "Wary", "Toil", "Trade", "Curious", "Custom", "Sea", "Unity" };

        void OnGUI()
        {
            GUI.depth = 5;   // under the main interface (which keeps the default depth 0)
            if (!visible || !life || !life.Ready) return;
            if (Event.current.type == EventType.Repaint) DrawLines(Camera.main);
            var soc = life.Society; var cam = Camera.main; if (soc == null || !cam) return;
            Styles();
            float s = PxScale;
            var old = GUI.matrix; GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1));
            float H = UnityEngine.Screen.height / s;

            // settlement names, the biggest first; a name that would sit on another is left off
            var order = new List<Band>(); if (showNames) foreach (var t in soc.tribes) order.AddRange(t.bands);
            order.Sort((p, q) => q.Count.CompareTo(p.Count));
            var placed = new List<Rect>();
            foreach (var b in order)
                {
                    if (!Screen(cam, World(b.camp, 1), out var sp)) continue;
                    float x = sp.x / s, y = H - sp.y / s, r = 6 + 1.4f * Mathf.Sqrt(b.Count);
                    if (x < -100 || x > UnityEngine.Screen.width / s + 100 || y < -40 || y > H + 40) continue;
                    float tw = nameTag.CalcSize(new GUIContent(b.name)).x + 6;
                    var lr = new Rect(x - tw / 2, y + r + 2, tw, 32);
                    bool clash = false; foreach (var q in placed) if (q.Overlaps(lr)) { clash = true; break; }
                    if (clash) continue;
                    placed.Add(lr);
                    Shadowed(new Rect(x - 110, y + r + 2, 220, 18), b.name, nameTag);
                    string what = (b.settled ? "village" : b.moving ? "on the move" : "camp") + $" · {b.Count}";
                    int away = 0; foreach (var p in b.People()) if (p.trip != null) away++;
                    if (away > 0) what += $" · {away} away";
                    if (b.sickDays > 0) what += " · fever";
                    Shadowed(new Rect(x - 110, y + r + 17, 220, 16), what, tagSmall);
                }
            // what stands between peoples, at the middle of each line
            if (showRelations) foreach (var r in soc.Relations)
            {
                if (!r.met || r.a.bands.Count == 0 || r.b.bands.Count == 0) continue;
                Band ba = Largest(r.a), bb = Largest(r.b);
                if (!Screen(cam, Arc(ba.camp, bb.camp, .5f, .06f), out var mp)) continue;
                var col = StanceColor(r); var o = relWord.normal.textColor; relWord.normal.textColor = col;
                Shadowed(new Rect(mp.x / s - 80, H - mp.y / s - 9, 160, 18), StanceWord(r), relWord);
                relWord.normal.textColor = o;
            }

            // the peoples' cards, top right, under the chronicle button
            if (!showCards) { panelRect = default; GUI.matrix = old; return; }
            float W = UnityEngine.Screen.width / s, pw = 340, lineH = 15;
            float ph = 30; foreach (var t in soc.tribes) ph += 26 + 30 + 32 + 18 + lineH * Mathf.Max(1, soc.tribes.Count - 1) + 6;
            ph = Mathf.Min(ph + 34, Mathf.Max(200, (maxBottom > 0 ? maxBottom : H - 220) - 150));
            panelRect = new Rect(W - pw - 30, 150, pw, ph);
            GUI.Box(panelRect, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(panelRect.x + 14, panelRect.y + 10, pw - 22, ph - 16));
            GUILayout.Label("C\u200A\u200AI\u200A\u200AV\u200A\u200AI\u200A\u200AL\u200A\u200AI\u200A\u200AZ\u200A\u200AA\u200A\u200AT\u200A\u200AI\u200A\u200AO\u200A\u200AN\u200A\u200AS", new GUIStyle(cardHead) { fontSize = 10, normal = { textColor = new Color(.80f, .78f, .72f) } });
            cardScroll = GUILayout.BeginScrollView(cardScroll, false, false, GUIStyle.none, GUIStyle.none);
            float cw = pw - 34;
            foreach (var t in soc.tribes)
            {
                GUILayout.Space(6);
                var row = GUILayoutUtility.GetRect(cw, 24);
                GUI.DrawTexture(new Rect(row.x, row.y + 1, 30, 20), Emblem.Of(t));
                int villages = 0; foreach (var b in t.bands) if (b.settled) villages++;
                GUI.Label(new Rect(row.x + 38, row.y + 2, row.width - 120, 18), t.name, cardHead);
                if (GUI.Button(new Rect(row.xMax - 72, row.y + 1, 72, 20), "Profile ›", linkBtn)) onProfile?.Invoke(t);
                var sub = GUILayoutUtility.GetRect(cw, 30);
                var c = t.culture;
                string lead = c.leader != null ? $"Led by {c.leader.name}, {c.title}" : "No leader";
                GUI.Label(new Rect(sub.x, sub.y, sub.width, 15), $"{t.era} · {t.Count} people · {villages} villages, {t.bands.Count - villages} camps", cardText);
                GUI.Label(new Rect(sub.x, sub.y + 15, sub.width, 15), $"{lead} · worship {Society.FaithNames[(int)c.faith]}", cardText);
                // temperament: a small bar per trait, with the number out of 100
                var tr = GUILayoutUtility.GetRect(cw, 32);
                int nt = Mathf.Min(t.traits.Length, TraitShort.Length);
                float bw = (tr.width - (nt - 1) * 4) / nt;
                for (int k = 0; k < nt; k++)
                {
                    var br = new Rect(tr.x + k * (bw + 4), tr.y + 15, bw, 5);
                    Fill(br, new Color(1, 1, 1, .1f));
                    Fill(new Rect(br.x, br.y, br.width * t.traits[k], br.height), Color.Lerp(t.color, Color.white, .25f));
                    GUI.Label(new Rect(br.x, tr.y, bw + 8, 14), TraitShort[k], new GUIStyle(cardText) { fontSize = 9, wordWrap = false });
                    GUI.Label(new Rect(br.x, tr.y + 20, bw, 12), Mathf.RoundToInt(t.traits[k] * 100).ToString(), new GUIStyle(cardText) { fontSize = 9, wordWrap = false, normal = { textColor = Ink } });
                }
                // know-how and works
                {
                    var known = new List<string>();
                    for (int bit = 1; bit <= (int)Tech.Boats; bit <<= 1) if (((int)t.techs & bit) != 0) known.Add(Society.TechName((Tech)bit));
                    if (t.farming) known.Insert(0, "farming");
                    int mines = 0, finds = 0; foreach (var b in t.bands) foreach (var m in b.mines) if (!m.done) mines++;
                    foreach (var f in t.finds.Values) if (f.state == FindState.Confirmed || f.placer) finds++;
                    string kh = (known.Count > 0 ? string.Join(", ", known) : "stone and fire only") + (finds > 0 ? $" · {finds} finds" : "") + (mines > 0 ? $" · {mines} mines" : "");
                    var kr = GUILayoutUtility.GetRect(cw, 16);
                    GUI.Label(kr, kh, new GUIStyle(cardText) { fontSize = 10, wordWrap = false, normal = { textColor = new Color(.80f, .84f, .86f) } });
                }
                foreach (var o in soc.tribes)
                {
                    if (o == t) continue;
                    var r = soc.Rel(t, o);
                    var lr = GUILayoutUtility.GetRect(cw, lineH);
                    Fill(new Rect(lr.x + 2, lr.y + 5, 6, 6), o.color);
                    GUI.Label(new Rect(lr.x + 14, lr.y, 120, lineH), o.name, cardText);
                    string num = r.met ? $" ({(r.standing >= 0 ? "+" : "")}{Mathf.RoundToInt(r.standing * 100)})" : "";
                    GUI.Label(new Rect(lr.x + 120, lr.y, lr.width - 120, lineH), StanceWord(r) + num + (r.war ? $", {r.dead} dead" : ""), new GUIStyle(cardText) { normal = { textColor = StanceColor(r) } });
                }
            }
            GUILayout.EndScrollView();
            GUILayout.Label("K opens the map key. C hides this view.", cardText);
            GUILayout.EndArea();
            GUI.matrix = old;
        }
    }
}
