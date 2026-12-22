using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> powderRadiusText = new();
        private readonly PanelText<string> penPatternLabelText = new();
        private readonly PanelText<float> penHeightToleranceText = new();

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
            if (DrawButton(penColor == WaxPenColor.Gold ? "金（選択中）" : "金")) penColor = WaxPenColor.Gold;
            if (DrawButton(penColor == WaxPenColor.Ivory ? "象牙色（選択中）" : "象牙色")) penColor = WaxPenColor.Ivory;
            if (DrawButton(penColor == WaxPenColor.Blue ? "青（選択中）" : "青")) penColor = WaxPenColor.Blue;
            GUILayout.EndHorizontal();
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

            bool ready = CanApplySurfaceCoating && cutImprintHeight.HasValue;
            bool enabled = GUI.enabled;
            bool erase = penTarget == WaxPenTarget.None;
            bool hasPen = densityRenderer.Pen.HasValue;
            GUI.enabled = enabled && ready && (!erase || hasPen);
            if (DrawButton(erase ? "ペンの色を消す" : hasPen ? "ペンでなぞり直す" : "ペンでなぞる"))
            {
                if (ConfirmSurfaceCoatingReady() && cutImprintHeight is float height)
                {
                    WaxPenPattern appliedPattern = cutImprintHeightfield != null
                        ? WaxPenPattern.StampHeightfield
                        : WaxPenPattern.StraightGroove;
                    penPattern = appliedPattern;
                    densityRenderer.Pen = erase ? null : WaxPenCoating.ReadImprint(fluid, penColor, appliedPattern,
                        cutImprintOffset ?? stampOffset, cutImprintTilt * Mathf.Deg2Rad, height, penHeightTolerance,
                        penTarget, cutImprintHeightfield, cutImprintPatternDepth);
                    ShowSurfaceCoatings();
                }
            }
            GUI.enabled = enabled;
            if (ShowingCutBuffers) DrawLabel("ペンでなぞるには「切り出し前」に戻してください。");
            else if (!ready && densityRenderer.Error == null) DrawLabel("押印した蝋を冷やし、ヘッドを上げるとなぞれます。");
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
