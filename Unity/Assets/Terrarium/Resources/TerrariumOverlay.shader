// Flat, see-through marks drawn over the finished frame in screen pixels: borders' companions in the
// civilization view (journey arcs, relation lines, settlement marks).
Shader "Terrarium/Overlay"
{
    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" }
        Pass
        {
            ZTest Always ZWrite Off Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 pos : POSITION; float4 col : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float4 col : COLOR; };
            v2f vert(appdata v)
            {
                v2f o; o.pos = UnityObjectToClipPos(v.pos);
                o.col = v.col;
            #ifndef UNITY_COLORSPACE_GAMMA
                o.col.rgb = GammaToLinearSpace(saturate(v.col.rgb));
            #endif
                return o;
            }
            float4 frag(v2f i) : SV_Target { return i.col; }
            ENDHLSL
        }
    }
}
