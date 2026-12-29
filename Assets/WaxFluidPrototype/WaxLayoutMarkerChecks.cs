#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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

            var disabledExisting = new List<(GameObject obj, bool wasActive)>();
            try
            {
                DisableExistingMarkersInActiveScene(disabledExisting);

                CheckFallbackWhenMarkersAbsent(onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("マーカー生成・冪等性・箱フィット数値確認", 0.35f) == true)
                    yield break;
                CheckMarkerGenerationAndBoxFit(onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("機能位置（炉・型・マット中心）の追従確認", 0.7f) == true)
                    yield break;
                CheckFunctionalPositionsFollowMarkers(onJudgmentLine);
            }
            finally
            {
                for (int i = 0; i < disabledExisting.Count; i++)
                {
                    var (obj, wasActive) = disabledExisting[i];
                    if (obj != null) obj.SetActive(wasActive);
                }
            }
        }

        private static void DisableExistingMarkersInActiveScene(List<(GameObject obj, bool wasActive)> disabled)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return;

            var names = new HashSet<string> { WaxLayoutMarkers.RootObjectName };
            for (int i = 0; i < WaxLayoutMarkers.Definitions.Length; i++)
                names.Add(WaxLayoutMarkers.Definitions[i].MarkerName);

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
                DisableMatchingRecursive(roots[i].transform, names, disabled);
        }

        private static void DisableMatchingRecursive(
            Transform current, HashSet<string> names, List<(GameObject obj, bool wasActive)> disabled)
        {
            if (current == null) return;
            if (names.Contains(current.name) && current.gameObject.activeSelf)
            {
                disabled.Add((current.gameObject, true));
                current.gameObject.SetActive(false);
                return;
            }
            for (int i = 0; i < current.childCount; i++)
                DisableMatchingRecursive(current.GetChild(i), names, disabled);
        }

        private static void CheckFallbackWhenMarkersAbsent(Action<string> onJudgmentLine)
        {
            WaxLayoutSnapshot resolved = WaxLayoutMarkers.ResolveFromScene();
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

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "310 検証用シェーダーが見つかりません。");

            var parent = new GameObject("310 fallback stage check");
            try
            {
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

            onJudgmentLine?.Invoke("PASS 310 マーカー不在時に全7ステーション・ステージ・スプーン・粒子ドメインが従来定数へフォールバック");
        }

        private static void CheckMarkerGenerationAndBoxFit(Action<string> onJudgmentLine)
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

            // 2. マーカー生成の初期値・半透明・冪等性（既に存在する場合は作り直さない）
            string testRootName = WaxLayoutMarkers.RootObjectName;
            GameObject generatedRoot = null;
            var parent = new GameObject("310 box fit check");
            try
            {
                generatedRoot = WaxLayoutMarkers.EnsureMarkersInActiveScene(
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out int createdFirst,
                    out int existingFirst);
                Require(generatedRoot != null && generatedRoot.name == testRootName,
                    "310 ルートオブジェクト「レイアウトマーカー」が生成されませんでした。");
                Require(createdFirst == WaxLayoutMarkers.Definitions.Length && existingFirst == 0,
                    $"310 初回マーカー生成件数が不正です: created={createdFirst}, existing={existingFirst}");

                Transform firstFurnace = generatedRoot.transform.Find(WaxLayoutMarkers.FurnaceMarkerName);
                Require(firstFurnace != null, "310 炉マーカーが見つかりません。");
                Vector3 customMarkerPos = new(-90f, 36f, 40f);
                firstFurnace.localPosition = customMarkerPos;

                WaxLayoutMarkers.EnsureMarkersInActiveScene(
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out int createdSecond,
                    out int existingSecond);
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

                onJudgmentLine?.Invoke(
                    $"PASS 310 マーカー生成(7種・冪等)・箱フィット(拡大2.0/縮小0.5・底面接地)・炉fitScale={stage.FurnaceFitScale:F2}×DisplayScale(0.75)");
            }
            finally
            {
                if (generatedRoot != null)
                {
                    // Destroy temporary in-memory materials created with persistMaterialAsset=false.
                    foreach (var renderer in generatedRoot.GetComponentsInChildren<Renderer>(includeInactive: true))
                    {
                        if (renderer.sharedMaterial != null)
                            UnityEngine.Object.DestroyImmediate(renderer.sharedMaterial);
                    }
                    UnityEngine.Object.DestroyImmediate(generatedRoot);
                }
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static void CheckFunctionalPositionsFollowMarkers(Action<string> onJudgmentLine)
        {
            GameObject generatedRoot = null;
            var parent = new GameObject("310 functional tracking check");
            try
            {
                generatedRoot = WaxLayoutMarkers.EnsureMarkersInActiveScene(
                    persistMaterialAsset: false,
                    selectRoot: false,
                    out _,
                    out _);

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
                if (generatedRoot != null)
                {
                    foreach (var renderer in generatedRoot.GetComponentsInChildren<Renderer>(includeInactive: true))
                    {
                        if (renderer.sharedMaterial != null)
                            UnityEngine.Object.DestroyImmediate(renderer.sharedMaterial);
                    }
                    UnityEngine.Object.DestroyImmediate(generatedRoot);
                }
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }
    }
}
#endif
