using UnityEngine;
using UnityEngine.InputSystem;

namespace Terrarium
{
    /// <summary>
    /// On-screen controls: world setup, time, weather, shaping tools and the hide-UI switch (H).
    /// The world runs on its own; everything here is optional.
    /// </summary>
    [RequireComponent(typeof(TerrariumSim))]
    public sealed partial class TerrariumUI : MonoBehaviour
    {
        public OrbitCamera orbit;
        public bool hidden;
        // map views: 0 natural, 1 geology (bedrock and ore, like a prospector's map), 2 soil pH, 3 soil fertility, 4 forest age, 5 tree type
        public int mapView, mapOre, waterView;   // mapOre picks out one ore in the geology view; waterView 1 flow, 2 temperature
        public bool showKey = true;              // the map key (K)
        public bool geologyView { get => mapView == 1; set => mapView = value ? 1 : mapView == 1 ? 0 : mapView; }

        enum Tool { Look, Sand, Clay, Gravel, Dig, Smooth, Water, Spring, Drain, Fire }
        static readonly string[] ToolNames = { "Look", "Sand", "Clay", "Gravel", "Dig", "Smooth", "Water", "Spring", "Drain", "Fire" };
        static readonly int[] Sizes = { 512, 1024, 2048 };

        TerrariumSim sim;
        PeopleWorld life;
        CivOverlay civ;
        Tool tool = Tool.Look;
        float brushSize = 9, strength = .5f, fps = 60;
        int pendingSize; Scenario pendingScenario;
        Rect panel, hud;
        Vector3 hit; bool hasHit;
        GUIStyle box, label, small, head;

        void OnEnable()
        {
            sim = GetComponent<TerrariumSim>();
            life = GetComponent<PeopleWorld>();
            if (!life) life = gameObject.AddComponent<PeopleWorld>();
            civ = GetComponent<CivOverlay>();
            if (!civ) civ = gameObject.AddComponent<CivOverlay>();
            pendingSize = sim.size; pendingScenario = sim.scenario;
            sim.Generated += () => brushSize = Mathf.Round(9 * Mathf.Sqrt(sim.N / 384f));
        }

        void Update()
        {
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime), .05f);
            var k = Keyboard.current; var m = Mouse.current;
            if (k != null)
            {
                if (k.hKey.wasPressedThisFrame) hidden = !hidden;
                if (k.gKey.wasPressedThisFrame) geologyView = !geologyView;
                if (k.kKey.wasPressedThisFrame) showKey = !showKey;
                if (k.spaceKey.wasPressedThisFrame) sim.paused = !sim.paused;
                if (k.leftBracketKey.wasPressedThisFrame) brushSize = Mathf.Max(2, brushSize * .85f);
                if (k.rightBracketKey.wasPressedThisFrame) brushSize = Mathf.Min(sim.N * .1f, brushSize * 1.18f);
                for (int i = 0; i < ToolNames.Length && i < 9; i++)
                    if (k[(Key)((int)Key.Digit1 + i)].wasPressedThisFrame) tool = (Tool)i;
                if (k.digit0Key.wasPressedThisFrame || k.escapeKey.wasPressedThisFrame) tool = Tool.Look;
            }

            float s = UiScale;
            Vector2 mp = m != null ? m.position.ReadValue() : Vector2.zero;
            Vector2 gp = new Vector2(mp.x, Screen.height - mp.y) / s;
            bool overUi = !hidden && (panel.Contains(gp) || hud.Contains(gp) || uiRects.Exists(r => r.Contains(gp)) || (civ && civ.PanelRect.Contains(gp)));
            if (orbit) orbit.blockMouse = overUi;
            if (!hidden) PickInput(m, mp, overUi);

            hasHit = false;
            var cam = orbit ? orbit.GetComponent<Camera>() : Camera.main;
            if (cam && m != null && !overUi && sim.Raycast(cam.ScreenPointToRay(mp), out hit))
            {
                hasHit = true;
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
            float half = sim.N * .5f;
            Shader.SetGlobalFloat("_TGeoView", mapView == 1 ? 1 : 0);
            Shader.SetGlobalFloat("_TMapView", mapView);
            Shader.SetGlobalFloat("_TMapOre", mapView == 1 ? mapOre : 0);
            Shader.SetGlobalFloat("_TWaterView", waterView);
            Shader.SetGlobalVector("_TBrush", hasHit && tool != Tool.Look && tool <= Tool.Water ? new Vector4(hit.x - half, hit.z - half, brushSize, 1) : Vector4.zero);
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
        }
        GUIStyle title, value, rule, zone, insp, linkLabel, wrapSmall, linkSmall;

        void Section(string name)
        {
            GUILayout.Box(GUIContent.none, rule, GUILayout.ExpandWidth(true));
            GUILayout.Label(name.ToUpperInvariant(), head);
        }

        void OnGUI()
        {
            if (hidden) return;
            Styles();
            var oldSkin = GUI.skin; GUI.skin = skin;
            float s = UiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1));
            float W = Screen.width / s;

            // ---- status bar: a slim pill along the top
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

            // ---- control panel (fits the window; scrolls if the window is short)
            panel = new Rect(14, 14, 288, Mathf.Min(PanelHeight, Screen.height / s - 28));
            GUILayout.BeginArea(panel, box);
            panelScroll = GUILayout.BeginScrollView(panelScroll, false, false, GUIStyle.none, skin.verticalScrollbar);
            GUILayout.Label("Terrarium", title);
            GUILayout.Label("Set the conditions and watch. H hides this panel.", small);

            Section("World");
            GUILayout.BeginHorizontal();
            foreach (var n in Sizes) if (GUILayout.Toggle(pendingSize == n, $"{n}²", "Button")) pendingSize = n;
            GUILayout.EndHorizontal();
            for (int i = 0; i < 4; i += 2)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < i + 2; j++)
                    if (GUILayout.Toggle(pendingScenario == (Scenario)j, WorldGen.Name((Scenario)j), "Button")) pendingScenario = (Scenario)j;
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Regenerate")) Regenerate(false);
            if (GUILayout.Button("New seed")) Regenerate(true);
            GUILayout.EndHorizontal();

            Section("Time");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(sim.paused ? "Play" : "Pause", GUILayout.Width(64))) sim.paused = !sim.paused;
            GUILayout.Space(6);
            // logarithmic: real time at the left, 400 times real time at the right
            float ls = GUILayout.HorizontalSlider(Mathf.Log(sim.speed, 400f), 0, 1);
            sim.speed = Mathf.Max(1, Mathf.Round(Mathf.Pow(400f, ls)));
            GUILayout.Label(SpeedText(sim.speed), value, GUILayout.Width(62));
            GUILayout.EndHorizontal();
            // landscape time: how many years of rock, soil and forest change pass per year of seasons
            GUILayout.BeginHorizontal();
            GUILayout.Label("Landscape", label, GUILayout.Width(96));
            float lt = GUILayout.HorizontalSlider(Mathf.Log(sim.landscapeTime, 2000f), 0, 1);
            sim.landscapeTime = Mathf.Max(1, Mathf.Round(Mathf.Pow(2000f, lt)));
            GUILayout.Label($"×{sim.landscapeTime:0}", value, GUILayout.Width(40));
            GUILayout.EndHorizontal();
            GUILayout.Label("Water runs in real time. Rock, soil and forests change this many years per year of seasons.", small);

            Section("Climate");
            cl.auto = GUILayout.Toggle(cl.auto, cl.auto ? "Seasonal weather on" : "Seasonal weather off", "Button");
            Slider("Climate", ref cl.meanTemp, -2, 22, $"{F(cl.meanTemp)}°F");
            Slider("Extra rain", ref sim.extraRain, 0, 1, $"{sim.extraRain * 100:0}%");
            Slider("Erosion", ref sim.erosion, 0, 3, $"{sim.erosion:0.0}×");
            Slider("Plant growth", ref sim.growth, 0, 3, $"{sim.growth:0.0}×");
            Slider("Uplift", ref sim.upliftMm, 0, 10, $"{sim.upliftMm:0.#} mm/yr");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Earthquake")) sim.Earthquake(6.2f + Random.value * .8f);
            var view = GetComponent<TerrariumView>();
            if (view) view.drawClouds = GUILayout.Toggle(view.drawClouds, "Clouds", "Button");
            GUILayout.EndHorizontal();

            Section("Life");
            if (life)
            {
                GUILayout.BeginHorizontal();
                life.people = GUILayout.Toggle(life.people, "People", "Button");
                life.wildlife = GUILayout.Toggle(life.wildlife, "Wildlife", "Button");
                GUILayout.EndHorizontal();
                float tc = life.tribeCount;
                Slider("Tribes", ref tc, 0, 8, $"{Mathf.RoundToInt(tc)}");
                life.tribeCount = Mathf.RoundToInt(tc);
                float fc = Mathf.Min(life.farmingTribes, life.tribeCount);
                Slider("Farmers", ref fc, 0, Mathf.Max(1, life.tribeCount), $"{Mathf.RoundToInt(fc)}");
                life.farmingTribes = Mathf.RoundToInt(fc);
                GUILayout.Label("Each tribe has its own temperament. Farmers live in villages and sow fields; foragers may learn from them. Applies when you regenerate.", small);
            }

            Section("Shape the land");
            int sel = GUILayout.SelectionGrid((int)tool, ToolNames, 4);
            tool = (Tool)sel;
            Slider("Brush size", ref brushSize, 2, Mathf.Max(20, sim.N * .1f), $"{brushSize * 6:0} m");
            Slider("Strength", ref strength, .05f, 1, $"{strength * 100:0}%");
            GUILayout.Label("Right drag turns, middle drag or WASD pans, wheel zooms, P switches perspective.", small);

            Section("View");
            GUILayout.Label("Land", label);
            ViewRow(new[] { "Natural", "Geology (G)", "Soil pH" }, new[] { 0, 1, 2 });
            ViewRow(new[] { "Fertility", "Forest age", "Tree type" }, new[] { 3, 4, 5 });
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
            GUILayout.Label("Water", label);
            GUILayout.BeginHorizontal();
            string[] wn = { "Natural", "Flow", "Temperature" };
            for (int j = 0; j < 3; j++) if (GUILayout.Toggle(waterView == j, wn[j], "Button")) waterView = j;
            GUILayout.EndHorizontal();
            GUILayout.Label("Peoples", label);
            if (civ)
            {
                GUILayout.BeginHorizontal();
                civ.visible = GUILayout.Toggle(civ.visible, "Peoples map (C)", "Button");
                showKey = GUILayout.Toggle(showKey, "Map key (K)", "Button");
                GUILayout.EndHorizontal();
                if (civ.visible)
                {
                    GUILayout.Label("Colour the land by", small);
                    GUILayout.BeginHorizontal();
                    string[] cb = { "People", "Faith", "Age", "None" };
                    for (int j = 0; j < 4; j++) if (GUILayout.Toggle(civ.colourBy == j, cb[j], "Button")) civ.colourBy = j;
                    GUILayout.EndHorizontal();
                    GUILayout.Label("Show", small);
                    GUILayout.BeginHorizontal();
                    civ.showNames = GUILayout.Toggle(civ.showNames, "Names", "Button");
                    civ.showRelations = GUILayout.Toggle(civ.showRelations, "Relations", "Button");
                    civ.showJourneys = GUILayout.Toggle(civ.showJourneys, "Journeys", "Button");
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    civ.showFinds = GUILayout.Toggle(civ.showFinds, "Ore & mines", "Button");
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
            else showKey = GUILayout.Toggle(showKey, "Map key (K)", "Button");
            GUILayout.Label("With the Look tool, click a settlement, mine, bridge, tower or monument to open its card.", small);
            if (GUILayout.Button("Hide UI (H)")) hidden = true;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            Inspector(W);
            MapKey(W, Screen.height / s);
            ProfileCards(W, Screen.height / s);
            GUI.skin = oldSkin;
        }

        // ---- notices: the latest news under the status bar; click one to fly there. "Chronicle" lists the rest.
        readonly System.Collections.Generic.List<Rect> uiRects = new System.Collections.Generic.List<Rect>();
        bool chronicleOpen; Vector2 chronicleScroll;
        void Notices(float W, Climate cl)
        {
            uiRects.Clear();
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
                if (n.hasPlace && GUI.Button(er, GUIContent.none, GUIStyle.none) && orbit) orbit.FlyTo(n.cell);
                GUI.color = c;
                uiRects.Add(er); y += 32; shown++;
            }
            // the chronicle: everything that has happened, newest first
            var cb = new Rect(W - 128, 12, 114, 30);
            if (GUI.Button(cb, chronicleOpen ? "Close chronicle" : "Chronicle")) { chronicleOpen = !chronicleOpen; if (chronicleOpen) picked = null; }
            uiRects.Add(cb);
            if (!chronicleOpen) return;
            var r = new Rect(W - 470 - (civ && civ.PanelRect.width > 0 ? 354 : 0), 48, 456, 520);
            uiRects.Add(r);
            GUILayout.BeginArea(r, box);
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

        const float PanelHeight = 1240;
        static string Compass(Vector2 d)
        {
            // map +x is east, +z (cells) is south on screen? Use the sun: it is in the south at noon, toward (-x, +z).
            var south = new Vector2(-.55f, .42f).normalized; var east = new Vector2(south.y, -south.x);
            float a = Mathf.Atan2(Vector2.Dot(d, east), -Vector2.Dot(d, south)) * Mathf.Rad2Deg;   // 0 = north, 90 = east
            string[] names = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };
            return names[((Mathf.RoundToInt(a / 45f) % 8) + 8) % 8];
        }
        Vector2 panelScroll;
        static int F(float celsius) => Mathf.RoundToInt(celsius * 9f / 5f + 32f);
        static string SpeedText(float x) => x < 1.5f ? "Real time" : x < 10 ? $"{x:0.#}x" : $"{x:0}x";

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
            var r = new Rect(W - 400 - 14, Screen.height / UiScale - h - 14, 400, h);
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

        void ViewRow(string[] names, int[] ids)
        {
            GUILayout.BeginHorizontal();
            for (int j = 0; j < names.Length; j++) if (GUILayout.Toggle(mapView == ids[j], names[j], "Button")) mapView = ids[j];
            GUILayout.EndHorizontal();
        }

        void Slider(string name, ref float v, float lo, float hi, string shown = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(name, label, GUILayout.Width(96));
            v = GUILayout.HorizontalSlider(v, lo, hi);
            GUILayout.Label(shown ?? "", value, GUILayout.Width(62));
            GUILayout.EndHorizontal();
        }

        void Regenerate(bool newSeed)
        {
            sim.size = pendingSize; sim.scenario = pendingScenario;
            if (newSeed) sim.seed = Random.Range(1, 999999);
            sim.Generate();
        }
    }
}
