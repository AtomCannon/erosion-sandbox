using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    public enum Faith { Mothers, SkyFather, RiverSpirits, Sun, Ancestors, Forest, Mountain }
    public enum MonumentKind { Barrow, StoneCircle, Shrine, Temple }

    /// <summary>Who a people are, beyond numbers: their faith and how devoted they are, their customs,
    /// how they dress, who leads them, their emblem, and the story of what has happened to them.</summary>
    public sealed class Culture
    {
        public Faith faith; public string god; public float devotion;
        public readonly List<string> customs = new List<string>();
        public string dress, hair, adorn;
        public Person leader; public string title = ""; public int leaderSince;
        public readonly List<string> history = new List<string>();
        public int monuments;
        // emblem: two colours, a division of the field and a sign
        public Color flagA, flagB; public int flagDivision, flagCharge;
        public Texture2D flagTex;          // made by the interface when first shown
    }

    /// <summary>
    /// Culture and faith. Each people starts with a faith that fits the land it came from (rivers and lakes,
    /// high mountains, deep forest, good soil), customs that fit its temperament, and a way of dressing.
    /// Devotion grows with tradition and with hard times. Devoted farming peoples with grain to spare raise
    /// monuments: barrows for their dead, circles of standing stones, timber shrines and, once they can lay
    /// stone, temples; when they have gold, bronze or copper to spare the shrine gets an image made of it.
    /// Faith travels along trade routes to less devoted neighbours. A people is led by its most respected
    /// elder or chief; leaders grow old and die, and someone else takes their place.
    /// </summary>
    public sealed partial class Society
    {
        public static readonly string[] FaithNames = { "the Mothers of the earth", "the Sky Father", "the river spirits", "the Sun", "the ancestors", "the spirits of the forest", "the mountain" };
        public static readonly string[] MonumentNames = { "burial mound", "stone circle", "shrine", "temple" };

        public int Year => Mathf.FloorToInt(Now / 365f) + 1;
        public void Hist(Tribe t, string s) { t.culture.history.Add($"Year {Year}: {s}"); if (t.culture.history.Count > 60) t.culture.history.RemoveAt(0); }

        void BeginCulture(Tribe t, int home)
        {
            var c = t.culture;
            // the faith of the homeland
            float lake = land.water[home] > .1f || land.waterDist[home] < 3 ? 1 : 0;
            bool high = land.height[home] > sim.seaLevel + sim.Relief * .45f || land.slope[home] > .3f;
            bool forest = land.conifer[home] + land.broad[home] > .5f;
            float r = R();
            c.faith = t.farming && r < .55f ? Faith.Mothers : lake > 0 && r < .6f ? Faith.RiverSpirits : high && r < .6f ? (R() < .5f ? Faith.Mountain : Faith.SkyFather)
                    : forest && r < .6f ? Faith.Forest : R() < .5f ? Faith.Sun : Faith.Ancestors;
            c.god = Names.Person(rng, c.faith == Faith.Mothers || c.faith == Faith.RiverSpirits);
            c.devotion = Mathf.Clamp01(.2f + .5f * t.T(Trait.Tradition) + R() * .3f);
            // customs that fit the temperament
            var pool = new List<string>();
            if (t.T(Trait.Aggression) > .6f) pool.Add("young men must take a trophy in a raid before they may marry");
            if (t.T(Trait.Aggression) < .4f) pool.Add("quarrels are settled by the elders over a shared meal, never by blood");
            if (t.T(Trait.Trade) > .6f) pool.Add("a stranger who comes in peace is fed for three days before any question is asked");
            if (t.T(Trait.Caution) > .6f) pool.Add("no one sleeps outside the camp without a fire and a watch");
            if (t.T(Trait.Tradition) > .6f) pool.Add("the old songs are sung word for word at every midwinter fire");
            if (t.T(Trait.Curiosity) > .6f) pool.Add("each youth spends a summer wandering alone before being counted an adult");
            if (t.T(Trait.Seafaring) > .6f) pool.Add("the dead are sent out on the water in their boats");
            if (t.T(Trait.Industry) > .6f) pool.Add("a family's worth is told by its stores, shown at the harvest feast");
            pool.Add(t.farming ? "the first sheaf of the harvest is burned for " + FaithNames[(int)c.faith] : "the first kill of the year is shared with every hearth");
            pool.Add(c.faith == Faith.Ancestors ? "the dead are buried under the floor of the family's house" : c.faith == Faith.Sun ? "the dead are laid out facing the sunrise" : "the dead are burned and their ashes given to the wind");
            pool.Add("marriages are made at the spring gathering, " + (R() < .5f ? "and the bride's family keeps the first child's name" : "sealed by an exchange of knives"));
            while (c.customs.Count < 3 && pool.Count > 0) { int k = (int)(R() * pool.Count); c.customs.Add(pool[k]); pool.RemoveAt(k); }
            // dress: furs in the cold, hides for hunters, woven cloth for farmers
            float tmean = land.MeanTempAt(home);
            string dye = ColourWord(t.color);
            c.dress = tmean < 4 ? $"heavy furs over hide tunics, trimmed in {dye}" : t.farming ? $"woven wool tunics dyed {dye}, with leather belts" : $"soft deerskin with {dye} fringes";
            c.hair = new[] { "long hair in two braids", "hair shaved at the sides and tied up on top", "hair worn loose under a band of cloth", "hair cut short, beards for the men", "hair bound in a knot with bone pins" }[(int)(R() * 5)];
            c.adorn = new[] { "shell and bone beads", "ochre paint on the face", "blue tattoos on the arms", "carved antler pendants", "feathers in the hair" }[(int)(R() * 5)];
            // the emblem: the people's colour and a second one, a division of the field and a sign
            c.flagA = t.color; c.flagB = Color.Lerp(R() < .5f ? new Color(.95f, .92f, .82f) : new Color(.12f, .12f, .14f), Palette[(int)(R() * Palette.Length)], .15f);
            c.flagDivision = (int)(R() * 6); c.flagCharge = c.faith == Faith.Sun ? 0 : c.faith == Faith.SkyFather ? 6 : c.faith == Faith.Mountain ? 3 : c.faith == Faith.RiverSpirits ? 4 : c.faith == Faith.Forest ? 2 : (int)(R() * 7);
            Hist(t, $"The {t.name} came into the valley as {(t.farming ? "farmers carrying seed grain" : "hunters and gatherers")}, worshipping {FaithNames[(int)c.faith]}");
            ChooseLeader(t, true);
        }

        static string ColourWord(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            if (s < .25f) return "grey-brown";
            return h < .05f || h > .92f ? "red" : h < .12f ? "russet" : h < .18f ? "ochre yellow" : h < .42f ? "green" : h < .55f ? "teal" : h < .72f ? "blue" : "purple";
        }

        /// <summary>The most respected adult of the largest band leads: skill, years and a big family count.</summary>
        void ChooseLeader(Tribe t, bool first)
        {
            var c = t.culture;
            if (c.leader != null && c.leader.alive && c.leader.home != null) return;
            var old = c.leader;
            Person best = null; float bs = -1;
            foreach (var b in t.bands)
                foreach (var h in b.households)
                    foreach (var p in h.members)
                    {
                        if (p.age < 25 || p.age > 70) continue;
                        float s = p.skill + Mathf.Clamp01((p.age - 25) / 25f) * .6f + h.members.Count * .05f + b.Count * .004f + (p.female ? (c.faith == Faith.Mothers ? .15f : -.05f) : 0);
                        if (s > bs) { bs = s; best = p; }
                    }
            c.leader = best; c.leaderSince = today;
            c.title = Title(t, best);
            if (best == null || first) return;
            string news = old != null ? $"{old.name}, {c.title} of the {t.name}, has died; {best.name} now leads them" : $"{best.name} now leads the {t.name}";
            Hist(t, news); chronicle?.Invoke(news);
        }

        string Title(Tribe t, Person p)
        {
            if (p == null) return "";
            int villages = 0; foreach (var b in t.bands) if (b.settled) villages++;
            bool f = p.female;
            if (t.culture.devotion > .8f && villages > 0) return f ? "high priestess" : "high priest";
            if (villages >= 5 && (t.techs & (Tech.Bronze | Tech.Masonry)) != 0) return f ? "queen" : "king";
            if (villages >= 3) return "high chief";
            if (villages >= 1) return "chief";
            return f ? "headwoman" : "headman";
        }

        /// <summary>Monthly for each people: leadership, devotion, faith spreading along trade, the record of numbers.</summary>
        void CultureMonth(Tribe t, int day)
        {
            var c = t.culture;
            ChooseLeader(t, false);
            c.title = Title(t, c.leader);
            // hard times turn people to their gods; easy ones let tradition decide
            int sick = 0; foreach (var b in t.bands) if (b.sickDays > 0) sick++;
            c.devotion = Mathf.Clamp01(c.devotion + (sick > 0 ? .015f : 0) + (t.T(Trait.Tradition) - .5f) * .006f + (R() - .5f) * .01f);
            // adornment follows wealth
            float gold = 0, bronze = 0, copper = 0; foreach (var b in t.bands) { gold += b.goods[(int)Good.Gold]; bronze += b.goods[(int)Good.Bronze]; copper += b.goods[(int)Good.Copper]; }
            if (gold > 4 && !c.adorn.Contains("gold")) { c.adorn = "gold rings and arm-bands for the leading families"; Hist(t, "The leading families of the " + t.name + " began to wear gold"); }
            else if (bronze > 10 && !c.adorn.Contains("bronze") && !c.adorn.Contains("gold")) c.adorn = "bronze pins and neck rings";
            else if (copper > 8 && !c.adorn.Contains("copper") && !c.adorn.Contains("bronze") && !c.adorn.Contains("gold")) c.adorn = "copper beads and bracelets";
            // faith travels with traders to peoples who hold their own lightly
            foreach (var o in tribes)
            {
                if (o == t || o.culture.faith == c.faith) continue;
                var r = Rel(t, o);
                if (!r.trading || o.culture.devotion < c.devotion + .3f || R() > .04f) continue;
                c.faith = o.culture.faith; c.god = o.culture.god;
                string news = $"The {t.name} have taken up the worship of {FaithNames[(int)c.faith]} from the {o.name}";
                Hist(t, news); chronicle?.Invoke(news);
                break;
            }
            foreach (var b in t.bands) { b.popHist.Add(b.Count); if (b.popHist.Count > 240) b.popHist.RemoveAt(0); }
            t.popHist.Add(t.Count); if (t.popHist.Count > 240) t.popHist.RemoveAt(0);
        }

        /// <summary>A devoted village with grain to spare raises a monument, adorned with rare metal if it has some.</summary>
        void PlanMonument(Tribe t, Band b, int day)
        {
            var c = t.culture;
            if (!b.settled || b.Count < 18 || c.devotion < .5f) return;
            foreach (var pr in b.projects) if (pr.what.Contains("mound") || pr.what.Contains("circle") || pr.what.Contains("shrine") || pr.what.Contains("temple")) return;
            int have = 0; foreach (var bl in b.buildings) if (bl.type == BuildingType.Monument) have++;
            if (have >= 1 + (day - b.founded) / (365 * 5)) return;
            float need = 0; foreach (var p in b.People()) need += p.Need;
            if (b.food < need * 250) return;
            bool stone = false; int ci = land.Index(b.camp); for (int k = 0; k < 9 && !stone; k++) { int j = Mathf.Clamp(ci + (k % 3 - 1) * 4 + (k / 3 - 1) * 4 * land.G, 0, land.rock.Length - 1); if (land.bare[j] > .5f) stone = true; }
            MonumentKind kind = (t.techs & Tech.Masonry) != 0 && b.Count > 35 && c.devotion > .6f ? MonumentKind.Temple
                              : c.devotion > .7f && R() < .5f ? MonumentKind.Shrine : stone && R() < .6f ? MonumentKind.StoneCircle : MonumentKind.Barrow;
            if (have > 0 && kind == MonumentKind.Barrow && R() < .5f) kind = MonumentKind.Shrine;
            // something precious for the image in the shrine or temple
            string material = null; var g = b.goods;
            if (kind == MonumentKind.Shrine || kind == MonumentKind.Temple)
            {
                if (g[(int)Good.Gold] >= 2) { material = "gold"; g[(int)Good.Gold] -= 2; }
                else if (g[(int)Good.Bronze] >= 6) { material = "bronze"; g[(int)Good.Bronze] -= 6; }
                else if (g[(int)Good.Copper] >= 8) { material = "copper"; g[(int)Good.Copper] -= 8; }
            }
            var bl2 = PlaceBuilding(b, BuildingType.Monument, null);
            if (bl2 == null) return;
            bl2.sub = (int)kind; bl2.material = material;
            bl2.lengthM = kind == MonumentKind.Barrow ? 16 : kind == MonumentKind.StoneCircle ? 22 : kind == MonumentKind.Shrine ? 9 : 18;
            float labour = (kind == MonumentKind.Barrow ? 220 : kind == MonumentKind.StoneCircle ? 320 : kind == MonumentKind.Shrine ? 140 : 1100) * (1.2f - .4f * t.T(Trait.Industry));
            string name = MonumentNames[(int)kind];
            b.projects.Add(new Project { what = name, labour = labour, site = bl2.pos, done = () =>
            {
                Finish(b, bl2);
                c.devotion = Mathf.Min(1, c.devotion + .08f); c.monuments++;
                string news = $"The {b.name} raised a {name} to {FaithNames[(int)c.faith]}" + (material != null ? $", with an image of {material}" : "");
                Hist(t, news); Say(news, bl2.pos);
            } });
        }
    }
}
