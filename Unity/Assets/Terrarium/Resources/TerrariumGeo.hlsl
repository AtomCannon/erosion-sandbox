#ifndef TERRARIUM_GEO
#define TERRARIUM_GEO
// Bedrock geology shared by the simulation and the renderer.
//
// G1 = (structural offset in metres, granite mask, coal-basin mask, ironstone mask)
// G2 = (copper vein, tin vein, gold vein, flint nodules), each 0..1 richness
// G3 = (facies: 0 river and delta deposits .. 1 shallow sea, thickness scale, fracture density 0..1,
//       uplift pattern 0..1: a broad dome plus the raised block of a fault)
//
// Sedimentary rock is a stack of formations of uneven thickness (a few metres to over a hundred),
// in a sequence that never repeats. The stack is tilted and folded, so different formations reach
// the surface in different places. Each formation also changes sideways: what was laid down as
// limestone in a shallow sea passes into shale and then sandstone towards the old shoreline, so the
// same layer is a different rock in different regions. Granite intrusions cut through it all.
// Ore bodies sit where they form in reality:
//   copper  - veins in the baked rock around granite (the contact aureole)
//   tin     - veins just inside the granite margin
//   gold    - rare quartz veins near intrusions
//   coal    - thin seams in some shale formations, only inside old swamp basins
//   iron    - ironstone beds in some sandstone formations, regionally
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

// Total tectonic uplift so far (metres, times the uplift pattern G3.w). The rocks rise with the
// land, so the strata coordinate subtracts it: uplift carries the same beds up instead of
// sliding new ones under the surface.
float gUpTot;

static const float FormationThick = 38.0;                       // mean metres per formation
static const float RockHardness[4] = { 0.45, 1.6, 2.6, 1.0 };  // erodibility multiplier per rock type
static const float WeatherRate[4] = { 0.35, 0.8, 1.6, 1.0 };   // how fast each rock breaks down into soil

float stratHash(float i, float salt) { return frac(sin(i * 12.9898 + salt * 78.233) * 43758.5453); }

// Rock type of formation i where the facies value is fac.
int formationType(float i, float fac)
{
    float h = stratHash(i, 1.0);
    float pL = lerp(0.06, 0.58, fac), pS = lerp(0.30, 0.26, fac);
    return h < pL ? ROCK_LIMESTONE : h < pL + pS ? ROCK_SHALE : ROCK_SANDSTONE;
}

// Which formation is at elevation y here. f = position within it (0 bottom, 1 top), id = its index,
// thick = its thickness in metres.
int rockBand(float y, float4 g1, float4 g3, out float f, out float id, out float thick)
{
    float T = FormationThick * clamp(g3.y, 0.4, 2.0);
    float u = (y - gUpTot * g3.w + g1.x) / T;
    // uneven thicknesses: a monotonic warp of the stratigraphic coordinate
    float uw = u + 0.11 * sin(u * 2.3 + 1.7) + 0.07 * sin(u * 5.1 + 0.4);
    id = floor(uw); f = frac(uw);
    float du = 1 + 0.253 * cos(u * 2.3 + 1.7) + 0.357 * cos(u * 5.1 + 0.4);
    thick = T / max(du, 0.3);
    if (g1.y > 0.5) return ROCK_GRANITE;
    return formationType(id, g3.x);
}
int rockBand(float y, float4 g1, float4 g3, out float f) { float id, th; return rockBand(y, g1, g3, f, id, th); }

// Ore body present in the rock at elevation y: (type, richness).
float2 depositAt(float y, float4 g1, float4 g2, float4 g3)
{
    float f, id, th; int band = rockBand(y, g1, g3, f, id, th);
    if (g2.z > 0.05) return float2(DEP_GOLD, g2.z);
    if (g2.y > 0.05 && band == ROCK_GRANITE) return float2(DEP_TIN, g2.y);
    if (g2.x > 0.05 && band != ROCK_GRANITE) return float2(DEP_COPPER, g2.x);
    float seam = 1.8 / th;   // seams about 2 m thick
    if (band == ROCK_SHALE && g1.z > 0.3 && stratHash(id, 3.0) < 0.55 && abs(f - 0.55) < seam) return float2(DEP_COAL, g1.z);
    if (band == ROCK_SANDSTONE && g1.w > 0.3 && stratHash(id, 4.0) < 0.5 && abs(f - 0.3) < seam * 1.3) return float2(DEP_IRON, g1.w);
    if (band == ROCK_LIMESTONE && g2.w > 0.5) return float2(DEP_FLINT, g2.w);
    return float2(DEP_NONE, 0);
}
#endif
