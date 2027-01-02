#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GLTFast;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;
using static Sealingwax.Prototype.WaxRoomLayout;

namespace Sealingwax.Prototype
{
    // 項目380：部屋の組み立てとシーン再構成（売り場／工房／ショップ）の検証。
    internal static class WaxRoomsScenesChecks
    {
        private const float ScaleTolerance = 1e-3f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("380 RoomProps GLB実在・カタログ非混入確認", 0f) == true) yield break;
            CheckRoomAssetsAndCatalogIsolation(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("380 売り場シーン・完成品陳列・499内装とフォールバック", 0.2f) == true) yield break;
            foreach (var step in CheckSalesFloorSceneAndDisplay(onJudgmentLine)) yield return step;
            yield return null;

            if (reportProgress?.Invoke("380 工房の壁パーツキット組立・非引き伸ばし・フォールバック", 0.5f) == true) yield break;
            foreach (var step in CheckWorkshopRoomKit(onJudgmentLine)) yield return step;
            yield return null;

            if (reportProgress?.Invoke("380 ドア＋F遷移・自動立ち上がり・工房表記", 0.7f) == true) yield break;
            foreach (var step in WaxFluidDemo.RunRoomsScenesChecks(onJudgmentLine, reportProgress)) yield return step;
            CheckWorkshopDisplayLabels(onJudgmentLine);
        }

        private static void CheckRoomAssetsAndCatalogIsolation(Action<string> onJudgmentLine)
        {
            string[] expectedKeys =
            {
                WaxRoomKitModels.ShopInterior499Key,
                WaxRoomKitModels.WallPlain528Key,
                WaxRoomKitModels.WallWindow529Key,
                WaxRoomKitModels.DoorUnit530Key,
                WaxRoomKitModels.TimberPost531Key,
                WaxRoomKitModels.TimberBeam532Key,
                WaxRoomKitModels.FloorPanel533Key,
                WaxRoomKitModels.CeilingPanel534Key,
            };

            for (int i = 0; i < expectedKeys.Length; i++)
            {
                string key = expectedKeys[i];
                string filePath = WaxRoomKitModels.FilePath(key);
                Require(WaxRoomKitModels.HasModelFile(key)
                    && !string.IsNullOrEmpty(filePath)
                    && File.Exists(filePath)
                    && new FileInfo(filePath).Length > 0,
                    $"380 部屋パーツ GLB ({key}) が StreamingAssets/RoomProps に存在しないか空です: {filePath}");
            }

            var catalog = WaxModelCatalog.All;
            var pool = WaxModelCatalog.DisplayPool;
            Require(catalog.Count == 495 && pool.Count == 495,
                $"380 カタログ件数が495から変化しています: catalog={catalog.Count}, pool={pool.Count}");

            var excludedNumbers = new HashSet<int> { 499, 528, 529, 530, 531, 532, 533, 534 };
            Require(catalog.All(entry => !excludedNumbers.Contains(entry.Number)
                    && (entry.Glb == null || !entry.Glb.StartsWith("RoomProps/", StringComparison.OrdinalIgnoreCase))),
                "380 部屋パーツ GLB（499 / 528〜534 / RoomProps/）がモデルカタログに混入しています。");

            onJudgmentLine?.Invoke("PASS 380 499・528〜534 の全8GLBが StreamingAssets/RoomProps に実在しカタログ495件へ非混入");
        }

        private static IEnumerable<object> CheckSalesFloorSceneAndDisplay(Action<string> onJudgmentLine)
        {
            SceneAsset salesAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(SalesFloorScenePath);
            Require(salesAsset != null, $"380 売り場シーンアセットが見つかりません: {SalesFloorScenePath}");

            EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
            Require(scenes != null && scenes.Length >= 3,
                "380 EditorBuildSettings のシーン登録件数が不足しています。");
            Require(scenes[0].enabled && string.Equals(scenes[0].path, SalesFloorScenePath, StringComparison.OrdinalIgnoreCase),
                $"380 EditorBuildSettings の先頭（index 0）が有効な {SalesFloorScenePath} ではありません: {scenes[0].path}");
            Require(scenes.Count(s => string.Equals(s.path, SalesFloorScenePath, StringComparison.OrdinalIgnoreCase)) == 1,
                $"380 {SalesFloorScenePath} が EditorBuildSettings に重複登録されています。");
            Require(scenes.Any(s => s.enabled && string.Equals(s.path, WorkshopScenePath, StringComparison.OrdinalIgnoreCase)),
                $"380 {WorkshopScenePath} が EditorBuildSettings に有効登録されていません。");
            Require(scenes.Any(s => s.enabled && string.Equals(s.path, WaxShopSceneBuilder.ScenePath, StringComparison.OrdinalIgnoreCase)),
                $"380 {WaxShopSceneBuilder.ScenePath} が EditorBuildSettings に有効登録されていません。");

            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            Scene scene = default;
            try
            {
                scene = EditorSceneManager.OpenPreviewScene(SalesFloorScenePath);
                Require(scene.IsValid() && scene.isLoaded, $"380 売り場シーンを開けませんでした: {SalesFloorScenePath}");

                GameObject root = scene.GetRootGameObjects().SingleOrDefault(go => go.name == SalesFloorSceneName);
                Require(root != null, $"380 ルート「{SalesFloorSceneName}」が見つかりません。");
                var controller = root.GetComponent<WaxSalesFloorController>();
                Require(controller != null && root.GetComponentInChildren<Camera>(true) != null,
                    "380 売り場シーンに WaxSalesFloorController または Camera がありません。");

                // 1. 完成品 0 件
                var emptySave = new WaxProductSave(Path.Combine(tempDir, "sales-empty.json"));
                controller.InitializeForTest(emptySave);
                Require(controller.DisplayedPieceCount == 0,
                    $"380 完成品 0 件の保存データで陳列数が 0 ではありません: {controller.DisplayedPieceCount}");

                // 2. 完成品複数件（Displayed 優先・Hand も陳列）
                var filledSave = new WaxProductSave(Path.Combine(tempDir, "sales-filled.json"));
                var filledState = new WaxProductState
                {
                    FinishedPieces =
                    {
                        new WaxFinishedPiece
                        {
                            PieceId = 1, HeadId = "default", SizeMm = 25f,
                            ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                            ParticleCount = 5000, Location = WaxPieceLocation.Hand, CreatedSeq = 1,
                        },
                        new WaxFinishedPiece
                        {
                            PieceId = 2, HeadId = "default", SizeMm = 25f,
                            ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 5000),
                            ParticleCount = 5000, Location = WaxPieceLocation.Displayed, CreatedSeq = 2,
                        },
                    },
                    NextPieceId = 3, NextTransactionId = 3,
                };
                filledSave.Save(filledState);
                controller.InitializeForTest(filledSave);
                Require(controller.DisplayedPieceCount == 2
                    && controller.DisplayedPieceIds[0] == 2
                    && controller.DisplayedPieceIds[1] == 1,
                    $"380 売り場の完成品陳列順・件数が不正です: count={controller.DisplayedPieceCount}");

                // 3. ドア＋F遷移（遠方拒否→近接で保存＆立ち開始マーク＆Atelier遷移）
                Require(WaxRoomTransitions.ResolveDoorDestination(SalesFloorSceneName) == WorkshopSceneName
                    && WaxRoomTransitions.ResolveDoorDestination(WorkshopSceneName) == SalesFloorSceneName,
                    "380 ResolveDoorDestination の相互対応が不正です。");

                string loadedScene = null;
                controller.SetPlayerPositionForTest(SalesFloorInitialSpawnXZ);
                Require(!controller.IsNearDoorToWorkshop && !controller.TryHandleDoorKey(name => loadedScene = name) && loadedScene == null,
                    "380 ドアから離れた位置で売り場→工房遷移が許可されました。");

                controller.SetPlayerPositionForTest(SalesFloorFromWorkshopSpawnXZ);
                Require(controller.IsNearDoorToWorkshop
                    && controller.CurrentDoorPromptText.Contains(WorkshopDisplayName)
                    && controller.CurrentDoorPromptText.Contains("F"),
                    $"380 ドア近接時の判定またはプロンプトが不正です: '{controller.CurrentDoorPromptText}'");
                Require(controller.TryHandleDoorKey(name => loadedScene = name)
                    && loadedScene == WorkshopSceneName,
                    $"380 売り場ドア＋F遷移先が {WorkshopSceneName} ではありません: {loadedScene}");
                Require(WaxRoomTransitions.ConsumeEnterWorkshopStanding(),
                    "380 売り場→工房遷移後に立ち開始フラグが立っていません。");

                // 4. 499 内装＋天井補完の非同期ロードと失敗時フォールバック・復帰
                Task<bool> loadTask = controller.ApplyRoomModelAsync();
                while (!loadTask.IsCompleted) yield return null;
                Require(loadTask.GetAwaiter().GetResult()
                    && controller.HasLoadedRoomModel
                    && !controller.ShowsFallbackRoom,
                    "380 売り場の499内装＋天井補完の読み込みに失敗しました。");
                Transform salesModelRoot = controller.RoomModelHost.Find(SalesFloorModelRootName);
                Require(WaxRoomKitModels.FindDoorNode(salesModelRoot) != null,
                    "380 売り場の499内装内に Door ノードが見つかりません。");

                Func<string, Task<GltfImport>> failingLoader = _ => Task.FromResult<GltfImport>(null);
                Task<bool> failTask = controller.ApplyRoomModelAsync(default, failingLoader);
                while (!failTask.IsCompleted) yield return null;
                Require(!failTask.GetAwaiter().GetResult()
                    && !controller.HasLoadedRoomModel
                    && controller.ShowsFallbackRoom,
                    "380 売り場の読み込み失敗時に仮部屋フォールバックへ切り替わりませんでした。");

                Task<bool> recoverTask = controller.ApplyRoomModelAsync();
                while (!recoverTask.IsCompleted) yield return null;
                Require(recoverTask.GetAwaiter().GetResult()
                    && controller.HasLoadedRoomModel
                    && !controller.ShowsFallbackRoom,
                    "380 売り場の通常ロード復帰に失敗しました。");

                onJudgmentLine?.Invoke("PASS 380 売り場シーン(index 0)・完成品陳列(Displayed優先)・499内装/Doorノード・フォールバック復帰・ドアF遷移");
            }
            finally
            {
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static IEnumerable<object> CheckWorkshopRoomKit(Action<string> onJudgmentLine)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "380 検証用シェーダーが見つかりません。");
            var host = new GameObject("380 workshop kit check");
            try
            {
                using var stage = new WaxWorkbenchStage(host.transform, lit, WaxLayoutSnapshot.Default, hideMarkerRenderers: false);
                Require(stage.ShowsPlainRoomFallback && !stage.HasLoadedRoomKit,
                    "380 初期状態でプレーンな部屋フォールバックになっていません。");

                Task<bool> loadTask = stage.ApplyRoomKitAsync();
                while (!loadTask.IsCompleted) yield return null;
                Require(loadTask.GetAwaiter().GetResult()
                    && stage.HasLoadedRoomKit
                    && !stage.ShowsPlainRoomFallback,
                    "380 工房壁パーツキット(528〜534)の読み込みに失敗しました。");
                Require(Mathf.Abs(stage.FloorWorldY - WaxEnvironmentLayout.FloorY) <= ScaleTolerance,
                    $"380 工房の床基準Yが変化しています: {stage.FloorWorldY} vs {WaxEnvironmentLayout.FloorY}");

                Transform kitRoot = stage.RoomModelHost.Find(WorkshopRoomModelRootName);
                Require(kitRoot != null && WaxRoomKitModels.FindDoorNode(kitRoot) != null,
                    "380 工房壁パーツキット内に Door ノードが見つかりません。");

                Vector3 expectedUnitScale = Vector3.one * WaxFurnaceModelCatalog.ModelScale;
                RequireWallScales("Wall_N_", WorkshopNorthWallPanels, kitRoot, expectedUnitScale);
                RequireWallScales("Wall_S_", WorkshopSouthWallPanels, kitRoot, expectedUnitScale);
                RequireWallScales("Wall_W_", WorkshopWestWallPanels, kitRoot, expectedUnitScale);
                RequireWallScales("Wall_E_", WorkshopEastWallPanels, kitRoot, expectedUnitScale);

                Func<string, Task<GltfImport>> failingLoader = _ => Task.FromResult<GltfImport>(null);
                Task<bool> failTask = stage.ApplyRoomKitAsync(default, failingLoader);
                while (!failTask.IsCompleted) yield return null;
                Require(!failTask.GetAwaiter().GetResult()
                    && !stage.HasLoadedRoomKit
                    && stage.ShowsPlainRoomFallback,
                    "380 工房キット失敗時にプレーンな部屋フォールバックへ切り替わりませんでした。");

                Task<bool> recoverTask = stage.ApplyRoomKitAsync();
                while (!recoverTask.IsCompleted) yield return null;
                Require(recoverTask.GetAwaiter().GetResult()
                    && stage.HasLoadedRoomKit
                    && !stage.ShowsPlainRoomFallback,
                    "380 工房キットの再読み込み復帰に失敗しました。");

                onJudgmentLine?.Invoke("PASS 380 工房壁パーツキット(528〜534)・Doorノード・窓/ドア非引き伸ばし(1000等倍)・床基準維持・フォールバック復帰");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static void RequireWallScales(string prefix, WaxWallPanelKind[] layout, Transform kitRoot, Vector3 expectedScale)
        {
            for (int i = 0; i < layout.Length; i++)
            {
                Transform part = kitRoot.Find(prefix + i);
                Require(part != null, $"380 工房壁パーツ {prefix}{i} がありません。");
                if (layout[i] == WaxWallPanelKind.Window || layout[i] == WaxWallPanelKind.Door)
                {
                    Require(Vector3.Distance(part.localScale, expectedScale) <= ScaleTolerance,
                        $"380 窓/ドアパーツ {prefix}{i} ({layout[i]}) が引き伸ばされています: {part.localScale} vs {expectedScale}");
                }
            }
        }

        private static void CheckWorkshopDisplayLabels(Action<string> onJudgmentLine)
        {
            Require(WorkshopDisplayName == "工房"
                && DisplayNameForScene(WorkshopSceneName) == "工房"
                && WaxOperationGuide.ShopReturnToWorkshopButtonLabel == "工房に戻る"
                && !WorkshopDisplayName.Contains("アトリエ")
                && !WaxOperationGuide.ShopReturnToWorkshopButtonLabel.Contains("アトリエ"),
                "380 プレイヤー向け表記が「工房」に統一されていません。");

            string shopControllerPath = Path.Combine(Application.dataPath, "WaxFluidPrototype/WaxShopController.cs");
            Require(File.Exists(shopControllerPath), "380 WaxShopController.cs が見つかりません。");
            string shopSource = File.ReadAllText(shopControllerPath);
            Require(!shopSource.Contains("アトリエに戻る"),
                "380 WaxShopController.cs に旧表記「アトリエに戻る」が残っています。");

            onJudgmentLine?.Invoke("PASS 380 「工房」表記統一（表示名・ショップ戻りボタン・旧表記「アトリエに戻る」撤去）");
        }
    }

    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunRoomsScenesChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            Require(ShouldAutoStandAfterFinishPiece(WaxPlayMode.FirstPersonPlay, WaxFirstPersonCameraMode.Seated, "Atelier"),
                "380 工房実プレイ座り時で自動立ち上がりが有効になっていません。");
            Require(!ShouldAutoStandAfterFinishPiece(WaxPlayMode.FirstPersonPlay, WaxFirstPersonCameraMode.FreeWalk, "Atelier"),
                "380 既に立ち状態なのに自動立ち上がり対象と判定されています。");
            Require(!ShouldAutoStandAfterFinishPiece(WaxPlayMode.FirstPersonPlay, WaxFirstPersonCameraMode.Seated, WaxPlayCanvasUi.TrialSceneName)
                && !ShouldAutoStandAfterFinishPiece(WaxPlayMode.PressTrial, WaxFirstPersonCameraMode.Seated, "Atelier"),
                "380 試作シーンまたは試験モードで自動立ち上がりが有効になっています。");

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "380 Compute Shader と GPU インスタンシングが必要です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            Scene atelierScene = default;
            WaxFluidDemo demo = null;
            try
            {
                WaxRoomTransitions.MarkEnterWorkshopStanding();
                atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                demo = FindDemoInScene(atelierScene);
                Require(demo != null, "380 Atelier シーンに WaxFluidDemo が見つかりません。");
                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName)));

                // 1. 売り場ドア経由で工房に入った直後はドア前で立ち状態
                Require(demo.playMode.IsFreeWalkFirstPerson
                    && Vector2.Distance(demo.firstPersonPosition, WaxRoomLayout.WorkshopDoorSpawnXZ) <= 1f
                    && WaxRoomLayout.IsNearWorkshopDoor(demo.firstPersonPosition)
                    && !demo.ShouldShowSpoonLoadingOverlay,
                    "380 売り場→工房のドア入室直後がドア前の立ち状態になっていません。");

                // 2. 立ち状態で机に座って作業（LoadBeads パネル表示）
                Require(demo.TrySitAtWorkshopDesk()
                    && demo.playMode.IsSeatedFirstPerson
                    && demo.stepCamera.Enabled
                    && demo.playCanvasUi.ActivePanelState == WaxAtelierGuideState.LoadBeads,
                    "380 工房の立ち状態から机へ着座できませんでした。");

                // 3. 1サイクル完了（確定）で自動的に立ち上がる
                demo.PrepareFinishedPiece();
                foreach (var step in demo.PressAndReleaseForCheck(reportProgress))
                    yield return step;
                demo.UpdateWorkFlow();
                int beforeCount = demo.productState.FinishedPieces.Count;
                Require(demo.TryFinishPiece()
                    && demo.productState.FinishedPieces.Count == beforeCount + 1
                    && demo.playMode.IsFreeWalkFirstPerson
                    && demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads
                    && !demo.ShouldShowSpoonLoadingOverlay,
                    "380 完成品確定後に工房で自動的に立ち上がっていません。");

                // 4. 再着座できること＆再度立ってドア＋Fで売り場へ戻れること
                Require(demo.TrySitAtWorkshopDesk() && demo.playMode.IsSeatedFirstPerson,
                    "380 自動立ち上がり後に机へ再着座できませんでした。");
                Require(demo.TryStandUpFromWorkshopDesk() && demo.playMode.IsFreeWalkFirstPerson,
                    "380 机から立ち上がれませんでした。");

                string loadedScene = null;
                demo.firstPersonPosition = WaxEnvironmentLayout.FirstPersonSpawnXZ;
                Require(!demo.TryHandleWorkshopDoorKey(name => loadedScene = name) && loadedScene == null,
                    "380 ドアから離れた位置で工房→売り場遷移が許可されました。");

                demo.firstPersonPosition = WaxRoomLayout.WorkshopDoorSpawnXZ;
                Require(demo.TryHandleWorkshopDoorKey(name => loadedScene = name)
                    && loadedScene == WaxRoomLayout.SalesFloorSceneName
                    && WaxRoomTransitions.ConsumeEnterSalesFloorFromWorkshop(),
                    "380 工房ドア近接＋Fで売り場へ遷移できませんでした。");

                onJudgmentLine?.Invoke("PASS 380 工房のドア入室立ち開始→着座→確定後自動立ち上がり→再着座→ドアFで売り場復帰");
            }
            finally
            {
                if (demo != null)
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                }
                if (atelierScene.IsValid()) EditorSceneManager.ClosePreviewScene(atelierScene);
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }
    }
}
#endif
