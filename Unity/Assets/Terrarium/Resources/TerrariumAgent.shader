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
            float _Kind;           // 0 person, 1 hut, 2 animal, 3 fire, 4 building (accent = thatch)

            struct appdata { float3 pos : POSITION; float3 nor : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 nor : TEXCOORD0;
                float4 col : TEXCOORD1;   // albedo, accent
                float2 lit : TEXCOORD2;   // light, emission
            };

            v2f vert(appdata v, uint svInstanceID : SV_InstanceID)
            {
                InitIndirectDrawArgs(0);
                Agent ag = _Agents[GetIndirectInstanceID(svInstanceID)];
                v2f o;
                float sizeCells = ag.a.w / 6.0;                                          // metres to cells
                float boost = clamp(_MinPixels * _AgentCPP / max(sizeCells, 1e-3), 1.0, _MaxBoost);
                float s = sizeCells * boost;
                float ca = cos(ag.a.z), sa = sin(ag.a.z);
                float3 lp = v.pos;
                lp.xz = float2(ca * lp.x + sa * lp.z, -sa * lp.x + ca * lp.z);
                float2 uv = (ag.a.xy + 0.5) / _TN;
                float4 dd = _TD.SampleLevel(sampler_linear_clamp, uv, 0);
                // flags: 0 on the ground, 1 a bridge deck above the water, 2 afloat, 3 wading (stands in the water, head above)
                float flag = ag.b.w, gm = dd.x;
                if (flag > 0.5 && flag < 1.5) gm = max(dd.x + 0.15, dd.y + 1.4);
                else if (flag > 1.5 && flag < 2.5) gm = max(dd.x, dd.y - 0.05);
                else if (flag > 2.5) gm = max(dd.x, dd.y - 1.0);
                float gy = gm * _TVEX;
                float3 base = float3(ag.a.x - _TN * 0.5, gy, ag.a.y - _TN * 0.5);
                float3 wp = base + lp * s;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                float3 n = v.nor; n.xz = float2(ca * n.x + sa * n.z, -sa * n.x + ca * n.z);
                o.nor = n;
                float3 c = ag.b.rgb * v.uv.x;
                if (_Kind < 0.5 && v.uv.y > 0.5) c = float3(0.72, 0.52, 0.38) * (0.85 + 0.25 * frac(ag.a.w * 13.7));   // faces and hands
                if (_Kind > 3.5 && v.uv.y > 0.5)
                {
                    // thatch, a little different on every roof, white under lying snow
                    c = float3(0.58, 0.48, 0.30) * v.uv.x * (0.85 + 0.3 * frac(ag.a.x * 0.137 + ag.a.y * 0.071));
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
