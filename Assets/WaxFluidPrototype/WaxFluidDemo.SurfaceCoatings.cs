using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> powderRadiusText = new();

        private bool CanApplySurfaceCoating => !meltingMode && !pressed && !releasing && fullPressAt >= 0f
            && stampHeight >= RaisedStampHeight && fluid.ReheatSide == 0 && fluid.CanReleaseHead
            && !ShowingCutBuffers && densityRenderer.Error == null;

        private bool ConfirmSurfaceCoatingReady()
        {
            // Confirm the phase on demand because the panel's thermal summary can lag.
            fluid.ReadThermalSummary();
            return CanApplySurfaceCoating;
        }

        private void DrawSurfaceCoatingControls()
        {
            DrawPowderControls();
            DrawPenControls();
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
            DrawLabel("09-4 ペンで柄をなぞる");
            GUILayout.BeginHorizontal();
            if (DrawButton(penColor == WaxPenColor.Gold ? "金（選択中）" : "金")) penColor = WaxPenColor.Gold;
            if (DrawButton(penColor == WaxPenColor.Ivory ? "象牙色（選択中）" : "象牙色")) penColor = WaxPenColor.Ivory;
            if (DrawButton(penColor == WaxPenColor.Blue ? "青（選択中）" : "青")) penColor = WaxPenColor.Blue;
            GUILayout.EndHorizontal();
            if (DrawButton(penPattern == WaxPenPattern.StraightGroove ? "柄：直線溝の刻印（選択中）" : "柄：直線溝の刻印"))
                penPattern = WaxPenPattern.StraightGroove;

            bool ready = CanApplySurfaceCoating && cutImprintHeight.HasValue;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && ready;
            if (DrawButton(densityRenderer.Pen.HasValue ? "ペンでなぞり直す" : "ペンでなぞる"))
            {
                if (ConfirmSurfaceCoatingReady() && cutImprintHeight is float height)
                {
                    densityRenderer.Pen = WaxPenCoating.ReadImprint(fluid, penColor, penPattern,
                        cutImprintOffset ?? stampOffset, cutImprintTilt * Mathf.Deg2Rad, height, penHeightTolerance);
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
