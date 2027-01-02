using UnityEngine;
using UnityEngine.InputSystem;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> powderRadiusText = new();
        private readonly PanelText<float> freehandPenRadiusText = new();
        private readonly PanelText<long> activeFinishedPieceText = new();

        private bool CanApplyPowderCoating => !meltingMode && !pressed && !releasing && fullPressAt >= 0f
            && stampHeight >= RaisedStampHeight && fluid.ReheatSide == 0 && fluid.CanReleaseHead
            && !ShowingCutBuffers && densityRenderer.Error == null;

        private bool CanInstantCoolPressedWaxForDebug => !meltingMode && !fluid.SpoonActive
            && fluid.Count > 0 && fullPressAt >= 0f && !blockedBySolid && !releasing
            && !ShowingCutBuffers;

        internal Vector3 FinishedTrayPieceWorldPosition => workbenchStage != null
            ? workbenchStage.FinishedTrayPieceWorldPosition
            : transform.TransformPoint(WaxWorkbenchStage.FinishedTrayPiecePlacementPosition(activeLayout));

        internal WaxFinishedPiece ActiveFinishedTrayPiece => finishedPieceWorkspace?.ActivePiece;

        private bool IsViewingFinishedTrayInRealPlay =>
            focusFinishedTray && IsAtelierRealPlayUiTarget && ShouldDrawProductionImGui && !IsBlendingScreenOpen;

        internal bool CanPaintFinishedPieceOnTray => !IsScreenOverlayOpen && !inventoryOpen
            && finishedPieceWorkspace != null && finishedPieceWorkspace.HasPaintablePiece;

        private WaxFinishedPieceWorkspace EnsureFinishedPieceWorkspace()
            => finishedPieceWorkspace ??= new WaxFinishedPieceWorkspace(transform);

        internal void SyncFinishedPieceWorkspace(long? preferredPieceId = null)
        {
            if (productState == null) return;
            EnsureFinishedPieceWorkspace().SyncFromProductState(
                productState, FinishedTrayPieceWorldPosition, preferredPieceId);
        }

        internal void ApplyLayoutForCheck(WaxLayoutSnapshot layout)
        {
            activeLayout = layout ?? WaxLayoutSnapshot.Default;
            finishedPieceWorkspace?.UpdateWorldPosition(FinishedTrayPieceWorldPosition);
        }

        internal bool TryPaintFinishedPieceWorldRay(Ray startWorldRay, Ray endWorldRay,
            float radius, WaxPenColor color, bool saveState = true)
        {
            if (!CanPaintFinishedPieceOnTray) return false;
            bool painted = finishedPieceWorkspace.TryPaintWorldRaySegment(
                startWorldRay, endWorldRay, radius, color, persistToPiece: true);
            if (painted && saveState) productSave?.Save(productState);
            return painted;
        }

        internal bool TryPaintFinishedPieceLocal(Vector2 startLocalXZ, Vector2 endLocalXZ,
            float radius, WaxPenColor color, bool saveState = true)
        {
            if (!CanPaintFinishedPieceOnTray) return false;
            bool painted = finishedPieceWorkspace.TryPaintLocalSegment(
                startLocalXZ, endLocalXZ, radius, color, persistToPiece: true);
            if (painted && saveState) productSave?.Save(productState);
            return painted;
        }

        internal bool TryClearFinishedPiecePaint(bool saveState = true)
        {
            if (!CanPaintFinishedPieceOnTray) return false;
            bool cleared = finishedPieceWorkspace.TryClearPaint(persistToPiece: true);
            if (cleared && saveState) productSave?.Save(productState);
            return cleared;
        }

        private void CommitActivePenStroke()
        {
            if (!freehandPenDragging) return;
            freehandPenDragging = false;
            if (finishedPieceWorkspace == null || !finishedPieceWorkspace.HasPaintablePiece) return;
            finishedPieceWorkspace.CommitPaintToPiece();
            productSave?.Save(productState);
        }

        private bool ConfirmPowderCoatingReady()
        {
            // Confirm the phase on demand because the panel's thermal summary can lag.
            fluid.ReadThermalSummary();
            return CanApplyPowderCoating;
        }

        private void InstantCoolPressedWaxForDebug()
        {
            if (!CanInstantCoolPressedWaxForDebug) return;
            fluid.InstantCoolPressedWaxForDebug();
            ResetMeasurements();
        }

        private void DrawSurfaceCoatingControls()
        {
            DrawInstantCoolDebugControls();
            DrawPenControls();
        }

        private void DrawInstantCoolDebugControls()
        {
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && CanInstantCoolPressedWaxForDebug;
            if (DrawButton("デバッグ：一瞬で冷ます"))
                InstantCoolPressedWaxForDebug();
            GUI.enabled = enabled;
        }

        private void DrawPowderControls()
        {
            DrawLabel("09-3 パウダー（検証用）");
            GUILayout.BeginHorizontal();
            if (DrawButton(powderColor == WaxPowderColor.Ivory ? "象牙色（選択中）" : "象牙色")) powderColor = WaxPowderColor.Ivory;
            if (DrawButton(powderColor == WaxPowderColor.Gold ? "金（選択中）" : "金")) powderColor = WaxPowderColor.Gold;
            if (DrawButton(powderColor == WaxPowderColor.Blue ? "青（選択中）" : "青")) powderColor = WaxPowderColor.Blue;
            GUILayout.EndHorizontal();
            powderRadius = DrawTuningSlider(powderRadiusText.Get(powderRadius, static v => $"刻印の中心から 半径 {v:F1}mm"),
                powderRadius, WaxPowderCoating.MinRadius, WaxPowderCoating.MaxRadius);

            bool ready = CanApplyPowderCoating;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && ready;
            if (DrawButton(densityRenderer.Powder.HasValue ? "パウダーを塗り直す" : "パウダーを載せる"))
            {
                if (ConfirmPowderCoatingReady())
                {
                    var center = new Vector2(activeLayout.WorkMatCenter.x + (cutImprintOffset ?? stampOffset), activeLayout.WorkMatCenter.z);
                    densityRenderer.Powder = new WaxPowderCoating(powderColor, center, powderRadius);
                    ShowSurfaceCoatings();
                }
            }
            GUI.enabled = enabled;
            if (densityRenderer.Error != null) DrawLabel(densityRenderer.Error, wrappedLabelStyle);
            else if (ShowingCutBuffers) DrawLabel("パウダーを載せるには「切り出し前」に戻してください。");
            else if (!ready) DrawLabel("押印した蝋を冷やし、ヘッドを上げると塗れます。");
        }

        private void DrawPenControls()
        {
            SyncFinishedPieceWorkspace();
            DrawLabel("ペン（完成台）");
            DrawLabel("今のペンの色");
            GUILayout.BeginHorizontal();
            if (DrawButton(penColor == WaxPenColor.Gold ? "金（選択中）" : "金")) penColor = WaxPenColor.Gold;
            if (DrawButton(penColor == WaxPenColor.Ivory ? "象牙色（選択中）" : "象牙色")) penColor = WaxPenColor.Ivory;
            if (DrawButton(penColor == WaxPenColor.Blue ? "青（選択中）" : "青")) penColor = WaxPenColor.Blue;
            GUILayout.EndHorizontal();

            freehandPenRadius = DrawTuningSlider(freehandPenRadiusText.Get(freehandPenRadius,
                static v => $"ブラシ半径 {v:F2}mm"),
                freehandPenRadius, WaxFreehandPenLayer.MinRadius, WaxFreehandPenLayer.MaxRadius);

            if (productState != null && productState.FinishedPieces.Count > 1)
            {
                DrawFinishedPieceSelector();
            }

            if (DrawButton(focusFinishedTray ? "作業台へ戻る" : "完成台を見る"))
            {
                SetFinishedTrayFocus(!focusFinishedTray);
            }

            bool ready = CanPaintFinishedPieceOnTray;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && ready && finishedPieceWorkspace.HasStrokes;
            if (DrawButton("ペンの色を消す"))
            {
                TryClearFinishedPiecePaint(saveState: true);
            }
            GUI.enabled = enabled;

            if (!ready) DrawLabel("離型して完成品を確定すると、完成台の上で塗れます。", wrappedLabelStyle);
            else DrawLabel("完成台の完成品を左ドラッグで塗れます。柄の近くでは溝に吸着し、ふちは自由に塗れます。", wrappedLabelStyle);
        }

        private void SetFinishedTrayFocus(bool focused)
        {
            CancelActivePointerTools();
            draggingFreeWalkLook = false;
            focusFinishedTray = focused;
            PositionCamera();
        }

        private void DrawFinishedPieceSelector()
        {
            int count = 0;
            var pieces = productState.FinishedPieces;
            long activeId = ActiveFinishedTrayPiece?.PieceId ?? -1;
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                if (p.Location != WaxPieceLocation.Hand || p.PaintData == null || !p.PaintData.HasPaintSurface) continue;
                count++;
            }
            if (count <= 1) return;

            GUILayout.BeginHorizontal();
            if (DrawButton("前の完成品")) SelectPaintablePieceByOffset(-1);
            DrawLabel(activeFinishedPieceText.Get(activeId, static id => $"完成品 #{id}"));
            if (DrawButton("次の完成品")) SelectPaintablePieceByOffset(1);
            GUILayout.EndHorizontal();
        }

        private void SelectPaintablePieceByOffset(int offset)
        {
            if (productState == null) return;
            var pieces = productState.FinishedPieces;
            long activeId = ActiveFinishedTrayPiece?.PieceId ?? -1;
            int activeListIdx = -1;
            int candidateCount = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                if (p.Location != WaxPieceLocation.Hand || p.PaintData == null || !p.PaintData.HasPaintSurface) continue;
                if (p.PieceId == activeId) activeListIdx = candidateCount;
                candidateCount++;
            }
            if (candidateCount <= 1) return;

            int targetIdx = ((activeListIdx < 0 ? 0 : activeListIdx) + offset + candidateCount) % candidateCount;
            int seen = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                if (p.Location != WaxPieceLocation.Hand || p.PaintData == null || !p.PaintData.HasPaintSurface) continue;
                if (seen == targetIdx)
                {
                    SyncFinishedPieceWorkspace(p.PieceId);
                    return;
                }
                seen++;
            }
        }

        private bool IsPointerOverGuiPanel(Vector2 screenPosition)
        {
            if (playCanvasUi != null && playCanvasUi.IsScreenPointOverUi(screenPosition)) return true;
            var guiPosition = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
            for (int i = 0; i < activeGuiPanelCount; i++)
            {
                if (activeGuiPanelRects[i].Contains(guiPosition)) return true;
            }
            return false;
        }

        private bool HandleFreehandPenPointer()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.isPressed)
            {
                CommitActivePenStroke();
                return false;
            }
            return ApplyFreehandPenPointer(mouse.leftButton.wasPressedThisFrame, mouse.position.ReadValue());
        }

        private bool ApplyFreehandPenPointer(bool leftPressed, Vector2 mousePosition)
        {
            if (!CanPaintFinishedPieceOnTray || demoCamera == null)
            {
                CommitActivePenStroke();
                return false;
            }

            if (leftPressed)
            {
                if (IsPointerOverGuiPanel(mousePosition))
                {
                    freehandPenDragging = false;
                    return false;
                }

                Ray ray = demoCamera.ScreenPointToRay(mousePosition);
                if (!finishedPieceWorkspace.TryRaycastWorld(ray, out Vector2 hitLocalXZ))
                {
                    freehandPenDragging = false;
                    return false;
                }

                freehandPenDragging = true;
                freehandPenLastLocalXZ = hitLocalXZ;
                finishedPieceWorkspace.TryPaintLocalSegment(
                    hitLocalXZ, hitLocalXZ, freehandPenRadius, penColor, persistToPiece: false);
                return true;
            }

            if (!freehandPenDragging) return false;
            if (IsPointerOverGuiPanel(mousePosition))
            {
                CommitActivePenStroke();
                return false;
            }

            Ray dragRay = demoCamera.ScreenPointToRay(mousePosition);
            if (!finishedPieceWorkspace.TryRaycastWorld(dragRay, out Vector2 dragLocalXZ))
            {
                CommitActivePenStroke();
                return false;
            }
            if ((dragLocalXZ - freehandPenLastLocalXZ).sqrMagnitude < 1e-4f) return true;

            finishedPieceWorkspace.TryPaintLocalSegment(
                freehandPenLastLocalXZ, dragLocalXZ, freehandPenRadius, penColor, persistToPiece: false);
            freehandPenLastLocalXZ = dragLocalXZ;
            return true;
        }

        private void ShowSurfaceCoatings()
        {
            surfaceMode = useDensityRaymarch = true;
            showHead = false;
            UpdateTrialPresentation();
            ResetMeasurements();
        }
    }
}
