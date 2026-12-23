#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxGlueCloudinessChecks
    {
        [MenuItem("シーリングワックス/検証/個別チェック/グルーの白濁（199）")]
        public static void Run()
        {
            foreach (object _ in CheckStirring(Debug.Log)) { }
            foreach (object _ in CheckPersistence(Debug.Log)) { }
            foreach (object _ in CheckOtherKinds(Debug.Log)) { }
            Debug.Log("199 グルーの白濁: PASS 3 / FAIL 0");
        }

        internal static IEnumerable<object> CheckStirring(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            using var fluid = CreateFluid();
            Prepare(fluid, WaxKind.GlueGun);
            Require(ReadColors(fluid)[0].GlueCloudiness == 1, "新しいグルーが透明ではありません。");
            Stir(fluid, 0f, 36);
            Require(ReadColors(fluid)[0].GlueCloudiness == 1, "静止した棒で濁りが増えました。");
            Stir(fluid, 4f, 36);
            int slow = ReadColors(fluid)[0].GlueCloudiness;
            yield return null;

            Prepare(fluid, WaxKind.GlueGun);
            Stir(fluid, 24f, 36);
            int fast = ReadColors(fluid)[0].GlueCloudiness;
            Require(slow > 1 && fast > slow, "攪拌速度に応じてグルーの濁りが増えていません。");
            RequireTotals(fluid, 1, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits), "白濁で RGB の総量が変わりました。");

            fluid.SetColorMixScales(0f, 1f);
            Stir(fluid, 24f, 12);
            Require(ReadColors(fluid)[0].GlueCloudiness == fast, "混色倍率0で濁りが増えました。");

            fluid.SetColorMixScales(WaxParticleColor.MaxMixScale, 1f);
            for (int i = 0; i < 4; i++)
            {
                if (reportProgress?.Invoke("攪拌による濁りの上限", i / 4f) == true) yield break;
                Stir(fluid, 24f, 90);
                yield return null;
            }
            int capped = ReadColors(fluid)[0].GlueCloudiness;
            Stir(fluid, 24f, 60);
            Require(capped > fast && capped < WaxParticleColor.Units + 1
                && ReadColors(fluid)[0].GlueCloudiness == capped, "濁りが上限で止まりません。");
            onJudgmentLine?.Invoke($"PASS 199-1 攪拌速度 4/24 mm/s: 濁り {Amount(slow):F4}/{Amount(fast):F4}、上限 {Amount(capped):F4}");
        }

        internal static IEnumerable<object> CheckPersistence(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            using var fluid = CreateFluid();
            Prepare(fluid, WaxKind.GlueGun);
            Stir(fluid, 24f, 36);
            int before = ReadColors(fluid)[0].GlueCloudiness;
            Require(before > 1, "静置試験用の濁りを作れません。");

            fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
            fluid.SetSpoonTemperature(WaxThermalModel.AmbientTemperature);
            for (int i = 0; i < 60; i++) fluid.Step(false, 28f, 0f);
            Require(ReadColors(fluid)[0].GlueCloudiness == before, "静置で濁りが変わりました。");

            // 固化境界を越えた状態から、実際の熱カーネルで再融解させる。
            fluid.SetAllParticleTemperaturesForDebug(fluid.SolidificationTemperature - 1f);
            fluid.Step(false, 28f, 0f);
            var thermal = new Vector4[1];
            fluid.ThermalState.GetData(thermal, 0, 0, 1);
            Require(thermal[0].z > 0.5f && ReadColors(fluid)[0].GlueCloudiness == before, "固化で濁りが変わりました。");
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            for (int i = 0; i < 4; i++)
            {
                if (reportProgress?.Invoke("固化したグルーを再加熱", i / 4f) == true) yield break;
                for (int step = 0; step < 60; step++) fluid.Step(false, 28f, 0f);
                Require(ReadColors(fluid)[0].GlueCloudiness == before, "加熱で濁りが変わりました。");
                yield return null;
            }
            fluid.ThermalState.GetData(thermal, 0, 0, 1);
            Require(thermal[0].z < 0.5f, "再融解できませんでした。");

            // 注ぎ終えた粒子の制御配置で、注ぎから押印への実際の保存・復元経路を通す。
            fluid.Positions.SetData(new[] { new Vector4(0f, fluid.CollisionRadius, 0f, 1f) });
            Require(fluid.CapturePouredWax(), "注ぎ後の濁りを保存できません。");
            fluid.Reset();
            Require(ReadColors(fluid)[0].GlueCloudiness == before, "注ぎ後の復元で濁りが失われました。");
            fluid.Step(true, 1.1f, 0f);
            fluid.SetAllParticleTemperaturesForDebug(WaxThermalModel.AmbientTemperature);
            fluid.Step(true, 1.1f, 0f);
            Require(ReadColors(fluid)[0].GlueCloudiness == before, "押印または固化で濁りが変わりました。");
            onJudgmentLine?.Invoke($"PASS 199-2 静置・固化・再加熱・注ぎ後の復元・押印で濁り {Amount(before):F4} を保持");
        }

        internal static IEnumerable<object> CheckOtherKinds(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            using var fluid = CreateFluid();
            foreach (WaxKind kind in WaxKindStock.AllKinds)
            {
                if (kind == WaxKind.GlueGun) continue;
                if (reportProgress?.Invoke($"{kind} の攪拌", (int)kind / 4f) == true) yield break;
                Prepare(fluid, kind);
                Stir(fluid, 24f, 36);
                Require(ReadColors(fluid)[0].GlueCloudiness == 0, $"{kind} に濁りが発生しました。");
                yield return null;
            }

            Prepare(fluid, WaxKind.GlueGun);
            fluid.SetWaxKind(WaxKind.Runny);
            Vector4 other = Positions(fluid)[0];
            other.x += fluid.ParticleSpacing;
            Require(fluid.TryAppendParticles(new[] { other }, 1, new[] { WaxParticleColor.GoldUnits }, fluid.TemperatureLimit),
                "混色試験の他種粒子を生成できません。");
            Stir(fluid, 24f, 36);
            WaxColorState[] colors = ReadColors(fluid);
            Require(colors[0].Units != WaxParticleColor.RedUnits && colors[1].Units != WaxParticleColor.GoldUnits,
                "異種粒子間で RGB の混色が起こりませんでした。");
            Require(colors[0].GlueCloudiness > 1 && colors[1].GlueCloudiness == 0, "種類をまたいで濁りが伝わりました。");
            RequireTotals(fluid, 2, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits) + WaxParticleColor.GoldUnits,
                "異種の混色で RGB の総量が変わりました。");
            onJudgmentLine?.Invoke("PASS 199-3 他4種および異種混色時、グルー由来の粒子だけが濁る");
        }

        private static WaxFluidSimulation CreateFluid()
        {
            Require(SystemInfo.supportsComputeShaders, "199: Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "199: 流体ソルバーが見つかりません。");
            var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            return fluid;
        }

        private static void Prepare(WaxFluidSimulation fluid, WaxKind kind)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            fluid.SetColorMixScales(WaxParticleColor.DefaultStirMixScale, WaxParticleColor.DefaultPourMixScale);
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            Vector3 point = fluid.SpoonToWorld.MultiplyPoint3x4(
                new Vector3(0f, WaxFluidSimulation.SpoonBaseHeight + fluid.CollisionRadius, 0f));
            Require(fluid.TryAppendParticles(new[] { new Vector4(point.x, point.y, point.z, 0f) }, 1,
                new[] { WaxParticleColor.RedUnits }, fluid.TemperatureLimit), "白濁試験の粒子を生成できません。");
        }

        private static void Stir(WaxFluidSimulation fluid, float speed, int steps)
        {
            var position = new Vector4[1];
            Matrix4x4 worldToSpoon = fluid.SpoonToWorld.inverse;
            for (int i = 0; i < steps; i++)
            {
                fluid.Positions.GetData(position, 0, 0, 1);
                Vector3 tip = worldToSpoon.MultiplyPoint3x4(position[0]);
                // 往復運動で粒子を縁へ押し出さず、棒の影響内に保つ。
                fluid.SetStirrer(true, tip, Vector3.forward * (i % 2 == 0 ? speed : -speed));
                fluid.Step(false, 28f, 0f);
            }
        }

        private static WaxColorState[] ReadColors(WaxFluidSimulation fluid)
        {
            var colors = new WaxColorState[fluid.Count];
            fluid.ColorUnits.GetData(colors, 0, 0, colors.Length);
            return colors;
        }

        private static float Amount(int state) => (state - 1f) / WaxParticleColor.Units;
    }
}
#endif
