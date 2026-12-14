// People, huts, animals and campfires. Each instance stands on the live terrain (its height is read from
// the simulation in the vertex shader), so nothing floats or sinks as the land changes. Seen from far
// away, models are scaled up to stay a few pixels tall, so a camp or a herd still reads as a mark.
Shader "Terrarium/Agent"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+20" }
        HLSLINCLUDE
            #pragma target 4.5
            #include "UnityCG.cginc"
            #define UNITY_INDIRECT_DRAW_ARGS IndirectDrawIndexedArgs
            #include "UnityIndirect.cginc"
            #include "TerrariumCommon.hlsl"

            struct Agent { float4 a; float4 b; };   // cell x, cell z, heading, size (m) | colour rgb, flags
            StructuredBuffer<Agent> _Agents;
            float _MinPixels;      // smallest drawn size, in pixels
            float _AgentCPP;       // cells per pixel at the camera's focus
            float _MaxBoost;       // the most a model may be scaled up
            float _Kind;           // 0 person, 1 hut, 2 animal, 3 fire, 4 building (accent = thatch), 5 bridge piece

            struct appdata { float3 pos : POSITION; float3 nor : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 nor : TEXCOORD0;
                float4 col : TEXCOORD1;   // albedo, accent
                float2 lit : TEXCOORD2;   // light, emission
            };

            float groundAt(float2 cell) { return _TD.SampleLevel(sampler_linear_clamp, (cell + 0.5) / _TN, 0).x; }
            float4 _TBridgeEnds[64];   // bank ends of each bridge (cells), for people crossing
            // deck height (m) of a bridge from bank A to bank B at a point: rests on both banks, arches a little
            float deckAt(float2 A, float2 B, float2 cell)
            {
                float2 ab = B - A; float len2 = max(dot(ab, ab), 1e-4);
                float t = saturate(dot(cell - A, ab) / len2);
                return lerp(groundAt(A), groundAt(B), t) + 0.35 + 4 * t * (1 - t) * (0.6 + sqrt(len2) * 6.0 * 0.012);
            }

            v2f vert(appdata v, uint svInstanceID : SV_InstanceID)
            {
                InitIndirectDrawArgs(0);
                Agent ag = _Agents[GetIndirectInstanceID(svInstanceID)];
                v2f o;
                float2 at = ag.a.xy; float yawA = ag.a.z, sizeM = ag.a.w; float3 rgb = ag.b.rgb; float flag = ag.b.w;
                bool bridge = _Kind > 4.5;
                float2 A = ag.a.xy, B = ag.a.zw;
                if (bridge)
                {
                    // a bridge piece: a = the two bank ends (cells), b = (place along 0..1, length m, stone)
                    at = lerp(A, B, ag.b.x); yawA = atan2(B.x - A.x, B.y - A.y); sizeM = ag.b.y;
                    rgb = ag.b.z > 0.5 ? float3(0.64, 0.62, 0.58) : float3(0.50, 0.39, 0.27);
                }
                float sizeCells = sizeM / 6.0;                                           // metres to cells
                float boost = clamp(_MinPixels * _AgentCPP / max(sizeCells, 1e-3), 1.0, _MaxBoost);
                float s = sizeCells * boost;
                float ca = cos(yawA), sa = sin(yawA);
                float3 lp = v.pos;
                lp.xz = float2(ca * lp.x + sa * lp.z, -sa * lp.x + ca * lp.z);
                float2 uv = (at + 0.5) / _TN;
                float4 dd = _TD.SampleLevel(sampler_linear_clamp, uv, 0);
                // flags: 0 on the ground, 2 afloat, 3 wading (stands in the water, head above)
                float gm = dd.x;
                if (flag > 1.5 && flag < 2.5) gm = max(dd.x, dd.y - 0.05);
                else if (flag > 9.5) { float4 e = _TBridgeEnds[(int)(flag - 10 + 0.5)]; gm = deckAt(e.xy, e.zw, at) + 0.05; }   // crossing a bridge
                else if (flag > 2.5 && flag < 3.5) gm = max(dd.x, dd.y - 1.0);
                if (flag > 3.5 && flag < 5.5) lp.y *= saturate(flag - 4.0);   // a wall in disrepair: lower as it falls
                float3 base = float3(at.x - _TN * 0.5, gm * _TVEX, at.y - _TN * 0.5);
                float3 wp = base + lp * s;
                if (bridge)
                {
                    // one deck from bank to bank: every vertex finds its own place along the span, so the deck
                    // is continuous, rests on both banks, and arches a little; it never moves with the water
                    float deck = deckAt(A, B, wp.xz + _TN * 0.5);
                    wp.y = deck * _TVEX + lp.y * s;
                    base.y = deck * _TVEX;
                }
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                float3 n = v.nor; n.xz = float2(ca * n.x + sa * n.z, -sa * n.x + ca * n.z);
                o.nor = n;
                float3 c = rgb * v.uv.x;
                if (_Kind < 0.5 && v.uv.y > 0.5) c = float3(0.72, 0.52, 0.38) * (0.85 + 0.25 * frac(sizeM * 13.7));   // faces and hands
                if (_Kind > 0.5 && _Kind < 1.5 && v.uv.y > 1.5) c = float3(0.86, 0.80, 0.66) * v.uv.x;   // sail cloth and new-cut planks
                if (_Kind > 3.5 && _Kind < 4.5 && v.uv.y > 0.5)
                {
                    // thatch, a little different on every roof, white under lying snow
                    c = float3(0.58, 0.48, 0.30) * v.uv.x * (0.85 + 0.3 * frac(at.x * 0.137 + at.y * 0.071));
                    float snow = _TL2.SampleLevel(sampler_linear_clamp, uv, 0).w;
                    c = lerp(c, float3(0.9, 0.92, 0.95), smoothstep(0.002, 0.02, snow) * 0.85);
                }
                o.col = float4(c, v.uv.y);
                float sh = tshade(base + float3(0, 0.5, 0));
                o.lit = float2(sh, _Kind > 2.5 && _Kind < 3.5 && v.uv.y > 0.5 ? 1 : 0);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.nor);
                float3 c = i.col.rgb;
                if (i.lit.y > 0.5)
                {
                    // embers: flicker, and glow brighter as the light fades
                    float fl = 0.75 + 0.25 * sin(_TT * 23.0 + i.pos.x * 0.07) * sin(_TT * 17.0 + i.pos.y * 0.05);
                    return float4(toOut(float3(1.6, 0.62, 0.16) * fl * (1.2 + 1.5 * (1 - _TLight))), 1);
                }
                float dif = saturate(dot(n, _TSun) * 0.7 + 0.3);
                float3 lit = c * (float3(1, 0.92, 0.78) * 1.1 * dif * i.lit.x + float3(0.46, 0.58, 0.72) * 0.55 * (0.7 + 0.3 * n.y));
                lit *= 0.82 + 0.18 * _TLight;
                return float4(toOut(lit), 1);
            }
        ENDHLSL

        Pass
        {
            ZWrite On Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment depthFrag
            float4 depthFrag(v2f i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
