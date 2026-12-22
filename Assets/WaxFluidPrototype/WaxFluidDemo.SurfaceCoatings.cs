using UnityEngine;
using UnityEngine.InputSystem;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> powderRadiusText = new();
        private readonly PanelText<string> penPatternLabelText = new();
        private readonly PanelText<float> penHeightToleranceText = new();
        private readonly PanelText<float> freehandPenRadiusText = new();
        private readonly PanelText<float> freehandMinimumHeightText = new();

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
            DrawPowderControls();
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
            DrawLabel("09-3 パウダー");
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
                    var center = new Vector2(cutImprintOffset ?? stampOffset, 0f);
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
            GUILayout.BeginHorizontal();
            if (DrawButton(penMode == WaxPenMode.Freehand ? "自由描き（選択中）" : "自由描き")) penMode = WaxPenMode.Freehand;
            if (DrawButton(penMode == WaxPenMode.AutoTrace ? "自動なぞり（選択中）" : "自動なぞり")) penMode = WaxPenMode.AutoTrace;
            GUILayout.EndHorizontal();

            DrawLabel("今のペンの色");
            GUILayout.BeginHorizontal();
            if (DrawButton(penColor == WaxPenColor.Gold ? "金（選択中）" : "金")) penColor = WaxPenColor.Gold;
            if (DrawButton(penColor == WaxPenColor.Ivory ? "象牙色（選択中）" : "象牙色")) penColor = WaxPenColor.Ivory;
            if (DrawButton(penColor == WaxPenColor.Blue ? "青（選択中）" : "青")) penColor = WaxPenColor.Blue;
            GUILayout.EndHorizontal();

            if (penMode == WaxPenMode.Freehand)
            {
                freehandPenRadius = DrawTuningSlider(freehandPenRadiusText.Get(freehandPenRadius,
                    static v => $"ブラシ半径 {v:F2}mm"),
                    freehandPenRadius, WaxFreehandPenLayer.MinRadius, WaxFreehandPenLayer.MaxRadius);
                if (DrawButton(freehandHeightFilter ? "高さで絞る：ON" : "高さで絞る：OFF"))
                    freehandHeightFilter = !freehandHeightFilter;
                if (freehandHeightFilter && CanApplySurfaceCoating)
                {
                    if (!freehandSurfacePicker.IsValid)
                        freehandSurfacePicker.Build(fluid, new Vector2(cutImprintOffset ?? stampOffset, 0f),
                            cutImprintHeight ?? WaxFluidSimulation.ReferencePressGap, VisualRadius);
                    float maximumHeight = freehandSurfacePicker.MaximumSurfaceHeight;
                    if (maximumHeight > 0f)
                    {
                        freehandMinimumHeight = DrawTuningSlider(freehandMinimumHeightText.Get(freehandMinimumHeight,
                            static v => $"基準高さ {v:F2}mm"),
                            Mathf.Clamp(freehandMinimumHeight, 0f, maximumHeight), 0f, maximumHeight);
                    }
                }
                if (ShowingCutBuffers) DrawLabel("ペンで塗るには「切り出し前」に戻してください。");
                else if (densityRenderer.PenBakeBusy) DrawLabel("自動なぞりを描画レイヤーへ反映しています。");
                else if (densityRenderer.PenBakeError != null) DrawLabel(densityRenderer.PenBakeError + " 自由描きは続けられます。", wrappedLabelStyle);
                else if (densityRenderer.Error != null) DrawLabel(densityRenderer.Error, wrappedLabelStyle);
                else if (!CanApplySurfaceCoating) DrawLabel("押印した蝋を冷やし、ヘッドを上げるとドラッグで塗れます。");
                else DrawLabel("シール表面を左ドラッグして今のペンの色で自由に塗れます（消しゴムなし）。", wrappedLabelStyle);
                return;
            }

            bool useHeightfieldPattern = cutImprintHeight.HasValue ? cutImprintHeightfield != null : fluid.UsesPatternStamp;
            WaxPenPattern effectivePattern = useHeightfieldPattern ? WaxPenPattern.StampHeightfield : WaxPenPattern.StraightGroove;
            penPattern = effectivePattern;
            string patternLabel;
            if (useHeightfieldPattern)
            {
                string patternName = cutImprintPatternName ?? ActiveStampPatternName ?? string.Empty;
                patternLabel = penPatternLabelText.Get(patternName, static name => $"柄：{name}の刻印（選択中）");
            }
            else
            {
                patternLabel = "柄：直線溝の刻印（選択中）";
            }
            if (DrawButton(patternLabel))
                penPattern = effectivePattern;
            DrawLabel("塗布対象");
            GUILayout.BeginHorizontal();
            if (DrawButton(penTarget == WaxPenTarget.Rim ? "ふち（選択中）" : "ふち")) penTarget = WaxPenTarget.Rim;
            if (DrawButton(penTarget == WaxPenTarget.Pattern ? "柄（選択中）" : "柄")) penTarget = WaxPenTarget.Pattern;
            if (DrawButton(penTarget == WaxPenTarget.Both ? "両方（選択中）" : "両方")) penTarget = WaxPenTarget.Both;
            if (DrawButton(penTarget == WaxPenTarget.None ? "なし（選択中）" : "なし")) penTarget = WaxPenTarget.None;
            GUILayout.EndHorizontal();
            penHeightTolerance = DrawTuningSlider(penHeightToleranceText.Get(penHeightTolerance, static v => $"柄の高さ許容差 {v:F2}mm"),
                penHeightTolerance, WaxPenCoating.MinHeightTolerance, WaxPenCoating.MaxHeightTolerance);

            bool ready = CanApplySurfaceCoating && cutImprintHeight.HasValue && !densityRenderer.PenBakeBusy;
            bool enabled = GUI.enabled;
            bool erase = penTarget == WaxPenTarget.None;
            bool hasPen = densityRenderer.Pen.HasValue || densityRenderer.FreehandPen.HasStrokes;
            GUI.enabled = enabled && ready && (!erase || hasPen);
            string traceButton = hasPen ? "ペンでなぞり直す" : "ペンでなぞる";
            if (densityRenderer.PenBakeError != null) traceButton = "自動なぞりを再試行";
            if (DrawButton(erase ? "ペンの色を消す" : traceButton))
            {
                if (ConfirmSurfaceCoatingReady() && cutImprintHeight is float height)
                {
                    WaxPenPattern appliedPattern = cutImprintHeightfield != null
                        ? WaxPenPattern.StampHeightfield
                        : WaxPenPattern.StraightGroove;
                    penPattern = appliedPattern;
                    if (erase) densityRenderer.ClearPenCoatings();
                    else densityRenderer.TracePen(new Vector2(cutImprintOffset ?? stampOffset, 0f),
                        WaxPenCoating.ReadImprint(fluid, penColor, appliedPattern,
                            cutImprintOffset ?? stampOffset, cutImprintTilt * Mathf.Deg2Rad, height, penHeightTolerance,
                            penTarget, cutImprintHeightfield, cutImprintPatternDepth));
                    ShowSurfaceCoatings();
                }
            }
            GUI.enabled = enabled;
            if (ShowingCutBuffers) DrawLabel("ペンでなぞるには「切り出し前」に戻してください。");
            else if (densityRenderer.PenBakeBusy) DrawLabel("自動なぞりを描画レイヤーへ反映しています。");
            else if (densityRenderer.PenBakeError != null) DrawLabel(densityRenderer.PenBakeError, wrappedLabelStyle);
            else if (!ready && densityRenderer.Error == null) DrawLabel("押印した蝋を冷やし、ヘッドを上げるとなぞれます。");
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
            if (densityRenderer == null || !CanApplySurfaceCoating || densityRenderer.PenBakeBusy)
            {
                freehandPenDragging = false;
                freehandSurfacePicker.Invalidate();
                return;
            }
            if (penMode != WaxPenMode.Freehand || demoCamera == null)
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

                var originXZ = new Vector2(cutImprintOffset ?? stampOffset, 0f);
                if (!freehandSurfacePicker.IsValid)
                {
                    freehandSurfacePicker.Build(fluid, originXZ,
                        cutImprintHeight ?? WaxFluidSimulation.ReferencePressGap, VisualRadius);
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
                densityRenderer.PaintFreehandPen(originXZ, hitXZ, hitXZ, freehandPenRadius, penColor,
                    freehandHeightFilter ? freehandSurfacePicker : null, freehandMinimumHeight);
                return;
            }

            if (!freehandPenDragging) return;
            if (IsPointerOverGuiPanel(mousePosition))
            {
                freehandPenDragging = false;
                return;
            }

            Ray dragRay = demoCamera.ScreenPointToRay(mousePosition);
            if (!freehandSurfacePicker.TryProject(dragRay, out Vector2 dragHitXZ)) return;
            if ((dragHitXZ - freehandPenLastXZ).sqrMagnitude < 1e-4f) return;

            var strokeOriginXZ = new Vector2(cutImprintOffset ?? stampOffset, 0f);
            densityRenderer.PaintFreehandPen(strokeOriginXZ, freehandPenLastXZ, dragHitXZ, freehandPenRadius, penColor,
                freehandHeightFilter ? freehandSurfacePicker : null, freehandMinimumHeight);
            freehandPenLastXZ = dragHitXZ;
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
