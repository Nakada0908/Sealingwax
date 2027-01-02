#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunSpoonPlacementChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("投入表示の粒と背景", 0f) == true) yield break;
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "374 Compute Shader と GPU インスタンシングが必要です。");

            var savedLock = Cursor.lockState;
            bool savedVisible = Cursor.visible;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            Scene scene = default;
            WaxFluidDemo demo = null;
            try
            {
                scene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                demo = FindDemoInScene(scene);
                Require(demo != null, "374 Atelier に WaxFluidDemo が見つかりません。");
                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName)),
                    initializeNewGame: true);
                CheckLoadingPlacement(demo, onJudgmentLine);
                yield return null;

                if (reportProgress?.Invoke("炉上の外底と支持部の間隔", 0.5f) == true) yield break;
                demo.playCanvasUi.LoadProceedToMeltButton.onClick.Invoke();
                demo.MoveSpoonTo(WaxSpoonStation.Furnace);
                WaxSpoonStationMotion motion = demo.spoonStationMotion;
                motion.Advance(WaxSpoonStationMotion.Duration);
                demo.fluid.SetSpoonPose(0f, 0f, 0f, motion.Offset);
                demo.UpdateTrialPresentation();
                Require(demo.SpoonOverFurnace && !demo.meltingStage.StirrerVisible,
                    "374 炉上で停止中の攪拌道具が表示されています。");
                ClickMeltSpatula(demo);
                demo.ApplyMeltDragInput(true, true, false, false, true, Vector2.zero, WaxFluidSimulation.StepSeconds);
                demo.ApplyMeltDragInput(false, true, false, false, true, Vector2.right, WaxFluidSimulation.StepSeconds);
                demo.Advance();
                demo.UpdateTrialPresentation();
                Require(demo.fluid.IsStirrerActive && demo.fluid.StirrerSpeedSquared > 0f
                    && demo.meltingStage.StirrerVisible, "374 攪拌中の道具が見えません。");
                demo.ApplyMeltDragInput(false, false, true, false, false, default, WaxFluidSimulation.StepSeconds);
                ClickMeltSpatula(demo);

                int pairs = 0;
                foreach (var furnace in WaxFurnaceCatalog.All)
                {
                    demo.productState.OwnedFurnaceIds.Add(furnace.FurnaceId);
                    demo.productState.EquippedFurnaceId = furnace.FurnaceId;
                    foreach (var spoon in WaxSpoonModelCatalog.All)
                    {
                        demo.meltingStage.ApplySpoonModel(spoon);
                        demo.ApplyEquippedFurnace();
                        var stage = demo.workbenchStage;
                        Require(stage.HasLoadedFurnaceModel && stage.FurnaceSurface != null,
                            $"374 炉の読み込み失敗 {furnace.FurnaceId}");
                        Vector3 origin = demo.fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.zero)
                            - stage.FurnaceLocalPosition;
                        float overlap = demo.meltingStage.BowlSurface.MaximumOverlap(stage.FurnaceSurface, origin.y);
                        Require(float.IsFinite(overlap) && overlap <= 0.001f && Mathf.Abs(origin.x) < 0.001f
                            && Mathf.Abs(origin.z) < 0.001f,
                            $"374 {furnace.FurnaceId} / {spoon.Id} 外底の重なり {overlap:F3} mm、原点 {origin}");
                        pairs++;
                    }
                    yield return null;
                }
                Require(pairs == WaxFurnaceModelCatalog.All.Count * WaxSpoonModelCatalog.All.Count,
                    $"374 炉とスプーンの組み合わせ数が不足しています（{pairs}）");
                onJudgmentLine?.Invoke($"PASS 374 炉上の攪拌棒の待機時非表示・使用時表示、全{pairs}組で炉と外底の干渉なし");
            }
            finally
            {
                if (demo != null)
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                }
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                Cursor.lockState = savedLock;
                Cursor.visible = savedVisible;
                Directory.Delete(directory, true);
            }
        }

        private static void CheckLoadingPlacement(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            var overlay = demo.SpoonLoadingOverlay;
            Require(overlay != null && overlay.IsVisible, "374 投入表示がありません。");
            var material = overlay.BackdropRenderer.sharedMaterial;
            Require(material.HasProperty("_BaseColor") && material.GetColor("_BaseColor").a == 1f,
                "374 投入表示の背景が不透明ではありません。");
            for (int i = 0; i < WaxBeadMelting.MaximumBeads; i++)
                Require(demo.playCanvasUi.ClickLoadLotCard(i < 5 ? 1 : 2), $"374 {i + 1}粒目の投入失敗");
            for (int i = 0; i < 360; i++)
                demo.meltingStage.StepBeadDrop(demo.beadMelting, WaxFluidSimulation.StepSeconds);

            foreach (var spoon in WaxSpoonModelCatalog.All)
            {
                demo.productState.EquippedSpoonId = spoon.Id;
                demo.meltingStage.ApplySpoonModel(spoon);
                demo.SyncSpoonLoadingOverlay();
                Require(overlay.DisplayedBeadCount == WaxBeadMelting.MaximumBeads, "374 拡大表示の粒数が不一致です。");
                float minimum = float.PositiveInfinity;
                for (int i = 0; i < overlay.DisplayedBeadCount; i++)
                {
                    var bead = overlay.DisplayedBeadTransform(i);
                    float gap = float.PositiveInfinity;
                    foreach (Vector3 vertex in overlay.DisplayedBeadMesh(i).vertices)
                    {
                        Vector3 point = bead.localPosition + bead.localRotation * Vector3.Scale(vertex, bead.localScale);
                        float floor = demo.meltingStage.BowlSurface.TopAt(point.x, point.z);
                        Require(float.IsFinite(floor), $"374 {spoon.Id} 粒{i + 1}がボウルの外にあります。");
                        gap = Mathf.Min(gap, point.y - floor);
                    }
                    Require(gap >= -0.001f && gap < 1f,
                        $"374 {spoon.Id} 粒{i + 1}の内面からの距離 {gap:F3} mm");
                    minimum = Mathf.Min(minimum, gap);
                }
                onJudgmentLine?.Invoke($"PASS 374 {spoon.Id} 投入背景 α=1、粒と内面の最小間隔 {minimum:F3} mm");
            }
        }
    }
}
#endif
