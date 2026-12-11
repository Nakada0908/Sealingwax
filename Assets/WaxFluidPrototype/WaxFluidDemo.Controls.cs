using System.Runtime.CompilerServices;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Operation panels for head release, surface finishing, melting, thermal settings and reheating.
    public sealed partial class WaxFluidDemo
    {
        private readonly PanelText<float> releaseSpeedText = new();
        private readonly PanelText<(double time, bool paused)> meltingElapsedText = new();
        private readonly PanelText<float> stirringSpeedText = new();
        private readonly PanelText<float> spoonTiltText = new();
        private readonly PanelText<float> pourOffsetText = new();
        private readonly PanelText<float> temperatureLimitText = new();
        private readonly PanelText<float> heatingExchangeText = new();
        private readonly PanelText<float> spoonDampingText = new();
        private readonly PanelText<float> colorDiffusionText = new();
        private readonly PanelText<float> colorStirringExchangeText = new();
        private readonly PanelText<float> addedGlitterAmountText = new();
        private readonly PanelText<float> glitterBrightnessText = new();
        private readonly PanelText<float> glitterTransmissionDepthText = new();
        private readonly PanelText<float> glitterAuroraShiftText = new();
        private readonly PanelText<float> powderRadiusText = new();

        private static double RoundDisplayTime(float time) => System.Math.Round(time, 1);

        private string imprintMeasurement;

        private void DrawHeadReleaseControls()
        {
            GUILayout.BeginHorizontal();
            if (DrawButton(pressed ? "Space ヘッドを上げる" : "Space ヘッドを押す")) TogglePress();
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && pressed && fullPressAt >= 0f;
            if (DrawButton("下げたまま冷やす"))
            {
                paused = false;
                accumulator = 0f;
                showHead = true;
                ResetMeasurements();
            }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
            if (DrawButton(releaseSpeedText.Get(PressSpeeds[releaseSpeedIndex], static v => $"上げる速さ {v:F0}mm/s（仮・切替）")))
            {
                releaseSpeedIndex = (releaseSpeedIndex + 1) % PressSpeeds.Length;
                ResetMeasurements();
            }
            GUI.enabled = enabled && !pressed && !releasing && fullPressAt >= 0f && fluid.CanReleaseHead;
            if (DrawButton("固まった刻印の凹凸を計測"))
            {
                // Only read back positions on explicit request, after cooling and release.
                var profile = WaxImprintProfile.Read(fluid, cutImprintOffset ?? stampOffset, cutImprintTilt * Mathf.Deg2Rad);
                imprintMeasurement = profile.Summary;
            }
            GUI.enabled = enabled;
            if (imprintMeasurement != null) DrawLabel(imprintMeasurement);
        }

        private bool CanApplySurfaceCoating => !meltingMode && !pressed && !releasing && fullPressAt >= 0f
            && stampHeight >= RaisedStampHeight && fluid.ReheatSide == 0 && fluid.CanReleaseHead
            && !ShowingCutBuffers && densityRenderer.Error == null;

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
                // Confirm the phase on demand because the panel's thermal summary can lag.
                fluid.ReadThermalSummary();
                if (CanApplySurfaceCoating)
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
                // Recheck solidification and read the imprint profile once on application.
                fluid.ReadThermalSummary();
                if (CanApplySurfaceCoating && cutImprintHeight is float height)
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

        private void DrawMeltingControls()
        {
            DrawLabel("ビーズ5粒＝1シール分 1.5g（1粒0.3g）");
            DrawLabel("初期色：赤2粒・金3粒を隣り合わせ（同じ物性）");
            bool previousEnabled = GUI.enabled;
            GUI.enabled = previousEnabled && !beadMelting.HasBatch;
            DrawLabel(addedGlitterAmountText.Get(addedGlitterGrams, static grams => $"追加ラメ（1回 {grams:F3} g）"));
            GUILayout.BeginHorizontal();
            DrawAddedGlitterChoice(WaxGlitterKind.None, "なし", "なし（選択中）");
            DrawAddedGlitterChoice(WaxGlitterKind.Gold, "金", "金（選択中）");
            DrawAddedGlitterChoice(WaxGlitterKind.Silver, "銀", "銀（選択中）");
            DrawAddedGlitterChoice(WaxGlitterKind.Aurora, "オーロラ", "オーロラ（選択中）");
            GUILayout.EndHorizontal();
            if (DrawButton("ビーズを入れる（5粒）") && PrepareBeadBatch())
            {
                UpdateTrialPresentation();
                ResetMeasurements();
            }
            GUI.enabled = previousEnabled && beadMelting.HasBatch;
            if (DrawButton(beadMelting.Heating ? "加熱を止める" : "加熱する"))
            {
                beadMelting.Heating = !beadMelting.Heating;
                ResetMeasurements();
            }
            GUI.enabled = previousEnabled;
            DrawLabel("投入は1回分まで。入れ直すときはリセット。");
            DrawLabel(meltingElapsedText.Get((RoundDisplayTime(simulatedTime), paused),
                static v => $"経過 {v.time:F1}秒{(v.paused ? "（一時停止中）" : "")}"));
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (DrawButton(stirring ? "C 混ぜるのを止める" : "C 混ぜる"))
            {
                ToggleStirring();
            }
            if (DrawButton("S 混ぜる速さを切り替え"))
            {
                CycleStirringSpeed();
            }
            GUILayout.EndHorizontal();
            DrawLabel(stirringSpeedText.Get(stirringSpeed, static v => $"混ぜる速さ {v:F2} rad/s"));
            SetStirringSpeed(GUILayout.HorizontalSlider(stirringSpeed, MinimumStirringSpeed, MaximumStirringSpeed));
            DrawLabel(spoonTiltText.Get(spoonTiltDegrees, static v => $"スプーンの傾き（仮）：{v:F0}°"));
            GUILayout.BeginHorizontal();
            if (DrawButton("Q 傾き－"))
            {
                AdjustSpoon(-SpoonTiltStepDegrees, 0f);
            }
            if (DrawButton("E 傾き＋"))
            {
                AdjustSpoon(SpoonTiltStepDegrees, 0f);
            }
            if (DrawButton("Z 水平に戻す"))
            {
                AdjustSpoon(-spoonTiltDegrees, 0f);
            }
            GUILayout.EndHorizontal();
            DrawLabel(pourOffsetText.Get(pourOffset, static v => $"注ぐ位置のずらし（仮）：{v:F0}mm"));
            GUILayout.BeginHorizontal();
            if (DrawButton("A 注ぐ位置を左へ"))
            {
                AdjustSpoon(0f, -PourOffsetStep);
            }
            if (DrawButton("D 注ぐ位置を右へ"))
            {
                AdjustSpoon(0f, PourOffsetStep);
            }
            GUILayout.EndHorizontal();
            DrawLabel("傾ける角度・時間で量を調整。水平に戻すと止まります。");
            GUILayout.Space(4f);
        }

        private void DrawAddedGlitterChoice(WaxGlitterKind kind, string label, string selectedLabel,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            if (DrawButton(addedGlitterKind == kind ? selectedLabel : label, file, line)) addedGlitterKind = kind;
        }

        private void DrawGlitterReflectionControls()
        {
            float strength = densityRenderer.GlitterBrightness;
            float depth = densityRenderer.GlitterTransmissionDepth;
            float aurora = densityRenderer.GlitterAuroraShift;
            strength = DrawTuningSlider(glitterBrightnessText.Get(strength, static v => $"ラメの反射の強さ {v:F2}"), strength, 0f, 1f);
            depth = DrawTuningSlider(glitterTransmissionDepthText.Get(depth, static v => $"内部のラメが透ける深さ {v:F2} mm"),
                depth, 0f, WaxGlitter.MaxTransmissionDepth);
            aurora = DrawTuningSlider(glitterAuroraShiftText.Get(aurora, static v => $"オーロラの色変化 {v:F2}"), aurora, 0f, 1f);
            if (strength == densityRenderer.GlitterBrightness && depth == densityRenderer.GlitterTransmissionDepth
                && aurora == densityRenderer.GlitterAuroraShift) return;
            densityRenderer.GlitterBrightness = strength;
            densityRenderer.GlitterTransmissionDepth = depth;
            densityRenderer.GlitterAuroraShift = aurora;
            ResetMeasurements();
        }

        private bool PrepareBeadBatch()
        {
            WaxGlitterBlend blend = fluid.Kind switch
            {
                WaxKind.Runny => runnyGlitter,
                WaxKind.GlitterTenacious => glitterTenaciousBlend,
                _ => tenaciousGlitter
            };
            if (!beadMelting.AddBatch(blend, addedGlitterKind, addedGlitterGrams)) return false;
            if (densityRenderer.Error == null && (blend.UnitsPerBead != Vector3Int.zero
                || (addedGlitterKind != WaxGlitterKind.None && addedGlitterGrams > 0f)))
            {
                useDensityRaymarch = true;
                surfaceMode = true;
            }
            return true;
        }

        private void DrawThermalControls()
        {
            DrawLabel("05-1 温度と粘度（すべて仮設定）");
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && (!meltingMode || !beadMelting.HasBatch);
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.Kind == WaxKind.Runny ? "サラサラな蝋（選択中）" : "サラサラな蝋"))
                SelectWaxKind(WaxKind.Runny);
            if (DrawButton(fluid.Kind == WaxKind.Tenacious ? "粘り強い蝋（選択中）" : "粘り強い蝋"))
                SelectWaxKind(WaxKind.Tenacious);
            GUILayout.EndHorizontal();
            if (DrawButton(fluid.Kind == WaxKind.GlitterTenacious ? "ラメ入りの粘り強い蝋（選択中）" : "ラメ入りの粘り強い蝋"))
                SelectWaxKind(WaxKind.GlitterTenacious);
            GUI.enabled = enabled;
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.BaseKind == WaxBaseKind.Marble ? "大理石（選択中）" : "大理石"))
                SelectBaseKind(WaxBaseKind.Marble);
            if (DrawButton(fluid.BaseKind == WaxBaseKind.SiliconeMat ? "シリコンマット（選択中）" : "シリコンマット"))
                SelectBaseKind(WaxBaseKind.SiliconeMat);
            GUILayout.EndHorizontal();
            float temperatureLimit = DrawTuningSlider(temperatureLimitText.Get(fluid.TemperatureLimit,
                static v => $"温度上限 {v:F1}℃"), fluid.TemperatureLimit, WaxThermalModel.InitialWaxTemperature,
                WaxThermalModel.MaximumTemperatureLimit);
            if (temperatureLimit != fluid.TemperatureLimit)
            {
                fluid.SetTemperatureLimit(temperatureLimit);
                beadMelting.TemperatureLimit = fluid.TemperatureLimit;
                ResetMeasurements();
            }
            if (meltingMode)
            {
                float heating = DrawTuningSlider(heatingExchangeText.Get(beadMelting.HeatingExchange,
                    static v => $"スプーン加熱速度 {v:F2}/秒"), beadMelting.HeatingExchange, 0.35f, 0.9f);
                float damping = DrawTuningSlider(spoonDampingText.Get(fluid.SpoonCorrectionDamping,
                    static v => $"粒子補正の減衰（水平時） {v:F2}"), fluid.SpoonCorrectionDamping, 0f, 1f);
                if (heating != beadMelting.HeatingExchange || damping != fluid.SpoonCorrectionDamping)
                {
                    beadMelting.HeatingExchange = heating;
                    fluid.SetSpoonCorrectionDamping(damping);
                    ResetMeasurements();
                }
            }
            float diffusion = DrawTuningSlider(colorDiffusionText.Get(fluid.ColorDiffusion,
                static v => $"色の拡散 {v:F3}/秒"), fluid.ColorDiffusion, 0f, 0.10f);
            float stirring = DrawTuningSlider(colorStirringExchangeText.Get(fluid.ColorStirringExchange,
                static v => $"撹拌時の色交換（加算） {v:F2}/秒"), fluid.ColorStirringExchange, 0f, 12f);
            if (diffusion != fluid.ColorDiffusion || stirring != fluid.ColorStirringExchange)
            {
                fluid.SetColorExchange(diffusion, stirring);
                ResetMeasurements();
            }
        }

        private float DrawTuningSlider(string label, float value, float minimum, float maximum,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            GUILayout.BeginHorizontal();
            DrawLabel(label, useValueWidth: true, file: file, line: line);
            value = GUILayout.HorizontalSlider(value, minimum, maximum);
            GUILayout.EndHorizontal();
            return value;
        }

        private void DrawSolidificationControls()
        {
            DrawLabel("05-2 固まり方（仮設定）");
            if (DrawButton("単色の固化蝋を用意（赤1.5g・片面試験）"))
            {
                meltingMode = false;
                fluid.ResetSolidificationTrial();
                stampTiltDegrees = 0f;
                stampOffset = 0f;
                gapIndex = 0;
                grooveWidthIndex = 0;
                fluid.SetGrooveWidth(GrooveWidths[grooveWidthIndex]);
                UpdateGrooveGuide();
                ResetTrial();
                if (SurfaceDisplayError == null) surfaceMode = true;
            }
            DrawReheatButtons();
            DrawLabel("世界の中心で左右を分け、注いだ蝋だけを照射。");
            DrawLabel("片面を温める→押す→加熱を止めて再開→冷やす。");
            DrawLabel("待ち時間比較：十分／少量で、待ってから押す。");
        }

        private void DrawReheatButtons()
        {
            GUILayout.BeginHorizontal();
            if (DrawButton(fluid.ReheatSide < 0 ? "左半分を加熱中" : "左半分を温める")) StartReheating(-1);
            if (DrawButton(fluid.ReheatSide > 0 ? "右半分を加熱中" : "右半分を温める")) StartReheating(1);
            if (DrawButton("温め直しを止める"))
            {
                fluid.SetReheating(0);
                ResetMeasurements();
            }
            GUILayout.EndHorizontal();
        }
    }
}
