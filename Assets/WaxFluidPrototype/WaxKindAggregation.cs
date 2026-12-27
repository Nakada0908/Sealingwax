using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxKindAggregation
    {
        private static readonly Vector4[] KindTable = WaxThermalModel.BuildKindTable();
        private readonly int[] particleCounts = new int[KindTable.Length];
        private readonly int[] liquidCounts = new int[KindTable.Length];

        internal int ParticleCount { get; private set; }
        internal int LiquidCount { get; private set; }
        internal float LiquidFraction => ParticleCount > 0 ? LiquidCount / (float)ParticleCount : 0f;
        internal int ParticleCountFor(WaxKind kind) => particleCounts[(int)kind];
        internal int LiquidCountFor(WaxKind kind) => liquidCounts[(int)kind];

        // 3列がそろう範囲だけを集計し、範囲外の種類IDは分母・分子の両方から除く。
        // 有効な粒子がない場合の液体割合は0とする。
        internal static WaxKindAggregation Aggregate(ReadOnlySpan<uint> kindIds,
            ReadOnlySpan<float> temperatures, ReadOnlySpan<bool> wasLiquid)
        {
            var result = new WaxKindAggregation();
            int count = Math.Min(kindIds.Length, Math.Min(temperatures.Length, wasLiquid.Length));
            for (int i = 0; i < count; i++)
            {
                uint kindId = kindIds[i];
                result.Add(kindId, IsLiquid(kindId, temperatures[i], wasLiquid[i]));
            }
            return result;
        }

        internal static bool IsValidKind(uint kindId) => kindId < KindTable.Length;

        internal static bool IsLiquid(uint kindId, float temperature, bool wasLiquid)
        {
            if (!IsValidKind(kindId)) return false;
            Vector4 wax = KindTable[kindId];
            if (temperature >= wax.x) return true;
            if (temperature <= wax.y) return false;
            return wasLiquid;
        }

        // 読み戻し時は既存の走査で集計し、毎回の配列確保を避ける。
        internal void Clear()
        {
            Array.Clear(particleCounts, 0, particleCounts.Length);
            Array.Clear(liquidCounts, 0, liquidCounts.Length);
            ParticleCount = LiquidCount = 0;
        }

        internal void Add(uint kindId, bool liquid)
        {
            if (!IsValidKind(kindId)) return;
            particleCounts[kindId]++;
            ParticleCount++;
            if (!liquid) return;
            liquidCounts[kindId]++;
            LiquidCount++;
        }
    }
}
