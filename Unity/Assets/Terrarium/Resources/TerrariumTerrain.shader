// Layered terrain surface, displaced on the GPU from the simulation textures.
// Drawn per chunk with a level-of-detail mesh; works in URP and the built-in pipeline.
Shader "Terrarium/Terrain"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        HLSLINCLUDE
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "TerrariumCommon.hlsl"
            Texture2D<float4> _TSt;               // what people made: kind, field id lo/hi, path wear
            StructuredBuffer<float4> _TFields;    // per field: cover, stage, furrow direction, growth
            float KindW(float4 s, float k) { return abs(s.x * 255 - k) < 0.5 ? 1 : 0; }
            uint FieldId(float4 s) { return (uint)round(s.y * 255) + 256 * (uint)round(s.z * 255); }
            Texture2D<float4> _TCivA, _TCivB;     // civilization view: people's colour, war | lead over the runner-up, strength
            float _TCivView;

            struct appdata { float3 pos : POSITION; float2 uv : TEXCOORD0; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wpos : TEXCOORD0;
                float3 nor : TEXCOORD1;
                float4 mat : TEXCOORD2;   // rock, clay, gravel, sand weights
                float4 misc : TEXCOORD3;  // silt weight, ao, height, snow
                float3 info : TEXCOORD4;  // veg, wet, water depth
            };

            float H(int2 q) { return tload(_TD, q).x; }

            v2f vert(appdata v)
            {
                v2f o;
                float stp = _Chunk.z;
                float2 cell = min(_Chunk.xy + v.pos.xz, _TN - 1);
                int2 p = int2(cell);
                float4 a = tload(_TL1, p), b = tload(_TL2, p);
                float d = tload(_TW, p).x;
                float h = tload(_TD, p).x;   // ground + snowpack drawn with thickness + glacier ice (tapered at the margins)
                int s = (int)stp;
                o.nor = normalize(float3((H(p - int2(s, 0)) - H(p + int2(s, 0))) * _TVEX / stp, 2,
                                         (H(p - int2(0, s)) - H(p + int2(0, s))) * _TVEX / stp));
                float s4 = smoothstep(0, 0.6, b.x) * 0.85, s3 = smoothstep(0, 0.2, a.w) * (1 - s4), r = 1 - s4 - s3;
                float s2 = smoothstep(0, 0.2, a.z) * r; r -= s2;
                float s1 = smoothstep(0, 0.2, a.y) * r; r -= s1;
                o.mat = float4(max(r, 0), s1, s2, s3);
                float ao = 0;
                int2 O8[8] = { int2(1, 0), int2(-1, 0), int2(0, 1), int2(0, -1), int2(1, 1), int2(-1, 1), int2(1, -1), int2(-1, -1) };
                for (int i = 0; i < 8; i++) ao += max(0, H(p + O8[i] * 3) - h) + 0.5 * max(0, H(p + O8[i] * 9) - h);
                o.misc = float4(s4, clamp(1 - ao * _TVEX * 0.01, 0.4, 1), h, b.w);
                o.info = float3(b.y, b.z, d);
                float3 w = tworld(cell, h);
                if (v.uv.x > 0.5) w.y -= 2 * stp + 1;   // skirt hides cracks between detail levels
                o.wpos = w;
                o.pos = mul(UNITY_MATRIX_VP, float4(w, 1));
                return o;
            }

            float caus(float2 p)
            {
                p *= 0.55;
                float a = tnoise(p + float2(_TT * 0.31, _TT * 0.19)), b = tnoise(p * 1.37 - float2(_TT * 0.23, -_TT * 0.29));
                return pow(1 - abs(a - b), 9);
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.nor);
                float2 xz = i.wpos.xz;
                float2 xr = float2(xz.x * 0.8 - xz.y * 0.6, xz.x * 0.6 + xz.y * 0.8);   // turned off the grid so no lattice shows
                float n1 = tgnoise(xz * 0.31), n2 = tgnoise(xr * 1.6), n3 = tnoise(xr * 7 + 17.3);
                float nz = n1 * 0.5 + n2 * 0.3 + n3 * 0.2;
                // bedrock: type and ore bodies at this point's elevation, sampled smoothly so veins have clean edges
                float2 guv = (xz + _TN * 0.5) / _TN;
                float4 g1 = _TG1.SampleLevel(sampler_linear_clamp, guv, 0), g2 = _TG2.SampleLevel(sampler_linear_clamp, guv, 0), g3 = _TG3.SampleLevel(sampler_linear_clamp, guv, 0);
                float yE = i.wpos.y / _TVEX + (tnoise(xz * 0.13) - 0.5) * 3.0 + (n2 - 0.5) * 0.6;   // bedding contacts wander a little
                float bf, bid, bth; int band = rockBand(yE, g1, g3, bf, bid, bth);
                float glint;
                float3 rock = oreTint(rockColour(band, bf, bid, bth, g3.x, xz, yE), depositAt(yE, g1, g2, g3), xz, glint);
                float3 clay = float3(0.66, 0.41, 0.30) * (0.9 + 0.2 * nz);
                float3 grav = lerp(float3(0.46, 0.44, 0.40), float3(0.66, 0.62, 0.55), step(0.55, tnoise(xz * 5.3))) * (0.85 + 0.2 * n3);
                float3 sand = float3(0.92, 0.80, 0.60) * (0.92 + 0.12 * nz);
                float3 silt = float3(0.68, 0.58, 0.43) * (0.9 + 0.15 * nz);
                float3 col = rock * i.mat.x + clay * i.mat.y + grav * i.mat.z + sand * i.mat.w + silt * i.misc.x;
                // plants: meadow, scrub, and the litter and shade under woods
                float4 pv = _TV.SampleLevel(sampler_linear_clamp, guv, 0);
                col = lerp(col, _TGrass * (0.75 + 0.45 * nz), smoothstep(0.04, 0.5, pv.x) * 0.93);
                float shrubN = smoothstep(0.4, 0.7, tnoise(xz * 1.3) * 0.55 + n3 * 0.25 + pv.y * 0.6);
                col = lerp(col, lerp(float3(0.27, 0.33, 0.18), _TGrass * 0.6, 0.3) * (0.8 + 0.35 * n2), saturate(pv.y * 1.3) * shrubN);
                float tw = saturate((pv.z + pv.w) * 1.1);
                float3 litter = lerp(float3(0.33, 0.27, 0.17), float3(0.25, 0.22, 0.16), pv.w / (pv.z + pv.w + 1e-3)) * (0.8 + 0.35 * nz);
                if (_TTrees > 0.5) { col = lerp(col, litter, smoothstep(0.1, 0.7, tw) * 0.8); col *= 1 - tw * 0.35; }
                else
                {
                    // seen from far off, a wood is its canopy
                    float3 bare = float3(0.36, 0.31, 0.27);
                    float3 broad = lerp(bare, lerp(_TLeaf.rgb, float3(0.78, 0.48, 0.16), _TAutumn * 0.8), saturate(_TLeaf.a * 1.3));
                    float3 canopy = lerp(broad, float3(0.15, 0.25, 0.17), pv.w / (pv.z + pv.w + 1e-3)) * (0.8 + 0.3 * n2);
                    canopy = lerp(canopy, float3(0.88, 0.9, 0.93), smoothstep(0.001, 0.025, i.misc.w) * 0.6);
                    col = lerp(col, canopy, smoothstep(0.05, 0.6, tw) * 0.92);
                }
                // what people made: fields with their furrows and crops, house floors and yards, paths and roads
                float roadW = 0;
                {
                    float2 cf = xz + _TN * 0.5;                                  // cells
                    float2 b0 = floor(cf - 0.5), fr = cf - 0.5 - b0;
                    int2 q = int2(b0);
                    float4 s00 = _TSt.Load(int3(q, 0)), s10 = _TSt.Load(int3(q + int2(1, 0), 0));
                    float4 s01 = _TSt.Load(int3(q + int2(0, 1), 0)), s11 = _TSt.Load(int3(q + int2(1, 1), 0));
                    float rag = (n3 - 0.5) * 0.3 + (n2 - 0.5) * 0.25;              // edges follow no ruler
                    float wf = lerp(lerp(KindW(s00, 1), KindW(s10, 1), fr.x), lerp(KindW(s01, 1), KindW(s11, 1), fr.x), fr.y);
                    float wy = lerp(lerp(KindW(s00, 4) + KindW(s00, 5), KindW(s10, 4) + KindW(s10, 5), fr.x),
                                    lerp(KindW(s01, 4) + KindW(s01, 5), KindW(s11, 4) + KindW(s11, 5), fr.x), fr.y);
                    if (wf > 0.01)
                    {
                        // the field this point belongs to: the nearest field cell of the four
                        float4 sf = s00; float bd = 9;
                        float2 offs[4] = { float2(0, 0), float2(1, 0), float2(0, 1), float2(1, 1) };
                        float4 ss[4] = { s00, s10, s01, s11 };
                        [unroll] for (int k = 0; k < 4; k++) { float d = length(fr - offs[k]); if (KindW(ss[k], 1) > 0.5 && d < bd) { bd = d; sf = ss[k]; } }
                        uint fid = FieldId(sf);
                        float4 fd = _TFields[fid];
                        // this field alone, so neighbouring fields keep a strip of grass between them
                        float same[4]; [unroll] for (int k2 = 0; k2 < 4; k2++) same[k2] = KindW(ss[k2], 1) * (FieldId(ss[k2]) == fid ? 1 : 0);
                        float wsame = lerp(lerp(same[0], same[1], fr.x), lerp(same[2], same[3], fr.x), fr.y);
                        float stage = fd.y, growth = fd.w;
                        float across = dot(cf, float2(sin(fd.z), -cos(fd.z))) * 6.0;   // furrows about a metre apart
                        float fur = 0.5 + 0.5 * sin(across * 6.2831853);
                        fur = lerp(fur, 0.5, saturate(fwidth(across) * 1.5));          // fade out when smaller than a pixel
                        float3 soilC = float3(0.40, 0.30, 0.21) * (0.85 + 0.2 * nz);
                        float3 fc;
                        if (stage < 0.5) fc = lerp(_TGrass * 0.9, float3(0.56, 0.52, 0.30), 0.4) * (0.8 + 0.35 * nz);      // resting: grass and weeds
                        else if (stage < 1.5) fc = soilC * (0.78 + 0.4 * fur);                                         // hoed
                        else if (stage < 2.5)
                        {
                            float3 young = float3(0.33, 0.52, 0.18), tall = float3(0.40, 0.54, 0.19), gold = float3(0.58, 0.46, 0.18);
                            float3 crop = growth < 0.6 ? lerp(young, tall, growth / 0.6) : lerp(tall, gold, smoothstep(0.65, 1.0, growth));
                            float closed = smoothstep(0.3, 0.6, growth);                    // rows close over the soil
                            fc = lerp(soilC, crop * (0.85 + 0.25 * n3), lerp(fur * saturate(growth * 3), 1, closed));
                        }
                        else if (stage < 3.5) fc = float3(0.62, 0.49, 0.19) * (0.85 + 0.25 * nz) * (0.9 + 0.12 * fur);    // ripe: colours here are linear, so wheat gold sits low in blue
                        else fc = lerp(float3(0.52, 0.42, 0.22), soilC, 0.2 + 0.3 * fur) * (0.9 + 0.15 * nz);              // stubble
                        float m = wsame + rag;
                        col = lerp(col, fc, smoothstep(0.42, 0.58, m));
                        col = lerp(col, _TGrass * 0.72, smoothstep(0.15, 0.38, m) * (1 - smoothstep(0.42, 0.58, m)) * 0.7);   // a grassy balk
                    }
                    col = lerp(col, float3(0.26, 0.19, 0.12) * (0.85 + 0.25 * nz), smoothstep(0.35, 0.65, wy + rag) * 0.9);   // floors and yards: trodden earth
                    // roads: packed gravel, and in town stone setts with their joints
                    float wg = lerp(lerp(KindW(s00, 6), KindW(s10, 6), fr.x), lerp(KindW(s01, 6), KindW(s11, 6), fr.x), fr.y);
                    float wpv = lerp(lerp(KindW(s00, 7), KindW(s10, 7), fr.x), lerp(KindW(s01, 7), KindW(s11, 7), fr.x), fr.y);
                    float3 gravelC = float3(0.47, 0.42, 0.34) * (0.85 + 0.3 * n3);
                    float2 sett = frac(cf * 4.0); float jw = fwidth(cf.x * 4.0);
                    float joint = (1 - smoothstep(0.0, 0.08 + jw, min(min(sett.x, 1 - sett.x), min(sett.y, 1 - sett.y)))) * saturate(1.5 - jw * 2);
                    float3 pavedC = float3(0.45, 0.44, 0.41) * (0.85 + 0.25 * thash(floor(cf * 4.0))) * (1 - 0.35 * joint);
                    col = lerp(col, gravelC, smoothstep(0.3, 0.6, wg + rag * 0.3) * 0.9);
                    col = lerp(col, pavedC, smoothstep(0.3, 0.6, wpv + rag * 0.2));
                    roadW = saturate(wg + wpv);
                    float wear = _TSt.SampleLevel(sampler_linear_clamp, guv, 0).w;
                    col = lerp(col, float3(0.30, 0.23, 0.15) * (0.85 + 0.2 * n3), smoothstep(0.12, 0.55, wear + rag * 0.4) * 0.8);   // paths
                }
                // burn scars: blackened ground and ash, greening over as grass returns
                float4 xx = _TX.SampleLevel(sampler_linear_clamp, guv, 0);
                float3 charC = lerp(float3(0.045, 0.04, 0.037), float3(0.45, 0.44, 0.42), smoothstep(0.62, 0.8, n2) * 0.8);   // charcoal with drifts of grey ash
                charC = lerp(charC, float3(0.20, 0.16, 0.12), smoothstep(0.8, 0.3, xx.y) * 0.6);   // older scars weather to brown
                col = lerp(col, charC * (0.85 + 0.3 * nz), smoothstep(0.05, 0.45, xx.y) * 0.95 * (1 - smoothstep(0.3, 0.8, pv.x)));
                // mires: flat ground that never drains, sedge and peat
                float4 gq = _TQ.SampleLevel(sampler_linear_clamp, guv, 0);
                float bog = smoothstep(0.92, 1.0, gq.x / max(gq.y, 0.05)) * smoothstep(0.9, 0.98, n.y) * smoothstep(0.05, 0.4, pv.x) * smoothstep(0.5, 0.05, i.info.z);
                col = lerp(col, float3(0.36, 0.36, 0.20) * (0.75 + 0.4 * nz), bog * 0.55);
                col *= lerp(1, 0.66, saturate(i.info.y));
                float hh = i.misc.z;
                col *= lerp(0.8, 1, smoothstep(_TSea + _TTide - 0.2, _TSea + _TTide + 1.6, hh)) * (0.94 + 0.1 * smoothstep(_TSea + 3, _TSea + 9, hh));
                float dw = i.info.z;
                // glacier ice: blue-white, crevassed, grey where it carries rock debris
                float4 cx = _TC.SampleLevel(sampler_linear_clamp, guv, 0);
                float iceA = smoothstep(0.3, 2.5, cx.x);
                if (iceA > 0)
                {
                    float crev = smoothstep(0.035, 0, abs(tnoise(xz * float2(0.35, 1.4)) - 0.5)) * smoothstep(20, 60, cx.x);
                    float3 iceC = lerp(float3(0.80, 0.87, 0.92), float3(0.52, 0.66, 0.78), smoothstep(10, 120, cx.x)) * (0.92 + 0.1 * n2);
                    iceC = lerp(iceC, float3(0.25, 0.32, 0.38), crev * 0.7);
                    iceC = lerp(iceC, grav * 0.85, saturate(cx.y / max(cx.x, 0.2) * 10));
                    col = lerp(col, iceC, iceA);
                }
                col = lerp(col, float3(0.93, 0.95, 0.98) * (0.92 + 0.08 * n2), smoothstep(0.001, 0.025, i.misc.w + n3 * 0.004) * smoothstep(0.2, 0.6, n.y));
                col *= lerp(float3(1, 1, 1), float3(0.72, 0.9, 0.93), smoothstep(0, 2.5, dw));
                if (_TGeoView > 0.5)
                {
                    // bedrock as a map; loose cover is drawn as a pale wash so you can see what lies under it
                    float2 ore = depositAt(yE, g1, g2, g3);
                    float3 gm = geoMapColour(band, ore);
                    float cover = saturate(1 - i.mat.x);
                    col = lerp(gm, lerp(gm, float3(0.9, 0.9, 0.88), 0.55), cover * (ore.x > 0 ? 0.4 : 1));
                    col = lerp(col, float3(0.40, 0.62, 0.80), smoothstep(0.05, 0.6, dw));
                }
                if (_TMapView > 1.5 && _TMapView < 5.5 && _TGeoView < 0.5)
                {
                    // soil and forest maps in flat colours; water stays blue
                    float4 so = _TO.SampleLevel(sampler_linear_clamp, guv, 0);
                    float trees = pv.z + pv.w;
                    float3 mc;
                    if (_TMapView < 2.5) mc = rampPH(so.z);
                    else if (_TMapView < 3.5) mc = rampFert(saturate(so.y) * (0.55 + 0.45 * saturate(so.x)));
                    else if (_TMapView < 4.5) mc = trees > 0.12 ? rampAge(so.w / 300) : float3(0.72, 0.72, 0.70);
                    else
                    {
                        // which plants rule the ground: grass, scrub, broadleaf or conifer woods; bare rock and sand grey
                        float4 w4 = float4(pv.x, pv.y, pv.z, pv.w); float tot = w4.x + w4.y + w4.z + w4.w;
                        float3 bare = float3(0.70, 0.68, 0.64);
                        float3 mix = (w4.x * float3(0.85, 0.85, 0.40) + w4.y * float3(0.62, 0.55, 0.25) + w4.z * float3(0.35, 0.75, 0.30) + w4.w * float3(0.08, 0.40, 0.38)) / max(tot, 1e-3);
                        mc = lerp(bare, mix, smoothstep(0.05, 0.35, tot));
                    }
                    mc *= 0.88 + 0.12 * nz;
                    col = lerp(mc, float3(0.40, 0.62, 0.80), smoothstep(0.05, 0.6, dw));
                }
                float mapLit = 0;                                              // the map views light the land evenly, as a hillshade
                if (_TMapView > 5.5 && _TGeoView < 0.5)
                {
                    float above = hh - _TSea;
                    float ci = max(_TContour, 1);
                    float c1 = above / ci, c5 = above / (ci * 5);
                    float w1 = max(fwidth(c1), 1e-4), w5 = max(fwidth(c5), 1e-4);
                    float l1 = 1 - smoothstep(0.5, 1.4, abs(frac(c1 + 0.5) - 0.5) / w1);   // a line about a pixel wide at any zoom
                    float l5 = 1 - smoothstep(0.9, 2.0, abs(frac(c5 + 0.5) - 0.5) / w5);
                    l1 *= saturate(1.6 - w1 * 2.5);                                      // where lines would crowd into a smear, let them go
                    l5 *= saturate(1.6 - w5 * 2.5);
                    float wet = smoothstep(0.05, 0.5, dw);
                    float shore = (1 - smoothstep(0.6, 1.8, abs(dw - 0.15) / max(fwidth(dw), 1e-4))) * (1 - wet * 0.3);
                    if (_TMapView < 6.5)
                    {
                        // elevation: a heat ramp from the sea up to the peaks, contoured
                        float t = saturate(above / max(_TRelief, 1));
                        float3 e0 = float3(0.10, 0.35, 0.30), e1 = float3(0.30, 0.62, 0.25), e2 = float3(0.90, 0.85, 0.30),
                               e3 = float3(0.95, 0.55, 0.18), e4 = float3(0.80, 0.22, 0.15), e5 = float3(0.95, 0.92, 0.92);
                        float f = t * 5; float3 ec = f < 1 ? lerp(e0, e1, f) : f < 2 ? lerp(e1, e2, f - 1) : f < 3 ? lerp(e2, e3, f - 2) : f < 4 ? lerp(e3, e4, f - 3) : lerp(e4, e5, f - 4);
                        float3 ink = ec * 0.35;
                        col = ec;
                        col = lerp(col, ink, l1 * 0.55);
                        col = lerp(col, ink * 0.6, l5 * 0.85);
                        col = lerp(col, lerp(float3(0.30, 0.52, 0.72), float3(0.08, 0.20, 0.42), smoothstep(0.5, 25, dw)), wet);
                        col = lerp(col, float3(0.04, 0.10, 0.20), shore * 0.7);
                    }
                    else
                    {
                        // strategic: an old surveyor's map on parchment, inked contours, stippled woods, hachured cliffs
                        float t = saturate(above / max(_TRelief, 1));
                        float paper = 0.92 + 0.08 * nz + 0.05 * (tnoise(xz * 0.021) - 0.5);
                        float3 parch = lerp(float3(0.62, 0.60, 0.36), float3(0.74, 0.60, 0.38), smoothstep(0.0, 0.35, t));   // a faint green wash in the lowlands
                        parch = lerp(parch, float3(0.66, 0.50, 0.32), smoothstep(0.45, 0.95, t));                         // browner uplands
                        col = parch * paper;
                        float3 ink = float3(0.22, 0.13, 0.06);
                        // woods: a stipple of small rings where trees stand thick
                        float woods = smoothstep(0.25, 0.55, pv.z + pv.w);
                        float2 sc = xz * 0.22; float2 sid = floor(sc), sf = frac(sc) - 0.5;
                        float2 jit = (float2(thash(sid + 0.13), thash(sid + 7.7)) - 0.5) * 0.45;
                        float dd = length(sf - jit);
                        float sw = max(fwidth(sc.x), 1e-4);
                        float ring = (1 - smoothstep(0.5, 1.5, abs(dd - 0.2) / sw)) * saturate(1.5 - sw * 4);
                        col = lerp(col, float3(0.24, 0.30, 0.14), woods * 0.22);
                        col = lerp(col, float3(0.14, 0.20, 0.08), ring * woods * step(thash(sid + 3.1), 0.5 + 0.5 * woods) * 0.8);
                        // hachures: short strokes on steep ground
                        float steep = smoothstep(0.82, 0.55, n.y);
                        float hc = (xz.x - xz.y) * 0.7; float hw = max(fwidth(hc), 1e-4);
                        float hl = (1 - smoothstep(0.5, 1.3, abs(frac(hc) - 0.5) / hw)) * saturate(1.4 - hw * 3);
                        col = lerp(col, ink, hl * steep * 0.45);
                        col = lerp(col, ink, l1 * 0.35);
                        col = lerp(col, ink, l5 * 0.7);
                        col = lerp(col, float3(0.45, 0.16, 0.08), smoothstep(0.25, 0.6, roadW) * 0.75);   // roads in red ink
                        // fields and paths: a faint red-brown, as a surveyor marks cultivation
                        col = lerp(col, float3(0.55, 0.38, 0.22), smoothstep(0.3, 0.6, KindW(_TSt.SampleLevel(sampler_linear_clamp, guv, 0), 1)) * 0.25);
                        float3 sea = lerp(float3(0.42, 0.56, 0.58), float3(0.25, 0.40, 0.48), smoothstep(1, 30, dw)) * paper;
                        col = lerp(col, sea, wet);
                        col = lerp(col, float3(0.10, 0.18, 0.26), shore * 0.8);
                        // a darker vignette toward the map's edges, like old paper
                        float2 eg = abs(guv - 0.5) * 2;
                        col *= 1 - 0.28 * smoothstep(0.75, 1.0, max(eg.x, eg.y));
                    }
                    mapLit = 1;
                }
                if (_TCivView > 0.5)
                {
                    // a map of peoples: the land a little faded, each people's ground in its colour, borders drawn
                    float4 ca = _TCivA.SampleLevel(sampler_linear_clamp, guv, 0), cb = _TCivB.SampleLevel(sampler_linear_clamp, guv, 0);
                    float lum = dot(col, float3(0.3, 0.59, 0.11));
                    col = lerp(col, lum.xxx, 0.4);
                    float edgeF = min(cb.x, cb.y - 0.22);                       // zero on borders between peoples and at the edge of anyone's ground
                    float inside = smoothstep(0.0, 0.12, edgeF);
                    float3 tc = ca.rgb / max(max(ca.r, max(ca.g, ca.b)), 0.2) * 0.75;
                    col = lerp(col, tc, 0.42 * inside);
                    float w = 0.003 + fwidth(edgeF) * 1.8;                      // a line a pixel or two wide at any zoom
                    float bline = (1 - smoothstep(w * 0.5, w, abs(edgeF))) * smoothstep(0.08, 0.16, cb.y);
                    col = lerp(col, lerp(tc, float3(1, 1, 1), 0.45), bline * 0.9);
                    // ground two warring peoples both claim: red hatching
                    float hat = frac((xz.x + xz.y) * 0.035);
                    float hw = fwidth((xz.x + xz.y) * 0.035);
                    float stripe = smoothstep(0.5 - hw, 0.5 + hw, hat) * (1 - smoothstep(0.68 - hw, 0.68 + hw, hat));
                    col = lerp(col, float3(0.85, 0.12, 0.08), stripe * saturate(ca.a * 1.5) * 0.5);
                }
                float sh = tshade(i.wpos + n * 0.05);
                float dif = max(dot(n, _TSun), 0);
                // gold washed into gravel bars: rare specks that catch the sun
                float placer = _TP.SampleLevel(sampler_linear_clamp, guv, 0).z;
                float loose = i.mat.z + i.mat.w;
                float speck = step(1 - saturate(placer * 30) * 0.25, thash(floor(xz * 8.0) + 0.37)) * loose * step(dw, 0.3);
                float sparkle = (glint * i.mat.x + speck) * (0.55 + 0.45 * sin(_TT * 2.7 + thash(floor(xz * 7.0)) * 40.0));
                float3 lit = col * (float3(1, 0.92, 0.78) * 1.18 * dif * sh + float3(0.46, 0.58, 0.72) * 0.62 * i.misc.y * (0.6 + 0.4 * n.y) + float3(0.12, 0.09, 0.06) * (1 - n.y));
                if (dw > 0.02) lit += float3(0.75, 1, 0.95) * caus(xz) * 0.45 * exp(-dw * 0.4) * smoothstep(0.02, 0.15, dw) * sh;
                lit += float3(1.0, 0.82, 0.35) * sparkle * 1.6 * (0.3 + 0.7 * dif * sh);
                lit *= 0.82 + 0.18 * _TLight;
                if (mapLit > 0.5)
                {
                    // even light from the northwest, as on a printed map: no night, no cloud shadow
                    float3 hl = normalize(float3(-0.5, 0.75, 0.45));
                    lit = col * (0.62 + 0.5 * saturate(dot(n, hl)));
                }
                lit += col * _TFlash;
                // fire: glowing front and embers
                if (xx.x > 0.02) lit += float3(1.0, 0.33, 0.05) * xx.x * (1.4 + 1.2 * tnoise(xz * 3 + _TT * 4)) * (0.7 + 0.3 * sin(_TT * 9 + n3 * 20));
                lit = tmarks(lit, xz);
                return float4(toOut(lit), 1);
            }
        ENDHLSL

        Pass
        {
            ZWrite On Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDHLSL
        }
        // Depth for URP's depth prepass and depth priming
        Pass
        {
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment depthFrag
            float4 depthFrag(v2f i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
