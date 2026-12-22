using UnityEngine;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> densityThresholdText = new();
        private readonly PanelText<int> raymarchStepsText = new();
        private readonly PanelText<float> blurStrengthText = new();
        private readonly PanelText<float> blurRadiusText = new();
        private readonly PanelText<float> spoonBlurStrengthText = new();
        private readonly PanelText<float> edgeStrengthText = new();
        private readonly PanelText<float> rimWidthText = new();
        private readonly PanelText<float> rimStrengthText = new();
        private readonly PanelText<int> curvatureIterationsText = new();
        private readonly PanelText<float> depthRadiusScaleText = new();
        private readonly PanelText<int> normalStepPixelsText = new();
        private readonly PanelText<float> anisotropyStrengthText = new();
        private readonly PanelText<float> pressedSurfacePolishText = new();
        private readonly PanelText<float> outlineSmoothingStrengthText = new();
        private readonly PanelText<float> rimHeightSmoothingStrengthText = new();
        private readonly PanelText<float> formedEdgeSmoothingStrengthText = new();

        private void DrawCloseViewControls()
        {
            const float width = 640f;
            const float height = 490f;
            float scale = Mathf.Min(1f, Mathf.Min(Screen.width / (width + 32f), Screen.height / (height + 32f)));
            Matrix4x4 previousGuiMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * previousGuiMatrix;
            float panelX = (Screen.width / scale - width) * 0.5f;
            activeGuiPanelRects[0] = new Rect(panelX * scale, 16f * scale, width * scale, height * scale);
            activeGuiPanelCount = 1;
            GUILayout.BeginArea(new Rect(panelX, 16f, width, height), GUI.skin.box);
            closeControlsScroll = BeginPanelScroll(closeControlsScroll, height);
            DrawLabel("近接確認：筋・押し跡・気泡。注ぐ・押す設定は全体表示に戻して操作できます。");
            DrawLabel(closeTemperatureText.Get((fluid.Temperature, fluid.SolidFraction, fluid.AverageViscosity),
                static v => $"蝋の平均温度（仮）{v.temperature:F1}℃／固化 {v.solid:P1}／平均粘度（仮）{v.viscosity:F3}"));
            if (!meltingMode)
            {
                DrawLabel(SheetPlacementStatusText, statusStyle);
                DrawThinSheetControls();
                DrawStampWorkControls();
                DrawSurfaceCoatingControls();
                DrawHeadReleaseStatus(wrappedLabelStyle, true);
                DrawTrappedAirStatus(wrappedLabelStyle, true);
            }
            DrawReheatButtons();
            DrawBubbleStatus(wrappedLabelStyle, true);
            GUILayout.BeginHorizontal();
            if (DrawButton(surfaceMode ? "F 粒子表示" : "F 表面表示")) ToggleDisplayMode();
            if (DrawButton(topView ? "V 斜め視点" : "V 真上視点")) ToggleCamera();
            if (DrawButton("X 全体表示に戻る")) ToggleCloseView();
            GUILayout.EndHorizontal();
            DrawSurfaceMethodButton();
            if (surfaceMode && SurfaceDisplayError == null)
            {
                GUILayout.BeginHorizontal();
                // 仮の調整範囲。表面表示のみに適用する。
                DrawLabel("艶");
                surfaceRenderer.Gloss = GUILayout.HorizontalSlider(surfaceRenderer.Gloss, 0f, 1f);
                DrawLabel("縁の丸み");
                surfaceRenderer.Rim = GUILayout.HorizontalSlider(surfaceRenderer.Rim, 0f, 1f);
                DrawLabel("刻印の陰影");
                surfaceRenderer.Relief = GUILayout.HorizontalSlider(surfaceRenderer.Relief, 0f, 1f);
                GUILayout.EndHorizontal();
                if (useDensityRaymarch) DrawRaymarchControls();
                else DrawSplattingControls();
            }
            GUILayout.BeginHorizontal();
            if (DrawButton(paused ? "P 再開" : "P 一時停止")) TogglePause();
            if (DrawButton("R リセット")) ResetTrial();
            if (!meltingMode && DrawButton(showHead ? "H ヘッドを隠す" : "H ヘッドを表示")) ToggleHead();
            DrawFrameMeasurementButton();
            GUILayout.EndHorizontal();
            if (SurfaceDisplayError != null) DrawLabel(SurfaceDisplayError);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.matrix = previousGuiMatrix;
        }

        private void DrawRaymarchControls()
        {
            float threshold = densityRenderer.DensityThreshold;
            int steps = densityRenderer.RaymarchSteps;
            float radius = densityRenderer.BlurRadius;
            float strength = densityRenderer.BlurStrength;
            bool edgePreserving = densityRenderer.UseEdgePreservingBlur;
            float edgeStrength = densityRenderer.EdgePreservationStrength;
            bool rimRounding = densityRenderer.UseRimRounding;
            float rimWidth = densityRenderer.RimWidth;
            float rimStrength = densityRenderer.RimStrength;
            float colorSmoothing = densityRenderer.ColorSmoothing;
            float colorCutoff = densityRenderer.ColorCutoff;
            float pressedSurfacePolish = densityRenderer.PressedSurfacePolish;
            float outlineSmoothingStrength = densityRenderer.OutlineSmoothingStrength;
            float rimHeightSmoothingStrength = densityRenderer.RimHeightSmoothingStrength;
            float formedEdgeSmoothingStrength = densityRenderer.FormedEdgeSmoothingStrength;

            GUILayout.BeginHorizontal();
            DrawLabel(densityThresholdText.Get(threshold, static v => $"密度しきい値 {v:F2}"));
            threshold = GUILayout.HorizontalSlider(threshold, WaxDensityFieldRenderer.MinThreshold, WaxDensityFieldRenderer.MaxThreshold);
            DrawLabel(raymarchStepsText.Get(steps, static v => $"レイマーチ {v}ステップ"));
            steps = Mathf.RoundToInt(GUILayout.HorizontalSlider(steps, WaxDensityFieldRenderer.MinSteps, WaxDensityFieldRenderer.MaxSteps));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawLabel(blurStrengthText.Get(strength, static v => $"密度ぼかし強さ {v:F2}"));
            strength = GUILayout.HorizontalSlider(strength, 0f, 1f);
            DrawLabel(blurRadiusText.Get(radius, static v => $"密度ぼかし半径 {v:F3} mm"));
            radius = GUILayout.HorizontalSlider(radius, WaxDensityFieldRenderer.MinBlurRadius, WaxDensityFieldRenderer.MaxBlurRadius);
            GUILayout.EndHorizontal();
            float spoonBlur = densityRenderer.SpoonBlurStrength;
            if (meltingMode)
                spoonBlur = DrawTuningSlider(spoonBlurStrengthText.Get(spoonBlur,
                    static v => $"スプーンの追加ぼかし（仮） {v:F2}"), spoonBlur, 0f, 1f);
            colorSmoothing = DrawTuningSlider(raymarchColorSmoothingText.Get(colorSmoothing,
                static v => $"色の平滑化 {v:F2}"), colorSmoothing, 0f, 1f);
            colorCutoff = DrawTuningSlider(raymarchColorCutoffText.Get(colorCutoff,
                static v => $"色の切り捨て {v:F2}"), colorCutoff, 0f, 1f);
            DrawGlitterReflectionControls();
            GUILayout.BeginHorizontal();
            if (DrawButton(edgePreserving ? "エッジ保持（等方に切替）" : "等方ぼかし（エッジ保持に切替）"))
                edgePreserving = !edgePreserving;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && edgePreserving;
            DrawLabel(edgeStrengthText.Get(edgeStrength, static v => $"エッジ保持の強さ {v:F2}"));
            edgeStrength = GUILayout.HorizontalSlider(edgeStrength, 0f, 1f);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = enabled && edgePreserving && edgeStrength > 0f && strength > 0f;
            if (DrawButton(rimRounding ? "ふちの平滑化 オン" : "ふちの平滑化 オフ"))
                rimRounding = !rimRounding;
            GUI.enabled &= rimRounding;
            DrawLabel(rimWidthText.Get(rimWidth, static v => $"ふち幅 {v:F2} mm"));
            rimWidth = GUILayout.HorizontalSlider(rimWidth, WaxDensityFieldRenderer.MinRimWidth, WaxDensityFieldRenderer.MaxRimWidth);
            DrawLabel(rimStrengthText.Get(rimStrength, static v => $"ふちの強さ {v:F2}"));
            rimStrength = GUILayout.HorizontalSlider(rimStrength, 0f, 1f);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            if (!meltingMode)
                pressedSurfacePolish = DrawTuningSlider(pressedSurfacePolishText.Get(pressedSurfacePolish,
                    static v => $"押印面の平滑化 {v:F2}"), pressedSurfacePolish, 0f, 1f);
            if (!meltingMode)
            {
                outlineSmoothingStrength = DrawTuningSlider(outlineSmoothingStrengthText.Get(outlineSmoothingStrength,
                    static v => $"輪郭の平滑化（仮） {v:F2}"), outlineSmoothingStrength, 0f,
                    WaxDensityFieldRenderer.MaxOutlineSmoothingStrength);
                rimHeightSmoothingStrength = DrawTuningSlider(rimHeightSmoothingStrengthText.Get(rimHeightSmoothingStrength,
                    static v => $"ふち高さの平滑化（仮） {v:F2}"), rimHeightSmoothingStrength, 0f,
                    WaxDensityFieldRenderer.MaxRimHeightSmoothingStrength);
                formedEdgeSmoothingStrength = DrawTuningSlider(formedEdgeSmoothingStrengthText.Get(formedEdgeSmoothingStrength,
                    static v => $"柄の縁の滑らかさ（仮） {v:F2}"), formedEdgeSmoothingStrength, 0f,
                    WaxDensityFieldRenderer.MaxFormedEdgeSmoothingStrength);
            }
            GUILayout.Space(4f);
            DrawRaymarchDebugDisplayControls();

            if (threshold == densityRenderer.DensityThreshold && steps == densityRenderer.RaymarchSteps
                && radius == densityRenderer.BlurRadius && strength == densityRenderer.BlurStrength
                && spoonBlur == densityRenderer.SpoonBlurStrength
                && edgePreserving == densityRenderer.UseEdgePreservingBlur
                && edgeStrength == densityRenderer.EdgePreservationStrength
                && rimRounding == densityRenderer.UseRimRounding && rimWidth == densityRenderer.RimWidth
                && rimStrength == densityRenderer.RimStrength && colorSmoothing == densityRenderer.ColorSmoothing
                && colorCutoff == densityRenderer.ColorCutoff
                && pressedSurfacePolish == densityRenderer.PressedSurfacePolish
                && outlineSmoothingStrength == densityRenderer.OutlineSmoothingStrength
                && rimHeightSmoothingStrength == densityRenderer.RimHeightSmoothingStrength
                && formedEdgeSmoothingStrength == densityRenderer.FormedEdgeSmoothingStrength) return;
            densityRenderer.DensityThreshold = threshold;
            densityRenderer.RaymarchSteps = steps;
            densityRenderer.BlurRadius = radius;
            densityRenderer.BlurStrength = strength;
            densityRenderer.SpoonBlurStrength = spoonBlur;
            densityRenderer.UseEdgePreservingBlur = edgePreserving;
            densityRenderer.EdgePreservationStrength = edgeStrength;
            densityRenderer.UseRimRounding = rimRounding;
            densityRenderer.RimWidth = rimWidth;
            densityRenderer.RimStrength = rimStrength;
            densityRenderer.ColorSmoothing = colorSmoothing;
            densityRenderer.ColorCutoff = colorCutoff;
            densityRenderer.PressedSurfacePolish = pressedSurfacePolish;
            if (outlineSmoothingStrength != densityRenderer.OutlineSmoothingStrength)
            {
                densityRenderer.OutlineSmoothingStrength = outlineSmoothingStrength;
                WaxDensityFieldRenderer.SaveOutlineSmoothingStrength(outlineSmoothingStrength);
            }
            if (rimHeightSmoothingStrength != densityRenderer.RimHeightSmoothingStrength)
            {
                densityRenderer.RimHeightSmoothingStrength = rimHeightSmoothingStrength;
                WaxDensityFieldRenderer.SaveRimHeightSmoothingStrength(rimHeightSmoothingStrength);
            }
            if (formedEdgeSmoothingStrength != densityRenderer.FormedEdgeSmoothingStrength)
            {
                densityRenderer.FormedEdgeSmoothingStrength = formedEdgeSmoothingStrength;
                WaxDensityFieldRenderer.SaveFormedEdgeSmoothingStrength(formedEdgeSmoothingStrength);
            }
            ResetMeasurements();
        }

        private void DrawSplattingControls()
        {
            GUILayout.BeginHorizontal();
            DrawLabel(curvatureIterationsText.Get(surfaceRenderer.CurvatureIterations, static v => $"曲率フロー {v}回"));
            surfaceRenderer.CurvatureIterations = Mathf.RoundToInt(GUILayout.HorizontalSlider(
                surfaceRenderer.CurvatureIterations, 0f, WaxFluidSurfaceRenderer.MaxCurvatureIterations));
            DrawLabel(depthRadiusScaleText.Get(surfaceRenderer.DepthRadiusScale, static v => $"深度半径 {v:F2}倍"));
            surfaceRenderer.DepthRadiusScale = GUILayout.HorizontalSlider(
                surfaceRenderer.DepthRadiusScale, 1f, WaxFluidSurfaceRenderer.MaxDepthRadiusScale);
            DrawLabel(normalStepPixelsText.Get(surfaceRenderer.NormalStepPixels, static v => $"法線間隔 {v}px（大きいほど滑らか）"));
            surfaceRenderer.NormalStepPixels = Mathf.RoundToInt(GUILayout.HorizontalSlider(
                surfaceRenderer.NormalStepPixels, 1f, WaxFluidSurfaceRenderer.MaxNormalStepPixels));
            GUILayout.EndHorizontal();
            if (!ShowingCutBuffers)
            {
                GUILayout.BeginHorizontal();
                DrawLabel(anisotropyStrengthText.Get(surfaceRenderer.AnisotropyStrength, static v => $"異方性 {v:F2}（0で球）"));
                surfaceRenderer.AnisotropyStrength = GUILayout.HorizontalSlider(surfaceRenderer.AnisotropyStrength, 0f, 1f);
                GUILayout.EndHorizontal();
            }
        }
    }
}
