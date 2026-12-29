#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadModelCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("無地ヘッド統一・無地形状維持・サイズ拡縮・フォールバック", 0f) == true)
                yield break;

            CheckBlankRoundAssetAndModelHeads();
            onJudgmentLine?.Invoke("PASS 290 無地ヘッド GLB の読み込みとモデルヘッド3点（029/035/047）の置き換え");

            CheckHeldVisualResolution();
            onJudgmentLine?.Invoke("PASS 290 全柄ヘッド（193件）＋円形サイズ3点が無地ヘッド GLB に解決・無地形状3点は従来見た目を維持");

            CheckSizeScaleSpecs();
            onJudgmentLine?.Invoke("PASS 290 サイズ拡縮係数（小0.8 / 中1.0 / 大1.2）が単一定義で Ø 比と一致");
            yield return null;

            CheckEquippedStateAndFallback();
            onJudgmentLine?.Invoke("PASS 290 装備状態の保持見た目解決・サイズ拡縮・ハンドル取付面追随・GLB 失敗時フォールバック");
        }

        private static void CheckBlankRoundAssetAndModelHeads()
        {
            Require(WaxHeadModelCatalog.BlankRoundResourcePath == "HeadModels/blank_round_head_25" &&
                WaxHeadModelCatalog.BlankRoundModel != null &&
                WaxHeadModelCatalog.BlankRoundModel.ResourcePath == WaxHeadModelCatalog.BlankRoundResourcePath &&
                Mathf.Approximately(WaxHeadModelCatalog.BlankRoundModel.HandleMountHeightMm,
                    WaxHeadModelCatalog.DefaultHandleMountHeightMm),
                "290 無地ヘッド定義が不正です。");

            CheckModel(WaxHeadModelCatalog.BlankRoundResourcePath);

            var expectedModelHeadIds = new HashSet<string> { "model-029", "model-035", "model-047" };
            Require(WaxHeadModelCatalog.All.Count == expectedModelHeadIds.Count,
                $"290 モデルヘッド定義件数が不正です: {WaxHeadModelCatalog.All.Count}");
            foreach (var model in WaxHeadModelCatalog.All)
            {
                Require(expectedModelHeadIds.Remove(model.HeadId),
                    $"290 モデルヘッド ID が想定外です: {model.HeadId}");
                Require(model.ResourcePath == WaxHeadModelCatalog.BlankRoundResourcePath,
                    $"290 {model.HeadId} の保持見た目が無地ヘッド GLB に置き換えられていません: {model.ResourcePath}");
                Require(Mathf.Approximately(model.HandleMountHeightMm, WaxHeadModelCatalog.DefaultHandleMountHeightMm),
                    $"290 {model.HeadId} の取付面高さが不正です: {model.HandleMountHeightMm}");
            }
            Require(expectedModelHeadIds.Count == 0, "290 モデルヘッド必須 ID が不足しています。");
        }

        private static void CheckHeldVisualResolution()
        {
            var expectedBlankShapes = new Dictionary<string, string>
            {
                { "blank-004", "HeadModels/blank_oval_head" },
                { "blank-010", "HeadModels/blank_square_head" },
                { "blank-016", "HeadModels/blank_hex_head" },
            };

            int patternCount = 0;
            int blankShapeCount = 0;
            var seenBlankShapes = new HashSet<string>();

            foreach (var head in WaxHeadCatalog.All)
            {
                var visual = WaxHeadModelCatalog.ResolveHeldVisual(head);
                Require(visual.IsValid, $"290 保持見た目が解決できません: {head.HeadId}");

                if (expectedBlankShapes.TryGetValue(head.HeadId, out string expectedPath))
                {
                    blankShapeCount++;
                    seenBlankShapes.Add(head.HeadId);
                    Require(visual.Model.HeadId == head.HeadId &&
                        visual.Model.ResourcePath == expectedPath &&
                        visual.Model.ResourcePath != WaxHeadModelCatalog.BlankRoundResourcePath &&
                        Mathf.Approximately(visual.ScaleFactor, 1f),
                        $"290 無地形状ヘッド {head.HeadId} の保持見た目が従来仕様から変わっています: {visual.Model.ResourcePath} scale={visual.ScaleFactor}");
                    CheckModel(expectedPath);
                    continue;
                }

                float expectedScale = head.DiameterMm / WaxHeadModelCatalog.BlankRoundReferenceDiameterMm;
                Require(visual.Model == WaxHeadModelCatalog.BlankRoundModel &&
                    visual.Model.ResourcePath == WaxHeadModelCatalog.BlankRoundResourcePath &&
                    Mathf.Approximately(visual.ScaleFactor, expectedScale),
                    $"290 ヘッド {head.HeadId} の保持見た目が無地ヘッド GLB または Ø 比拡縮に解決されていません: {visual.Model?.ResourcePath} scale={visual.ScaleFactor} expected={expectedScale}");

                if (!string.IsNullOrEmpty(head.PatternResource)) patternCount++;
            }

            Require(patternCount == 193, $"290 検証した柄ヘッド件数が 193 件ではありません: {patternCount}");
            Require(blankShapeCount == 3 && seenBlankShapes.SetEquals(expectedBlankShapes.Keys),
                $"290 無地形状ヘッド3点の検証件数が不正です: {blankShapeCount}");
            Require(!WaxHeadModelCatalog.ResolveHeldVisual(null).IsValid,
                "290 null ヘッド定義で無効な保持見た目が返りません。");
        }

        private static void CheckSizeScaleSpecs()
        {
            Require(Mathf.Approximately(WaxHeadModelCatalog.BlankRoundReferenceDiameterMm, 25f) &&
                Mathf.Approximately(WaxHeadModelCatalog.ModelScale, 1000f),
                "290 基準径（25mm）または ModelScale（1000）が不正です。");

            var specs = WaxHeadModelCatalog.BlankRoundSizeSpecs;
            Require(specs.Count == 3, $"290 サイズ別拡縮仕様の件数が 3 件ではありません: {specs.Count}");

            var expected = new[]
            {
                (id: "small", diameterMm: 20f, scale: 0.8f),
                (id: "medium", diameterMm: 25f, scale: 1.0f),
                (id: "large", diameterMm: 30f, scale: 1.2f),
            };
            for (int i = 0; i < expected.Length; i++)
            {
                var spec = specs[i];
                var exp = expected[i];
                Require(spec.SizeId == exp.id &&
                    Mathf.Approximately(spec.NominalDiameterMm, exp.diameterMm) &&
                    spec.Model == WaxHeadModelCatalog.BlankRoundModel &&
                    Mathf.Approximately(spec.VisualScale, exp.scale) &&
                    Mathf.Approximately(spec.VisualScale, exp.diameterMm / WaxHeadModelCatalog.BlankRoundReferenceDiameterMm) &&
                    Mathf.Approximately(WaxHeadModelCatalog.SizeScaleFactor(exp.diameterMm), exp.scale),
                    $"290 サイズ拡縮仕様が不正です: {spec.SizeId} Ø{spec.NominalDiameterMm} scale={spec.VisualScale}");

                var syntheticPattern = new WaxHeadDefinition
                {
                    HeadId = $"synthetic-{exp.id}",
                    DisplayName = $"試験柄（{exp.id}）",
                    PatternResource = "pattern-002",
                    RadiusMm = exp.diameterMm * 0.5f,
                };
                var resolved = WaxHeadModelCatalog.ResolveHeldVisual(syntheticPattern);
                Require(resolved.IsValid &&
                    resolved.Model == WaxHeadModelCatalog.BlankRoundModel &&
                    Mathf.Approximately(resolved.ScaleFactor, exp.scale),
                    $"290 試験柄ヘッド（{exp.id}）の拡縮係数が Ø 比と一致しません: {resolved.ScaleFactor}");
            }
        }

        private static void CheckEquippedStateAndFallback()
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "290 検証用のシェーダーが見つかりません。");
            var parent = new GameObject("290 head visual check");
            var stamp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            var brassMaterial = new Material(lit);
            try
            {
                stamp.transform.SetParent(parent.transform, false);
                stamp.transform.localScale = new Vector3(
                    2f * WaxFluidSimulation.StampRadius,
                    WaxFluidSimulation.StampThickness * 0.5f,
                    2f * WaxFluidSimulation.StampRadius);
                var collider = stamp.GetComponent<Collider>();
                if (collider != null) collider.enabled = false;

                using var stage = new WaxWorkbenchStage(parent.transform, lit);
                stage.AttachStampHandle(stamp.transform, brassMaterial);

                var state = new WaxProductState { MoneyYen = 50_000 };
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var transactions = new WaxProductTransactions(state, save);

                var equipCases = new[]
                {
                    (id: "small", expectedPath: WaxHeadModelCatalog.BlankRoundResourcePath, expectedScale: 0.8f),
                    (id: "default", expectedPath: WaxHeadModelCatalog.BlankRoundResourcePath, expectedScale: 1.0f),
                    (id: "large", expectedPath: WaxHeadModelCatalog.BlankRoundResourcePath, expectedScale: 1.2f),
                    (id: "pattern-002", expectedPath: WaxHeadModelCatalog.BlankRoundResourcePath, expectedScale: 1.0f),
                    (id: "pattern-hoshimachi-tsuki", expectedPath: WaxHeadModelCatalog.BlankRoundResourcePath, expectedScale: 1.0f),
                    (id: "model-029", expectedPath: WaxHeadModelCatalog.BlankRoundResourcePath, expectedScale: 1.0f),
                    (id: "model-035", expectedPath: WaxHeadModelCatalog.BlankRoundResourcePath, expectedScale: 1.0f),
                    (id: "model-047", expectedPath: WaxHeadModelCatalog.BlankRoundResourcePath, expectedScale: 1.0f),
                    (id: "blank-004", expectedPath: "HeadModels/blank_oval_head", expectedScale: 1.0f),
                    (id: "blank-010", expectedPath: "HeadModels/blank_square_head", expectedScale: 1.0f),
                    (id: "blank-016", expectedPath: "HeadModels/blank_hex_head", expectedScale: 1.0f),
                };

                foreach (var c in equipCases)
                {
                    var head = WaxHeadCatalog.Find(c.id);
                    Require(head != null, $"290 ヘッドが見つかりません: {c.id}");
                    if (!head.IsDefaultOwned && !state.OwnedHeadIds.Contains(c.id))
                        Require(WaxHeadPurchase.TryBuyHead(state, transactions, state.NextTransactionId++, c.id),
                            $"290 ヘッド購入に失敗しました: {c.id}");
                    Require(WaxHeadPurchase.TryEquipHead(state, transactions, state.NextTransactionId++, c.id),
                        $"290 ヘッド装備に失敗しました: {c.id}");

                    var visual = WaxHeadModelCatalog.EquippedHeldVisual(state);
                    Require(visual.IsValid &&
                        visual.Model.ResourcePath == c.expectedPath &&
                        Mathf.Approximately(visual.ScaleFactor, c.expectedScale),
                        $"290 EquippedHeldVisual({c.id}) が期待値と不一致です: {visual.Model?.ResourcePath} scale={visual.ScaleFactor}");

                    stage.ApplyStampHeadVisual(visual);
                    Vector3 expectedLocalScale = Vector3.one * (WaxHeadModelCatalog.ModelScale * c.expectedScale);
                    float expectedMountY = visual.Model.HandleMountHeightMm * c.expectedScale;
                    Require(stage.HasLoadedStampHeadModel &&
                        !stage.ShowsPlaceholderStampHead &&
                        Vector3.Distance(stage.LoadedStampHeadLocalScale, expectedLocalScale) <= 1e-2f &&
                        Mathf.Abs(stage.StampHandleMountLocalY - expectedMountY) <= 1e-3f,
                        $"290 {c.id} のステージ適用結果が不正です: loaded={stage.HasLoadedStampHeadModel} placeholder={stage.ShowsPlaceholderStampHead} scale={stage.LoadedStampHeadLocalScale} mountY={stage.StampHandleMountLocalY}");
                }

                // GLB 読み込み失敗時のプレースホルダフォールバック確認（炉の 291 と同じ方針）
                var broken = new WaxHeadModelDefinition(
                    "broken-290", "破損ヘッド検証", "HeadModels/missing_head_290",
                    Vector3.zero, Quaternion.identity, WaxHeadModelCatalog.DefaultHandleMountHeightMm);
                stage.ApplyStampHeadModel(broken, 1.0f);
                Require(!stage.HasLoadedStampHeadModel &&
                    stage.ShowsPlaceholderStampHead &&
                    Mathf.Abs(stage.StampHandleMountLocalY - WaxFluidSimulation.StampThickness) <= 1e-3f,
                    "290 GLB 読み込み失敗時に従来のプレースホルダ表示へフォールバックしません。");

                // 正常な無地ヘッドへ復帰できること
                stage.ApplyStampHeadVisual(WaxHeadModelCatalog.ResolveHeldVisual(WaxHeadCatalog.Default));
                Require(stage.HasLoadedStampHeadModel && !stage.ShowsPlaceholderStampHead,
                    "290 フォールバック後に正常な無地ヘッドへ復帰できません。");

                // 非製品モード相当（null モデル）ではプレースホルダ表示へ戻ること
                stage.ApplyStampHeadVisual(default);
                Require(!stage.HasLoadedStampHeadModel &&
                    stage.ShowsPlaceholderStampHead &&
                    Mathf.Abs(stage.StampHandleMountLocalY - WaxFluidSimulation.StampThickness) <= 1e-3f,
                    "290 null モデル適用時にプレースホルダ表示へ戻りません。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(brassMaterial);
                UnityEngine.Object.DestroyImmediate(parent);
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        private static void CheckModel(string resourcePath)
        {
            var prefab = Resources.Load<GameObject>(resourcePath);
            Require(prefab != null &&
                AssetDatabase.GetAssetPath(prefab) == $"Assets/WaxFluidPrototype/Resources/{resourcePath}.glb" &&
                prefab.GetComponentInChildren<MeshRenderer>() != null &&
                prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh != null,
                $"290 GLB を読み込めません: {resourcePath}");
        }
    }
}
#endif
