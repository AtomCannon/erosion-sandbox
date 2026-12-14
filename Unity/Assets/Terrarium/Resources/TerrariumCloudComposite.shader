// Lays the clouds, ray-marched at half the screen's resolution, over the frame. Clouds are soft
// everywhere, so a quarter of the pixels look the same and cost a quarter as much.
Shader "Terrarium/CloudComposite"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" }
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"

            Texture2D _CloudRT;
            SamplerState sampler_linear_clamp;
            float4 _CloudRT_TexelSize;
            float _FlipY;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            // one triangle that covers the screen, whatever mesh and matrix it is drawn with
            v2f vert(uint id : SV_VertexID)
            {
                v2f o;
                float2 p = float2((id << 1) & 2, id & 2);
                o.pos = float4(p * 2 - 1, 0, 1);
                o.uv = p;
                if (_ProjectionParams.x < 0) o.uv.y = 1 - o.uv.y;
                if (_FlipY > 0.5) o.uv.y = 1 - o.uv.y;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                // a soft 4-tap so the half-size pixels never show as blocks
                float2 d = _CloudRT_TexelSize.xy * 0.5;
                float4 c = _CloudRT.SampleLevel(sampler_linear_clamp, i.uv + float2(-d.x, -d.y), 0)
                         + _CloudRT.SampleLevel(sampler_linear_clamp, i.uv + float2( d.x, -d.y), 0)
                         + _CloudRT.SampleLevel(sampler_linear_clamp, i.uv + float2(-d.x,  d.y), 0)
                         + _CloudRT.SampleLevel(sampler_linear_clamp, i.uv + float2( d.x,  d.y), 0);
                c *= 0.25;
                if (c.a < 0.002) discard;
                return c;
            }
            ENDHLSL
        }
    }
}
