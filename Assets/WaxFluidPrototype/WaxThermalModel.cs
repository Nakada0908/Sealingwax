using System;

namespace Sealingwax.Prototype
{
    internal enum WaxKind { Runny, Tenacious, GlitterTenacious }
    internal enum WaxBaseKind { Marble, SiliconeMat }

    // 05-1～05-2 の仮の熱・粘度・固化設定。実測の材料定数ではない。
    internal static class WaxThermalModel
    {
        // 仮の温度 (℃)、熱交換速度 (/秒)、粘度の無次元係数。
        internal const float AmbientTemperature = 25f;
        // 従来の融点をサラサラな蝋に残し、粘り強い蝋はラメの有無によらず高めに設定する。
        private const float RunnyMeltingTemperature = 60f;
        private const float TenaciousMeltingTemperature = 70f;
        private const float SolidificationOffset = 10f;
        internal const float InitialWaxTemperature = 80f;
        internal const float DefaultTemperatureLimit = 100f;
        internal const float MaximumTemperatureLimit = 100f;
        internal const float ReferenceTemperature = 80f;
        private const float RunnyViscosityTemperatureScale = 20f;
        private const float TenaciousViscosityTemperatureScale = 60f;
        internal const float MinimumViscosity = 0.03f;
        internal const float MaximumViscosity = 0.94f;
        // The original ambient loss is kept for spoon wax and for active reheating.
        internal const float LegacyAirExchange = 0.035f;
        // Runny の場合、外気と大理石の両方に接する薄膜は80→50℃に約2.63秒、
        // 接触のない内部は100→50℃に約15.69秒。表面と内部の速度差は0.08/秒を保つ。
        internal const float DefaultAirCooling = 0.15f;
        internal const float DefaultBulkCooling = 0.07f;
        internal const float DefaultMarbleExchange = 0.15f;
        internal const float ReheatMarbleExchange = 0.70f;
        internal const float DefaultSiliconeMatExchange = 0.09f;
        internal const float DefaultHeadExchange = 0.80f;
        internal const float MinimumCoolingRate = 0.01f;
        internal const float MaximumCoolingRate = 2f;
        internal const float SpoonExchange = 1f;
        internal const float DefaultSpoonHeatingExchange = 0.6f;
        internal const float SpoonCoolingExchange = 0.2f;
        // 仮: 片面ヒーターの熱交換速度 (/秒)。直接照射する半分だけに適用する。
        internal const float ReheatExchange = 3f;
        // 仮の押印温度帯。操作を制限せず、固化判定にも使わない。
        internal const float StampReadyMaximum = 75f;
        internal const float StampReadyMinimum = 55f;

        internal static float MeltingTemperature(WaxKind kind) => kind == WaxKind.Runny
            ? RunnyMeltingTemperature : TenaciousMeltingTemperature;

        // 固化温度以下で固定、融点以上で再流動。その間は直前の相を保つ。
        internal static float SolidificationTemperature(WaxKind kind) => MeltingTemperature(kind) - SolidificationOffset;
        internal static float RemeltingTemperature(WaxKind kind) => MeltingTemperature(kind);

        internal static float ReferenceViscosity(WaxKind kind) => kind == WaxKind.Runny ? 0.16f : 0.48f;

        internal static float ViscosityTemperatureScale(WaxKind kind) => kind == WaxKind.Runny
            ? RunnyViscosityTemperatureScale : TenaciousViscosityTemperatureScale;

        // 仮: μ(T) = clamp(μ80 × exp((80 - T) / scale), 0.03, 0.94)。GPU と同じ式。
        internal static float ViscosityAt(float temperature, WaxKind kind) => (float)Math.Max(MinimumViscosity,
            Math.Min(MaximumViscosity, ReferenceViscosity(kind)
                * Math.Exp((ReferenceTemperature - temperature) / ViscosityTemperatureScale(kind))));

        // 同時に接する室温・接触物への Newton 冷却を解析積分し、固定ステップでも行き過ぎない。
        internal static float Exchange(float temperature, float contactTemperature, float contactRate, float seconds)
        {
            float totalRate = LegacyAirExchange + contactRate;
            float target = (AmbientTemperature * LegacyAirExchange + contactTemperature * contactRate) / totalRate;
            return target + (temperature - target) * (float)Math.Exp(-totalRate * seconds);
        }
    }
}
