#ifndef WAX_FORMED_STAMP_RAY_INCLUDED
#define WAX_FORMED_STAMP_RAY_INCLUDED

#include "WaxFormedStamp.hlsl"

float FormedGap(float3 origin, float3 direction, float distance)
{
    float3 world = origin + distance * direction;
    float2 local = FormedLocal(world.xz);
    // Keep empty columns outside the analytic surface. A finite miss gap also
    // preserves the quadratic cell search near the edge of a filled patch.
    return FormedFill(local) > 0.0 ? FormedTop(local) - world.y : -FormedDepthRange;
}

// Clip the traversal to the forming disk, the tray, and the maximum recessed ceiling.
bool ClipFormedRay(float3 origin, float3 direction, inout float entry, inout float exit)
{
    float2 local = FormedLocal(origin.xz);
    float a = dot(direction.xz, direction.xz);
    float b = dot(local, direction.xz);
    float c = dot(local, local) - _FormedPlane.w * _FormedPlane.w;
    if (a > 1e-10)
    {
        float discriminant = b * b - a * c;
        if (discriminant < 0.0) return false;
        float reach = sqrt(discriminant);
        entry = max(entry, (-b - reach) / a);
        exit = min(exit, (-b + reach) / a);
    }
    else if (c >= 0.0) return false;

    float plane = _FormedPlane.y + _FormedPlane.z * local.x + FormedDepthRange;
    float relativeSpeed = direction.y - _FormedPlane.z * direction.x;
    if (relativeSpeed < -1e-7) entry = max(entry, (plane - origin.y) / relativeSpeed);
    else if (relativeSpeed > 1e-7) exit = min(exit, (plane - origin.y) / relativeSpeed);
    else if (origin.y > plane) return false;

    if (direction.y < -1e-7) exit = min(exit, (FormedFloor - origin.y) / direction.y);
    else if (direction.y > 1e-7) entry = max(entry, (FormedFloor - origin.y) / direction.y);
    else if (origin.y < FormedFloor) return false;
    return entry <= exit;
}

float FirstFormedHit(float3 origin, float3 direction, float entry, float exit)
{
    const float Miss = 1e20;
    if (!ClipFormedRay(origin, direction, entry, exit)) return Miss;
    if (dot(direction.xz, direction.xz) < 1e-12
        && FormedFill(FormedLocal(origin.xz)) <= 0.0) return Miss;

    float startGap = FormedGap(origin, direction, entry);
    if (startGap >= 0.0) return entry;
    if (dot(direction.xz, direction.xz) < 1e-12)
    {
        if (direction.y >= 0.0) return Miss;
        float hit = entry + startGap / direction.y;
        return hit <= exit ? hit : Miss;
    }

    float2 stepDirection = step(0.0, direction.xz) * 2.0 - 1.0;
    float2 speed = abs(direction.xz) / FormedPitch;
    // Orient each texel axis along the ray. Knots of the bilinear surface are texel centers.
    float2 knots = (FormedLocal((origin + entry * direction).xz) / FormedPitch + 255.5) * stepDirection;
    float2 spacing = rcp(max(1e-10, speed));
    float2 next = entry + (floor(knots) + 1.0 - knots) * spacing;
    if (speed.x < 1e-8) next.x = Miss;
    if (speed.y < 1e-8) next.y = Miss;

    // The longest projected path crosses at most sqrt(2) * FormedDiameter / FormedPitch cells.
    [loop]
    for (int cell = 0; cell < 768 && entry < exit; cell++)
    {
        float boundary = min(next.x, next.y);
        float end = min(exit, boundary);
        float endGap = FormedGap(origin, direction, end);
        float midGap = FormedGap(origin, direction, (entry + end) * 0.5);

        // A bilinear cell is quadratic along an oblique ray. Test the interior
        // maximum as well as the exit so a narrow crest can be entered and left in one cell.
        float quadratic = 2.0 * (startGap + endGap - 2.0 * midGap);
        float linearTerm = endGap - startGap - quadratic;
        float nearest = end;
        float nearestGap = endGap;
        if (quadratic < -1e-7)
        {
            float peak = -linearTerm / (2.0 * quadratic);
            if (peak > 0.0 && peak < 1.0)
            {
                float peakDistance = lerp(entry, end, peak);
                float peakGap = FormedGap(origin, direction, peakDistance);
                if (peakGap >= 0.0)
                {
                    nearest = peakDistance;
                    nearestGap = peakGap;
                }
            }
        }

        if (nearestGap >= 0.0)
        {
            float low = entry;
            float high = nearest;
            [unroll]
            for (int i = 0; i < 10; i++)
            {
                float mid = (low + high) * 0.5;
                if (FormedGap(origin, direction, mid) >= 0.0) high = mid;
                else low = mid;
            }
            return high;
        }

        if (next.x <= boundary) next.x += spacing.x;
        if (next.y <= boundary) next.y += spacing.y;
        entry = end;
        startGap = endGap;
    }
    return Miss;
}

#endif
