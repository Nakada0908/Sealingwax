#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSpoonStationChecks
    {
        [MenuItem("シーリングワックス/検証/189 ステーション移動")]
        public static void Run()
        {
            foreach (object _ in RunCore()) { }
            Debug.Log("189 ステーション移動: PASS 3 / FAIL 0");
        }

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders, "189: Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "189: 流体または仮モデルのシェーダーが見つかりません。");

            var parent = new GameObject("189 station check");
            try
            {
                using var stage = new WaxWorkbenchStage(parent.transform, lit);
                foreach (WaxFurnace furnace in new[] { WaxFurnace.Candle, WaxFurnace.Electric })
                {
                    stage.Update(WaxBaseKind.Marble, furnace, false);
                    Require(stage.FurnaceLocalPosition == WaxWorkbenchStage.FurnaceSidePosition,
                        "炉が待機位置から移動しました。");
                    stage.Update(WaxBaseKind.SiliconeMat, furnace, true);
                    Require(stage.FurnaceLocalPosition == WaxWorkbenchStage.FurnaceSidePosition,
                        "加熱時に炉が移動しました。");
                }
                onJudgmentLine?.Invoke("PASS 炉は両方式・加熱の前後で固定");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
            yield return null;

            var motion = new WaxSpoonStationMotion();
            var beads = new WaxBeadMelting();
            Require(!motion.CanHeat, "作業場所で加熱 gate が開いています。");
            beads.Heating = motion.CanHeat;
            beads.Step(1f, WaxKind.Runny, null);
            Require(Mathf.Approximately(beads.SpoonTemperature, WaxBeadMelting.AmbientTemperature),
                "作業場所でスプーンが加熱されました。");
            Require(motion.Start(WaxSpoonStation.Furnace) && !motion.CanHeat,
                "移動開始中の加熱 gate が正しくありません。");
            motion.Advance(WaxSpoonStationMotion.Duration * 0.25f);
            Require(motion.Offset.y > 0f && motion.Offset.x == 0f,
                "持ち上げ工程の姿勢が正しくありません。");
            motion.Advance(WaxSpoonStationMotion.Duration);
            Require(motion.CanHeat, "炉到着後に加熱 gate が開きません。");
            beads.Heating = motion.CanHeat;
            beads.Step(1f, WaxKind.Runny, null);
            Require(beads.SpoonTemperature > WaxBeadMelting.AmbientTemperature + 1f,
                "炉でスプーンが加熱されません。");
            float hot = beads.SpoonTemperature;
            Require(motion.Start(WaxSpoonStation.Work) && !motion.CanHeat,
                "帰路の加熱 gate が正しくありません。");
            motion.Advance(WaxSpoonStationMotion.Duration);
            beads.Heating = motion.CanHeat;
            beads.Step(1f, WaxKind.Runny, null);
            Require(beads.SpoonTemperature < hot, "作業場所で冷却されません。");
            onJudgmentLine?.Invoke("PASS 作業場所は非加熱、炉は加熱、帰路は冷却");
            yield return null;

            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius;
            var liquid = new[] { new Vector4(-2f, y + 0.4f, 0f, 0f),
                new Vector4(0f, y + 0.4f, 0f, 0f), new Vector4(2f, y + 0.4f, 0f, 0f) };
            Require(fluid.TryAppendParticles(liquid, liquid.Length), "確認用粒子を投入できません。");
            int before = fluid.Count - fluid.ReadPouredCount();
            motion.Reset();
            Require(motion.Start(WaxSpoonStation.Furnace), "炉への移動を開始できません。");
            Move(fluid, motion);
            Require(motion.Offset == WaxWorkbenchStage.FurnaceSpoonOffset,
                "炉ステーションの真上に到着しません。");
            Require(fluid.Count - fluid.ReadPouredCount() == before && fluid.ReadPouredCount() == 0,
                "炉への移動でスプーン内粒子数が変わりました。");
            Vector4[] atFurnace = Positions(fluid);
            foreach (Vector4 particle in atFurnace)
                Require(particle.x < WaxFluidSimulation.DomainMin.x && particle.w == 0f,
                    "炉でスプーン内粒子がトレイ端に押し戻されました。");
            Require(motion.Start(WaxSpoonStation.Work), "作業場所への移動を開始できません。");
            Move(fluid, motion);
            Require(motion.Offset == Vector3.zero && fluid.Count - fluid.ReadPouredCount() == before
                && fluid.ReadPouredCount() == 0, "作業場所への移動でスプーン内粒子数が変わりました。");
            onJudgmentLine?.Invoke($"PASS 往復移動でスプーン内 {before} 粒子を保持");
        }

        private static void Move(WaxFluidSimulation fluid, WaxSpoonStationMotion motion)
        {
            for (int i = 0; i < 48; i++)
            {
                motion.Advance(WaxSpoonStationMotion.Duration / 48f);
                fluid.SetSpoonPose(0f, 0f, 0f, motion.Offset);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            }
        }
    }
}
#endif
