#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxLayoutMarkerChecks
    {
        private const float Tolerance = 1e-3f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("レイアウトマーカー（不在フォールバック・箱フィット・機能位置追従）", 0f) == true)
                yield break;

            Scene previewScene = EditorSceneManager.NewPreviewScene();
            try
            {
                Require(previewScene.IsValid() && previewScene.isLoaded,
                    "310 検証用の一時プレビューシーンを作成できませんでした。");

                CheckFallbackWhenMarkersAbsent(previewScene, onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("マーカー生成・冪等性・箱フィット数値確認", 0.35f) == true)
                    yield break;
                CheckMarkerGenerationAndBoxFit(previewScene, onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("機能位置（炉・型・マット中心）の追従確認", 0.7f) == true)
                    yield break;
                CheckFunctionalPositionsFollowMarkers(previewScene, onJudgmentLine);
            }
            finally
            {
                if (previewScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        private static void CheckFallbackWhenMarkersAbsent(Scene previewScene, Action<string> onJudgmentLine)
        {
            WaxLayoutSnapshot resolved = WaxLayoutMarkers.ResolveFromScene(previewScene);
            Require(!resolved.HasAnyMarker && !resolved.HasAnyFunctionalMarker,
                "310 マーカー不在時に HasAnyMarker が false になっていません。");

            for (int i = 0; i < WaxLayoutMarkers.Definitions.Length; i++)
            {
                var def = WaxLayoutMarkers.Definitions[i];
                var placement = resolved.Get(def.Station);
                Require(!placement.HasMarker, $"310 マーカー不在時に {def.MarkerName} が検出扱いになっています。");
                Require(Vector3.Distance(placement.BasePosition, def.DefaultBasePosition) <= Tolerance,
                    $"310 {def.MarkerName} 不在時のフォールバック座標が不一致です: {placement.BasePosition} vs {def.DefaultBasePosition}");
            }

            Require(Vector3.Distance(resolved.FurnacePosition, WaxWorkbenchStage.FurnaceSidePosition) <= Tolerance,
                $"310 炉のフォールバック位置が不一致です: {resolved.FurnacePosition}");
            Require(Vector3.Distance(resolved.MouldPosition, WaxWorkbenchStage.MouldCenter) <= Tolerance,
                $"310 型のフォールバック位置が不一致です: {resolved.MouldPosition}");
            Require(Vector3.Distance(resolved.WorkMatCenter, Vector3.zero) <= Tolerance,
                $"310 作業マット中心のフォールバック位置が不一致です: {resolved.WorkMatCenter}");
            Require(Vector3.Distance(resolved.WaxTrayPosition, WaxWorkbenchStage.TrayPosition) <= Tolerance
                && Vector3.Distance(resolved.ResetStationPosition, WaxWorkbenchStage.ResetStationPosition) <= Tolerance
                && Vector3.Distance(resolved.HeadStandPosition, WaxWorkbenchStage.HeadStandPosition) <= Tolerance
                && Vector3.Distance(resolved.FinishedTrayPosition, WaxWorkbenchStage.FinishedTrayPosition) <= Tolerance,
                "310 周辺ステーションのフォールバック位置が従来定数と一致しません。");
            Require(!resolved.HasViewpointMarker
                && Vector3.Distance(resolved.SeatedEyePosition, WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance,
                $"310 視点マーカー不在時のフォールバック位置が不一致です: {resolved.SeatedEyePosition} vs {WaxEnvironmentLayout.SeatedEyeWorldPosition}");

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "310 検証用シェーダーが見つかりません。");

            var parent = new GameObject("310 fallback stage check");
            SceneManager.MoveGameObjectToScene(parent, previewScene);
            try
            {
                WaxLayoutSnapshot fromParent = WaxLayoutMarkers.ResolveFromScene(parent.transform);
                Require(!fromParent.HasAnyMarker && !fromParent.HasAnyFunctionalMarker,
                    "310 空のプレビューシーン内で parent 基準解決時にマーカーが検出されました。");
                using var stage = new WaxWorkbenchStage(parent.transform, lit, resolved, hideMarkerRenderers: false);
                Require(Vector3.Distance(stage.FurnaceLocalPosition, WaxWorkbenchStage.FurnaceSidePosition) <= Tolerance
                    && Vector3.Distance(stage.FurnaceLocalScale, Vector3.one) <= Tolerance,
                    "310 マーカー不在時の炉位置・スケールが従来値と一致しません。");
                Require(Vector3.Distance(stage.MouldRootLocalPosition, WaxWorkbenchStage.MouldCenter) <= Tolerance
                    && Vector3.Distance(stage.MouldRootLocalScale, Vector3.one) <= Tolerance,
                    "310 マーカー不在時の型位置・スケールが従来値と一致しません。");
                Require(Vector3.Distance(stage.WorkSurfaceRootLocalPosition, Vector3.zero) <= Tolerance
                    && Vector3.Distance(stage.WorkSurfaceRootLocalScale, Vector3.one) <= Tolerance,
                    "310 マーカー不在時の作業面位置・スケールが従来値と一致しません。");
                Require(Mathf.Abs(stage.ActiveWorkSurfaceTopWorldY - WaxEnvironmentLayout.WorkSurfaceY) <= Tolerance,
                    $"310 マーカー不在時の作業面高さが 0mm と不一致です: {stage.ActiveWorkSurfaceTopWorldY}");

                var motion = new WaxSpoonStationMotion();
                motion.ApplyLayout(resolved, stage.FurnaceFitScale);
                Require(Vector3.Distance(motion.WorkOffset, Vector3.zero) <= Tolerance
                    && Vector3.Distance(motion.MouldOffset, WaxWorkbenchStage.MouldSpoonOffset) <= Tolerance
                    && Vector3.Distance(motion.FurnaceOffset, WaxWorkbenchStage.FurnaceSpoonOffset) <= Tolerance,
                    "310 マーカー不在時のスプーンステーションが従来定数と一致しません。");

                using var fluid = new WaxFluidSimulation();
                fluid.ApplyLayout(resolved, stage.FurnaceFitScale);
                Require(Vector3.Distance(fluid.ActiveDomainMin, WaxFluidSimulation.DomainMin) <= Tolerance
                    && Vector3.Distance(fluid.ActiveGridMin, WaxFluidSimulation.GridMin) <= Tolerance
                    && Vector3.Distance(fluid.ActiveGridMax, WaxFluidSimulation.GridMax) <= Tolerance,
                    "310 マーカー不在時の粒子ドメイン・グリッドが従来定数と一致しません。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }

            onJudgmentLine?.Invoke($"PASS 310 マーカー不在時に全{WaxLayoutMarkers.Definitions.Length}ステーション・ステージ・スプーン・粒子ドメインが従来定数へフォールバック");
        }

        private static void CheckMarkerGenerationAndBoxFit(Scene previewScene, Action<string> onJudgmentLine)
        {
            // 1. 代表ケースの箱フィット数値検証（拡大 2.0・縮小 0.5・底面接地・XZ中心揃え）
            Bounds modelBounds = new(new Vector3(5f, 15f, -3f), new Vector3(20f, 30f, 10f));
            var enlargedBox = new WaxLayoutMarkerBox(new Vector3(100f, 38f, 40f), new Vector3(40f, 80f, 40f));
            WaxLayoutBoxFit enlargedFit = WaxLayoutBoxFit.Compute(modelBounds, enlargedBox);
            // X: 40/20 = 2.0, Y: 80/30 = 2.6667, Z: 40/10 = 4.0 -> min = 2.0
            Require(Mathf.Abs(enlargedFit.Scale - 2.0f) <= Tolerance,
                $"310 拡大フィットの拡縮率が 2.0 と不一致です: {enlargedFit.Scale}");
            Vector3 enlargedBottomCenter = new(
                enlargedFit.Position.x + modelBounds.center.x * enlargedFit.Scale,
                enlargedFit.Position.y + modelBounds.min.y * enlargedFit.Scale,
                enlargedFit.Position.z + modelBounds.center.z * enlargedFit.Scale);
            Require(Vector3.Distance(enlargedBottomCenter, enlargedBox.BottomCenter) <= Tolerance,
                $"310 拡大フィットの底面接地中心が不一致です: {enlargedBottomCenter} vs {enlargedBox.BottomCenter}");

            var shrunkBox = new WaxLayoutMarkerBox(new Vector3(-50f, 10f, 20f), new Vector3(100f, 15f, 100f));
            WaxLayoutBoxFit shrunkFit = WaxLayoutBoxFit.Compute(modelBounds, shrunkBox);
            // X: 100/20 = 5.0, Y: 15/30 = 0.5, Z: 100/10 = 10.0 -> min = 0.5
            Require(Mathf.Abs(shrunkFit.Scale - 0.5f) <= Tolerance,
                $"310 縮小フィットの拡縮率が 0.5 と不一致です: {shrunkFit.Scale}");
            Vector3 shrunkBottomCenter = new(
                shrunkFit.Position.x + modelBounds.center.x * shrunkFit.Scale,
                shrunkFit.Position.y + modelBounds.min.y * shrunkFit.Scale,
                shrunkFit.Position.z + modelBounds.center.z * shrunkFit.Scale);
            Require(Vector3.Distance(shrunkBottomCenter, shrunkBox.BottomCenter) <= Tolerance,
                $"310 縮小フィットの底面接地中心が不一致です: {shrunkBottomCenter} vs {shrunkBox.BottomCenter}");

            // 1b. XZ 比例フィット検証（既定箱で従来と完全一致・XZ ×1.5 / ×0.5・片軸変更時は min 比・Y 固定でも頭打ちにならない）
            WaxLayoutMarkerDefinition furnaceDef = WaxLayoutMarkers.DefinitionFor(WaxLayoutStation.Furnace);
            Vector3 refSize = furnaceDef.DefaultSize;
            var defaultFurnaceBox = new WaxLayoutMarkerBox(furnaceDef.DefaultCenter, refSize);
            WaxLayoutBoxFit legacyDefaultFit = WaxLayoutBoxFit.Compute(modelBounds, defaultFurnaceBox);
            WaxLayoutBoxFit propDefaultFit = WaxLayoutBoxFit.Compute(modelBounds, defaultFurnaceBox, WaxLayoutStation.Furnace);
            Require(Mathf.Abs(propDefaultFit.Scale - legacyDefaultFit.Scale) <= Tolerance
                && Vector3.Distance(propDefaultFit.Position, legacyDefaultFit.Position) <= Tolerance,
                $"310 既定箱での比例フィットが従来フィットと一致しません: scale {propDefaultFit.Scale} vs {legacyDefaultFit.Scale}, pos {propDefaultFit.Position} vs {legacyDefaultFit.Position}");

            (string label, float rx, float rz, float expectedFactor)[] xzCases =
            {
                ("XZ×1.5", 1.5f, 1.5f, 1.5f),
                ("XZ×0.5", 0.5f, 0.5f, 0.5f),
                ("X×2.0/Z×1.5", 2.0f, 1.5f, 1.5f),
                ("X×1.5/Z×1.0", 1.5f, 1.0f, 1.0f),
                ("X×1.0/Z×0.5", 1.0f, 0.5f, 0.5f),
            };
            for (int i = 0; i < xzCases.Length; i++)
            {
                var (label, rx, rz, expectedFactor) = xzCases[i];
                var testBox = new WaxLayoutMarkerBox(
                    new Vector3(12f, 25f, -18f),
                    new Vector3(refSize.x * rx, refSize.y, refSize.z * rz)); // Y is intentionally kept at default height
                WaxLayoutBoxFit fit = WaxLayoutBoxFit.Compute(modelBounds, testBox, WaxLayoutStation.Furnace);
                float expectedScale = legacyDefaultFit.Scale * expectedFactor;
                Require(Mathf.Abs(fit.Scale - expectedScale) <= Tolerance,
                    $"310 比例フィット({label}, Y固定)の倍率が不一致です: {fit.Scale} vs {expectedScale}");
                Vector3 bottomCenter = new(
                    fit.Position.x + modelBounds.center.x * fit.Scale,
                    fit.Position.y + modelBounds.min.y * fit.Scale,
                    fit.Position.z + modelBounds.center.z * fit.Scale);
                Require(Vector3.Distance(bottomCenter, testBox.BottomCenter) <= Tolerance,
                    $"310 比例フィット({label})の底面接地中心が不一致です: {bottomCenter} vs {testBox.BottomCenter}");
            }

            // 2. マーカー生成の初期値・半透明・冪等性（既に存在する場合は作り直さない）
            string testRootName = WaxLayoutMarkers.RootObjectName;
            GameObject generatedRoot = null;
            var parent = new GameObject("310 box fit check");
            SceneManager.MoveGameObjectToScene(parent, previewScene);
            try
            {
                generatedRoot = WaxLayoutMarkers.EnsureMarkersInScene(
                    previewScene,
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out int createdFirst,
                    out int existingFirst,
                    recordUndo: false,
                    markSceneDirty: false);
                Require(generatedRoot != null && generatedRoot.name == testRootName && generatedRoot.scene == previewScene,
                    "310 ルートオブジェクト「レイアウトマーカー」が検証用プレビューシーンに生成されませんでした。");
                Require(createdFirst == WaxLayoutMarkers.Definitions.Length && existingFirst == 0,
                    $"310 初回マーカー生成件数が不正です: created={createdFirst}, existing={existingFirst}");

                Transform firstFurnace = generatedRoot.transform.Find(WaxLayoutMarkers.FurnaceMarkerName);
                Require(firstFurnace != null, "310 炉マーカーが見つかりません。");
                Vector3 customMarkerPos = new(-90f, 36f, 40f);
                firstFurnace.localPosition = customMarkerPos;

                WaxLayoutMarkers.EnsureMarkersInScene(
                    previewScene,
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out int createdSecond,
                    out int existingSecond,
                    recordUndo: false,
                    markSceneDirty: false);
                Require(createdSecond == 0 && existingSecond == WaxLayoutMarkers.Definitions.Length,
                    $"310 2回目実行で既存マーカーが保持されていません: created={createdSecond}, existing={existingSecond}");
                Require(generatedRoot.transform.Find(WaxLayoutMarkers.FurnaceMarkerName) == firstFurnace
                    && Vector3.Distance(firstFurnace.localPosition, customMarkerPos) <= Tolerance,
                    "310 2回目実行で既存マーカーが再生成または上書きされました。");

                // 3. 炉マーカー拡大時に DisplayScale(0.75) が内側で効き、底面に接地すること
                firstFurnace.localPosition = new Vector3(-120f, 36f, 40f);
                firstFurnace.localScale = new Vector3(150f, 76f, 150f);

                // 一部マーカーを無効化して個別フォールバックも検証する
                Transform resetMarker = generatedRoot.transform.Find(WaxLayoutMarkers.ResetStationMarkerName);
                Require(resetMarker != null, "310 リセット台マーカーが見つかりません。");
                resetMarker.gameObject.SetActive(false);

                WaxLayoutSnapshot layout = WaxLayoutMarkers.ResolveFromScene(parent.transform);
                Require(layout.Furnace.HasMarker && !layout.ResetStation.HasMarker,
                    "310 部分マーカー無効化時の個別検出・フォールバックが不正です。");
                Require(Vector3.Distance(layout.ResetStationPosition, WaxWorkbenchStage.ResetStationPosition) <= Tolerance,
                    "310 無効化したリセット台マーカーが従来定数へフォールバックしていません。");

                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Require(lit != null, "310 検証用シェーダーが見つかりません。");
                using var stage = new WaxWorkbenchStage(parent.transform, lit, layout, hideMarkerRenderers: false);
                stage.ApplyFurnaceModel(WaxFurnaceModelCatalog.Default);
                Require(stage.HasLoadedFurnaceModel, "310 既定炉 GLB（wooden-standard）を読み込めませんでした。");
                Require(Mathf.Abs(stage.FurnaceFitScale - 2.0f) <= 0.05f,
                    $"310 拡大炉マーカー (150x76x150) での fitScale が約 2.0 と不一致です: {stage.FurnaceFitScale}");
                Vector3 expectedWrapperScale = Vector3.one * WaxFurnaceModelCatalog.EffectiveModelScale;
                Require(Vector3.Distance(stage.FurnaceModelWrapperLocalScale, expectedWrapperScale) <= Tolerance,
                    $"310 DisplayScale(0.75) がフィット内側で維持されていません: {stage.FurnaceModelWrapperLocalScale}");
                float expectedLossy = WaxFurnaceModelCatalog.EffectiveModelScale * stage.FurnaceFitScale;
                Require(Mathf.Abs(stage.LoadedFurnaceLossyScale.x - expectedLossy) <= 1f,
                    $"310 炉モデルの最終 lossyScale が EffectiveModelScale×fitScale ({expectedLossy:F1}) と不一致です: {stage.LoadedFurnaceLossyScale.x:F1}");
                Require(Vector3.Distance(stage.FurnaceLocalPosition, new Vector3(-120f, -2f, 40f)) <= Tolerance,
                    $"310 炉の底面接地位置が不一致です: {stage.FurnaceLocalPosition}");
                Require(Vector3.Distance(stage.ResetStationRootLocalPosition, WaxWorkbenchStage.ResetStationPosition) <= Tolerance,
                    "310 無効マーカーのリセット台配置が従来定数へフォールバックしていません。");

                // 4. ステージ適用経路で Y 固定のまま XZ を変更しても比例追従すること（ワックス皿: 既定 16×1.2×16）
                Transform trayMarker = generatedRoot.transform.Find(WaxLayoutMarkers.WaxTrayMarkerName);
                Require(trayMarker != null, "310 ワックス皿マーカーが見つかりません。");
                WaxLayoutMarkerDefinition trayDef = WaxLayoutMarkers.DefinitionFor(WaxLayoutStation.WaxTray);
                float[] trayScales = { 1.0f, 1.5f, 0.5f };
                for (int i = 0; i < trayScales.Length; i++)
                {
                    float factor = trayScales[i];
                    trayMarker.localPosition = trayDef.DefaultCenter;
                    trayMarker.localScale = new Vector3(
                        trayDef.DefaultSize.x * factor,
                        trayDef.DefaultSize.y,
                        trayDef.DefaultSize.z * factor);
                    WaxLayoutSnapshot trayLayout = WaxLayoutMarkers.ResolveFromScene(parent.transform);
                    using var trayStage = new WaxWorkbenchStage(parent.transform, lit, trayLayout, hideMarkerRenderers: false);
                    Require(Vector3.Distance(trayStage.TrayRootLocalScale, Vector3.one * factor) <= Tolerance,
                        $"310 ワックス皿 XZ×{factor:F1} (Y固定) のステージスケールが一致しません: {trayStage.TrayRootLocalScale}");
                    Require(Vector3.Distance(trayStage.TrayRootLocalPosition, trayDef.DefaultBasePosition) <= Tolerance,
                        $"310 ワックス皿 XZ×{factor:F1} の底面接地位置が一致しません: {trayStage.TrayRootLocalPosition} vs {trayDef.DefaultBasePosition}");
                }

                onJudgmentLine?.Invoke(
                    "PASS 310 XZ比例フィット（既定箱一致・XZ×1.5/×0.5・片軸min・Y固定で頭打ちなし・ステージ経路一致）");
                onJudgmentLine?.Invoke(
                    $"PASS 310 マーカー生成({WaxLayoutMarkers.Definitions.Length}種・冪等)・箱フィット(拡大2.0/縮小0.5・底面接地)・炉fitScale={stage.FurnaceFitScale:F2}×DisplayScale(0.75)");
            }
            finally
            {
                DestroyTemporaryMarkerRoot(generatedRoot, previewScene);
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static void CheckFunctionalPositionsFollowMarkers(Scene previewScene, Action<string> onJudgmentLine)
        {
            GameObject generatedRoot = null;
            var parent = new GameObject("310 functional tracking check");
            SceneManager.MoveGameObjectToScene(parent, previewScene);
            try
            {
                generatedRoot = WaxLayoutMarkers.EnsureMarkersInScene(
                    previewScene,
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out _,
                    out _,
                    recordUndo: false,
                    markSceneDirty: false);

                // 非既定位置へ3つの機能マーカー（炉・型プレート・作業マット）を移動する。
                Transform furnaceMarker = generatedRoot.transform.Find(WaxLayoutMarkers.FurnaceMarkerName);
                Transform mouldMarker = generatedRoot.transform.Find(WaxLayoutMarkers.MouldPlateMarkerName);
                Transform matMarker = generatedRoot.transform.Find(WaxLayoutMarkers.WorkMatMarkerName);
                Require(furnaceMarker != null && mouldMarker != null && matMarker != null,
                    "310 機能マーカーが見つかりません。");

                Vector3 furnaceBottom = new(-95f, -2f, 45f);
                Vector3 furnaceSize = new(112.5f, 57f, 112.5f); // 1.5x of default wooden-standard
                furnaceMarker.localPosition = furnaceBottom + Vector3.up * (furnaceSize.y * 0.5f);
                furnaceMarker.localScale = furnaceSize;

                Vector3 mouldBottom = new(12f, 0f, -42f);
                Vector3 mouldSize = new(58f, 0.2f, 9f);
                mouldMarker.localPosition = mouldBottom + Vector3.up * (mouldSize.y * 0.5f);
                mouldMarker.localScale = mouldSize;

                Vector3 matBottom = new(18f, -2f, 10f);
                Vector3 matSize = new(72f, 2f, 70f);
                matMarker.localPosition = matBottom + Vector3.up * (matSize.y * 0.5f);
                matMarker.localScale = matSize;

                WaxLayoutSnapshot layout = WaxLayoutMarkers.ResolveFromScene(parent.transform);
                Require(layout.HasAnyFunctionalMarker, "310 HasAnyFunctionalMarker が true になっていません。");

                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Require(lit != null, "310 検証用シェーダーが見つかりません。");
                using var stage = new WaxWorkbenchStage(parent.transform, lit, layout, hideMarkerRenderers: false);
                stage.ApplyFurnaceModel(WaxFurnaceModelCatalog.Default);
                float fitScale = stage.FurnaceFitScale;

                // 1. 炉ステーション（スプーン加熱位置・支持高追従）
                var motion = new WaxSpoonStationMotion();
                motion.ApplyLayout(layout, fitScale);
                motion.SetFurnaceSupportHeight(WaxFurnaceModelCatalog.Default);
                float expectedSupportMm = WaxFurnaceModelCatalog.EffectiveSupportHeightMm(WaxFurnaceModelCatalog.Default) * fitScale;
                Vector3 expectedFurnaceOffset = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(furnaceBottom, expectedSupportMm);
                Require(Vector3.Distance(stage.ActiveFurnacePosition, furnaceBottom) <= Tolerance
                    && Vector3.Distance(stage.FurnaceLocalPosition, furnaceBottom) <= Tolerance,
                    $"310 炉の配置位置がマーカー値と不一致です: {stage.FurnaceLocalPosition} vs {furnaceBottom}");
                Require(Vector3.Distance(motion.FurnaceOffset, expectedFurnaceOffset) <= Tolerance,
                    $"310 スプーン加熱位置が炉マーカー由来値と不一致です: {motion.FurnaceOffset} vs {expectedFurnaceOffset}");

                // 2. 型プレート位置・モールド空洞・型スプーンオフセット
                using var fluid = new WaxFluidSimulation();
                fluid.ApplyLayout(layout, fitScale);
                Vector3 expectedMouldOffset = WaxWorkbenchStage.MouldSpoonOffsetForPosition(mouldBottom);
                Require(Vector3.Distance(stage.ActiveMouldCenter, mouldBottom) <= Tolerance
                    && Vector3.Distance(stage.MouldRootLocalPosition, mouldBottom) <= Tolerance,
                    $"310 型プレート位置がマーカー値と不一致です: {stage.MouldRootLocalPosition} vs {mouldBottom}");
                Require(Vector3.Distance(motion.MouldOffset, expectedMouldOffset) <= Tolerance,
                    $"310 スプーン型ステーション位置が型マーカー由来値と不一致です: {motion.MouldOffset} vs {expectedMouldOffset}");
                WaxMouldCavity cavity = WaxMouldCavity.Create(WaxShopCatalog.ShapeId, fluid.ActiveMouldCenterXZ);
                Require(Vector2.Distance(cavity.CenterXZ, new Vector2(mouldBottom.x, mouldBottom.z)) <= Tolerance,
                    $"310 モールド空洞中心が型マーカー由来値と不一致です: {cavity.CenterXZ}");

                // 3. 作業マット中心・押印位置・粒子ドメイン・探索グリッド
                Vector3 expectedMatCenter = new(matBottom.x, WaxEnvironmentLayout.WorkSurfaceY, matBottom.z);
                Vector2 expectedMatXZ = new(expectedMatCenter.x, expectedMatCenter.z);
                Vector3 expectedDomainMin = WaxFluidSimulation.DomainMin + new Vector3(expectedMatXZ.x, 0f, expectedMatXZ.y);
                Require(Vector3.Distance(stage.ActiveWorkMatCenter, expectedMatCenter) <= Tolerance,
                    $"310 作業マット中心がマーカー値と不一致です: {stage.ActiveWorkMatCenter} vs {expectedMatCenter}");
                Require(Vector3.Distance(motion.WorkOffset, new Vector3(expectedMatXZ.x, 0f, expectedMatXZ.y)) <= Tolerance,
                    $"310 作業スプーン位置が作業マットマーカー由来値と不一致です: {motion.WorkOffset}");
                Require(Vector2.Distance(fluid.WorkMatCenterXZ, expectedMatXZ) <= Tolerance
                    && Vector3.Distance(fluid.ActiveDomainMin, expectedDomainMin) <= Tolerance,
                    $"310 粒子ドメインが作業マットマーカー中心基準と不一致です: {fluid.ActiveDomainMin} vs {expectedDomainMin}");
                Require(Vector2.Distance(fluid.ActiveStampWorldXZ(2.5f), expectedMatXZ + new Vector2(2.5f, 0f)) <= Tolerance,
                    "310 押印ワールド座標が作業マットマーカー中心基準と不一致です。");
                Require(fluid.ActiveGridMin.x <= expectedFurnaceOffset.x - WaxFluidSimulation.SpoonRadius
                    && fluid.ActiveGridMax.z >= expectedFurnaceOffset.z + WaxFluidSimulation.SpoonRadius
                    && fluid.ActiveGridMin.z <= expectedMouldOffset.z - WaxFluidSimulation.SpoonRadius
                    && fluid.ActiveGridMax.x >= expectedDomainMin.x + 62f,
                    $"310 探索グリッドが移動後ステーションを包含していません: min={fluid.ActiveGridMin}, max={fluid.ActiveGridMax}");

                onJudgmentLine?.Invoke("PASS 310 機能位置（炉加熱位置・型プレート/空洞・作業マット中心/押印/粒子ドメイン）がマーカー由来値と一致");
            }
            finally
            {
                DestroyTemporaryMarkerRoot(generatedRoot, previewScene);
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        internal static IEnumerable<object> RunViewpointMarkerCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("視点マーカー（既定位置・冪等生成・追従・不在フォールバック・ドメイン非影響）", 0f) == true)
                yield break;

            Scene previewScene = EditorSceneManager.NewPreviewScene();
            GameObject generatedRoot = null;
            GameObject parent = null;
            try
            {
                Require(previewScene.IsValid() && previewScene.isLoaded,
                    "317 検証用の一時プレビューシーンを作成できませんでした。");

                // 1. 定義・順序検証（既存7種の順序を維持し、8番目に視点マーカーを追加）
                WaxLayoutStation[] expectedOrder =
                {
                    WaxLayoutStation.Furnace,
                    WaxLayoutStation.WorkMat,
                    WaxLayoutStation.WaxTray,
                    WaxLayoutStation.MouldPlate,
                    WaxLayoutStation.HeadStand,
                    WaxLayoutStation.FinishedTray,
                    WaxLayoutStation.ResetStation,
                    WaxLayoutStation.Viewpoint,
                };
                Require(WaxLayoutMarkers.Definitions.Length == expectedOrder.Length,
                    $"317 Definitions 件数が 8 ではありません: {WaxLayoutMarkers.Definitions.Length}");
                for (int i = 0; i < expectedOrder.Length; i++)
                {
                    Require(WaxLayoutMarkers.Definitions[i].Station == expectedOrder[i],
                        $"317 Definitions[{i}] の種別順序が不一致です: {WaxLayoutMarkers.Definitions[i].Station} vs {expectedOrder[i]}");
                }
                WaxLayoutMarkerDefinition viewpointDef = WaxLayoutMarkers.DefinitionFor(WaxLayoutStation.Viewpoint);
                Require(viewpointDef.MarkerName == WaxLayoutMarkers.ViewpointMarkerName,
                    $"317 視点マーカー名が不一致です: {viewpointDef.MarkerName}");
                Require(Vector3.Distance(viewpointDef.DefaultCenter, WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance,
                    $"317 視点マーカー既定位置が現行の座り視点と一致しません: {viewpointDef.DefaultCenter} vs {WaxEnvironmentLayout.SeatedEyeWorldPosition}");

                // 2. マーカー不在時は現行定数に一致
                WaxLayoutSnapshot absent = WaxLayoutMarkers.ResolveFromScene(previewScene);
                Require(!absent.HasViewpointMarker && !absent.HasAnyMarker && !absent.HasAnyFunctionalMarker,
                    "317 マーカー不在時に HasViewpointMarker / HasAnyMarker が false ではありません。");
                Require(Vector3.Distance(absent.SeatedEyePosition, WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance,
                    $"317 マーカー不在時の SeatedEyePosition が現行定数と一致しません: {absent.SeatedEyePosition}");
                Require(Vector3.Distance(
                    WaxFirstPersonInteractions.SeatedEyeWorldPosition(absent),
                    WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance,
                    "317 マーカー不在時の SeatedEyeWorldPosition が現行定数と一致しません。");
                var (absentYaw, absentPitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles(absent);
                var (defaultYaw, defaultPitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles();
                Require(Mathf.Abs(Mathf.DeltaAngle(absentYaw, defaultYaw)) <= Tolerance
                    && Mathf.Abs(absentPitch - defaultPitch) <= Tolerance,
                    $"317 マーカー不在時の初期注視角が従来値と一致しません: ({absentYaw}, {absentPitch}) vs ({defaultYaw}, {defaultPitch})");
                onJudgmentLine?.Invoke($"PASS 317 視点マーカー不在時は現行定数 {WaxEnvironmentLayout.SeatedEyeWorldPosition} に一致");
                yield return null;

                // 3. 既存7マーカーのシーンへの冪等生成（created=1, existing=7）
                generatedRoot = WaxLayoutMarkers.EnsureMarkersInScene(
                    previewScene,
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out int createdAll,
                    out int existingAll,
                    recordUndo: false,
                    markSceneDirty: false);
                Require(createdAll == 8 && existingAll == 0,
                    $"317 空シーン初回生成件数が不正です: created={createdAll}, existing={existingAll}");

                Transform furnaceMarker = generatedRoot.transform.Find(WaxLayoutMarkers.FurnaceMarkerName);
                Transform viewpointMarker = generatedRoot.transform.Find(WaxLayoutMarkers.ViewpointMarkerName);
                Require(furnaceMarker != null && viewpointMarker != null,
                    "317 生成されたマーカーが見つかりません。");
                Vector3 movedFurnacePos = new(-88f, 36f, 44f);
                furnaceMarker.localPosition = movedFurnacePos;
                UnityEngine.Object.DestroyImmediate(viewpointMarker.gameObject);

                WaxLayoutMarkers.EnsureMarkersInScene(
                    previewScene,
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out int createdMissingViewpoint,
                    out int existingSeven,
                    recordUndo: false,
                    markSceneDirty: false);
                Require(createdMissingViewpoint == 1 && existingSeven == 7,
                    $"317 既存7マーカー時の再生成件数が (created=1, existing=7) ではありません: created={createdMissingViewpoint}, existing={existingSeven}");
                Require(generatedRoot.transform.Find(WaxLayoutMarkers.FurnaceMarkerName) == furnaceMarker
                    && Vector3.Distance(furnaceMarker.localPosition, movedFurnacePos) <= Tolerance,
                    "317 再生成時に既存の炉マーカーが作り直されたか上書きされました。");
                viewpointMarker = generatedRoot.transform.Find(WaxLayoutMarkers.ViewpointMarkerName);
                Require(viewpointMarker != null
                    && Vector3.Distance(viewpointMarker.localPosition, WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance,
                    $"317 追加された視点マーカーの既定位置が現行定数と一致しません: {viewpointMarker?.localPosition}");

                WaxLayoutMarkers.EnsureMarkersInScene(
                    previewScene,
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out int createdIdempotent,
                    out int existingEight,
                    recordUndo: false,
                    markSceneDirty: false);
                Require(createdIdempotent == 0 && existingEight == 8,
                    $"317 2回目再生成の冪等件数が (created=0, existing=8) ではありません: created={createdIdempotent}, existing={existingEight}");
                onJudgmentLine?.Invoke("PASS 317 既存7マーカーのシーンで created=1 / existing=7（既存保持・視点マーカーのみ既定位置に追加）");
                yield return null;

                // 4. 視点マーカーあり→目の位置一致 & Play 時非表示・復元
                parent = new GameObject("317 viewpoint marker check");
                SceneManager.MoveGameObjectToScene(parent, previewScene);
                WaxLayoutSnapshot presentDefault = WaxLayoutMarkers.ResolveFromScene(parent.transform);
                Require(presentDefault.HasViewpointMarker
                    && Vector3.Distance(presentDefault.SeatedEyePosition, WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance
                    && Vector3.Distance(WaxFirstPersonInteractions.SeatedEyeWorldPosition(presentDefault), WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance,
                    $"317 既定の視点マーカーあり時の目の位置が一致しません: {presentDefault.SeatedEyePosition}");

                Renderer viewpointRenderer = viewpointMarker.GetComponent<Renderer>();
                Require(viewpointRenderer != null && viewpointRenderer.enabled,
                    "317 視点マーカーの Renderer が取得できないか初期無効です。");
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Require(lit != null, "317 検証用シェーダーが見つかりません。");
                using (new WaxWorkbenchStage(parent.transform, lit, presentDefault, hideMarkerRenderers: true))
                {
                    Require(!viewpointRenderer.enabled,
                        "317 Play相当(hideMarkerRenderers=true)で視点マーカーが非表示になっていません。");
                }
                Require(viewpointRenderer.enabled,
                    "317 Dispose 後に視点マーカーの表示状態が復元されていません。");

                // 5. 視点マーカー移動→目が追従・ドメイン非影響・注視先追従・313回転範囲維持・FreeWalk非影響・無効化フォールバック
                for (int i = 0; i < generatedRoot.transform.childCount; i++)
                {
                    Transform child = generatedRoot.transform.GetChild(i);
                    child.gameObject.SetActive(child == viewpointMarker);
                }
                Vector3 movedEyePos = new(-80f, 240f, -220f);
                viewpointMarker.localPosition = movedEyePos;
                viewpointMarker.localScale = new Vector3(60f, 60f, 60f);

                WaxLayoutSnapshot movedLayout = WaxLayoutMarkers.ResolveFromScene(parent.transform);
                Require(movedLayout.HasViewpointMarker && movedLayout.HasAnyMarker && !movedLayout.HasAnyFunctionalMarker,
                    "317 視点マーカーのみ有効時のフラグ状態が不正です（HasAnyFunctionalMarker は false であるべき）。");
                Require(Vector3.Distance(movedLayout.SeatedEyePosition, movedEyePos) <= Tolerance
                    && Vector3.Distance(WaxFirstPersonInteractions.SeatedEyeWorldPosition(movedLayout), movedEyePos) <= Tolerance,
                    $"317 視点マーカー移動後に目の位置が追従していません: {movedLayout.SeatedEyePosition} vs {movedEyePos}");

                var (movedYaw, movedPitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles(movedLayout);
                var (expectedYaw, expectedPitch) = WaxFirstPersonInteractions.LookAtAngles(movedEyePos, movedLayout.WorkMatCenter);
                Require(Mathf.Abs(Mathf.DeltaAngle(movedYaw, expectedYaw)) <= Tolerance
                    && Mathf.Abs(movedPitch - expectedPitch) <= Tolerance,
                    $"317 視点マーカー移動後の初期注視角が作業マット中心向きと一致しません: ({movedYaw}, {movedPitch}) vs ({expectedYaw}, {expectedPitch})");

                // 313 回転範囲（ヨー ±90°・ピッチ -80°..+80°・感度 0.18）が移動後の baseYaw 基準で維持されること
                float sens = WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel;
                Require(Mathf.Abs(sens - 0.18f) <= 1e-6f,
                    $"317 マウス感度が 0.18 から変更されています: {sens}");
                var (leftYaw, minPitch) = WaxFirstPersonInteractions.StepSeatedLook(movedYaw, movedPitch, -2000f, 2000f, movedYaw);
                var (rightYaw, maxPitch) = WaxFirstPersonInteractions.StepSeatedLook(movedYaw, movedPitch, 2000f, -2000f, movedYaw);
                Require(Mathf.Abs(Mathf.DeltaAngle(movedYaw, leftYaw) - (-90f)) <= Tolerance
                    && Mathf.Abs(Mathf.DeltaAngle(movedYaw, rightYaw) - 90f) <= Tolerance
                    && Mathf.Abs(minPitch - (-80f)) <= Tolerance
                    && Mathf.Abs(maxPitch - 80f) <= Tolerance,
                    $"317 移動後の座り視点回転クランプが不正です: yaw=[{Mathf.DeltaAngle(movedYaw, leftYaw):F2}, {Mathf.DeltaAngle(movedYaw, rightYaw):F2}], pitch=[{minPitch:F2}, {maxPitch:F2}]");

                // シミュレーション範囲（ドメイン・グリッド）は非影響
                using var fluid = new WaxFluidSimulation();
                fluid.ApplyLayout(movedLayout);
                Require(Vector3.Distance(fluid.ActiveDomainMin, WaxFluidSimulation.DomainMin) <= Tolerance
                    && Vector3.Distance(fluid.ActiveDomainMax, WaxFluidSimulation.DomainMax) <= Tolerance
                    && Vector3.Distance(fluid.ActiveGridMin, WaxFluidSimulation.GridMin) <= Tolerance
                    && Vector3.Distance(fluid.ActiveGridMax, WaxFluidSimulation.GridMax) <= Tolerance,
                    "317 視点マーカーのみ有効時にシミュレーションのドメインまたはグリッドが変化しました。");

                // 作業マットマーカーも移動した場合、注視先が移動後のマット中心（机上面高さ）になること
                Transform matMarker = generatedRoot.transform.Find(WaxLayoutMarkers.WorkMatMarkerName);
                Require(matMarker != null, "317 作業マットマーカーが見つかりません。");
                matMarker.gameObject.SetActive(true);
                matMarker.localPosition = new Vector3(30f, -1f, 25f);
                WaxLayoutSnapshot movedBothLayout = WaxLayoutMarkers.ResolveFromScene(parent.transform);
                Vector3 expectedMatCenter = new(30f, WaxEnvironmentLayout.WorkSurfaceY, 25f);
                Require(Vector3.Distance(WaxFirstPersonInteractions.SeatedLookTarget(movedBothLayout), expectedMatCenter) <= Tolerance,
                    $"317 注視先が移動後の作業マット中心と一致しません: {WaxFirstPersonInteractions.SeatedLookTarget(movedBothLayout)} vs {expectedMatCenter}");
                var (bothYaw, bothPitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles(movedBothLayout);
                var (expectedBothYaw, expectedBothPitch) = WaxFirstPersonInteractions.LookAtAngles(movedEyePos, expectedMatCenter);
                Require(Mathf.Abs(Mathf.DeltaAngle(bothYaw, expectedBothYaw)) <= Tolerance
                    && Mathf.Abs(bothPitch - expectedBothPitch) <= Tolerance,
                    "317 視点・作業マット双方移動時の初期注視角が一致しません。");

                // FreeWalk の目の位置は非影響
                Vector3 freeWalkEye = WaxFirstPersonInteractions.EyeWorldPosition(WaxEnvironmentLayout.FirstPersonSpawnXZ);
                Vector3 expectedFreeWalkEye = new(
                    WaxEnvironmentLayout.FirstPersonSpawnXZ.x,
                    WaxEnvironmentLayout.FloorY + WaxEnvironmentLayout.EyeHeightFromFloorMm,
                    WaxEnvironmentLayout.FirstPersonSpawnXZ.y);
                Require(Vector3.Distance(freeWalkEye, expectedFreeWalkEye) <= Tolerance,
                    $"317 FreeWalk の目の位置が影響を受けています: {freeWalkEye} vs {expectedFreeWalkEye}");

                // 視点マーカー無効化→現行定数にフォールバック
                viewpointMarker.gameObject.SetActive(false);
                WaxLayoutSnapshot disabledViewpoint = WaxLayoutMarkers.ResolveFromScene(parent.transform);
                Require(!disabledViewpoint.HasViewpointMarker
                    && Vector3.Distance(disabledViewpoint.SeatedEyePosition, WaxEnvironmentLayout.SeatedEyeWorldPosition) <= Tolerance,
                    $"317 視点マーカー無効化時に現行定数へフォールバックしていません: {disabledViewpoint.SeatedEyePosition}");

                onJudgmentLine?.Invoke(
                    "PASS 317 視点マーカー移動追従・マット中心注視・313回転範囲維持・ドメイン非影響・FreeWalk非影響・無効化フォールバック");
            }
            finally
            {
                DestroyTemporaryMarkerRoot(generatedRoot, previewScene);
                if (parent != null)
                    UnityEngine.Object.DestroyImmediate(parent);
                if (previewScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        private static void DestroyTemporaryMarkerRoot(GameObject root, Scene expectedScene)
        {
            if (root == null || root.scene != expectedScene) return;

            var temporaryMaterials = new HashSet<Material>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                Material mat = renderer.sharedMaterial;
                if (mat != null && !EditorUtility.IsPersistent(mat))
                    temporaryMaterials.Add(mat);
            }

            UnityEngine.Object.DestroyImmediate(root);
            foreach (var mat in temporaryMaterials)
            {
                if (mat != null && !EditorUtility.IsPersistent(mat))
                    UnityEngine.Object.DestroyImmediate(mat);
            }
        }
    }
}
#endif
