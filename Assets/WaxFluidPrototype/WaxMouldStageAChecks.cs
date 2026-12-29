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
        internal static IEnumerable<object> RunMouldStageAChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("型の空洞と物理的な流し込み鋳造", 0f) == true) yield break;
            Require(SystemInfo.supportsComputeShaders, "271 には Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "271 流体またはスプーンのシェーダーが見つかりません。");

            // 1. 全形状の輪郭が項目274と一致し、固定サイズの型プレート (58x9mm) 内に収まることを確認。
            var center = WaxWorkbenchStage.MouldCenter;
            var plateSize = WaxWorkbenchStage.MouldSize;
            foreach (var mould in WaxShopCatalog.AllMoulds)
            {
                var cavity = WaxMouldCavity.Create(mould.MouldId);
                Require(cavity.ShapeId == mould.MouldId, $"271 {mould.MouldId} の空洞IDが一致しません。");
                if (mould.MouldId == "sphere")
                {
                    Require(cavity.IsCircle && WaxMouldCavity.DiameterMm <= plateSize.y,
                        "271 球体空洞が型プレートに収まりません。");
                }
                else
                {
                    Vector2[] source = WaxBeadShapeMeshes.Outlines[mould.MouldId];
                    Require(!cavity.IsCircle && cavity.Vertices.Length == source.Length,
                        $"271 {mould.MouldId} の輪郭頂点数が項目274と一致しません。");
                    foreach (Vector2 v in cavity.Vertices)
                    {
                        Require(Mathf.Abs(v.x) <= plateSize.x * 0.5f + 1e-4f
                            && Mathf.Abs(v.y) <= plateSize.y * 0.5f + 1e-4f,
                            $"271 {mould.MouldId} の輪郭が型プレート ({plateSize.x}x{plateSize.y}mm) を超えています。");
                    }
                }
            }
            onJudgmentLine?.Invoke("PASS 271 全形状の空洞輪郭が項目274と一致し、型プレート内に収容");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                foreach (var demo in InventoryCheckDemo("271 型の空洞と流し込み", shader, lit))
                {
                    demo.LoadProductState(save);
                    demo.productState.OwnedMouldIds.Add("heart");
                    demo.productState.OwnedMouldIds.Add("star");
                    demo.meltingMode = true;
                    demo.ResetTrial();

                    // 2. 空のハート型をセットし、スプーンを型上へ傾けて物理的に注ぐ + こぼれ粒子を空洞外に配置。
                    Require(demo.TryBeginMouldCast("heart") && demo.productState.CastSession.AmountGrams == 0m
                        && !demo.TryRemoveFromMould(), "271 空の型セットまたは0g取り外し拒否が不正です。");
                    var heartCavity = demo.fluid.ActiveMouldCavity;
                    Require(heartCavity != null && heartCavity.ShapeId == "heart", "271 ハート空洞が有効化されませんでした。");

                    demo.fluid.SetSpoonPose(75f, 0f, 0f, WaxWorkbenchStage.MouldSpoonOffset);
                    const int pourCount = 24;
                    var worldSpoon = new Vector4[pourCount];
                    var spoonColors = new Vector3Int[pourCount];
                    float spoonRadius = WaxFluidSimulation.SpoonRadius;
                    float curvature = WaxFluidSimulation.SpoonCurvature;
                    float colRadius = demo.fluid.CollisionRadius;
                    float spoutStart = WaxFluidSimulation.SpoonSpoutStartRadius;
                    float spoutCos = Mathf.Cos(WaxFluidSimulation.SpoonSpoutHalfAngleDegrees * Mathf.Deg2Rad);
                    for (int i = 0; i < pourCount; i++)
                    {
                        float x = -spoonRadius + colRadius + 0.15f + (i % 4) * 0.35f;
                        float z = ((i / 4) - 2.5f) * 0.32f;
                        float r2 = x * x + z * z;
                        float r = Mathf.Sqrt(r2);
                        float notch = 0f;
                        if (r > spoutStart)
                        {
                            float alignment = -x / r;
                            if (alignment > spoutCos)
                            {
                                float rr = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(spoutStart, spoonRadius, r));
                                float ar = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(spoutCos, 1f, alignment));
                                notch = WaxFluidSimulation.SpoonSpoutDepth * rr * ar;
                            }
                        }
                        float localY = WaxFluidSimulation.SpoonBaseHeight + curvature * r2
                            + colRadius * Mathf.Sqrt(1f + 4f * curvature * curvature * r2) - notch + 0.35f;
                        Vector3 world = demo.fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(x, localY, z));
                        worldSpoon[i] = new Vector4(world.x, world.y, world.z, 0f);
                        spoonColors[i] = WaxParticleColor.GoldUnits;
                    }
                    // 空洞外のこぼれ蝋（赤色）も追加して混入しないこととカウント除外を検証する。
                    const int spillCount = 6;
                    var spilled = new Vector4[spillCount];
                    var spillColors = new Vector3Int[spillCount];
                    for (int i = 0; i < spillCount; i++)
                    {
                        spilled[i] = new Vector4(center.x + 12f + (i % 3) * demo.fluid.ParticleSpacing,
                            demo.fluid.CollisionRadius, center.z + (i / 3) * demo.fluid.ParticleSpacing, 1f);
                        spillColors[i] = WaxParticleColor.RedUnits;
                    }
                    Require(demo.fluid.TryAppendParticles(worldSpoon, pourCount, spoonColors, WaxThermalModel.InitialWaxTemperature)
                        && demo.fluid.TryAppendParticles(spilled, spillCount, spillColors, WaxThermalModel.InitialWaxTemperature),
                        "271 注ぎ検証粒子またはこぼれ粒子の投入に失敗しました。");

                    for (int step = 0; step < 180; step++)
                        demo.fluid.Step(false, RaisedStampHeight, 0f);
                    demo.fluid.ReadThermalSummary();

                    var positions = new Vector4[demo.fluid.Count];
                    var thermal = new Vector4[demo.fluid.Count];
                    demo.fluid.ReadParticleSnapshot(positions, thermal);
                    int insideCount = 0;
                    int outsideCount = 0;
                    for (int i = 0; i < demo.fluid.Count; i++)
                    {
                        if (heartCavity.ContainsParticle(positions[i])) insideCount++;
                        else if (positions[i].w >= 0.5f && positions[i].w < WaxFluidSimulation.OutsideTrayParticle) outsideCount++;
                    }
                    Require(insideCount > 0 && outsideCount >= spillCount
                        && demo.fluid.MouldParticleCount == insideCount,
                        $"271 空洞内外カウントが不整合です (inside={insideCount}, mould={demo.fluid.MouldParticleCount}, outside={outsideCount})。");

                    // 3. 空洞内粒子のみがセッション量・組成に計上され、こぼれ分（赤）は除外されることを確認。
                    Require(demo.SyncMouldCastSession(), "271 注ぎ後のセッション同期に失敗しました。");
                    var session = demo.productState.CastSession;
                    decimal expectedGrams = insideCount * WaxBeadMelting.GramsPerBead / demo.fluid.PortionsPerBead;
                    Require(session != null && session.AmountGrams == expectedGrams
                        && session.ColourTotals == WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, insideCount)
                        && session.KindRatios[demo.fluid.Kind] == 1m,
                        $"271 セッション量または組成が不正です (grams={session?.AmountGrams}, expected={expectedGrams})。");
                    onJudgmentLine?.Invoke($"PASS 271 スプーンからの物理注ぎと空洞 containment（内={insideCount}粒／こぼれ除外={outsideCount}粒）");

                    // 4. 未固化の取り外し拒否 → 既存規則での冷却 → 型外しでハート在庫ロットに変換しこぼれ粒子は残存。
                    Require(!demo.TryRemoveFromMould(), "271 未固化のまま型外しできました。");
                    const int limit = WaxHeadReleaseChecks.MaximumWaitSteps;
                    for (int step = 0; step < limit && !demo.fluid.MouldSolid; step++)
                    {
                        demo.fluid.Step(false, RaisedStampHeight, 0f);
                        if (step % 16 != 15) continue;
                        demo.fluid.ReadThermalSummary();
                        if (reportProgress?.Invoke("271 ハート空洞内の蝋を冷却中", step / (float)limit) == true) yield break;
                        yield return null;
                    }
                    Require(demo.fluid.MouldSolid, "271 空洞内の蝋が規定時間内に固化しませんでした。");
                    // 冷却後も空洞内の全粒子が輪郭内に留まっていることを検証。
                    demo.fluid.ReadParticleSnapshot(positions, thermal);
                    int cooledInside = 0;
                    for (int i = 0; i < demo.fluid.Count; i++)
                        if (heartCavity.ContainsParticle(positions[i])) cooledInside++;
                    Require(cooledInside == demo.fluid.MouldParticleCount && cooledInside >= insideCount,
                        "271 冷却中に空洞内の粒子が外へ漏れ出しました。");

                    int expectedRemaining = demo.fluid.Count - cooledInside;
                    decimal expectedLotGrams = cooledInside * WaxBeadMelting.GramsPerBead / demo.fluid.PortionsPerBead;
                    Require(demo.TryRemoveFromMould() && demo.fluid.ActiveMouldCavity == null
                        && demo.fluid.MouldParticleCount == 0 && demo.fluid.Count == expectedRemaining,
                        "271 型外し後の粒子除去またはこぼれ粒子の残存状態が不正です。");
                    var afterDemould = save.Load();
                    Require(afterDemould.CastSession == null && afterDemould.Lots.Count == 1
                        && afterDemould.Lots[0].ShapeId == "heart" && !afterDemould.Lots[0].IsReuse
                        && afterDemould.Lots[0].AmountGrams == expectedLotGrams
                        && afterDemould.Lots[0].ColourTotals == WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, cooledInside),
                        "271 型外し後のハート在庫ロットの質量または色が一致しません。");
                    onJudgmentLine?.Invoke($"PASS 271 既存規則での冷却・型外しでのハートロット変換（{expectedLotGrams:F4}g）・こぼれ残存");

                    // 5. セッション途中のセーブ／ロード整合と、空セッション取消で 0g ロットが作られないこと。
                    demo.ResetTrial();
                    demo.PrepareInventoryCheckPour(demo.fluid.PortionsPerBead, 0, solid: false);
                    Require(demo.TryStartMouldCast("star"), "271 B段階導線での星型配置に失敗しました。");
                    var starCavity = demo.fluid.ActiveMouldCavity;
                    var starPositions = new Vector4[demo.fluid.Count];
                    var starThermal = new Vector4[demo.fluid.Count];
                    demo.fluid.ReadParticleSnapshot(starPositions, starThermal);
                    for (int i = 0; i < demo.fluid.Count; i++)
                        Require(starCavity.ContainsParticle(starPositions[i]), "271 B段階導線の粒子が星型空洞外に配置されました。");

                    string beforeReload = WaxProductSave.Snapshot(demo.productState);
                    Require(WaxProductSave.Snapshot(save.Load()) == beforeReload,
                        "271 鋳造途中の保存状態が不一致です。");
                    demo.LoadProductState(save);
                    Require(demo.productState.CastSession != null
                        && demo.productState.CastSession.ShapeId == "star"
                        && demo.productState.CastSession.AmountGrams == WaxBeadMelting.GramsPerBead
                        && demo.fluid.ActiveMouldCavity?.ShapeId == "star"
                        && demo.fluid.MouldParticleCount == 0
                        && demo.TryRemoveFromMould(),
                        "271 読込後のセッションまたは空洞の復元に失敗しました。");
                    var afterStar = save.Load();
                    Require(afterStar.CastSession == null && afterStar.Lots.Count == 2
                        && afterStar.Lots[1].ShapeId == "star" && afterStar.Lots[1].AmountGrams == WaxBeadMelting.GramsPerBead,
                        "271 読込後の完了ロットが不正です。");

                    Require(demo.TryBeginMouldCast("heart") && demo.CancelMouldCastIfActive(),
                        "271 空セッションの取消に失敗しました。");
                    var afterEmptyCancel = save.Load();
                    Require(afterEmptyCancel.CastSession == null && afterEmptyCancel.Lots.Count == 2,
                        "271 空セッション取消で不要な0gロットが作成されました。");
                    onJudgmentLine?.Invoke("PASS 271 B段階星型空洞配置・セッション途中の保存読込整合・空セッション取消");
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
