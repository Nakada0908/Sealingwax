#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunMouldWorkshopChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("工房でのモールド鋳造", 0f) == true) yield break;
            Require(SystemInfo.supportsComputeShaders, "270 には Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "270 流体またはスプーンのシェーダーが見つかりません。");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                foreach (var demo in InventoryCheckDemo("270 工房でのモールド鋳造", shader, lit))
                {
                    demo.LoadProductState(save);
                    demo.PrepareInventoryCheckPour(demo.fluid.PortionsPerBead, 0, solid: false);
                    demo.CheckMouldStart();

                    const int limit = WaxHeadReleaseChecks.MaximumWaitSteps;
                    for (int step = 0; step < limit && !demo.fluid.MouldSolid; step++)
                    {
                        demo.fluid.Step(false, RaisedStampHeight, 0f);
                        if (step % 8 != 7) continue;
                        demo.fluid.ReadThermalSummary();
                        if (reportProgress?.Invoke("型の蝋を冷却中", step / (float)limit) == true) yield break;
                        yield return null;
                    }
                    Require(demo.fluid.MouldSolid && demo.TryRemoveFromMould()
                        && demo.fluid.Count == 0 && demo.fluid.MouldParticleCount == 0,
                        "270 全量固化後の取り外しまたは粒子の除去に失敗しました。");
                    CheckMouldLot(save.Load(), 1, "sphere", false);
                    onJudgmentLine?.Invoke("PASS 270 球体への配置、未固化と二重開始の拒否、全量固化後の取り外しと保存");

                    demo.PrepareInventoryCheckPour(demo.fluid.PortionsPerBead, 0, solid: false);
                    Require(demo.TryStartMouldCast(WaxShopCatalog.ShapeId) && demo.ResetTrial()
                        && demo.fluid.Count == 0, "270 リセット時の鋳造取消に失敗しました。");
                    CheckMouldLot(save.Load(), 2, WaxShopCatalog.ShapeId, true);
                    onJudgmentLine?.Invoke("PASS 270 リセット時の再利用ロットへの返却");
                }

                foreach (var demo in InventoryCheckDemo("270 高精細と読込", shader, lit, WaxParticleResolution.Fine))
                {
                    demo.LoadProductState(save);
                    int portions = demo.fluid.PortionsPerBead;
                    demo.PrepareInventoryCheckPour(portions, 0, solid: false);
                    var extra = new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + 1f, 0f, 0f);
                    Require(demo.fluid.TryAppendParticles(new[] { extra }, 1, new[] { WaxParticleColor.RedUnits })
                        && demo.TryStartMouldCast(WaxShopCatalog.ShapeId)
                        && demo.fluid.SpoonParticleCount == 1 && demo.fluid.MouldParticleCount == portions
                        && demo.productState.CastSession.AmountGrams == WaxBeadMelting.GramsPerBead,
                        "270 高精細の量または端数が不正です。");
                    demo.LoadProductState(save);
                    Require(demo.fluid.Count == 1 && demo.fluid.MouldParticleCount == 0 && demo.TryRemoveFromMould(),
                        "270 読込後の粒子なしの完了に失敗しました。");
                    CheckMouldLot(save.Load(), 3, WaxShopCatalog.ShapeId, false);
                    onJudgmentLine?.Invoke("PASS 270 高精細の量と端数、読込後の粒子なしの完了");

                    demo.PrepareInventoryCheckPour(portions, 0, solid: false);
                    Require(demo.TryStartMouldCast(WaxShopCatalog.ShapeId), "270 読込後の取消用の鋳造に失敗しました。");
                    demo.LoadProductState(save);
                    Require(demo.fluid.Count == 0 && demo.CancelMouldCastIfActive(),
                        "270 読込後の粒子なしの取消に失敗しました。");
                    CheckMouldLot(save.Load(), 4, WaxShopCatalog.ShapeId, true);
                    onJudgmentLine?.Invoke("PASS 270 読込後の取消と再利用ロットへの返却");
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private void CheckMouldStart()
        {
            int count = fluid.Count;
            var positions = new Vector4[count];
            var thermal = new Vector4[count];
            fluid.ReadThermalSummary();
            fluid.ReadParticleSnapshot(positions, thermal);
            float temperature = thermal[0].x;
            Require(!TryStartMouldCast("sphere") && fluid.ReadPouredCount() == 0,
                "270 未所持の型への流し込みを拒否できませんでした。");
            productState.OwnedMouldIds.Add("sphere");
            beadMelting.Heating = true;
            Require(!TryStartMouldCast("sphere") && fluid.ReadPouredCount() == 0,
                "270 加熱中の流し込みを拒否できませんでした。");
            beadMelting.Heating = false;
            Require(TryStartMouldCast("sphere"), "270 鋳造を開始できません。");
            var session = productState.CastSession;
            Require(session != null && session.ShapeId == "sphere" && session.AmountGrams == WaxBeadMelting.GramsPerBead
                && session.ColourTotals == WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, count)
                && session.KindRatios[fluid.Kind] == 1m && session.GlitterUnits == 0
                && session.GlitterKind == WaxGlitterKind.None
                && fluid.MouldParticleCount == count && fluid.SpoonParticleCount == 0,
                "270 セッションの組成または配置数が不正です。");
            Require(!TryRemoveFromMould() && !TryStartMouldCast(WaxShopCatalog.ShapeId)
                && productState.CastSession == session && productState.Lots.Count == 0,
                "270 未固化の取り外しまたは二重開始を拒否できませんでした。");

            fluid.ReadParticleSnapshot(positions, thermal);
            var center = WaxWorkbenchStage.MouldCenter;
            var size = WaxWorkbenchStage.MouldSize;
            for (int i = 0; i < count; i++)
            {
                Require(positions[i].w == 1f && Mathf.Abs(positions[i].x - center.x) <= size.x / 2f
                    && Mathf.Abs(positions[i].z - center.z) <= size.y / 2f && thermal[i].x == temperature,
                    "270 型エリアへの配置または温度の保持に失敗しました。");
            }
        }

        private static void CheckMouldLot(WaxProductState state, int count, string shapeId, bool reuse)
        {
            Require(state.CastSession == null && state.Lots.Count == count, "270 セッションまたは在庫件数が不正です。");
            var lot = state.Lots[count - 1];
            Require(lot.ShapeId == shapeId && lot.IsReuse == reuse && lot.AmountGrams == WaxBeadMelting.GramsPerBead
                && lot.ColourTotals == WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead)
                && lot.KindRatios[WaxKind.Tenacious] == 1m && lot.GlitterUnits == 0
                && lot.GlitterKind == WaxGlitterKind.None,
                "270 ロットの形、量または組成が不正です。");
        }
    }
}
#endif
