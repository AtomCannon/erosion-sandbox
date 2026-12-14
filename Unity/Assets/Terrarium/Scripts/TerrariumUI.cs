using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Terrarium
{
    /// <summary>
    /// The interface, kept out of the way of the map: a status line at the top, a bar along the bottom
    /// with the time controls and three tabs (World, Civilizations, Saves) that open a drawer above it,
    /// and a Views button at the bottom right for map styles and overlays, in the manner of a strategy
    /// game's map filters. H hides everything. The world runs on its own; all of this is optional.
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
        public bool viewsOpen, timelineOpen;
        int tab;                                 // 0 closed, 1 world, 2 civilizations, 3 saves
        int worldSub, civSub;

        enum Tool { Look, Sand, Clay, Gravel, Dig, Smooth, Water, Spring, Drain, Fire }
        static readonly string[] ToolNames = { "Look", "Sand", "Clay", "Gravel", "Dig", "Smooth", "Water", "Spring", "Drain", "Fire" };
        static readonly int[] Sizes = { 512, 1024, 2048 };
        const float BarH = 60, BarSpace = 86;    // the bottom bar, and the room it takes with its margin

        TerrariumSim sim;
        PeopleWorld life;
        CivOverlay civ;
        SaveSystem saves;
        Tool tool = Tool.Look;
        float brushSize = 9, strength = .5f, fps = 60;
        int pendingSize; Scenario pendingScenario;
        Rect hud, bar;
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
            bool overUi = !hidden && (hud.Contains(gp) || bar.Contains(gp) || uiRects.Exists(r => r.Contains(gp)) || (civ && civ.PanelRect.Contains(gp)));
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
            if (life) life.hideAgents = mapView == 7;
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
        static readonly Color Ink = new Color(.90f, .93f, .95f), Quiet = new Color(.60f, .66f, .71f), Accent = new Color(.30f, .76f, .78f);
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
            var st = new GUIStyle(from) { font = f, fontSize = 12, alignment = TextAnchor.MiddleCenter, border = new RectOffset(8, 8, 8, 8),
                padding = new RectOffset(8, 8, 5, 6), margin = new RectOffset(2, 2, 2, 2), fixedHeight = 26 };
            Color edge = new Color(1, 1, 1, .07f);
            st.normal.background = Round(24, 7, fillN, edge); st.normal.textColor = Ink;
            st.hover.background = Round(24, 7, fillH, edge); st.hover.textColor = Color.white;
            st.active.background = Round(24, 7, fillA, edge); st.active.textColor = Color.white;
            st.onNormal.background = Round(24, 7, fillOn, new Color(1, 1, 1, .18f)); st.onNormal.textColor = Color.white;
            st.onHover.background = st.onNormal.background; st.onHover.textColor = Color.white;
            st.onActive.background = st.onNormal.background; st.onActive.textColor = Color.white;
            st.focused.background = st.normal.background; st.onFocused.background = st.onNormal.background;
            return st;
        }

        void Styles()
        {
            if (skin != null) return;
            Font f = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Segoe UI Variable Text", "Helvetica Neue", "Arial" }, 14);
            skin = Instantiate(GUI.skin); skin.hideFlags = HideFlags.DontSave;
            skin.font = f;
            box = new GUIStyle(GUI.skin.box) { border = new RectOffset(12, 12, 12, 12), padding = new RectOffset(16, 14, 14, 12) };
            box.normal.background = Round(32, 11, new Color(.055f, .07f, .085f, .78f), new Color(1, 1, 1, .08f));
            label = new GUIStyle(GUI.skin.label) { font = f, fontSize = 13, wordWrap = false, padding = new RectOffset(0, 0, 3, 3), normal = { textColor = Ink } };
            small = new GUIStyle(label) { fontSize = 11, wordWrap = true, normal = { textColor = Quiet } };
            head = new GUIStyle(label) { fontSize = 11, fontStyle = FontStyle.Bold, padding = new RectOffset(0, 0, 10, 2), normal = { textColor = Accent } };
            title = new GUIStyle(label) { fontSize = 19, fontStyle = FontStyle.Bold, padding = new RectOffset(0, 0, 0, 0), normal = { textColor = Color.white } };
            value = new GUIStyle(label) { alignment = TextAnchor.MiddleRight, normal = { textColor = Quiet } };
            skin.button = Pill(GUI.skin.button, f, new Color(1, 1, 1, .055f), new Color(1, 1, 1, .11f), new Color(1, 1, 1, .17f),
                               new Color(Accent.r * .62f, Accent.g * .62f, Accent.b * .62f, .92f));
            // slider: a thin track with a round thumb
            var track = new GUIStyle { fixedHeight = 16, border = new RectOffset(4, 4, 0, 0), margin = new RectOffset(4, 4, 7, 4) };
            track.normal.background = Round(16, 2, new Color(1, 1, 1, .16f), new Color(0, 0, 0, 0), 4);
            skin.horizontalSlider = track;
            var thumb = new GUIStyle { fixedWidth = 14, fixedHeight = 14, margin = new RectOffset(0, 0, 1, 0) };
            thumb.normal.background = Round(28, 13, Accent, new Color(1, 1, 1, .35f));
            thumb.hover.background = Round(28, 13, Color.Lerp(Accent, Color.white, .25f), new Color(1, 1, 1, .5f));
            thumb.active.background = thumb.hover.background;
            skin.horizontalSliderThumb = thumb;
            // thin scrollbar
            var vs = new GUIStyle { fixedWidth = 5, margin = new RectOffset(6, 0, 0, 0), border = new RectOffset(2, 2, 2, 2) };
            vs.normal.background = Round(8, 2.5f, new Color(1, 1, 1, .04f), new Color(0, 0, 0, 0));
            var vt = new GUIStyle { fixedWidth = 5, border = new RectOffset(2, 2, 2, 2) };
            vt.normal.background = Round(8, 2.5f, new Color(1, 1, 1, .22f), new Color(0, 0, 0, 0));
            skin.verticalScrollbar = vs; skin.verticalScrollbarThumb = vt;
            skin.verticalScrollbarUpButton = GUIStyle.none; skin.verticalScrollbarDownButton = GUIStyle.none;
            zone = new GUIStyle(label) { fontStyle = FontStyle.Bold, normal = { textColor = Accent } };
            insp = new GUIStyle(label) { fontSize = 12, padding = new RectOffset(0, 0, 2, 2) };
            rule = new GUIStyle { fixedHeight = 1, margin = new RectOffset(0, 0, 8, 2) };
            rule.normal.background = Round(4, 1, new Color(1, 1, 1, .08f), new Color(0, 0, 0, 0));
            linkLabel = new GUIStyle(label) { normal = { textColor = new Color(.62f, .90f, .92f) } };
            wrapSmall = new GUIStyle(label) { fontSize = 12, wordWrap = true };
            linkSmall = new GUIStyle(wrapSmall) { normal = { textColor = new Color(.62f, .90f, .92f) }, hover = { textColor = Color.white } };
            // the bottom bar's tabs: flat text that lights up teal underneath when open
            barTab = new GUIStyle(skin.button) { fontSize = 13, fontStyle = FontStyle.Bold, fixedHeight = 34 };
            barTab.normal.background = Round(24, 8, new Color(1, 1, 1, .0f), new Color(0, 0, 0, 0));
            barTab.normal.textColor = Quiet;
            barTab.hover.background = Round(24, 8, new Color(1, 1, 1, .08f), new Color(0, 0, 0, 0));
            barTab.onNormal.background = Round(24, 8, new Color(Accent.r * .55f, Accent.g * .55f, Accent.b * .55f, .85f), new Color(1, 1, 1, .16f));
            barTab.onHover.background = barTab.onNormal.background; barTab.onActive.background = barTab.onNormal.background;
            onBtn = new GUIStyle(skin.button);
            onBtn.normal = skin.button.onNormal; onBtn.hover = skin.button.onHover; onBtn.active = skin.button.onActive;
            CardStyles();
        }
        GUIStyle barTab, onBtn;
        GUIStyle title, value, rule, zone, insp, linkLabel, wrapSmall, linkSmall;



        void Section(string name)
        {
            GUILayout.Box(GUIContent.none, rule, GUILayout.ExpandWidth(true));
            GUILayout.Label(name.ToUpperInvariant(), head);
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

            // ---- status line along the top
            var cl = sim.Climate;
            float peakC = cl.temp - .0065f * sim.Relief;
            string spd = sim.paused ? "Paused" : SpeedText(sim.ActualSpeed) + (sim.ActualSpeed < sim.speed * .8f ? $" (asked {SpeedText(sim.speed)})" : "");
            string status = $"Year {cl.Year}, day {cl.DayOfYear}  ·  {cl.SeasonName}  ·  {F(cl.temp)}°F, peaks {F(peakC)}°F  ·  {cl.WeatherName}, wind {Mathf.RoundToInt(cl.windSpeed * 2.237f)} mph from the {Compass(-cl.windDir)}  ·  {spd}  ·  {Mathf.RoundToInt(fps)} fps";
            string pop = life ? life.Summary() : "";
            if (pop.Length > 0) status += "  ·  " + pop;
            float sw = label.CalcSize(new GUIContent(status)).x + 36;
            hud = new Rect(W / 2 - sw / 2, 12, sw, 32);
            GUI.Box(hud, GUIContent.none, box);
            GUI.Label(new Rect(hud.x + 18, hud.y + 6, hud.width - 36, 22), status, label);
            Notices(W, cl);

            Bar(W, H);
            if (tab != 0) Drawer(W, H);
            ViewsButton(W, H);
            if (viewsOpen) ViewsPanel(W, H);
            Inspector(W);
            MapKey(W, H);
            ProfileCards(W, H);
            if (timelineOpen) Timeline(W, H);
            Toasts(W, H);
            GUI.skin = oldSkin;
        }

        // ---------------------------------------------------------------- the bottom bar
        void Bar(float W, float H)
        {
            float bw = 720;
            bar = new Rect(W / 2 - bw / 2, H - BarH - 14, bw, BarH);
            GUI.Box(bar, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(bar.x + 14, bar.y + 13, bar.width - 28, 36));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(sim.paused ? "▶" : "❚❚", GUILayout.Width(40))) sim.paused = !sim.paused;
            GUILayout.Space(4);
            GUILayout.BeginVertical(GUILayout.Width(120));
            GUILayout.Space(2);
            float ls = GUILayout.HorizontalSlider(Mathf.Log(sim.speed, 400f), 0, 1);
            sim.speed = Mathf.Max(1, Mathf.Round(Mathf.Pow(400f, ls)));
            GUILayout.EndVertical();
            GUILayout.Label(SpeedText(sim.speed), value, GUILayout.Width(64));
            GUILayout.Space(10);
            string[] tabs = { "World", "Civilizations", "Saves" };
            for (int i = 0; i < 3; i++)
            {
                bool on = GUILayout.Toggle(tab == i + 1, tabs[i], barTab, GUILayout.Width(i == 1 ? 118 : 84));
                if (on && tab != i + 1) tab = i + 1; else if (!on && tab == i + 1) tab = 0;
            }
            GUILayout.Space(6);
            timelineOpen = GUILayout.Toggle(timelineOpen, "Timeline", barTab, GUILayout.Width(84));
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        Vector2 drawerScroll;
        void Drawer(float W, float H)
        {
            float dw = 600, dh = Mathf.Min(tab == 2 && civSub == 2 ? 640 : 560, H - BarSpace - 80);
            var r = new Rect(W / 2 - dw / 2, H - BarSpace - dh - 6, dw, dh);
            Cover(r);
            GUILayout.BeginArea(r, solid);
            GUILayout.BeginHorizontal();
            GUILayout.Label(tab == 1 ? "World" : tab == 2 ? "Civilizations" : "Saves", title);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", GUILayout.Width(30))) tab = 0;
            GUILayout.EndHorizontal();
            if (tab == 1) SubTabs(ref worldSub, "New world", "Shape the land", "Climate", "Time");
            if (tab == 2) SubTabs(ref civSub, "Overview", "Rankings", "Found one", "Settings");
            drawerScroll = GUILayout.BeginScrollView(drawerScroll, false, false, GUIStyle.none, skin.verticalScrollbar);
            if (tab == 1) WorldTab();
            else if (tab == 2) CivTab();
            else SavesTab();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void SubTabs(ref int sub, params string[] names)
        {
            GUILayout.BeginHorizontal();
            for (int i = 0; i < names.Length; i++) if (GUILayout.Toggle(sub == i, names[i], "Button")) { if (sub != i) drawerScroll = Vector2.zero; sub = i; }
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
        }

        // ---------------------------------------------------------------- world
        void WorldTab()
        {
            var cl = sim.Climate;
            if (worldSub == 0)
            {
                Section("Size");
                GUILayout.BeginHorizontal();
                foreach (var n in Sizes) if (GUILayout.Toggle(pendingSize == n, $"{n}²  ({n * 6 / 1000f:0.#} km)", "Button")) pendingSize = n;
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
        Texture2D viewsIcon;
        void ViewsButton(float W, float H)
        {
            var r = new Rect(W - 132, H - BarH - 14, 118, BarH);
            Cover(r);
            GUI.Box(r, GUIContent.none, box);
            if (!viewsIcon) viewsIcon = LayersIcon();
            if (GUI.Button(new Rect(r.x + 8, r.y + 8, r.width - 16, r.height - 16), GUIContent.none, viewsOpen ? onBtn : GUI.skin.button)) viewsOpen = !viewsOpen;
            GUI.DrawTexture(new Rect(r.x + 18, r.y + 16, 28, 28), viewsIcon);
            GUI.Label(new Rect(r.x + 52, r.y + 19, 60, 22), "Views", label);
        }

        static Texture2D LayersIcon()
        {
            const int S = 56;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave };
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + .5f) / S * 2 - 1, v = (y + .5f) / S * 2 - 1, a = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        float cy = .38f - k * .36f;
                        float d = Mathf.Abs(u) * .5f + Mathf.Abs(v - cy) * 1.25f - .42f;    // a flat diamond, one per layer
                        float edge = Mathf.Clamp01(1 - Mathf.Abs(d) * S * .35f);
                        float fill = k == 0 ? Mathf.Clamp01(-d * S * .35f) * .35f : 0;
                        a = Mathf.Max(a, Mathf.Max(edge, fill));
                    }
                    t.SetPixel(x, y, new Color(Accent.r, Accent.g, Accent.b, a));
                }
            t.Apply();
            return t;
        }

        void ViewsPanel(float W, float H)
        {
            float pw = 340, ph = Mathf.Min(civ && civ.visible ? 660 : 520, H - BarSpace - 70);
            var r = new Rect(W - pw - 14, H - BarSpace - ph - 6, pw, ph);
            Cover(r);
            GUILayout.BeginArea(r, solid);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Views", title);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", GUILayout.Width(30))) viewsOpen = false;
            GUILayout.EndHorizontal();
            viewsScroll = GUILayout.BeginScrollView(viewsScroll, false, false, GUIStyle.none, skin.verticalScrollbar);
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
            GUILayout.Label("Right drag turns the view, middle drag or WASD pans, the wheel zooms, P switches perspective. With Look, click a settlement, mine, bridge, tower or monument for its card.", small);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
        Vector2 viewsScroll;

        void ViewRow(string[] names, int[] ids)
        {
            GUILayout.BeginHorizontal();
            for (int j = 0; j < names.Length; j++) if (GUILayout.Toggle(mapView == ids[j], names[j], "Button")) mapView = ids[j];
            GUILayout.EndHorizontal();
        }

        // ---------------------------------------------------------------- notices and toasts
        bool chronicleOpen; Vector2 chronicleScroll;
        bool Covered(Rect r)
        {
            var mpos = Event.current.mousePosition;
            if (!r.Contains(mpos)) return false;
            foreach (var c in coverPrev) if (c.Contains(mpos)) return true;
            return false;
        }

        void Notices(float W, Climate cl)
        {
            float y = 50; int shown = 0;
            for (int k = cl.notices.Count - 1; k >= 0 && shown < 4; k--)
            {
                var n = cl.notices[k];
                float age = Time.unscaledTime - n.realTime;
                if (age > 22) break;
                string txt = n.hasPlace ? n.text + "   ›" : n.text;
                float ew = label.CalcSize(new GUIContent(txt)).x + 36;
                var er = new Rect(W / 2 - ew / 2, y, ew, 28);
                var c = GUI.color; GUI.color = new Color(1, 1, 1, Mathf.Clamp01((22 - age) / 3f) * (shown == 0 ? 1 : .85f));
                GUI.Box(er, GUIContent.none, box);
                GUI.Label(new Rect(er.x + 18, er.y + 4, er.width - 36, 22), txt, n.hasPlace ? linkLabel : label);
                // a panel drawn over the notice (a card, a profile, a drawer) gets the click, not the notice under it
                if (n.hasPlace && !Covered(er) && GUI.Button(er, GUIContent.none, GUIStyle.none) && orbit) orbit.FlyTo(n.cell);
                GUI.color = c;
                uiRects.Add(er); y += 32; shown++;
            }
            var cb = new Rect(W - 128, 12, 114, 30);
            if (GUI.Button(cb, chronicleOpen ? "Close chronicle" : "Chronicle")) { chronicleOpen = !chronicleOpen; if (chronicleOpen) picked = null; }
            uiRects.Add(cb);
            if (!chronicleOpen) return;
            var r = new Rect(W - 470 - (civ && civ.PanelRect.width > 0 ? 354 : 0), 48, 456, 520);
            Cover(r);
            GUILayout.BeginArea(r, solid);
            GUILayout.Label("CHRONICLE", head);
            chronicleScroll = GUILayout.BeginScrollView(chronicleScroll, false, false, GUIStyle.none, skin.verticalScrollbar);
            for (int k = cl.notices.Count - 1; k >= 0; k--)
            {
                var n = cl.notices[k];
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Y{n.year} d{n.day}", small, GUILayout.Width(62));
                if (n.hasPlace) { if (GUILayout.Button(n.text, linkSmall)) orbit?.FlyTo(n.cell); }
                else GUILayout.Label(n.text, wrapSmall);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void Toasts(float W, float H)
        {
            string msg = null;
            if (placing) msg = "Click the map where the new civilization arrives. Esc cancels.";
            else if (saves && Time.unscaledTime - saves.statusTime < (saves.Busy ? 999 : 5)) msg = saves.status;
            if (msg == null) return;
            float w = label.CalcSize(new GUIContent(msg)).x + 40;
            var r = new Rect(W / 2 - w / 2, H - BarSpace - 44, w, 32);
            GUI.Box(r, GUIContent.none, solid);
            GUI.Label(new Rect(r.x + 20, r.y + 6, w - 40, 22), msg, label);
        }


        static readonly string[] Materials = { "Bare rock", "Clay", "Gravel", "Sand", "Silt" };
        static readonly string[] Rocks = { "granite", "sandstone", "shale", "limestone" };
        static readonly string[] Ores = { "", "Flint nodules in the limestone", "A coal seam in the shale", "Rusty ironstone",
                                          "Green copper staining", "Dark tin-bearing veins", "Quartz veins glinting with gold" };

        // What is under the cursor, as an observer would see it.
        void Inspector(float W)
        {
            if (!hasHit || !sim.EcoAt(hit.x, hit.z, out var e, out var e2)) return;
            var lines = new System.Collections.Generic.List<string>();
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
            float h = 26 + lines.Count * 20;
            var r = new Rect(W - 400 - 14 - (viewsOpen ? 354 : 0), Screen.height / UiScale - h - BarSpace, 400, h);
            GUI.Box(r, GUIContent.none, box);
            for (int i = 0; i < lines.Count; i++) GUI.Label(new Rect(r.x + 16, r.y + 12 + i * 20, r.width - 32, 20), lines[i], i == 0 ? zone : insp);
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
