#ifndef TERRARIUM_COMMON
#define TERRARIUM_COMMON

// Global state set by TerrariumSim each frame (Shader.SetGlobal*).
Texture2D<float4> _TL1, _TL2, _TW, _TS, _TD;
SamplerState sampler_linear_clamp;
int _TN;
float _TSea, _TTide, _TWave, _TT, _TRT, _TLight, _TCloud, _TFlash, _TVEX;
float3 _TSun, _TGrass, _TView;   // _TView points from the scene toward the camera
float4 _TBrush;   // world x, z, radius, visible

// Per-draw (MaterialPropertyBlock): chunk origin in cells and vertex step.
float4 _Chunk;    // origin x, origin z, step, unused

int2 tcl(int2 p) { return clamp(p, int2(0, 0), int2(_TN - 1, _TN - 1)); }
float4 tload(Texture2D<float4> t, int2 p) { return t.Load(int3(tcl(p), 0)); }

float thash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
float tnoise(float2 p)
{
    float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
    return lerp(lerp(thash(i), thash(i + float2(1, 0)), f.x), lerp(thash(i + float2(0, 1)), thash(i + 1), f.x), f.y);
}
// Smooth gradient noise (no grid artefacts when stretched over hundreds of cells), roughly 0..1.
float tgnoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * f * (f * (f * 6 - 15) + 10);
    float a0 = thash(i) * 6.2831853, a1 = thash(i + float2(1, 0)) * 6.2831853, a2 = thash(i + float2(0, 1)) * 6.2831853, a3 = thash(i + 1) * 6.2831853;
    float g00 = dot(float2(cos(a0), sin(a0)), f), g10 = dot(float2(cos(a1), sin(a1)), f - float2(1, 0));
    float g01 = dot(float2(cos(a2), sin(a2)), f - float2(0, 1)), g11 = dot(float2(cos(a3), sin(a3)), f - 1);
    return lerp(lerp(g00, g10, u.x), lerp(g01, g11, u.x), u.y) * 0.9 + 0.5;
}
float tcloud(float2 xz)
{
    float2 w = float2(_TRT * 0.018, _TRT * 0.011);
    float n = tgnoise(xz * 0.006 + w) * 0.55 + tgnoise(xz * 0.014 - w * 1.6 + 3.1) * 0.3 + tgnoise(xz * 0.04 + w * 2 + 7.7) * 0.15;
    return 1 - _TCloud * 0.6 * smoothstep(0.45, 0.7, n);
}
// Soft shadow by marching toward the sun over the height texture.
float tshade(float3 p)
{
    float s = 1, t = 0.5; float n = _TN;
    [loop] for (int i = 0; i < 32; i++)
    {
        float3 q = p + _TSun * t;
        float2 uv = (q.xz + n * 0.5 + 0.5) / n;
        if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1 || q.y > 140) break;
        float h = _TD.SampleLevel(sampler_linear_clamp, uv, 0).x * _TVEX;
        s = min(s, saturate((q.y - h) / (0.09 * t) + 0.2));
        if (s < 0.02) break;
        t += 0.6 + t * 0.13;
    }
    return s * tcloud(p.xz) * _TLight;
}
float3 tmarks(float3 col, float2 xz)
{
    if (_TBrush.w > 0)
    {
        float bd = length(xz - _TBrush.xy);
        col = lerp(col, float3(1, 0.97, 0.88), smoothstep(0.55 + _TBrush.z * 0.01, 0, abs(bd - _TBrush.z)) * 0.8);
    }
    return col;
}
// Grid cell (in cells) to world position, plus terrain height.
float3 tworld(float2 cell, float h) { return float3(cell.x - _TN * 0.5, h * _TVEX, cell.y - _TN * 0.5); }
// Colours are authored in display (sRGB) space; convert when the project renders in linear space.
float3 toOut(float3 c)
{
#ifndef UNITY_COLORSPACE_GAMMA
    c = pow(max(c, 0), 2.2);
#endif
    return c;
}
#endif
