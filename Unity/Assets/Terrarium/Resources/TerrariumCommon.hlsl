#ifndef TERRARIUM_COMMON
#define TERRARIUM_COMMON
#include "TerrariumGeo.hlsl"

// Global state set by TerrariumSim each frame (Shader.SetGlobal*).
Texture2D<float4> _TL1, _TL2, _TW, _TS, _TD, _TP, _TG1, _TG2, _TG3, _TV, _TQ;
Texture2D<float4> _TC;      // glacier ice (m), debris in the ice, boulder cover, permafrost
Texture2D<float4> _TX;      // fire burning, burn scar or disturbance, standing dead trees, dryness
Texture2D<float4> _TO;      // soil organic matter, nutrients, pH, stand age
Texture2D<float4> _TMicro;  // sunshine factor, local relief, exposure, cold-air pool depth
Texture2D<float4> _TAir;    // vapour (mm), cloud water (mm), rain (mm/h), lift (m/s) on a 256 grid
float _TTempSea, _TRelief;
float4 _TWind;              // direction x, z, speed (m/s), weather time (s)
float4 _TCloudOff;          // how far the wind has carried the clouds (cells)
SamplerState sampler_linear_clamp;
int _TN;
float _TSea, _TTide, _TWave, _TT, _TRT, _TLight, _TCloud, _TFlash, _TVEX;
float3 _TSun, _TGrass, _TView;   // _TView points from the scene toward the camera
float4 _TBrush;   // world x, z, radius, visible
float _TMaxY;     // world height above every peak (shadow march stops there)
float _TGeoView;
float _TMapView;   // 0 natural, 2 soil pH, 3 soil fertility, 4 forest age, 5 tree type, 6 elevation, 7 strategic (geology has its own switch)
float _TContour;   // contour interval in metres for the elevation and strategic maps
float _TMapOre;    // geology: 0 shows every ore; 1..6 picks out one (flint, coal, iron, copper, tin, gold)
float _TWaterView; // 0 natural, 1 flow speed and direction, 2 water temperature, 3 drawn as on a map

// colour ramps for the map views (the same stops are drawn in the map key)
float3 ramp6(float t, float3 a, float3 b, float3 c, float3 d, float3 e, float3 f)
{
    t = saturate(t) * 5; float k = frac(t); int i = (int)min(floor(t), 4);
    return i == 0 ? lerp(a, b, k) : i == 1 ? lerp(b, c, k) : i == 2 ? lerp(c, d, k) : i == 3 ? lerp(d, e, k) : lerp(e, f, k);
}
float3 rampPH(float ph) { return ramp6((ph - 4) / 5, float3(0.80, 0.20, 0.15), float3(0.95, 0.55, 0.15), float3(0.95, 0.90, 0.35), float3(0.45, 0.78, 0.35), float3(0.25, 0.55, 0.85), float3(0.45, 0.30, 0.70)); }
float3 rampFert(float t) { return ramp6(t, float3(0.55, 0.40, 0.28), float3(0.68, 0.55, 0.33), float3(0.80, 0.75, 0.40), float3(0.60, 0.72, 0.33), float3(0.38, 0.66, 0.26), float3(0.20, 0.60, 0.20)); }
float3 rampAge(float t) { return ramp6(t, float3(0.80, 0.92, 0.55), float3(0.45, 0.75, 0.35), float3(0.25, 0.62, 0.28), float3(0.15, 0.50, 0.25), float3(0.08, 0.38, 0.26), float3(0.05, 0.25, 0.25)); }
float3 rampFlow(float t) { return ramp6(t, float3(0.10, 0.20, 0.55), float3(0.15, 0.65, 0.85), float3(0.55, 0.85, 0.65), float3(0.95, 0.90, 0.30), float3(0.95, 0.55, 0.20), float3(0.90, 0.25, 0.15)); }
float3 rampTemp(float t) { return ramp6(t, float3(0.45, 0.35, 0.80), float3(0.20, 0.60, 0.90), float3(0.30, 0.80, 0.70), float3(0.30, 0.80, 0.45), float3(0.95, 0.85, 0.30), float3(0.95, 0.45, 0.20)); }
float4 _TLeaf;    // broadleaf foliage colour (rgb) and how much is on the trees (a)
float _TAutumn;
float _TTrees;
float _TFlowRate;  // simulated seconds per real second, for drifting surface textures    // 1 when trees are drawn as models; otherwise the terrain paints the canopy   // 0..1 how far autumn colours have turned  // 1 = prospector's map: bedrock and ore bodies in flat colours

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
// Shadows of the clouds overhead: look up the cloud field toward the sun at cloud height.
float tcloud(float3 p)
{
    float cy = (_TSea + 1700) * _TVEX;
    float2 q = p.xz + _TSun.xz / max(_TSun.y, 0.25) * max(0, cy - p.y);
    float2 uv = (q + _TN * 0.5) / _TN;
    float c = _TAir.SampleLevel(sampler_linear_clamp, uv, 0).y;
    float2 nq = q - _TCloudOff.xy;   // in cells, riding on the wind
    float n = tgnoise(nq * 0.004) * 0.6 + tgnoise(nq * 0.011 + 3.1) * 0.4;
    float dens = saturate(c * 0.9 - (1 - n) * 0.5);
    return 1 - 0.62 * saturate(1 - exp(-dens * 3));
}
// Soft shadow by marching toward the sun over the height texture.
float tshade(float3 p)
{
    float s = 1, t = 0.5; float n = _TN;
    [loop] for (int i = 0; i < 32; i++)
    {
        float3 q = p + _TSun * t;
        float2 uv = (q.xz + n * 0.5 + 0.5) / n;
        if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1 || q.y > _TMaxY) break;
        float h = _TD.SampleLevel(sampler_linear_clamp, uv, 0).x * _TVEX;
        s = min(s, saturate((q.y - h) / (0.2 * t) + 0.25));   // wide penumbra: sun is a disc and the air scatters
        if (s < 0.02) break;
        t += 0.6 + t * 0.13;
    }
    return s * tcloud(p) * _TLight;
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
// Colour of bedrock of a given type; y is elevation (m), f the position inside the band cycle.
float3 rockBase(int band, float id, float2 xz, float y)
{
    float n1 = tnoise(xz * 0.9), n2 = tnoise(xz * 4.1), n3 = tnoise(xz * 11.0);
    float t = stratHash(id, 5.0), t2 = stratHash(id, 6.0);   // each formation has its own shade
    float bed = 2.5 + 4.5 * t2;                                // and its own bedding thickness
    float3 c;
    if (band == ROCK_GRANITE)
        c = lerp(float3(0.68, 0.60, 0.57), float3(0.42, 0.40, 0.41), step(0.62, n2)) * (0.86 + 0.18 * n3) + float3(0.05, 0.04, 0.04) * step(0.8, n3);
    else if (band == ROCK_SANDSTONE)
        c = lerp(float3(0.78, 0.60, 0.42), float3(0.64, 0.50, 0.40), t) * (0.88 + 0.14 * n1) * (0.95 + 0.05 * sin(y * 6.283 / bed + n1 * 2.0));
    else if (band == ROCK_SHALE)
        c = lerp(float3(0.42, 0.41, 0.42), float3(0.46, 0.40, 0.36), t) * (0.87 + 0.12 * n1) * (0.94 + 0.06 * sin(y * 6.283 / (bed * 0.4) + n2));
    else
        c = lerp(float3(0.72, 0.70, 0.64), float3(0.66, 0.66, 0.62), t) * (0.9 + 0.1 * n1) * (0.96 + 0.04 * sin(y * 6.283 / bed));
    return c;
}
// Colour of the bedrock. Contacts between formations are gradational over a couple of metres,
// as most real ones are, rather than ruled lines.
float3 rockColour(int band, float f, float id, float thick, float fac, float2 xz, float y)
{
    float3 c = rockBase(band, id, xz, y);
    if (band == ROCK_GRANITE) return c;
    float below = f * thick, above = (1 - f) * thick;
    float w = 2.2 + 1.5 * tnoise(xz * 0.37);
    if (below < w) c = lerp(c, rockBase(formationType(id - 1, fac), id - 1, xz, y), 0.5 * (1 - below / w));
    if (above < w) c = lerp(c, rockBase(formationType(id + 1, fac), id + 1, xz, y), 0.5 * (1 - above / w));
    return c;
}

// Tint rock where an ore body reaches the surface. Returns colour; glint is extra sparkle.
float3 oreTint(float3 c, float2 ore, float2 xz, out float glint)
{
    glint = 0;
    float r = saturate(ore.y * 1.5);
    float n = tnoise(xz * 2.3), m = tnoise(xz * 9.0);
    if (ore.x == DEP_IRON) c = lerp(c, float3(0.60, 0.30, 0.15) * (0.85 + 0.3 * m), r * 0.85);
    else if (ore.x == DEP_COPPER) c = lerp(c, float3(0.30, 0.60, 0.50) * (0.8 + 0.4 * m), r * smoothstep(0.35, 0.6, n) * 0.9);
    else if (ore.x == DEP_COAL) c = lerp(c, float3(0.09, 0.09, 0.10), r * 0.92);
    else if (ore.x == DEP_TIN) { c = lerp(c, float3(0.24, 0.23, 0.25), r * 0.6); glint = r * step(0.985, thash(floor(xz * 7.0))) * 0.5; }
    else if (ore.x == DEP_FLINT) c = lerp(c, float3(0.20, 0.20, 0.23), smoothstep(0.55, 0.75, m) * r);
    else if (ore.x == DEP_GOLD)
    {
        c = lerp(c, float3(0.92, 0.90, 0.85) * (0.9 + 0.1 * m), r * 0.9);   // milky quartz
        glint = r * step(0.93, thash(floor(xz * 6.0)));
    }
    return c;
}
// Flat map colours for the geology view.
float3 geoMapColour(int band, float2 ore)
{
    float3 c = band == ROCK_GRANITE ? float3(0.86, 0.55, 0.60) : band == ROCK_SANDSTONE ? float3(0.93, 0.80, 0.52)
             : band == ROCK_SHALE ? float3(0.55, 0.58, 0.66) : float3(0.78, 0.86, 0.80);
    if (ore.x == DEP_GOLD) c = float3(1.00, 0.84, 0.10);
    else if (ore.x == DEP_COPPER) c = float3(0.10, 0.72, 0.62);
    else if (ore.x == DEP_TIN) c = float3(0.40, 0.25, 0.55);
    else if (ore.x == DEP_COAL) c = float3(0.08, 0.08, 0.09);
    else if (ore.x == DEP_IRON) c = float3(0.75, 0.30, 0.12);
    else if (ore.x == DEP_FLINT) c = float3(0.25, 0.35, 0.65);
    // one ore picked out: everything else fades to a pale ground
    if (_TMapOre > 0.5 && abs(ore.x - _TMapOre) > 0.5) c = lerp(c, dot(c, float3(0.3, 0.59, 0.11)).xxx * 0.6 + 0.3, ore.x > 0 ? 0.85 : 0.7);
    return c;
}
#endif
