using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// The timeline (T): the yearly snapshots as a flat map you can scrub through, to see how the land and
    /// the civilizations changed. Land, elevation or change since the first year, with the civilizations'
    /// ground and settlements laid over it.
    /// </summary>
    public sealed partial class TerrariumUI
    {
        int timelineYear = -1;           // index into the snapshots; -1 follows the latest year
        int timelineMode;                // 0 land, 1 elevation, 2 change since the first year
        bool timelineCivs = true, timelineNames = true, timelinePlay;
        float timelinePlayAcc;
        Texture2D timelineTex; Color32[] timelinePx;
        int timelineDrawn = -999, timelineDrawnMode = -1, timelineDrawnCount = -1; bool timelineDrawnCivs;
        History timelineDrawnFrom;

        void Timeline(float W, float H)
        {
            float fa = Fade(1002, timelineOpen, .14f, .09f);
            if (fa <= 0) return;
            var oc = GUI.color; GUI.color = new Color(oc.r, oc.g, oc.b, oc.a * fa);
            bool oe = GUI.enabled; if (!timelineOpen) GUI.enabled = false;
            TimelineBody(W, H, fa);
            GUI.enabled = oe; GUI.color = oc;
        }

        void TimelineBody(float W, float H, float fa)
        {
            var hist = life ? life.History : null;
            float tw = 860, th = Mathf.Min(640, H - BarSpace - 110);
            var r = new Rect(Mathf.Round(W / 2 - tw / 2), Mathf.Round(H - BarSpace - th - 16 + 12 * (1 - fa)), tw, th);
            if (tab != 0) r.x = Mathf.Max(r.x, 84 + 540 + 16);   // keep clear of an open drawer
            if (timelineOpen) Cover(r);
            GUILayout.BeginArea(r, solid);
            GUILayout.BeginHorizontal();
            GUILayout.Label(Caps("Timeline"), title);
            GUILayout.FlexibleSpace();
            if (CloseButton()) timelineOpen = false;
            GUILayout.EndHorizontal();
            if (hist == null || hist.years.Count == 0)
            {
                GUILayout.Label("A snapshot of the world is taken at the start and then once a year. Come back after the first year.", small);
                GUILayout.EndArea();
                return;
            }
            int count = hist.years.Count;
            int idx = timelineYear < 0 || timelineYear >= count ? count - 1 : timelineYear;
            var snap = hist.years[idx];

            // the controls: year slider, step and play, map mode and layers
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("◀", GUILayout.Width(34)) && idx > 0) { idx--; timelinePlay = false; }
            if (GUILayout.Button(timelinePlay ? "❚❚" : "▶", GUILayout.Width(40))) { timelinePlay = !timelinePlay; if (timelinePlay && idx == count - 1) idx = 0; }
            if (GUILayout.Button("▶|", GUILayout.Width(40)) && idx < count - 1) { idx++; timelinePlay = false; }
            GUILayout.BeginVertical();
            GUILayout.Space(4);
            float fi = GUILayout.HorizontalSlider(idx, 0, Mathf.Max(1, count - 1));
            GUILayout.EndVertical();
            if (Mathf.RoundToInt(fi) != idx) { idx = Mathf.RoundToInt(fi); timelinePlay = false; }
            GUILayout.Label(YearName(hist.years[idx].year), value, GUILayout.Width(80));
            GUILayout.EndHorizontal();
            if (timelinePlay && Event.current.type == EventType.Repaint)
            {
                timelinePlayAcc += Time.unscaledDeltaTime;
                if (timelinePlayAcc > .45f) { timelinePlayAcc = 0; if (idx < count - 1) idx++; else timelinePlay = false; }
            }
            timelineYear = idx == count - 1 && !timelinePlay ? -1 : idx;
            snap = hist.years[idx];

            GUILayout.BeginHorizontal();
            string[] modes = { "Land", "Elevation", "Change since " + YearName(hist.years[0].year).ToLowerInvariant() };
            for (int i = 0; i < 3; i++) if (GUILayout.Toggle(timelineMode == i, modes[i], "Button")) timelineMode = i;
            GUILayout.Space(12);
            timelineCivs = GUILayout.Toggle(timelineCivs, "Civilizations", "Button");
            timelineNames = GUILayout.Toggle(timelineNames, "Names", "Button");
            GUILayout.EndHorizontal();

            // the map, and beside it the year in numbers
            float ms = Mathf.Min(th - 150, 520);
            GUILayout.BeginHorizontal();
            var mr = GUILayoutUtility.GetRect(ms, ms, GUILayout.Width(ms), GUILayout.Height(ms));
            if (idx != timelineDrawn || timelineMode != timelineDrawnMode || timelineCivs != timelineDrawnCivs || count != timelineDrawnCount || timelineDrawnFrom != hist)
            {
                DrawSnapshot(hist, idx);
                timelineDrawn = idx; timelineDrawnMode = timelineMode; timelineDrawnCivs = timelineCivs; timelineDrawnCount = count; timelineDrawnFrom = hist;
            }
            if (timelineTex) GUI.DrawTexture(mr, timelineTex);
            Outline(mr, new Color(1, 1, 1, .15f));
            if (timelineCivs) TimelinePlaces(snap, mr);
            GUILayout.Space(14);
            GUILayout.BeginVertical();
            GUILayout.Label(YearName(snap.year).ToUpperInvariant(), head);
            int ppl = 0, vill = 0; foreach (var c in snap.civs) ppl += c.people; foreach (var p in snap.places) if (p.village) vill++;
            GUILayout.Label($"{ppl} people in {Plural(snap.places.Count, "settlement", "settlements")} ({vill} villages)", wrapSmall);
            if (idx > 0)
            {
                var first = hist.years[0];
                float cut = 0, fill = 0; int n = snap.height.Length;
                if (first.height.Length == n)
                    for (int i = 0; i < n; i++) { float d = snap.Height(i) - first.Height(i); if (d < -.05f) cut -= d; else if (d > .05f) fill += d; }
                float cellArea = Mathf.Pow(sim.N * TerrariumSim.CellSize / snap.G, 2);
                GUILayout.Label($"Since {YearName(first.year).ToLowerInvariant()}: {cut * cellArea / 1e6f:0.0} million m³ of ground worn away, {fill * cellArea / 1e6f:0.0} million of sediment and ice laid down.", wrapSmall);
            }
            GUILayout.Label("CIVILIZATIONS", head);
            var civs = new List<SnapCiv>(snap.civs); civs.Sort((a, b) => b.people.CompareTo(a.people));
            foreach (var c in civs)
            {
                GUILayout.BeginHorizontal();
                var sr = GUILayoutUtility.GetRect(14, 18, GUILayout.Width(14)); Fill(new Rect(sr.x, sr.y + 4, 10, 10), c.color);
                int places = 0; foreach (var p in snap.places) if (p.civ == c.id) places++;
                GUILayout.Label($"{c.name}: {c.people} · {Plural(places, "settlement", "settlements")} · {c.era}", keySmall);
                GUILayout.EndHorizontal();
            }
            if (civs.Count == 0) GUILayout.Label("None.", small);
            GUILayout.FlexibleSpace();
            GUILayout.Label(timelineMode == 2 ? "Red: ground worn down. Blue: ground built up (sediment, spoil, slides). Grey: no change."
                          : timelineMode == 1 ? "Height above the sea, low green to high red and white." : "Water, woods, open ground and snow as they were that year.", small);
            GUILayout.Label($"{count} snapshots kept. The last 60 years are kept yearly, older ones every other year.", small);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        static string YearName(int y) => y <= 0 ? "The start" : $"Year {y}";

        void TimelinePlaces(YearSnapshot s, Rect mr)
        {
            float k = mr.width / sim.N;
            foreach (var p in s.places)
            {
                Color col = Color.white;
                foreach (var c in s.civs) if (c.id == p.civ) { col = c.color; break; }
                float px = mr.x + p.cell.x * k, py = mr.yMax - p.cell.y * k;
                if (!mr.Contains(new Vector2(px, py))) continue;
                float sz = Mathf.Clamp(3 + Mathf.Sqrt(p.people) * .7f, 4, 12);
                if (p.capital) Fill(new Rect(px - sz / 2 - 2, py - sz / 2 - 2, sz + 4, sz + 4), Color.white);
                Fill(new Rect(px - sz / 2 - 1, py - sz / 2 - 1, sz + 2, sz + 2), new Color(0, 0, 0, .8f));
                Fill(new Rect(px - sz / 2, py - sz / 2, sz, sz), p.village ? col : Color.Lerp(col, Color.white, .45f));
                if (timelineNames && (p.village || p.people >= 15))
                {
                    var c0 = GUI.color; GUI.color = new Color(0, 0, 0, .7f);
                    GUI.Label(new Rect(px + sz / 2 + 3, py - 8, 140, 16), p.name, keySmall);
                    GUI.color = c0;
                    GUI.Label(new Rect(px + sz / 2 + 2, py - 9, 140, 16), p.name, keySmall);
                }
            }
        }

        void DrawSnapshot(History hist, int idx)
        {
            var s = hist.years[idx]; int G = s.G, n = G * G;
            if (!timelineTex || timelineTex.width != G)
            {
                if (timelineTex) Destroy(timelineTex);
                timelineTex = new Texture2D(G, G, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                timelinePx = new Color32[n];
            }
            var first = hist.years[0];
            bool canDiff = first.height.Length == n;
            float sea = sim.seaLevel, relief = Mathf.Max(1, sim.Relief);
            float cellM = sim.N * TerrariumSim.CellSize / G;
            var civCol = new Dictionary<int, Color>();
            foreach (var c in s.civs) civCol[c.id + 1] = c.color;
            for (int y = 0; y < G; y++)
                for (int x = 0; x < G; x++)
                {
                    int i = x + y * G;
                    float h = s.Height(i);
                    // a hillshade from the northwest
                    float hx = s.Height(Mathf.Min(x + 1, G - 1) + y * G) - s.Height(Mathf.Max(x - 1, 0) + y * G);
                    float hy = s.Height(x + Mathf.Min(y + 1, G - 1) * G) - s.Height(x + Mathf.Max(y - 1, 0) * G);
                    var nrm = new Vector3(-hx / (2 * cellM), 1, -hy / (2 * cellM)).normalized;
                    float shade = .62f + .5f * Mathf.Max(0, Vector3.Dot(nrm, new Vector3(-.5f, .75f, .45f).normalized));
                    float wet = s.water[i] / 25f;
                    Color c;
                    if (timelineMode == 1)
                    {
                        float t = Mathf.Clamp01((h - sea) / relief) * 5; int j = Mathf.Min(4, (int)t);
                        c = Color.Lerp(RampStops[5][j], RampStops[5][j + 1], t - j).gamma;
                        float ci = ContourFt() / 3.281f;
                        if (Mathf.Repeat(h - sea, ci) < ci * .12f) c *= .7f;
                        c *= shade;
                        if (wet > .25f) c = Color.Lerp(new Color(.45f, .65f, .85f), new Color(.15f, .30f, .55f), Mathf.Clamp01(wet / 8));
                    }
                    else if (timelineMode == 2 && canDiff)
                    {
                        float d = h - first.Height(i);
                        var grey = new Color(.55f, .55f, .55f) * shade;
                        float a = Mathf.Clamp01(Mathf.Abs(d) / 4f);
                        c = Color.Lerp(grey, d < 0 ? new Color(.90f, .25f, .18f) : new Color(.20f, .45f, .95f), Mathf.Sqrt(a));
                        if (wet > .25f) c = Color.Lerp(c, new Color(.35f, .45f, .55f), .35f);
                    }
                    else
                    {
                        float t = Mathf.Clamp01((h - sea) / relief);
                        c = Color.Lerp(new Color(.55f, .63f, .38f), new Color(.62f, .56f, .45f), Mathf.SmoothStep(0, 1, t * 1.4f));
                        c = Color.Lerp(c, new Color(.60f, .60f, .60f), Mathf.SmoothStep(.6f, 1, t));
                        c = Color.Lerp(c, new Color(.22f, .38f, .20f), s.trees[i] / 255f * .85f);
                        c *= shade;
                        c = Color.Lerp(c, new Color(.95f, .96f, .98f), Mathf.SmoothStep(.3f, 1, s.snow[i] / 255f) * .7f);
                        if (wet > .25f) c = Color.Lerp(new Color(.35f, .62f, .70f), new Color(.10f, .30f, .45f), Mathf.Clamp01(wet / 8));
                    }
                    if (timelineCivs && s.owner != null && s.owner.Length == n && s.owner[i] > 0 && civCol.TryGetValue(s.owner[i], out var oc))
                    {
                        bool edge = false;
                        if (x > 0 && s.owner[i - 1] != s.owner[i] || x < G - 1 && s.owner[i + 1] != s.owner[i] || y > 0 && s.owner[i - G] != s.owner[i] || y < G - 1 && s.owner[i + G] != s.owner[i]) edge = true;
                        c = Color.Lerp(c, oc, edge ? .85f : .32f);
                    }
                    c.a = 1;
                    timelinePx[i] = c;
                }
            timelineTex.SetPixels32(timelinePx);
            timelineTex.Apply();
        }
    }
}
