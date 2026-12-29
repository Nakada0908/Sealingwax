using UnityEngine;
using UnityEngine.InputSystem;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> powderRadiusText = new();
        private readonly PanelText<float> freehandPenRadiusText = new();

        private bool CanApplySurfaceCoating => !meltingMode && !pressed && !releasing && fullPressAt >= 0f
            && stampHeight >= RaisedStampHeight && fluid.ReheatSide == 0 && fluid.CanReleaseHead
            && !ShowingCutBuffers && densityRenderer.Error == null;

        private bool CanInstantCoolPressedWaxForDebug => !meltingMode && !fluid.SpoonActive
            && fluid.Count > 0 && fullPressAt >= 0f && !blockedBySolid && !releasing
            && !ShowingCutBuffers;

        private bool ConfirmSurfaceCoatingReady()
        {
            // Confirm the phase on demand because the panel's thermal summary can lag.
            fluid.ReadThermalSummary();
            return CanApplySurfaceCoating;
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

            bool ready = CanApplySurfaceCoating;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && ready;
            if (DrawButton(densityRenderer.Powder.HasValue ? "パウダーを塗り直す" : "パウダーを載せる"))
            {
                if (ConfirmSurfaceCoatingReady())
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
            DrawLabel("ペン");
            DrawLabel("今のペンの色");
            GUILayout.BeginHorizontal();
            if (DrawButton(penColor == WaxPenColor.Gold ? "金（選択中）" : "金")) penColor = WaxPenColor.Gold;
            if (DrawButton(penColor == WaxPenColor.Ivory ? "象牙色（選択中）" : "象牙色")) penColor = WaxPenColor.Ivory;
            if (DrawButton(penColor == WaxPenColor.Blue ? "青（選択中）" : "青")) penColor = WaxPenColor.Blue;
            GUILayout.EndHorizontal();

            freehandPenRadius = DrawTuningSlider(freehandPenRadiusText.Get(freehandPenRadius,
                static v => $"ブラシ半径 {v:F2}mm"),
                freehandPenRadius, WaxFreehandPenLayer.MinRadius, WaxFreehandPenLayer.MaxRadius);

            bool ready = CanApplySurfaceCoating;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && ready && densityRenderer.FreehandPen.HasStrokes;
            if (DrawButton("ペンの色を消す") && ConfirmSurfaceCoatingReady())
            {
                densityRenderer.ClearPenCoatings();
                ShowSurfaceCoatings();
            }
            GUI.enabled = enabled;

            if (ShowingCutBuffers) DrawLabel("ペンで塗るには「切り出し前」に戻してください。");
            else if (densityRenderer.Error != null) DrawLabel(densityRenderer.Error, wrappedLabelStyle);
            else if (!ready) DrawLabel("押印した蝋を冷やし、ヘッドを上げるとドラッグで塗れます。");
            else DrawLabel("左ドラッグで柄とふちを塗れます。柄の近くでは溝に吸着し、ふちは自由に塗れます。", wrappedLabelStyle);
        }

        private bool IsPointerOverGuiPanel(Vector2 screenPosition)
        {
            var guiPosition = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
            for (int i = 0; i < activeGuiPanelCount; i++)
            {
                if (activeGuiPanelRects[i].Contains(guiPosition)) return true;
            }
            return false;
        }

        private void HandleFreehandPenPointer()
        {
            if (densityRenderer == null || !CanApplySurfaceCoating)
            {
                freehandPenDragging = false;
                freehandSurfacePicker.Invalidate();
                return;
            }
            if (demoCamera == null)
            {
                freehandPenDragging = false;
                return;
            }

            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.isPressed)
            {
                freehandPenDragging = false;
                return;
            }

            Vector2 mousePosition = mouse.position.ReadValue();
            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (IsPointerOverGuiPanel(mousePosition) || !ConfirmSurfaceCoatingReady())
                {
                    freehandPenDragging = false;
                    return;
                }

                var originXZ = new Vector2(activeLayout.WorkMatCenter.x + (cutImprintOffset ?? stampOffset), activeLayout.WorkMatCenter.z);
                if (!freehandSurfacePicker.IsValid)
                {
                    freehandSurfacePicker.Build(fluid, originXZ,
                        cutImprintHeight ?? WaxFluidSimulation.ReferencePressGap, VisualRadius,
                        cutImprintHeight.HasValue ? cutImprintHeightfield : fluid.ActiveStampHeightfield,
                        (cutImprintHeight.HasValue ? cutImprintTilt : stampTiltDegrees) * Mathf.Deg2Rad);
                }

                Ray ray = demoCamera.ScreenPointToRay(mousePosition);
                if (!freehandSurfacePicker.TryProject(ray, out Vector2 hitXZ))
                {
                    freehandPenDragging = false;
                    return;
                }

                if (!surfaceMode || !useDensityRaymarch || showHead) ShowSurfaceCoatings();
                freehandPenDragging = true;
                freehandPenLastXZ = hitXZ;
                PaintPenStroke(hitXZ, hitXZ);
                return;
            }

            if (!freehandPenDragging) return;
            if (IsPointerOverGuiPanel(mousePosition))
            {
                freehandPenDragging = false;
                return;
            }

            Ray dragRay = demoCamera.ScreenPointToRay(mousePosition);
            if (!freehandSurfacePicker.TryProject(dragRay, out Vector2 dragHitXZ))
            {
                freehandPenDragging = false;
                return;
            }
            if ((dragHitXZ - freehandPenLastXZ).sqrMagnitude < 1e-4f) return;

            PaintPenStroke(freehandPenLastXZ, dragHitXZ);
            freehandPenLastXZ = dragHitXZ;
        }

        private void PaintPenStroke(Vector2 startXZ, Vector2 endXZ)
        {
            if (!CanApplySurfaceCoating || !freehandSurfacePicker.IsValid) return;
            var originXZ = new Vector2(activeLayout.WorkMatCenter.x + (cutImprintOffset ?? stampOffset), activeLayout.WorkMatCenter.z);
            densityRenderer.PaintFreehandPen(originXZ, startXZ, endXZ, freehandPenRadius, penColor, freehandSurfacePicker);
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
