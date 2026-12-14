// Rain and snow: thin, short, semi-transparent streaks animated entirely on the GPU.
// Width is set in screen pixels, so drops stay fine at every zoom level. Each streak shows only where
// the clouds above it are raining (the atmosphere's rain field), as snow where the air is below freezing.
Shader "Terrarium/Rain"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" }
        Pass
        {
            ZWrite Off Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "TerrariumCommon.hlsl"

            float4 _RainBox;    // centre xyz, horizontal size
            float4 _RainParam;  // amount 0..1, snow 0..1, time, box height
            float4 _RainWind;   // wind x, wind z, perspective pixel-per-distance factor, orthographic pixel size

            // pos + rw = four random numbers (0..1) per streak, uv = corner (x: -1/1 across, y: 0 head / 1 tail)
            struct appdata { float3 pos : POSITION; float2 uv : TEXCOORD0; float2 rw : TEXCOORD1; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float a : TEXCOORD1; float snow : TEXCOORD2; };

            v2f vert(appdata v)
            {
                v2f o;
                float4 r = float4(v.pos, v.rw.x);
                float amount = _RainParam.x, t = _RainParam.z, bh = _RainParam.w;
                float size = _RainBox.w;
                // where would this streak be? (the streak drifts, so look it up from its column)
                float2 col0 = _RainBox.xz + (frac(r.xz + t * _RainWind.xy / size) - 0.5) * size;
                float2 auv = (col0 + _TN * 0.5) / _TN;
                float rainHere = _TAir.SampleLevel(sampler_linear_clamp, auv, 0).z;
                float gy = _TD.SampleLevel(sampler_linear_clamp, auv, 0).x;
                float snow = (_TTempSea - 0.0065 * (gy - _TSea)) < 0.5 ? 1 : 0;
                amount = saturate(rainHere / 6) * amount;
                float fall = lerp(26, 2.2, snow) * (0.85 + 0.3 * frac(r.w * 7.31));
                float3 vel = float3(_RainWind.x, -fall, _RainWind.y);
                if (snow > 0.5) vel.xz += float2(sin(t * 1.3 + r.w * 40), cos(t * 1.1 + r.w * 31)) * 0.6;
                float3 q;
                q.y = frac(r.y - t * fall / bh) - 0.5;
                q.x = frac(r.x + t * vel.x / size) - 0.5;   // drift with the wind
                q.z = frac(r.z + t * vel.z / size) - 0.5;
                float3 pos = _RainBox.xyz + float3(q.x * size, q.y * bh, q.z * size);
                float3 dir = normalize(vel);
                float dist = max(1, length(_WorldSpaceCameraPos - pos));
                float px = _RainWind.w > 0 ? _RainWind.w : dist * _RainWind.z;   // world units per screen pixel here
                float len = snow > 0.5 ? px * 2.2 : max(px * 10, length(vel) * 0.022);
                float wid = snow > 0.5 ? px * 2.0 : px * 0.7;
                float3 viewDir = _TView;
                float3 side = normalize(cross(dir, viewDir));
                float3 w = pos - dir * len * v.uv.y + side * wid * 0.5 * v.uv.x;
                float vis = step(r.w, amount) * step(abs(pos.x), _TN * 0.5) * step(abs(pos.z), _TN * 0.5) * step(0.03, amount);   // only over the map, under rain
                float edgeFade = smoothstep(0.5, 0.35, abs(q.x)) * smoothstep(0.5, 0.35, abs(q.z)) * smoothstep(0.5, 0.3, abs(q.y));
                o.a = vis * edgeFade * (snow > 0.5 ? 0.85 : 0.28);
                o.uv = v.uv; o.snow = snow;
                o.pos = mul(UNITY_MATRIX_VP, float4(w, 1));
                if (vis < 0.5) o.pos = float4(0, 0, -1, 1);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float snow = i.snow;
                float a = i.a;
                if (snow > 0.5) a *= saturate(1 - length(float2(i.uv.x, i.uv.y * 2 - 1)));
                else a *= (1 - abs(i.uv.x)) * smoothstep(1, 0.3, i.uv.y) * smoothstep(0, 0.15, i.uv.y);
                float3 c = snow > 0.5 ? float3(1, 1, 1) : float3(0.82, 0.88, 0.95);
                return float4(toOut(c * (0.75 + 0.25 * _TLight)), a);
            }
            ENDHLSL
        }
    }
}
