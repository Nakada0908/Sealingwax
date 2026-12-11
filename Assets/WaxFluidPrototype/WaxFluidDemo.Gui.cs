using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Overall/close-view panel layout; controls and measurements are drawn by their partial files.
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<(int count, int offcuts)> doublePressMassText = new();
        private readonly PanelText<(int count, string amount)> stampMassText = new();
        private readonly PanelText<double> stampElapsedText = new();
        private readonly PanelText<float> stampTiltText = new();
        private readonly PanelText<float> stampOffsetText = new();
        private readonly PanelText<float> pressSpeedText = new();
        private readonly PanelText<float> grooveWidthText = new();
        private readonly PanelText<float> gapSettingText = new();
        private readonly PanelText<(float center, float edge)> gapText = new();
        private readonly PanelText<(float temperature, float solid, float viscosity)> closeTemperatureText = new();
        private readonly PanelText<float> raymarchColorSmoothingText = new();
        private readonly PanelText<float> raymarchColorCutoffText = new();
        private static readonly string ParticleSpacingText =
            $"粒子間隔 {WaxFluidSimulation.Spacing:F2}mm | 衝突半径 {WaxFluidSimulation.ParticleRadius:F2}mm";

        private GUISkin panelSkin;
        private GUIStyle wrappedLabelStyle;
        private readonly Dictionary<(string file, int line, int index), GUIContent> panelContent = new();
        private float scrollTop;
        private float scrollBottom;

        private void PreparePanelStyles()
        {
            if (panelSkin == GUI.skin) return;
            panelSkin = GUI.skin;
            wrappedLabelStyle = new GUIStyle(panelSkin.label) { wordWrap = true };
            statusStyle = new GUIStyle(panelSkin.label) { fontSize = 16 };
        }

        private Vector2 BeginPanelScroll(Vector2 scroll, float panelHeight)
        {
            scroll = GUILayout.BeginScrollView(scroll);
            // The area height is a conservative upper bound on the scroll viewport.
            scrollTop = scroll.y;
            scrollBottom = scroll.y + panelHeight;
            return scroll;
        }

        // One reusable content per call site, including a slot for each repeated section label.
        private GUIContent GetPanelContent(string text, string file, int line, int index)
        {
            var key = (file, line, index);
            if (!panelContent.TryGetValue(key, out GUIContent content))
            {
                content = new GUIContent();
                panelContent.Add(key, content);
            }
            content.text = text;
            return content;
        }

        private void DrawLabel(string text, GUIStyle style = null, bool useValueWidth = false, int index = 0,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            style ??= panelSkin.label;
            GUIContent content = GetPanelContent(text, file, line, index);
            Rect rect = useValueWidth
                ? GUILayoutUtility.GetRect(content, style, ValueLabelOptions)
                : GUILayoutUtility.GetRect(content, style);
            if (Event.current.type == EventType.Repaint && rect.yMax >= scrollTop && rect.yMin <= scrollBottom)
                GUI.Label(rect, content, style);
        }

        private bool DrawButton(string text, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            // GUILayout.Button still processes every event so its control IDs and mouse capture stay stable.
            return GUILayout.Button(GetPanelContent(text, file, line, 0));
        }

        private const int ValueLabelWidth = 210;
        private static readonly GUILayoutOption[] ValueLabelOptions = { GUILayout.Width(ValueLabelWidth) };

        private sealed class PanelText<T> where T : IEquatable<T>
        {
            private T value;
            private string text;

            internal string Get(T current, Func<T, string> format)
            {
                if (text == null || !value.Equals(current))
                {
                    value = current;
                    text = format(current);
                }
                return text;
            }
        }

        private void OnGUI()
        {
            PreparePanelStyles();
            if (closeView && startupError == null && fluid != null)
            {
                DrawCloseViewControls();
                return;
            }
            const float margin = 16f;
            const float panelGap = 16f;
            const float controlPanelWidth = 420f;
            float controlPanelHeight = meltingMode ? 920f : 960f;
            const float measurementPanelWidth = 500f;
            float measurementPanelHeight = meltingMode ? 970f : 1120f;
            float panelScale = Mathf.Min(1f,
                Screen.width / (controlPanelWidth + measurementPanelWidth + panelGap + margin * 2f),
                Screen.height / (Mathf.Max(controlPanelHeight, measurementPanelHeight) + margin * 2f));
            Matrix4x4 previousGuiMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(panelScale, panelScale, 1f)) * previousGuiMatrix;

            GUILayout.BeginArea(new Rect(margin, margin, controlPanelWidth, controlPanelHeight), GUI.skin.box);
            controlsScroll = BeginPanelScroll(controlsScroll, controlPanelHeight);
            if (startupError != null)
            {
                DrawLabel(startupError, wrappedLabelStyle);
            }
            else if (fluid != null)
            {
                DrawLabel("操作", statusStyle);
                GUILayout.BeginHorizontal();
                if (DrawButton(meltingMode ? "押印試験に切替" : "押印試験（選択中）"))
                {
                    SelectTrialMode(false);
                }
                if (DrawButton(meltingMode ? "溶かす試験（選択中）" : "溶かす試験に切替"))
                {
                    SelectTrialMode(true);
                }
                GUILayout.EndHorizontal();
                DrawThermalControls();
                DrawSolidificationControls();
                if (meltingMode)
                {
                    DrawMeltingControls();
                }
                else
                {
                    DrawTrappedAirControls(wrappedLabelStyle);
                    if (DoublePressActive)
                    {
                        DrawLabel(doublePressMassText.Get((fluid.Count, fluid.OffcutCount), static v =>
                            $"封蝋の蝋 {v.count * WaxBeadMelting.GramsPerParticle:F3}g／端材 {v.offcuts * WaxBeadMelting.GramsPerParticle:F3}g"));
                    }
                    else
                    {
                        DrawLabel(fluid.IsTrappedAirTrial ? "蝋：開放／閉塞の同量比較用 1.5g"
                            : fluid.IsSolidificationTrial ? "蝋：片面温め直し用の単色・固化蝋 1.5g"
                            : stampMassText.Get((fluid.Count, fluid.HasPouredInitialState ? "注いだ蝋" : lowAmount ? "少量" : "十分"),
                                static v => $"蝋：{v.amount} {v.count * WaxBeadMelting.GramsPerParticle:F3}g | {v.count:N0} 粒子"));
                        DrawLabel(fluid.IsTrappedAirTrial ? "初期色：赤0.6g・金0.9g（同じ物性）"
                            : fluid.IsSolidificationTrial ? "初期色：赤のみ（この試験の投入量は赤1.5g）"
                            : fluid.HasPouredInitialState
                            ? "赤と金：注いだときの色を引き継ぎ"
                            : "初期色：赤と金を左右に分離（同じ物性）");
                    }
                    GUILayout.BeginHorizontal();
                    if (DrawButton("1 蝋：十分"))
                    {
                        SelectAmount(false);
                    }
                    if (DrawButton("2 蝋：少量"))
                    {
                        SelectAmount(true);
                    }
                    GUILayout.EndHorizontal();
                    if (fluid.HasPouredInitialState)
                    {
                        DrawLabel("十分／少量を選ぶと従来の試験に戻ります。");
                    }
                    GUILayout.Space(4f);
                    DrawStampWorkControls();
                    DrawPowderControls();
                    DrawPenControls();
                    DrawLabel(stampElapsedText.Get(RoundDisplayTime(simulatedTime), static v => $"経過 {v:F1}秒"));
                    GUILayout.Space(4f);
                    GUILayout.BeginHorizontal();
                    DrawLabel(stampTiltText.Get(stampTiltDegrees, static v => $"傾き {v:F0}°"), useValueWidth: true);
                    if (DrawButton("Q 傾き－"))
                    {
                        AdjustStampTilt(-StampTiltStepDegrees);
                    }
                    if (DrawButton("E 傾き＋"))
                    {
                        AdjustStampTilt(StampTiltStepDegrees);
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    DrawLabel(stampOffsetText.Get(stampOffset, static v => $"押す位置 {v:F0}mm（仮）"), useValueWidth: true);
                    if (DrawButton("A 左へ"))
                    {
                        AdjustStampOffset(-StampOffsetStep);
                    }
                    if (DrawButton("D 右へ"))
                    {
                        AdjustStampOffset(StampOffsetStep);
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    DrawLabel(pressSpeedText.Get(PressSpeeds[pressSpeedIndex], static v => $"押す速さ {v:F0}mm/s"), useValueWidth: true);
                    if (DrawButton("S 速さ"))
                    {
                        CyclePressSpeed();
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    DrawLabel(grooveWidthText.Get(fluid.GrooveWidth, static v => $"溝 幅{v:F1}×深さ{WaxFluidSimulation.GrooveDepth:F1}mm"), useValueWidth: true);
                    if (DrawButton("G 溝幅"))
                    {
                        CycleGrooveWidth();
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    DrawLabel(gapSettingText.Get(LoweredStampHeights[gapIndex], static v => $"最小隙間設定 {v:F1}mm（仮）"), useValueWidth: true);
                    if (DrawButton("B 隙間"))
                    {
                        CycleGap();
                    }
                    GUILayout.EndHorizontal();
                    DrawLabel(gapText.Get((stampHeight, CurrentHeadPlaneMinimumGap),
                        static v => $"隙間 中央 {v.center:F2}／平面端 {v.edge:F2}mm"));
                }
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                DrawLabel(surfaceMode ? SurfaceMethodLabel : "粒子表示", useValueWidth: true);
                if (DrawButton(surfaceMode ? "F 粒子表示" : "F 表面表示"))
                {
                    ToggleDisplayMode();
                }
                GUILayout.EndHorizontal();
                DrawSurfaceMethodButton();
                if (DrawButton("X 近接確認（筋・押し跡・気泡）"))
                {
                    ToggleCloseView();
                }
                DrawLabel(ParticleSpacingText);
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                if (DrawButton("R リセット"))
                {
                    ResetTrial();
                }
                if (DrawButton(paused ? "P 再開" : "P 一時停止"))
                {
                    TogglePause();
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (DrawButton(topView ? "V 斜め視点" : "V 真上視点"))
                {
                    ToggleCamera();
                }
                if (!meltingMode && DrawButton(showHead ? "H ヘッドを隠す" : "H ヘッドを表示"))
                {
                    ToggleHead();
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            if (startupError == null && fluid != null)
            {
                float measurementPanelX = Screen.width / panelScale - margin - measurementPanelWidth;
                GUILayout.BeginArea(new Rect(measurementPanelX, margin, measurementPanelWidth, measurementPanelHeight), GUI.skin.box);
                measurementsScroll = BeginPanelScroll(measurementsScroll, measurementPanelHeight);
                if (meltingMode)
                {
                    DrawMeltingMass(wrappedLabelStyle);
                }
                else
                {
                    DrawLabel("蝋の流体試作 02-3 計測", statusStyle);
                    DrawFrameTimingStatus();
                }
                GUILayout.Space(4f);
                DrawColorTotals(wrappedLabelStyle);
                GUILayout.Space(4f);
                DrawBubbleStatus(wrappedLabelStyle);
                GUILayout.Space(4f);
                DrawThermalStatus(wrappedLabelStyle);
                if (!meltingMode) DrawHeadReleaseStatus(wrappedLabelStyle);
                if (!meltingMode) DrawTrappedAirStatus(wrappedLabelStyle);
                GUILayout.Space(4f);
                DrawFrameMeasurementButton();
                DrawLabel(meltingMode
                    ? "押印試験へは注いだ蝋の位置・量を引き継ぎます。R／溶かす試験への切替：空のスプーンに戻す。"
                    : DoublePressActive
                        ? "二度押しは固化までヘッドを下げたまま冷却します。R：最初の押印に戻す。"
                        : "押し切ると自動停止・ヘッド非表示。冷やすボタンで待ち、上げるボタンで離型。R：同じ設定で再実行。", wrappedLabelStyle);
                if (!meltingMode)
                {
                    DrawLabel("試験・表示設定の変更で300フレーム分の計測をクリアします。", wrappedLabelStyle);
                }
                if (SurfaceDisplayError != null)
                {
                    DrawLabel(SurfaceDisplayError, wrappedLabelStyle);
                }
                GUILayout.EndScrollView();
                GUILayout.EndArea();
            }

            GUI.matrix = previousGuiMatrix;
        }

        private void DrawFrameMeasurementButton()
        {
            if (!DrawButton("M 計測結果を出す")) return;
            DumpMeasurement("manual");
            ResetMeasurements();
        }

        private string SurfaceMethodLabel => useDensityRaymarch ? "表面表示（レイマーチ）" : "表面表示（スプラッティング）";

        private void DrawSurfaceMethodButton()
        {
            if (DrawButton(useDensityRaymarch ? "表面表示（スプラッティング）へ" : "表面表示（レイマーチ）へ"))
                ToggleSurfaceMethod();
        }

        private void DrawCloseViewControls()
        {
            const float width = 640f;
            const float height = 490f;
            float scale = Mathf.Min(1f, Screen.width / (width + 32f), Screen.height / (height + 32f));
            Matrix4x4 previousGuiMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f)) * previousGuiMatrix;
            GUILayout.BeginArea(new Rect((Screen.width / scale - width) * 0.5f, 16f, width, height), GUI.skin.box);
            closeControlsScroll = BeginPanelScroll(closeControlsScroll, height);
            DrawLabel("近接確認：筋・押し跡・気泡。注ぐ・押す設定は全体表示に戻して操作できます。");
            DrawLabel(closeTemperatureText.Get((fluid.Temperature, fluid.SolidFraction, fluid.AverageViscosity),
                static v => $"蝋の平均温度（仮）{v.temperature:F1}℃／固化 {v.solid:P1}／平均粘度（仮）{v.viscosity:F3}"));
            if (!meltingMode)
            {
                DrawStampWorkControls();
                DrawPowderControls();
                DrawPenControls();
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

            GUILayout.BeginHorizontal();
            DrawLabel($"密度しきい値 {threshold:F2}");
            threshold = GUILayout.HorizontalSlider(threshold, WaxDensityFieldRenderer.MinThreshold, WaxDensityFieldRenderer.MaxThreshold);
            DrawLabel($"レイマーチ {steps}ステップ");
            steps = Mathf.RoundToInt(GUILayout.HorizontalSlider(steps, WaxDensityFieldRenderer.MinSteps, WaxDensityFieldRenderer.MaxSteps));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawLabel($"密度ぼかし強さ {strength:F2}");
            strength = GUILayout.HorizontalSlider(strength, 0f, 1f);
            DrawLabel($"密度ぼかし半径 {radius:F3} mm");
            radius = GUILayout.HorizontalSlider(radius, WaxDensityFieldRenderer.MinBlurRadius, WaxDensityFieldRenderer.MaxBlurRadius);
            GUILayout.EndHorizontal();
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
            DrawLabel($"エッジ保持の強さ {edgeStrength:F2}");
            edgeStrength = GUILayout.HorizontalSlider(edgeStrength, 0f, 1f);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = enabled && edgePreserving && edgeStrength > 0f && strength > 0f;
            if (DrawButton(rimRounding ? "ふちの平滑化 オン" : "ふちの平滑化 オフ"))
                rimRounding = !rimRounding;
            GUI.enabled &= rimRounding;
            DrawLabel($"ふち幅 {rimWidth:F2} mm");
            rimWidth = GUILayout.HorizontalSlider(rimWidth, WaxDensityFieldRenderer.MinRimWidth, WaxDensityFieldRenderer.MaxRimWidth);
            DrawLabel($"ふちの強さ {rimStrength:F2}");
            rimStrength = GUILayout.HorizontalSlider(rimStrength, 0f, 1f);
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            if (threshold == densityRenderer.DensityThreshold && steps == densityRenderer.RaymarchSteps
                && radius == densityRenderer.BlurRadius && strength == densityRenderer.BlurStrength
                && edgePreserving == densityRenderer.UseEdgePreservingBlur
                && edgeStrength == densityRenderer.EdgePreservationStrength
                && rimRounding == densityRenderer.UseRimRounding && rimWidth == densityRenderer.RimWidth
                && rimStrength == densityRenderer.RimStrength && colorSmoothing == densityRenderer.ColorSmoothing
                && colorCutoff == densityRenderer.ColorCutoff) return;
            densityRenderer.DensityThreshold = threshold;
            densityRenderer.RaymarchSteps = steps;
            densityRenderer.BlurRadius = radius;
            densityRenderer.BlurStrength = strength;
            densityRenderer.UseEdgePreservingBlur = edgePreserving;
            densityRenderer.EdgePreservationStrength = edgeStrength;
            densityRenderer.UseRimRounding = rimRounding;
            densityRenderer.RimWidth = rimWidth;
            densityRenderer.RimStrength = rimStrength;
            densityRenderer.ColorSmoothing = colorSmoothing;
            densityRenderer.ColorCutoff = colorCutoff;
            ResetMeasurements();
        }

        private void DrawSplattingControls()
        {
            GUILayout.BeginHorizontal();
            DrawLabel($"曲率フロー {surfaceRenderer.CurvatureIterations}回");
            surfaceRenderer.CurvatureIterations = Mathf.RoundToInt(GUILayout.HorizontalSlider(
                surfaceRenderer.CurvatureIterations, 0f, WaxFluidSurfaceRenderer.MaxCurvatureIterations));
            DrawLabel($"深度半径 {surfaceRenderer.DepthRadiusScale:F2}倍");
            surfaceRenderer.DepthRadiusScale = GUILayout.HorizontalSlider(
                surfaceRenderer.DepthRadiusScale, 1f, WaxFluidSurfaceRenderer.MaxDepthRadiusScale);
            DrawLabel($"法線間隔 {surfaceRenderer.NormalStepPixels}px（大きいほど滑らか）");
            surfaceRenderer.NormalStepPixels = Mathf.RoundToInt(GUILayout.HorizontalSlider(
                surfaceRenderer.NormalStepPixels, 1f, WaxFluidSurfaceRenderer.MaxNormalStepPixels));
            GUILayout.EndHorizontal();
            if (!ShowingCutBuffers)
            {
                GUILayout.BeginHorizontal();
                DrawLabel($"異方性 {surfaceRenderer.AnisotropyStrength:F2}（0で球）");
                surfaceRenderer.AnisotropyStrength = GUILayout.HorizontalSlider(surfaceRenderer.AnisotropyStrength, 0f, 1f);
                GUILayout.EndHorizontal();
            }
        }
    }
}
