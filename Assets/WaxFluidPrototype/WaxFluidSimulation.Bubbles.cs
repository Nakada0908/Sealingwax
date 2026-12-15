using System;
using System.Runtime.InteropServices;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal enum WaxFurnace { Candle, Electric }

    // WaxBubbles.hlsl / WaxBubbles.shader と同じ48バイト。識別番号はバッファの添字+1。
    [StructLayout(LayoutKind.Sequential)]
    internal struct WaxBubble
    {
        internal Vector4 PositionRadius;
        internal Vector4 OffsetHost; // xyz = 蝋粒子からのずれ、w = 追従先の粒子番号。
        internal Vector4 State; // x = 未発生0 / 移動1 / 固化残留2 / 脱出3、y = 注いだ印、z = 露出秒、w = 発生源（混ぜ1 / 注ぎ2）。
        internal int Phase => (int)State.x;
        internal int Host => (int)OffsetHost.w;
        internal bool Poured => State.y > 0.5f;
        internal float Diameter => PositionRadius.w * 2f;
    }

    internal sealed partial class WaxFluidSimulation
    {
        private static readonly ProfilerMarker BubbleReadbackWait = new("Wax fluid: sync readback (bubbles)");

        // 仮: 1仕込みにつき最大256件。脱出後も同じ番号で記録し、再利用しない。
        internal const int BubbleCapacity = 256;
        // 粒子数を変えても質量あたりの発生期待値を保つ。現在は 0.0003g / 0.001g = 0.30。
        private const float RelativeParticleMass = (float)(WaxBeadMelting.GramsPerParticle / 0.001m);
        // 14 暫定値。CPUモデルの平均攪拌量0.078で4秒混ぜると、5000粒子 × 0.018 × 0.30 × 0.078 × 4 ≈ 8.4個（空き枠補正前）。
        // 係数0.012では8シードとも表面に残らなかったため、0.018まで戻した。
        internal const float BubbleStirringRate = 0.018f * RelativeParticleMass;
        // 越境1粒子あたり 0.0012 × 0.30 = 0.00036。3000～5000粒子の注ぎで約1.08～1.80個。
        internal const float BubblePouringRate = 0.0012f * RelativeParticleMass;
        // 10-1: 仮の気泡耐性 +30% に対し、発生率をろうそく炉の70%にする。
        internal const float ElectricFurnaceBubbleRateFactor = 0.70f;
        internal const float BubbleMinimumRadius = 0.18f;
        internal const float BubbleMaximumRadius = 0.50f;
        // 暫定: まれに縁を大きくえぐる巨大気泡の発生確率（1発生あたり0.5%、典型ろうそく炉約10個で20印に約1回）。
        internal const float BubbleMegaChance = 0.005f;
        // 暫定: 巨大気泡の半径範囲（直径3.0～6.0mm、実物写真の縁クレーター約4.5～6.0mmに基づく）。
        internal const float BubbleMegaMinimumRadius = 1.50f;
        internal const float BubbleMegaMaximumRadius = 3.00f;
        internal const float BubbleRiseSpeed = 0.35f;
        internal const float BubbleExposureSeconds = 0.6f; // 仮: 落下中の疎な粒子を即座に脱出扱いにしない猶予。
        internal int BubbleSeed { get; private set; } = 6202;
        internal WaxFurnace Furnace { get; private set; } = WaxFurnace.Candle;
        internal float EffectiveBubbleStirringRate { get; private set; }
        internal float EffectiveBubblePouringRate { get; private set; }
        internal ComputeBuffer Bubbles { get; private set; }
        internal readonly WaxBubble[] BubbleSamples = new WaxBubble[BubbleCapacity];
        internal int MobileBubbleCount { get; private set; }
        internal int FrozenBubbleCount { get; private set; }
        internal int EscapedBubbleCount { get; private set; }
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
            Bubbles = new ComputeBuffer(BubbleCapacity, Marshal.SizeOf<WaxBubble>());
            solver.SetInt("_BubbleCapacity", BubbleCapacity);
            SetBubbleSeed(BubbleSeed);
            SetFurnace(WaxFurnace.Candle);
            solver.SetFloat("_BubbleMinimumRadius", BubbleMinimumRadius);
            solver.SetFloat("_BubbleMaximumRadius", BubbleMaximumRadius);
            solver.SetFloat("_BubbleMegaChance", BubbleMegaChance);
            solver.SetFloat("_BubbleMegaMinimumRadius", BubbleMegaMinimumRadius);
            solver.SetFloat("_BubbleMegaMaximumRadius", BubbleMegaMaximumRadius);
            solver.SetFloat("_BubbleRiseSpeed", BubbleRiseSpeed);
            solver.SetFloat("_BubbleExposureSeconds", BubbleExposureSeconds);
            // UAVは7個。読み取りだけで、蝋の位置・温度・色へ書き込まない。
            updateBubbles = Bind("UpdateBubbles", ("_Bubbles", Bubbles), ("_Positions", Positions),
                ("_Predicted", predicted), ("_ThermalState", ThermalState), ("_Viscosity", viscosity),
                ("_CellHeads", cellHeads), ("_Next", next));
            moveSpoonBubbles = Bind("MoveSpoonBubbles", ("_Bubbles", Bubbles));
        }

        internal void SetFurnace(WaxFurnace furnace)
        {
            float factor = furnace == WaxFurnace.Electric ? ElectricFurnaceBubbleRateFactor : 1f;
            float massRatio = (float)(ParticleGrams / WaxBeadMelting.GramsPerParticle);
            SetBubbleEmissionRates(BubbleStirringRate * factor * massRatio, BubblePouringRate * factor * massRatio);
            Furnace = furnace;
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
        }

        private void StepBubbles()
        {
            solver.SetInt("_BubbleStep", bubbleStep++);
            solver.Dispatch(updateBubbles, BubbleCapacity / ThreadsPerGroup, 1, 1);
        }

        private void ResetBubbles(WaxBubble[] initial = null)
        {
            bubbleStep = 0;
            Bubbles.SetData(initial ?? emptyBubbles);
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
                if (bubble.Phase == 0 || !bubble.Poured) continue;
                int host = bubble.Host;
                int mapped = host >= 0 && host < oldToNew.Length ? oldToNew[host] : -1;
                if (mapped < 0 && bubble.Phase != 3) continue;
                bubble.OffsetHost.w = mapped;
                pouredInitialBubbles[i] = bubble;
            }
        }

        internal void ReadBubbles()
        {
            using (BubbleReadbackWait.Auto()) Bubbles.GetData(BubbleSamples);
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
            // 仮: 表示だけ0.2秒間隔の非同期読み戻し。運搬・脱出判定は固定ステップのGPUで行う。
            if (Count == 0 || Time.unscaledTime < nextBubbleReadbackTime) return;
            nextBubbleReadbackTime = Time.unscaledTime + 0.2f;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                bubbleReadbackVersion = stateVersion;
                bubbleReadback = AsyncGPUReadback.Request(Bubbles);
                bubbleReadbackPending = true;
            }
            else ReadBubbles();
        }

        private void SummarizeBubbles()
        {
            MobileBubbleCount = FrozenBubbleCount = EscapedBubbleCount = PouredBubbleCount = FrozenPouredBubbleCount = 0;
            foreach (WaxBubble bubble in BubbleSamples)
            {
                if (bubble.Phase == 0) continue;
                if (bubble.Phase == 1) MobileBubbleCount++;
                if (bubble.Phase == 2) FrozenBubbleCount++;
                if (bubble.Phase == 3) EscapedBubbleCount++;
                if (bubble.Poured) PouredBubbleCount++;
                if (bubble.Poured && bubble.Phase == 2) FrozenPouredBubbleCount++;
            }
        }

        private void DisposeBubbles()
        {
            if (bubbleReadbackPending && !bubbleReadback.done) bubbleReadback.WaitForCompletion();
            bubbleReadbackPending = false;
            Bubbles?.Release();
        }
    }
}
