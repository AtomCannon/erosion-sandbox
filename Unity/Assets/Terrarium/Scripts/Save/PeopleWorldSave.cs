using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>Everything above the engine that a save holds: climate, land summaries, herds, society,
    /// structure map, the day count and the chronicle, and the yearly snapshots.</summary>
    public sealed class SaveRoot
    {
        public int version = 1;
        public Climate climate;
        public Land land; public Wildlife wild; public Society society; public Structures structures;
        public int day; public float dayAcc; public Rng rng;
        public double dayAccCorrection; // residual in seconds times 365, zero in legacy graphs
        public List<string> log, stats;
        public History history;
        public bool people, wildlife; public int tribeCount, farmingTribes;
    }

    /// <summary>A picture of the world once a year: ground height, water, woods, snow, who holds the
    /// land, and every settlement. Kept at the land summary resolution (256 per side).</summary>
    public sealed class YearSnapshot
    {
        public int year, G;
        public ushort[] height;      // (metres + 200) * 20
        public byte[] water, trees, snow, owner;
        public readonly List<SnapPlace> places = new List<SnapPlace>();
        public readonly List<SnapCiv> civs = new List<SnapCiv>();
        public float Height(int i) => height[i] / 20f - 200f;
    }
    public sealed class SnapPlace { public string name; public int civ; public Vector2 cell; public int people; public bool village; public int wall; public bool capital; }
    public sealed class SnapCiv { public int id; public string name; public Color color; public int people; public string era; }

    public sealed class History
    {
        public readonly List<YearSnapshot> years = new List<YearSnapshot>();

        public void Take(int year, Land L, Society soc)
        {
            if (years.Count > 0 && years[years.Count - 1].year == year) years.RemoveAt(years.Count - 1);
            int n = L.G * L.G;
            var s = new YearSnapshot { year = year, G = L.G, height = new ushort[n], water = new byte[n], trees = new byte[n], snow = new byte[n] };
            for (int i = 0; i < n; i++)
            {
                s.height[i] = (ushort)Mathf.Clamp((L.height[i] + 200f) * 20f, 0, 65535);
                s.water[i] = (byte)Mathf.Clamp(L.water[i] * 25f, 0, 255);
                s.trees[i] = (byte)Mathf.Clamp((L.broad[i] + L.conifer[i]) * 255f, 0, 255);
                s.snow[i] = (byte)Mathf.Clamp(L.snow[i] * 255f, 0, 255);
            }
            if (soc != null)
            {
                if (soc.terrOwner != null && soc.terrOwner.Length == n) s.owner = (byte[])soc.terrOwner.Clone();
                foreach (var t in soc.tribes)
                {
                    s.civs.Add(new SnapCiv { id = t.id, name = t.name, color = t.color, people = t.Count, era = t.era });
                    foreach (var b in t.bands)
                        s.places.Add(new SnapPlace { name = b.name, civ = t.id, cell = b.camp, people = b.Count, village = b.settled, wall = (int)b.WallLevel, capital = t.capital == b });
                }
            }
            years.Add(s);
            // a long history: keep every year for the last 60, every other year before that
            if (years.Count > 160)
                for (int k = years.Count - 61; k > 0; k--)
                    if (years[k].year % 2 == 1) { years.RemoveAt(k); break; }
        }
    }

    public sealed partial class PeopleWorld
    {
        public History History { get; private set; } = new History();

        public SaveRoot Capture()
        {
            sim.FinishReadbacks();
            var root = new SaveRoot
            {
                climate = sim.Climate, land = Land, wild = Wild, society = Society, structures = Structures,
                day = day, rng = rng, log = Log, stats = Stats, history = History,
                people = people, wildlife = wildlife, tribeCount = tribeCount, farmingTribes = farmingTribes
            };
            clock.Capture(root);
            return root;
        }

        /// <summary>Take over a loaded state. Call right after the engine has been rebuilt from the same save.</summary>
        public void Restore(SaveRoot s)
        {
            Land = s.land; Wild = s.wild; Society = s.society; Structures = s.structures;
            Society.chronicle = Chronicle; Society.st = Structures;
            rng = s.rng ?? new Rng(sim.seed * 31 + 7); day = s.day; clock = SeasonDayClock.Restore(s);
            Log.Clear(); if (s.log != null) Log.AddRange(s.log);
            Stats.Clear(); if (s.stats != null) Stats.AddRange(s.stats);
            History = s.history ?? new History();
            people = s.people; wildlife = s.wildlife; tribeCount = s.tribeCount; farmingTribes = s.farmingTribes;
            if (!sim.ExactRestore) Land.version = -1;            // take the next summaries the engine makes
            Structures.Flush();
            planAsked = (sim.ExactRestore && Structures.plan != null) || AskPlan();
            waiting = false; Ready = true; lastT = sim.SimTime;
        }

        void Snapshot(bool start = false)
        {
            if (Land == null || Land.version < 0) return;
            History.Take(start ? 0 : day / 365 + 1, Land, people ? Society : null);   // year 0 is the world as it began
        }
    }
}
