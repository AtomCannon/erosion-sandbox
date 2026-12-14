using System;
using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    public enum Ground : byte { Wild = 0, Field = 1, Pasture = 2, Floor = 4, Yard = 5, Road = 6, Paved = 7 }

    /// <summary>
    /// What people have made on the land, cell by cell at full resolution: fields, pasture, building
    /// floors, yards, and the paths worn by their feet. Kept here for the people's own decisions and
    /// copied to the GPU structure map, where the plants and the terrain see it: no tree grows in a
    /// field, ploughed ground erodes, and a busy path stays bare.
    /// Also holds the planning map (slope, fertility, aspect, water or woods for every cell), read back
    /// from the simulation now and then.
    /// </summary>
    public sealed class Structures
    {
        public readonly int N;
        public readonly byte[] kind;
        public readonly ushort[] fieldOf;
        public readonly float[] wear;   // footsteps, decaying
        public readonly HashSet<int> worn = new HashSet<int>();   // tracks trodden hard enough to be made into road
        readonly byte[] wearShown;      // what the GPU map holds
        readonly List<Vector2Int> edits = new List<Vector2Int>();
        readonly HashSet<int> dirty = new HashSet<int>();
        public readonly List<Field> fields = new List<Field> { null };   // id 0 is "no field"
        Vector4[] fieldData = new Vector4[1024];
        public byte[] plan;             // RGBA8 per cell: slope, fertility, aspect, water (1) or woods (<= .8)
        public int planVersion;
        readonly TerrariumSim sim;

        public Structures(TerrariumSim sim)
        {
            this.sim = sim; N = sim.N;
            kind = new byte[N * N]; fieldOf = new ushort[N * N]; wear = new float[N * N]; wearShown = new byte[N * N];
        }

        public int Cell(Vector2 c) => Mathf.Clamp((int)c.y, 0, N - 1) * N + Mathf.Clamp((int)c.x, 0, N - 1);
        public Vector2 Pos(int i) => new Vector2(i % N + .5f, i / N + .5f);
        public bool Free(int i) => kind[i] == 0;

        // planning map, 0..1
        public float Slope(int i) => plan == null ? 0 : plan[i * 4] / 255f;
        public float Fert(int i) => plan == null ? .5f : plan[i * 4 + 1] / 255f;
        public float Aspect(int i) => plan == null ? 0 : plan[i * 4 + 2] / 255f * 6.2831853f;   // direction the ground rises
        public bool Water(int i) => plan != null && plan[i * 4 + 3] > 250;
        public bool Flowing(int i) => plan != null && plan[i * 4 + 3] == 255;   // a river or stream, not still water
        public float Woods(int i) => plan == null ? 0 : Mathf.Min(plan[i * 4 + 3] / 255f, .8f) / .8f;

        public void SetKind(int i, Ground g, int field = 0)
        {
            kind[i] = (byte)g; fieldOf[i] = (ushort)field; dirty.Add(i);
        }

        /// <summary>People walked from a to b: wear the ground along the way.</summary>
        public void Walk(Vector2 a, Vector2 b, float amount)
        {
            int x0 = (int)a.x, y0 = (int)a.y, x1 = (int)b.x, y1 = (int)b.y;
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, err = dx + dy;
            for (int guard = 0; guard < 4000; guard++)
            {
                if (x0 >= 0 && y0 >= 0 && x0 < N && y0 < N)
                {
                    int i = y0 * N + x0;
                    wear[i] = Mathf.Min(wear[i] + amount, 60);
                    byte w = WearByte(wear[i]);
                    if (w != wearShown[i]) dirty.Add(i);
                }
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }
        static byte WearByte(float w) => (byte)Mathf.Clamp(Mathf.RoundToInt((w - 4) / 26f * 255), 0, 255);   // a track shows after a few hundred trips

        /// <summary>Unused paths grow over: call once a day.</summary>
        public void DecayWear(int day)
        {
            int n = N * N, stripe = day % 8;   // an eighth of the map a day keeps it cheap
            for (int y = stripe; y < N; y += 8)
                for (int x = 0, i = y * N; x < N; x++, i++)
                {
                    if (wear[i] <= 0) continue;
                    wear[i] *= .985f;   // an unused track fades in a few years
                    if (wear[i] < .05f) wear[i] = 0;
                    if (wear[i] > 32 && kind[i] == 0) worn.Add(i);
                    if (WearByte(wear[i]) != wearShown[i]) dirty.Add(i);
                }
        }

        /// <summary>Send this tick's changes to the GPU.</summary>
        public void Flush()
        {
            if (dirty.Count > 0)
            {
                edits.Clear();
                foreach (int i in dirty)
                {
                    byte w = WearByte(wear[i]); wearShown[i] = w;
                    uint f = fieldOf[i];
                    uint packed = kind[i] | (f & 255) << 8 | (f >> 8 & 255) << 16 | (uint)w << 24;
                    edits.Add(new Vector2Int(i, unchecked((int)packed)));
                }
                dirty.Clear();
                sim.ApplyStructEdits(edits);
            }
            if (fieldData.Length < fields.Count) Array.Resize(ref fieldData, Mathf.NextPowerOfTwo(fields.Count));
            for (int k = 1; k < fields.Count; k++) fieldData[k] = fields[k] == null ? Vector4.zero : fields[k].Gpu;
            sim.SetFields(fieldData, Mathf.Max(1, fields.Count));
        }

        public Field NewField()
        {
            for (int k = 1; k < fields.Count; k++) if (fields[k] == null) { var f = new Field { id = k }; fields[k] = f; return f; }
            var nf = new Field { id = fields.Count }; fields.Add(nf); return nf;
        }

        public void RemoveField(Field f)
        {
            foreach (int c in f.cells) if (fieldOf[c] == f.id) SetKind(c, Ground.Wild);
            fields[f.id] = null;
        }
    }

    /// <summary>A field: cells cleared and worked by one household, with its crop and its soil.</summary>
    public sealed class Field
    {
        public int id;
        public readonly List<int> cells = new List<int>();
        public Household owner; public Band village;
        public Vector2 centre;
        public float fert = .8f;        // 1 fresh soil .. 0 worn out
        public FieldStage stage = FieldStage.Fallow;
        public float growth, work;      // crop 0..1; share of this season's work done
        public float furrow;            // direction of the furrows (along the contour), radians
        public int cropYears;
        public float health = 1;        // frost and pests this season
        public float Ha => cells.Count * TerrariumSim.CellSize * TerrariumSim.CellSize / 10000f;
        public float Cover => stage == FieldStage.Fallow ? .55f : stage == FieldStage.Ploughed ? .02f : stage == FieldStage.Growing ? .05f + .8f * growth : stage == FieldStage.Ripe ? .85f : .3f;
        public Vector4 Gpu => new Vector4(Cover, (float)stage, furrow, growth);
    }

    public enum FieldStage { Fallow = 0, Ploughed = 1, Growing = 2, Ripe = 3, Stubble = 4 }
}
