using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Terrarium
{
    /// <summary>A people's emblem, drawn once: two colours, a division of the field and a sign that fits its faith.</summary>
    public static class Emblem
    {
        public static Texture2D Of(Tribe t)
        {
            var c = t.culture;
            if (c.flagTex) return c.flagTex;
            c.flagTex = Make(c, 96, 64);
            return c.flagTex;
        }

        static Texture2D Make(Culture c, int W, int H)
        {
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var px = new Color[W * H];
            Color A = c.flagA, B = c.flagB;
            // if the two colours are too alike the sign would vanish: push the second toward light or dark
            if (Mathf.Abs(Lum(A) - Lum(B)) < .25f) B = Lum(A) > .5f ? new Color(.12f, .12f, .14f) : new Color(.95f, .92f, .82f);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Color acc = Color.clear;
                    for (int s = 0; s < 4; s++)
                    {
                        float u = (x + .25f + .5f * (s & 1)) / W, v = (y + .25f + .5f * (s >> 1)) / H;
                        bool fieldA = Field(c.flagDivision, u, v);
                        var p = new Vector2((u - .5f) * W / H, v - .5f);
                        bool charge = Charge(c.flagCharge, p);
                        Color col = fieldA ? A : B;
                        if (charge) col = c.flagDivision == 0 ? B : fieldA ? B : A;
                        acc += col * .25f;
                    }
                    // a thin dark edge so the flag reads on any background
                    if (x == 0 || y == 0 || x == W - 1 || y == H - 1) acc = Color.Lerp(acc, Color.black, .6f);
                    acc.a = 1;
                    px[y * W + x] = acc;
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        static float Lum(Color c) => c.r * .3f + c.g * .59f + c.b * .11f;

        static bool Field(int div, float u, float v)
        {
            switch (div)
            {
                case 1: return u < .5f;                          // per pale
                case 2: return v > .5f;                          // per fess
                case 3: return u + (1 - v) < 1;                  // per bend
                case 4: return (u < .5f) ^ (v < .5f);            // quarterly
                case 5: return u > .1f && u < .9f && v > .14f && v < .86f;   // a border
                default: return true;
            }
        }

        static bool Charge(int k, Vector2 p)
        {
            float r = p.magnitude, a = Mathf.Atan2(p.y, p.x);
            switch (k)
            {
                case 0:   // the sun: a disc with rays
                    if (r < .15f) return true;
                    return r > .19f && r < .3f && Mathf.Abs(Mathf.Repeat(a * 8 / (2 * Mathf.PI), 1) - .5f) < .14f;
                case 1:   // a crescent moon
                    return r < .23f && Vector2.Distance(p, new Vector2(.09f, .05f)) > .19f;
                case 2:   // a tree
                    if (Mathf.Abs(p.x) < .035f && p.y > -.3f && p.y < -.12f) return true;
                    return p.y > -.16f && p.y < .3f && Mathf.Abs(p.x) < (.3f - p.y) * .55f;
                case 3:   // mountains
                    return p.y > -.22f && (p.y < .24f - 1.3f * Mathf.Abs(p.x + .06f) || p.y < .1f - 1.3f * Mathf.Abs(p.x - .22f));
                case 4:   // waves
                    if (Mathf.Abs(p.x) > .4f) return false;
                    for (int i = -1; i <= 1; i++) if (Mathf.Abs(p.y - i * .14f - .04f * Mathf.Sin(p.x * 18)) < .035f) return true;
                    return false;
                case 5:   // a star
                    return r < .11f + .17f * Mathf.Pow(Mathf.Max(0, Mathf.Cos(5 * (a - Mathf.PI / 2))), 2.5f);
                default:  // a bird in flight
                    if (Vector2.Distance(p, new Vector2(0, -.02f)) < .055f) return true;
                    return Mathf.Abs(p.x) < .38f && Mathf.Abs(p.y - (.08f - .45f * Mathf.Abs(p.x) + .6f * p.x * p.x)) < .045f;
            }
        }
    }

    /// <summary>
    /// Profiles: click a settlement, mine, bridge, tower or monument (Look tool) for its card; a people's
    /// "Profile" opens their full story: leader, looks, faith, customs, temperament, neighbours, a
    /// technology tree and their history. The map key explains whatever view is showing.
    /// </summary>
    public sealed partial class TerrariumUI
    {
        object picked; Band pickedBand;              // the card: a Band, Mine, Bridge, Tower or Building (monument)
        Tribe profile; int profileTab;
        Vector2 cardScroll, profileScroll, pressAt; bool pressed;
        Texture2D whiteTex; Texture2D[] ramps; Texture2D[] shapes;
        GUIStyle cardTitle, para, statK, statV, keySmall, nodeName, nodeState, tabStyle, solid;
        float keyH = 120;

        // ---------------------------------------------------------------- picking
        void PickInput(Mouse m, Vector2 mp, bool overUi)
        {
            if (m == null || tool != Tool.Look) { pressed = false; return; }
            if (m.leftButton.wasPressedThisFrame) { pressAt = mp; pressed = !overUi; }
            if (!m.leftButton.wasReleasedThisFrame || !pressed) return;
            pressed = false;
            if (overUi || (mp - pressAt).magnitude > 6 || !hasHit || !life || !life.Ready || life.Society == null) return;
            Pick(new Vector2(hit.x, hit.z));
            if (picked != null) cardScroll = Vector2.zero;
        }

        void Pick(Vector2 at)
        {
            var soc = life.Society;
            object best = null; Band owner = null; float bs = 1;
            void Try(object o, Band b, float d, float r) { if (d / r < bs) { bs = d / r; best = o; owner = b; } }
            // small things first: they sit inside or beside the villages
            foreach (var b in soc.AllBands)
            {
                foreach (var m in b.mines) Try(m, b, Vector2.Distance(m.cell, at), 10);
                foreach (var tw in b.towers) Try(tw, b, Vector2.Distance(tw.pos, at), 4);
                foreach (var bl in b.buildings) if (bl.type == BuildingType.Monument) Try(bl, b, Vector2.Distance(bl.pos, at), 5);
            }
            foreach (var br in soc.bridges) if (!br.gone) Try(br, br.band, Society.DistToSegment(at, br.a, br.b), 4);
            if (best == null)
                foreach (var b in soc.AllBands) Try(b, b, Vector2.Distance(b.camp, at), 45 + 2 * Mathf.Sqrt(b.Count));
            picked = best; pickedBand = owner;
        }

        void OpenProfile(Tribe t) { profile = t; profileTab = 0; profileScroll = Vector2.zero; }

        // ---------------------------------------------------------------- shared drawing
        void CardStyles()
        {
            if (cardTitle != null) return;
            ChromeStyles();
            cardTitle = new GUIStyle(title) { fontSize = 19, wordWrap = false };
            para = new GUIStyle(label) { fontSize = 12, wordWrap = true, padding = new RectOffset(0, 0, 2, 4), normal = { textColor = Ink } };
            statK = new GUIStyle(label) { fontSize = 12, normal = { textColor = Quiet } };
            statV = new GUIStyle(label) { fontSize = 12, normal = { textColor = Ink } };
            keySmall = new GUIStyle(label) { fontSize = 11, wordWrap = false, padding = new RectOffset(0, 0, 1, 1), normal = { textColor = Ink } };
            nodeName = new GUIStyle(label) { font = UiFont(2), fontSize = 11, alignment = TextAnchor.UpperCenter, wordWrap = false, padding = new RectOffset(0, 0, 0, 0) };
            nodeState = new GUIStyle(label) { fontSize = 10, alignment = TextAnchor.UpperCenter, wordWrap = false, padding = new RectOffset(0, 0, 0, 0), normal = { textColor = Quiet } };
            tabStyle = new GUIStyle(subTab) { font = UiFont(1), fontSize = 12 };
            // cards are read, not glanced at: the same smoked glass, a little denser
            solid = new GUIStyle(Glass(.84f)) { padding = new RectOffset(22, 18, 18, 14) };
        }

        void Fill(Rect r, Color c)
        {
            if (!whiteTex) { whiteTex = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave }; whiteTex.SetPixel(0, 0, Color.white); whiteTex.Apply(); }
            var o = GUI.color; GUI.color = new Color(c.r, c.g, c.b, c.a * o.a); GUI.DrawTexture(r, whiteTex); GUI.color = o;
        }

        void Stat(string k, string v)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(k, statK, GUILayout.Width(150));
            GUILayout.Label(v, statV);
            GUILayout.EndHorizontal();
        }

        void Para(string s) => GUILayout.Label(s, para);

        void Spark(List<int> v, Color c, float w, float h, string what)
        {
            var r = GUILayoutUtility.GetRect(w, h + 16);
            var area = new Rect(r.x, r.y + 14, r.width, h);
            Fill(area, new Color(1, 1, 1, .04f));
            if (v.Count < 2) { GUI.Label(new Rect(r.x, r.y, r.width, 16), what + ": not enough months yet", small); return; }
            int max = 1, min = int.MaxValue; foreach (int x in v) { max = Mathf.Max(max, x); min = Mathf.Min(min, x); }
            float bw = area.width / v.Count;
            for (int i = 0; i < v.Count; i++)
            {
                float bh = Mathf.Max(1, v[i] / (float)max * (h - 2));
                Fill(new Rect(area.x + i * bw, area.yMax - bh, Mathf.Max(1, bw - .4f), bh), c);
            }
            float years = v.Count / 12f;
            GUI.Label(new Rect(r.x, r.y - 2, r.width, 16), $"{what}, the last {(years >= 1.5f ? $"{years:0} years" : $"{v.Count} months")}: from {v[0]} to {v[v.Count - 1]} (low {min}, high {max})", keySmall);
        }

        bool Link(string s, GUIStyle st = null) => GUILayout.Button(s, st ?? linkSmall);

        void FlyTo(Vector2 cell, float zoom = 45) { if (orbit) orbit.FlyTo(cell, zoom); }

        static string Plural(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";
        static string YearOf(int day) => $"year {day / 365 + 1}";
        static string Lower1(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s.Substring(1);
        static string Upper1(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        // ---------------------------------------------------------------- the cards
        void ProfileCards(float W, float H)
        {
            if (!life || !life.Ready || life.Society == null) { picked = null; profile = null; return; }
            CardStyles();
            if (civ && civ.onProfile == null) civ.onProfile = OpenProfile;
            if (picked != null) DrawCard(W, H);
            if (profile != null) DrawProfile(W, H);
        }

        void DrawCard(float W, float H)
        {
            var obj = picked;
            var r = CardRect(W, H);
            // the card fits what it says, up to the room there is
            float want = Mathf.Min(r.height, cardBodyH + 34);
            if (Event.current.type == EventType.Repaint)
                cardH = cardH < 1 || cardFor != obj ? want : Mathf.Lerp(cardH, want, 1 - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, .1f) / .09f));
            cardFor = obj;
            r.height = Mathf.Round(Mathf.Clamp(cardH, 160, r.height));
            Cover(r);
            GUILayout.BeginArea(r, solid);
            if (CloseButton(new Rect(r.width - 40, 12, 26, 26))) picked = null;
            cardScroll = GUILayout.BeginScrollView(cardScroll, false, false, GUIStyle.none, skin.verticalScrollbar);
            GUILayout.BeginVertical();
            if (obj is Band b) BandCard(b);
            else if (obj is Mine m) MineCard(m);
            else if (obj is Bridge br) BridgeCard(br);
            else if (obj is Tower tw) TowerCard(tw, pickedBand);
            else if (obj is Building bl) MonumentCard(bl, pickedBand);
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint) cardBodyH = GUILayoutUtility.GetLastRect().height;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        // Cards sit on the right, under the day's conditions, left of the civilization cards when those show,
        // and clear of the layers panel and the map key below.
        float cardH, cardBodyH = 600; object cardFor;
        Rect CardRect(float W, float H)
        {
            float civW = civ && civ.PanelRect.width > 0 ? civ.PanelRect.width + 16 : 0;
            float x = W - 30 - civW - 440, top = 150;
            float bottom = civW > 0 ? H - BarSpace - 10 : KeyTop(H) - 14;
            return new Rect(x, top, 440, Mathf.Clamp(bottom - top, 260, 820));
        }

        void Header(Tribe t, string name, string sub)
        {
            var hr = GUILayoutUtility.GetRect(380, 44);
            if (t != null) GUI.DrawTexture(new Rect(hr.x, hr.y + 4, 54, 36), Emblem.Of(t));
            float x = t != null ? hr.x + 64 : hr.x;
            GUI.Label(new Rect(x, hr.y, hr.width - (x - hr.x) - 40, 24), name, cardTitle);
            GUI.Label(new Rect(x, hr.y + 24, hr.width - (x - hr.x), 18), sub, small);
        }

        void Buttons(Vector2 at, Tribe t, Band b = null)
        {
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Fly here")) FlyTo(at, 35);
            if (b != null && picked != b && GUILayout.Button(b.settled ? "The village" : "The camp")) { picked = b; cardScroll = Vector2.zero; }
            if (t != null && GUILayout.Button("The " + t.name + " ›")) OpenProfile(t);
            GUILayout.EndHorizontal();
        }

        void Happenings(string key, int max = 10)
        {
            var cl = sim.Climate; int n = 0;
            for (int k = cl.notices.Count - 1; k >= 0 && n < max; k--)
            {
                var no = cl.notices[k];
                if (!no.text.Contains(key)) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Y{no.year} d{no.day}", small, GUILayout.Width(62));
                if (no.hasPlace) { if (GUILayout.Button(no.text, linkSmall)) FlyTo(no.cell); }
                else GUILayout.Label(no.text, wrapSmall);
                GUILayout.EndHorizontal();
                n++;
            }
            if (n == 0) GUILayout.Label("Nothing told about it yet.", small);
        }

        void BandCard(Band b)
        {
            var soc = life.Society; var t = b.tribe;
            bool gone = !t.bands.Contains(b) || b.Count == 0;
            string kind = b.settled ? "Farming village" : b.moving ? "Forager band on the move" : "Forager camp";
            Header(t, b.name, gone ? $"Abandoned · once of the {t.name}" : $"{kind} of the {t.name} · {t.era}");
            Para(SettlementStory(b, gone));
            Section("Population");
            Spark(b.popHist, Color.Lerp(t.color, Color.white, .2f), 380, 54, "People");
            int kids = 0, elders = 0, workers = 0, away = 0, men = 0, women = 0;
            foreach (var p in b.People())
            {
                if (p.Child) kids++; else if (p.Elder) elders++;
                if (p.Worker) workers++; if (p.trip != null) away++;
                if (!p.Child) { if (p.female) women++; else men++; }
            }
            float need = 0; foreach (var p in b.People()) need += p.Need;
            Stat("People", $"{b.Count} in {Plural(b.households.Count, "family", "families")}");
            Stat("Adults", $"{men} men, {women} women; {workers} can work");
            Stat("Children, elders", $"{kids} children, {elders} elders");
            if (away > 0) Stat("Away on journeys", away.ToString());
            Section("Stores and land");
            Stat(b.settled ? "Grain and food" : "Food", need > 0 ? $"{b.food / need:0} days" : "-");
            Stat("Firewood", $"{b.wood:0} days");
            if (b.settled)
            {
                float ha = 0, sown = 0; foreach (var f in b.fields) { ha += f.Ha; if (f.stage == FieldStage.Growing || f.stage == FieldStage.Ripe) sown += f.Ha; }
                Stat("Fields", $"{b.fields.Count} plots, {ha * 2.471f:0.#} acres ({sown * 2.471f:0.#} under crop)");
                var counts = new Dictionary<string, int>();
                foreach (var bl in b.buildings)
                {
                    if (!bl.built) continue;
                    string nm = bl.type == BuildingType.Monument ? Society.MonumentNames[Mathf.Clamp(bl.sub, 0, 3)] : bl.type switch
                    {
                        BuildingType.Longhouse => "longhouse", BuildingType.Granary => "granary", BuildingType.MineHead => "mine head",
                        BuildingType.Kiln => "kiln", BuildingType.Smithy => "smithy", BuildingType.Boatyard => "boatyard", _ => "market"
                    };
                    counts.TryGetValue(nm, out int c); counts[nm] = c + 1;
                }
                var parts = new List<string>(); foreach (var kv in counts) parts.Add(kv.Value == 1 ? kv.Key : $"{kv.Value} {kv.Key}s");
                if (parts.Count > 0) Stat("Buildings", string.Join(", ", parts));
                if (b.projects.Count > 0) Stat("Working on", b.projects[0].what + (b.projects.Count > 1 ? $" (+{b.projects.Count - 1} more)" : ""));
            }
            string stores = PeopleWorld.Stores(b);
            if (stores.Length > 0) Stat("Goods", stores.Substring("Stores: ".Length));
            int mines = 0; foreach (var m in b.mines) if (!m.done) mines++;
            int bridges = 0; foreach (var br in soc.bridges) if (br.band == b && !br.gone) bridges++;
            int roadCells = 0; foreach (int ri in soc.roads) if ((soc.st.Pos(ri) - b.camp).magnitude < 340) roadCells++;
            if (roadCells > 0) Stat("Roads", $"{roadCells * TerrariumSim.CellSize * 3.281f / 5280f:0.0} miles of made road within a mile and a quarter");
            if (Society.Craft(b.tribe) > 0) Stat("Boats", Upper1(Society.CraftNames[Society.Craft(b.tribe)]));
            if (mines > 0 || bridges > 0) Stat("Works", (mines > 0 ? Plural(mines, "mine", "mines") : "") + (mines > 0 && bridges > 0 ? ", " : "") + (bridges > 0 ? Plural(bridges, "bridge", "bridges") : ""));
            if (b.settled)
            {
                Section("Defence and health");
                var wl = b.WallLevel;
                Stat("Wall", wl == WallKind.None ? "none" : wl == WallKind.Bank ? "ditch and bank" : wl == WallKind.Palisade ? "timber palisade" : "stone wall");
                Stat("Towers", b.towers.Count == 0 ? "none" : $"{b.towers.Count} ({b.towers.FindAll(x => x.stone).Count} of stone)");
                Stat("Raids suffered", b.raidsSuffered == 0 ? "none" : $"{b.raidsSuffered}, lost {b.raidsLost}");
                Stat("Fever", b.sickDays > 0 ? $"going round, {b.feverDead} dead" : b.immuneUntil > soc.Today ? "recovering" : "none");
            }
            Section("Happenings");
            Happenings(b.name);
            Buttons(b.camp, t);
        }

        string SettlementStory(Band b, bool gone)
        {
            var land = life.Land; var soc = life.Society; var t = b.tribe;
            int i = land.Index(b.camp);
            var sb = new StringBuilder();
            string kind = b.settled ? "a farming village" : b.moving ? "a band of foragers on the move" : "a camp of foragers";
            string since = b.founded <= 1 ? "here since the people first came into the valley" : $"founded in {YearOf(b.founded)}";
            sb.Append(gone ? $"{b.name} was {kind} of the {t.name}. No one lives there now. " : $"{b.name} is {kind} of the {t.name}, {since}. ");
            string water = land.waterDist[i] < 1.5f ? "at the water's edge" : land.waterDist[i] < 4 ? "near water" : "well away from open water";
            string ground = land.slope[i] > .3f ? "on a steep hillside" : land.slope[i] > .12f ? "on sloping ground" : "on level ground";
            string trees = land.conifer[i] + land.broad[i] > .5f ? ", among the trees" : land.grass[i] > .4f ? ", in open grassland" : "";
            sb.Append($"It lies {ground} {water}{trees}, {(land.height[i] - sim.seaLevel) * 3.281f:#,0} ft above the sea. ");
            if (gone) return sb.ToString();
            int kids = 0, elders = 0; foreach (var p in b.People()) { if (p.Child) kids++; else if (p.Elder) elders++; }
            sb.Append($"{b.Count} people live here in {Plural(b.households.Count, "family", "families")}, with {Plural(kids, "child", "children")} and {Plural(elders, "elder", "elders")}. ");
            var c = t.culture;
            if (c.leader != null && c.leader.home != null && b.households.Contains(c.leader.home)) sb.Append($"{c.leader.name}, {c.title} of the {t.name}, lives here. ");
            float need = 0; foreach (var p in b.People()) need += p.Need;
            float days = need > 0 ? b.food / need : 0;
            sb.Append(days > 300 ? $"Its stores are full, about {days:0} days of food. " : days > 90 ? $"It has food for about {days:0} days. " : days > 20 ? $"Food is getting short: about {days:0} days left. " : "They are close to hunger. ");
            if (b.settled)
            {
                float ha = 0; foreach (var f in b.fields) ha += f.Ha;
                if (b.fields.Count > 0) sb.Append($"Around it lie {Plural(b.fields.Count, "field", "fields")}, {ha * 2.471f:0} acres in all. ");
                var wl = b.WallLevel;
                if (wl != WallKind.None || b.towers.Count > 0)
                    sb.Append($"It is guarded by {(wl == WallKind.Stone ? "a stone wall" : wl == WallKind.Palisade ? "a timber palisade" : wl == WallKind.Bank ? "a ditch and bank" : "no wall")}" + (b.towers.Count > 0 ? $" and {Plural(b.towers.Count, "watchtower", "watchtowers")}" : "") + ". ");
                if (b.raidsSuffered > 0) sb.Append($"It has been raided {Plural(b.raidsSuffered, "time", "times")}. ");
                var works = new List<string>();
                foreach (var bl in b.buildings)
                {
                    if (!bl.built) continue;
                    if (bl.type == BuildingType.Kiln) works.Add("a potter's kiln");
                    else if (bl.type == BuildingType.Smithy) works.Add("a smithy");
                    else if (bl.type == BuildingType.Market) works.Add("a market");
                    else if (bl.type == BuildingType.Monument) works.Add($"a {Society.MonumentNames[Mathf.Clamp(bl.sub, 0, 3)]}" + (bl.material != null ? $" with an image of {bl.material}" : ""));
                }
                if (works.Count > 0) sb.Append("It has " + Join(works) + ". ");
            }
            if (b.sickDays > 0) sb.Append($"A fever is going round{(b.feverDead > 0 ? $" and has killed {b.feverDead}" : "")}. ");
            var h = b.popHist;
            if (h.Count >= 13)
            {
                int d = h[h.Count - 1] - h[h.Count - 13];
                sb.Append(d > 2 ? $"It has grown by {d} in the last year." : d < -2 ? $"It has lost {-d} people in the last year." : "Its numbers have held steady this past year.");
            }
            return sb.ToString();
        }

        static string Join(List<string> s) => s.Count == 0 ? "" : s.Count == 1 ? s[0] : string.Join(", ", s.GetRange(0, s.Count - 1)) + " and " + s[s.Count - 1];

        void MineCard(Mine m)
        {
            var b = m.band; var t = b.tribe;
            string what = m.ore == 1 ? "Flint pit" : Upper1(Society.OreNames[m.ore]) + " mine";
            Header(t, what, $"Worked by {b.name}, of the {t.name}");
            string state = m.done ? (m.wetDays > 5 ? "flooded and left" : "worked out and left") : m.wetDays > 0 ? "being worked, with water seeping in" : "being worked";
            Para($"A {(m.ore == 1 ? "pit" : "mine")} near {Names.Place(life.Land, m.block).ToLowerInvariant()}, cut {m.depth * 3.281f:0} ft into the rock. It is {state}. " +
                 $"So far it has given {m.mined:0} loads of {Society.OreNames[m.ore]}. " +
                 (m.find != null ? $"Its diggers think the {(m.ore == 6 ? "vein" : "ore")} is {(m.find.rich > .7f ? "rich" : m.find.rich > .4f ? "fair" : "poor")}." : ""));
            Stat("Depth", $"{m.depth * 3.281f:0} ft");
            Stat("Loads won", $"{m.mined:0}");
            Stat("State", Upper1(state));
            if (m.find != null) Stat("Found", YearOf(m.find.day));
            Section("Happenings");
            Happenings(Society.OreNames[m.ore] == "flint" ? "flint pit" : Society.OreNames[m.ore] + " mine", 6);
            Buttons(m.cell, t, b);
        }

        void BridgeCard(Bridge br)
        {
            var b = br.band; var t = b.tribe;
            float ft = Vector2.Distance(br.a, br.b) * TerrariumSim.CellSize * 3.281f;
            int users = 0; foreach (var p in b.People()) if (p.via == br) users++;
            Header(t, $"{(br.stone ? "Stone" : "Timber")} bridge", $"Built by {b.name}, of the {t.name}");
            Para($"A {(br.stone ? "stone" : "timber")} bridge {ft:0} ft long over the river near {Names.Place(life.Land, life.Land.Index(br.Mid)).ToLowerInvariant()}. " +
                 (users > 0 ? $"{Plural(users, "person", "people")} of {b.name} cross it on their way to work. " : "") +
                 (br.floodDays > 0 ? "The flood is over its piers right now." : br.stone ? "Stone stands up to most floods." : "A big flood could carry it away."));
            Stat("Span", $"{ft:0} ft");
            Stat("Built of", br.stone ? "stone" : "timber");
            Stat("Crossing it today", users.ToString());
            Buttons(br.Mid, t, b);
        }

        void TowerCard(Tower tw, Band b)
        {
            var t = b?.tribe;
            Header(t, $"{(tw.stone ? "Stone" : "Timber")} watchtower", b != null ? $"Guards {b.name}, of the {t.name}" : "");
            Para($"A {(tw.stone ? "stone" : "timber")} tower raised where it can see the most approaches to the village that no other tower watches. It overlooks about {tw.sees * 100:0}% of the ways in.");
            Stat("Built of", tw.stone ? "stone" : "timber");
            Stat("Approaches seen", $"{tw.sees * 100:0}%");
            Buttons(tw.pos, t, b);
        }

        void MonumentCard(Building bl, Band b)
        {
            var t = b?.tribe; int k = Mathf.Clamp(bl.sub, 0, Society.MonumentNames.Length - 1);
            string name = Society.MonumentNames[k];
            Header(t, Upper1(name), b != null ? $"Of {b.name}, of the {t.name}" : "");
            string faith = t != null ? Society.FaithNames[(int)t.culture.faith] : "their gods";
            string[] purposes =
            {
                "where the honoured dead are laid under a long earth mound",
                "a ring of standing stones where the people gather at the turning of the year",
                "a timber shrine where offerings are left",
                "a stone temple, the work of many years",
                "where the dead are burned on pyres and their ashes given to the wind",
                "stones set in the shape of a boat, around graves, for the dead to sail on",
                "a long row of standing stones that points to where the sun rises at midsummer, with the dead buried at its foot",
                "a raised timber platform where the dead are laid out under the open sky"
            };
            string purpose = purposes[k];
            Para($"A {name} to {faith}: {purpose}." + (bl.material != null ? $" Inside stands an image made of {bl.material}." : "") + (bl.built ? "" : " It is still being raised."));
            Stat("Kind", Upper1(name));
            if (bl.material != null) Stat("Image", bl.material);
            Stat("State", bl.built ? "finished" : "being built");
            if (t != null) Stat("God", $"{t.culture.god}, of {faith}");
            Buttons(bl.pos, t, b);
        }

        // ---------------------------------------------------------------- a people's profile
        static readonly string[] TraitNames = { "Aggression", "Caution", "Industry", "Trade", "Curiosity", "Tradition", "Seafaring", "Cohesion" };
        static string TraitWord(int k, float v)
        {
            string[,] w =
            {
                { "peaceable", "proud", "warlike" }, { "bold", "watchful", "cautious" }, { "easy-going", "steady", "hard-working" },
                { "keep to themselves", "open to trade", "keen traders" }, { "set in their ways", "practical", "curious" },
                { "ready to change", "respect custom", "bound by custom" }, { "wary of deep water", "fish from the shore", "at home on the water" },
                { "spread out", "close-knit", "one great town" }
            };
            return w[k, v < .38f ? 0 : v < .66f ? 1 : 2];
        }

        void DrawProfile(float W, float H)
        {
            var t = profile;
            // beside the card when one is open, else in the middle; clear of the peoples' cards on the right
            float left = tab != 0 ? 84 + 540 + 16 : 84;
            float right = picked != null ? CardRect(W, H).x - 16 : W - 30 - (civ && civ.PanelRect.width > 0 ? civ.PanelRect.width + 16 : 0);
            float w = Mathf.Clamp(right - left, 560, 840), h = Mathf.Min(820, H - 96 - BarSpace - 10);
            var r = new Rect(Mathf.Round(right - left >= w ? (left + right) / 2 - w / 2 : right - w), 96, w, h);
            Cover(r);
            GUILayout.BeginArea(r, solid);
            if (CloseButton(new Rect(r.width - 40, 12, 26, 26))) profile = null;
            Header(t, "The " + t.name, $"{t.era} · {t.Count} people · {Villages(t)} villages, {t.bands.Count - Villages(t)} camps" + (t.bands.Count == 0 ? " · gone from the valley" : ""));
            GUILayout.BeginHorizontal();
            string[] tabs = { "Overview", "Technology", "History", "Settlements" };
            for (int i = 0; i < tabs.Length; i++) if (GUILayout.Toggle(profileTab == i, tabs[i], tabStyle)) { if (profileTab != i) profileScroll = Vector2.zero; profileTab = i; }
            GUILayout.EndHorizontal();
            profileScroll = GUILayout.BeginScrollView(profileScroll, false, false, GUIStyle.none, skin.verticalScrollbar);
            if (profileTab == 0) ProfileOverview(t, w - 60);
            else if (profileTab == 1) TechTree(t, w - 60);
            else if (profileTab == 2) ProfileHistory(t);
            else ProfileSettlements(t);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        static int Villages(Tribe t) { int v = 0; foreach (var b in t.bands) if (b.settled) v++; return v; }

        string CivStory(Tribe t)
        {
            var soc = life.Society; var c = t.culture;
            var sb = new StringBuilder();
            int v = Villages(t), camps = t.bands.Count - v;
            var words = new List<string>();
            foreach (int k in new[] { 0, 2, 3, 1 }) words.Add(TraitWord(k, t.traits[k]));
            sb.Append($"The {t.name} are a people of {t.Count}");
            sb.Append(v > 0 && camps > 0 ? $" living in {Plural(v, "village", "villages")} and {Plural(camps, "camp", "camps")}. " : v > 0 ? $" living in {Plural(v, "village", "villages")}. " : camps > 0 ? $" who move between {Plural(camps, "camp", "camps")} with the seasons. " : ". ");
            sb.Append($"Their neighbours would call them {words[0]} and {words[1]}; in dealings with strangers they {(t.T(Trait.Trade) >= .66f ? "are keen traders" : t.T(Trait.Trade) >= .38f ? "are open to trade" : "keep to themselves")}, and they are {words[3]}. ");
            sb.Append(t.farming ? "They live by their fields and granaries, " : "They live by hunting, fishing and gathering, ");
            var known = new List<string>(); for (int bit = 1; bit <= (int)Tech.Boats; bit <<= 1) if (((int)t.techs & bit) != 0) known.Add(Society.TechName((Tech)bit));
            sb.Append(known.Count > 0 ? $"and they know {Join(known)}. " : "with tools of stone, bone and wood. ");
            if (c.leader != null) sb.Append($"They are led by {c.leader.name}, their {c.title}, {Mathf.FloorToInt(c.leader.age)} years old, who has led them since {YearOf(c.leaderSince)}. ");
            sb.Append($"They worship {Society.FaithNames[(int)c.faith]}, whose name they say is {c.god}, and they are {DevotionWord(c.devotion)}. ");
            var war = new List<string>(); var friends = new List<string>(); var trade = new List<string>();
            foreach (var o in soc.tribes)
            {
                if (o == t) continue; var rel = soc.Rel(t, o);
                if (rel.war) war.Add("the " + o.name); else if (rel.Stance == Stance.Allied || rel.Stance == Stance.Friendly) friends.Add("the " + o.name);
                if (rel.trading) trade.Add("the " + o.name);
            }
            if (war.Count > 0) sb.Append($"They are at war with {Join(war)}. ");
            if (friends.Count > 0) sb.Append($"They count {Join(friends)} as friends. ");
            if (trade.Count > 0) sb.Append($"They trade with {Join(trade)}. ");
            var h = t.popHist;
            if (h.Count >= 13)
            {
                int d = h[h.Count - 1] - h[h.Count - 13];
                sb.Append(d > 3 ? $"Their numbers are growing: {d} more than a year ago." : d < -3 ? $"Their numbers are falling: {-d} fewer than a year ago." : "Their numbers have held steady this past year.");
            }
            return sb.ToString();
        }

        static string DevotionWord(float d) => d > .8f ? "deeply devout" : d > .6f ? "devout" : d > .4f ? "faithful in the usual way" : d > .2f ? "lukewarm in their faith" : "hardly religious at all";

        void ProfileOverview(Tribe t, float w)
        {
            var soc = life.Society; var c = t.culture;
            Section("Who they are");
            Para(CivStory(t));
            Section("Leader");
            if (c.leader != null)
                Para($"{c.leader.name}, {c.title} of the {t.name}. {(c.leader.female ? "She" : "He")} is {Mathf.FloorToInt(c.leader.age)} years old and has led since {YearOf(c.leaderSince)}" +
                     (c.leader.home != null ? $", living at {BandOf(t, c.leader)}" : "") + ".");
            else GUILayout.Label("No one leads them now.", small);
            Section("Appearance");
            Para($"They wear {c.dress}. Most wear {c.hair}, and they adorn themselves with {c.adorn}.");
            Section("Faith and customs");
            Para($"They worship {Society.FaithNames[(int)c.faith]}, and call their god {c.god}. They are {DevotionWord(c.devotion)} (devotion {c.devotion * 100:0} of 100)." +
                 (c.monuments > 0 ? $" They have raised {Plural(c.monuments, "monument", "monuments")}." : " They have raised no monuments yet."));
            foreach (var cu in c.customs) GUILayout.Label("•  " + Upper1(cu) + ".", para);
            Section("Temperament");
            for (int k = 0; k < t.traits.Length && k < TraitNames.Length; k++)
            {
                var row = GUILayoutUtility.GetRect(w, 20);
                GUI.Label(new Rect(row.x, row.y, 110, 20), TraitNames[k], statK);
                var bar = new Rect(row.x + 112, row.y + 8, 180, 6);
                Fill(bar, new Color(1, 1, 1, .1f)); Fill(new Rect(bar.x, bar.y, bar.width * t.traits[k], bar.height), Color.Lerp(t.color, Color.white, .25f));
                GUI.Label(new Rect(row.x + 300, row.y, 40, 20), $"{t.traits[k] * 100:0}", statV);
                GUI.Label(new Rect(row.x + 340, row.y, w - 340, 20), TraitWord(k, t.traits[k]), statK);
            }
            Section("Neighbours");
            foreach (var o in soc.tribes)
            {
                if (o == t) continue;
                var rel = soc.Rel(t, o);
                GUILayout.BeginHorizontal();
                var er = GUILayoutUtility.GetRect(30, 20, GUILayout.Width(30)); GUI.DrawTexture(new Rect(er.x, er.y + 1, 27, 18), Emblem.Of(o));
                if (GUILayout.Button("The " + o.name, linkSmall, GUILayout.Width(150))) OpenProfile(o);
                string st = !rel.met ? "not yet met" : (rel.war ? $"at war since {YearOf(rel.warSince)}, {rel.dead} dead" : rel.Stance.ToString().ToLowerInvariant()) +
                            $", standing {(rel.standing >= 0 ? "+" : "")}{rel.standing * 100:0}" + (rel.trading ? ", trading" : "");
                GUILayout.Label(st, statV);
                GUILayout.EndHorizontal();
                if (rel.met && !string.IsNullOrEmpty(rel.last)) GUILayout.Label("     " + rel.last, small);
            }
            Section("Numbers");
            Spark(t.popHist, Color.Lerp(t.color, Color.white, .2f), w, 60, "People");
            float food = 0, need = 0; var g = new float[Society.GoodCount];
            foreach (var b in t.bands) { food += b.food; foreach (var p in b.People()) need += p.Need; for (int k = 0; k < g.Length; k++) g[k] += b.goods[k]; }
            Stat("Food in store", need > 0 ? $"{food / need:0} days for everyone" : "-");
            Stat("Metal", $"{g[(int)Good.Copper]:0} copper, {g[(int)Good.Bronze]:0} bronze, {g[(int)Good.Iron]:0} iron, {g[(int)Good.Gold]:0.#} gold");
            Stat("Metal tools", $"{g[(int)Good.CopperTools] + g[(int)Good.BronzeTools] + g[(int)Good.IronTools]:0}");
            int finds = 0, mines = 0; foreach (var f in t.finds.Values) if (f.state == FindState.Confirmed || f.placer) finds++;
            foreach (var b in t.bands) foreach (var m in b.mines) if (!m.done) mines++;
            Stat("Ore finds, mines", $"{finds}, {mines}");
        }

        static string BandOf(Tribe t, Person p) { foreach (var b in t.bands) if (b.households.Contains(p.home)) return b.name; return "?"; }

        // ---------------------------------------------------------------- technology tree
        struct TechNode { public string name; public Tech tech; public int col, row; public int[] parents; public string needs; }
        static readonly TechNode[] Nodes =
        {
            new TechNode { name = "Foraging", col = 0, row = 1, parents = new int[0], needs = "every people starts here: hunting, fishing, gathering, stone tools" },
            new TechNode { name = "Farming", col = 1, row = 0, parents = new[] { 0 }, needs = "learned from a farming people nearby, by trade or by watching their fields" },
            new TechNode { name = "Boats", tech = Tech.Boats, col = 1, row = 2, parents = new[] { 0 }, needs = "a camp by open water and a people at home on the water (seafaring over 40)" },
            new TechNode { name = "Pottery", tech = Tech.Pottery, col = 2, row = 0, parents = new[] { 1 }, needs = "a settled village with clay nearby" },
            new TechNode { name = "Mining", tech = Tech.Mining, col = 2, row = 1, parents = new[] { 1 }, needs = "a village and a find of metal ore" },
            new TechNode { name = "Charcoal", tech = Tech.Charcoal, col = 3, row = 0, parents = new[] { 3 }, needs = "pottery and a village" },
            new TechNode { name = "Copper", tech = Tech.Copper, col = 4, row = 1, parents = new[] { 5, 4 }, needs = "pottery, charcoal and copper ore in store" },
            new TechNode { name = "Bronze", tech = Tech.Bronze, col = 5, row = 0, parents = new[] { 6 }, needs = "copper smelting and tin ore in store" },
            new TechNode { name = "Masonry", tech = Tech.Masonry, col = 5, row = 2, parents = new[] { 6 }, needs = "copper tools and bare rock beside a village" },
            new TechNode { name = "Iron", tech = Tech.Iron, col = 6, row = 0, parents = new[] { 7 }, needs = "bronze casting and iron ore in store" },
        };

        static bool Known(Tribe t, int i) => i == 0 || (i == 1 ? t.farming : (t.techs & Nodes[i].tech) != 0);

        void TechTree(Tribe t, float w)
        {
            Section("Technology tree");
            GUILayout.Label("Bright: known. Outlined: within reach, all that comes before is known. Dim: not yet possible. A people keeps a skill only while someone alive knows it.", small);
            float colW = Mathf.Max(96, w / 7f), nw = colW - 14, nh = 44, rowH = 60;
            var area = GUILayoutUtility.GetRect(w, rowH * 3 + 8);
            var know = new int[Nodes.Length];
            foreach (var b in t.bands) foreach (var p in b.People()) for (int i = 2; i < Nodes.Length; i++) if ((p.knows & Nodes[i].tech) != 0) know[i]++;
            Rect NodeRect(int i) => new Rect(area.x + Nodes[i].col * colW, area.y + 4 + Nodes[i].row * rowH, nw, nh);
            // links first, under the boxes
            for (int i = 0; i < Nodes.Length; i++)
                foreach (int pi in Nodes[i].parents)
                {
                    Rect a = NodeRect(pi), c = NodeRect(i);
                    var col = Known(t, pi) ? new Color(1, 1, 1, .45f) : new Color(1, 1, 1, .14f);
                    float x0 = a.xMax, y0 = a.center.y, x1 = c.x, y1 = c.center.y, xm = (x0 + x1) * .5f;
                    Fill(new Rect(x0, y0 - 1, xm - x0, 2), col);
                    Fill(new Rect(xm - 1, Mathf.Min(y0, y1) - 1, 2, Mathf.Abs(y1 - y0) + 2), col);
                    Fill(new Rect(xm, y1 - 1, x1 - xm, 2), col);
                }
            for (int i = 0; i < Nodes.Length; i++)
            {
                var nr = NodeRect(i);
                bool known = Known(t, i), reach = !known; foreach (int pi in Nodes[i].parents) if (!Known(t, pi)) reach = false;
                if (known) { Fill(nr, Color.Lerp(t.color, Color.black, .35f)); Fill(new Rect(nr.x, nr.y, 3, nr.height), Color.Lerp(t.color, Color.white, .3f)); }
                else if (reach) { Fill(nr, new Color(1, 1, 1, .06f)); Outline(nr, Accent); }
                else Fill(nr, new Color(1, 1, 1, .03f));
                var nc = nodeName.normal.textColor; nodeName.normal.textColor = known ? Color.white : reach ? Ink : new Color(1, 1, 1, .35f);
                GUI.Label(new Rect(nr.x, nr.y + 6, nr.width, 18), Nodes[i].name, nodeName);
                nodeName.normal.textColor = nc;
                string st = known ? (i >= 2 ? $"{know[i]} know it" : "known") : reach ? "within reach" : "locked";
                GUI.Label(new Rect(nr.x, nr.y + 24, nr.width, 16), st, nodeState);
            }
            Section("What each one needs");
            var soc = life.Society; var land = life.Land;
            float g(Good k) { float s = 0; foreach (var b in t.bands) s += b.goods[(int)k]; return s; }
            bool metalFind = false; foreach (var f in t.finds.Values) if ((f.state == FindState.Confirmed || f.placer) && f.ore >= 3) metalFind = true;
            bool clay = false, water = false; foreach (var b in t.bands) { if (b.settled && b.clayNear) clay = true; if (land.waterDist[land.Index(b.camp)] < 2) water = true; }
            for (int i = 1; i < Nodes.Length; i++)
            {
                bool known = Known(t, i);
                string have = "";
                if (!known)
                    switch (Nodes[i].name)
                    {
                        case "Pottery": have = Villages(t) == 0 ? "No village yet." : clay ? "They have clay near a village." : "No clay found near their villages yet."; break;
                        case "Mining": have = metalFind ? "They have found metal ore." : "No metal ore found yet."; break;
                        case "Copper": have = $"Copper ore in store: {g(Good.CopperOre):0}."; break;
                        case "Bronze": have = $"Tin ore in store: {g(Good.TinOre):0.#}."; break;
                        case "Iron": have = $"Iron ore in store: {g(Good.IronOre):0}."; break;
                        case "Boats": have = (water ? "They camp by water" : "None of their camps is by water") + $"; seafaring {t.T(Trait.Seafaring) * 100:0}."; break;
                    }
                GUILayout.BeginHorizontal();
                GUILayout.Label((known ? "✓  " : "○  ") + Nodes[i].name, known ? statV : statK, GUILayout.Width(110));
                GUILayout.Label(Upper1(Nodes[i].needs) + "." + (have.Length > 0 ? "  " + have : ""), para);
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("The next skills planned for the valley (later): sailing ships, writing, coinage.", small);
        }

        void Outline(Rect r, Color c)
        {
            Fill(new Rect(r.x, r.y, r.width, 1.5f), c); Fill(new Rect(r.x, r.yMax - 1.5f, r.width, 1.5f), c);
            Fill(new Rect(r.x, r.y, 1.5f, r.height), c); Fill(new Rect(r.xMax - 1.5f, r.y, 1.5f, r.height), c);
        }

        void ProfileHistory(Tribe t)
        {
            Section("Their story so far");
            Para(CivStory(t));
            Section("Chronicle of the " + t.name);
            var hst = t.culture.history;
            if (hst.Count == 0) GUILayout.Label("Nothing yet.", small);
            for (int i = hst.Count - 1; i >= 0; i--) GUILayout.Label(hst[i], wrapSmall);
        }

        void ProfileSettlements(Tribe t)
        {
            Section("Settlements");
            if (t.bands.Count == 0) GUILayout.Label("None left.", small);
            var order = new List<Band>(t.bands); order.Sort((a, b) => b.Count.CompareTo(a.Count));
            foreach (var b in order)
            {
                float need = 0; foreach (var p in b.People()) need += p.Need;
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(b.name, linkSmall, GUILayout.Width(160))) { picked = b; pickedBand = b; cardScroll = Vector2.zero; FlyTo(b.camp, 35); }
                GUILayout.Label((b.settled ? "village" : b.moving ? "on the move" : "camp") + $" · {b.Count} people · food {(need > 0 ? b.food / need : 0):0} days" +
                                (b.WallLevel != WallKind.None ? " · walled" : "") + (b.sickDays > 0 ? " · fever" : ""), statV);
                GUILayout.EndHorizontal();
            }
            int mines = 0;
            foreach (var b in t.bands) foreach (var m in b.mines)
                {
                    if (mines == 0) Section("Mines");
                    mines++;
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button((m.ore == 1 ? "Flint pit" : Upper1(Society.OreNames[m.ore]) + " mine") + " of " + b.name, linkSmall, GUILayout.Width(260))) { picked = m; pickedBand = b; FlyTo(m.cell, 30); }
                    GUILayout.Label($"{m.depth * 3.281f:0} ft, {m.mined:0} loads" + (m.done ? ", left" : ""), statV);
                    GUILayout.EndHorizontal();
                }
        }

        // ---------------------------------------------------------------- the map key
        static readonly Color[][] RampStops =
        {
            new[] { new Color(0.80f, 0.20f, 0.15f), new Color(0.95f, 0.55f, 0.15f), new Color(0.95f, 0.90f, 0.35f), new Color(0.45f, 0.78f, 0.35f), new Color(0.25f, 0.55f, 0.85f), new Color(0.45f, 0.30f, 0.70f) },
            new[] { new Color(0.55f, 0.40f, 0.28f), new Color(0.68f, 0.55f, 0.33f), new Color(0.80f, 0.75f, 0.40f), new Color(0.60f, 0.72f, 0.33f), new Color(0.38f, 0.66f, 0.26f), new Color(0.20f, 0.60f, 0.20f) },
            new[] { new Color(0.80f, 0.92f, 0.55f), new Color(0.45f, 0.75f, 0.35f), new Color(0.25f, 0.62f, 0.28f), new Color(0.15f, 0.50f, 0.25f), new Color(0.08f, 0.38f, 0.26f), new Color(0.05f, 0.25f, 0.25f) },
            new[] { new Color(0.10f, 0.20f, 0.55f), new Color(0.15f, 0.65f, 0.85f), new Color(0.55f, 0.85f, 0.65f), new Color(0.95f, 0.90f, 0.30f), new Color(0.95f, 0.55f, 0.20f), new Color(0.90f, 0.25f, 0.15f) },
            new[] { new Color(0.45f, 0.35f, 0.80f), new Color(0.20f, 0.60f, 0.90f), new Color(0.30f, 0.80f, 0.70f), new Color(0.30f, 0.80f, 0.45f), new Color(0.95f, 0.85f, 0.30f), new Color(0.95f, 0.45f, 0.20f) },
            new[] { new Color(0.10f, 0.35f, 0.30f), new Color(0.30f, 0.62f, 0.25f), new Color(0.90f, 0.85f, 0.30f), new Color(0.95f, 0.55f, 0.18f), new Color(0.80f, 0.22f, 0.15f), new Color(0.95f, 0.92f, 0.92f) },
        };

        Texture2D Ramp(int k)
        {
            if (ramps == null) ramps = new Texture2D[RampStops.Length];
            if (ramps[k]) return ramps[k];
            var t = new Texture2D(128, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            for (int x = 0; x < 128; x++)
            {
                float f = x / 127f * 5; int i = Mathf.Min(4, Mathf.FloorToInt(f));
                t.SetPixel(x, 0, Color.Lerp(RampStops[k][i], RampStops[k][i + 1], f - i).gamma);   // the shader's colours are linear
            }
            t.Apply();
            return ramps[k] = t;
        }

        // little shapes for the peoples' symbols: diamond, ring, disc, triangle, star, bar
        Texture2D Shape(int k)
        {
            if (shapes == null) shapes = new Texture2D[6];
            if (shapes[k]) return shapes[k];
            const int S = 32;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontSave, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + .5f) / S * 2 - 1, v = (y + .5f) / S * 2 - 1, r = Mathf.Sqrt(u * u + v * v), d;
                    switch (k)
                    {
                        case 0: d = Mathf.Abs(u) + Mathf.Abs(v) - .9f; break;
                        case 1: d = Mathf.Abs(r - .65f) - .2f; break;
                        case 2: d = r - .55f; break;
                        case 3: d = Mathf.Max(-v - .55f, Mathf.Abs(u) * 1.6f + v * .9f - .75f); break;
                        case 4: d = Mathf.Min(Mathf.Abs(u) * 3.2f + Mathf.Abs(v) - .95f, Mathf.Abs(u) + Mathf.Abs(v) * 3.2f - .95f) * .5f; break;
                        default: d = Mathf.Max(Mathf.Abs(u) - .95f, Mathf.Abs(v) - .22f); break;
                    }
                    float a = Mathf.Clamp01(.5f - d * S * .5f);
                    t.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            t.Apply();
            return shapes[k] = t;
        }

        void Sym(int shape, Color c, string text, float w, float size = 12)
        {
            var r = GUILayoutUtility.GetRect(w, 17, GUILayout.Width(w));
            var o = GUI.color; GUI.color = c;
            GUI.DrawTexture(new Rect(r.x + 8 - size / 2, r.y + 8.5f - size / 2, size, size), Shape(shape));
            GUI.color = o;
            GUI.Label(new Rect(r.x + 20, r.y, w - 20, 17), text, keySmall);
        }

        void LineSym(Color c, bool dashed, string text, float w, float thick = 2.5f)
        {
            var r = GUILayoutUtility.GetRect(w, 17, GUILayout.Width(w));
            if (dashed) for (int i = 0; i < 3; i++) Fill(new Rect(r.x + i * 6, r.y + 8.5f - thick / 2, 4, thick), c);
            else Fill(new Rect(r.x, r.y + 8.5f - thick / 2, 16, thick), c);
            GUI.Label(new Rect(r.x + 20, r.y, w - 20, 17), text, keySmall);
        }

        void Swatch(Color c, string text, float w)
        {
            var r = GUILayoutUtility.GetRect(w, 17, GUILayout.Width(w));
            Fill(new Rect(r.x + 2, r.y + 3, 12, 11), c);
            GUI.Label(new Rect(r.x + 20, r.y, w - 20, 17), text, keySmall);
        }

        void KeyRamp(int k, string lo, string mid, string hi)
        {
            var r = GUILayoutUtility.GetRect(272, 14);
            GUI.DrawTexture(r, Ramp(k));
            var lr = GUILayoutUtility.GetRect(272, 16);
            GUI.Label(new Rect(lr.x, lr.y, 100, 16), lo, keySmall);
            GUI.Label(new Rect(lr.x + lr.width / 2 - 60, lr.y, 120, 16), mid, new GUIStyle(keySmall) { alignment = TextAnchor.UpperCenter });
            GUI.Label(new Rect(lr.xMax - 100, lr.y, 100, 16), hi, new GUIStyle(keySmall) { alignment = TextAnchor.UpperRight });
        }

        void KeyHead(string s) { GUILayout.Label(Caps(s), head); }
        float KeyTop(float H) => (cornerTop > 0 ? cornerTop : H - 200) - 14 - (keyH > 0 ? keyH : 0);

        void MapKey(float W, float H)
        {
            if (!showKey || (mapView == 0 && !(civ && civ.visible))) { keyH = 0; return; }   // the natural view needs no key
            CardStyles();
            var r = new Rect(W - 30 - 304, KeyTop(H), 304, keyH);
            Cover(r);
            GUI.Box(r, GUIContent.none, solid);
            GUILayout.BeginArea(new Rect(r.x + 16, r.y + 6, r.width - 30, H));
            bool any = false;
            float half = 134;
            if (mapView == 6)
            {
                any = true; KeyHead("Elevation");
                float top = sim.Relief * 3.281f;
                GUILayout.Label($"Height above the sea, with contour lines every {ContourFt():0} ft and a heavier line every {ContourFt() * 5:0} ft.", wrapSmall);
                KeyRamp(5, "sea level", $"{top * .5f:#,0} ft", $"{top:#,0} ft");
            }
            else if (mapView == 7)
            {
                any = true; KeyHead("Strategic map");
                GUILayout.Label("The valley drawn as an old map, straight from above: contours in brown ink, water in blue, forests stippled, and each civilization's ground washed in its colour. M goes back.", wrapSmall);
            }
            else if (mapView == 1)
            {
                any = true;
                KeyHead("Geology");
                GUILayout.Label("Bedrock by colour; ore bodies in strong colours. Pick an ore in View to fade the rest.", wrapSmall);
                GUILayout.BeginHorizontal(); Swatch(new Color(.86f, .55f, .60f).gamma, "Granite", half); Swatch(new Color(.93f, .80f, .52f).gamma, "Sandstone", half); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); Swatch(new Color(.55f, .58f, .66f).gamma, "Shale", half); Swatch(new Color(.78f, .86f, .80f).gamma, "Limestone", half); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); Swatch(new Color(.25f, .35f, .65f).gamma, "Flint", half); Swatch(new Color(.08f, .08f, .09f).gamma, "Coal", half); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); Swatch(new Color(.75f, .30f, .12f).gamma, "Iron ore", half); Swatch(new Color(.10f, .72f, .62f).gamma, "Copper ore", half); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); Swatch(new Color(.40f, .25f, .55f).gamma, "Tin ore", half); Swatch(new Color(1f, .84f, .10f).gamma, "Gold", half); GUILayout.EndHorizontal();
            }
            else if (mapView == 2)
            {
                any = true; KeyHead("Soil pH");
                GUILayout.Label("How acid or alkaline the soil is. Conifer needles and peat make it acid; limestone sweetens it.", wrapSmall);
                KeyRamp(0, "4 very acid", "6.5 neutral", "9 alkaline");
            }
            else if (mapView == 3)
            {
                any = true; KeyHead("Soil fertility");
                GUILayout.Label("Nutrients and humus together: where crops and forests grow best. Farmers seek the green.", wrapSmall);
                KeyRamp(1, "poor", "fair", "rich");
            }
            else if (mapView == 4)
            {
                any = true; KeyHead("Forest age");
                GUILayout.Label("Years since the stand last burned, blew down or was cleared. Grey means no trees.", wrapSmall);
                KeyRamp(2, "young", "150 years", "300+ years");
                Swatch(new Color(.72f, .72f, .70f).gamma, "No trees", 272);
            }
            else if (mapView == 5)
            {
                any = true; KeyHead("Tree type");
                GUILayout.Label("Which plants rule the ground, blended where they mix.", wrapSmall);
                GUILayout.BeginHorizontal(); Swatch(new Color(.85f, .85f, .40f).gamma, "Grass", half); Swatch(new Color(.62f, .55f, .25f).gamma, "Scrub", half); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); Swatch(new Color(.35f, .75f, .30f).gamma, "Broadleaf", half); Swatch(new Color(.08f, .40f, .38f).gamma, "Conifer", half); GUILayout.EndHorizontal();
                Swatch(new Color(.70f, .68f, .64f).gamma, "Bare rock, sand or snow", 272);
            }
            if (waterView == 1)
            {
                any = true; KeyHead("Water flow");
                GUILayout.Label("Colour shows how fast the water runs; white dashes travel downstream.", wrapSmall);
                KeyRamp(3, "still", "5 ft/s", "10+ ft/s");
            }
            else if (waterView == 2)
            {
                any = true; KeyHead("Water temperature");
                GUILayout.Label("Estimated from the air at that height; fast meltwater runs colder, deep lakes stay near 43°F below.", wrapSmall);
                KeyRamp(4, "32°F", "57°F", "81°F");
            }
            if (civ && civ.visible)
            {
                any = true; KeyHead("Civilizations");
                GUILayout.Label(civ.colourBy == 0 ? "Each civilization's ground is tinted in its colour, with borders; ground being fought over turns red."
                              : civ.colourBy == 1 ? "Ground tinted by faith." : civ.colourBy == 2 ? "Ground tinted by how far each civilization has come." : "Ground in its natural colours.", wrapSmall);
                if (civ.colourBy == 1)
                    for (int i = 0; i < 7; i += 2)
                    {
                        GUILayout.BeginHorizontal();
                        for (int j = i; j < Mathf.Min(7, i + 2); j++) Swatch(CivOverlay.FaithColors[j], Upper1(Society.FaithNames[j].StartsWith("the ") ? Society.FaithNames[j].Substring(4) : Society.FaithNames[j]), half);
                        GUILayout.EndHorizontal();
                    }
                if (civ.colourBy == 2)
                    for (int i = 0; i < 5; i += 2)
                    {
                        GUILayout.BeginHorizontal();
                        for (int j = i; j < Mathf.Min(5, i + 2); j++) Swatch(CivOverlay.AgeColors[j], CivOverlay.AgeNames[j], half);
                        GUILayout.EndHorizontal();
                    }
                GUILayout.BeginHorizontal();
                GUILayout.BeginVertical(GUILayout.Width(half));
                Sym(0, Ink, "Village", half);
                Sym(1, Ink, "Camp", half);
                Sym(1, new Color(.72f, .55f, .36f), "Timber wall", half, 15);
                Sym(1, new Color(.85f, .85f, .82f), "Stone wall", half, 15);
                Sym(2, new Color(.72f, .55f, .36f), "Watchtower", half, 7);
                Sym(2, new Color(1f, .80f, .30f), "Market", half, 9);
                Sym(1, new Color(.80f, .92f, .25f), "Fever", half, 15);
                Sym(5, new Color(.80f, .60f, .38f), "Bridge", half);
                Sym(4, new Color(1f, .82f, .2f), "Monument", half);
                Sym(3, new Color(.25f, .80f, .55f), "Ore found", half, 11);
                Sym(2, new Color(.75f, .75f, .72f, .7f), "Empty test pit", half, 5);
                GUILayout.EndVertical();
                GUILayout.BeginVertical(GUILayout.Width(half));
                LineSym(new Color(.55f, .92f, .58f), false, "Friends, allies", half);
                LineSym(new Color(.8f, .82f, .85f), false, "Neutral", half, 1.6f);
                LineSym(new Color(1f, .55f, .25f), true, "Wary, hostile", half);
                LineSym(new Color(1f, .26f, .20f), false, "At war", half, 3.2f);
                LineSym(new Color(1f, .80f, .30f), true, "Trading", half, 1.6f);
                GUILayout.Label("People on the road", keySmall);
                LineSym(new Color(1f, .80f, .30f), true, "Traders", half);
                LineSym(new Color(.55f, .92f, .58f), true, "Food carriers", half);
                LineSym(new Color(.86f, .86f, .72f), true, "Asking for food", half);
                LineSym(new Color(1f, .26f, .20f), true, "Raiders", half);
                LineSym(new Color(.8f, .8f, .9f), true, "Settlers, movers", half);
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
                GUILayout.Label("Bigger marks mean more people. Ore triangles are ringed where a mine is worked: green copper, grey tin, rust iron, gold, white flint, black coal.", wrapSmall);
            }
            if (!any)
            {
                KeyHead("Map key");
                GUILayout.Label("The land in natural colours. Pick a map under Views (elevation, strategic, soil, forest, geology, water, civilizations) and its key appears here.", wrapSmall);
            }
            GUILayout.Label("K hides the key.", small);
            if (Event.current.type == EventType.Repaint) keyH = GUILayoutUtility.GetLastRect().yMax + 14;
            GUILayout.EndArea();
        }
    }
}
