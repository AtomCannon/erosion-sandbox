// Cut-away sides of the diorama: show the layered strata, and the water column where water meets an edge.
Shader "Terrarium/Skirt"
{
    Properties { _Mode ("Mode (0 earth, 1 water)", Float) = 0 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" }
        Pass
        {
            ZWrite On Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "TerrariumCommon.hlsl"
            float _Mode;
            float _SkirtBase;   // world height of the slab's underside (below the sea datum)

            // pos.xz = cell, uv.x = bottom flag, uv2 = outward normal (x, z)
            struct appdata { float3 pos : POSITION; float2 uv : TEXCOORD0; float2 nr : TEXCOORD1; };
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; float4 cut : TEXCOORD1; float2 top : TEXCOORD2; float2 nr : TEXCOORD3; float4 g1 : TEXCOORD4; float4 g2 : TEXCOORD5; float4 g3 : TEXCOORD6; };

            v2f vert(appdata v)
            {
                v2f o;
                int2 p = tcl(int2(v.pos.xz));
                float4 a = tload(_TL1, p), b = tload(_TL2, p);
                float h = a.x + a.y + a.z + a.w + b.x;
                float d = tload(_TW, p).x;
                o.cut = float4(a.x, a.x + a.y, a.x + a.y + a.z, a.x + a.y + a.z + a.w) * _TVEX;
                o.top = float2(h * _TVEX, d * _TVEX);
                o.g1 = tload(_TG1, p); o.g2 = tload(_TG2, p); o.g3 = tload(_TG3, p);
                float y;
                if (_Mode < 0.5) y = v.uv.x > 0.5 ? _SkirtBase : h * _TVEX;
                else y = (v.uv.x > 0.5 ? h : h + (d > 0.004 ? d : 0)) * _TVEX;
                float3 w = float3(v.pos.x - _TN * 0.5 + v.nr.x * 0.5, y, v.pos.z - _TN * 0.5 + v.nr.y * 0.5);
                o.wpos = w; o.nr = v.nr;
                o.pos = mul(UNITY_MATRIX_VP, float4(w, 1));
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 n = float3(i.nr.x, 0, i.nr.y);
                float y = i.wpos.y;
                float dif = max(dot(n, _TSun), 0);
                if (_Mode > 0.5)
                {
                    float dep = i.top.x + i.top.y - y;
                    float3 c = lerp(float3(0.27, 0.80, 0.75), float3(0.04, 0.33, 0.42), smoothstep(0, 14, dep));
                    return float4(toOut(c * (0.55 + 0.45 * dif)), 0.78);
                }
                float u = i.wpos.x * i.nr.y + i.wpos.z * i.nr.x;
                float nz = tnoise(float2(u * 0.4, y * 2)) * 0.5 + tnoise(float2(u * 2, y * 7)) * 0.5;
                float3 c;
                // the slab goes well down below the valley floor, like a core cut from the earth: the beds
                // carry on downward, and at the bottom an old dark basement of crystalline rock
                float depth01 = saturate(y / min(_SkirtBase, -1));             // 0 at the datum, 1 at the underside
                float basement = 0.64 + 0.07 * tnoise(float2(u * 0.05, 3.1)) + 0.03 * tnoise(float2(u * 0.3, 7.7));
                if (y < 0 && depth01 > basement)
                {
                    float sheen = tnoise(float2(u * 0.7, y * 0.9));
                    c = lerp(float3(0.20, 0.21, 0.23), float3(0.30, 0.30, 0.31), sheen) * (0.85 + 0.25 * nz);
                    c = lerp(c, float3(0.36, 0.33, 0.30), smoothstep(0.03, 0, depth01 - basement) * 0.6);   // weathered contact
                }
                else if (y < i.cut.x)
                {
                    float yE = y / _TVEX, bf, bid, bth; int band = rockBand(yE, i.g1, i.g3, bf, bid, bth); float gl;
                    float2 ore = depositAt(yE, i.g1, i.g2, i.g3);
                    c = oreTint(rockColour(band, bf, bid, bth, i.g3.x, float2(u, yE * 0.5), yE), ore, float2(u, yE * 0.5), gl) * 0.9;
                    if (_TGeoView > 0.5) c = geoMapColour(band, ore) * 0.85;
                }
                else if (y < i.cut.y) c = float3(0.62, 0.38, 0.27) * (0.85 + 0.25 * nz);
                else if (y < i.cut.z) c = lerp(float3(0.42, 0.40, 0.36), float3(0.62, 0.58, 0.52), step(0.55, tnoise(float2(u, y) * 4)));
                else if (y < i.cut.w) c = float3(0.88, 0.76, 0.56) * (0.88 + 0.18 * nz);
                else c = float3(0.50, 0.43, 0.34) * (0.9 + 0.15 * nz);
                float edge = smoothstep(0.25, 0, i.top.x - y);
                c = lerp(c, c * 1.15, edge);
                // soft, even light on the cut faces (a wrapped sun, as in a gallery), a little dimmer with depth
                float wrap = dot(n, _TSun) * 0.5 + 0.5;
                c *= lerp(0.78, 1.0, 1 - depth01);
                return float4(toOut(c * (float3(1, 0.94, 0.84) * wrap * 0.95 + float3(0.52, 0.55, 0.60) * 0.42)), 1);
            }
            ENDHLSL
        }
    }
}
