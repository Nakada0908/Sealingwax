#ifndef WAX_GLUE_COLOR_INCLUDED
#define WAX_GLUE_COLOR_INCLUDED

// Item 199: provisional values for playtesting. The state uses the RGB fixed-point
// scale, plus one so that clear glue can be distinguished from other wax kinds.
static const float GlueCloudinessUnits = 16777216.0;
static const float GlueCloudinessRate = 0.20; // per second at full agitation, StirMixScale = 1
static const float GlueCloudinessMax = 0.55;
static const int GlueCloudinessLimit = 1 + (int)(GlueCloudinessMax * GlueCloudinessUnits + 0.5);
static const float GlueClearAlpha = 0.65;

float2 WaxGlueOptics(int state)
{
    return float2(state > 0 ? 1.0 : 0.0, max(0, state - 1) / GlueCloudinessUnits);
}

float4 WaxApplyGlueOptics(float3 rgb, float2 optics)
{
    return float4(lerp(rgb, 1.0, saturate(optics.y)),
        1.0 - (1.0 - GlueClearAlpha) * saturate(optics.x - optics.y));
}

// The spare grid component carries the batch mean only for empty color samples.
// 12 bits per component fit exactly in a float; the volume itself stays unquantized.
float WaxPackGlueOptics(float2 optics)
{
    uint2 packed = (uint2)round(saturate(optics) * 4095.0);
    return (float)(packed.x + (packed.y << 12));
}

float2 WaxUnpackGlueOptics(float packed)
{
    uint bits = (uint)packed;
    return float2(bits & 4095u, bits >> 12) / 4095.0;
}

#endif
