#ifndef WAX_FORMED_STAMP_INCLUDED
#define WAX_FORMED_STAMP_INCLUDED

Texture2D<float> _FormedHeightfield;
SamplerState sampler_FormedHeightfield;
Texture2D<float> _FormedLocalFill;
SamplerState sampler_FormedLocalFill;
float4 _FormedPlane; // offset X, base height, slope X, radius (zero when disabled).
float _FormedBlend; // 0..1 smooth fade-in of the forming correction.
// Mirrors Size/Diameter/DepthRange/Pitch in WaxStampHeightfield.cs (C# source of truth).
static const float FormedDiameter = 25.0;
static const float FormedDepthRange = 2.0;
static const float FormedPitch = FormedDiameter / 512.0;
static const float FormedFloor = 0.0;
static const float FormedFillFade = 0.05; // mm edge fade width for local fill transitions.

float2 FormedLocal(float2 worldXZ)
{
    return worldXZ - float2(_FormedPlane.x, 0.0);
}

float FormedRawFill(float2 local)
{
    return FormedDepthRange * _FormedLocalFill.SampleLevel(sampler_FormedLocalFill,
        local / FormedDiameter + 0.5, 0);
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
    float depth = _FormedHeightfield.SampleLevel(sampler_FormedHeightfield, local / FormedDiameter + 0.5, 0);
    return _FormedPlane.y + _FormedPlane.z * local.x
        + min(FormedDepthRange * depth, FormedFill(local));
}

#endif
