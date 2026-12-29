#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxPaintSeparationChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
            => WaxFluidDemo.RunPaintSeparationChecks(onJudgmentLine, reportProgress);
    }

    public sealed partial class WaxFluidDemo
    {
        private const int PaintCheckRenderSize = 128;
        private const float PaintCheckHalfSize = 20f;
        private const int PaintCheckIsolatedLayer = 31;

        internal static IEnumerable<object> RunPaintSeparationChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("311 塗りの分離（離型前拒否・完成品所有・位置非依存・保存・展示）", 0f) == true)
                yield break;

            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(SystemInfo.supportsComputeShaders && shader != null && lit != null,
                "311 検証に必要なシェーダーを使用できません。");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            WaxStampHead generated = null;
            try
            {
                var head = WaxStampHead.LoadSnowflake(out generated);
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                foreach (var demo in InventoryCheckDemo("311 塗りの分離", shader, lit))
                {
                    demo.LoadProductState(save);
                    demo.fluid.SetStampMode(WaxStampMode.Product, head);
                    demo.PrepareFinishedPiece();

                    // 1. 離型前（押印前）は塗れない
                    var matRay = new Ray(new Vector3(0f, 40f, 0f), Vector3.down);
                    Require(!demo.CanPaintFinishedPieceOnTray
                        && !demo.TryPaintFinishedPieceWorldRay(matRay, matRay, WaxFreehandPenLayer.DefaultRadius,
                            WaxPenColor.Blue, saveState: false),
                        "311 押印前のマット上で塗りが許可されました。");

                    foreach (var step in demo.PressAndReleaseForCheck(reportProgress))
                        yield return step;

                    // 離型直後（完成品確定前）もマット上のスタンプには塗れない
                    Require(!demo.CanPaintFinishedPieceOnTray
                        && !demo.TryPaintFinishedPieceWorldRay(matRay, matRay, WaxFreehandPenLayer.DefaultRadius,
                            WaxPenColor.Blue, saveState: false),
                        "311 離型直後（完成品確定前）にマット上で塗りが許可されました。");
                    onJudgmentLine?.Invoke("PASS 311 離型前および確定前のマット上では塗れないことを確認");

                    // 2. 離型→完成品確定で塗りデータが完成品に属し、初期は無地
                    int beforeCount = demo.productState.FinishedPieces.Count;
                    Require(demo.TryFinishPiece() && demo.productState.FinishedPieces.Count == beforeCount + 1,
                        "311 完成品を確定できませんでした。");
                    WaxFinishedPiece piece = demo.productState.FinishedPieces[beforeCount];
                    Require(demo.ActiveFinishedTrayPiece == piece,
                        "311 確定した完成品が完成台ワークスペースへバインドされていません。");
                    Require(piece.PaintData != null && piece.PaintData.HasPaintSurface
                        && !piece.PaintData.HasStrokes && !piece.HasPaintStrokes
                        && piece.PaintData.LayerPixelsDeflateBase64 == null
                        && piece.PenColor == null,
                        "311 完成品確定直後の塗りデータが完成品所有・無地になっていません。");
                    Color32[,] initialMap = WaxFinishedPiece.RestorePenMap(piece.PenMapBase64);
                    Require(initialMap != null, "311 初期 PenMapBase64 が復元できません。");
                    foreach (Color32 cell in initialMap)
                        Require(cell.a == 0, "311 完成品確定直後の PenMap に画素が残っています。");
                    // 確定後の作業マット中心にワールドレイを当てても塗れない
                    Require(!demo.TryPaintFinishedPieceWorldRay(matRay, matRay, WaxFreehandPenLayer.DefaultRadius,
                        WaxPenColor.Blue, saveState: false),
                        "311 完成品確定後に作業マット上のレイで塗れてしまいました。");
                    onJudgmentLine?.Invoke("PASS 311 離型・確定で塗りデータが完成品所有（初期無地）となり作業マットへのレイは無効");

                    // 3. 完成台位置を変えても（マーカー移動相当）同じローカル座標に同じ塗り結果になる
                    if (reportProgress?.Invoke("311 完成台マーカー移動時の位置非依存性を検証中", 0.55f) == true)
                        yield break;

                    WaxLayoutSnapshot layoutA = WaxLayoutSnapshot.Default;
                    WaxLayoutSnapshot layoutB = CreateShiftedFinishedTrayLayout(new Vector3(-45f, 3f, 62f), new Vector3(84f, 5f, 50f));
                    Vector3 posA = WaxWorkbenchStage.FinishedTrayPiecePlacementPosition(layoutA);
                    Vector3 posB = WaxWorkbenchStage.FinishedTrayPiecePlacementPosition(layoutB);
                    Require(Vector3.Distance(posA, posB) > 100f, "311 比較用の完成台位置が十分に離れていません。");

                    Vector2 rimLocal = FindPaintableRimPoint(demo.finishedPieceWorkspace.SurfacePicker);
                    Vector3 slantDir = new Vector3(0.25f, -1f, -0.15f).normalized;

                    // レイアウト A で塗布（溝 + ふち）
                    demo.ApplyLayoutForCheck(layoutA);
                    Require(Vector3.Distance(demo.FinishedTrayPieceWorldPosition, posA) <= 1e-3f,
                        $"311 レイアウトAの完成台配置位置が一致しません: actual={demo.FinishedTrayPieceWorldPosition}, expected={posA}");
                    Ray grooveRayA = RayThrough(posA + new Vector3(0f, 1.5f, 0f), slantDir, 30f);
                    Ray rimRayA = RayThrough(posA + new Vector3(rimLocal.x, 1.5f, rimLocal.y), slantDir, 30f);
                    Require(demo.TryPaintFinishedPieceWorldRay(grooveRayA, grooveRayA, WaxFreehandPenLayer.DefaultRadius,
                        WaxPenColor.Blue, saveState: false), "311 レイアウトAの溝に塗れません。");
                    Require(demo.TryPaintFinishedPieceWorldRay(rimRayA, rimRayA, 0.8f,
                        WaxPenColor.Gold, saveState: false), "311 レイアウトAのふちに塗れません。");
                    byte[] pixelsA = piece.PaintData.RestoreLayerPixels();
                    string penMapA = piece.PenMapBase64;
                    WaxPenColor? penColorA = piece.PenColor;
                    Require(pixelsA != null && pixelsA.Length > 0 && piece.HasPaintStrokes,
                        "311 レイアウトAの塗布ピクセルが記録されていません。");

                    // 消去してレイアウト B へ移動し、同じローカル座標を狙うワールドレイで再塗布
                    Require(demo.TryClearFinishedPiecePaint(saveState: false) && !piece.HasPaintStrokes,
                        "311 塗り消去が失敗しました。");
                    demo.ApplyLayoutForCheck(layoutB);
                    Require(Vector3.Distance(demo.FinishedTrayPieceWorldPosition, posB) <= 1e-3f
                        && Vector3.Distance(demo.finishedPieceWorkspace.PieceWorldPosition, posB) <= 1e-3f,
                        "311 レイアウトBへの移動後に完成品位置が追従していません。");
                    Ray grooveRayB = RayThrough(posB + new Vector3(0f, 1.5f, 0f), slantDir, 30f);
                    Ray rimRayB = RayThrough(posB + new Vector3(rimLocal.x, 1.5f, rimLocal.y), slantDir, 30f);
                    Require(demo.TryPaintFinishedPieceWorldRay(grooveRayB, grooveRayB, WaxFreehandPenLayer.DefaultRadius,
                        WaxPenColor.Blue, saveState: false), "311 レイアウトBの溝に塗れません。");
                    Require(demo.TryPaintFinishedPieceWorldRay(rimRayB, rimRayB, 0.8f,
                        WaxPenColor.Gold, saveState: false), "311 レイアウトBのふちに塗れません。");
                    byte[] pixelsB = piece.PaintData.RestoreLayerPixels();
                    Require(pixelsB != null && pixelsA.SequenceEqual(pixelsB)
                        && piece.PenMapBase64 == penMapA && piece.PenColor == penColorA,
                        "311 完成台位置の変更前後で塗り結果（512×512ピクセル/PenMap/PenColor）が一致しません。");
                    onJudgmentLine?.Invoke("PASS 311 完成台位置を変えても同一ローカル座標へビット完全一致の塗り結果を記録");

                    // 4. 保存・読込で塗りが一致し、展示移動後も保持される
                    save.Save(demo.productState);
                    string savedMask = piece.PaintData.PaintMaskDeflateBase64;
                    string savedHeights = piece.PaintData.LocalHeightsDeflateBase64;
                    string savedLayer = piece.PaintData.LayerPixelsDeflateBase64;

                    WaxProductState reloaded = save.Load();
                    WaxFinishedPiece loadedPiece = reloaded.FindPiece(piece.PieceId);
                    Require(loadedPiece != null && loadedPiece.PaintData != null
                        && loadedPiece.HasPaintStrokes
                        && loadedPiece.PaintData.PaintMaskDeflateBase64 == savedMask
                        && loadedPiece.PaintData.LocalHeightsDeflateBase64 == savedHeights
                        && loadedPiece.PaintData.LayerPixelsDeflateBase64 == savedLayer
                        && loadedPiece.PenMapBase64 == penMapA
                        && loadedPiece.PenColor == penColorA
                        && loadedPiece.PaintData.RestoreLayerPixels().SequenceEqual(pixelsB),
                        "311 保存・読込後の塗りデータが一致しません。");

                    long displayTx = demo.productState.NextTransactionId++;
                    Require(WaxDisplay.TryDisplay(demo.productState, demo.productTransactions, displayTx, piece.PieceId),
                        "311 完成品を展示へ移動できません。");
                    demo.SyncFinishedPieceWorkspace();
                    Require(!demo.CanPaintFinishedPieceOnTray, "311 展示中の完成品で完成台ペンゲートが開いています。");
                    WaxFinishedPiece displayedLoaded = save.Load().FindPiece(piece.PieceId);
                    Require(displayedLoaded != null && displayedLoaded.Location == WaxPieceLocation.Displayed
                        && displayedLoaded.HasPaintStrokes
                        && displayedLoaded.PaintData.LayerPixelsDeflateBase64 == savedLayer
                        && displayedLoaded.PenMapBase64 == penMapA
                        && displayedLoaded.PenColor == penColorA,
                        "311 展示移動後の保存・読込で塗りが保持されていません。");

                    long undisplayTx = demo.productState.NextTransactionId++;
                    Require(WaxDisplay.TryUndisplay(demo.productState, demo.productTransactions, undisplayTx, piece.PieceId),
                        "311 完成品を手元へ戻せません。");
                    demo.SyncFinishedPieceWorkspace(piece.PieceId);
                    Require(demo.CanPaintFinishedPieceOnTray
                        && demo.finishedPieceWorkspace.PenLayer.CopyRawPixels().SequenceEqual(pixelsB),
                        "311 展示から戻した後の塗りデータ復元が一致しません。");
                    Require(demo.TryPaintFinishedPieceLocal(Vector2.zero, Vector2.zero, 0.8f,
                        WaxPenColor.Ivory, saveState: true),
                        "311 展示から戻した後に重ね塗りできません。");
                    onJudgmentLine?.Invoke("PASS 311 保存・読込一致、展示移動後の保持、展示戻り後の重ね塗りを検証");

                    // 5. 現在位置での描画合成の位置非依存確認（URP SingleCameraRequest）
                    if (reportProgress?.Invoke("311 描画合成の位置非依存性を検証中", 0.85f) == true)
                        yield break;
                    CheckRenderPositionIndependence(piece, demo.finishedPieceWorkspace.SurfacePicker,
                        demo.finishedPieceWorkspace.PenLayer, posA, posB);
                    onJudgmentLine?.Invoke("PASS 311 完成品プレゼンターを別ワールド座標へ移しても描画合成結果が一致");
                }
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
                Directory.Delete(directory, true);
            }
        }

        private static WaxLayoutSnapshot CreateShiftedFinishedTrayLayout(Vector3 bottomCenter, Vector3 size)
        {
            var defs = WaxLayoutMarkers.Definitions;
            var placements = new WaxLayoutStationPlacement[defs.Length];
            for (int i = 0; i < defs.Length; i++)
            {
                var def = defs[i];
                if (def.Station == WaxLayoutStation.FinishedTray)
                {
                    var box = new WaxLayoutMarkerBox(bottomCenter + Vector3.up * (size.y * 0.5f), size);
                    placements[i] = new WaxLayoutStationPlacement(hasMarker: true, box, bottomCenter);
                }
                else
                {
                    var box = new WaxLayoutMarkerBox(def.DefaultCenter, def.DefaultSize);
                    placements[i] = new WaxLayoutStationPlacement(hasMarker: false, box, def.DefaultBasePosition);
                }
            }
            return new WaxLayoutSnapshot(placements, Array.Empty<Renderer>());
        }

        private static Ray RayThrough(Vector3 targetPoint, Vector3 direction, float backDistance)
            => new(targetPoint - direction * backDistance, direction);

        private static Vector2 FindPaintableRimPoint(WaxFreehandSurfacePicker picker)
        {
            for (float r = WaxFluidSimulation.StampRadius; r <= WaxFreehandPenLayer.HalfExtent - 1f; r += 0.25f)
            {
                for (int deg = 0; deg < 360; deg += 15)
                {
                    float rad = deg * Mathf.Deg2Rad;
                    var candidate = new Vector2(Mathf.Cos(rad) * r, Mathf.Sin(rad) * r);
                    if (picker.CanPaintAtLocal(candidate) && !picker.TrySnapToGrooveLocal(candidate, 0.8f, out _))
                        return candidate;
                }
            }
            throw new InvalidOperationException("311 塗布可能なふちの座標が見つかりません。");
        }

        private static void CheckRenderPositionIndependence(WaxFinishedPiece piece,
            WaxFreehandSurfacePicker picker, WaxFreehandPenLayer penLayer, Vector3 posA, Vector3 posB)
        {
            if (!SystemInfo.supportsAsyncGPUReadback
                || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
                return;

            var cameraObject = new GameObject("311 位置非依存描画検証", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(PaintCheckRenderSize, PaintCheckRenderSize, 24,
                RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            using var presenter = new WaxFinishedPiecePresenter(null);
            presenter.PieceObject.hideFlags = HideFlags.HideAndDontSave;
            presenter.PieceObject.layer = PaintCheckIsolatedLayer;
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = PaintCheckHalfSize;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 100f;
                camera.cullingMask = 1 << PaintCheckIsolatedLayer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.GetUniversalAdditionalCameraData();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "311 URP 検証カメラを描画できません。");

                presenter.RebuildMesh(piece, picker);
                presenter.SyncPaintTexture(penLayer);
                presenter.SetVisible(true);

                presenter.SetWorldPosition(posA);
                camera.transform.SetPositionAndRotation(posA + new Vector3(0f, 40f, 0f), Quaternion.Euler(90f, 0f, 0f));
                RenderPipeline.SubmitRenderRequest(camera, request);
                Vector4[] imgA = ReadCheckPixels(target);

                presenter.SetWorldPosition(posB);
                camera.transform.SetPositionAndRotation(posB + new Vector3(0f, 40f, 0f), Quaternion.Euler(90f, 0f, 0f));
                RenderPipeline.SubmitRenderRequest(camera, request);
                Vector4[] imgB = ReadCheckPixels(target);

                int nonEmpty = 0;
                for (int i = 0; i < imgA.Length; i++)
                {
                    if (imgA[i].w > 0.5f) nonEmpty++;
                    Vector4 diff = imgA[i] - imgB[i];
                    Require(Mathf.Abs(diff.x) < 0.005f && Mathf.Abs(diff.y) < 0.005f
                        && Mathf.Abs(diff.z) < 0.005f && Mathf.Abs(diff.w) < 0.005f,
                        "311 ワールド配置位置の違いで完成品の描画結果が変化しました。");
                }
                Require(nonEmpty > 200, $"311 完成品の描画ピクセルが不足しています: {nonEmpty}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static Vector4[] ReadCheckPixels(RenderTexture texture)
        {
            var readback = AsyncGPUReadback.Request(texture);
            readback.WaitForCompletion();
            Require(!readback.hasError, "311 描画結果を GPU から読み取れません。");
            return readback.GetData<Vector4>().ToArray();
        }
    }
}
#endif
