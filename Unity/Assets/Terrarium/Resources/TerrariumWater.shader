// Water surface: depth-tinted, turbid where it carries sediment, flow ripples, foam and ice.
Shader "Terrarium/Water"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" }
        Pass
        {
            ZWrite Off Cull Back
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "TerrariumCommon.hlsl"

            struct appdata { float3 pos : POSITION; float2 uv : TEXCOORD0; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wpos : TEXCOORD0;
                float3 nor : TEXCOORD1;
                float4 wv : TEXCOORD2;    // depth, turbidity, foam, ice
                float2 vel : TEXCOORD3;
            };

            float sf(int2 q, float s0) { float4 e = tload(_TD, q); return (e.y - e.x) > 0.0015 ? e.y : s0; }

            v2f vert(appdata v)
            {
                v2f o;
                float stp = _Chunk.z; int s = (int)stp;
                float2 cell = min(_Chunk.xy + v.pos.xz, _TN - 1);
                int2 p = int2(cell);
                float4 w = tload(_TW, p), e = tload(_TD, p);
                float d = w.x, y = e.y;
                // a thin film on a slope still counts as wet, so a trickle reads as one ribbon of water
                // instead of beads where every other cell dips just under the cut-off
                if (d <= 0.0008)
                {
                    // dry vertex: pull to a wet neighbour's level so shorelines stay smooth
                    float m = -1e3;
                    for (int j = -1; j <= 1; j++)
                        for (int i = -1; i <= 1; i++)
                        {
                            float4 q = tload(_TD, p + int2(i, j) * s);
                            if (q.y - q.x > 0.0008) m = max(m, q.y);
                        }
                    y = m > -1e2 ? m : e.x - 0.25;
                }
                o.nor = normalize(float3((sf(p - int2(s, 0), y) - sf(p + int2(s, 0), y)) * _TVEX / stp, 2,
                                         (sf(p - int2(0, s), y) - sf(p + int2(0, s), y)) * _TVEX / stp));
                o.wv = float4(d, e.z, e.w, tload(_TS, p).w);
                o.vel = w.yz;
                float3 wp = tworld(cell, y);
                // chunk skirt vertices sit exactly on the surface, so their triangles vanish
                o.wpos = wp;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                return o;
            }

            // Flow ripples drift downstream at the speed the water is actually moving on screen
            // (two offset phases cross-fade so the pattern never visibly resets). Above about 3x real
            // time the drift is capped, so fast-forwarded rivers shimmer instead of strobing.
            float2 flowShift(float2 vv, float ph) { return vv * clamp(_TFlowRate, 0, 3) / 0.35 * ph; }
            float ripAt(float2 p, float2 o, float salt) { return tnoise((p - o) * 0.8 + salt) * 0.6 + tnoise((p - o) * 2.1 + salt + 3) * 0.4; }
            float rip(float2 p, float2 vv)
            {
                float ph = frac(_TT * 0.35), ph2 = frac(_TT * 0.35 + 0.5), w = abs(1 - 2 * ph);
                float a = ripAt(p, flowShift(vv, ph), 0), b = ripAt(p, flowShift(vv, ph2), 7);
                float still = tnoise(p * 0.55 + float2(_TT * 0.17, _TT * 0.11)) * 0.5 + tnoise(p * 1.6 - float2(_TT * 0.21, -_TT * 0.16)) * 0.5;
                float spd = length(vv) / _TVEX * 1.15;   // cells per second to metres per second
                return lerp(a, b, w) * min(1, spd * 0.25 + 0.1) + still * 0.18;
            }

            float4 frag(v2f i) : SV_Target
            {
                float vD = i.wv.x;
                if (vD < 0.0015) discard;
                float2 xz = i.wpos.xz;
                float r0 = rip(xz, i.vel), rx = rip(xz + float2(0.2, 0), i.vel), rz = rip(xz + float2(0, 0.2), i.vel);
                float3 n = normalize(i.nor + float3(r0 - rx, 0, r0 - rz) * 1.3);
                float3 V = _TView, L = _TSun;
                float sh = tshade(i.wpos + float3(0, 0.05, 0));
                float fr = 0.03 + 0.97 * pow(1 - max(dot(n, V), 0), 5);
                float3 wc = lerp(float3(0.32, 0.88, 0.80), float3(0.05, 0.46, 0.56), smoothstep(0.3, 8, vD));
                float tb = clamp(i.wv.y * 7, 0, 0.85);
                wc = lerp(wc, float3(0.63, 0.51, 0.34), tb);
                float al = 1 - exp(-vD * (0.42 + tb * 5)); al = lerp(0.14, 0.93, al);
                float3 R = reflect(-V, n);
                float3 sky = lerp(float3(0.80, 0.87, 0.92), float3(0.40, 0.60, 0.82), saturate(R.y));
                float3 col = wc * (float3(1, 0.95, 0.85) * (0.45 + 0.55 * max(dot(n, L), 0)) * lerp(0.5, 1, sh) + float3(0.18, 0.27, 0.32));
                col = lerp(col, sky, fr * 0.55);
                float spc = pow(max(dot(n, normalize(L + V)), 0), 180) * sh * 2.2;
                col += float3(1, 0.95, 0.85) * spc;
                float fn = tnoise(xz * 1.7 + float2(_TT * 0.25, _TT * 0.12)) * 0.65 + tnoise(xz * 5 - float2(_TT * 0.4, 0)) * 0.35;
                // whitewater: broken up, and only a faint lace on thin sheets of fast water
                float phf = frac(_TT * 0.35), wf = abs(1 - 2 * phf);
                float fine = lerp(tnoise((xz - flowShift(i.vel, phf)) * 9), tnoise((xz - flowShift(i.vel, frac(phf + 0.5))) * 9 + 5), wf);
                float fm = smoothstep(0.35, 0.9, i.wv.z * (0.4 + fn) * (0.7 + 0.6 * fine)) * lerp(0.3, 0.9, smoothstep(0.04, 0.45, vD));
                fm = max(fm, smoothstep(0.2, 0, vD) * smoothstep(0.45, 0.75, fn) * 0.6 * min(1, _TWave * 4) * smoothstep(1.2, 0.3, abs(i.wpos.y / _TVEX - _TSea - _TTide)));
                col = lerp(col, float3(0.97, 0.98, 0.96) * (0.72 + 0.28 * sh), fm);
                al = max(al, fm * 0.95);
                al *= smoothstep(0.0015, 0.03, vD);
                al = saturate(max(al, spc));
                // lake and river ice: starts as ragged skins and pans along the shore, dark and glassy
                // where it is young and clear, white only where snow has settled on it
                float inz = tnoise(xz * 0.09 + 3.1) * 0.6 + tnoise(xz * 0.31 + 8.7) * 0.4;
                float ic = smoothstep(0.1, 0.35, i.wv.w + (inz - 0.5) * 0.45 * (1 - smoothstep(0.75, 1, i.wv.w)));
                if (ic > 0)
                {
                    float cr = smoothstep(0.04, 0, abs(tnoise(xz * 0.5) - 0.5)) * 0.25 + smoothstep(0.03, 0, abs(tnoise(xz * 1.3 + 5) - 0.5)) * 0.15;
                    float3 clear = float3(0.36, 0.48, 0.55) * (0.7 + 0.3 * sh);
                    float3 white = float3(0.86, 0.92, 0.96) * (0.75 + 0.25 * sh);
                    float snowOn = smoothstep(0.55, 0.9, i.wv.w) * smoothstep(0.35, 0.7, inz + 0.15);
                    float3 icol = lerp(clear, white, max(snowOn, 0.25)) * (1 - cr * 0.6) + float3(0.9, 0.95, 1) * spc * 0.5;
                    col = lerp(col, icol, ic * 0.9); al = lerp(al, 0.9, ic);
                }
                if (_TWaterView > 2.5)
                {
                    // the strategic map: water as an inked wash, deeper blue offshore, no glare
                    float3 mc = lerp(float3(0.42, 0.56, 0.58), float3(0.25, 0.40, 0.48), smoothstep(1, 30, vD));
                    mc *= 0.94 + 0.06 * tnoise(xz * 0.4);
                    return float4(toOut(mc), smoothstep(0.0015, 0.12, vD) * 0.92);
                }
                if (_TWaterView > 0.5)
                {
                    float spd = length(i.vel) * 6.0;                       // cells per second to metres per second
                    float3 vc;
                    if (_TWaterView < 1.5)
                    {
                        // flow: colour by speed, with dashes that run downstream
                        vc = rampFlow(spd / 3.0);
                        float2 dir = spd > 0.02 ? normalize(i.vel) : float2(0, 0), perp = float2(-dir.y, dir.x);
                        float lane = smoothstep(0.32, 0.42, abs(frac(dot(xz, perp) * 0.35) - 0.5));
                        float dash = smoothstep(0.55, 0.75, frac(dot(xz, dir) * 0.18 - _TRT * (0.4 + spd * 0.5)));
                        vc = lerp(vc, float3(1, 1, 1), (1 - lane) * dash * smoothstep(0.03, 0.2, spd) * 0.75);
                    }
                    else
                    {
                        // temperature: the air at this height, colder where meltwater runs fast, steadier in deep lakes
                        float tC = _TTempSea - 0.0065 * (i.wpos.y / _TVEX - _TSea) - 2.5 * saturate(spd / 1.5);
                        tC = lerp(tC, 6.0, saturate((vD - 4) / 20) * 0.6);
                        tC = max(tC, 0);
                        vc = rampTemp(tC / 27.0);
                    }
                    col = vc * (0.85 + 0.15 * sh); al = max(al, 0.9);
                }
                col *= 0.82 + 0.18 * _TLight;
                col += _TFlash * 0.6;
                col = tmarks(col, xz);
                return float4(toOut(col), al);
            }
            ENDHLSL
        }
    }
}
