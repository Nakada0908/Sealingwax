// 06-2 / 82: 蝋へ反作用を与えない気泡の追跡（1シール1回ゲート・エンボスヒーター除去/過熱沸騰）。既存の最終近傍グリッドを読む。
struct WaxBubble
{
    float4 positionRadius;
    float4 offsetHost;
    float4 state; // 未発生0 / 移動1 / 固化残留2 / 脱出3 / ヒーター除去4、注いだ印、露出・加熱秒、混ぜ1 / 注ぎ2 / ヒーター過熱3。
};
RWStructuredBuffer<WaxBubble> _Bubbles;
int _BubbleCapacity;
int _BubbleGateMaxSlots;
uint _BubbleSeed;
uint _BubbleStep;
float _BubbleStirringRate;
float _BubblePouringRate;
float _BubbleMinimumRadius;
float _BubbleMaximumRadius;
float _BubbleMegaChance;
float _BubbleMegaMinimumRadius;
float _BubbleMegaMaximumRadius;
float _BubbleBoilMinimumRadius;
float _BubbleBoilMaximumRadius;
float _BubbleRiseSpeed;
float _BubbleExposureSeconds;
float _RimHeaterRemoveSeconds;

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

// 気泡発生はゲート通過スロット（slot < _BubbleGateMaxSlots）のみ。発生率はCPUの SetBubbleEmissionRates から差し替える。
// 仮: 棒の近くでは速度に比例、注ぎでは実際に縁を越えた粒子にだけ抽選する。
// 一様に選んだ蝋粒子の率を許可スロット数で正規化し、粒子量・操作の強さを反映する。
bool TryEmitBubble(uint slot, out WaxBubble bubble)
{
    bubble = (WaxBubble)0;
    if (!_SpoonActive || _ParticleCount == 0 || _BubbleGateMaxSlots <= 0 || slot >= (uint)_BubbleGateMaxSlots) return false;
    uint key = BubbleHash(_BubbleSeed + _BubbleStep * 0x9e3779b9u + (slot + 1u) * 0x85ebca6bu);
    uint host = BubbleHash(key) % (uint)_ParticleCount;
    if (_ThermalState[host].z > 0.5) return false;
    float4 before = _Positions[host];
    float4 after = _Predicted[host];
    if (after.w >= WaxOutsideTray) return false;
    bool pouring = before.w < 0.5 && after.w >= 0.5;
    float agitation = ColorStirringInfluence(host) * length(_StirrerVelocity) / 12.0; // 仮の基準速度(mm/秒)。
    float activeSlots = max(1.0, (float)_BubbleGateMaxSlots);
    float expected = (pouring ? _BubblePouringRate : _BubbleStirringRate * agitation * _Step)
        * _ParticleCount / activeSlots;
    float probability = 1.0 - exp(-expected);
    if (BubbleRandom(key + 1u) >= probability) return false;
    float radius = lerp(_BubbleMinimumRadius, _BubbleMaximumRadius, BubbleRandom(key + 2u));
    if (BubbleRandom(key + 6u) < _BubbleMegaChance)
        radius = lerp(_BubbleMegaMinimumRadius, _BubbleMegaMaximumRadius, BubbleRandom(key + 7u));
    // 仮: 同じ粒子で同時発生しても中心が重なり続けないよう、衝突球の内側に小さく分散する。
    float3 offset = (float3(BubbleRandom(key + 3u), BubbleRandom(key + 4u), BubbleRandom(key + 5u)) - 0.5)
        * max(0.0, _Radius - radius);
    bubble.positionRadius = float4(after.xyz + offset, radius);
    bubble.offsetHost = float4(offset, host);
    bubble.state = float4(1.0, after.w, 0.0, pouring ? 2.0 : 1.0);
    return true;
}

// 82: エンボスヒーター過熱（90℃超・再溶融状態）による逆効果の沸騰気泡。通常の発生ゲートとは独立に発生する。
bool TryEmitBoilBubble(uint slot, out WaxBubble bubble)
{
    bubble = (WaxBubble)0;
    if (_RimHeaterZone.x <= 0.5 || _SpoonActive || _ParticleCount == 0 || _RimHeaterParams.z <= 0.0) return false;
    uint key = BubbleHash((_BubbleSeed ^ 0x517cc1b7u) + _BubbleStep * 0x9e3779b9u + (slot + 1u) * 0x85ebca6bu);
    uint host = BubbleHash(key) % (uint)_ParticleCount;
    float4 thermal = _ThermalState[host];
    if (thermal.z > 0.5 || thermal.x < _RimHeaterParams.y) return false;
    float4 after = _Predicted[host];
    if (after.w < 0.5 || !InRimHeaterZone(after.xz)) return false;
    float superheat = saturate((thermal.x - _RimHeaterParams.y) / max(1.0, _TemperatureLimit - _RimHeaterParams.y));
    float expected = _RimHeaterParams.z * (0.25 + 0.75 * superheat) * _Step
        * _ParticleCount / max(1.0, (float)_BubbleCapacity);
    float probability = 1.0 - exp(-expected);
    if (BubbleRandom(key + 1u) >= probability) return false;
    float radius = lerp(_BubbleBoilMinimumRadius, _BubbleBoilMaximumRadius, BubbleRandom(key + 2u));
    float3 offset = (float3(BubbleRandom(key + 3u), BubbleRandom(key + 4u), BubbleRandom(key + 5u)) - 0.5)
        * max(0.0, _Radius - radius);
    bubble.positionRadius = float4(after.xyz + offset, radius);
    bubble.offsetHost = float4(offset, host);
    bubble.state = float4(1.0, 1.0, 0.0, 3.0);
    return true;
}

bool IsSurfaceBubbleCovered(float3 position, float radius, bool poured)
{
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
            if ((neighborWax.w >= 0.5) == poured)
            {
                float3 offset = neighborWax.xyz - position;
                float d2 = dot(offset, offset);
                if (d2 < _Support * _Support && offset.y > radius * 0.5
                    && dot(offset.xz, offset.xz) < _Spacing * _Spacing) return true;
            }
            neighbor = _Next[neighbor];
        }
    }
    return false;
}

bool ConstrainBubbleToStamp(inout float3 position, float radius)
{
    if (!_StampActive) return false;
    float2 stampXZ = position.xz - float2(_StampOffset, _StampOffsetZ);
    float footprint = StampOutlineRadius(stampXZ) + radius;
    if (dot(stampXZ, stampXZ) >= footprint * footprint) return false;

    // StampCeiling offsets the tilted face for a wax particle. Use the bubble's own
    // sphere clearance, measured normal to that same face.
    float clearance = radius * sqrt(1.0 + _StampSlope * _StampSlope);
    float ceiling = StampCeiling(position) + _Radius - clearance;
    if (_UseStampHeightfield != 0)
    {
        float planeCeiling = _StampHeight + _StampSlope * stampXZ.x - clearance;
        position.y = min(position.y, min(ceiling, planeCeiling));
        return true;
    }
    float recess = StampRecess(stampXZ);
    float grooveInset = _GrooveWidth * 0.5 - radius;
    if (recess > 0.0 && position.y > ceiling - recess)
    {
        if (grooveInset > 0.0)
        {
            // A bubble rising into the recess must also fit between its walls and inside
            // the rim. Slide it into that clearance so it stays with the wax in the groove.
            stampXZ.x = clamp(stampXZ.x, -grooveInset, grooveInset);
            stampXZ *= min(1.0, (_StampRadius - radius) / max(length(stampXZ), 0.0001));
            position.xz = stampXZ + float2(_StampOffset, _StampOffsetZ);
            ceiling = StampCeiling(position) + _Radius - clearance;
        }
        else
        {
            ceiling -= recess;
        }
    }
    position.y = min(position.y, ceiling);
    return true;
}

[numthreads(64, 1, 1)]
void UpdateBubbles(uint id : SV_DispatchThreadID)
{
    if (id >= (uint)_BubbleCapacity) return;
    WaxBubble bubble = _Bubbles[id];
    if (bubble.state.x == 0.0)
    {
        // HLSL の || は両辺を評価し、沸騰側は冒頭で out をゼロ初期化するため、
        // 通常発生の成功が上書きされて消える。経路ごとに分けて成功した方だけを書く。
        WaxBubble emitted;
        if (TryEmitBubble(id, emitted)) _Bubbles[id] = emitted;
        else if (TryEmitBoilBubble(id, emitted)) _Bubbles[id] = emitted;
        return;
    }
    if (bubble.state.x >= 3.0) return; // 脱出(3)・ヒーター除去(4)は仕込みのリセットまで残す。
    int host = (int)bubble.offsetHost.w;
    if (host < 0 || host >= _ParticleCount) return;
    float4 wax = _Predicted[host];
    if (wax.w >= WaxOutsideTray)
    {
        bubble.state.x = 3.0; // Escaped with the lost wax; keep the slot retired.
        _Bubbles[id] = bubble;
        return;
    }
    float3 position = wax.xyz + bubble.offsetHost.xyz;
    float radius = bubble.positionRadius.w;
    bubble.state.y = max(bubble.state.y, wax.w);
    if (_ThermalState[host].z > 0.5)
    {
        // Keep the frozen host and radius. Preserve the corrected offset across release
        // if the head has displaced the bubble.
        float3 unprojected = position;
        bool underHead = ConstrainBubbleToStamp(position, radius);
        if (any(position != unprojected)) bubble.offsetHost.xyz = position - wax.xyz;
        bubble.positionRadius.xyz = position;
        bubble.state.x = 2.0;
        if (bubble.state.y > 0.5 && bubble.state.w != 3.0 && !underHead
            && InRimHeaterZone(position.xz) && !IsSurfaceBubbleCovered(position, radius, true))
        {
            bubble.state.z += _Step;
            if (bubble.state.z >= _RimHeaterRemoveSeconds) bubble.state.x = 4.0;
        }
        else
        {
            bubble.state.z = 0.0;
        }
        _Bubbles[id] = bubble;
        return;
    }
    bubble.state.x = 1.0;
    // 仮: 大きい泡ほど速く、粘い蝋ほどゆっくり浮く。上限・下限は発散を避ける試作用。
    float rise = _BubbleRiseSpeed * pow(radius / _BubbleMaximumRadius, 2.0)
        * clamp(0.42 / max(_Viscosity[host], 0.03), 0.2, 2.0);
    position.y += rise * _Step;
    bool underHead = ConstrainBubbleToStamp(position, radius);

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
    float3 nearestWax = _Predicted[nearest].xyz;
    if (_StampActive)
    {
        // Keep the centre in the local wax during pressing even if rise or advection
        // outruns the final particle neighborhood. Check the head again after re-anchoring.
        float3 fromWax = position - nearestWax;
        float distanceSquared = dot(fromWax, fromWax);
        if (distanceSquared > _Radius * _Radius)
        {
            position = nearestWax + fromWax * (_Radius * rsqrt(distanceSquared));
            underHead = ConstrainBubbleToStamp(position, radius);
        }
    }
    if (bubble.state.y > 0.5 && bubble.state.w != 3.0 && !covered && !underHead && InRimHeaterZone(position.xz))
    {
        bubble.state.z += _Step;
        if (bubble.state.z >= _RimHeaterRemoveSeconds) bubble.state.x = 4.0;
    }
    else
    {
        bool exposed = !covered && !underHead && position.y + radius >= nearestWax.y + _Radius;
        bubble.state.z = exposed ? bubble.state.z + _Step : 0.0;
        if (bubble.state.z >= _BubbleExposureSeconds) bubble.state.x = 3.0;
    }
    bubble.positionRadius.xyz = position;
    bubble.offsetHost = float4(position - nearestWax, nearest);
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
