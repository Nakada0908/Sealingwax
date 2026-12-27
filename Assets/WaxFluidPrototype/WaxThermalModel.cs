using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxKind { Runny, Tenacious, GlitterTenacious, Sunflower, GlueGun }
    internal enum WaxBaseKind { Marble, SiliconeMat }

    // 05-1～05-2 の仮の熱・粘度・固化設定。実測の材料定数ではない。
    internal static class WaxThermalModel
    {
        // 仮の温度 (℃)、熱交換速度 (/秒)、粘度の無次元係数。
        internal const float AmbientTemperature = 25f;
        // 項目202: 低温域の冷却速度の下限 (℃/秒)。ユーザーが 5.0 は速すぎるとして 1.0 を指定（2026-12-23）。
        // 項目212: 開始温度を 50→55℃ に引き上げ（ユーザーの実プレイ感覚、2026-12-24）。55→25℃を30秒で終える。
        internal const float CoolingTailTemperature = 55f;
        internal const float CoolingTailSpeed = 1.0f;
        private const float SolidificationOffset = 10f;
        internal const float InitialWaxTemperature = 80f;
        internal const float DefaultTemperatureLimit = 100f;
        internal const float MaximumTemperatureLimit = 100f;
        internal const float ReferenceTemperature = 80f;
        internal const float MinimumViscosity = 0.03f;
        internal const float MaximumViscosity = 0.94f;
        // The original ambient loss is kept for spoon wax and for active reheating.
        internal const float LegacyAirExchange = 0.035f;
        // 項目129b: 項目98（×0.7）の冷却レートをさらに×0.5にし、注ぎ後の作業時間を確保する。
        // 接触のない表面と内部の速度差は0.028/秒。大理石に接する薄膜は80→50℃に約3.89秒、
        // 接触のない内部は100→50℃に約44.84秒（いずれも室温25℃の単純冷却モデル）。
        internal const float DefaultAirCooling = 0.0525f;
        internal const float DefaultBulkCooling = 0.0245f;
        internal const float DefaultMarbleExchange = 0.15f;
        // 22: 一様な台。熱容量は1仕込み (1.5g) の蝋に対する比。放熱は室温との差に比例。
        internal const float DefaultBaseTemperature = 25f;
        internal const float DefaultBaseCapacityRatio = 1f;
        internal const float DefaultBaseCooling = 0.00875f;
        internal const float BaseHeatScale = 65536f; // 1粒子を1℃冷やした熱量の固定小数点表現。
        internal const float ReheatMarbleExchange = 0.70f;
        internal const float DefaultSiliconeMatExchange = 0.09f;
        internal const float DefaultHeadExchange = 0.80f;
        // 実際に縁を越えた液体だけ、融点付近で冷却を緩める。高温時の接触係数は通常と同じ。
        // 融点+5～+15℃で通常の流出時の係数に滑らかに戻す。床摩擦の緩和は独立に1.5秒間。
        internal const float FreshAirCooling = 0.055f;
        internal const float FreshSlowOffset = 5f;
        internal const float FreshHotOffset = 15f;
        internal const float FreshAirFactor = 0.30f;
        internal const float FreshBaseFactor = 0.09f;
        internal const float MinimumCoolingRate = 0.01f;
        internal const float MaximumCoolingRate = 2f;
        internal const float SpoonExchange = 1f;
        internal const float DefaultSpoonHeatingExchange = 0.6f;
        // 金属スプーンの熱容量を想定した放熱係数 (/秒)。実機確認で最終値を決めるまでの暫定値。
        internal const float SpoonCoolingExchange = 0.06f;
        // 仮: 片面ヒーターの熱交換速度 (/秒)。直接照射する半分だけに適用する。
        internal const float ReheatExchange = 3f;
        // 仮の押印温度帯。操作を制限せず、固化判定にも使わない。
        internal const float StampReadyMaximum = 75f;
        internal const float StampReadyMinimum = 55f;

        // 融点 (℃)、80℃の粘度、温度スケール (℃)。高粘度側は Tenacious と同じ温度依存で
        // 冷却中も粘度の順を保ち、固化前には上限 0.94 に達しないようにする。
        private static (float melt, float mu80, float scale) Parameters(WaxKind kind) => kind switch
        {
            WaxKind.Runny => (60f, 0.18f, 20f),
            WaxKind.Tenacious or WaxKind.GlitterTenacious => (70f, 0.54f, 60f),
            // 製品仕様 74～80℃の中点。μ80 は Tenacious の 1.25 倍と仮定。
            WaxKind.Sunflower => (77f, 0.675f, 60f),
            // 項目153: 旧固化温度65℃で粘度0.92以下（0.715×exp(15/60)≒0.9181）かつ4.5 mmの
            // 2滴合流検証に合格した小数第3位最大の μ80 を維持（当時0.716fは接触0.050秒で不合格）。
            // 項目198: 透明なグルースティックに統合し、融点85℃・固化点75℃に引き上げる。
            // 固化点での粘度は 0.715×exp(5/60)≒0.777。融点は加熱上限100℃での平衡温度（約97.46℃）より低い。
            WaxKind.GlueGun => (85f, 0.715f, 60f),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        internal static Vector4[] BuildKindTable()
        {
            var kinds = (WaxKind[])Enum.GetValues(typeof(WaxKind));
            var table = new Vector4[kinds.Length];
            foreach (WaxKind kind in kinds)
            {
                var (melt, mu80, scale) = Parameters(kind);
                table[(int)kind] = new Vector4(melt, melt - SolidificationOffset, mu80, scale);
            }
            return table;
        }

        internal static float MeltingTemperature(WaxKind kind) => Parameters(kind).melt;

        // 固化温度以下で固定、融点以上で再流動。その間は直前の相を保つ。
        internal static float SolidificationTemperature(WaxKind kind) => MeltingTemperature(kind) - SolidificationOffset;
        internal static float RemeltingTemperature(WaxKind kind) => MeltingTemperature(kind);

        internal static float ReferenceViscosity(WaxKind kind) => Parameters(kind).mu80;
        internal static float ViscosityTemperatureScale(WaxKind kind) => Parameters(kind).scale;

        // 仮: μ(T) = clamp(μ80 × exp((80 - T) / scale), 0.03, 0.94)。GPU と同じ式。
        internal static float ViscosityAt(float temperature, WaxKind kind)
        {
            var wax = Parameters(kind);
            return (float)Math.Max(MinimumViscosity, Math.Min(MaximumViscosity,
                wax.mu80 * Math.Exp((ReferenceTemperature - temperature) / wax.scale)));
        }

        // 室温への放熱を含む平衡温度。スプーンを上限まで加熱しても蝋はこの温度までしか上がらない。
        internal static float SpoonEquilibrium(float spoon) =>
            (spoon * SpoonExchange + AmbientTemperature * LegacyAirExchange) / (SpoonExchange + LegacyAirExchange);

        // 同時に接する室温・接触物への Newton 冷却を解析積分し、固定ステップでも行き過ぎない。
        internal static float Exchange(float temperature, float contactTemperature, float contactRate, float seconds)
        {
            float totalRate = LegacyAirExchange + contactRate;
            float target = (AmbientTemperature * LegacyAirExchange + contactTemperature * contactRate) / totalRate;
            return target + (temperature - target) * (float)Math.Exp(-totalRate * seconds);
        }
    }
}
