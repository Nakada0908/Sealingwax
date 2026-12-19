using System;
using System.Runtime.InteropServices;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal enum WaxFurnace { Candle, Electric }

    // WaxBubbles.hlsl / WaxBubbles.shader / WaxDensityField.compute と同じ48バイト。識別番号はバッファの添字+1。
    [StructLayout(LayoutKind.Sequential)]
    internal struct WaxBubble
    {
        internal Vector4 PositionRadius;
        internal Vector4 OffsetHost; // xyz = 蝋粒子からのずれ、w = 追従先の粒子番号。
        internal Vector4 State; // x = 未発生0 / 移動1 / 固化残留2 / 脱出3 / ヒーター除去4、y = 注いだ印、z = 露出・加熱秒、w = 発生源（混ぜ1 / 注ぎ2 / ヒーター過熱3）。
        internal int Phase => (int)State.x;
        internal int Host => (int)OffsetHost.w;
        internal bool Poured => State.y > 0.5f;
        internal float Diameter => PositionRadius.w * 2f;
    }

    internal enum WaxBubbleSizeTier { None, Small, Medium, Large }
    internal enum WaxBubbleCountTier { None, Few, Moderate, Many }

    internal readonly struct WaxBubbleGateOutcome
    {
        internal bool Passed { get; }
        internal float EffectiveChance { get; }
        internal WaxBubbleSizeTier SizeTier { get; }
        internal WaxBubbleCountTier CountTier { get; }
        internal int MaxBubbleCount { get; }
        internal float MinimumRadius { get; }
        internal float MaximumRadius { get; }
        internal float MegaChance { get; }

        internal WaxBubbleGateOutcome(bool passed, float effectiveChance, WaxBubbleSizeTier sizeTier,
            WaxBubbleCountTier countTier, int maxBubbleCount, float minimumRadius, float maximumRadius, float megaChance)
        {
            Passed = passed;
            EffectiveChance = effectiveChance;
            SizeTier = sizeTier;
            CountTier = countTier;
            MaxBubbleCount = maxBubbleCount;
            MinimumRadius = minimumRadius;
            MaximumRadius = maximumRadius;
            MegaChance = megaChance;
        }
    }

    // 1シールにつき1回の気泡トラブル発生ゲートと、通過時のみの入れ子抽選（大きさ×個数）。
    // 合成ルール（暫定）: ヒーターは基本確率を置き換える（1/20→1/30）。電気炉の×0.70は有効な基本確率に1回だけ乗算する。
    internal static class WaxBubbleGate
    {
        private const uint GateSalt = 0x2c1b3c6du;
        private const uint SizeSalt = 0x297a2d39u;
        private const uint CountTierSalt = 0x1b873593u;
        private const uint CountValueSalt = 0x85ebca6bu;

        internal static uint Hash(uint value)
        {
            value ^= value >> 16;
            value *= 0x7feb352du;
            value ^= value >> 15;
            value *= 0x846ca68bu;
            return value ^ (value >> 16);
        }

        internal static float RandomUnit(int seed, uint salt)
        {
            uint key = Hash(unchecked((uint)seed) ^ salt);
            return (key & 0x00ffffffu) / 16777216f;
        }

        internal static float EffectiveProbability(WaxFurnace furnace, bool embossHeaterUsed)
        {
            float baseChance = embossHeaterUsed
                ? WaxFluidSimulation.BubbleGateEmbossHeaterChance
                : WaxFluidSimulation.BubbleGateBaseChance;
            float furnaceFactor = furnace == WaxFurnace.Electric
                ? WaxFluidSimulation.ElectricFurnaceBubbleRateFactor
                : 1f;
            return baseChance * furnaceFactor;
        }

        internal static WaxBubbleGateOutcome Evaluate(int seed, WaxFurnace furnace, bool embossHeaterUsed)
        {
            float effectiveChance = EffectiveProbability(furnace, embossHeaterUsed);
            if (RandomUnit(seed, GateSalt) >= effectiveChance)
            {
                return new WaxBubbleGateOutcome(false, effectiveChance, WaxBubbleSizeTier.None,
                    WaxBubbleCountTier.None, 0, WaxFluidSimulation.BubbleMinimumRadius,
                    WaxFluidSimulation.BubbleMaximumRadius, 0f);
            }

            float uSize = RandomUnit(seed, SizeSalt);
            WaxBubbleSizeTier sizeTier;
            float minRadius;
            float maxRadius;
            float megaChance;
            float fewThreshold;
            float moderateThreshold;
            if (uSize < WaxFluidSimulation.BubbleSizeSmallChance)
            {
                sizeTier = WaxBubbleSizeTier.Small;
                minRadius = WaxFluidSimulation.BubbleMinimumRadius;
                maxRadius = WaxFluidSimulation.BubbleSmallMaximumRadius;
                megaChance = 0f;
                fewThreshold = WaxFluidSimulation.BubbleCountFewGivenSmall;
                moderateThreshold = fewThreshold + WaxFluidSimulation.BubbleCountModerateGivenSmall;
            }
            else if (uSize < WaxFluidSimulation.BubbleSizeSmallChance + WaxFluidSimulation.BubbleSizeMediumChance)
            {
                sizeTier = WaxBubbleSizeTier.Medium;
                minRadius = WaxFluidSimulation.BubbleMediumMinimumRadius;
                maxRadius = WaxFluidSimulation.BubbleMaximumRadius;
                megaChance = WaxFluidSimulation.BubbleMegaChance;
                fewThreshold = WaxFluidSimulation.BubbleCountFewGivenMedium;
                moderateThreshold = fewThreshold + WaxFluidSimulation.BubbleCountModerateGivenMedium;
            }
            else
            {
                sizeTier = WaxBubbleSizeTier.Large;
                minRadius = WaxFluidSimulation.BubbleMediumMinimumRadius;
                maxRadius = WaxFluidSimulation.BubbleMaximumRadius;
                megaChance = 1f;
                fewThreshold = WaxFluidSimulation.BubbleCountFewGivenLarge;
                moderateThreshold = fewThreshold + WaxFluidSimulation.BubbleCountModerateGivenLarge;
            }

            float uCountTier = RandomUnit(seed, CountTierSalt);
            float uCountValue = RandomUnit(seed, CountValueSalt);
            WaxBubbleCountTier countTier;
            int minCount;
            int maxCount;
            if (uCountTier < fewThreshold)
            {
                countTier = WaxBubbleCountTier.Few;
                minCount = WaxFluidSimulation.BubbleCountFewMin;
                maxCount = WaxFluidSimulation.BubbleCountFewMax;
            }
            else if (uCountTier < moderateThreshold)
            {
                countTier = WaxBubbleCountTier.Moderate;
                minCount = WaxFluidSimulation.BubbleCountModerateMin;
                maxCount = WaxFluidSimulation.BubbleCountModerateMax;
            }
            else
            {
                countTier = WaxBubbleCountTier.Many;
                minCount = WaxFluidSimulation.BubbleCountManyMin;
                maxCount = WaxFluidSimulation.BubbleCountManyMax;
            }

            int count = minCount + (int)(uCountValue * (maxCount - minCount + 1));
            count = Mathf.Clamp(count, minCount, maxCount);
            return new WaxBubbleGateOutcome(true, effectiveChance, sizeTier, countTier, count,
                minRadius, maxRadius, megaChance);
        }
    }

    internal sealed partial class WaxFluidSimulation
    {
        private static readonly ProfilerMarker BubbleReadbackWait = new("Wax fluid: sync readback (bubbles)");

        // 気泡生成・削り・エンボスヒーター定数の単一正本（B-0 tier (b) 一元化）。
        // 仮: 1仕込みにつき最大256件。脱出後も同じ番号で記録し、再利用しない。
        internal const int BubbleCapacity = 256;
        // 粒子数を変えても質量あたりの発生期待値を保つ。現在は 0.0003g / 0.001g = 0.30。
        private const float RelativeParticleMass = (float)(WaxBeadMelting.GramsPerParticle / 0.001m);
        // 14 暫定値。ゲート通過後のスロット内抽選で使う基本発生率。
        internal const float BubbleStirringRate = 0.018f * RelativeParticleMass;
        // 越境1粒子あたり 0.0012 × 0.30 = 0.00036。
        internal const float BubblePouringRate = 0.0012f * RelativeParticleMass;
        // 10-1 / 82: 電気炉の気泡補正（0.70）。ゲート有効確率に対して1回だけ乗算する。
        internal const float ElectricFurnaceBubbleRateFactor = 0.70f;
        // 82: 1シールにつき1回の気泡トラブル発生ゲート基本確率。
        internal const float BubbleGateBaseChance = 1f / 20f;
        internal const float BubbleGateEmbossHeaterChance = 1f / 30f;
        // 82: ゲート通過時の大きさ入れ子分布（小65% / 中28% / 大7%）。
        internal const float BubbleSizeSmallChance = 0.65f;
        internal const float BubbleSizeMediumChance = 0.28f;
        internal const float BubbleMinimumRadius = 0.18f;
        internal const float BubbleSmallMaximumRadius = 0.32f;
        internal const float BubbleMediumMinimumRadius = 0.30f;
        internal const float BubbleMaximumRadius = 0.50f;
        // 暫定: まれに縁を大きくえぐる巨大気泡の発生確率（中サイズ層内 0.5%、大サイズ層は 100%）。
        internal const float BubbleMegaChance = 0.005f;
        // 暫定: 巨大気泡の半径範囲（直径3.0～6.0mm、実物写真の縁クレーター約4.5～6.0mmに基づく）。
        internal const float BubbleMegaMinimumRadius = 1.50f;
        internal const float BubbleMegaMaximumRadius = 3.00f;
        // 密度 compute（Resources/WaxDensityField.compute: _BubbleCarveMaxRadius）へ渡す単一正本（値は3.00mmを維持）。
        internal const float BubbleCarveMaxRadius = BubbleMegaMaximumRadius;
        // 82: 大きさ別の個数入れ子分布（大きい×多い = 0.05×0.07×0.02 = 0.007% 激レア）。
        internal const int BubbleCountFewMin = 1;
        internal const int BubbleCountFewMax = 2;
        internal const int BubbleCountModerateMin = 3;
        internal const int BubbleCountModerateMax = 5;
        internal const int BubbleCountManyMin = 6;
        internal const int BubbleCountManyMax = 10;
        internal const float BubbleCountFewGivenSmall = 0.55f;
        internal const float BubbleCountModerateGivenSmall = 0.32f;
        internal const float BubbleCountFewGivenMedium = 0.70f;
        internal const float BubbleCountModerateGivenMedium = 0.24f;
        internal const float BubbleCountFewGivenLarge = 0.88f;
        internal const float BubbleCountModerateGivenLarge = 0.10f;
        internal const float BubbleRiseSpeed = 0.35f;
        internal const float BubbleExposureSeconds = 0.6f; // 仮: 落下中の疎な粒子を即座に脱出扱いにしない猶予。
        // 82: エンボスヒーター（フチ気泡除去・過熱逆効果）定数。既存の温度モデル（25～100℃）の範囲で表現する。
        internal const float EmbossHeaterRimInnerOffset = -1.0f; // mm（StampRadius 12.5mm に対し内径 11.5mm）
        internal const float EmbossHeaterRimOuterOffset = 8.0f; // mm（外径 20.5mm）
        internal const float EmbossHeaterExchange = 1.8f; // /秒（表面気泡除去の安全窓を確保しつつ過熱で90℃超へ到達）
        internal const float EmbossHeaterOverheatTemperature = 90f; // ℃（全ワックスの融点超かつ温度上限100℃未満、焦げ相当の過熱域）
        internal const float EmbossHeaterRemoveSeconds = 0.15f; // 秒（フチ表面の気泡が消える照射時間）
        internal const float EmbossHeaterBoilBubbleRate = 0.08f * RelativeParticleMass; // 過熱時の沸騰気泡発生率（/粒子・秒）
        internal const float BubbleBoilMinimumRadius = 0.22f; // mm
        internal const float BubbleBoilMaximumRadius = 0.50f; // mm
        internal int BubbleSeed { get; private set; } = 6202;
        internal WaxFurnace Furnace { get; private set; } = WaxFurnace.Candle;
        internal bool EmbossHeaterUsed { get; private set; }
        internal bool BubbleGateBypassed { get; private set; }
        internal WaxBubbleGateOutcome BubbleGate { get; private set; }
        internal bool RimEmbossHeaterActive { get; private set; }
        internal float RimHeaterCenterX { get; private set; }
        internal float RimHeaterInnerRadius { get; private set; } = StampRadius + EmbossHeaterRimInnerOffset;
        internal float RimHeaterOuterRadius { get; private set; } = StampRadius + EmbossHeaterRimOuterOffset;
        internal float RimHeaterElapsedSeconds { get; private set; }
        internal float EffectiveBubbleStirringRate { get; private set; }
        internal float EffectiveBubblePouringRate { get; private set; }
        private ComputeBuffer bubblesBuffer;
        private bool bubblesMayExist;
        internal ComputeBuffer ReadOnlyBubbles => bubblesBuffer;
        internal bool MayHaveBubbles => bubblesMayExist;
        // 検証コードが Bubbles.SetData 等で直接書き込む可能性があるため、外部参照時に存在可能フラグを立てる。
        internal ComputeBuffer Bubbles
        {
            get
            {
                bubblesMayExist = true;
                return bubblesBuffer;
            }
        }
        internal readonly WaxBubble[] BubbleSamples = new WaxBubble[BubbleCapacity];
        internal int MobileBubbleCount { get; private set; }
        internal int FrozenBubbleCount { get; private set; }
        internal int EscapedBubbleCount { get; private set; }
        internal int HeaterRemovedBubbleCount { get; private set; }
        internal int BoilBubbleCount { get; private set; }
        internal int PouredBubbleCount { get; private set; }
        internal int FrozenPouredBubbleCount { get; private set; }
        internal int BornBubbleCount => MobileBubbleCount + FrozenBubbleCount + EscapedBubbleCount;
        private readonly WaxBubble[] emptyBubbles = new WaxBubble[BubbleCapacity];
        private WaxBubble[] pouredInitialBubbles;
        private int updateBubbles;
        private int moveSpoonBubbles;
        private int bubbleStep;
        private AsyncGPUReadbackRequest bubbleReadback;
        private bool bubbleReadbackPending;
        private int bubbleReadbackVersion;
        private float nextBubbleReadbackTime;

        private void InitializeBubbles()
        {
            bubblesBuffer = new ComputeBuffer(BubbleCapacity, Marshal.SizeOf<WaxBubble>());
            solver.SetInt("_BubbleCapacity", BubbleCapacity);
            solver.SetFloat("_BubbleMegaMinimumRadius", BubbleMegaMinimumRadius);
            solver.SetFloat("_BubbleMegaMaximumRadius", BubbleMegaMaximumRadius);
            solver.SetFloat("_BubbleBoilMinimumRadius", BubbleBoilMinimumRadius);
            solver.SetFloat("_BubbleBoilMaximumRadius", BubbleBoilMaximumRadius);
            solver.SetFloat("_BubbleRiseSpeed", BubbleRiseSpeed);
            solver.SetFloat("_BubbleExposureSeconds", BubbleExposureSeconds);
            solver.SetFloat("_RimHeaterRemoveSeconds", EmbossHeaterRemoveSeconds);
            SetRimEmbossHeater(false);
            SetBubbleSeed(BubbleSeed);
            SetFurnace(WaxFurnace.Candle);
            // UAVは7個。読み取りだけで、蝋の位置・温度・色へ書き込まない。
            updateBubbles = Bind("UpdateBubbles", ("_Bubbles", bubblesBuffer), ("_Positions", Positions),
                ("_Predicted", predicted), ("_ThermalState", ThermalState), ("_Viscosity", viscosity),
                ("_CellHeads", cellHeads), ("_Next", next));
            moveSpoonBubbles = Bind("MoveSpoonBubbles", ("_Bubbles", bubblesBuffer));
        }

        internal void SetFurnace(WaxFurnace furnace)
        {
            Furnace = furnace;
            // 電気炉の×0.70はゲート確率に1回だけ乗算する。粒子単位の発生率には二重適用しない。
            SetBubbleEmissionRates(BubbleStirringRate * particleMassRatio, BubblePouringRate * particleMassRatio);
            RefreshBubbleGate();
        }

        internal void SetEmbossHeaterUsedForGate(bool used)
        {
            EmbossHeaterUsed = used;
            RefreshBubbleGate();
        }

        // 低レベル単体検証（スロット単位の抽選・メガ分布等）でゲートを明示的にバイパスする口。
        internal void SetBubbleGateBypass(bool bypass)
        {
            BubbleGateBypassed = bypass;
            RefreshBubbleGate();
        }

        private void RefreshBubbleGate()
        {
            BubbleGate = WaxBubbleGate.Evaluate(BubbleSeed, Furnace, EmbossHeaterUsed);
            if (spoonActive && (BubbleGateBypassed || BubbleGate.Passed))
                bubblesMayExist = true;
            if (solver == null) return;
            if (BubbleGateBypassed)
            {
                solver.SetInt("_BubbleGateMaxSlots", BubbleCapacity);
                solver.SetFloat("_BubbleMinimumRadius", BubbleMinimumRadius);
                solver.SetFloat("_BubbleMaximumRadius", BubbleMaximumRadius);
                solver.SetFloat("_BubbleMegaChance", BubbleMegaChance);
            }
            else if (BubbleGate.Passed)
            {
                solver.SetInt("_BubbleGateMaxSlots", BubbleGate.MaxBubbleCount);
                solver.SetFloat("_BubbleMinimumRadius", BubbleGate.MinimumRadius);
                solver.SetFloat("_BubbleMaximumRadius", BubbleGate.MaximumRadius);
                solver.SetFloat("_BubbleMegaChance", BubbleGate.MegaChance);
            }
            else
            {
                solver.SetInt("_BubbleGateMaxSlots", 0);
                solver.SetFloat("_BubbleMinimumRadius", BubbleMinimumRadius);
                solver.SetFloat("_BubbleMaximumRadius", BubbleMaximumRadius);
                solver.SetFloat("_BubbleMegaChance", 0f);
            }
        }

        internal void SetRimEmbossHeater(bool active, float centerX = 0f, float? innerRadius = null, float? outerRadius = null)
        {
            if (active)
            {
                bubblesMayExist = true;
                fixedPoolSurface = null;
                InvalidateFormedStamp("エンボスヒーター");
                RimHeaterCenterX = centerX;
                RimHeaterInnerRadius = Mathf.Max(0f, innerRadius ?? (StampRadius + EmbossHeaterRimInnerOffset));
                RimHeaterOuterRadius = Mathf.Max(RimHeaterInnerRadius + 0.5f, outerRadius ?? (StampRadius + EmbossHeaterRimOuterOffset));
                if (!EmbossHeaterUsed) SetEmbossHeaterUsedForGate(true);
            }
            RimEmbossHeaterActive = active;
            if (solver == null) return;
            solver.SetVector("_RimHeaterZone", new Vector4(active ? 1f : 0f, RimHeaterCenterX, RimHeaterInnerRadius, RimHeaterOuterRadius));
            UploadRimHeaterParams();
        }

        // 発生率の差し替え口。シェーダーでは TryEmitBubble の抽選だけが参照する。
        internal void SetBubbleEmissionRates(float stirringPerParticleSecond, float pouringPerParticle)
        {
            if (float.IsNaN(stirringPerParticleSecond) || float.IsInfinity(stirringPerParticleSecond) || stirringPerParticleSecond < 0f
                || float.IsNaN(pouringPerParticle) || float.IsInfinity(pouringPerParticle) || pouringPerParticle < 0f)
                throw new ArgumentOutOfRangeException(nameof(stirringPerParticleSecond));
            solver.SetFloat("_BubbleStirringRate", stirringPerParticleSecond);
            solver.SetFloat("_BubblePouringRate", pouringPerParticle);
            EffectiveBubbleStirringRate = stirringPerParticleSecond;
            EffectiveBubblePouringRate = pouringPerParticle;
        }

        internal void SetBubbleSeed(int seed)
        {
            BubbleSeed = seed;
            solver.SetInt("_BubbleSeed", seed);
            RefreshBubbleGate();
        }

        private void UploadRimHeaterParams()
        {
            solver.SetVector(ShaderId.RimHeaterParams, new Vector4(EmbossHeaterExchange, EmbossHeaterOverheatTemperature,
                EmbossHeaterBoilBubbleRate * particleMassRatio, RimHeaterElapsedSeconds));
        }

        private static bool HasNonEmptyBubble(WaxBubble[] data)
        {
            if (data == null) return false;
            for (int i = 0; i < data.Length; i++)
                if (data[i].Phase != 0) return true;
            return false;
        }

        private void StepBubbles()
        {
            if (RimEmbossHeaterActive)
            {
                RimHeaterElapsedSeconds += StepSeconds;
                UploadRimHeaterParams();
            }
            int step = bubbleStep++;
            if (!MayHaveBubbles && !DisableS4Optimizations) return;
            solver.SetInt(ShaderId.BubbleStep, step);
            solver.Dispatch(updateBubbles, BubbleCapacity / ThreadsPerGroup, 1, 1);
        }

        private void ResetBubbles(WaxBubble[] initial = null)
        {
            bubbleStep = 0;
            RimHeaterElapsedSeconds = 0f;
            EmbossHeaterUsed = false;
            SetRimEmbossHeater(false);
            RefreshBubbleGate();
            bubblesMayExist = HasNonEmptyBubble(initial)
                || (spoonActive && (BubbleGateBypassed || BubbleGate.Passed))
                || RimEmbossHeaterActive;
            bubblesBuffer.SetData(initial ?? emptyBubbles);
            Array.Copy(initial ?? emptyBubbles, BubbleSamples, BubbleCapacity);
            SummarizeBubbles();
            nextBubbleReadbackTime = 0f;
        }

        // 蝋のコンパクト化と同じ対応表で追従先を付け替える。スプーン内の泡は持ち込まない。
        private void CapturePouredBubbles(int[] oldToNew)
        {
            ReadBubbles();
            pouredInitialBubbles = new WaxBubble[BubbleCapacity];
            for (int i = 0; i < BubbleCapacity; i++)
            {
                WaxBubble bubble = BubbleSamples[i];
                if (bubble.Phase == 0 || bubble.Phase == 4 || !bubble.Poured) continue;
                int host = bubble.Host;
                int mapped = host >= 0 && host < oldToNew.Length ? oldToNew[host] : -1;
                if (mapped < 0 && bubble.Phase != 3) continue;
                bubble.OffsetHost.w = mapped;
                pouredInitialBubbles[i] = bubble;
            }
        }

        internal void ReadBubbles()
        {
            using (BubbleReadbackWait.Auto()) bubblesBuffer.GetData(BubbleSamples);
            SummarizeBubbles();
        }

        internal void UpdateBubbleSummary()
        {
            if (bubbleReadbackPending)
            {
                if (!bubbleReadback.done) return;
                if (bubbleReadbackVersion == stateVersion)
                {
                    if (bubbleReadback.hasError) ReadBubbles();
                    else
                    {
                        bubbleReadback.GetData<WaxBubble>().CopyTo(BubbleSamples);
                        SummarizeBubbles();
                    }
                }
                bubbleReadbackPending = false;
            }
            if (!MayHaveBubbles && !DisableS4Optimizations) return;
            // 仮: 表示だけ0.2秒間隔の非同期読み戻し。運搬・脱出判定は固定ステップのGPUで行う。
            if (Count == 0 || Time.unscaledTime < nextBubbleReadbackTime) return;
            nextBubbleReadbackTime = Time.unscaledTime + SummaryReadbackInterval;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                bubbleReadbackVersion = stateVersion;
                bubbleReadback = AsyncGPUReadback.Request(bubblesBuffer);
                bubbleReadbackPending = true;
            }
            else ReadBubbles();
        }

        private void SummarizeBubbles()
        {
            MobileBubbleCount = FrozenBubbleCount = EscapedBubbleCount = HeaterRemovedBubbleCount
                = BoilBubbleCount = PouredBubbleCount = FrozenPouredBubbleCount = 0;
            foreach (WaxBubble bubble in BubbleSamples)
            {
                if (bubble.Phase == 0) continue;
                if (bubble.Phase == 4)
                {
                    HeaterRemovedBubbleCount++;
                    continue;
                }
                if (bubble.Phase == 1) MobileBubbleCount++;
                if (bubble.Phase == 2) FrozenBubbleCount++;
                if (bubble.Phase == 3) EscapedBubbleCount++;
                if (bubble.State.w == 3f) BoilBubbleCount++;
                if (bubble.Poured) PouredBubbleCount++;
                if (bubble.Poured && bubble.Phase == 2) FrozenPouredBubbleCount++;
            }
        }

        private void DisposeBubbles()
        {
            if (bubbleReadbackPending && !bubbleReadback.done) bubbleReadback.WaitForCompletion();
            bubbleReadbackPending = false;
            bubblesBuffer?.Release();
        }
    }
}
