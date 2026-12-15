using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Terrarium
{
    /// <summary>
    /// The interface, kept out of the way of the world: a quiet frame of type around the edges (see
    /// TerrariumChrome), a rail of icons on the left that opens one drawer at a time (World, Shape the land,
    /// Civilizations, Views, Chronicle, Saves), a ruler of years along the bottom with the time controls,
    /// and a small layers panel in the corner. H hides everything. The world runs on its own; all of this
    /// is optional.
    /// </summary>
    [RequireComponent(typeof(TerrariumSim))]
    public sealed partial class TerrariumUI : MonoBehaviour
    {
        public OrbitCamera orbit;
        public bool hidden;
        // map views: 0 natural, 1 geology, 2 soil pH, 3 soil fertility, 4 forest age, 5 tree type, 6 elevation, 7 strategic
        public int mapView, mapOre, waterView;   // mapOre picks out one ore in the geology view; waterView 1 flow, 2 temperature
        public bool showKey = true;              // the map key (K)
        public bool geologyView { get => mapView == 1; set => mapView = value ? 1 : mapView == 1 ? 0 : mapView; }
        public bool timelineOpen;
        public bool viewsOpen { get => tab == 4; set => tab = value ? 4 : tab == 4 ? 0 : tab; }
        int tab;                                 // 0 closed, 1 world, 2 civilizations, 3 saves, 4 views, 5 chronicle
        int worldSub, civSub;

        enum Tool { Look, Sand, Clay, Gravel, Dig, Smooth, Water, Spring, Drain, Fire }
        static readonly string[] ToolNames = { "Look", "Sand", "Clay", "Gravel", "Dig", "Smooth", "Water", "Spring", "Drain", "Fire" };
        static readonly int[] Sizes = { 512, 1024, 2048 };
        const float BarSpace = 120;              // the room the ruler of years takes along the bottom

        TerrariumSim sim;
        PeopleWorld life;
        CivOverlay civ;
        SaveSystem saves;
        Tool tool = Tool.Look;
        float brushSize = 9, strength = .5f, fps = 60;
        int pendingSize; Scenario pendingScenario;
        Vector3 hit; bool hasHit;
        GUIStyle box, label, small, head;
        bool placing;                            // founding a civilization: the next click places it

        void OnEnable()
        {
            sim = GetComponent<TerrariumSim>();
            life = GetComponent<PeopleWorld>();
            if (!life) life = gameObject.AddComponent<PeopleWorld>();
            civ = GetComponent<CivOverlay>();
            if (!civ) civ = gameObject.AddComponent<CivOverlay>();
            saves = GetComponent<SaveSystem>();
            if (!saves) saves = gameObject.AddComponent<SaveSystem>();
            pendingSize = sim.size; pendingScenario = sim.scenario;
            sim.Generated += () => brushSize = Mathf.Round(9 * Mathf.Sqrt(sim.N / 384f));
        }

        /// <summary>After a save is loaded: forget cards and picks that belonged to the old world.</summary>
        public void OnLoaded()
        {
            picked = null; profile = null; placing = false; pendingSize = sim.size; pendingScenario = sim.scenario;
            timelineYear = -1;
        }

        void Update()
        {
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime), .05f);
            var k = Keyboard.current; var m = Mouse.current;
            bool typing = GUIUtility.keyboardControl != 0;
            if (k != null && !typing)
            {
                if (k.hKey.wasPressedThisFrame) hidden = !hidden;
                if (k.gKey.wasPressedThisFrame) mapView = mapView == 1 ? 0 : 1;
                if (k.kKey.wasPressedThisFrame) showKey = !showKey;
                if (k.vKey.wasPressedThisFrame) viewsOpen = !viewsOpen;
                if (k.tKey.wasPressedThisFrame) timelineOpen = !timelineOpen;
                if (k.mKey.wasPressedThisFrame) mapView = mapView == 7 ? 0 : 7;
                if (k.spaceKey.wasPressedThisFrame) sim.paused = !sim.paused;
                if (k.leftBracketKey.wasPressedThisFrame) brushSize = Mathf.Max(2, brushSize * .85f);
                if (k.rightBracketKey.wasPressedThisFrame) brushSize = Mathf.Min(sim.N * .1f, brushSize * 1.18f);
                for (int i = 0; i < ToolNames.Length && i < 9; i++)
                    if (k[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame) tool = (Tool)i;
                if (k.digit0Key.wasPressedThisFrame) tool = Tool.Look;
                if (k.escapeKey.wasPressedThisFrame)
                {
                    if (placing) placing = false;
                    else if (profile != null) profile = null;
                    else if (picked != null) picked = null;
                    else if (tab != 0 || viewsOpen || timelineOpen) { tab = 0; viewsOpen = false; timelineOpen = false; }
                    else tool = Tool.Look;
                }
            }

            float s = UiScale;
            Vector2 mp = m != null ? m.position.ReadValue() : Vector2.zero;
            Vector2 gp = new Vector2(mp.x, Screen.height - mp.y) / s;
            TrackRest(gp, m);
            bool overUi = !hidden && (railRect.Contains(gp) || rulerRect.Contains(gp) || cornerRect.Contains(gp) || uiRects.Exists(r => r.Contains(gp)) || (civ && civ.PanelRect.Contains(gp)));
            if (orbit) orbit.blockMouse = overUi;
            if (!hidden && !placing) PickInput(m, mp, overUi);

            hasHit = false;
            var cam = orbit ? orbit.GetComponent<Camera>() : Camera.main;
            if (cam && m != null && !overUi && sim.Raycast(cam.ScreenPointToRay(mp), out hit))
            {
                hasHit = true;
                if (placing)
                {
                    if (m.leftButton.wasPressedThisFrame && life && life.Ready)
                    {
                        var t = life.Society.Spawn(spawn, new Vector2(hit.x, hit.z));
                        placing = false;
                        if (t != null) { OpenProfile(t); spawn = NewSpec(); }
                        else spawnNote = "They cannot settle on water. Pick dry ground.";
                    }
                }
                else
                {
                    float amt = strength * 60f * Time.unscaledDeltaTime;   // metres per second at the brush centre
                    if (tool != Tool.Look && m.leftButton.isPressed)
                    {
                        switch (tool)
                        {
                            case Tool.Sand: sim.Brush(0, amt, 3, hit.x, hit.z, brushSize); break;
                            case Tool.Clay: sim.Brush(0, amt, 1, hit.x, hit.z, brushSize); break;
                            case Tool.Gravel: sim.Brush(0, amt, 2, hit.x, hit.z, brushSize); break;
                            case Tool.Dig: sim.Brush(1, amt, 0, hit.x, hit.z, brushSize); break;
                            case Tool.Smooth: sim.Brush(2, amt, 0, hit.x, hit.z, brushSize); break;
                            case Tool.Water: sim.Brush(4, amt * .6f, 0, hit.x, hit.z, brushSize); break;
                        }
                    }
                    if (m.leftButton.wasPressedThisFrame && tool == Tool.Fire) sim.Ignite(hit.x, hit.z, Mathf.Max(2, brushSize * .3f));
                    if (m.leftButton.wasPressedThisFrame && (tool == Tool.Spring || tool == Tool.Drain))
                    {
                        float rs = sim.N / 384f, rr = Mathf.Sqrt(rs);
                        if (!sim.RemoveSpringNear(hit.x, hit.z, 6 * rr))
                            sim.AddSpring(hit.x, hit.z, 5 * rr, (tool == Tool.Spring ? 30 : -30) * rs);
                    }
                }
            }
            ApplyViews();
            float half = sim.N * .5f;
            Shader.SetGlobalVector("_TBrush", hasHit && !placing && tool != Tool.Look && tool <= Tool.Water ? new Vector4(hit.x - half, hit.z - half, brushSize, 1) : Vector4.zero);
        }

        // ---- the map styles: what each asks of the camera, the trees, the clouds and the overlays
        bool agentsHidden;
        int shownView = 0; bool treesBefore = true, cloudsBefore = true, civBefore;
        void ApplyViews()
        {
            var view = GetComponent<TerrariumView>();
            if (mapView != shownView)
            {
                // leaving the natural view: clear the trees and clouds away so the map reads; coming back restores them
                if (shownView == 0 && view) { treesBefore = view.drawTrees; cloudsBefore = view.drawClouds; }
                if (view) { view.drawTrees = mapView == 0 ? treesBefore : false; view.drawClouds = mapView == 0 ? cloudsBefore : false; }
                if (mapView == 7 && shownView != 7 && civ) { civBefore = civ.visible; civ.visible = true; }
                if (mapView != 7 && shownView == 7 && civ) civ.visible = civBefore;
                shownView = mapView;
            }
            if (orbit) orbit.topDown = mapView == 7;
            if (life) life.hideAgents = mapView == 7 || agentsHidden;
            Shader.SetGlobalFloat("_TGeoView", mapView == 1 ? 1 : 0);
            Shader.SetGlobalFloat("_TMapView", mapView);
            Shader.SetGlobalFloat("_TMapOre", mapView == 1 ? mapOre : 0);
            Shader.SetGlobalFloat("_TWaterView", mapView == 7 ? 3 : waterView);
            Shader.SetGlobalFloat("_TContour", ContourFt() / 3.281f);
        }

        /// <summary>A round contour interval in feet: about twenty lines from the sea to the highest peak.</summary>
        float ContourFt()
        {
            float want = Mathf.Max(1, sim.Relief) * 3.281f / 20f;
            foreach (float f in new[] { 10f, 20f, 25f, 50f, 100f, 200f, 250f, 500f }) if (f >= want) return f;
            return 1000;
        }

        float UiScale => Mathf.Max(1f, Screen.height / 1080f);


        // ---- look: a dark glass panel, soft rounded controls, one teal accent
        static readonly Color Ink = new Color(.94f, .93f, .90f), Quiet = new Color(.70f, .69f, .65f), Accent = new Color(.86f, .80f, .60f);
        static readonly Color LinkInk = new Color(.95f, .87f, .66f);
        GUISkin skin;

        static Texture2D Round(int size, float radius, Color fill, Color edge, float stripe = 0)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var px = new Color[size * size];
            float c = (size - 1) * .5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // signed distance to a rounded square (or a thin horizontal bar when stripe > 0)
                    float hx = c - radius, hy = stripe > 0 ? stripe * .5f - radius : c - radius;
                    float dx = Mathf.Max(Mathf.Abs(x - c) - hx, 0), dy = Mathf.Max(Mathf.Abs(y - c) - Mathf.Max(hy, 0), 0);
                    float d = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    float a = Mathf.Clamp01(.5f - d);
                    float rim = Mathf.Clamp01(.5f - Mathf.Abs(d + .75f) + .25f);
                    var col = Color.Lerp(fill, edge, edge.a > 0 ? rim : 0);
                    col.a = Mathf.Lerp(fill.a, Mathf.Max(fill.a, edge.a), rim) * a;
                    px[y * size + x] = col;
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        static GUIStyle Pill(GUIStyle from, Font f, Color fillN, Color fillH, Color fillA, Color fillOn)
        {
            var st = new GUIStyle(from) { font = f, fontSize = 12, alignment = TextAnchor.MiddleCenter, border = new RectOffset(6, 6, 6, 6),
                padding = new RectOffset(10, 10, 5, 6), margin = new RectOffset(2, 2, 2, 2), fixedHeight = 28 };
            Color edge = new Color(1, 1, 1, .08f);
            st.normal.background = Round(24, 4, fillN, edge); st.normal.textColor = Ink;
            st.hover.background = Round(24, 4, fillH, new Color(1, 1, 1, .14f)); st.hover.textColor = Color.white;
            st.active.background = Round(24, 4, fillA, edge); st.active.textColor = Color.white;
            st.onNormal.background = Round(24, 4, fillOn, new Color(Accent.r, Accent.g, Accent.b, .55f)); st.onNormal.textColor = Color.white;
            st.onHover.background = st.onNormal.background; st.onHover.textColor = Color.white;
            st.onActive.background = st.onNormal.background; st.onActive.textColor = Color.white;
            st.focused.background = st.normal.background; st.onFocused.background = st.onNormal.background;
            return st;
        }

        void Styles()
        {
            if (skin != null) return;
            Font f = UiFont(1), fm = UiFont(2), fl = UiFont(0);
            skin = Instantiate(GUI.skin); skin.hideFlags = HideFlags.DontSave;
            skin.font = f;
            box = new GUIStyle(Glass()) { padding = new RectOffset(16, 14, 14, 12) };
            label = new GUIStyle(GUI.skin.label) { font = f, fontSize = 13, wordWrap = false, padding = new RectOffset(0, 0, 3, 3), normal = { textColor = Ink } };
            small = new GUIStyle(label) { fontSize = 11, wordWrap = true, normal = { textColor = Quiet } };
            head = new GUIStyle(label) { font = fm, fontSize = 10, padding = new RectOffset(0, 0, 10, 4), normal = { textColor = new Color(.80f, .78f, .72f) } };
            title = new GUIStyle(label) { font = fl, fontSize = 17, padding = new RectOffset(0, 0, 2, 0), normal = { textColor = Color.white } };
            value = new GUIStyle(label) { alignment = TextAnchor.MiddleRight, normal = { textColor = Quiet } };
            skin.button = Pill(GUI.skin.button, f, new Color(1, 1, 1, .045f), new Color(1, 1, 1, .09f), new Color(1, 1, 1, .14f),
                               new Color(Accent.r * .42f, Accent.g * .42f, Accent.b * .40f, .75f));
            // slider: a hairline track with a small round thumb
            var track = new GUIStyle { fixedHeight = 16, border = new RectOffset(4, 4, 0, 0), margin = new RectOffset(4, 4, 7, 4) };
            track.normal.background = Round(16, 1, new Color(1, 1, 1, .20f), new Color(0, 0, 0, 0), 2);
            skin.horizontalSlider = track;
            var thumb = new GUIStyle { fixedWidth = 12, fixedHeight = 12, margin = new RectOffset(0, 0, 2, 0) };
            thumb.normal.background = Round(28, 13, Accent, new Color(1, 1, 1, .35f));
            thumb.hover.background = Round(28, 13, Color.Lerp(Accent, Color.white, .3f), new Color(1, 1, 1, .5f));
            thumb.active.background = thumb.hover.background;
            skin.horizontalSliderThumb = thumb;
            // thin scrollbar
            var vs = new GUIStyle { fixedWidth = 4, margin = new RectOffset(6, 0, 0, 0), border = new RectOffset(2, 2, 2, 2) };
            vs.normal.background = Round(8, 2.5f, new Color(1, 1, 1, .03f), new Color(0, 0, 0, 0));
            var vt = new GUIStyle { fixedWidth = 4, border = new RectOffset(2, 2, 2, 2) };
            vt.normal.background = Round(8, 2.5f, new Color(1, 1, 1, .18f), new Color(0, 0, 0, 0));
            skin.verticalScrollbar = vs; skin.verticalScrollbarThumb = vt;
            skin.verticalScrollbarUpButton = GUIStyle.none; skin.verticalScrollbarDownButton = GUIStyle.none;
            var tf = new GUIStyle(skin.textField) { font = f, fontSize = 13, padding = new RectOffset(10, 10, 6, 6), fixedHeight = 28, border = new RectOffset(6, 6, 6, 6) };
            tf.normal.background = Round(24, 4, new Color(0, 0, 0, .22f), new Color(1, 1, 1, .12f)); tf.normal.textColor = Ink;
            tf.focused.background = Round(24, 4, new Color(0, 0, 0, .3f), new Color(Accent.r, Accent.g, Accent.b, .5f)); tf.focused.textColor = Color.white;
            tf.hover.background = tf.normal.background; tf.hover.textColor = Ink;
            skin.textField = tf;
            zone = new GUIStyle(label) { font = fm, normal = { textColor = Accent } };
            insp = new GUIStyle(label) { fontSize = 12, padding = new RectOffset(0, 0, 2, 2) };
            rule = new GUIStyle { fixedHeight = 1, margin = new RectOffset(0, 0, 10, 2) };
            rule.normal.background = Round(4, 1, new Color(1, 1, 1, .08f), new Color(0, 0, 0, 0));
            linkLabel = new GUIStyle(label) { normal = { textColor = LinkInk }, hover = { textColor = Color.white } };
            wrapSmall = new GUIStyle(label) { fontSize = 12, wordWrap = true };
            linkSmall = new GUIStyle(wrapSmall) { normal = { textColor = LinkInk }, hover = { textColor = Color.white } };
            onBtn = new GUIStyle(skin.button);
            onBtn.normal = skin.button.onNormal; onBtn.hover = skin.button.onHover; onBtn.active = skin.button.onActive;
            CardStyles();
        }
        GUIStyle onBtn;
        GUIStyle title, value, rule, zone, insp, linkLabel, wrapSmall, linkSmall;



        void Section(string name)
        {
            GUILayout.Box(GUIContent.none, rule, GUILayout.ExpandWidth(true));
            GUILayout.Label(Caps(name), head);
        }

        readonly List<Rect> uiRects = new List<Rect>();
        readonly List<Rect> coverPrev = new List<Rect>(), coverNow = new List<Rect>();   // panels drawn over the notices
        void Cover(Rect r) { uiRects.Add(r); coverNow.Add(r); }

        void OnGUI()
        {
            if (Event.current.type == EventType.Layout) { coverPrev.Clear(); coverPrev.AddRange(coverNow); coverNow.Clear(); uiRects.Clear(); }
            if (hidden) return;
            Styles();
            var oldSkin = GUI.skin; GUI.skin = skin;
            float s = UiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1));
            float W = Screen.width / s, H = Screen.height / s;

            var cl = sim.Climate;
            if (civ) civ.maxBottom = KeyTop(H) - 14;
            Chrome(W, H);
            Notices(W, cl);
            Drawer(W, H);
            Inspector(W);
            MapKey(W, H);
            ProfileCards(W, H);
            Timeline(W, H);
            Toasts(W, H);
            GUI.skin = oldSkin;
        }

        // ---------------------------------------------------------------- the drawer beside the rail
        Vector2 drawerScroll; int drawerTab; float drawerH, drawerHeadH = 90, drawerBodyH = 400;
        static readonly string[] DrawerNames = { "", "World", "Civilizations", "Saves", "Views", "Chronicle" };
        void Drawer(float W, float H)
        {
            float a = Fade(1001, tab != 0, .13f, .09f);
            if (tab != 0) drawerTab = tab;
            if (a <= 0 || drawerTab == 0) return;
            // the drawer grows and shrinks to what it holds, gently
            float dw = 540, maxH = H - 96 - 136;
            float want = Mathf.Clamp(drawerHeadH + drawerBodyH + 30, 200, maxH);
            if (Event.current.type == EventType.Repaint)
                drawerH = drawerH < 1 ? want : Mathf.Lerp(drawerH, want, 1 - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, .1f) / .09f));
            float dh = Mathf.Round(Mathf.Clamp(drawerH, 200, maxH));
            var r = new Rect(Mathf.Round(84 - 14 * (1 - a)), 96, dw, dh);
            if (tab != 0) Cover(r);
            var oc = GUI.color; GUI.color = new Color(oc.r, oc.g, oc.b, oc.a * a);
            bool oe = GUI.enabled; if (tab == 0) GUI.enabled = false;
            GUILayout.BeginArea(r, solid);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Caps(drawerTab == 1 && worldSub == 1 ? "Shape the land" : DrawerNames[drawerTab]), title);
            GUILayout.FlexibleSpace();
            if (CloseButton()) tab = 0;
            GUILayout.EndHorizontal();
            if (drawerTab == 1) SubTabs(ref worldSub, "New world", "Shape the land", "Climate", "Time");
            if (drawerTab == 2) SubTabs(ref civSub, "Overview", "Rankings", "Found one", "Settings");
            if (Event.current.type == EventType.Repaint) drawerHeadH = GUILayoutUtility.GetLastRect().yMax;
            drawerScroll = GUILayout.BeginScrollView(drawerScroll, false, false, GUIStyle.none, skin.verticalScrollbar);
            GUILayout.BeginVertical();
            if (drawerTab == 1) WorldTab();
            else if (drawerTab == 2) CivTab();
            else if (drawerTab == 3) SavesTab();
            else if (drawerTab == 4) ViewsBody();
            else ChronicleBody(sim.Climate);
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint) drawerBodyH = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.enabled = oe; GUI.color = oc;
        }

        bool CloseButton()
        {
            var cr = GUILayoutUtility.GetRect(26, 26, GUILayout.Width(26), GUILayout.Height(26));
            return CloseButton(cr);
        }
        bool CloseButton(Rect cr)
        {
            bool hov = cr.Contains(Event.current.mousePosition);
            Glyph(new Rect(cr.x + 7, cr.y + 7, 12, 12), icClose, new Color(1, 1, 1, hov ? .95f : .5f));
            return GUI.Button(cr, GUIContent.none, GUIStyle.none);
        }

        void SubTabs(ref int sub, params string[] names)
        {
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < names.Length; i++) if (GUILayout.Toggle(sub == i, Caps(names[i]), subTab)) { if (sub != i) drawerScroll = Vector2.zero; sub = i; }
            GUILayout.EndHorizontal();
            GUILayout.Box(GUIContent.none, rule, GUILayout.ExpandWidth(true));
            GUILayout.Space(2);
        }

        // ---------------------------------------------------------------- world
        void WorldTab()
        {
            var cl = sim.Climate;
            if (worldSub == 0)
            {
                Section("Size");
                GUILayout.BeginHorizontal();
                foreach (var n in Sizes) if (GUILayout.Toggle(pendingSize == n, $"{n}²  ({n * 6 / 1609.34f:0.#} mi)", "Button")) pendingSize = n;
                GUILayout.EndHorizontal();
                Section("Landscape");
                GUILayout.BeginHorizontal();
                for (int j = 0; j < 4; j++) if (GUILayout.Toggle(pendingScenario == (Scenario)j, WorldGen.Name((Scenario)j), "Button")) pendingScenario = (Scenario)j;
                GUILayout.EndHorizontal();
                if (life)
                {
                    Section("Life at the start");
                    GUILayout.BeginHorizontal();
                    life.people = GUILayout.Toggle(life.people, "Civilizations", "Button");
                    life.wildlife = GUILayout.Toggle(life.wildlife, "Wildlife", "Button");
                    GUILayout.EndHorizontal();
                    float tc = life.tribeCount;
                    Slider("Civilizations", ref tc, 0, 8, $"{Mathf.RoundToInt(tc)}");
                    life.tribeCount = Mathf.RoundToInt(tc);
                    float fc = Mathf.Min(life.farmingTribes, life.tribeCount);
                    Slider("Farmers", ref fc, 0, Mathf.Max(1, life.tribeCount), $"{Mathf.RoundToInt(fc)}");
                    life.farmingTribes = Mathf.RoundToInt(fc);
                    GUILayout.Label("Each civilization has its own temperament. Farmers live in villages and sow fields; foragers may learn from them.", small);
                }
                GUILayout.Space(8);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Make this world again")) Regenerate(false);
                if (GUILayout.Button("Make a new world")) Regenerate(true);
                GUILayout.EndHorizontal();
                GUILayout.Label($"Seed {sim.seed}. A new world replaces the one running now; save first if you want to keep it.", small);
            }
            else if (worldSub == 1)
            {
                Section("Tools");
                int sel = GUILayout.SelectionGrid((int)tool, ToolNames, 5);
                tool = (Tool)sel;
                Slider("Brush size", ref brushSize, 2, Mathf.Max(20, sim.N * .1f), $"{brushSize * 6 * 3.281f:0} ft");
                Slider("Strength", ref strength, .05f, 1, $"{strength * 100:0}%");
                GUILayout.Label("Pick a tool, then hold the left button on the map. Spring adds a source of water, Drain a sink; click one again to remove it. Fire lights a fire. Keys 1 to 9 pick tools, 0 or Esc goes back to Look.", small);
                Section("Shake the ground");
                if (GUILayout.Button("Earthquake")) sim.Earthquake(6.2f + Random.value * .8f);
            }
            else if (worldSub == 2)
            {
                Section("Weather");
                cl.auto = GUILayout.Toggle(cl.auto, cl.auto ? "Seasonal weather on" : "Seasonal weather off", "Button");
                Slider("Climate", ref cl.meanTemp, -2, 22, $"{F(cl.meanTemp)}°F");
                Slider("Extra rain", ref sim.extraRain, 0, 1, $"{sim.extraRain * 100:0}%");
                var view = GetComponent<TerrariumView>();
                if (view && mapView == 0) view.drawClouds = GUILayout.Toggle(view.drawClouds, "Clouds", "Button");
                Section("Land and life");
                Slider("Erosion", ref sim.erosion, 0, 3, $"{sim.erosion:0.0}×");
                Slider("Plant growth", ref sim.growth, 0, 3, $"{sim.growth:0.0}×");
                Slider("Uplift", ref sim.upliftMm, 0, 10, $"{sim.upliftMm:0.#} mm/yr");
            }
            else
            {
                Section("Speed");
                Slider("Time", ref sim.speed, 1, 400, SpeedText(sim.speed));
                GUILayout.BeginHorizontal();
                GUILayout.Label("Landscape", label, GUILayout.Width(110));
                float lt = GUILayout.HorizontalSlider(Mathf.Log(sim.landscapeTime, 2000f), 0, 1);
                sim.landscapeTime = Mathf.Max(1, Mathf.Round(Mathf.Pow(2000f, lt)));
                GUILayout.Label($"×{sim.landscapeTime:0}", value, GUILayout.Width(62));
                GUILayout.EndHorizontal();
                GUILayout.Label("Water runs in real time. Rock, soil and forests change this many years per year of seasons.", small);
            }
        }

        // ---------------------------------------------------------------- civilizations
        SpawnSpec spawn; string spawnNote = "";
        static readonly Color[] SpawnColors =
        {
            new Color(.85f, .30f, .25f), new Color(.95f, .60f, .20f), new Color(.92f, .82f, .30f), new Color(.45f, .78f, .35f), new Color(.20f, .65f, .55f),
            new Color(.30f, .60f, .90f), new Color(.45f, .40f, .85f), new Color(.75f, .40f, .80f), new Color(.90f, .50f, .65f), new Color(.70f, .70f, .72f)
        };
        SpawnSpec NewSpec()
        {
            var s = new SpawnSpec { color = SpawnColors[Random.Range(0, SpawnColors.Length)], age = 1 };
            for (int k = 0; k < s.traits.Length; k++) s.traits[k] = Random.Range(.25f, .75f);
            return s;
        }

        void CivTab()
        {
            var soc = life && life.Ready ? life.Society : null;
            if (civSub == 0)
            {
                if (soc == null || soc.tribes.Count == 0) { GUILayout.Label("No civilizations live here yet. Found one, or make a new world with some.", small); return; }
                foreach (var t in soc.tribes)
                {
                    GUILayout.BeginHorizontal();
                    var er = GUILayoutUtility.GetRect(42, 28, GUILayout.Width(42)); GUI.DrawTexture(new Rect(er.x, er.y + 2, 39, 26), Emblem.Of(t));
                    GUILayout.BeginVertical();
                    if (GUILayout.Button("The " + t.name, linkLabel)) OpenProfile(t);
                    var c = t.culture;
                    GUILayout.Label($"{t.era} · {t.Count} people in {t.bands.Count} settlements" + (t.capital != null ? $" · capital {t.capital.name}" : "") +
                                    (c.leader != null ? $" · led by {c.leader.name}, {c.title}" : ""), small);
                    GUILayout.EndVertical();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(4);
                }
            }
            else if (civSub == 1) Rankings(soc);
            else if (civSub == 2) FoundTab(soc);
            else
            {
                Section("On the map");
                if (civ)
                {
                    civ.visible = GUILayout.Toggle(civ.visible, "Civilization map (C)", "Button");
                    civ.showCards = GUILayout.Toggle(civ.showCards, "Civilization cards on the right", "Button");
                }
                Section("In new worlds");
                if (life)
                {
                    GUILayout.BeginHorizontal();
                    life.people = GUILayout.Toggle(life.people, "Civilizations", "Button");
                    life.wildlife = GUILayout.Toggle(life.wildlife, "Wildlife", "Button");
                    GUILayout.EndHorizontal();
                }
            }
        }

        void FoundTab(Society soc)
        {
            if (spawn == null) spawn = NewSpec();
            if (soc == null) { GUILayout.Label("The world is still being made.", small); return; }
            Section("Name");
            GUILayout.BeginHorizontal();
            spawn.name = GUILayout.TextField(spawn.name ?? "", 24, GUILayout.Width(260));
            if (GUILayout.Button("Random name", GUILayout.Width(130))) spawn.name = Names.TribeName();
            GUILayout.EndHorizontal();
            Section("Colour");
            GUILayout.BeginHorizontal();
            foreach (var c in SpawnColors)
            {
                var r = GUILayoutUtility.GetRect(30, 26, GUILayout.Width(30));
                Fill(new Rect(r.x + 2, r.y + 2, 26, 22), c);
                if (c == spawn.color) Outline(new Rect(r.x, r.y, 30, 26), Color.white);
                if (GUI.Button(r, GUIContent.none, GUIStyle.none)) spawn.color = c;
            }
            GUILayout.EndHorizontal();
            Section("Age");
            GUILayout.BeginHorizontal();
            for (int a = 0; a < 5; a++) if (GUILayout.Toggle(spawn.age == a, Society.AgeNames[a], "Button")) spawn.age = a;
            GUILayout.EndHorizontal();
            GUILayout.Label(spawn.age switch
            {
                0 => "Hunters and gatherers who move camp with the seasons.",
                1 => "Farmers with pottery, living in a village of longhouses.",
                2 => "Farmers who mine and smelt copper, with copper tools.",
                3 => "Bronze casters who also dress stone and build in it.",
                _ => "Iron smelters: the strongest tools and the most know-how."
            }, small);
            Section("Faith");
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(spawn.faith < 0, "Fits the land", "Button")) spawn.faith = -1;
            for (int f = 0; f < 3; f++) if (GUILayout.Toggle(spawn.faith == f, Upper1(Strip(Society.FaithNames[f])), "Button")) spawn.faith = f;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            for (int f = 3; f < 7; f++) if (GUILayout.Toggle(spawn.faith == f, Upper1(Strip(Society.FaithNames[f])), "Button")) spawn.faith = f;
            GUILayout.EndHorizontal();
            Section("People and temperament");
            float pc = spawn.people; Slider("People", ref pc, 10, 80, $"{Mathf.RoundToInt(pc)}"); spawn.people = Mathf.RoundToInt(pc);
            for (int k = 0; k < spawn.traits.Length; k++)
                Slider(TraitNames[k], ref spawn.traits[k], 0, 1, $"{spawn.traits[k] * 100:0} {TraitWord(k, spawn.traits[k])}", 170);
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(placing ? "Click the map… (Esc cancels)" : "Place on the map")) { placing = !placing; spawnNote = ""; if (placing) tool = Tool.Look; }
            if (GUILayout.Button("Shuffle", GUILayout.Width(100))) { var keepName = spawn.name; spawn = NewSpec(); spawn.name = keepName; }
            GUILayout.EndHorizontal();
            if (spawnNote.Length > 0) GUILayout.Label(spawnNote, small);
        }

        static string Strip(string faith) => faith.StartsWith("the ") ? faith.Substring(4) : faith;

        // ---------------------------------------------------------------- rankings
        void Rankings(Society soc)
        {
            if (soc == null || soc.tribes.Count == 0) { GUILayout.Label("Nothing to rank yet.", small); return; }
            var bands = new List<Band>(soc.AllBands);
            RankBands("Largest settlements", bands, b => b.Count, b => $"{b.Count} people");
            RankTribes("Most people", soc.tribes, t => t.Count, t => $"{t.Count} people");
            RankTribes("Most settlements", soc.tribes, t => t.bands.Count, t => Plural(t.bands.Count, "settlement", "settlements"));
            RankBands("Oldest settlements", bands, b => -b.founded, b => b.founded <= 1 ? "from the beginning" : "since " + YearOf(b.founded));
            RankBands("Fullest granaries", bands, b => { float n = 0; foreach (var p in b.People()) n += p.Need; return n > 0 ? b.food / n : 0; }, b => { float n = 0; foreach (var p in b.People()) n += p.Need; return $"{(n > 0 ? b.food / n : 0):0} days of food"; });
            RankBands("Most farmland", bands, b => { float ha = 0; foreach (var f in b.fields) ha += f.Ha; return ha; }, b => { float ha = 0; foreach (var f in b.fields) ha += f.Ha; return $"{ha * 2.471f:0} acres"; });
            RankTribes("Wealth in metal", soc.tribes, t => Metal(t), t => $"{Metal(t):0} loads of copper, bronze, iron and gold");
            RankTribes("Most know-how", soc.tribes, t => KnowCount(t), t => Plural(KnowCount(t), "skill", "skills"));
            RankTribes("Most devout", soc.tribes, t => t.culture.devotion, t => $"devotion {t.culture.devotion * 100:0}, {Plural(t.culture.monuments, "monument", "monuments")}");
            RankTribes("Most warlike", soc.tribes, t => WarDead(soc, t), t => $"{WarDead(soc, t)} dead in wars");
            RankTribes("Longest-serving leader", soc.tribes, t => t.culture.leader != null ? -t.culture.leaderSince : -1e9f, t => t.culture.leader != null ? $"{t.culture.leader.name}, since {YearOf(t.culture.leaderSince)}" : "none");
            RankBands("Deepest mines", bands, b => { float d = 0; foreach (var m in b.mines) d = Mathf.Max(d, m.depth); return d; }, b => { float d = 0; foreach (var m in b.mines) d = Mathf.Max(d, m.depth); return $"{d * 3.281f:0} ft"; });
        }

        static float Metal(Tribe t) { float s = 0; foreach (var b in t.bands) s += b.goods[(int)Good.Copper] + b.goods[(int)Good.Bronze] + b.goods[(int)Good.Iron] + b.goods[(int)Good.Gold] * 5; return s; }
        static int KnowCount(Tribe t) { int n = t.farming ? 1 : 0; for (int bit = 1; bit <= (int)Tech.Boats; bit <<= 1) if (((int)t.techs & bit) != 0) n++; return n; }
        static int WarDead(Society soc, Tribe t) { int d = 0; foreach (var r in soc.Relations) if (r.a == t || r.b == t) d += r.dead; return d; }

        void RankBands(string what, List<Band> bands, System.Func<Band, float> key, System.Func<Band, string> say)
        {
            bands.Sort((a, b) => key(b).CompareTo(key(a)));
            if (bands.Count == 0 || key(bands[0]) <= 0 && what != "Oldest settlements") return;
            Section(what);
            for (int i = 0; i < Mathf.Min(5, bands.Count); i++)
            {
                var b = bands[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{i + 1}.", small, GUILayout.Width(22));
                var er = GUILayoutUtility.GetRect(24, 18, GUILayout.Width(24)); GUI.DrawTexture(new Rect(er.x, er.y + 2, 21, 14), Emblem.Of(b.tribe));
                if (GUILayout.Button(b.name, linkSmall, GUILayout.Width(220))) { picked = b; pickedBand = b; cardScroll = Vector2.zero; FlyTo(b.camp, 35); }
                GUILayout.Label(say(b), small);
                GUILayout.EndHorizontal();
            }
        }

        void RankTribes(string what, List<Tribe> tribes, System.Func<Tribe, float> key, System.Func<Tribe, string> say)
        {
            var list = new List<Tribe>(tribes); list.Sort((a, b) => key(b).CompareTo(key(a)));
            if (list.Count == 0) return;
            Section(what);
            for (int i = 0; i < Mathf.Min(5, list.Count); i++)
            {
                var t = list[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{i + 1}.", small, GUILayout.Width(22));
                var er = GUILayoutUtility.GetRect(24, 18, GUILayout.Width(24)); GUI.DrawTexture(new Rect(er.x, er.y + 2, 21, 14), Emblem.Of(t));
                if (GUILayout.Button("The " + t.name, linkSmall, GUILayout.Width(220))) OpenProfile(t);
                GUILayout.Label(say(t), small);
                GUILayout.EndHorizontal();
            }
        }

        // ---------------------------------------------------------------- saves
        string saveName = "";
        Vector2 saveScroll;
        void SavesTab()
        {
            if (string.IsNullOrEmpty(saveName)) saveName = $"{WorldGen.Name(sim.scenario)}, year {sim.Climate.Year}";
            Section("Save this world");
            GUILayout.BeginHorizontal();
            saveName = GUILayout.TextField(saveName, 48, GUILayout.Width(360));
            GUI.enabled = !saves.Busy && life && life.Ready;
            if (GUILayout.Button(saves.Busy ? "Working…" : "Save")) { saves.Save(saveName); saveName = ""; }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            saves.autosave = GUILayout.Toggle(saves.autosave, saves.autosave ? $"Autosave every {saves.autosaveYears} years" : "Autosave off", "Button", GUILayout.Width(220));
            if (saves.autosave)
            {
                float ay = saves.autosaveYears;
                ay = GUILayout.HorizontalSlider(ay, 1, 25, GUILayout.Width(160)); saves.autosaveYears = Mathf.RoundToInt(ay);
            }
            GUILayout.EndHorizontal();
            GUILayout.Label("Saves hold everything: the land, water, plants, every person and settlement, and the yearly snapshots for the timeline. The last three autosaves are kept.", small);
            Section("Saved worlds");
            if (saves.saves.Count == 0) GUILayout.Label("None yet.", small);
            foreach (var h in saves.saves.ToArray())
            {
                GUILayout.BeginHorizontal();
                var tr = GUILayoutUtility.GetRect(112, 63, GUILayout.Width(112));
                if (h.thumb) GUI.DrawTexture(tr, h.thumb, ScaleMode.ScaleAndCrop); else Fill(tr, new Color(1, 1, 1, .05f));
                GUILayout.BeginVertical();
                GUILayout.Label((h.auto ? "Autosave: " : "") + h.name, statV);
                GUILayout.Label($"Year {h.year}, day {h.day} · {h.scenario} {h.size}² · {h.people} people, {h.civs} civilizations · saved {h.savedAt} · {h.bytes / 1048576f:0} MB", small);
                GUILayout.BeginHorizontal();
                GUI.enabled = !saves.Busy;
                if (GUILayout.Button("Load", GUILayout.Width(80))) saves.Load(h);
                if (confirmDelete == h) { if (GUILayout.Button("Really delete", GUILayout.Width(120))) { saves.Delete(h); confirmDelete = null; } }
                else if (GUILayout.Button("Delete", GUILayout.Width(80))) confirmDelete = h;
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
                GUILayout.Space(6);
            }
            GUILayout.Label("Folder: " + SaveSystem.Folder, small);
        }
        SaveHeader confirmDelete;

        // ---------------------------------------------------------------- views
        void ViewsBody()
        {
            Section("Map");
            ViewRow(new[] { "Natural", "Elevation", "Strategic (M)" }, new[] { 0, 6, 7 });
            Section("Land");
            ViewRow(new[] { "Geology (G)", "Soil pH", "Fertility" }, new[] { 1, 2, 3 });
            ViewRow(new[] { "Forest age", "Tree type" }, new[] { 4, 5 });
            if (mapView == 1)
            {
                GUILayout.Label("Highlight one ore", small);
                string[] oreNames = { "All", "Flint", "Coal", "Iron", "Copper", "Tin", "Gold" };
                for (int i = 0; i < 7; i += 4)
                {
                    GUILayout.BeginHorizontal();
                    for (int j = i; j < Mathf.Min(7, i + 4); j++) if (GUILayout.Toggle(mapOre == j, oreNames[j], "Button")) mapOre = j;
                    GUILayout.EndHorizontal();
                }
            }
            Section("Water");
            GUILayout.BeginHorizontal();
            string[] wn = { "Natural", "Flow", "Temperature" };
            for (int j = 0; j < 3; j++) if (GUILayout.Toggle(waterView == j, wn[j], "Button")) waterView = j;
            GUILayout.EndHorizontal();
            Section("Civilizations");
            if (civ)
            {
                civ.visible = GUILayout.Toggle(civ.visible, "Civilization map (C)", "Button");
                if (civ.visible)
                {
                    GUILayout.Label("Colour the land by", small);
                    GUILayout.BeginHorizontal();
                    string[] cb = { "Civilization", "Faith", "Age", "None" };
                    for (int j = 0; j < 4; j++) if (GUILayout.Toggle(civ.colourBy == j, cb[j], "Button")) civ.colourBy = j;
                    GUILayout.EndHorizontal();
                    GUILayout.Label("Show", small);
                    GUILayout.BeginHorizontal();
                    civ.showNames = GUILayout.Toggle(civ.showNames, "Names", "Button");
                    civ.showRelations = GUILayout.Toggle(civ.showRelations, "Relations", "Button");
                    civ.showJourneys = GUILayout.Toggle(civ.showJourneys, "Journeys", "Button");
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    civ.showFinds = GUILayout.Toggle(civ.showFinds, "Ore, mines", "Button");
                    civ.showDefences = GUILayout.Toggle(civ.showDefences, "Defences", "Button");
                    civ.showCommerce = GUILayout.Toggle(civ.showCommerce, "Bridges", "Button");
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    civ.showFaith = GUILayout.Toggle(civ.showFaith, "Monuments", "Button");
                    civ.showFever = GUILayout.Toggle(civ.showFever, "Fevers", "Button");
                    civ.showCards = GUILayout.Toggle(civ.showCards, "Cards", "Button");
                    GUILayout.EndHorizontal();
                }
            }
            Section("Display");
            GUILayout.BeginHorizontal();
            showKey = GUILayout.Toggle(showKey, "Map key (K)", "Button");
            timelineOpen = GUILayout.Toggle(timelineOpen, "Timeline (T)", "Button");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            var view = GetComponent<TerrariumView>();
            if (view && mapView == 0) view.drawClouds = GUILayout.Toggle(view.drawClouds, "Clouds", "Button");
            if (view && mapView == 0) view.drawTrees = GUILayout.Toggle(view.drawTrees, "Trees", "Button");
            if (GUILayout.Button("Hide all (H)")) hidden = true;
            GUILayout.EndHorizontal();
            GUILayout.Label("Right drag turns the view, middle drag or WASD pans, the wheel zooms toward the cursor, P switches perspective. With Look, click a settlement, mine, bridge, tower or monument for its card.", small);
        }

        void ViewRow(string[] names, int[] ids)
        {
            GUILayout.BeginHorizontal();
            for (int j = 0; j < names.Length; j++) if (GUILayout.Toggle(mapView == ids[j], names[j], "Button")) mapView = ids[j];
            GUILayout.EndHorizontal();
        }

        // ---------------------------------------------------------------- notices and toasts
        bool Covered(Rect r)
        {
            var mpos = Event.current.mousePosition;
            if (!r.Contains(mpos)) return false;
            foreach (var c in coverPrev) if (c.Contains(mpos)) return true;
            return false;
        }

        GUIStyle noteL, noteK;
        void Notices(float W, Climate cl)
        {
            float y = 30; int shown = 0;
            if (noteL == null) { noteL = new GUIStyle(label) { fontSize = 12 }; noteK = new GUIStyle(linkLabel) { fontSize = 12 }; }
            var nl = noteL; var nk = noteK;
            for (int k = cl.notices.Count - 1; k >= 0 && shown < 4; k--)
            {
                var n = cl.notices[k];
                float age = Time.unscaledTime - n.realTime;
                if (age > 22) break;
                string txt = n.hasPlace ? n.text + "   ›" : n.text;
                float ew = nl.CalcSize(new GUIContent(txt)).x + 36;
                float arrive = Mathf.SmoothStep(0, 1, Mathf.Clamp01(age / .6f));
                var er = new Rect(Mathf.Round(W / 2 - ew / 2), Mathf.Round(y - 8 * (1 - arrive)), ew, 26);
                var c = GUI.color; GUI.color = new Color(1, 1, 1, arrive * Mathf.Clamp01((22 - age) / 3f) * (shown == 0 ? 1 : .8f));
                GUI.Box(er, GUIContent.none, box);
                GUI.Label(new Rect(er.x + 18, er.y + 3, er.width - 36, 22), txt, n.hasPlace ? nk : nl);
                // a panel drawn over the notice (a card, a profile, a drawer) gets the click, not the notice under it
                if (n.hasPlace && !Covered(er) && GUI.Button(er, GUIContent.none, GUIStyle.none) && orbit) orbit.FlyTo(n.cell);
                GUI.color = c;
                uiRects.Add(er); y += 31; shown++;
            }
        }

        void ChronicleBody(Climate cl)
        {
            if (cl.notices.Count == 0) GUILayout.Label("Nothing has happened yet. New villages, wars, finds, floods and fires are written here as they come.", small);
            for (int k = cl.notices.Count - 1; k >= 0; k--)
            {
                var n = cl.notices[k];
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Y{n.year} d{n.day}", small, GUILayout.Width(62));
                if (n.hasPlace) { if (GUILayout.Button(n.text, linkSmall)) orbit?.FlyTo(n.cell); }
                else GUILayout.Label(n.text, wrapSmall);
                GUILayout.EndHorizontal();
            }
        }

        void Toasts(float W, float H)
        {
            string msg = null;
            if (placing) msg = "Click the map where the new civilization arrives. Esc cancels.";
            else if (saves && Time.unscaledTime - saves.statusTime < (saves.Busy ? 999 : 5)) msg = saves.status;
            if (msg == null) return;
            float w = label.CalcSize(new GUIContent(msg)).x + 40;
            var r = new Rect(Mathf.Round(W / 2 - w / 2), H - BarSpace - 52, w, 32);
            GUI.Box(r, GUIContent.none, box);
            GUI.Label(new Rect(r.x + 20, r.y + 6, w - 40, 22), msg, label);
        }


        static readonly string[] Materials = { "Bare rock", "Clay", "Gravel", "Sand", "Silt" };
        static readonly string[] Rocks = { "granite", "sandstone", "shale", "limestone" };
        static readonly string[] Ores = { "", "Flint nodules in the limestone", "A coal seam in the shale", "Rusty ironstone",
                                          "Green copper staining", "Dark tin-bearing veins", "Quartz veins glinting with gold" };

        // What is under the cursor, as an observer would see it.
        // It appears where the cursor comes to rest, and slips away as soon as the cursor moves on.
        readonly List<string> inspLines = new List<string>(); float lastHitAt = -9;
        void Inspector(float W)
        {
            if (hasHit) lastHitAt = Time.unscaledTime;
            bool want = Time.unscaledTime - lastHitAt < .3f && restT > .35f && !placing;
            if (Event.current.type == EventType.Layout || Event.current.type == EventType.Repaint) inspA = Fade(3200, want, .16f, .06f);
            if (inspA <= 0) return;
            if (want && hasHit && Event.current.type == EventType.Layout) { inspLines.Clear(); InspectorLines(inspLines); inspAt = restAt; }
            if (inspLines.Count == 0) return;
            float w = 0; foreach (var l in inspLines) w = Mathf.Max(w, insp.CalcSize(new GUIContent(l)).x);
            w = Mathf.Min(Mathf.Max(w, zone.CalcSize(new GUIContent(inspLines[0])).x) + 40, 460);
            float h = 26 + inspLines.Count * 19, H = Screen.height / UiScale;
            float x = inspAt.x + 26, y = inspAt.y + 22 + 6 * (1 - inspA);
            if (x + w > W - 20) x = inspAt.x - 26 - w;
            if (y + h > H - 20) y = inspAt.y - 22 - h;
            var r = new Rect(Mathf.Round(x), Mathf.Round(y), w, h);
            var c = GUI.color; GUI.color = new Color(1, 1, 1, inspA);
            GUI.Box(r, GUIContent.none, box);
            for (int i = 0; i < inspLines.Count; i++) GUI.Label(new Rect(r.x + 20, r.y + 12 + i * 19, r.width - 36, 20), inspLines[i], i == 0 ? zone : insp);
            GUI.color = c;
        }

        void InspectorLines(List<string> lines)
        {
            if (!hasHit || !sim.EcoAt(hit.x, hit.z, out var e, out var e2)) return;
            int mat = Mathf.Clamp(Mathf.FloorToInt(e.w), 0, 4); float cover = e.w - mat;
            string rock = Rocks[Mathf.Clamp(Mathf.FloorToInt(e2.x), 0, 3)];
            bool bare = e2.x - Mathf.Floor(e2.x) > .3f;   // only what lies bare at the surface can be seen
            lines.Add(mat == 0 ? $"Bare {rock}" : $"{Materials[mat]} over {rock} bedrock");
            lines.Add($"Elevation {(hit.y - sim.seaLevel) * 3.281f:#,0} ft above the sea" + (e.y > .05f ? $", water {e.y * 3.281f:0.#} ft deep" : ""));
            if (cover > .2f) lines.Add(sim.Climate.temp < 3 ? "Snow or ice cover" : "Ice");
            int ore = Mathf.RoundToInt(e2.y);
            if (ore > 0 && bare) lines.Add(Ores[Mathf.Clamp(ore, 0, 6)] + (e2.z > .5f ? " (rich)" : ""));
            if (e2.w > .01f) lines.Add("Specks of gold in the river gravel");
            bool soilOk = sim.SoilAt(hit.x, hit.z, out var e4, out var e5);
            var plz = sim.PlantsAt(hit.x, hit.z);
            if (soilOk) lines.Insert(0, Zone(e, e4, e5, plz, hit.y, mat));
            if (e.y <= .05f)
            {
                var pl = plz;
                float trees = pl.z + pl.w;
                if (trees > .45f) lines.Add((pl.z > pl.w * 2 ? "Broadleaf woodland" : pl.w > pl.z * 2 ? "Conifer forest" : "Mixed woodland") + (trees > .8f ? ", dense" : ""));
                else if (trees > .12f) lines.Add("Scattered " + (pl.z > pl.w ? "broadleaf trees" : "pines") + (pl.y > .3f ? " and scrub" : ""));
                else if (pl.y > .35f) lines.Add("Scrub and bushes");
                else if (pl.x > .4f) lines.Add(hit.y - sim.seaLevel > sim.Relief * .7f ? "Alpine meadow" : "Grassland");
                else if (pl.x > .1f) lines.Add("Thin grass");
            }
            if (soilOk && e.y <= .05f)
            {
                string acid = e4.w < 4.8f ? "very acid" : e4.w < 5.8f ? "acid" : e4.w < 6.8f ? "neutral" : "alkaline";
                string humus = e4.z > 2.2f ? "peaty" : e4.z > 1.1f ? "rich in humus" : e4.z > .4f ? "some humus" : "raw, little humus";
                string soilTxt = mat == 0 ? "No soil" : $"Soil {humus}, pH {e4.w:0.0} ({acid})";
                if (e5.x > .5f) soilTxt += ", permafrost";
                if (e4.y > .9f) soilTxt += ", waterlogged";
                lines.Add(soilTxt);
                if (e5.z > 5 && plz.z + plz.w > .15f) lines.Add($"Trees about {Mathf.RoundToInt(e5.z / 5) * 5} years old");
                if (e5.w > .2f) lines.Add("Boulders strewn across the ground");
            }
            if (life) life.Describe(hit, lines);
            var air = sim.Air.At(sim.N, hit.x, hit.z);
            if (air.z > .3f) lines.Add($"{(sim.Climate.temp - .0065f * (hit.y - sim.seaLevel) < .5f ? "Snowing" : "Raining")} {air.z / 25.4f:0.00} in/h");
        }

        // The kind of place this is, read from what the simulation grew here (nothing is painted on).
        string Zone(Vector4 e, Vector4 e4, Vector4 e5, Vector4 pl, float y, int mat)
        {
            float tm = sim.Climate.meanTemp - .0065f * (y - sim.seaLevel);
            float trees = pl.z + pl.w, low = pl.x + pl.y;
            if (e4.x > 3) return e4.x > 40 ? "Glacier" : "Glacier snout and moraine";
            if (e5.y > 1) return "Wildfire burning";
            if (e.y > 1.5f) return "Lake or river";
            if (e.y > .3f) return "Shallows and flooded ground";
            if (tm < -3 && trees < .05f && low < .2f) return "Nival zone: rock, snow and ice";
            if ((mat == 2 || mat == 0) && e5.w > .2f && trees < .2f) return "Scree and talus slope";
            if (e4.y > .93f && e4.z > 2 && trees < .3f) return "Peat bog";
            if (e4.y > .93f && low > .3f && trees < .3f) return "Wetland";
            if (e5.y > .35f) return trees > .2f ? "Burned forest, regrowing" : "Fresh burn scar";
            if (trees < .1f && low > .2f && tm < 1.5f) return "Alpine tundra";
            if (trees >= .08f && trees < .45f && tm < 3.5f) return "Treeline ecotone, stunted krummholz";
            if (trees >= .45f)
            {
                if (e4.y > .8f && pl.z >= pl.w) return "Riparian woodland";
                if (pl.w > pl.z * 1.5f) return tm < 5 ? "Subalpine conifer forest" : "Montane conifer forest";
                if (pl.z > pl.w * 1.5f) return "Broadleaf forest";
                return "Mixed montane forest";
            }
            if (mat == 0 && low < .15f) return "Bare rock";
            if (pl.y > .35f) return "Shrubland";
            if (low > .2f) return "Grassland";
            return mat == 3 && e.z < .1f ? "Bare sand" : "Sparse ground";
        }


        static string Compass(Vector2 d)
        {
            // map +x is east, +z (cells) is south on screen? Use the sun: it is in the south at noon, toward (-x, +z).
            var south = new Vector2(-.55f, .42f).normalized; var east = new Vector2(south.y, -south.x);
            float a = Mathf.Atan2(Vector2.Dot(d, east), -Vector2.Dot(d, south)) * Mathf.Rad2Deg;   // 0 = north, 90 = east
            string[] names = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };
            return names[((Mathf.RoundToInt(a / 45f) % 8) + 8) % 8];
        }
        static int F(float celsius) => Mathf.RoundToInt(celsius * 9f / 5f + 32f);
        static string SpeedText(float x) => x < 1.5f ? "Real time" : x < 10 ? $"{x:0.#}x" : $"{x:0}x";


        void Slider(string name, ref float v, float lo, float hi, string shown = null, float labelW = 96)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(name, label, GUILayout.Width(labelW));
            v = GUILayout.HorizontalSlider(v, lo, hi);
            GUILayout.Label(shown ?? "", value, GUILayout.Width(labelW > 120 ? 130 : 62));
            GUILayout.EndHorizontal();
        }

        void Regenerate(bool newSeed)
        {
            sim.size = pendingSize; sim.scenario = pendingScenario;
            if (newSeed) sim.seed = Random.Range(1, 999999);
            picked = null; profile = null; placing = false; timelineYear = -1;
            sim.Generate();
        }
    }
}
