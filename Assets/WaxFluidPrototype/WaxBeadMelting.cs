using System;

namespace Sealingwax.Prototype
{
    // CPU phase state. Integer portions prevent fractional particles or accumulated mass drift.
    internal sealed class WaxBeadMelting
    {
        internal const int BeadsPerBatch = 5;
        // 0.75 mm 格子で1粒子 = 0.0003 g、1シール = 5,000粒子。
        internal const int ParticlesPerBead = 1000;
        internal const int MaximumParticles = BeadsPerBatch * ParticlesPerBead;
        internal const decimal GramsPerBead = 0.3m; // 実測値。
        internal const decimal GramsPerParticle = GramsPerBead / ParticlesPerBead;

        // 仮の温度 (℃)、融解速度 (粒子/ビーズ/秒)。実物の物性ではない。
        internal const float AmbientTemperature = WaxThermalModel.AmbientTemperature;
        internal const float MeltingTemperature = WaxThermalModel.MeltingTemperature;
        private const float MeltParticlesPerSecond = ParticlesPerBead / 10f;

        private readonly int[] remaining = new int[BeadsPerBatch];
        private readonly float[] meltCredit = new float[BeadsPerBatch];

        internal bool HasBatch { get; private set; }
        internal bool Heating { get; set; }
        internal float TemperatureLimit { get; set; } = WaxThermalModel.DefaultTemperatureLimit;
        internal float HeatingExchange { get; set; } = WaxThermalModel.DefaultSpoonHeatingExchange;
        internal float Temperature { get; private set; } = AmbientTemperature;
        internal float SpoonTemperature { get; private set; } = AmbientTemperature;
        internal decimal InputGrams => HasBatch ? BeadsPerBatch * GramsPerBead : 0m;
        internal decimal SolidGrams
        {
            get
            {
                int portions = 0;
                foreach (int amount in remaining)
                {
                    portions += amount;
                }
                return portions * GramsPerParticle;
            }
        }

        internal int RemainingParticles(int bead) => remaining[bead];

        internal bool AddBatch()
        {
            if (HasBatch)
            {
                return false;
            }
            HasBatch = true;
            for (int bead = 0; bead < BeadsPerBatch; bead++)
            {
                remaining[bead] = ParticlesPerBead;
            }
            return true;
        }

        internal void Reset()
        {
            HasBatch = false;
            Heating = false;
            Temperature = AmbientTemperature;
            SpoonTemperature = AmbientTemperature;
            Array.Clear(remaining, 0, remaining.Length);
            Array.Clear(meltCredit, 0, meltCredit.Length);
        }

        // emit(bead, first portion, count) commits particles to the actual solver before solid is removed.
        internal void Step(float seconds, Func<int, int, int, bool> emit)
        {
            if (seconds <= 0f)
            {
                return;
            }
            // 仮: ヒーター→スプーン→ビーズ。スプーンを加熱・冷却してから接触熱を伝える。
            float target = Heating ? TemperatureLimit : AmbientTemperature;
            float rate = Heating ? HeatingExchange : WaxThermalModel.SpoonCoolingExchange;
            SpoonTemperature = Math.Min(TemperatureLimit,
                target + (SpoonTemperature - target) * (float)Math.Exp(-rate * seconds));
            Temperature = Math.Min(TemperatureLimit,
                WaxThermalModel.Exchange(Temperature, SpoonTemperature, WaxThermalModel.SpoonExchange, seconds));
            // 仮: 加熱を止めると融解も止める。液体の再凝固は後続タスクで扱う。
            if (!HasBatch || !Heating || Temperature < MeltingTemperature)
            {
                return;
            }

            for (int bead = 0; bead < BeadsPerBatch; bead++)
            {
                if (remaining[bead] == 0)
                {
                    continue;
                }
                meltCredit[bead] = Math.Min(remaining[bead], meltCredit[bead] + MeltParticlesPerSecond * seconds);
                int count = (int)meltCredit[bead];
                if (count == 0 || !emit(bead, ParticlesPerBead - remaining[bead], count))
                {
                    continue;
                }
                remaining[bead] -= count;
                meltCredit[bead] -= count;
            }
        }
    }
}
