#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxThermalChecks
    {
        [MenuItem("シーリングワックス/検証/05-1 温度と粘度")]
        public static void Run()
        {
            // Existing menus form a regression chain: 04-2 → 04-1 → 03-2 → 03-1.
            WaxParticleColorChecks.RunMarbleSurface();
            CheckTemperatureAndViscosity();
            Debug.Log("05-1 温度と粘度の検証に合格しました。加熱時の温度上限、GPUの温度・粘度式、同温度での流動差、スプーン・土台・ヘッドの接触、土台ごとの押印温度帯までの時間、温度の引き継ぎと再実行、全設定の1.5g・赤0.6g・金0.9g、および03-1～04-2を確認済み。広がり方と押印形状の差は試験シーンでも確認してください。");
        }

        internal static void CheckTemperatureAndViscosity()
        {
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            CheckViscosityAndFlow(fluid);
            CheckContacts(fluid);
            CheckTemperatureLimit(fluid);
            CheckCoolingWindow(fluid);
            CheckBatchConservation(fluid);
        }

        private static void CheckViscosityAndFlow(WaxFluidSimulation fluid)
        {
            float runnyTravel = StirAndRelease(fluid, WaxKind.Runny, 80f, out float runnyTemperature, out float runnyViscosity);
            float thickTravel = StirAndRelease(fluid, WaxKind.Tenacious, 80f, out float thickTemperature, out float thickViscosity);
            Require(Mathf.Abs(runnyTemperature - thickTemperature) < 0.0001f, "蝋の種類で同条件の温度が変わっています。");
            Require(thickViscosity > runnyViscosity * 2f && runnyTravel > thickTravel + 0.01f,
                "同温度で蝋の種類による粘度と実際の流動の差が出ません。");
            float coldTravel = StirAndRelease(fluid, WaxKind.Runny, 55f, out _, out float coldViscosity);
            Require(coldViscosity > runnyViscosity && coldTravel < runnyTravel,
                "同じ蝋を冷やしても粘度と流れにくさが増しません。");
        }

        private static float StirAndRelease(WaxFluidSimulation fluid, WaxKind kind, float temperature,
            out float measuredTemperature, out float measuredViscosity)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            fluid.SetSpoonTemperature(temperature);
            var position = new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius, 0f, 0f);
            Require(fluid.TryAppendParticles(new[] { position }, 1, new[] { WaxParticleColor.Units }, temperature),
                "流動比較用の液体を生成できません。");
            fluid.SetStirrer(true, new Vector3(position.x, position.y, position.z), Vector3.forward * 24f);
            fluid.Step(false, 28f, 0f);
            fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
            fluid.Step(false, 28f, 0f);
            measuredTemperature = ReadTemperature(fluid);
            var viscosity = new float[1];
            fluid.Viscosities.GetData(viscosity, 0, 0, 1);
            measuredViscosity = viscosity[0];
            Require(Mathf.Abs(measuredViscosity - WaxThermalModel.ViscosityAt(measuredTemperature, kind)) < 0.00001f,
                "GPUの粘度が温度から計算した係数と一致しません。");
            Require(fluid.Count == 1 && fluid.ReadColorTotals() == WaxParticleColor.Units,
                "温度・粘度を変えると質量または色が変わりました。");
            var positions = new Vector4[1];
            fluid.Positions.GetData(positions, 0, 0, 1);
            return positions[0].z;
        }

        private static void CheckContacts(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            fluid.SetSpoonTemperature(100f);
            Require(fluid.TryAppendParticles(new[]
            {
                new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius, 0f, 0f)
            }, 1, null, 30f), "スプーンの接触検証を準備できません。");
            for (int i = 0; i < 120; i++) fluid.Step(false, 28f, 0f);
            Require(ReadTemperature(fluid) > 60f, "加熱したスプーンから蝋へ熱が伝わりません。");

            PrepareDepositedParticle(fluid, 80f, 8f);
            fluid.Step(false, 28f, 0f);
            float air = ReadTemperature(fluid);
            Require(air < 80f && air > 79f, "落下中の蝋の室温への放熱が不正です。");
            PrepareDepositedParticle(fluid, 80f, 8f);
            // x=6 is outside the groove; its head underside touches y=8.
            fluid.Step(true, 8f + WaxFluidSimulation.ParticleRadius, 0f);
            Require(ReadTemperature(fluid) < air - 0.1f, "接触したヘッドへ熱が逃げません。");
        }

        private static void CheckCoolingWindow(WaxFluidSimulation fluid)
        {
            var marble = CoolingWindow(fluid, WaxBaseKind.Marble);
            var silicone = CoolingWindow(fluid, WaxBaseKind.SiliconeMat);
            Require(marble.begin < silicone.begin && marble.end - marble.begin < silicone.end - silicone.begin,
                "大理石とシリコンマットで押せるまでの時間・押印温度帯の長さが変わりません。");
            Debug.Log($"05-1 仮の単粒子接触試験：大理石の押印目安 {marble.begin:F3}～{marble.end:F3}秒、シリコンマット {silicone.begin:F3}～{silicone.end:F3}秒。実物の秒数ではありません。");
        }

        private static void CheckTemperatureLimit(WaxFluidSimulation fluid)
        {
            const float lowerLimit = WaxThermalModel.InitialWaxTemperature;
            var beads = new WaxBeadMelting { Heating = true };
            for (int step = 0; step < 3600; step++) beads.Step(WaxFluidSimulation.StepSeconds, null);
            Require(beads.Temperature > WaxBeadMelting.MeltingTemperature
                && beads.Temperature <= WaxThermalModel.DefaultTemperatureLimit
                && beads.SpoonTemperature <= WaxThermalModel.DefaultTemperatureLimit,
                "加熱を続けるとビーズかスプーンが温度上限を外れます。");
            beads.TemperatureLimit = lowerLimit;
            beads.Step(WaxFluidSimulation.StepSeconds, null);
            Require(beads.Temperature <= lowerLimit && beads.SpoonTemperature <= lowerLimit,
                "加熱中に上限を下げてもビーズやスプーンの温度に反映されません。");

            fluid.ResetMelting();
            var position = new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius, 0f, 0f);
            Require(fluid.TryAppendParticles(new[] { position }, 1, null, 120f)
                && ReadTemperature(fluid) == WaxThermalModel.DefaultTemperatureLimit,
                "液体の投入時に既定の温度上限が反映されません。");
            fluid.SetSpoonTemperature(120f);
            fluid.SetTemperatureLimit(lowerLimit);
            fluid.Step(false, 28f, 0f);
            Require(ReadTemperature(fluid) <= lowerLimit, "液体の熱更新に新しい上限が反映されません。");
            fluid.SetTemperatureLimit(WaxThermalModel.DefaultTemperatureLimit);
        }

        private static (float begin, float end) CoolingWindow(WaxFluidSimulation fluid, WaxBaseKind kind)
        {
            fluid.SetBaseKind(kind);
            PrepareDepositedParticle(fluid, 80f, WaxFluidSimulation.ParticleRadius);
            float begin = -1f;
            float end = -1f;
            float previous = 80f;
            for (int step = 1; step <= 1200; step++)
            {
                fluid.Step(false, 28f, 0f);
                float temperature = ReadTemperature(fluid);
                Require(temperature <= previous && temperature >= WaxThermalModel.AmbientTemperature,
                    "土台への放熱で温度が逆転または行き過ぎています。");
                previous = temperature;
                if (begin < 0f && temperature <= WaxThermalModel.StampReadyMaximum)
                    begin = step * WaxFluidSimulation.StepSeconds;
                if (temperature > WaxThermalModel.StampReadyMinimum) continue;
                end = step * WaxFluidSimulation.StepSeconds;
                break;
            }
            Require(begin >= 0f && end > begin, "仮の押印温度帯を通過しませんでした。");
            return (begin, end);
        }

        private static void PrepareDepositedParticle(WaxFluidSimulation fluid, float temperature, float height)
        {
            fluid.ResetMelting();
            var position = new Vector4(6f, height, 0f, 1f);
            Require(fluid.TryAppendParticles(new[] { position }, 1, null, temperature) && fluid.CapturePouredWax(),
                "注いだ蝋の温度検証を準備できません。");
            fluid.Reset();
            Require(ReadTemperature(fluid) == temperature, "注ぐ→押印の切替で温度が変わりました。");
            fluid.Step(false, 28f, 0f);
            fluid.Reset();
            Require(ReadTemperature(fluid) == temperature, "再実行時に注いだときの温度を再現できません。");
        }

        private static void CheckBatchConservation(WaxFluidSimulation fluid)
        {
            fluid.Reset(false, true);
            var positions = new Vector4[WaxBeadMelting.MaximumParticles];
            fluid.Positions.GetData(positions, 0, 0, positions.Length);
            var colors = new int[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i].w = 1f;
                colors[i] = i < WaxBeadMelting.ParticlesPerBead * 2 ? WaxParticleColor.Units : 0;
            }
            foreach (WaxKind wax in new[] { WaxKind.Runny, WaxKind.Tenacious })
            foreach (WaxBaseKind substrate in new[] { WaxBaseKind.Marble, WaxBaseKind.SiliconeMat })
            {
                fluid.ResetMelting();
                fluid.SetWaxKind(wax);
                fluid.SetBaseKind(substrate);
                Require(fluid.TryAppendParticles(positions, positions.Length, colors, 85f), "1.5gの検証を準備できません。");
                for (int step = 0; step < 30; step++) fluid.Step(false, 28f, 0f);
                int poured = fluid.ReadPouredCount();
                // Injected deposited particles already have w=1, so the transition counter stays zero.
                Require(poured == 0 && fluid.CapturePouredWax(), "注いだ蝋の分類が不正です。");
                fluid.Reset();
                for (int step = 0; step < 30; step++) fluid.Step(true, 2.3f, 0f);
                Require(fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m, "熱設定で1.5gが変わりました。");
                long red = fluid.ReadColorTotals();
                long gold = (long)fluid.Count * WaxParticleColor.Units - red;
                Require(Math.Abs(WaxParticleColor.Grams(red) - 0.6m) <= WaxParticleColor.ToleranceGrams
                    && Math.Abs(WaxParticleColor.Grams(gold) - 0.9m) <= WaxParticleColor.ToleranceGrams
                    && fluid.ColorErrorUnits == 0, "熱設定で赤0.6g・金0.9gの保存が崩れました。");
            }
        }

        private static float ReadTemperature(WaxFluidSimulation fluid)
        {
            var thermal = new Vector4[1];
            fluid.ThermalState.GetData(thermal, 0, 0, 1);
            return thermal[0].x;
        }
    }
}
#endif
