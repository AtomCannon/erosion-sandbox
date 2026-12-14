using UnityEngine;
using UnityEngine.InputSystem;

namespace Terrarium
{
    /// <summary>
    /// On-screen controls: world setup, time, weather, shaping tools and the hide-UI switch (H).
    /// The world runs on its own; everything here is optional.
    /// </summary>
    [RequireComponent(typeof(TerrariumSim))]
    public sealed class TerrariumUI : MonoBehaviour
    {
        public OrbitCamera orbit;
        public bool hidden;
        public bool geologyView;   // colours the land by bedrock and ore bodies, like a prospector's map

        enum Tool { Look, Sand, Clay, Gravel, Dig, Smooth, Water, Spring, Drain }
        static readonly string[] ToolNames = { "Look", "Sand", "Clay", "Gravel", "Dig", "Smooth", "Water", "Spring", "Drain" };
        static readonly int[] Sizes = { 512, 1024, 2048 };

        TerrariumSim sim;
        Tool tool = Tool.Look;
        float brushSize = 9, strength = .5f, fps = 60;
        int pendingSize; Scenario pendingScenario;
        Rect panel, hud;
        Vector3 hit; bool hasHit;
        GUIStyle box, label, small, head;

        void OnEnable()
        {
            sim = GetComponent<TerrariumSim>();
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
            bool overUi = !hidden && (panel.Contains(gp) || hud.Contains(gp));
            if (orbit) orbit.blockMouse = overUi;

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
                if (m.leftButton.wasPressedThisFrame && (tool == Tool.Spring || tool == Tool.Drain))
                {
                    float rs = sim.N / 384f, rr = Mathf.Sqrt(rs);
                    if (!sim.RemoveSpringNear(hit.x, hit.z, 6 * rr))
                        sim.AddSpring(hit.x, hit.z, 5 * rr, (tool == Tool.Spring ? 30 : -30) * rs);
                }
            }
            float half = sim.N * .5f;
            Shader.SetGlobalFloat("_TGeoView", geologyView ? 1 : 0);
            Shader.SetGlobalVector("_TBrush", hasHit && tool != Tool.Look && tool <= Tool.Water ? new Vector4(hit.x - half, hit.z - half, brushSize, 1) : Vector4.zero);
        }

        float UiScale => Mathf.Max(1f, Screen.height / 1080f);

        void Styles()
        {
            if (box != null) return;
            var bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(.08f, .07f, .06f, .82f)); bg.Apply();
            box = new GUIStyle(GUI.skin.box) { normal = { background = bg }, padding = new RectOffset(12, 12, 10, 10) };
            label = new GUIStyle(GUI.skin.label) { fontSize = 14, normal = { textColor = new Color(.93f, .9f, .84f) } };
            small = new GUIStyle(label) { fontSize = 12, normal = { textColor = new Color(.72f, .69f, .64f) } };
            head = new GUIStyle(label) { fontSize = 15, fontStyle = FontStyle.Bold };
        }

        void OnGUI()
        {
            if (hidden) return;
            Styles();
            float s = UiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1));
            float W = Screen.width / s;

            // ---- status bar
            var cl = sim.Climate;
            float peakC = cl.temp - .0065f * sim.Relief;
            string spd = sim.paused ? "Paused" : SpeedText(sim.ActualSpeed) + (sim.ActualSpeed < sim.speed * .8f ? $" (asked {SpeedText(sim.speed)})" : "");
            string status = $"Year {cl.Year}   {cl.SeasonName}   {F(cl.temp)}°F (peaks {F(peakC)}°F)   {cl.WeatherName}   {spd}   {Mathf.RoundToInt(fps)} fps";
            hud = new Rect(W / 2 - 320, 10, 640, 34);
            GUI.Box(hud, GUIContent.none, box);
            GUI.Label(new Rect(hud.x + 14, hud.y + 7, hud.width - 28, 22), status, label);

            // ---- control panel
            // the panel fits the window; if the window is short it scrolls
            panel = new Rect(12, 12, 280, Mathf.Min(PanelHeight, Screen.height / s - 24));
            GUILayout.BeginArea(panel, box);
            panelScroll = GUILayout.BeginScrollView(panelScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            GUILayout.Label("Terrarium", head);
            GUILayout.Label("Set the conditions and watch. Press H to hide this.", small);

            GUILayout.Space(8);
            GUILayout.Label("World", head);
            GUILayout.BeginHorizontal();
            foreach (var n in Sizes) if (GUILayout.Toggle(pendingSize == n, $"{n}²", "Button")) pendingSize = n;
            GUILayout.EndHorizontal();
            for (int i = 0; i < 4; i++)
                if (GUILayout.Toggle(pendingScenario == (Scenario)i, WorldGen.Name((Scenario)i), "Button")) pendingScenario = (Scenario)i;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Regenerate")) Regenerate(false);
            if (GUILayout.Button("New seed")) Regenerate(true);
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.Label("Time", head);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(sim.paused ? "Play" : "Pause", GUILayout.Width(70))) sim.paused = !sim.paused;
            GUILayout.Label(SpeedText(sim.speed), label, GUILayout.Width(80));
            // logarithmic: real time at the left, 400 times real time at the right
            float ls = GUILayout.HorizontalSlider(Mathf.Log(sim.speed, 400f), 0, 1);
            sim.speed = Mathf.Max(1, Mathf.Round(Mathf.Pow(400f, ls)));
            GUILayout.EndHorizontal();
            cl.auto = GUILayout.Toggle(cl.auto, " Seasonal weather");
            Slider($"Climate {F(cl.meanTemp)}°F", ref cl.meanTemp, -2, 22);
            Slider("Extra rain", ref sim.extraRain, 0, 1);
            Slider("Erosion", ref sim.erosion, 0, 3);
            Slider("Plant growth", ref sim.growth, 0, 3);

            GUILayout.Space(8);
            GUILayout.Label("Shape the land (optional)", head);
            int sel = GUILayout.SelectionGrid((int)tool, ToolNames, 3);
            tool = (Tool)sel;
            Slider("Brush size", ref brushSize, 2, Mathf.Max(20, sim.N * .1f));
            Slider("Strength", ref strength, .05f, 1);
            GUILayout.Label("Right drag turns, middle drag or WASD pans, wheel zooms, P switches perspective.", small);
            GUILayout.Space(6);
            geologyView = GUILayout.Toggle(geologyView, geologyView ? "Geology view on (G)" : "Geology view (G)", "Button");
            if (GUILayout.Button("Hide UI (H)")) hidden = true;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            Inspector(W);
        }

        const float PanelHeight = 700;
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
            string rock = Rocks[Mathf.Clamp(Mathf.RoundToInt(e2.x), 0, 3)];
            lines.Add(mat == 0 ? $"Bare {rock}" : $"{Materials[mat]} over {rock} bedrock");
            lines.Add($"Elevation {(hit.y - sim.seaLevel) * 3.281f:#,0} ft above the sea" + (e.y > .05f ? $", water {e.y * 3.281f:0.#} ft deep" : ""));
            if (cover > .2f) lines.Add(sim.Climate.temp < 3 ? "Snow or ice cover" : "Ice");
            int ore = Mathf.RoundToInt(e2.y);
            if (ore > 0) lines.Add(Ores[Mathf.Clamp(ore, 0, 6)] + (e2.z > .5f ? " (rich)" : ""));
            if (e2.w > .01f) lines.Add("Specks of gold in the river gravel");
            if (e.y <= .05f)
            {
                var pl = sim.PlantsAt(hit.x, hit.z);
                float trees = pl.z + pl.w;
                if (trees > .45f) lines.Add((pl.z > pl.w * 2 ? "Broadleaf woodland" : pl.w > pl.z * 2 ? "Conifer forest" : "Mixed woodland") + (trees > .8f ? ", dense" : ""));
                else if (trees > .12f) lines.Add("Scattered " + (pl.z > pl.w ? "broadleaf trees" : "pines") + (pl.y > .3f ? " and scrub" : ""));
                else if (pl.y > .35f) lines.Add("Scrub and bushes");
                else if (pl.x > .4f) lines.Add(hit.y - sim.seaLevel > sim.Relief * .7f ? "Alpine meadow" : "Grassland");
                else if (pl.x > .1f) lines.Add("Thin grass");
            }
            float h = 22 + lines.Count * 20;
            var r = new Rect(12, Screen.height / UiScale - h - 12, 330, h);
            GUI.Box(r, GUIContent.none, box);
            for (int i = 0; i < lines.Count; i++) GUI.Label(new Rect(r.x + 12, r.y + 10 + i * 20, r.width - 24, 20), lines[i], i == 0 ? label : small);
        }

        void Slider(string name, ref float v, float lo, float hi)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(name, label, GUILayout.Width(100));
            v = GUILayout.HorizontalSlider(v, lo, hi);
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
