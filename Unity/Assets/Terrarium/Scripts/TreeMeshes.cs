using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// Low-poly unit trees (1 tall, base at the origin). uv.x is 1 on foliage and 0 on the trunk;
    /// the tree shader scales, turns and colours each instance.
    /// </summary>
    public static class TreeMeshes
    {
        /// <summary>A rounded, slightly flattened crown on a short trunk.</summary>
        public static Mesh Broadleaf()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            Trunk(v, n, uv, t, 0.05f, 0.5f, 5);
            // icosphere, one subdivision
            var ico = Icosphere(1);
            int b = v.Count;
            foreach (var p in ico.verts)
            {
                var q = new Vector3(p.x * 0.42f, 0.64f + p.y * 0.33f, p.z * 0.42f);
                v.Add(q); n.Add(p); uv.Add(new Vector2(1, q.y));
            }
            foreach (var i in ico.tris) t.Add(b + i);
            return Make("Broadleaf tree", v, n, uv, t);
        }

        /// <summary>The broadleaf crown for trees a few pixels tall: the same shape with a fifth of the facets, no trunk.</summary>
        public static Mesh BroadleafFar()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            var ico = Icosphere(0);
            foreach (var p in ico.verts)
            {
                var q = new Vector3(p.x * 0.42f, 0.64f + p.y * 0.33f, p.z * 0.42f);
                v.Add(q); n.Add(p); uv.Add(new Vector2(1, q.y));
            }
            t.AddRange(ico.tris);
            return Make("Broadleaf tree (far)", v, n, uv, t);
        }

        /// <summary>The conifer for trees a few pixels tall: one tapering cone with the same outline.</summary>
        public static Mesh ConiferFar()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            Cone(v, n, uv, t, 0.14f, 1.00f, 0.34f, 6);
            return Make("Conifer (far)", v, n, uv, t);
        }

        /// <summary>A lumpy, flattened block of rock (1 across, base at the origin), uv.x = 0.</summary>
        public static Mesh Boulder()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            var ico = Icosphere(1);
            var rng = new Rng(4127);
            var bump = new float[ico.verts.Count];
            for (int i = 0; i < bump.Length; i++) bump[i] = .8f + .35f * rng.Next();
            for (int i = 0; i < ico.verts.Count; i++)
            {
                var p = ico.verts[i];
                // facets: snap the surface a little toward a few planes so it reads as broken rock
                var q = new Vector3(p.x * .5f, Mathf.Max(-.1f, p.y) * .36f + .1f, p.z * .5f) * bump[i];
                v.Add(q); n.Add(p); uv.Add(new Vector2(0, q.y));
            }
            t.AddRange(ico.tris);
            var m = Make("Boulder", v, n, uv, t);
            m.RecalculateNormals();
            return m;
        }

        /// <summary>Three stacked cones of branches.</summary>
        public static Mesh Conifer()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            Trunk(v, n, uv, t, 0.04f, 0.25f, 5);
            Cone(v, n, uv, t, 0.14f, 0.62f, 0.36f, 8);
            Cone(v, n, uv, t, 0.38f, 0.84f, 0.27f, 8);
            Cone(v, n, uv, t, 0.60f, 1.00f, 0.17f, 7);
            return Make("Conifer", v, n, uv, t);
        }

        static void Trunk(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t, float r, float h, int sides)
        {
            int b = v.Count;
            for (int i = 0; i <= sides; i++)
            {
                float a = i * Mathf.PI * 2 / sides; var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v.Add(d * r); n.Add(d); uv.Add(Vector2.zero);
                v.Add(d * r * 0.7f + Vector3.up * h); n.Add(d); uv.Add(Vector2.zero);
            }
            for (int i = 0; i < sides; i++)
            {
                int a0 = b + i * 2, a1 = a0 + 2;
                t.Add(a0); t.Add(a0 + 1); t.Add(a1);
                t.Add(a1); t.Add(a0 + 1); t.Add(a1 + 1);
            }
        }

        static void Cone(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t, float y0, float y1, float r, int sides)
        {
            int b = v.Count; float slope = r / (y1 - y0);
            for (int i = 0; i <= sides; i++)
            {
                float a = i * Mathf.PI * 2 / sides; var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var nn = (d + Vector3.up * slope).normalized;
                v.Add(d * r + Vector3.up * y0); n.Add(nn); uv.Add(new Vector2(1, y0));
                v.Add(Vector3.up * y1); n.Add(nn); uv.Add(new Vector2(1, y1));
            }
            for (int i = 0; i < sides; i++)
            {
                int a0 = b + i * 2, a1 = a0 + 2;
                t.Add(a0); t.Add(a0 + 1); t.Add(a1);
            }
            // underside, so a cone seen from low angles isn't hollow
            int c = v.Count; v.Add(Vector3.up * y0); n.Add(Vector3.down); uv.Add(new Vector2(1, y0));
            for (int i = 0; i < sides; i++)
            {
                int a0 = b + i * 2, a1 = a0 + 2;
                t.Add(c); t.Add(a1); t.Add(a0);
            }
        }

        static (List<Vector3> verts, List<int> tris) Icosphere(int subdiv)
        {
            float g = (1 + Mathf.Sqrt(5)) / 2;
            var vs = new List<Vector3> {
                new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0),
                new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g),
                new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1) };
            for (int i = 0; i < vs.Count; i++) vs[i] = vs[i].normalized;
            var ts = new List<int> { 0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                                     3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 };
            for (int s = 0; s < subdiv; s++)
            {
                var mid = new Dictionary<long, int>(); var nt = new List<int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (mid.TryGetValue(key, out int m)) return m;
                    vs.Add(((vs[a] + vs[b]) * .5f).normalized); mid[key] = vs.Count - 1; return vs.Count - 1;
                }
                for (int i = 0; i < ts.Count; i += 3)
                {
                    int a = ts[i], b = ts[i + 1], c = ts[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    nt.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                ts = nt;
            }
            return (vs, ts);
        }

        static Mesh Make(string name, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t)
        {
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.bounds = new Bounds(new Vector3(0, .5f, 0), Vector3.one * 2);
            m.UploadMeshData(true);
            return m;
        }
    }
}
