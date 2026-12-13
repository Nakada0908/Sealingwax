#ifndef WAX_SURFACE_DETAILS_INCLUDED
#define WAX_SURFACE_DETAILS_INCLUDED

float4 _WaxImprint; // Contact plane: X offset, height, slope, half groove width.
float4 _WaxDetailStrength; // Wrinkle strength, head radius (mm), pit strength.
float4 _WaxEscapePit; // One escaped bubble: world XYZ and radius (mm).

// Derivative of a compact shallow valley, with zero slope at both edges.
float WaxValleySlope(float distance, float halfWidth, float depth)
{
    float u = clamp(distance / halfWidth, -1.0, 1.0);
    return (4.0 * depth / halfWidth) * u * (1.0 - u * u);
}

float3 WaxLightingNormal(float3 world, float3 normal, float voxel)
{
    float2 gradient = 0.0;
    [branch]
    if (_WaxDetailStrength.x > 0.0)
    {
        // The collision footprint uses horizontal XZ, even for a tilted head.
        float2 local = world.xz - float2(_WaxImprint.x, 0.0);
        float radius = length(local);
        float inset = _WaxDetailStrength.y - radius;
        float plane = _WaxImprint.y + _WaxImprint.z * local.x;
        float facing = dot(normal, normalize(float3(-_WaxImprint.z, 1.0, 0.0)));
        float contact = smoothstep(0.72, 0.96, facing)
            * (1.0 - smoothstep(0.40, 0.70, abs(world.y - plane)))
            * smoothstep(0.40, 1.25, abs(local.x) - _WaxImprint.w);
        float slope = WaxValleySlope(0.65 - inset, 0.20, 0.019)
            + WaxValleySlope(1.16 - inset, 0.16, 0.010);
        float variation = 0.85 + 0.15 * sin(1.5 * local.x + 0.9 * local.y);
        gradient += local / max(radius, 0.001) * (slope * contact * variation * _WaxDetailStrength.x);
    }
    [branch]
    if (_WaxDetailStrength.z > 0.0)
    {
        float3 delta = world - _WaxEscapePit.xyz;
        float radius = _WaxEscapePit.w;
        float2 u = delta.xz / max(radius, 0.001);
        float u2 = dot(u, u);
        float tolerance = radius + voxel;
        float sameSurface = (1.0 - smoothstep(tolerance * 0.5, tolerance, abs(delta.y)))
            * smoothstep(0.35, 0.80, normal.y);
        // h = -depth * (1-u²)² inside the original radius. Feather inward by one pixel.
        float pixel = 2.0 * rcp(abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y);
        float edge = saturate((1.0 - u2) * radius / max(2.0 * pixel, 0.001));
        float depth = 0.16 * radius;
        gradient += (4.0 * depth / max(radius, 0.001)) * u * saturate(1.0 - u2)
            * (edge * sameSurface * _WaxDetailStrength.z);
    }
    if (dot(gradient, gradient) == 0.0) return normal;
    return normalize(normal - float3(gradient.x, 0.0, gradient.y));
}
#endif
