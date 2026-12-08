// 06-2: 蝋へ反作用を与えない小さい気泡の追跡。既存の最終近傍グリッドを読む。
struct WaxBubble
{
    float4 positionRadius;
    float4 offsetHost;
    float4 state; // 未発生0 / 移動1 / 固化残留2 / 脱出3、注いだ印、露出秒、混ぜ1 / 注ぎ2。
};
RWStructuredBuffer<WaxBubble> _Bubbles;
int _BubbleCapacity;
uint _BubbleSeed;
uint _BubbleStep;
float _BubbleStirringRate;
float _BubblePouringRate;
float _BubbleMinimumRadius;
float _BubbleMaximumRadius;
float _BubbleRiseSpeed;
float _BubbleExposureSeconds;

uint BubbleHash(uint value)
{
    value ^= value >> 16;
    value *= 0x7feb352du;
    value ^= value >> 15;
    value *= 0x846ca68bu;
    return value ^ (value >> 16);
}

float BubbleRandom(uint value)
{
    return (BubbleHash(value) & 0x00ffffffu) / 16777216.0;
}

// 気泡発生はここだけ。発生率はCPUの SetBubbleEmissionRates から差し替える。
// 仮: 棒の近くでは速度に比例、注ぎでは実際に縁を越えた粒子にだけ抽選する。
// 一様に選んだ蝋粒子の率をスロット数で正規化し、粒子量・操作の強さを反映する。
bool TryEmitBubble(uint slot, out WaxBubble bubble)
{
    bubble = (WaxBubble)0;
    if (!_SpoonActive || _ParticleCount == 0) return false;
    uint key = BubbleHash(_BubbleSeed + _BubbleStep * 0x9e3779b9u + (slot + 1u) * 0x85ebca6bu);
    uint host = BubbleHash(key) % (uint)_ParticleCount;
    if (_ThermalState[host].z > 0.5) return false;
    float4 before = _Positions[host];
    float4 after = _Predicted[host];
    bool pouring = before.w < 0.5 && after.w >= 0.5;
    float agitation = ColorStirringInfluence(host) * length(_StirrerVelocity) / 12.0; // 仮の基準速度(mm/秒)。
    float expected = (pouring ? _BubblePouringRate : _BubbleStirringRate * agitation * _Step)
        * _ParticleCount / _BubbleCapacity;
    float probability = 1.0 - exp(-expected);
    if (BubbleRandom(key + 1u) >= probability) return false;
    float radius = lerp(_BubbleMinimumRadius, _BubbleMaximumRadius, BubbleRandom(key + 2u));
    // 仮: 同じ粒子で同時発生しても中心が重なり続けないよう、衝突球の内側に小さく分散する。
    float3 offset = (float3(BubbleRandom(key + 3u), BubbleRandom(key + 4u), BubbleRandom(key + 5u)) - 0.5)
        * max(0.0, _Radius - radius);
    bubble.positionRadius = float4(after.xyz + offset, radius);
    bubble.offsetHost = float4(offset, host);
    bubble.state = float4(1.0, after.w, 0.0, pouring ? 2.0 : 1.0);
    return true;
}

[numthreads(64, 1, 1)]
void UpdateBubbles(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)_BubbleCapacity) return;
    WaxBubble bubble = _Bubbles[id];
    if (bubble.state.x == 0.0)
    {
        if (TryEmitBubble(id, bubble)) _Bubbles[id] = bubble;
        return;
    }
    if (bubble.state.x == 3.0) return; // 脱出位置と番号は仕込みのリセットまで残す。
    int host = (int)bubble.offsetHost.w;
    if (host < 0 || host >= _ParticleCount) return;
    float4 wax = _Predicted[host];
    float3 position = wax.xyz + bubble.offsetHost.xyz;
    bubble.state.y = max(bubble.state.y, wax.w);
    if (_ThermalState[host].z > 0.5)
    {
        // 固化時は追従先と相対位置・大きさを完全保持。温め直せば次の液体分岐で再流動する。
        bubble.positionRadius.xyz = position;
        bubble.state.x = 2.0;
        bubble.state.z = 0.0;
        _Bubbles[id] = bubble;
        return;
    }
    bubble.state.x = 1.0;
    float radius = bubble.positionRadius.w;
    // 仮: 大きい泡ほど速く、粘い蝋ほどゆっくり浮く。上限・下限は発散を避ける試作用。
    float rise = _BubbleRiseSpeed * pow(radius / _BubbleMaximumRadius, 2.0)
        * clamp(0.42 / max(_Viscosity[host], 0.03), 0.2, 2.0);
    position.y += rise * _Step;
    float2 stampXZ = position.xz - float2(_StampOffset, 0.0);
    bool underHead = _StampActive && dot(stampXZ, stampXZ) < _StampRadius * _StampRadius;
    float ceiling = StampCeiling(position) + _Radius;
    if (underHead) position.y = min(position.y, ceiling - radius);

    int nearest = host;
    float nearestD2 = _Support * _Support;
    bool covered = false;
    int3 center = CellOf(position);
    int3 first = max(0, center - 1);
    int3 last = min(_GridSize - 1, center + 1);
    for (int z = first.z; z <= last.z; z++)
    for (int y = first.y; y <= last.y; y++)
    for (int x = first.x; x <= last.x; x++)
    {
        int neighbor = _CellHeads[Flatten(int3(x, y, z))];
        while (neighbor >= 0)
        {
            float4 neighborWax = _Predicted[neighbor];
            // スプーン内外で別の液滴へ飛び移らない。
            if ((neighborWax.w >= 0.5) == (wax.w >= 0.5))
            {
                float3 offset = neighborWax.xyz - position;
                float d2 = dot(offset, offset);
                if (d2 < nearestD2 || (d2 == nearestD2 && neighbor < nearest))
                {
                    nearest = neighbor;
                    nearestD2 = d2;
                }
                // 仮の上方被覆: 1近傍半径内で泡の上に蝋があるかを見る。
                if (d2 < _Support * _Support && offset.y > radius * 0.5
                    && dot(offset.xz, offset.xz) < _Spacing * _Spacing) covered = true;
            }
            neighbor = _Next[neighbor];
        }
    }
    bool touchesHead = underHead && position.y + radius >= ceiling - 0.01; // 仮の接触許容(mm)。
    bool exposed = !covered && !touchesHead
        && position.y + radius >= _Predicted[nearest].y + _Radius;
    bubble.state.z = exposed ? bubble.state.z + _Step : 0.0;
    if (bubble.state.z >= _BubbleExposureSeconds) bubble.state.x = 3.0;
    bubble.positionRadius.xyz = position;
    bubble.offsetHost = float4(position - _Predicted[nearest].xyz, nearest);
    _Bubbles[id] = bubble;
}

[numthreads(64, 1, 1)]
void MoveSpoonBubbles(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)_BubbleCapacity) return;
    WaxBubble bubble = _Bubbles[id];
    if (bubble.state.x < 1.0 || bubble.state.x > 2.0 || bubble.state.y >= 0.5) return;
    bubble.positionRadius.xyz = mul(_SpoonMotion, float4(bubble.positionRadius.xyz, 1.0)).xyz;
    bubble.offsetHost.xyz = mul(_SpoonMotion, float4(bubble.offsetHost.xyz, 0.0)).xyz;
    _Bubbles[id] = bubble;
}
