// Trees placed on the GPU by TerrariumTrees.compute and drawn with one indirect call per kind.
// Broadleaf trees turn and drop their leaves with the seasons; conifers hold snow. Dead trees (negative
// size) stand grey and bare; kind 2 draws boulders.
Shader "Terrarium/Tree"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+10" }
        HLSLINCLUDE
            #pragma target 4.5
            #include "UnityCG.cginc"
            #define UNITY_INDIRECT_DRAW_ARGS IndirectDrawIndexedArgs
            #include "UnityIndirect.cginc"
            #include "TerrariumCommon.hlsl"

            float _Kind;       // 0 broadleaf, 1 conifer, 2 boulder
            struct Tree { float4 pos; float4 info; };   // x, y, z, size | rotation, shade, snow, hash
            StructuredBuffer<Tree> _Trees;

            struct appdata { float3 pos : POSITION; float3 nor : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 nor : TEXCOORD0;
                float4 col : TEXCOORD1;   // albedo, foliage flag
                float3 lit : TEXCOORD2;   // shadow, ambient occlusion, snow
            };

            v2f vert(appdata v, uint svInstanceID : SV_InstanceID)
            {
                InitIndirectDrawArgs(0);
                Tree tr = _Trees[GetIndirectInstanceID(svInstanceID)];
                v2f o;
                float size = abs(tr.pos.w), h2 = tr.info.w, h4 = frac(h2 * 7.31 + tr.info.x);
                bool dead = tr.pos.w < 0;
                float leaf = dead ? 0 : _Kind < 0.5 ? _TLeaf.a : 1;
                float crown = v.uv.x;
                float3 lp = v.pos;
                if (dead && crown > 0.5)
                {
                    // a snag: needles and leaves gone, a few broken branches on a grey trunk
                    lp.xz *= 0.28; lp.y = lerp(0.35, lp.y, 0.85);
                }
                else if (_Kind < 0.5 && crown > 0.5)
                {
                    // bare winter crowns shrink to a thin web of twigs
                    float k = lerp(0.55, 1, leaf);
                    lp.xz *= k; lp.y = lerp(0.45, lp.y, k);
                    lp += v.nor * (frac(sin(dot(floor(v.pos.xz * 40), float2(12.9, 78.2)) + h2 * 91.0) * 4375.5) - 0.5) * 0.06 * leaf;
                }
                // real sizes: broadleaf crowns about 10 m across and 20 m tall, conifers 7 m across and 26 m tall
                float W = (_Kind < 0.5 ? 10.0 / 0.84 : 7.0 / 0.72) * size * _TVEX / 1.15, Hh = (_Kind < 0.5 ? 20.0 : 26.0) * size * _TVEX;
                if (_Kind > 1.5) { W = size * 3.0 * _TVEX / 1.15; Hh = size * 3.0 * _TVEX; }   // boulders 1.5 to 5 m across
                float ang = tr.info.x, ca = cos(ang), sa = sin(ang);
                lp.xz = float2(ca * lp.x - sa * lp.z, sa * lp.x + ca * lp.z);
                float3 base = tr.pos.xyz;
                float sway = sin(_TT * 1.6 + base.x * 0.21 + base.z * 0.17) * 0.05 * lp.y * Hh * crown * (_TWind.z / 8 + 0.3);
                float3 wp = base + float3(lp.x * W + sway, lp.y * Hh, lp.z * W + sway * 0.6);
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                float3 n = v.nor; n.xz = float2(ca * n.x - sa * n.z, sa * n.x + ca * n.z);
                o.nor = normalize(n * float3(1 / W, 1 / Hh, 1 / W));

                float3 c;
                if (_Kind > 1.5) c = lerp(float3(0.50, 0.48, 0.45), float3(0.62, 0.57, 0.50), h2) * (0.8 + 0.3 * h4);
                else if (dead) c = float3(0.50, 0.47, 0.43) * (0.75 + 0.3 * h2);
                else if (crown < 0.5) c = float3(0.30, 0.24, 0.18) * (0.8 + 0.3 * h2);
                else if (_Kind < 0.5)
                {
                    float3 aut = h2 < 0.4 ? float3(0.80, 0.42, 0.12) : h2 < 0.7 ? float3(0.86, 0.66, 0.18) : float3(0.62, 0.20, 0.10);
                    c = lerp(_TLeaf.rgb * (0.85 + 0.3 * h4), aut, _TAutumn * (0.6 + 0.4 * h4));
                    c = lerp(float3(0.36, 0.31, 0.27), c, saturate(leaf * 1.3));
                }
                else c = float3(0.16, 0.27, 0.19) * (0.85 + 0.3 * h4);
                o.col = float4(c, crown);
                o.lit = float3(tr.info.y * tcloud(base) * _TLight, lerp(0.55, 1, saturate(lp.y)), tr.info.z * (_Kind > 1.5 ? 1 : crown));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.nor);
                float3 c = i.col.rgb;
                c = lerp(c, float3(0.92, 0.94, 0.97), i.lit.z * smoothstep(0.1, 0.6, n.y));
                float dif = saturate(dot(n, _TSun) * 0.7 + 0.3);
                float3 lit = c * (float3(1, 0.92, 0.78) * 1.1 * dif * i.lit.x + float3(0.46, 0.58, 0.72) * 0.55 * i.lit.y * (0.7 + 0.3 * n.y));
                lit *= 0.82 + 0.18 * _TLight;
                lit += c * _TFlash;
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
