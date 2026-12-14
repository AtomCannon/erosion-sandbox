#ifndef TERRARIUM_GEO
#define TERRARIUM_GEO
// Bedrock geology shared by the simulation and the renderer.
//
// G1 = (stratigraphic offset in metres, granite mask, coal-basin mask, ironstone mask)
// G2 = (copper vein, tin vein, gold vein, flint nodules), each 0..1 richness
//
// Sedimentary rock repeats in bands (sandstone, shale, limestone) that are tilted and folded,
// so the rock exposed at the surface changes as erosion cuts down. Granite intrusions cut
// through the bands. Ore bodies sit where they form in reality:
//   copper  - veins in the baked rock around granite (the contact aureole)
//   tin     - veins just inside the granite margin
//   gold    - rare quartz veins near intrusions
//   coal    - a seam in the shale band, only inside old swamp basins
//   iron    - an ironstone layer in the sandstone band, regionally
//   flint   - nodules in limestone

#define ROCK_GRANITE 0
#define ROCK_SANDSTONE 1
#define ROCK_SHALE 2
#define ROCK_LIMESTONE 3

#define DEP_NONE 0
#define DEP_FLINT 1
#define DEP_COAL 2
#define DEP_IRON 3
#define DEP_COPPER 4
#define DEP_TIN 5
#define DEP_GOLD 6

static const float BandPeriod = 8.0;                          // metres per sandstone-shale-limestone cycle
static const float RockHardness[4] = { 0.45, 1.6, 2.6, 1.0 }; // erodibility multiplier per rock type

int rockBand(float y, float4 g1, out float f)
{
    f = frac((y + g1.x) / BandPeriod) * BandPeriod;
    if (g1.y > 0.5) return ROCK_GRANITE;
    return f < 3.5 ? ROCK_SANDSTONE : f < 6.0 ? ROCK_SHALE : ROCK_LIMESTONE;
}

// Ore body present in the rock at elevation y: (type, richness).
float2 depositAt(float y, float4 g1, float4 g2)
{
    float f; int band = rockBand(y, g1, f);
    if (g2.z > 0.05) return float2(DEP_GOLD, g2.z);
    if (g2.y > 0.05 && band == ROCK_GRANITE) return float2(DEP_TIN, g2.y);
    if (g2.x > 0.05 && band != ROCK_GRANITE) return float2(DEP_COPPER, g2.x);
    if (band == ROCK_SHALE && g1.z > 0.3 && f > 4.3 && f < 5.1) return float2(DEP_COAL, g1.z);
    if (band == ROCK_SANDSTONE && g1.w > 0.3 && f > 0.6 && f < 1.4) return float2(DEP_IRON, g1.w);
    if (band == ROCK_LIMESTONE && g2.w > 0.5) return float2(DEP_FLINT, g2.w);
    return float2(DEP_NONE, 0);
}
#endif
