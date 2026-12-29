#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 03-1 uses an independent CPU sink; 03-2 exercises the real GPU solver without a scene.
    public static class WaxBeadMeltingChecks
    {
        internal static IEnumerable<object> CheckBeadShapes(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ビーズの形メッシュとロットからの仕込み", 0f) == true) yield break;

            GameObject primitive = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            try
            {
                Mesh sphere = primitive.GetComponent<MeshFilter>().sharedMesh;
                using var shapes = new WaxBeadShapeMeshes(sphere);
                foreach (var mould in WaxShopCatalog.AllMoulds)
                {
                    string id = mould.MouldId;
                    Mesh mesh = shapes.Get(id);
                    Require(mesh != null && mesh.vertexCount > 0 && mesh.triangles.Length >= 3,
                        $"273 {id} の頂点または面がありません。");
                    foreach (Vector3 vertex in mesh.vertices)
                        Require(!float.IsNaN(vertex.sqrMagnitude) && !float.IsInfinity(vertex.sqrMagnitude),
                            $"273 {id} に無効な頂点があります。");
                    Require(shapes.Get(id) == mesh && (id == "sphere" ? mesh == sphere : mesh.name == id),
                        $"273 {id} のメッシュが一致しません。");
                }
                Require(shapes.Get("unknown") == shapes.Get("octagon"), "273 未知の形が八角形になりません。");
            }
            finally
            {
                UnityEngine.Rendering.CoreUtils.Destroy(primitive);
            }
            onJudgmentLine?.Invoke("[273] PASS 全形状の頂点・面、メッシュの再利用と未知の形の八角形への代替");

            var state = new WaxProductState
            {
                WorkshopBatch = new WaxLot(1, "heart", 1.5m, WaxParticleColor.BatchColorUnits,
                    WaxKind.Tenacious, WaxGlitterKind.None, 0, false)
            };
            var batch = new WaxBeadMelting();
            Require(WaxWorkshopAdapter.TryPrepareBatch(state, batch), "273 工房の仕込みに失敗しました。");
            for (int bead = 0; bead < batch.ActiveBeadCount; bead++)
                Require(batch.ShapeIdForBead(bead) == state.WorkshopBatch.ShapeId, "273 ロットの形が反映されません。");

            batch.Reset();
            string[] ids = { "heart", "heart", "star", "sphere", "star" };
            Require(batch.AddBatch(shapeIds: ids), "273 形の混在する仕込みに失敗しました。");
            for (int bead = 0; bead < batch.ActiveBeadCount; bead++)
                Require(batch.ShapeIdForBead(bead) == ids[bead], "273 粒ごとの形が一致しません。");

            batch.Reset();
            Require(batch.AddBatch(paletteIndices: WaxParticleColor.DefaultBeadPaletteIndices),
                "273 試験ビーズの仕込みに失敗しました。");
            for (int bead = 0; bead < batch.ActiveBeadCount; bead++)
                Require(batch.ShapeIdForBead(bead) == "octagon", "273 試験ビーズが八角形になりません。");
            onJudgmentLine?.Invoke("[273] PASS 工房ロット、形の混在、試験ビーズの粒ごとの形");
        }

        internal static IEnumerable<object> CheckBeadOutlines(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("モールドとビーズ輪郭の整合", 0f) == true) yield break;

            var outlines = WaxBeadShapeMeshes.Outlines;
            Require(outlines.ContainsKey("octagon"), "274 既定形の八角形に輪郭がありません。");
            foreach (var mould in WaxShopCatalog.AllMoulds)
            {
                string id = mould.MouldId;
                Require(id == "sphere" || outlines.ContainsKey(id), $"274 {id} の輪郭が未登録です。");
            }

            foreach (var entry in outlines)
            {
                string id = entry.Key;
                Vector2[] outline = entry.Value;
                Require(outline != null && outline.Length >= 3, $"274 {id} の輪郭点が3点未満です。");
                foreach (Vector2 point in outline)
                    Require(!float.IsNaN(point.x) && !float.IsNaN(point.y), $"274 {id} の輪郭点に NaN があります。");

                Mesh mesh = WaxBeadShapeMeshes.Extrude(id, outline);
                try
                {
                    Require(mesh.triangles.Length >= 3, $"274 {id} のメッシュに面がありません。");
                }
                finally
                {
                    UnityEngine.Rendering.CoreUtils.Destroy(mesh);
                }
            }
            onJudgmentLine?.Invoke("[274] PASS モールドと既定形の輪郭登録、全輪郭の点数・座標・メッシュの面");
        }

        internal static IEnumerable<object> CheckBeadVisualSize(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ビーズ見た目の大きさ（全形状の厚み約1/3と幅目安）", 0f) == true) yield break;

            Require(Mathf.Approximately(WaxMeltingStage.BeadBaseDiameterMm, 9.6f),
                $"288 シミュレーション基準直径が変わっています（{WaxMeltingStage.BeadBaseDiameterMm:F2}mm）。");
            Require(WaxBeadShapeMeshes.VisualScale == new Vector3(
                    WaxBeadShapeMeshes.VisualWidthScale,
                    WaxBeadShapeMeshes.VisualThicknessScale,
                    WaxBeadShapeMeshes.VisualWidthScale),
                "288 VisualScale の成分が定数と一致しません。");
            Require(WaxBeadShapeMeshes.VisualWidthScale > 0f && WaxBeadShapeMeshes.VisualWidthScale < 1f,
                $"288 幅スケールが範囲外です（{WaxBeadShapeMeshes.VisualWidthScale:F3}）。");
            Require(WaxBeadShapeMeshes.VisualThicknessScale >= 0.28f && WaxBeadShapeMeshes.VisualThicknessScale <= 0.39f,
                $"288 厚みスケールが約1/3の範囲外です（{WaxBeadShapeMeshes.VisualThicknessScale:F3}）。");

            float refWidthMm;
            float refThicknessMm;
            float refThicknessRatio;
            GameObject primitive = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            try
            {
                Mesh sphere = primitive.GetComponent<MeshFilter>().sharedMesh;
                using var shapes = new WaxBeadShapeMeshes(sphere);
                Vector3 renderedScale = WaxBeadShapeMeshes.ApplyVisualScale(
                    Vector3.one * WaxMeltingStage.BeadBaseDiameterMm);

                Mesh octagon = shapes.Get(WaxShopCatalog.ShapeId);
                Require(octagon != null && octagon.vertexCount > 0 && octagon.triangles.Length >= 3,
                    "288 octagon の頂点または面がありません。");
                Vector3 refVisualSize = Vector3.Scale(octagon.bounds.size, renderedScale);
                refWidthMm = Mathf.Max(refVisualSize.x, refVisualSize.z);
                refThicknessMm = refVisualSize.y;
                refThicknessRatio = refThicknessMm / WaxMeltingStage.BeadBaseDiameterMm;

                foreach (var mould in WaxShopCatalog.AllMoulds)
                {
                    string id = mould.MouldId;
                    Mesh mesh = shapes.Get(id);
                    Require(mesh != null && mesh.vertexCount > 0 && mesh.triangles.Length >= 3,
                        $"288 {id} の頂点または面がありません。");
                    foreach (Vector3 vertex in mesh.vertices)
                        Require(!float.IsNaN(vertex.sqrMagnitude) && !float.IsInfinity(vertex.sqrMagnitude),
                            $"288 {id} に無効な頂点があります。");

                    Vector3 visualSize = Vector3.Scale(mesh.bounds.size, renderedScale);
                    float thicknessMm = visualSize.y;
                    float widthMm = Mathf.Max(visualSize.x, visualSize.z);
                    float thicknessRatio = thicknessMm / WaxMeltingStage.BeadBaseDiameterMm;
                    Require(thicknessRatio >= 0.28f && thicknessRatio <= 0.39f,
                        $"288 {id} の厚み比率が約1/3の範囲外です（{thicknessRatio:F3}）。");
                    Require(widthMm >= 7.0f && widthMm <= 10.5f && widthMm < WaxMeltingStage.BeadBaseDiameterMm,
                        $"288 {id} の幅が目安範囲外です（{widthMm:F2}mm）。");
                    Require(Mathf.Abs(thicknessMm - refThicknessMm) < 1e-3f
                            && Mathf.Abs(widthMm - refWidthMm) < 1e-3f,
                        $"288 {id} の見た目サイズが共通規則と一致しません（幅 {widthMm:F3}mm・厚み {thicknessMm:F3}mm）。");
                }
                Require(shapes.Get("unknown") == shapes.Get("octagon"), "288 未知の形が八角形になりません。");
            }
            finally
            {
                UnityEngine.Rendering.CoreUtils.Destroy(primitive);
            }
            onJudgmentLine?.Invoke(FormattableString.Invariant(
                $"[288] PASS 全{WaxShopCatalog.AllMoulds.Count}形状のメッシュ生成と共通スケール（幅 {refWidthMm:F2}mm・厚み {refThicknessMm:F2}mm・従来比 {refThicknessRatio:F3}）"));
        }

        internal static IEnumerable<object> CheckMixedBatch(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("混合ロットの投入と種類別融解", 0f) == true) yield break;

            var first = new WaxBeadMelting();
            var second = new WaxBeadMelting();
            Require(first.AddBatch(kindRatios: new Dictionary<WaxKind, decimal>
            {
                [WaxKind.Runny] = 0.3333m, [WaxKind.Tenacious] = 0.3333m, [WaxKind.GlueGun] = 0.3334m
            }) && second.AddBatch(kindRatios: new Dictionary<WaxKind, decimal>
            {
                [WaxKind.GlueGun] = 0.3334m, [WaxKind.Tenacious] = 0.3333m, [WaxKind.Runny] = 0.3333m
            }), "239b2 3種類の投入に失敗しました。");
            Require(first.RemainingForKind(WaxKind.Runny) == 1667 &&
                first.RemainingForKind(WaxKind.Tenacious) == 1666 &&
                first.RemainingForKind(WaxKind.GlueGun) == 1667 &&
                first.RemainingPortions == first.BatchParticleCount, "239b2 最大剰余法の配分が不一致です。");
            for (int bead = 0; bead < first.ActiveBeadCount; bead++)
                for (int portion = 0; portion < first.PortionsPerBead; portion++)
                    Require(first.KindForPortion(bead, portion, WaxKind.Runny) ==
                        second.KindForPortion(bead, portion, WaxKind.Runny), "239b2 粒子の割り当てが再現できません。");
            onJudgmentLine?.Invoke("[239b2] PASS 3種類の端数配分 1667/1666/1667 と割り当ての再現性");

            var state = new WaxProductState
            {
                WorkshopBatch = WaxLot.CreateMixed(1, "bead", 1.5m, WaxParticleColor.BatchColorUnits,
                    new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 0.5m, [WaxKind.GlueGun] = 0.5m },
                    WaxGlitterKind.None, 0, false)
            };
            var batch = new WaxBeadMelting { Heating = true, TemperatureLimit = 80f };
            Require(WaxWorkshopAdapter.TryPrepareBatch(state, batch) &&
                batch.RemainingForKind(WaxKind.Tenacious) == 2500 &&
                batch.RemainingForKind(WaxKind.GlueGun) == 2500, "239b2 工房の混合ロットの配分が不一致です。");
            int tenacious = 0, glue = 0;
            var seen = new bool[batch.ActiveBeadCount, batch.PortionsPerBead];
            bool Emit(int bead, int start, int count)
            {
                for (int portion = start; portion < start + count; portion++)
                {
                    Require(!seen[bead, portion], "239b2 粒子が重複して放出されました。");
                    seen[bead, portion] = true;
                    var kind = batch.KindForPortion(bead, portion, WaxKind.Runny);
                    if (kind == WaxKind.Tenacious) tenacious++;
                    if (kind == WaxKind.GlueGun) glue++;
                }
                return true;
            }
            batch.Step(60f, WaxKind.Runny, (_, _, _) => false);
            Require(batch.RemainingPortions == 5000, "239b2 放出失敗時に残量が減りました。");
            batch.Step(10f, WaxKind.Runny, Emit);
            Require(batch.SpoonTemperature == 80f && tenacious == 2500 && glue == 0 &&
                batch.RemainingForKind(WaxKind.GlueGun) == 2500 && batch.SolidGrams == 0.75m,
                "239b2 80℃での放出量または残量が不一致です。");
            batch.TemperatureLimit = 85f;
            batch.Step(60f, WaxKind.Runny, Emit);
            Require(batch.SpoonTemperature == 85f && tenacious == 2500 && glue == 2500 &&
                batch.RemainingPortions == 0, "239b2 85℃でグルーが全量融解しません。");
            onJudgmentLine?.Invoke("[239b2] PASS 50/50 の工房バッチで80℃は粘性2500粒子、85℃でグルー2500粒子を放出");

            batch.Reset();
            Array.Clear(seen, 0, seen.Length);
            tenacious = glue = 0;
            Require(WaxWorkshopAdapter.TryPrepareBatch(state, batch), "239b2 再投入に失敗しました。");
            batch.Heating = true;
            for (int step = 0; step < 7200; step++)
                batch.Step(WaxFluidSimulation.StepSeconds, WaxKind.Runny, Emit);
            Require(tenacious == 2500 && glue == 2500 && batch.SolidGrams == 0m,
                "239b2 85℃で両種類が融解しません。");
            Run();
            CheckSingleKindRatio();
            onJudgmentLine?.Invoke("[239b2] PASS 85℃での両種類の融解、03-1と単一種100%の放出順");
        }

        private static void CheckSingleKindRatio()
        {
            var legacy = new WaxBeadMelting { Heating = true };
            var single = new WaxBeadMelting { Heating = true };
            Require(legacy.AddBatch() && single.AddBatch(kindRatios:
                new Dictionary<WaxKind, decimal> { [WaxKind.Tenacious] = 1m }), "239b2 単一種の投入に失敗しました。");
            var expected = new Queue<(int bead, int first, int count)>();
            bool Record(int bead, int first, int count)
            {
                expected.Enqueue((bead, first, count));
                return true;
            }
            bool Compare(int bead, int first, int count)
            {
                Require(expected.Count > 0 && expected.Dequeue() == (bead, first, count) &&
                    single.KindForPortion(bead, first, WaxKind.Runny) == WaxKind.Tenacious,
                    "239b2 単一種100%の放出順または種類が不一致です。");
                return true;
            }
            for (int step = 0; step < 3600 && legacy.RemainingPortions > 0; step++)
            {
                legacy.Step(WaxFluidSimulation.StepSeconds, WaxKind.Tenacious, Record);
                single.Step(WaxFluidSimulation.StepSeconds, WaxKind.Runny, Compare);
                Require(expected.Count == 0 && legacy.SolidGrams == single.SolidGrams &&
                    legacy.Temperature == single.Temperature, "239b2 単一種100%の融解が従来経路と一致しません。");
            }
            Require(single.RemainingPortions == 0, "239b2 単一種100%の融解が完了しません。");
        }

        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/03-1 ビーズの質量保存")]
        public static void Run()
        {
            var model = new WaxBeadMelting();
            int liquidParticles = 0;
            var emittedPerBead = new int[WaxBeadMelting.BeadsPerBatch];
            bool accept = true;
            bool sawPartial = false;
            Func<int, int, int, bool> sink = (bead, first, count) =>
            {
                Require(first == emittedPerBead[bead], "粒子の重複・欠落があります。");
                Require(count > 0 && first + count <= WaxBeadMelting.ParticlesPerBead, "ビーズの容量を超えています。");
                if (!accept)
                {
                    return false;
                }
                emittedPerBead[bead] += count;
                liquidParticles += count;
                Require(liquidParticles <= WaxBeadMelting.DefaultBatchParticles, "液体の容量を超えています。");
                return true;
            };
            Action checkMass = () =>
            {
                decimal liquid = liquidParticles * WaxBeadMelting.GramsPerParticle;
                Require(model.SolidGrams + liquid == model.InputGrams, "固形分＋液体分が投入量と一致しません。");
                for (int bead = 0; bead < emittedPerBead.Length; bead++)
                {
                    int expected = model.HasBatch ? WaxBeadMelting.ParticlesPerBead : 0;
                    Require(model.RemainingParticles(bead) + emittedPerBead[bead] == expected, "ビーズごとの質量が一致しません。");
                }
                sawPartial |= liquidParticles > 0 && model.SolidGrams > 0m;
            };
            Action<int> steps = count =>
            {
                for (int step = 0; step < count; step++)
                {
                    model.Step(WaxFluidSimulation.StepSeconds, WaxKind.Runny, sink);
                    checkMass();
                }
            };

            checkMass();
            model.Heating = true;
            steps(600); // Empty heated spoon must not create wax.
            Require(liquidParticles == 0, "未投入なのに液体が発生しました。");
            model.Reset();
            Require(model.Temperature == WaxBeadMelting.AmbientTemperature && !model.Heating, "初期化に失敗しました。");
            Require(model.AddBatch() && !model.AddBatch(), "投入回数の制限が正しくありません。");
            steps(600);
            Require(liquidParticles == 0 && model.SolidGrams == 1.5m, "非加熱時に融解しました。");

            model.Heating = true;
            steps(120); // Below the provisional melting threshold.
            Require(liquidParticles == 0, "融点に達する前に融解しました。");
            steps(420);
            Require(sawPartial, "途中の固液共存状態を確認できませんでした。");
            int beforeStop = liquidParticles;
            decimal solidBeforeStop = model.SolidGrams;
            model.Heating = false;
            steps(600);
            Require(liquidParticles == beforeStop && model.SolidGrams == solidBeforeStop, "加熱停止中に相の量が変化しました。");

            model.Heating = true;
            accept = false; // Simulate a full/unavailable GPU buffer: solid must remain untouched.
            steps(600);
            Require(liquidParticles == beforeStop && model.SolidGrams == solidBeforeStop, "生成失敗時に固形分が消えました。");
            accept = true;
            steps(1800);
            Require(liquidParticles == WaxBeadMelting.DefaultBatchParticles && model.SolidGrams == 0m, "全量が液体になりませんでした。");
            steps(600);
            Require(liquidParticles == WaxBeadMelting.DefaultBatchParticles, "完了後に液体が増えました。");

            // Reset from a completed batch and then from a partially melted batch.
            for (int trial = 0; trial < 2; trial++)
            {
                model.Reset();
                liquidParticles = 0;
                Array.Clear(emittedPerBead, 0, emittedPerBead.Length);
                checkMass();
                Require(!model.HasBatch && !model.Heating, "リセット後に前回の状態が残っています。");
                Require(model.AddBatch(), "リセット後に再投入できません。");
                model.Heating = true;
                steps(600);
                Require(model.SolidGrams > 0m && liquidParticles > 0, "再投入後の融解を確認できませんでした。");
            }
            CheckEightBeadSelection();
            Debug.Log("03-1 質量保存の検証に合格しました。未投入・加熱前・途中・停止再開・生成失敗・完了・再投入を確認済み。GPU境界と描画は試験シーンで確認してください。");
        }

        private static void CheckEightBeadSelection()
        {
            var model = new WaxBeadMelting();
            var tooMany = new int[WaxBeadMelting.MaximumBeads + 1];
            Require(!model.AddBatch(paletteIndices: tooMany) && !model.HasBatch,
                "8粒を超える投入を拒否できません。");
            int[] palette = { 0, 0, 1, 1, 1, 2, 3, 4 };
            Require(model.AddBatch(paletteIndices: palette) && model.ActiveBeadCount == 8
                && model.BatchParticleCount == WaxBeadMelting.MaximumParticles
                && model.InputGrams == 2.4m, "8粒の投入量が正しくありません。");
            WaxColorTotals colors = WaxColorTotals.Zero;
            for (int bead = 0; bead < palette.Length; bead++)
                colors += WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(palette[bead]),
                    WaxBeadMelting.ParticlesPerBead);
            Require(model.InputColorUnits == colors, "8粒の色内訳が一致しません。");
            int emitted = 0;
            model.Heating = true;
            for (int step = 0; step < 3600 && model.SolidGrams > 0m; step++)
            {
                model.Step(WaxFluidSimulation.StepSeconds, WaxKind.Runny, (bead, first, count) =>
                {
                    emitted += count;
                    return true;
                });
                Require(model.SolidGrams + emitted * WaxBeadMelting.GramsPerParticle == model.InputGrams,
                    "8粒の固液質量が一致しません。");
            }
            Require(emitted == WaxBeadMelting.MaximumParticles && model.SolidGrams == 0m,
                "8粒の融解が完了しません。");
        }

        // Exercise the actual compute kernels rather than a second implementation of the boundary.
        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/03-2 混ぜる・注ぐ・押印引き継ぎ")]
        public static void RunMixPour()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応の実行環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            Run(); // Also verify the unchanged integer solid/liquid mass accounting.
            using var simulation = new WaxFluidSimulation();
            simulation.Initialize(shader);
            int sufficient = simulation.Count;
            simulation.Reset(true);
            int low = simulation.Count;
            Require(low < sufficient, "従来の十分／少量を切り替えられません。");

            // A particle near the rod must move with it; the same particle without stirring stays still in z.
            var nearRod = new[] { LiquidAt(8f) };
            simulation.ResetMelting();
            Require(simulation.TryAppendParticles(nearRod, 1), "液体を生成できません。");
            simulation.Step(false, 28f, 0f);
            float withoutStirring = Positions(simulation)[0].z;
            simulation.ResetMelting();
            Require(simulation.TryAppendParticles(nearRod, 1), "液体を再生成できません。");
            Vector3 rod = new(nearRod[0].x, nearRod[0].y, nearRod[0].z);
            simulation.SetStirrer(true, rod, Vector3.forward * 24f);
            simulation.Step(false, 28f, 0f);
            Require(Positions(simulation)[0].z > withoutStirring + 0.01f, "棒の近くの液体が引きずられません。");
            Require(simulation.ReadPouredCount() == 0 && !simulation.CapturePouredWax(), "水平なスプーンから流出しました。");

            simulation.ResetMelting();
            // One particle just inside the lip and one in the middle make a partial pour observable.
            var liquid = new[] { LiquidAt(-WaxFluidSimulation.SpoonRadius + WaxFluidSimulation.ParticleRadius + 0.01f), LiquidAt(0f) };
            Require(simulation.TryAppendParticles(liquid, liquid.Length), "注ぐ試験の液体を生成できません。");
            simulation.SetSpoonPose(75f, 0f);
            for (int step = 0; step < 30; step++)
            {
                simulation.Step(false, 28f, 0f);
            }
            Require(simulation.ReadPouredCount() == 1 && simulation.Count == 2, "残った分と注いだ分を分離できません。");
            Vector4[] beforeMove = Positions(simulation);
            simulation.SetSpoonPose(0f, 4f);
            Vector4[] afterMove = Positions(simulation);
            Require(beforeMove[0] == afterMove[0], "スプーンを動かすと注いだ蝋も移動しています。");
            Require(beforeMove[1] != afterMove[1], "スプーン内の液体がスプーンに追従しません。");
            for (int step = 0; step < 360; step++)
            {
                simulation.Step(false, 28f, 0f);
            }
            Vector4[] settled = Positions(simulation);
            Require(simulation.ReadPouredCount() == 1, "水平に戻しても注ぐ量が増えています。");
            Require(settled[0].y >= WaxFluidSimulation.ParticleRadius - 0.001f
                && settled[0].y < WaxFluidSimulation.ParticleRadius + 0.1f, "注いだ液体が床に留まりません。");
            Require(settled[0].w == 1f && settled[1].w == 0f, "液体の分類と計測が一致しません。");
            Require(simulation.CapturePouredWax(), "注いだ蝋を保存できません。");
            simulation.Reset();
            Require(simulation.HasPouredInitialState && simulation.Count == 1 && Positions(simulation)[0] == settled[0],
                "押印への切替で床の液体の位置・量が変わりました。");
            for (int step = 0; step < 60; step++)
            {
                simulation.Step(true, 2.3f, 0f);
            }
            Require(simulation.Count == 1 && Positions(simulation)[0].y >= WaxFluidSimulation.ParticleRadius - 0.001f,
                "引き継いだ液体を押すと粒子が消失・床抜けしています。");
            simulation.SetGrooveWidth(1f);
            simulation.Reset();
            Require(simulation.Count == 1 && Positions(simulation)[0] == settled[0], "溝変更後に注いだ初期配置を再現できません。");
            simulation.Reset(true, true);
            Require(!simulation.HasPouredInitialState && simulation.Count == low, "従来の少量配置に戻せません。");
            simulation.Reset(false, true);
            Require(simulation.Count == sufficient, "従来の十分配置に戻せません。");
            simulation.ResetMelting();
            Require(simulation.Count == 0 && simulation.ReadPouredCount() == 0 && !simulation.CapturePouredWax(),
                "空のスプーンに前回の粒子が残っています。");
            simulation.Reset(true);
            Require(simulation.Count == low, "注いだ蝋がない場合に従来配置を使えません。");
            Debug.Log("03-2 GPU検証に合格しました。混ぜ棒・部分注ぎ・水平で停止・床・位置と量の引き継ぎ・押印・再実行・従来配置を確認済み。画面上で注ぎ方による印影の違いも確認してください。");
        }

        private static Vector4 LiquidAt(float x)
        {
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * x * x
                + WaxFluidSimulation.ParticleRadius * Mathf.Sqrt(1f + 4f * WaxFluidSimulation.SpoonCurvature
                    * WaxFluidSimulation.SpoonCurvature * x * x);
            return new Vector4(x, y, 0f, 0f);
        }

        [MenuItem("シーリングワックス/検証/過去の検証/B・S・その他/B-8 投入位置の確認")]
        public static void RunDropPositionCheck()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応の実行環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");

            CheckDropOriginModel();

            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var beads = new WaxBeadMelting(fluid.PortionsPerBead);
            Func<int, int, int, bool> emit = (bead, first, count) =>
                stage.Emit(bead, first, count, beads.Temperature, beads);

            int[] recipe =
            {
                WaxParticleColor.RedIndex,
                WaxParticleColor.RedIndex,
                WaxParticleColor.GoldIndex,
                WaxParticleColor.GoldIndex,
                WaxParticleColor.GoldIndex
            };
            Vector2?[] originsA =
            {
                WaxMeltingStage.ApplyDropJitter(new Vector2(-10f, 0f), 0),
                WaxMeltingStage.ApplyDropJitter(new Vector2(-10f, 0f), 1),
                WaxMeltingStage.ApplyDropJitter(new Vector2(10f, 0f), 2),
                WaxMeltingStage.ApplyDropJitter(new Vector2(10f, 0f), 3),
                WaxMeltingStage.ApplyDropJitter(new Vector2(10f, 0f), 4)
            };
            Vector2?[] originsB =
            {
                WaxMeltingStage.ApplyDropJitter(new Vector2(10f, 0f), 0),
                WaxMeltingStage.ApplyDropJitter(new Vector2(10f, 0f), 1),
                WaxMeltingStage.ApplyDropJitter(new Vector2(-10f, 0f), 2),
                WaxMeltingStage.ApplyDropJitter(new Vector2(-10f, 0f), 3),
                WaxMeltingStage.ApplyDropJitter(new Vector2(-10f, 0f), 4)
            };

            (Vector2 red, Vector2 gold) batchA = MeasurePoolColorCentroids(fluid, stage, beads, emit, recipe, originsA);
            (Vector2 red, Vector2 gold) batchB = MeasurePoolColorCentroids(fluid, stage, beads, emit, recipe, originsB);

            float redShift = Vector2.Distance(batchA.red, batchB.red);
            float goldShift = Vector2.Distance(batchA.gold, batchB.gold);
            float diffAX = batchA.gold.x - batchA.red.x;
            float diffBX = batchB.gold.x - batchB.red.x;

            Debug.Log(FormattableString.Invariant(
                $"[B-8 確認] batch=A(赤左/金右) red=({batchA.red.x:F2},{batchA.red.y:F2})mm gold=({batchA.gold.x:F2},{batchA.gold.y:F2})mm goldMinusRedX={diffAX:F2}mm"));
            Debug.Log(FormattableString.Invariant(
                $"[B-8 確認] batch=B(赤右/金左) red=({batchB.red.x:F2},{batchB.red.y:F2})mm gold=({batchB.gold.x:F2},{batchB.gold.y:F2})mm goldMinusRedX={diffBX:F2}mm"));
            Debug.Log(FormattableString.Invariant(
                $"[B-8 確認] centroidShift red={redShift:F2}mm gold={goldShift:F2}mm"));

            Require(redShift > 1f && goldShift > 1f, "ドロップ点を変えても溶解後の色別重心が十分に変化しません。");
            Require(batchA.red.x < batchA.gold.x && batchB.red.x > batchB.gold.x,
                "ドロップ点の左右反転に対して溶解後の色別重心の左右関係が反転していません。");

            RunDropFlowCheck(fluid, stage, beads, emit, 1);
            RunDropFlowCheck(fluid, stage, beads, emit, WaxBeadMelting.MaximumBeads);

            Debug.Log("[B-8 確認] 投入位置の重心差と 1個／8個の投入→溶解→注ぎ→押印に合格しました。");
        }

        private static void CheckDropOriginModel()
        {
            var model = new WaxBeadMelting();
            Require(model.AddBatch(), "既定バッチの投入に失敗しました。");
            for (int i = 0; i < model.ActiveBeadCount; i++)
                Require(!model.BeadEmissionOrigin(i).HasValue, "既定投入で放出原点の上書きが残っています。");
            model.Reset();

            int[] recipe = { WaxParticleColor.RedIndex, WaxParticleColor.GoldIndex };
            Vector2?[] origins = { new Vector2(-10f, 2f), null };
            Require(model.AddBatch(paletteIndices: recipe, emissionOrigins: origins), "上書き付きバッチの投入に失敗しました。");
            Require(model.BeadEmissionOrigin(0).HasValue && !model.BeadEmissionOrigin(1).HasValue,
                "ビーズごとの放出原点の上書き状態が一致しません。");
            model.Reset();
            Require(!model.BeadEmissionOrigin(0).HasValue, "リセット後に放出原点の上書きが残っています。");
        }

        private static (Vector2 red, Vector2 gold) MeasurePoolColorCentroids(
            WaxFluidSimulation fluid, WaxMeltingStage stage, WaxBeadMelting beads,
            Func<int, int, int, bool> emit, int[] recipe, Vector2?[] origins)
        {
            fluid.ResetMelting();
            stage.ResetTools();
            beads.Reset();
            Require(beads.AddBatch(paletteIndices: recipe, emissionOrigins: origins), "B-8 確認用のビーズを投入できません。");
            beads.Heating = true;
            for (int step = 0; step < 2400 && beads.SolidGrams > 0m; step++)
            {
                beads.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, emit);
                fluid.SetSpoonTemperature(beads.SpoonTemperature);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            }
            Require(beads.SolidGrams == 0m && fluid.Count == beads.BatchParticleCount,
                "B-8 確認用のビーズが溶け切りませんでした。");
            Require(fluid.ReadPouredCount() == 0, "水平なスプーンから流出しました。");
            RequireTotals(fluid, beads.BatchParticleCount, beads.InputColorUnits, "B-8 溶解後の色保存");

            Vector4[] positions = Positions(fluid);
            var colors = new Vector3Int[fluid.Count];
            fluid.ReadParticleColors(colors, colors.Length);

            double redWeight = 0.0, redX = 0.0, redZ = 0.0;
            double goldWeight = 0.0, goldX = 0.0, goldZ = 0.0;
            for (int i = 0; i < positions.Length; i++)
            {
                if (positions[i].w >= 0.5f) continue;
                float rFrac = WaxParticleColor.ProjectRedGoldFraction(WaxParticleColor.ToColor(colors[i]));
                float gFrac = 1f - rFrac;
                redWeight += rFrac;
                redX += positions[i].x * rFrac;
                redZ += positions[i].z * rFrac;
                goldWeight += gFrac;
                goldX += positions[i].x * gFrac;
                goldZ += positions[i].z * gFrac;
            }
            Require(redWeight > 0.0 && goldWeight > 0.0, "スプーン内プールに赤または金の粒子がありません。");
            return (
                new Vector2((float)(redX / redWeight), (float)(redZ / redWeight)),
                new Vector2((float)(goldX / goldWeight), (float)(goldZ / goldWeight)));
        }

        private static void RunDropFlowCheck(
            WaxFluidSimulation fluid, WaxMeltingStage stage, WaxBeadMelting beads,
            Func<int, int, int, bool> emit, int beadCount)
        {
            var recipe = new int[beadCount];
            var origins = new Vector2?[beadCount];
            for (int i = 0; i < beadCount; i++)
            {
                bool isRed = i % 2 == 0;
                recipe[i] = isRed ? WaxParticleColor.RedIndex : WaxParticleColor.GoldIndex;
                Vector2 target = beadCount == 1
                    ? new Vector2(-6f, 4f)
                    : isRed ? new Vector2(-8f, 0f) : new Vector2(8f, 0f);
                origins[i] = WaxMeltingStage.ApplyDropJitter(target, i);
            }

            fluid.ResetMelting();
            stage.ResetTools();
            beads.Reset();
            Require(beads.AddBatch(paletteIndices: recipe, emissionOrigins: origins),
                FormattableString.Invariant($"{beadCount}個のビーズを投入できません。"));
            beads.Heating = true;
            for (int step = 0; step < 3600 && beads.SolidGrams > 0m; step++)
            {
                beads.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, emit);
                fluid.SetSpoonTemperature(beads.SpoonTemperature);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            }
            Require(beads.SolidGrams == 0m && fluid.Count == beads.BatchParticleCount,
                FormattableString.Invariant($"{beadCount}個のビーズが溶け切りませんでした。"));

            fluid.SetSpoonPose(75f, 0f);
            int pouredCount = 0;
            for (int step = 0; step < 240; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step >= 120 && step % 30 == 0)
                {
                    pouredCount = fluid.ReadPouredCount();
                    if (pouredCount > 0 && step >= 180) break;
                }
            }
            pouredCount = fluid.ReadPouredCount();
            Require(pouredCount > 0 && pouredCount <= beads.BatchParticleCount,
                FormattableString.Invariant($"{beadCount}個の注ぎで粒子が流出しませんでした。"));
            Require(fluid.CapturePouredWax(),
                FormattableString.Invariant($"{beadCount}個の注いだ蝋を保存できません。"));

            fluid.Reset();
            Require(fluid.HasPouredInitialState && fluid.Count == pouredCount,
                FormattableString.Invariant($"{beadCount}個の押印引き継ぎで粒子数が一致しません。"));

            float height = WaxFluidDemo.RaisedStampHeight;
            const float targetGap = WaxFluidSimulation.RimPressGap;
            for (int step = 0; step < 480 && height > targetGap; step++)
            {
                float speed = WaxFluidDemo.PressApproachSpeed(height, targetGap, WaxFluidDemo.DefaultPressSpeed);
                float candidate = Mathf.MoveTowards(height, targetGap, speed * WaxFluidSimulation.StepSeconds);
                height = fluid.Step(true, candidate, 0f);
            }
            Require(fluid.Count == pouredCount,
                FormattableString.Invariant($"{beadCount}個の押印後に粒子数が変化しました。"));

            Debug.Log(FormattableString.Invariant(
                $"[B-8 確認] flow beads={beadCount} emitted={beads.BatchParticleCount} poured={pouredCount} pressedHeight={height:F2}mm status=PASS"));
        }
    }
}
#endif
