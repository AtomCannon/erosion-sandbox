// Volumetric clouds, ray-marched through a box over the map. Where clouds are, how much water they
// hold and how strongly the air rises under them come from the atmosphere simulation (_TAir); a
// tiling 3D noise gives them their billows. Cloud bases sit at the condensation level (low in moist
// air, hugging the mountains), fair-weather clouds stay flat, convective clouds tower, and thick
// rain clouds go dark underneath. Mountains hide the clouds behind them.
Shader "Terrarium/Clouds"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" }
        Pass
        {
            ZWrite Off ZTest Always Cull Front
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "TerrariumCommon.hlsl"

            Texture3D<float> _CloudNoise;
            SamplerState sampler_linear_repeat;
            float4 _BoxMin, _BoxMax;   // world-space box the clouds live in
            float _Steps;
            float _Extinct;   // extinction per world unit at full density (lower = more see-through)

            struct appdata { float3 pos : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                float3 w = mul(unity_ObjectToWorld, float4(v.pos, 1)).xyz;
                o.wpos = w;
                o.pos = mul(UNITY_MATRIX_VP, float4(w, 1));
                return o;
            }

            float qsat(float t) { return 40 * exp(0.06 * (t - 20)); }

            // cloud density at a world point (0..1), and the ground height under it (world units)
            float density(float3 P, out float groundY, out float dark)
            {
                groundY = -1e5; dark = 0;
                float2 uv = (P.xz + _TN * 0.5) / _TN;
                if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1) return 0;
                float4 a = _TAir.SampleLevel(sampler_linear_clamp, uv, 0);
                groundY = _TD.SampleLevel(sampler_linear_clamp, uv, 0).x * _TVEX;
                float cloud = a.y;
                if (cloud < 0.02) return 0;
                float ym = P.y / _TVEX;
                float rh = saturate(a.x / qsat(_TTempSea));
                float base = _TSea + 300 + 1700 * (1 - rh);
                base = max(base, groundY / _TVEX + 60);
                if (ym < base) return 0;
                // noise in cells horizontally and metres / 6 vertically, riding on the wind
                float3 q = float3(P.x - _TCloudOff.x, ym / 6.0, P.z - _TCloudOff.y);
                float n = _CloudNoise.SampleLevel(sampler_linear_repeat, q / 300.0, 0);
                float n2 = _CloudNoise.SampleLevel(sampler_linear_repeat, q / 70.0 + 0.37, 0);
                float edge = smoothstep(0, 0.03, min(min(uv.x, uv.y), min(1 - uv.x, 1 - uv.y)));
                float cov = saturate(cloud * 0.6) * edge;
                // each column is as tall as the cloud is thick there, so thin edges stay low and
                // the middle of a cloud domes up; strong updrafts build towers
                float tower = saturate((a.w - 1.5) * 0.7);
                float thick = (250 + 650 * cov + 1700 * tower) * (0.55 + 0.6 * n);
                float hf = (ym - base) / thick;
                if (hf > 1) return 0;
                // columns narrow with height (rounded domes and cauliflower towers rather than straight walls)
                float shape = n * 0.72 + n2 * 0.28 - (1 - cov) * 0.85 - hf * (0.3 + 0.25 * tower) - hf * hf * 0.3;
                // fine wisps eat the edges, so a cloud thins out gradually instead of ending in a wall
                float n3 = _CloudNoise.SampleLevel(sampler_linear_repeat, q / 23.0 + 0.71, 0);
                shape -= (1 - n3) * 0.12 * saturate(1 - shape * 4);
                dark = saturate(cloud * 0.3 - 0.15) + 0.25 * tower;
                float d = saturate(shape * 1.8);
                d = d * d * (3 - 2 * d);                          // soft shoulder at the edges
                // thin, low-coverage cloud stays gauzy; only big wet cores get dense
                d *= 0.3 + 0.7 * saturate(cov * 1.4 + tower * 0.5);
                return d * smoothstep(0, 0.12, hf) * smoothstep(1, 0.7, hf);
            }

            float4 frag(v2f i) : SV_Target
            {
                float3 ro, rd;
                if (unity_OrthoParams.w > 0.5) { rd = -_TView; ro = i.wpos - rd * 20000; }
                else { ro = _WorldSpaceCameraPos; rd = normalize(i.wpos - ro); }
                float3 inv = 1 / rd;
                float3 t0 = (_BoxMin.xyz - ro) * inv, t1 = (_BoxMax.xyz - ro) * inv;
                float3 tn = min(t0, t1), tf = max(t0, t1);
                float ta = max(max(tn.x, tn.y), max(tn.z, 0)), tb = min(min(tf.x, tf.y), tf.z);
                if (tb <= ta) discard;
                int steps = (int)_Steps;
                float dt = (tb - ta) / steps;
                float jit = thash(i.pos.xy + frac(_TT * 7.0) * 17.0);
                float t = ta + dt * jit;
                float T = 1; float3 col = 0;
                float3 sunC = float3(1.0, 0.95, 0.86) * 1.25 * (0.55 + 0.45 * _TLight);
                float3 skyC = float3(0.62, 0.70, 0.80);
                [loop] for (int s = 0; s < steps; s++, t += dt)
                {
                    float3 P = ro + rd * t;
                    float gy, dark;
                    float d = density(P, gy, dark);
                    if (P.y < gy) break;                         // behind a mountain
                    if (d <= 0.001) continue;
                    // light reaching this point through the cloud toward the sun
                    float od = 0;
                    [unroll] for (int k = 1; k <= 4; k++)
                    {
                        float gy2, dk2;
                        od += density(P + _TSun * (k * k * 6.0), gy2, dk2);
                    }
                    float lightT = exp(-od * 0.7) * (1 - exp(-d * 4)) * 1.4 + exp(-od * 0.25) * 0.15;   // with a little powder brightening
                    float hfrac = saturate((P.y - _BoxMin.y) / (_BoxMax.y - _BoxMin.y));
                    float3 c = sunC * lightT + skyC * (0.45 + 0.35 * hfrac);
                    c *= 1 - 0.55 * dark;
                    float sig = d * _Extinct * dt;
                    float a = 1 - exp(-sig);
                    col += T * a * c;
                    T *= 1 - a;
                    if (T < 0.02) break;
                }
                float alpha = 1 - T;
                if (alpha < 0.003) discard;
                return float4(toOut(col / max(alpha, 1e-3)) * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
