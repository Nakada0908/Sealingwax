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
        internal static IEnumerable<object> RunFurnaceSnapAndBeadSeatingChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("粒の縁とボウルの斜面の交差", 0f) == true) yield break;
            CheckBeadEdgeContact();
            onJudgmentLine?.Invoke("PASS 390 頂点間で交差する粒の縁と斜面の接地");

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "390 Compute Shader と GPU インスタンシングが必要です。");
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
                Require(demo != null, "390 Atelier に WaxFluidDemo が見つかりません。");
                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName)),
                    initializeNewGame: true);
                Require(demo.TryPlayUiLoadLotOneBeadAt(1, new Vector2(8f, 2f)), "390 斜面への投入失敗");
                var stage = demo.meltingStage;
                var loading = stage.BeadModels.Loading;
                while (!loading.IsCompleted) yield return null;
                Require(stage.BeadModels.Get(WaxShopCatalog.ShapeId).Mesh != null, "390 八角形マスターの読み込み失敗");

                int checkedSpoons = 0;
                foreach (var spoon in WaxSpoonModelCatalog.All)
                {
                    if (reportProgress?.Invoke($"粒の接地 {spoon.Id}",
                        0.2f + 0.6f * checkedSpoons / WaxSpoonModelCatalog.All.Count) == true) yield break;
                    demo.productState.EquippedSpoonId = spoon.Id;
                    stage.ApplySpoonModel(spoon);
                    demo.SyncSpoonLoadingOverlay();
                    var overlay = demo.SpoonLoadingOverlay;
                    Mesh mesh = stage.BeadMesh(0);
                    Require(stage.DisplayedSpoonId == spoon.Id && stage.BeadActive(0)
                        && mesh == stage.BeadModels.Get(WaxShopCatalog.ShapeId).Mesh
                        && overlay.DisplayedBeadCount == 1 && overlay.DisplayedBeadMesh(0) == mesh,
                        $"390 {spoon.Id} のスプーンまたは粒マスターが表示されていません。");
                    float worldGap = CheckBeadGap(stage.BowlSurface, mesh, stage.BeadTransform(0), spoon.Id);
                    float overlayGap = CheckBeadGap(stage.BowlSurface, mesh, overlay.DisplayedBeadTransform(0), spoon.Id);
                    onJudgmentLine?.Invoke($"PASS 390 {spoon.Id} 斜面の最小間隔 実スプーン {worldGap:F3} mm、投入表示 {overlayGap:F3} mm");
                    checkedSpoons++;
                    yield return null;
                }

                if (reportProgress?.Invoke("炉への即時移行と加熱中カメラ", 0.9f) == true) yield break;
                demo.playCanvasUi.LoadProceedToMeltButton.onClick.Invoke();
                var motion = demo.spoonStationMotion;
                var button = demo.playCanvasUi.MeltMoveToFurnaceButton;
                Require(demo.workFlow.CurrentStep == WaxWorkStep.Melt && motion.Station == WaxSpoonStation.Work
                    && !motion.IsMoving && !demo.beadMelting.Heating && button.interactable,
                    "390 炉へ移動する前の状態が不正です。");
                button.onClick.Invoke();

                // Advance、Update、カメラの時間経過を挟まずにクリック直後を検証する。
                Require(motion.Station == WaxSpoonStation.Furnace && !motion.IsMoving && motion.CanHeat
                    && motion.Offset == motion.FurnaceOffset && demo.SpoonOverFurnace
                    && demo.beadMelting.Heating && !button.interactable && !stage.StirrerVisible,
                    "390 クリック直後に炉上の加熱状態になっていません。");
                var workbench = demo.workbenchStage;
                Vector3 origin = demo.fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.zero) - workbench.FurnaceLocalPosition;
                float overlap = stage.BowlSurface.MaximumOverlap(workbench.FurnaceSurface, origin.y);
                Require(Mathf.Abs(origin.x) < 0.001f && Mathf.Abs(origin.z) < 0.001f
                    && float.IsFinite(overlap) && overlap <= 0.001f, $"390 炉との着座位置が不正です。原点 {origin}、重なり {overlap} mm");
                var closeup = demo.ComputeStepCameraStop(WaxStepCameraStopId.Melt, useHeatingCloseup: true);
                Require(demo.IsHeatingCloseupCameraActive && !demo.SpoonLoadingOverlay.IsVisible
                    && Vector3.Distance(demo.stepCamera.TargetStopSnapshot.Position, closeup.Position) < 0.001f
                    && Mathf.Abs(demo.stepCamera.TargetStopSnapshot.BasePitchDegrees - closeup.BasePitchDegrees) < 0.001f,
                    "390 加熱中の近接カメラが遷移先に選ばれていません。");
                onJudgmentLine?.Invoke("PASS 390 クリック直後の炉着座・自動加熱・近接カメラ選択");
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

        private static float CheckBeadGap(WaxSpoonSurface surface, Mesh mesh, Transform bead, string spoonId)
        {
            Vector3[] points = mesh.vertices;
            for (int i = 0; i < points.Length; i++)
                points[i] = bead.localPosition + bead.localRotation * Vector3.Scale(points[i], bead.localScale);

            float minimum = float.PositiveInfinity;
            foreach (Vector3 point in points)
                minimum = Mathf.Min(minimum, point.y - surface.TopAt(point.x, point.z));
            int[] triangles = mesh.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = points[triangles[i]];
                Vector3 b = points[triangles[i + 1]];
                Vector3 c = points[triangles[i + 2]];
                Vector3 middle = (a + b + c) / 3f;
                minimum = Mathf.Min(minimum, middle.y - surface.TopAt(middle.x, middle.z));
                Vector3 ab = (a + b) * 0.5f;
                Vector3 bc = (b + c) * 0.5f;
                Vector3 ca = (c + a) * 0.5f;
                minimum = Mathf.Min(minimum, ab.y - surface.TopAt(ab.x, ab.z));
                minimum = Mathf.Min(minimum, bc.y - surface.TopAt(bc.x, bc.z));
                minimum = Mathf.Min(minimum, ca.y - surface.TopAt(ca.x, ca.z));
            }
            Require(float.IsFinite(minimum) && minimum >= -0.001f && minimum < 0.15f,
                $"390 {spoonId} の接地間隔が不正です（{minimum} mm）。");
            return minimum;
        }

        private static void CheckBeadEdgeContact()
        {
            // 粒の3頂点は低い面にあり、斜面の稜線が粒の辺の途中だけを横切る。
            var host = new GameObject("390 接地検証", typeof(MeshFilter));
            var bowl = new Mesh();
            var bead = new Mesh();
            try
            {
                bowl.vertices = new Vector3[]
                {
                    new(-3f, 0f, -3f), new(0f, 1f, -3f), new(3f, 0f, -3f),
                    new(-3f, 0f, 3f), new(0f, 1f, 3f), new(3f, 0f, 3f)
                };
                bowl.triangles = new[] { 0, 3, 1, 1, 3, 4, 1, 4, 2, 2, 4, 5 };
                host.GetComponent<MeshFilter>().sharedMesh = bowl;
                bead.vertices = new Vector3[] { new(-0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, 0.5f) };
                bead.triangles = new[] { 0, 1, 2 };
                var surface = WaxSpoonSurface.Measure(host.transform, host);
                var seating = new WaxBeadSeating(host.transform, host, surface);
                float height = seating.CenterHeight(bead, Vector2.zero, new Vector3(4f, 2f, 4f), Quaternion.identity);
                Require(height >= 2f && height < 2.05f, $"390 斜面の稜線に対する接地高度が不正です（{height} mm）。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(bowl);
                UnityEngine.Object.DestroyImmediate(bead);
            }
        }
    }
}
#endif
