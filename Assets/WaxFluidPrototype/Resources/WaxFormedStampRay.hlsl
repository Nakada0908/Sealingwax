#ifndef WAX_FORMED_STAMP_RAY_INCLUDED
#define WAX_FORMED_STAMP_RAY_INCLUDED

#include "WaxFormedStamp.hlsl"
#include "WaxBubbleCarve.hlsl"

StructuredBuffer<WaxBubble> _Bubbles;
float _BubbleCapacity;
float _BubbleCarveMaxRadius;

float FormedCarvedTop(float2 local, float voxelSize, BubbleCarveList bubbles)
{
    float baseTop = FormedTop(local);
    if (bubbles.count == 0u) return baseTop;
    float2 worldXZ = local + float2(_FormedPlane.x, _FormedCenterZ);
    float carvedTop = BubbleCarveColumnTop(worldXZ, baseTop, FormedFloor, voxelSize, bubbles);
    return lerp(baseTop, carvedTop, _FormedBlend);
}

float FormedGap(float3 origin, float3 direction, float distance, float voxelSize, BubbleCarveList bubbles)
{
    float3 world = origin + distance * direction;
    float2 local = FormedLocal(world.xz);
    float outlineR = FormedOutlineRadius(local);
    // Keep empty columns outside the analytic surface. A finite miss gap also
    // preserves the quadratic cell search near the edge of a filled patch.
    return (dot(local, local) < outlineR * outlineR && FormedFill(local) > 0.0)
        ? FormedCarvedTop(local, voxelSize, bubbles) - world.y
        : -FormedDepthRange;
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

BubbleCarveList GatherFormedRayBubbles(float3 origin, float3 direction, float entry, float exit, float voxelSize,
    uint activeBubbleEnd)
{
    BubbleCarveList list = (BubbleCarveList)0;
    uint capacity = min((uint)_BubbleCapacity, activeBubbleEnd);
    if (capacity == 0u || _FormedPlane.w <= 0.0 || _FormedBlend <= 0.0) return list;

    float clippedEntry = entry;
    float clippedExit = exit;
    if (!ClipFormedRay(origin, direction, clippedEntry, clippedExit)) return list;

    float2 segStart = origin.xz + clippedEntry * direction.xz;
    float2 segDelta = (clippedExit - clippedEntry) * direction.xz;
    float segLen2 = dot(segDelta, segDelta);
    // Covers the largest finite-difference normal tap (1.5 * FormedPitch).
    const float TapPadding = 2.0 * FormedPitch;

    [loop]
    for (uint i = 0u; i < capacity; i++)
    {
        WaxBubble bubble = _Bubbles[i];
        float rawRadius, effRadius;
        if (!BubbleCarveEligible(bubble, voxelSize, _BubbleCarveMaxRadius, rawRadius, effRadius))
            continue;

        float2 bubbleXZ = bubble.positionRadius.xz;
        float t = segLen2 > 1e-10 ? saturate(dot(bubbleXZ - segStart, segDelta) / segLen2) : 0.0;
        float2 closestXZ = segStart + t * segDelta;
        float2 toClosest = closestXZ - bubbleXZ;
        float reach = effRadius + TapPadding;
        if (dot(toClosest, toClosest) > reach * reach) continue;

        float surfaceY = FormedTop(FormedLocal(bubbleXZ));
        if (!BubbleCarveWithinSurfaceRange(bubble.positionRadius.y, rawRadius, surfaceY, voxelSize))
            continue;

        if (list.count < BubbleCarveMaxPerColumn)
        {
            [unroll]
            for (uint k = 0u; k < BubbleCarveMaxPerColumn; k++)
            {
                if (k == list.count)
                    list.items[k] = float4(bubbleXZ.x, surfaceY, bubbleXZ.y, effRadius);
            }
            list.count++;
        }
    }
    return list;
}

float FirstFormedHit(float3 origin, float3 direction, float entry, float exit, float voxelSize, BubbleCarveList bubbles)
{
    const float Miss = 1e20;
    if (!ClipFormedRay(origin, direction, entry, exit)) return Miss;
    if (dot(direction.xz, direction.xz) < 1e-12
        && FormedFill(FormedLocal(origin.xz)) <= 0.0) return Miss;

    float startGap = FormedGap(origin, direction, entry, voxelSize, bubbles);
    if (startGap >= 0.0) return entry;
    if (dot(direction.xz, direction.xz) < 1e-12)
    {
        if (direction.y >= 0.0) return Miss;
        float hit = entry + startGap / direction.y;
        return hit <= exit ? hit : Miss;
    }

    float activePitch = FormedActiveDiameter() / 512.0;
    float2 stepDirection = step(0.0, direction.xz) * 2.0 - 1.0;
    float2 speed = abs(direction.xz) / activePitch;
    // Orient each texel axis along the ray. Knots of the bilinear surface are texel centers.
    float2 knots = (FormedLocal((origin + entry * direction).xz) / activePitch + 255.5) * stepDirection;
    float2 spacing = rcp(max(1e-10, speed));
    float2 next = entry + (floor(knots) + 1.0 - knots) * spacing;
    if (speed.x < 1e-8) next.x = Miss;
    if (speed.y < 1e-8) next.y = Miss;

    // The longest projected path crosses at most sqrt(2) * activeDiameter / activePitch cells.
    [loop]
    for (int cell = 0; cell < 768 && entry < exit; cell++)
    {
        float boundary = min(next.x, next.y);
        float end = min(exit, boundary);
        float endGap = FormedGap(origin, direction, end, voxelSize, bubbles);
        float midGap = FormedGap(origin, direction, (entry + end) * 0.5, voxelSize, bubbles);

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
                float peakGap = FormedGap(origin, direction, peakDistance, voxelSize, bubbles);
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
                if (FormedGap(origin, direction, mid, voxelSize, bubbles) >= 0.0) high = mid;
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
