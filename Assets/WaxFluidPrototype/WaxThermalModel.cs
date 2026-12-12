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
        internal const float MeltingTemperature = 60f;
        internal const float InitialWaxTemperature = 80f;
        internal const float DefaultTemperatureLimit = 85f;
        internal const float MaximumTemperatureLimit = 100f;
        internal const float ReferenceTemperature = 80f;
        private const float RunnyViscosityTemperatureScale = 20f;
        private const float TenaciousViscosityTemperatureScale = 60f;
        internal const float MinimumViscosity = 0.03f;
        internal const float MaximumViscosity = 0.94f;
        // The original ambient loss is kept for spoon wax and for active reheating.
        internal const float LegacyAirExchange = 0.035f;
        // 注いだ薄膜では外気と土台の冷却が重なる。大理石上で80→50℃に約2.32秒、
        // 接触のない内部でも85→50℃に約10.94秒。表面と内部の速度差は0.08/秒を保つ。
        internal const float DefaultAirCooling = 0.16f;
        internal const float DefaultBulkCooling = 0.08f;
        internal const float DefaultMarbleExchange = 0.18f;
        internal const float ReheatMarbleExchange = 0.70f;
        internal const float DefaultSiliconeMatExchange = 0.09f;
        internal const float DefaultHeadExchange = 0.80f;
        internal const float MinimumCoolingRate = 0.01f;
        internal const float MaximumCoolingRate = 2f;
        internal const float SpoonExchange = 1f;
        internal const float DefaultSpoonHeatingExchange = 0.6f;
        internal const float SpoonCoolingExchange = 0.2f;
        // 仮: 50℃以下で固定、60℃以上で再流動。中間温度では直前の相を保ち、ちらつきを防ぐ。
        internal const float SolidificationTemperature = 50f;
        internal const float RemeltingTemperature = MeltingTemperature;
        // 仮: 片面ヒーターの熱交換速度 (/秒)。直接照射する半分だけに適用する。
        internal const float ReheatExchange = 3f;
        // 仮の押印温度帯。操作を制限せず、固化判定にも使わない。
        internal const float StampReadyMaximum = 75f;
        internal const float StampReadyMinimum = 55f;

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
