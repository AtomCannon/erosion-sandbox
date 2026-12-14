using System.Collections.Generic;
using UnityEngine;

namespace Terrarium
{
    /// <summary>
    /// Small low-poly models for people, huts, animals and campfires, built from boxes and cones.
    /// Units: 1 = the creature's size (a person's height, an animal's body length, a hut's height),
    /// base at the origin, facing +z. uv.x is a brightness for the part; uv.y = 1 marks the accent part
    /// (a person's face and hands, the glowing embers of a fire).
    /// </summary>
    public static class AgentMeshes
    {
        sealed class B
        {
            public readonly List<Vector3> v = new List<Vector3>(); public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>(); public readonly List<int> t = new List<int>();

            public void Box(Vector3 c, Vector3 s, float tone, float accent = 0)
            {
                Vector3 h = s * .5f;
                Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
                foreach (var d in dirs)
                {
                    Vector3 a = d.y != 0 ? Vector3.right : Vector3.up, b = Vector3.Cross(d, a);
                    int k = v.Count;
                    for (int i = 0; i < 4; i++)
                    {
                        float sa = (i == 0 || i == 3) ? -1 : 1, sb = (i < 2) ? -1 : 1;
                        var p = d + a * sa + b * sb;
                        v.Add(c + Vector3.Scale(p, h)); n.Add(d); uv.Add(new Vector2(tone, accent));
                    }
                    t.Add(k); t.Add(k + 1); t.Add(k + 2); t.Add(k); t.Add(k + 2); t.Add(k + 3);
                }
            }

            public void Cone(Vector3 baseC, float r, float h, int seg, float tone, float accent = 0)
            {
                for (int i = 0; i < seg; i++)
                {
                    float a0 = i * Mathf.PI * 2 / seg, a1 = (i + 1) * Mathf.PI * 2 / seg;
                    var p0 = baseC + new Vector3(Mathf.Cos(a0) * r, 0, Mathf.Sin(a0) * r);
                    var p1 = baseC + new Vector3(Mathf.Cos(a1) * r, 0, Mathf.Sin(a1) * r);
                    var top = baseC + Vector3.up * h;
                    var nn = Vector3.Cross(p1 - p0, top - p0).normalized; if (nn.y < 0) nn = -nn;
                    int k = v.Count;
                    v.Add(p0); v.Add(top); v.Add(p1);
                    n.Add(nn); n.Add(nn); n.Add(nn);
                    float tt = tone * (i % 2 == 0 ? 1 : .9f);
                    uv.Add(new Vector2(tt, accent)); uv.Add(new Vector2(tt, accent)); uv.Add(new Vector2(tt, accent));
                    t.Add(k); t.Add(k + 1); t.Add(k + 2);
                }
            }

            /// <summary>A gable roof along z: eaves at y0 over a width w, ridge at y1, length l.</summary>
            public void Roof(Vector3 c, float w, float l, float y0, float y1, float tone, float accent = 1)
            {
                float hw = w * .5f, hl = l * .5f;
                Vector3 eL0 = c + new Vector3(-hw, y0, -hl), eL1 = c + new Vector3(-hw, y0, hl), eR0 = c + new Vector3(hw, y0, -hl), eR1 = c + new Vector3(hw, y0, hl);
                Vector3 r0 = c + new Vector3(0, y1, -hl), r1 = c + new Vector3(0, y1, hl);
                Quad(eL0, eL1, r1, r0, tone, accent); Quad(eR1, eR0, r0, r1, tone * .9f, accent);
                Tri(eL0, r0, eR0, tone * .8f, accent); Tri(eR1, r1, eL1, tone * .8f, accent);
            }
            void Quad(Vector3 a, Vector3 b2, Vector3 c, Vector3 d, float tone, float accent)
            {
                var nn = Vector3.Cross(b2 - a, d - a).normalized; if (nn.y < 0) nn = -nn;
                int k = v.Count;
                v.Add(a); v.Add(b2); v.Add(c); v.Add(d);
                for (int i = 0; i < 4; i++) { n.Add(nn); uv.Add(new Vector2(tone, accent)); }
                t.Add(k); t.Add(k + 1); t.Add(k + 2); t.Add(k); t.Add(k + 2); t.Add(k + 3);
            }
            void Tri(Vector3 a, Vector3 b2, Vector3 c, float tone, float accent)
            {
                var nn = Vector3.Cross(b2 - a, c - a).normalized;
                int k = v.Count;
                v.Add(a); v.Add(b2); v.Add(c);
                for (int i = 0; i < 3; i++) { n.Add(nn); uv.Add(new Vector2(tone, accent)); }
                t.Add(k); t.Add(k + 1); t.Add(k + 2);
            }

            public Mesh Make(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
                m.bounds = new Bounds(new Vector3(0, .5f, 0), Vector3.one * 3);
                m.UploadMeshData(true);
                return m;
            }
        }

        /// <summary>A standing person, 1 tall: legs, a tunic in the tribe's colour, arms, a head.</summary>
        public static Mesh Person()
        {
            var b = new B();
            b.Box(new Vector3(-.07f, .22f, 0), new Vector3(.1f, .44f, .12f), .55f);       // legs
            b.Box(new Vector3(.07f, .22f, 0), new Vector3(.1f, .44f, .12f), .55f);
            b.Box(new Vector3(0, .6f, 0), new Vector3(.3f, .36f, .18f), 1f);            // tunic
            b.Box(new Vector3(-.2f, .58f, 0), new Vector3(.08f, .32f, .09f), .9f);       // arms
            b.Box(new Vector3(.2f, .58f, 0), new Vector3(.08f, .32f, .09f), .9f);
            b.Box(new Vector3(0, .88f, .01f), new Vector3(.17f, .2f, .18f), 1f, 1);       // head
            b.Box(new Vector3(0, .97f, -.02f), new Vector3(.19f, .07f, .2f), .35f);      // hair
            return b.Make("Person");
        }

        /// <summary>A hide tent on poles, 1 tall, with a dark doorway facing +z.</summary>
        public static Mesh Hut()
        {
            var b = new B();
            b.Cone(Vector3.zero, .48f, .92f, 9, .95f);
            b.Box(new Vector3(0, .17f, .41f), new Vector3(.16f, .3f, .08f), .15f);         // doorway
            b.Box(new Vector3(.03f, 1.0f, 0), new Vector3(.025f, .2f, .025f), .4f);          // pole tips
            b.Box(new Vector3(-.03f, .98f, .02f), new Vector3(.025f, .16f, .025f), .4f);
            return b.Make("Hut");
        }

        /// <summary>A four-legged animal, 1 long. neck and head raised for deer, lower for wolves.</summary>
        public static Mesh Quadruped(float legH, float bodyH, float neck, bool horns)
        {
            var b = new B();
            float by = legH + bodyH * .5f;
            b.Box(new Vector3(0, by, 0), new Vector3(.24f, bodyH, .62f), 1f);                       // body
            foreach (var x in new[] { -.08f, .08f })
                foreach (var z in new[] { -.24f, .24f })
                    b.Box(new Vector3(x, legH * .5f, z), new Vector3(.06f, legH, .07f), .7f);         // legs
            b.Box(new Vector3(0, by + neck * .5f, .3f), new Vector3(.1f, neck + bodyH * .4f, .12f), .95f);  // neck
            b.Box(new Vector3(0, by + neck + bodyH * .1f, .38f), new Vector3(.11f, .12f, .2f), .9f);        // head
            b.Box(new Vector3(0, by + bodyH * .2f, -.33f), new Vector3(.06f, .07f, .12f), .8f);           // tail
            if (horns)
            {
                b.Box(new Vector3(-.04f, by + neck + bodyH * .1f + .12f, .33f), new Vector3(.025f, .18f, .025f), .6f);
                b.Box(new Vector3(.04f, by + neck + bodyH * .1f + .12f, .33f), new Vector3(.025f, .18f, .025f), .6f);
            }
            return b.Make("Animal");
        }

        /// <summary>A timber longhouse, 1 long along z: wattle-and-daub walls under a steep thatched roof
        /// (accent), a doorway in the gable end, smoke hole at the ridge.</summary>
        public static Mesh Longhouse()
        {
            var b = new B();
            b.Box(new Vector3(0, .065f, 0), new Vector3(.32f, .13f, .9f), .85f);                  // walls
            b.Roof(Vector3.zero, .42f, 1f, .1f, .34f, 1f);                                         // thatch
            b.Box(new Vector3(0, .055f, .452f), new Vector3(.09f, .11f, .01f), .18f);            // doorway
            b.Box(new Vector3(0, .345f, -.1f), new Vector3(.04f, .03f, .07f), .3f);              // smoke hole
            return b.Make("Longhouse");
        }

        /// <summary>A granary on posts, 1 long: raised floor, plank walls, thatch.</summary>
        public static Mesh Granary()
        {
            var b = new B();
            foreach (var x in new[] { -.3f, .3f })
                foreach (var z in new[] { -.36f, .36f })
                    b.Box(new Vector3(x, .14f, z), new Vector3(.07f, .28f, .07f), .6f);              // posts
            b.Box(new Vector3(0, .3f, 0), new Vector3(.74f, .05f, .9f), .7f);                     // floor
            b.Box(new Vector3(0, .45f, 0), new Vector3(.66f, .26f, .82f), .85f);                  // walls
            b.Roof(new Vector3(0, 0, 0), .86f, 1f, .56f, .9f, 1f);
            return b.Make("Granary");
        }

        /// <summary>A mine head: a timber windlass over the shaft, with a little roof against the rain.</summary>
        public static Mesh MineHead()
        {
            var b = new B();
            foreach (var x in new[] { -.42f, .42f })
            {
                b.Box(new Vector3(x, .32f, -.2f), new Vector3(.08f, .64f, .08f), .55f);           // trestle legs
                b.Box(new Vector3(x, .32f, .2f), new Vector3(.08f, .64f, .08f), .55f);
            }
            b.Box(new Vector3(0, .58f, 0), new Vector3(1f, .1f, .1f), .7f);                       // the winding drum
            b.Box(new Vector3(0, .02f, 0), new Vector3(.7f, .04f, .7f), .35f);                    // the shaft collar
            b.Roof(new Vector3(0, 0, 0), .9f, .7f, .7f, .95f, .9f);
            return b.Make("MineHead");
        }

        /// <summary>Four metres of defences along z: an earth bank with a low hedge of stakes, a palisade of
        /// sharpened posts, or a stone wall with a walk and crenels. Gates are a pair of posts and a lintel.</summary>
        public static Mesh Wall(WallKind k)
        {
            var b = new B();
            if (k == WallKind.Bank)
            {
                b.Box(new Vector3(0, .06f, 0), new Vector3(.5f, .12f, 1.02f), .5f);
                for (int i = 0; i < 4; i++) b.Box(new Vector3(0, .17f, -.375f + i * .25f), new Vector3(.04f, .14f, .04f), .55f);
            }
            else if (k == WallKind.Palisade)
            {
                for (int i = 0; i < 9; i++)
                {
                    float z = -.45f + i * .1125f, h = .62f + (i * 37 % 5) * .02f;
                    b.Box(new Vector3(0, h * .5f, z), new Vector3(.09f, h, .1f), .55f + (i % 3) * .04f);
                    b.Cone(new Vector3(0, h, z), .055f, .07f, 4, .5f);
                }
                b.Box(new Vector3(-.08f, .48f, 0), new Vector3(.04f, .05f, 1.0f), .45f);   // a rail behind
            }
            else
            {
                b.Box(new Vector3(0, .38f, 0), new Vector3(.36f, .76f, 1.02f), .82f);
                for (int i = 0; i < 3; i++) b.Box(new Vector3(.12f, .83f, -.33f + i * .33f), new Vector3(.12f, .14f, .18f), .8f);
            }
            return b.Make("Wall" + k);
        }

        public static Mesh Gate()
        {
            var b = new B();
            b.Box(new Vector3(0, .45f, -.48f), new Vector3(.16f, .9f, .14f), .5f);
            b.Box(new Vector3(0, .45f, .48f), new Vector3(.16f, .9f, .14f), .5f);
            b.Box(new Vector3(0, .92f, 0), new Vector3(.18f, .1f, 1.1f), .55f);
            return b.Make("Gate");
        }

        /// <summary>A watchtower: four tall posts, a platform with a rail and a little roof; or a round stone tower.</summary>
        public static Mesh Tower(bool stone)
        {
            var b = new B();
            if (!stone)
            {
                foreach (var x in new[] { -.16f, .16f }) foreach (var z in new[] { -.16f, .16f }) b.Box(new Vector3(x, .5f, z), new Vector3(.05f, 1f, .05f), .55f);
                b.Box(new Vector3(0, .82f, 0), new Vector3(.46f, .04f, .46f), .6f);
                b.Box(new Vector3(0, .9f, .22f), new Vector3(.46f, .1f, .02f), .55f); b.Box(new Vector3(0, .9f, -.22f), new Vector3(.46f, .1f, .02f), .55f);
                b.Roof(new Vector3(0, 0, 0), .5f, .5f, 1.02f, 1.18f, .9f);
            }
            else
            {
                b.Cone(new Vector3(0, 0, 0), .26f, .0001f, 10, .8f);
                for (int i = 0; i < 10; i++)
                {
                    float a = i * Mathf.PI * 2 / 10;
                    b.Box(new Vector3(Mathf.Cos(a) * .22f, .5f, Mathf.Sin(a) * .22f), new Vector3(.15f, 1f, .15f), .8f + (i % 2) * .05f);
                    if (i % 2 == 0) b.Box(new Vector3(Mathf.Cos(a) * .22f, 1.06f, Mathf.Sin(a) * .22f), new Vector3(.12f, .12f, .12f), .78f);
                }
                b.Box(new Vector3(0, .98f, 0), new Vector3(.42f, .04f, .42f), .7f);
            }
            return b.Make(stone ? "StoneTower" : "Watchtower");
        }

        /// <summary>Four metres of bridge along z, deck at y = 0: a plank deck on log stringers with a rail, carried
        /// on a pair of posts driven into the bed; or a stone deck with parapets on a pier with cutwaters.</summary>
        public static Mesh Bridge(bool stone)
        {
            var b = new B();
            if (!stone)
            {
                b.Box(new Vector3(0, -.02f, 0), new Vector3(.62f, .04f, 1.01f), .85f);              // planks
                foreach (var x in new[] { -.22f, .22f }) b.Box(new Vector3(x, -.07f, 0), new Vector3(.07f, .07f, 1.02f), .6f);   // stringers
                foreach (var x in new[] { -.3f, .3f })
                {
                    b.Box(new Vector3(x, .14f, 0), new Vector3(.03f, .03f, 1.0f), .7f);               // hand rail
                    b.Box(new Vector3(x, .07f, -.45f), new Vector3(.035f, .16f, .035f), .65f);
                    b.Box(new Vector3(x, -.55f, -.45f), new Vector3(.07f, 1.0f, .07f), .5f);          // piles
                }
            }
            else
            {
                b.Box(new Vector3(0, -.05f, 0), new Vector3(.7f, .1f, 1.01f), .85f);                 // deck
                foreach (var x in new[] { -.32f, .32f }) b.Box(new Vector3(x, .09f, 0), new Vector3(.07f, .2f, 1.01f), .8f);   // parapets
                b.Box(new Vector3(0, -.65f, -.38f), new Vector3(.62f, 1.1f, .22f), .75f);           // pier
                b.Cone(new Vector3(0, -1.2f, -.38f), .22f, 1.1f, 4, .7f);                           // cutwater
            }
            return b.Make(stone ? "StoneBridge" : "Bridge");
        }

        /// <summary>A potter's kiln, 1 across: a domed clay oven with a stoke hole, beside a little thatched drying shed.</summary>
        public static Mesh Kiln()
        {
            var b = new B();
            b.Cone(new Vector3(.18f, 0, 0), .26f, .42f, 9, .8f);                                  // dome
            b.Box(new Vector3(.18f, .4f, 0), new Vector3(.07f, .1f, .07f), .3f);                   // vent
            b.Box(new Vector3(.18f, .06f, .25f), new Vector3(.1f, .1f, .04f), .15f);              // stoke hole
            foreach (var x in new[] { -.42f, -.08f }) foreach (var z in new[] { -.25f, .25f }) b.Box(new Vector3(x, .17f, z), new Vector3(.04f, .34f, .04f), .55f);
            b.Box(new Vector3(-.25f, .08f, 0), new Vector3(.3f, .06f, .4f), .7f);                // drying rack with pots
            b.Roof(new Vector3(-.25f, 0, 0), .44f, .62f, .32f, .5f, 1f);
            return b.Make("Kiln");
        }

        /// <summary>A smithy, 1 long: an open-sided shed with a stone hearth and bellows, and an anvil block in front.</summary>
        public static Mesh Smithy()
        {
            var b = new B();
            foreach (var x in new[] { -.24f, .24f }) foreach (var z in new[] { -.36f, 0f, .36f }) b.Box(new Vector3(x, .17f, z), new Vector3(.05f, .34f, .05f), .55f);
            b.Box(new Vector3(0, .1f, -.38f), new Vector3(.46f, .2f, .08f), .6f);                // back wall
            b.Box(new Vector3(0, .07f, -.18f), new Vector3(.22f, .14f, .2f), .75f);              // hearth
            b.Box(new Vector3(0, .26f, -.24f), new Vector3(.08f, .32f, .08f), .7f);              // chimney hood
            b.Box(new Vector3(.17f, .06f, -.12f), new Vector3(.1f, .05f, .14f), .4f);            // bellows
            b.Box(new Vector3(0, .05f, .2f), new Vector3(.08f, .1f, .12f), .35f);                // anvil
            b.Roof(Vector3.zero, .58f, .86f, .3f, .48f, 1f);
            return b.Make("Smithy");
        }

        /// <summary>A market, 1 across: a trodden square with a ring of stalls under awnings, and goods on the counters.</summary>
        public static Mesh Market()
        {
            var b = new B();
            for (int i = 0; i < 7; i++)
            {
                float a = i * Mathf.PI * 2 / 7 + .2f; var c = new Vector3(Mathf.Cos(a) * .38f, 0, Mathf.Sin(a) * .38f);
                var side = new Vector3(-Mathf.Sin(a), 0, Mathf.Cos(a)) * .055f;
                b.Box(c + Vector3.up * .028f, new Vector3(.11f, .056f, .11f), .7f);                                       // counter
                b.Box(c + Vector3.up * .065f + side * .4f, new Vector3(.045f, .025f, .045f), .5f + (i % 3) * .2f);         // goods
                b.Box(c + side + Vector3.up * .06f - c.normalized * .05f, new Vector3(.012f, .12f, .012f), .5f);          // awning posts
                b.Box(c - side + Vector3.up * .06f - c.normalized * .05f, new Vector3(.012f, .12f, .012f), .5f);
                b.Box(c + Vector3.up * .125f, new Vector3(.14f, .01f, .14f), .6f + (i % 4) * .13f);                     // awning
            }
            b.Box(new Vector3(0, .04f, 0), new Vector3(.06f, .08f, .06f), .6f);                                         // the well in the middle
            return b.Make("Market");
        }

        /// <summary>A boat, 1 long: a dugout or plank boat with a raised bow, low in the water.</summary>
        public static Mesh Boat()
        {
            var b = new B();
            b.Box(new Vector3(0, .02f, 0), new Vector3(.2f, .1f, .7f), .55f);                     // hull
            b.Box(new Vector3(0, .03f, .4f), new Vector3(.12f, .1f, .14f), .55f);                // bow
            b.Box(new Vector3(0, .06f, .5f), new Vector3(.05f, .08f, .08f), .5f);
            b.Box(new Vector3(0, .03f, -.4f), new Vector3(.13f, .09f, .12f), .55f);              // stern
            b.Box(new Vector3(0, .062f, 0), new Vector3(.16f, .02f, .62f), .3f);                 // the dark inside
            b.Box(new Vector3(.14f, .07f, .1f), new Vector3(.02f, .02f, .5f), .7f);              // an oar
            return b.Make("Boat");
        }

        /// <summary>A sailing ship, 1 long: a planked hull with raised stem and stern, a deck, one mast and a square sail.</summary>
        public static Mesh Ship()
        {
            var b = new B();
            b.Box(new Vector3(0, .03f, 0), new Vector3(.22f, .09f, .74f), .55f);                  // hull
            b.Box(new Vector3(0, .05f, .42f), new Vector3(.14f, .1f, .12f), .55f);                // bow
            b.Box(new Vector3(0, .1f, .5f), new Vector3(.04f, .12f, .06f), .5f);                  // stem post
            b.Box(new Vector3(0, .05f, -.42f), new Vector3(.15f, .1f, .12f), .55f);               // stern
            b.Box(new Vector3(0, .1f, -.49f), new Vector3(.04f, .11f, .05f), .5f);
            b.Box(new Vector3(0, .078f, 0), new Vector3(.19f, .012f, .7f), .75f);                 // deck
            b.Box(new Vector3(0, .3f, .04f), new Vector3(.018f, .46f, .018f), .45f);              // mast
            b.Box(new Vector3(0, .5f, .04f), new Vector3(.34f, .015f, .015f), .45f);              // yard
            b.Box(new Vector3(0, .33f, .055f), new Vector3(.32f, .32f, .008f), .95f, 2);          // the sail
            b.Box(new Vector3(.09f, .1f, -.46f), new Vector3(.012f, .04f, .14f), .5f);            // steering oar
            return b.Make("Ship");
        }

        /// <summary>A boatyard, 1 across: a slipway into the water, a hull on its stocks, a plank stack and an open shed.</summary>
        public static Mesh Boatyard()
        {
            var b = new B();
            b.Box(new Vector3(0, .01f, .1f), new Vector3(.22f, .02f, .8f), .55f);                 // the slipway of logs
            for (int i = 0; i < 5; i++) b.Box(new Vector3(0, .025f, -.2f + i * .14f), new Vector3(.26f, .02f, .03f), .45f);
            b.Box(new Vector3(0, .07f, 0), new Vector3(.13f, .07f, .42f), .6f, 2);                // a new hull, pale planks
            b.Box(new Vector3(0, .1f, .23f), new Vector3(.03f, .08f, .04f), .55f, 2);
            b.Box(new Vector3(.3f, .04f, -.2f), new Vector3(.16f, .08f, .3f), .65f);              // planks stacked to season
            for (int i = 0; i < 4; i++) b.Box(new Vector3(-.33f + (i % 2) * .22f, .08f, -.28f + (i / 2) * .3f), new Vector3(.025f, .16f, .025f), .45f);
            b.Roof(new Vector3(-.22f, 0, -.13f), .28f, .38f, .16f, .26f, .6f, 0);                // the shed roof
            return b.Make("Boatyard");
        }

        /// <summary>A burial mound, 1 across: a low grassy barrow with a ring of kerb stones and a stone-lined entrance.</summary>
        public static Mesh Barrow()
        {
            var b = new B();
            b.Cone(Vector3.zero, .42f, .16f, 14, .85f);
            b.Cone(new Vector3(0, .1f, 0), .26f, .08f, 12, .9f);
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.PI * 2 / 16;
                b.Box(new Vector3(Mathf.Cos(a) * .46f, .015f, Mathf.Sin(a) * .46f), new Vector3(.035f, .03f, .035f), .55f, 1);
            }
            b.Box(new Vector3(0, .03f, .44f), new Vector3(.08f, .06f, .06f), .3f, 1);
            return b.Make("Barrow");
        }

        /// <summary>A circle of standing stones, 1 across, with a taller pair framing the midwinter sunrise.</summary>
        public static Mesh StoneCircle()
        {
            var b = new B();
            for (int i = 0; i < 14; i++)
            {
                float a = i * Mathf.PI * 2 / 14, h = .1f + (i * 37 % 5) * .012f;
                b.Box(new Vector3(Mathf.Cos(a) * .44f, h * .5f, Mathf.Sin(a) * .44f), new Vector3(.045f, h, .03f), .75f + (i % 3) * .06f);
            }
            b.Box(new Vector3(-.06f, .1f, .5f), new Vector3(.05f, .2f, .04f), .8f);
            b.Box(new Vector3(.06f, .1f, .5f), new Vector3(.05f, .2f, .04f), .8f);
            b.Box(new Vector3(0, .21f, .5f), new Vector3(.19f, .035f, .05f), .78f);
            b.Box(new Vector3(0, .02f, 0), new Vector3(.07f, .04f, .12f), .7f);   // the altar stone
            return b.Make("StoneCircle");
        }

        /// <summary>A timber shrine, 1 long: a carved post before a small hall with a steep thatched roof.</summary>
        public static Mesh Shrine()
        {
            var b = new B();
            b.Box(new Vector3(0, .02f, 0), new Vector3(.5f, .04f, .7f), .6f);                     // a raised floor
            b.Box(new Vector3(0, .14f, -.05f), new Vector3(.36f, .2f, .5f), .8f);                // walls
            b.Roof(new Vector3(0, 0, -.05f), .5f, .64f, .22f, .55f, 1f);
            b.Box(new Vector3(0, .12f, .21f), new Vector3(.1f, .16f, .01f), .15f);               // the door
            b.Box(new Vector3(0, .3f, .42f), new Vector3(.05f, .6f, .05f), .55f);                // carved post
            b.Box(new Vector3(0, .56f, .42f), new Vector3(.1f, .08f, .08f), .5f);
            return b.Make("Shrine");
        }

        /// <summary>A cremation ground, 1 across: a ring of low kerb stones around a scorched floor and a stacked pyre.</summary>
        public static Mesh PyreGround()
        {
            var b = new B();
            for (int i = 0; i < 18; i++)
            {
                float a = i * Mathf.PI * 2 / 18;
                b.Box(new Vector3(Mathf.Cos(a) * .44f, .02f, Mathf.Sin(a) * .44f), new Vector3(.06f, .04f, .05f), .75f);
            }
            b.Box(new Vector3(0, .004f, 0), new Vector3(.62f, .008f, .62f), .18f);              // burnt ground
            for (int k = 0; k < 4; k++)                                                          // the pyre: crossed logs
                b.Box(new Vector3(0, .02f + k * .035f, 0), k % 2 == 0 ? new Vector3(.24f, .03f, .05f) : new Vector3(.05f, .03f, .24f), .4f);
            return b.Make("PyreGround");
        }

        /// <summary>A stone ship, 1 long: standing stones set in the outline of a boat, tallest at stem and stern.</summary>
        public static Mesh ShipSetting()
        {
            var b = new B();
            const int K = 20;
            for (int i = 0; i < K; i++)
            {
                float a = i * Mathf.PI * 2 / K, z = Mathf.Cos(a) * .5f, x = Mathf.Sin(a) * .17f * (1 - Mathf.Pow(Mathf.Abs(Mathf.Cos(a)), 3) * .9f);
                float h = .05f + .09f * Mathf.Pow(Mathf.Abs(Mathf.Cos(a)), 4);
                b.Box(new Vector3(x, h * .5f, z), new Vector3(.035f, h, .035f), .72f + (i % 3) * .05f);
            }
            return b.Make("ShipSetting");
        }

        /// <summary>A stone row, 1 long: standing stones in a line toward the sunrise, smaller as it goes.</summary>
        public static Mesh StoneRow()
        {
            var b = new B();
            for (int r = -1; r <= 1; r += 2)
                for (int i = 0; i < 9; i++)
                {
                    float z = -.5f + i * .125f, h = .16f - i * .013f;
                    b.Box(new Vector3(r * .07f, h * .5f, z), new Vector3(.04f, h, .03f), .74f + (i % 2) * .06f);
                }
            return b.Make("StoneRow");
        }

        /// <summary>A sky platform, 1 across: a raised timber platform where the dead are laid out under the sky.</summary>
        public static Mesh SkyPlatform()
        {
            var b = new B();
            foreach (var x in new[] { -.16f, .16f })
                foreach (var z in new[] { -.22f, .22f })
                    b.Box(new Vector3(x, .14f, z), new Vector3(.03f, .28f, .03f), .5f);
            b.Box(new Vector3(0, .29f, 0), new Vector3(.4f, .025f, .52f), .55f);
            b.Box(new Vector3(0, .31f, 0), new Vector3(.12f, .02f, .3f), .7f);                  // a bundle wrapped in hide
            b.Box(new Vector3(0, .38f, .26f), new Vector3(.02f, .16f, .02f), .45f);              // a pole with feathers
            return b.Make("SkyPlatform");
        }

        /// <summary>A stone temple, 1 long: a stepped platform, a ring of columns and a pitched stone roof.</summary>
        public static Mesh Temple()
        {
            var b = new B();
            b.Box(new Vector3(0, .02f, 0), new Vector3(.62f, .04f, .9f), .7f);
            b.Box(new Vector3(0, .06f, 0), new Vector3(.54f, .04f, .82f), .78f);
            b.Box(new Vector3(0, .17f, -.08f), new Vector3(.32f, .18f, .5f), .9f);              // the inner room
            for (int i = 0; i < 6; i++)
                foreach (var x in new[] { -.22f, .22f })
                    b.Box(new Vector3(x, .17f, -.33f + i * .13f), new Vector3(.04f, .18f, .04f), .95f);
            b.Roof(Vector3.zero, .58f, .86f, .26f, .4f, .85f, 0);
            return b.Make("Temple");
        }

        /// <summary>An image of a god in precious metal, 1 tall, on a plinth.</summary>
        public static Mesh Idol()
        {
            var b = new B();
            b.Box(new Vector3(0, .1f, 0), new Vector3(.5f, .2f, .5f), .55f);
            b.Box(new Vector3(0, .45f, 0), new Vector3(.26f, .5f, .2f), 1f);
            b.Box(new Vector3(0, .8f, 0), new Vector3(.18f, .2f, .18f), 1f);
            b.Cone(new Vector3(0, .9f, 0), .16f, .14f, 6, 1.1f);
            return b.Make("Idol");
        }

        /// <summary>A campfire: a ring of stones and glowing embers.</summary>
        public static Mesh Fire()
        {
            var b = new B();
            for (int i = 0; i < 7; i++)
            {
                float a = i * Mathf.PI * 2 / 7;
                b.Box(new Vector3(Mathf.Cos(a) * .45f, .08f, Mathf.Sin(a) * .45f), new Vector3(.18f, .16f, .18f), .5f);
            }
            b.Cone(new Vector3(0, .02f, 0), .28f, .7f, 5, 1f, 1);
            return b.Make("Campfire");
        }
    }
}
