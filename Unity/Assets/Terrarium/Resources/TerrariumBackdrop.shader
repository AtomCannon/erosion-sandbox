// The space the world floats in: a pale, misty gallery light rather than a void. A soft vertical
// gradient, brighter behind the middle of the view, with slow drifting haze so it never feels like a
// flat colour. Dims a little under heavy cloud, and goes to a deep blue-grey for the night palette.
Shader "Terrarium/Backdrop"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Background" }
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "TerrariumCommon.hlsl"

            float4 _BackTop, _BackBottom, _BackGlow;   // display colours
            float _BackTime;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(uint id : SV_VertexID)
            {
                v2f o;
                float2 p = float2((id << 1) & 2, id & 2);
            #if UNITY_REVERSED_Z
                o.pos = float4(p * 2 - 1, 0.000001, 1);
            #else
                o.pos = float4(p * 2 - 1, 0.999999, 1);
            #endif
                o.uv = p;
                if (_ProjectionParams.x < 0) o.uv.y = 1 - o.uv.y;
                return o;
            }

            float fbm(float2 q)
            {
                float a = 0, w = 0.5;
                for (int i = 0; i < 4; i++) { a += w * tnoise(q); q = q * 2.03 + 17.1; w *= 0.5; }
                return a;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float3 c = lerp(_BackBottom.rgb, _BackTop.rgb, smoothstep(0.0, 1.0, uv.y));
                // a soft pool of light behind the middle of the view
                float2 d = (uv - float2(0.5, 0.56)) * float2(1.6, 1.0);
                c = lerp(c, _BackGlow.rgb, saturate(1 - dot(d, d) * 1.6) * _BackGlow.a);
                // slow haze: two layers of soft noise drifting past each other
                float t = _BackTime;
                float h = fbm(uv * float2(2.2, 1.3) + float2(t * 0.004, t * 0.0013)) * 0.6 + fbm(uv * float2(3.7, 2.1) - float2(t * 0.003, -t * 0.002)) * 0.4;
                c *= 0.975 + 0.05 * h;
                // a hint of grain so the gradient never bands on a big screen
                c += (frac(sin(dot(i.pos.xy, float2(12.9898, 78.233))) * 43758.5453) - 0.5) / 255.0;
                return float4(toOut(c), 1);
            }
            ENDHLSL
        }
    }
}
