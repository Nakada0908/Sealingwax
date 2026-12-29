#ifndef WAX_FORMED_STAMP_INCLUDED
#define WAX_FORMED_STAMP_INCLUDED

Texture2D<float> _FormedHeightfield;
SamplerState sampler_FormedHeightfield;
Texture2D<float> _FormedLocalFill;
SamplerState sampler_FormedLocalFill;
float4 _FormedPlane; // offset X, base height, slope X, radius (zero when disabled).
float _FormedCenterZ; // world Z center of the formed stamp (mm).
float4 _FormedOutline[16]; // 64-sample r(theta) contour in mm.
float _FormedTexDiameter; // Active local fill texture diameter in mm (defaults to FormedDiameter).
float _FormedBlend; // 0..1 smooth fade-in of the forming correction.
// Mirrors Size/Diameter/DepthRange/Pitch in WaxStampHeightfield.cs (C# source of truth).
static const float FormedDiameter = 25.0;
static const float FormedDepthRange = 2.0;
static const float FormedPitch = FormedDiameter / 512.0;
static const float FormedFloor = 0.0;
static const float FormedFillFade = 0.05; // mm edge fade width for local fill transitions.

float FormedActiveDiameter()
{
    return _FormedTexDiameter > 0.0 ? _FormedTexDiameter : FormedDiameter;
}

float ReadFormedOutlineSample(uint index)
{
    float4 v = _FormedOutline[index >> 2u];
    uint c = index & 3u;
    return c == 0u ? v.x : (c == 1u ? v.y : (c == 2u ? v.z : v.w));
}

float FormedOutlineRadius(float2 local)
{
    if (dot(local, local) <= 1e-12) return _FormedOutline[0].x;
    float t = frac(atan2(local.y, local.x) * (1.0 / 6.28318530718)) * 64.0;
    uint i0 = (uint)t & 63u;
    uint i1 = (i0 + 1u) & 63u;
    return lerp(ReadFormedOutlineSample(i0), ReadFormedOutlineSample(i1), frac(t));
}

float2 FormedLocal(float2 worldXZ)
{
    return worldXZ - float2(_FormedPlane.x, _FormedCenterZ);
}

float FormedRawFill(float2 local)
{
    return FormedDepthRange * _FormedLocalFill.SampleLevel(sampler_FormedLocalFill,
        local / FormedActiveDiameter() + 0.5, 0);
}

float FormedFill(float2 local)
{
    return _FormedBlend * FormedRawFill(local);
}

float FormedFillWeight(float2 local)
{
    return smoothstep(0.0, FormedFillFade, FormedRawFill(local));
}

float FormedTop(float2 local)
{
    float halfDiameter = 0.5 * FormedDiameter;
    float depth = dot(local, local) < halfDiameter * halfDiameter
        ? _FormedHeightfield.SampleLevel(sampler_FormedHeightfield, local / FormedDiameter + 0.5, 0)
        : 0.0;
    return _FormedPlane.y + _FormedPlane.z * local.x
        + min(FormedDepthRange * depth, FormedFill(local));
}

#endif
