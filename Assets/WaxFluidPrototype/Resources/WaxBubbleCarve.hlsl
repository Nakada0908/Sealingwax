#ifndef WAX_BUBBLE_CARVE_INCLUDED
#define WAX_BUBBLE_CARVE_INCLUDED

// WaxBubbles.hlsl / WaxFluidSimulation.Bubbles.cs と同じ48バイト。読み取り専用SRV。
struct WaxBubble
{
    float4 positionRadius;
    float4 offsetHost;
    float4 state; // 未発生0 / 移動1 / 固化残留2 / 脱出3 / ヒーター除去4、注いだ印、露出・加熱秒、混ぜ1 / 注ぎ2 / ヒーター過熱3。
};

// 暫定: 気泡の幾何学的削り（CarveBubblePits / FormedTop 解析合成）用定数。
// 最大削り半径は単一正本 _BubbleCarveMaxRadius (3.00mm) を使用。
static const float BubbleCarveSurfaceReach = 1.5; // 暫定: 表面から半径の1.5倍以内の気泡を削り対象にする。
static const float BubbleCarveMaxDepth = 2.50; // 暫定: 列ごとの最大削り深さ (mm)。
static const float BubbleCarveMinRadiusVoxels = 0.70; // 暫定: 有効削り半径の下限（ボクセル幅の倍率）。最小の既定気泡でもサブボクセル消散せずクレーターが開くようにする。
static const float BubbleCarveMaxAboveSurfaceVoxels = 0.5; // 暫定: 気泡の底が表面よりこの値（ボクセル幅の倍率）より上にある場合は、浮遊して蝋に触れていない脱出気泡とみなして削らない。
static const uint BubbleCarveMaxPerColumn = 16u; // 暫定: 1列で同時評価する重なり気泡の上限数。

struct BubbleCarveList
{
    float4 items[BubbleCarveMaxPerColumn];
    uint count;
};

// 注いだ蝋の固化残留(2)・脱出(3)のみ対象。未発生(0)・移動中(1)・ヒーター除去(4)は削らない。
bool BubbleCarveEligible(WaxBubble bubble, float voxelSize, float maxRadius, out float rawRadius, out float effRadius)
{
    rawRadius = bubble.positionRadius.w;
    effRadius = 0.0;
    if (bubble.state.y <= 0.5 || bubble.state.x < 1.5 || bubble.state.x > 3.5 || rawRadius <= 0.0)
        return false;
    effRadius = max(min(rawRadius, maxRadius), BubbleCarveMinRadiusVoxels * voxelSize);
    return true;
}

bool BubbleCarveWithinSurfaceRange(float bubbleY, float rawRadius, float surfaceY, float voxelSize)
{
    if (bubbleY + rawRadius < surfaceY - BubbleCarveSurfaceReach * rawRadius) return false;
    if (bubbleY - rawRadius > surfaceY + BubbleCarveMaxAboveSurfaceVoxels * voxelSize) return false;
    return true;
}

float BubbleCarveMinSurfaceY(float colBottomY, float colTopY, float voxelSize)
{
    return max(colBottomY + voxelSize, colTopY - BubbleCarveMaxDepth);
}

// 球 SDF の min 合成で得られる列の上面高さ（FormedTop 側の解析削り用）。
// CarveBubblePits の signedDist = length(p - active.xyz) - active.w == 0 と floorMask に対応する。
float BubbleCarveColumnTop(float2 worldXZ, float baseTop, float colBottomY, float voxelSize, BubbleCarveList list)
{
    if (list.count == 0u) return baseTop;
    float minSurfaceY = min(baseTop, BubbleCarveMinSurfaceY(colBottomY, baseTop, voxelSize));
    float carvedTop = baseTop;
    [unroll]
    for (uint j = 0u; j < BubbleCarveMaxPerColumn; j++)
    {
        if (j >= list.count) break;
        float4 active = list.items[j];
        float2 deltaXZ = worldXZ - active.xz;
        float r2 = dot(deltaXZ, deltaXZ);
        float effR2 = active.w * active.w;
        if (r2 < effR2)
        {
            float sphereBottomY = active.y - sqrt(effR2 - r2);
            carvedTop = min(carvedTop, max(minSurfaceY, sphereBottomY));
        }
    }
    return carvedTop;
}

#endif
