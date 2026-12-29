using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sealingwax.Prototype
{
    // Measurement/status labels, sampling conditions and console records.
    public sealed partial class WaxFluidDemo
    {
        private string ReleaseReadiness => fluid.CanReleaseHead ? "離型の目安：到達" : "離型の目安：未到達";
        private float ReleaseThreshold => DoublePressActive ? 1f : fluid.HeadReleaseSolidFraction;
        private (float total, float? contact, float threshold)? lastReleaseSolidification;
        private readonly PanelText<(float total, float? contact, float threshold)> releaseSolidificationText = new();
        private string ReleaseSolidification => releaseSolidificationText.Get(
            (fluid.SolidFraction, fluid.HeadContactSolidFraction, ReleaseThreshold), static v =>
                $"全体固化 {v.total:P1}（目安 {v.threshold:P0}）／ヘッド接触層の固化 {v.contact?.ToString("P1") ?? "—"}");

        private static string WaxKindLabel(WaxKind kind) => kind switch
        {
            WaxKind.Runny => "サラサラな蝋",
            WaxKind.Tenacious => "粘り強い蝋",
            WaxKind.GlitterTenacious => "ラメ入りの粘り強い蝋",
            WaxKind.Sunflower => "ヒマワリワックス",
            WaxKind.GlueGun => "透明グルースティック",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        private string HeadReleaseSettings => $"{WaxKindLabel(fluid.Kind)}／"
            + $"{(fluid.BaseKind == WaxBaseKind.Marble ? "大理石" : "シリコンマット")}／{fluid.Count * fluid.ParticleGrams:F3}g／"
            + $"台の初温 {fluid.BaseInitialTemperature:F1}℃・離型時 {fluid.BaseTemperature:F2}℃／"
            + $"押す {PressSpeeds[pressSpeedIndex]:F0}・上げる {PressSpeeds[releaseSpeedIndex]:F0}mm/s／押し始め {pressInitialTemperature:F1}℃／"
            + $"{(fluid.UsesPatternStamp ? StampPatternName : $"溝幅 {fluid.GrooveWidth:F1}")}・隙間 {LoweredStampHeights[gapIndex]:F1}・位置 {stampOffset:F2}mm／傾き {stampTiltDegrees:F2}度／"
            + $"温め直し {(fluid.ReheatSide == 0 ? "切" : fluid.ReheatSide < 0 ? "左" : "右")}";

        private const float FrameTimingDisplayInterval = 0.2f;
        private float nextFrameTimingDisplay;
        private string frameTimingText;
        private readonly PanelText<(int width, int height, float scale)> resolutionText = new();
        private readonly PanelText<int> particleCountText = new();
        private readonly PanelText<float> waxTemperatureText = new();
        private readonly PanelText<float> baseTemperatureText = new();
        private readonly PanelText<(double spoon, double beads, float melt)> spoonTemperatureText = new();
        private readonly PanelText<(string kind, float melt, float solid, float remelt)> thermalThresholdsText = new();
        private readonly PanelText<float> viscosityText = new();
        private readonly PanelText<(int solid, int count, float fraction)> solidificationText = new();
        private readonly PanelText<(int side, float limit)> reheatText = new();
        private readonly PanelText<(float temperature, string readiness)> pouredTemperatureText = new();
        private readonly PanelText<(float elapsed, float temperature)> firstPourTimingText = new();
        private readonly PanelText<(decimal input, decimal solid, int count, int poured, int outsideTray, int discarded, int solidCount, bool heating, bool paused, int portionsPerBead, decimal particleGrams)> meltingMassText = new();
        private readonly PanelText<(WaxColorTotals expected, WaxColorTotals error, decimal particleGrams)> colorTotalsText = new();
        private readonly PanelText<(double elapsed, double wait)> releaseTimingText = new();

        private static readonly string HeadReleaseGuideText =
            $"ヘッド接触層が完全に固まり、全体の固化率が目安に達するか、注いだ蝋の平均が{WaxFluidSimulation.HeadReleaseTemperatureCeiling:F0}℃以下になると離型の目安です。100%設定は全粒子で判定します。";
        private static readonly string ThermalGuideText =
            $"押印目安 {WaxThermalModel.StampReadyMaximum:F0}～{WaxThermalModel.StampReadyMinimum:F0}℃のうち固化温度を上回る範囲。経過秒数で冷却を比較できます。目安による操作制限はありません。\n"
            + $"室温・ヘッド {WaxThermalModel.AmbientTemperature:F0}℃。温度は約0.2秒ごとに計測し、表示には遅れがあります。";
        private string beadMassGuideText;
        private string BeadMassGuideText => beadMassGuideText ??=
            $"1ビーズ＝{fluid.PortionsPerBead}粒子／1粒子＝{fluid.ParticleGrams:G4}g\n"
            + "未融解ビーズ＋スプーン残量＋注いだ量＋トレイ外落下中＋廃棄＝投入量。固まっても同じ粒子で量を保持。内訳は約0.2秒ごとに計測。";

        private void DrawMeasurementSummary()
        {
            GUILayout.BeginHorizontal();
            DrawSummaryValue("粒子数", particleCountText.Get(fluid.ActiveCount, static count => $"{count:N0}"));
            DrawSummaryValue("蝋の平均温度（全体）", fluid.ActiveCount > 0
                ? waxTemperatureText.Get(fluid.Temperature, static temperature => $"{temperature:F1} ℃")
                : "—");
            GUILayout.EndHorizontal();
        }

        private void DrawSummaryValue(string label, string value)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(label, summaryLabelStyle);
            GUILayout.Label(value, summaryValueStyle);
            GUILayout.EndVertical();
        }

        private void DrawFrameTimingStatus()
        {
            if (Event.current.type == EventType.Layout && (frameTimingText == null || Time.unscaledTime >= nextFrameTimingDisplay))
            {
                nextFrameTimingDisplay = Time.unscaledTime + FrameTimingDisplayInterval;
                var timing = frameWindow.Summarize();
                string margin = frameWindow.Count > 0 ? (WaxFluidFrameWindow.BudgetMs - timing.p95).ToString("F2") : "--";
                frameTimingText = $"フレーム時間 ({frameWindow.Count}/{WaxFluidFrameWindow.Capacity})：中央値 {timing.median:F2}／p95 {timing.p95:F2}ms\n"
                    + resolutionText.Get((demoCamera.pixelWidth, demoCamera.pixelHeight, RenderScale),
                        static v => $"{v.width}×{v.height} | レンダースケール {v.scale:F2}")
                    + $"\n60fps目標の余裕（p95）：{margin}ms（待ち時間含む）";
            }
            // Keep the same layout entry if an input event reset the window since Layout.
            DrawLabel(frameTimingText ?? "", wrappedLabelStyle);
        }

        private void DrawHeadReleaseStatus(GUIStyle wrappedLabelStyle, bool compact = false)
        {
            DrawLabel("ヘッドを外すタイミング（05-3・仮）", compact ? null : statusStyle);
            DrawLabel(blockedBySolid ? "蝋が固まっているため、これ以上押せません"
                : pressBeganAt < 0f ? "まだ押していません。"
                : pressed ? releaseTimingText.Get((Math.Round(simulatedTime - pressBeganAt, 2),
                    fullPressAt < 0f ? -1d : Math.Round(simulatedTime - fullPressAt, 2)),
                    static v => v.wait < 0d ? $"押し始めから {v.elapsed:F2}秒／押し途中"
                        : $"押し始めから {v.elapsed:F2}秒／押し切り後の待ち時間 {v.wait:F2}秒")
                : releasing ? "ヘッドを上げています。" : "ヘッドを上げ終わりました。", wrappedLabelStyle);
            if (pressed)
            {
                if (!fluid.CanLiftHead) DrawLabel("固化待ち", wrappedLabelStyle);
                DrawLabel(ReleaseReadiness, wrappedLabelStyle);
                DrawLabel(ReleaseSolidification, wrappedLabelStyle);
            }
            if (!compact)
            {
                DrawLabel(HeadReleaseGuideText, wrappedLabelStyle);
                DrawLabel("液体は下面付近から最大2mm引きずられ、離れた後に流れます。固化粒子は位置と色を保持します（仮）。", wrappedLabelStyle);
                DrawLabel("直近の離型開始記録（リセット後も保持）：", wrappedLabelStyle);
                DrawLabel(lastReleaseRecord ?? "まだ記録がありません。", wrappedLabelStyle);
                DrawLabel("設定を選んでリセット→押す→待つ→上げる。記録はコンソールにも残ります。", wrappedLabelStyle);
            }
        }

        private void DrawThermalStatus(GUIStyle wrappedLabelStyle)
        {
            DrawLabel("温度・粘度と固まり方（05-1／05-2・仮）", statusStyle);
            DrawLabel(baseTemperatureText.Get(fluid.BaseTemperature, static v => $"台の温度（全体） {v:F2}℃"));
            if (fluid.ThermalPouredCount > 0)
            {
                string readiness = fluid.PouredTemperature > WaxThermalModel.StampReadyMaximum ? "まだ熱い"
                    : fluid.PouredTemperature <= fluid.SolidificationTemperature ? "固化温度以下（固化割合も確認）"
                    : fluid.PouredTemperature >= WaxThermalModel.StampReadyMinimum ? "押し頃" : "冷却中（固化割合も確認）";
                DrawLabel(pouredTemperatureText.Get((fluid.PouredTemperature, readiness),
                    static v => $"注いだ蝋の平均温度 {v.temperature:F1}℃／{v.readiness}"), wrappedLabelStyle);
            }
            if (meltingMode)
                DrawLabel(spoonTemperatureText.Get((Math.Round(beadMelting.SpoonTemperature, 1),
                    Math.Round(beadMelting.Temperature, 1), fluid.MeltingTemperature),
                    static v => $"スプーンの温度 {v.spoon:F1}℃／ビーズの温度 {v.beads:F1}℃（融点 {v.melt:F0}℃）"), wrappedLabelStyle);
            if (firstPourAt is float pourAt && spoonHeatingStoppedAt is float heatStoppedAt
                && spoonTemperatureAtFirstPour is float pourTemperature)
                DrawLabel(firstPourTimingText.Get((pourAt - heatStoppedAt, pourTemperature),
                    static v => $"加熱停止から初流出の観測まで {v.elapsed:F2}秒／観測時のスプーン {v.temperature:F1}℃"));
            DrawLabel(fluid.ActiveCount > 0
                ? viscosityText.Get(fluid.AverageViscosity, static v => $"蝋の平均粘度 {v:F3}")
                : "蝋の温度・粘度：まだ粒子がありません。");
            DrawLabel(solidificationText.Get((fluid.SolidCount, fluid.ActiveCount, fluid.SolidFraction),
                static v => $"固まった粒子 {v.solid:N0}／{v.count:N0}（{v.fraction:P1}）"));
            DrawLabel(thermalThresholdsText.Get((WaxKindLabel(fluid.Kind), fluid.MeltingTemperature,
                fluid.SolidificationTemperature, fluid.RemeltingTemperature),
                static v => $"{v.kind}　融点 {v.melt:F0}℃／固化 {v.solid:F0}℃以下／再流動 {v.remelt:F0}℃以上（仮）"), wrappedLabelStyle);
            DrawLabel(reheatText.Get((fluid.ReheatSide, fluid.TemperatureLimit), static v =>
                $"片面温め直し：{(v.side == 0 ? "切" : v.side < 0 ? "左半分" : "右半分")}／熱源 {v.limit:F1}℃（仮）"));
            DrawLabel("固化部は押しても固定。スプーン内では形を保ってスプーンに追従します。\n"
                + "ヘッドは直下の固化蝋に触れると止まります。\n"
                + "粘度係数は大きいほど流れにくい（無次元）。", wrappedLabelStyle);
            DrawLabel(ThermalGuideText, wrappedLabelStyle);
        }

        private void DrawMeltingMass(GUIStyle wrappedLabelStyle)
        {
            DrawLabel("蝋の量と内訳（03-2）", statusStyle);
            DrawLabel(meltingMassText.Get((beadMelting.InputGrams, beadMelting.SolidGrams, fluid.Count,
                fluid.PouredCount, fluid.OutsideTrayCount, fluid.DiscardedCount, fluid.SolidCount, beadMelting.Heating, paused, fluid.PortionsPerBead, fluid.ParticleGrams), static v =>
            {
                decimal liquid = WaxBeadMelting.GramsPerBead * v.count / v.portionsPerBead;
                decimal poured = v.poured * v.particleGrams;
                decimal outsideTray = v.outsideTray * v.particleGrams;
                decimal discarded = v.discarded * v.particleGrams;
                decimal total = v.solid + liquid;
                decimal difference = total - v.input;
                return $"投入量：{v.input:F3} g\n未融解のビーズ：{v.solid:F3} g\n"
                    + $"スプーンに残った量（固化蝋も含む）：{liquid - poured - outsideTray:F3} g\n注いだ量（落下中を含む）：{poured:F3} g\n"
                    + $"トレイ外落下中：{outsideTray - discarded:F3} g／廃棄：{discarded:F3} g\n"
                    + $"粒子化した蝋（廃棄を含む）：{liquid:F3} g（うち廃棄 {discarded:F3} g、固化 {v.solidCount * v.particleGrams:F3} g）\n"
                    + $"合計：{total:F3} g（{(Math.Abs(difference) < 0.0005m ? "投入量と一致" : "投入量と不一致")}）\n投入量との差：{difference:F3} g\n"
                    + $"加熱：{(v.heating ? "入" : "切")}／{(v.paused ? "一時停止中" : "進行中")}";
            }), wrappedLabelStyle);
            DrawLabel(BeadMassGuideText, wrappedLabelStyle);
        }

        private void DrawColorTotals(GUIStyle wrappedLabelStyle)
        {
            WaxColorTotals expected = meltingMode
                ? beadMelting.InputColorUnits
                : fluid.ExpectedColorUnits + fluid.OffcutColorUnits;
            // Include the un-emitted solid color and use the error from the matching GPU snapshot.
            DrawLabel("色ごとの量（固形分＋液体分・04-1）", statusStyle);
            DrawLabel(colorTotalsText.Get((expected, fluid.ColorErrorUnits, fluid.ParticleGrams), static v =>
            {
                decimal r = WaxParticleColor.Grams(v.expected.R, v.particleGrams);
                decimal g = WaxParticleColor.Grams(v.expected.G, v.particleGrams);
                decimal b = WaxParticleColor.Grams(v.expected.B, v.particleGrams);
                decimal er = WaxParticleColor.Grams(v.error.R, v.particleGrams);
                decimal eg = WaxParticleColor.Grams(v.error.G, v.particleGrams);
                decimal eb = WaxParticleColor.Grams(v.error.B, v.particleGrams);
                decimal maxError = Math.Max(Math.Abs(er), Math.Max(Math.Abs(eg), Math.Abs(eb)));
                return $"R：{r + er:F6} g（基準 {r:F6} g）\nG：{g + eg:F6} g（基準 {g:F6} g）\nB：{b + eb:F6} g（基準 {b:F6} g）\n"
                    + $"基準との差：R {er:F6}／G {eg:F6}／B {eb:F6} g\n"
                    + $"許容差 ±{WaxParticleColor.ToleranceGrams:F6} g：{(maxError <= WaxParticleColor.ToleranceGrams ? "範囲内" : "範囲外")}";
            }), wrappedLabelStyle);
            DrawLabel(DoublePressActive
                ? "色の総量には、切り出し時に取り分けた端材も含みます。"
                : "色は約0.2秒ごとに計測。液体分はスプーン内と注いだ分の両方を含みます。", wrappedLabelStyle);
        }

        private float RenderScale => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline
            ? pipeline.renderScale : 1f;

        // The solver's tilted plane over the fixed world-XZ footprint, rather than the visual cylinder.
        private float CurrentHeadPlaneMinimumGap => stampHeight - Mathf.Abs(Mathf.Tan(stampTiltDegrees * Mathf.Deg2Rad))
            * WaxFluidSimulation.StampRadius;

        private void ResetMeasurements()
        {
            frameWindow.Clear();
            nextFrameTimingDisplay = 0f;
            measuredResolution = demoCamera != null ? new Vector2Int(demoCamera.pixelWidth, demoCamera.pixelHeight) : Vector2Int.zero;
            measuredRenderScale = RenderScale;
            measuredVSync = QualitySettings.vSyncCount;
            measuredFrameCap = Application.targetFrameRate;
        }

        private void CheckMeasurementConditions()
        {
            if (measuredResolution.x != demoCamera.pixelWidth || measuredResolution.y != demoCamera.pixelHeight
                || measuredRenderScale != RenderScale || measuredVSync != QualitySettings.vSyncCount
                || measuredFrameCap != Application.targetFrameRate)
            {
                ResetMeasurements();
            }
        }

        private void DumpMeasurement(string reason)
        {
            if (meltingMode)
            {
                int pouredCount = fluid.ReadPouredCount();
                RecordFirstPour();
                decimal liquid = fluid.ActiveCount * fluid.ParticleGrams;
                decimal poured = pouredCount * fluid.ParticleGrams;
                decimal outsideTray = fluid.OutsideTrayCount * fluid.ParticleGrams;
                decimal discarded = fluid.DiscardedCount * fluid.ParticleGrams;
                decimal falling = outsideTray - discarded;
                decimal total = beadMelting.SolidGrams + liquid + discarded;
                string pourTiming = firstPourAt is float pourAt && spoonHeatingStoppedAt is float heatStoppedAt
                    && spoonTemperatureAtFirstPour is float pourTemperature
                    ? FormattableString.Invariant($"加熱停止から初流出観測={pourAt - heatStoppedAt:F3}秒 初流出観測時スプーン温度={pourTemperature:F2}℃")
                    : "加熱停止から初流出観測=n/a 初流出観測時スプーン温度=n/a";
                Debug.Log($"[WaxFluid 03-2] {reason}\n"
                    + FormattableString.Invariant($"投入量={beadMelting.InputGrams:F3}g 未融解分={beadMelting.SolidGrams:F3}g 有効粒子化分={liquid:F3}g 合計={total:F3}g 差={total - beadMelting.InputGrams:F3}g\n")
                    + FormattableString.Invariant($"スプーン内粒子化分={liquid - poured - falling:F3}g 注いだ量={poured:F3}g トレイ外落下中={falling:F3}g 廃棄={discarded:F3}g スプーン傾き（仮）={spoonTiltDegrees:F0}度 注ぐ位置ずらし（仮）={pourOffset:F0}mm 混ぜる={stirring} 速さ（仮）={stirringSpeed:F2}rad/s\n")
                    + FormattableString.Invariant($"有効粒子={fluid.ActiveCount}/{fluid.Capacity} 温度（仮）={beadMelting.Temperature:F1}℃ スプーン={beadMelting.SpoonTemperature:F1}℃ 加熱={beadMelting.Heating} 一時停止={paused} 経過={simulatedTime:F3}秒 {pourTiming}"), this);
            }
            else if (!fluid.UsesPatternStamp)
            {
                MeasureTrappedAirNow();
                Debug.Log($"[06-1 溝の空気・仮] 逃げ道：{(fluid.ClosedGrooveEnds ? "閉塞" : "開放")}／"
                    + $"有効充填率 {fluid.TrappedAir.FillFraction:P1}／粒子のみ {fluid.TrappedAir.RawFillFraction:P1}／"
                    + $"空気 {fluid.TrappedAir.AirVolume:F1}mm³／局所重心 {fluid.TrappedAir.AirLocalCenter}", this);
            }
            fluid.ReadThermalSummary(pressed && !meltingMode && !DoublePressActive);
            string releaseCriterion = ReleaseThreshold >= 1f ? "all_particles" : "total_or_poured_temperature_and_head_contact_layer";
            string contactFraction = DumpFraction(fluid.HeadContactSolidFraction);
            var lastRelease = lastReleaseSolidification;
            var timing = frameWindow.Summarize();
            float lowEdgeGap = stampHeight - Mathf.Abs(Mathf.Tan(stampTiltDegrees * Mathf.Deg2Rad))
                * (WaxFluidSimulation.StampRadius + fluid.CollisionRadius);
            string statistics = frameWindow.Count > 0
                ? FormattableString.Invariant($"median_ms={timing.median:F3} p95_ms={timing.p95:F3} average_fps={timing.averageFps:F2} over_16.667ms={timing.overBudget} budget_minus_p95_ms={WaxFluidFrameWindow.BudgetMs - timing.p95:F3}")
                : "median_ms=n/a p95_ms=n/a average_fps=n/a over_16.667ms=n/a budget_minus_p95_ms=n/a";
            string mode = "spheres";
            string surfaceSettings = "";
            if (surfaceMode && useDensityRaymarch)
            {
                mode = "raymarch";
                string blurMode = densityRenderer.UseEdgePreservingBlur ? "bilateral" : "isotropic";
                surfaceSettings = FormattableString.Invariant($"density_threshold={densityRenderer.DensityThreshold:F2} raymarch_steps={densityRenderer.RaymarchSteps} blur_strength={densityRenderer.BlurStrength:F2} blur_radius_mm={densityRenderer.BlurRadius:F3} color_smoothing={densityRenderer.ColorSmoothing:F2}\n");
                surfaceSettings += FormattableString.Invariant($"color_cutoff={densityRenderer.ColorCutoff:F2} color_filter_offset_mm={WaxDensityFieldRenderer.ColorFilterOffset:F3}\n");
                surfaceSettings += FormattableString.Invariant($"blur_mode={blurMode} edge_preservation_strength={densityRenderer.EdgePreservationStrength:F2}\n");
                surfaceSettings += FormattableString.Invariant($"rim_rounding={densityRenderer.UseRimRounding} rim_width_mm={densityRenderer.RimWidth:F2} rim_strength={densityRenderer.RimStrength:F2} pressed_rim_polish_active={densityRenderer.PressedRimPolishActive}\n");
                surfaceSettings += FormattableString.Invariant($"pressed_surface_polish={densityRenderer.PressedSurfacePolish:F2} pressed_surface_polish_active={densityRenderer.PressedSurfacePolishActive} outline_smoothing_strength={densityRenderer.OutlineSmoothingStrength:F2}\n");
                surfaceSettings += FormattableString.Invariant($"glitter_brightness={densityRenderer.GlitterBrightness:F2} glitter_transmission_depth_mm={densityRenderer.GlitterTransmissionDepth:F2} glitter_aurora_shift={densityRenderer.GlitterAuroraShift:F2} added_glitter_selection={addedGlitterKind} added_glitter_dose_g={addedGlitterGrams:F3}\n");
            }
            else if (surfaceMode)
            {
                mode = "surface";
                surfaceSettings = FormattableString.Invariant($"anisotropy={(ShowingCutBuffers ? 0f : surfaceRenderer.AnisotropyStrength):F2} curvature_iterations={surfaceRenderer.CurvatureIterations} depth_radius_scale={surfaceRenderer.DepthRadiusScale:F2} normal_step_px={surfaceRenderer.NormalStepPixels}\n");
            }
            surfaceSettings += FormattableString.Invariant($"matte_rim={matteRim} press_wrinkle_strength={pressWrinkleStrength:F3} pit_seed={escapePit.Seed} pit_enabled={escapePit.Enabled} pit_slot={escapePit.Number} pit_xyzw_mm={escapePit.PositionRadius:F3}\n");
            bool coatingsVisible = surfaceMode && useDensityRaymarch && !ShowingCutBuffers;
            string powderSettings = FormattableString.Invariant($"powder_color_selection={powderColor} powder_radius_selection_mm={powderRadius:F2}");
            if (densityRenderer.Powder is WaxPowderCoating powder)
            {
                powderSettings += FormattableString.Invariant($" powder_applied={powder.Color} powder_applied_radius_mm={powder.Radius:F2} powder_center_xz_mm=({powder.Center.x:F2},{powder.Center.y:F2}) powder_visible={coatingsVisible}");
            }
            else
            {
                powderSettings += " powder_applied=none";
            }
            string penSettings = FormattableString.Invariant($"pen_color_selection={penColor} pen_radius_mm={freehandPenRadius:F2} pen_snap_distance_mm={freehandPenRadius * WaxFreehandPenLayer.SnapRadiusMultiplier:F2}");
            bool hasFinishedPen = finishedPieceWorkspace != null && finishedPieceWorkspace.HasStrokes;
            penSettings += hasFinishedPen
                ? " pen_applied=finished_piece pen_visible=true" : " pen_applied=none";
            string sheetSettings = FormattableString.Invariant($"thin_sheet_kit_unlocked={thinSheetKitUnlocked} thin_sheet_color_selection={WaxParticleColor.PaletteName(thinSheetColorIndex)} thin_sheet_beads={thinSheetBeads} thin_sheet_thickness_setting_mm={thinSheetThickness:F2} emboss_duration_setting_s={embossHeatingSeconds:F2} sheet_size={sheetSize}");
            sheetSettings += FormattableString.Invariant($" thin_sheet_stock={thinSheetStock.Count}/{WaxThinSheetStock.Capacity} mixed_stock_g={thinSheetStock.MixedGrams:F3} mixed_stock_rgb=({thinSheetStock.MixedR:F4},{thinSheetStock.MixedG:F4},{thinSheetStock.MixedB:F4}) thin_sheet_batch_residue_g={thinSheetStock.BatchResidueGrams:F3}");
            string lastMelt = lastSealMeltReturnGrams is decimal returned
                ? FormattableString.Invariant($"{returned:F3}") : "none";
            string reuseSettings = FormattableString.Invariant($"mixed_stock_cap_g={WaxThinSheetStock.MixedCapacityGrams:F1} mixed_stock_rgb=({thinSheetStock.MixedR:F9},{thinSheetStock.MixedG:F9},{thinSheetStock.MixedB:F9}) fluorine_spoon_unlocked={fluorineSpoonUnlocked} fluorine_spoon_selected={FluorineSpoonSelected} normal_spoon_melt_return_g={WaxThinSheetStock.SealReturnGrams(false):F3} fluorine_spoon_melt_return_g={WaxThinSheetStock.SealReturnGrams(true):F3} last_seal_melt_return_g={lastMelt} reuse_batch={beadMelting.MixedColorUnits.HasValue}");
            if (densityRenderer.ThinSheet is WaxThinSheetPlacement sheet)
            {
                sheetSettings += FormattableString.Invariant($" thin_sheet_placed={WaxParticleColor.PaletteName(sheet.PaletteIndex)} thin_sheet_visible={coatingsVisible} thin_sheet_split_x_mm={sheet.SplitX:F2} thin_sheet_thickness_mm={sheet.Thickness:F2} emboss_duration_s={sheet.HeatingSeconds:F2} emboss_elapsed_s={sheet.ElapsedSeconds:F2} emboss_heating={sheet.IsHeating} emboss_ready={sheet.ReadyToPress}");
            }
            else
            {
                sheetSettings += " thin_sheet_placed=none";
            }
            string formingOutcome = fluid.PatternFormingOutcome switch
            {
                WaxPatternFormingOutcome.Formed => "formed",
                WaxPatternFormingOutcome.InsufficientWax => "insufficient_wax",
                WaxPatternFormingOutcome.PressNotCompleted => "press_not_completed",
                WaxPatternFormingOutcome.Invalidated => "invalidated",
                WaxPatternFormingOutcome.NotApplicable => "not_applicable",
                _ => "none"
            };
            string formingHeights = patternFormingHeights is { } heights
                ? FormattableString.Invariant($"pattern_forming_target_height_mm={heights.target:F3} pattern_forming_reached_height_mm={heights.reached:F3}")
                : "pattern_forming_target_height_mm=n/a pattern_forming_reached_height_mm=n/a";
            string formingInvalidator = fluid.PatternFormingOutcome == WaxPatternFormingOutcome.Invalidated
                ? $" pattern_forming_invalidator={fluid.FormingInvalidator}" : "";
            string formingStep = densityRenderer.ReadFormingVolumeBalance() is { } balance
                ? FormattableString.Invariant($" pattern_forming_connection_residual_mm={balance.connectionResidual:F3} pattern_forming_max_shift_mm={balance.maxShift:F3}")
                : " pattern_forming_connection_residual_mm=n/a pattern_forming_max_shift_mm=n/a";
            Debug.Log(FormattableString.Invariant($"[WaxFluid 02-3] {reason}\n")
                + $"frame_interval_samples={frameWindow.Count}/{WaxFluidFrameWindow.Capacity} {statistics}\n"
                + FormattableString.Invariant($"wax_kind={fluid.Kind} melting_c={fluid.MeltingTemperature:F1} solidification_c={fluid.SolidificationTemperature:F1} remelting_c={fluid.RemeltingTemperature:F1}\n")
                + FormattableString.Invariant($"viscosity_80={WaxThermalModel.ReferenceViscosity(fluid.Kind):F3} viscosity_scale_c={WaxThermalModel.ViscosityTemperatureScale(fluid.Kind):F1}\n")
                + FormattableString.Invariant($"temperature_limit_c={fluid.TemperatureLimit:F1} spoon_heating_per_s={beadMelting.HeatingExchange:F2} spoon_correction_damping={fluid.SpoonCorrectionDamping:F2} color_diffusion_per_s={fluid.ColorDiffusion:F3} color_stirring_per_s={fluid.ColorStirringExchange:F2}\n")
                + FormattableString.Invariant($"air_cooling_per_s={fluid.AirCooling:F3} bulk_cooling_per_s={fluid.BulkCooling:F3} base_kind={fluid.BaseKind} marble_contact_per_s={fluid.MarbleExchange:F3} silicone_mat_contact_per_s={fluid.SiliconeMatExchange:F3} head_contact_per_s={fluid.HeadExchange:F3}\n")
                + FormattableString.Invariant($"base_initial_c={fluid.BaseInitialTemperature:F2} base_c={fluid.BaseTemperature:F3} base_capacity_ratio={fluid.BaseCapacityRatio:F3} base_cooling_per_s={fluid.BaseCooling:F4}\n")
                + FormattableString.Invariant($"fresh_pour_cooling={fluid.FreshPourCooling} heat_conduction_per_s={fluid.HeatConduction:F2}\n")
                + FormattableString.Invariant($"release_criterion={releaseCriterion} release_ready={fluid.CanReleaseHead} release_min_solid_fraction={ReleaseThreshold:F2} solid_fraction={fluid.SolidFraction:F4} head_contact_solid_fraction={contactFraction}\n")
                + FormattableString.Invariant($"release_poured_temperature_ceiling_c={WaxFluidSimulation.HeadReleaseTemperatureCeiling:F1} poured_temperature_c={fluid.PouredTemperature:F2} thermal_poured_count={fluid.ThermalPouredCount}\n")
                + $"last_release_min_solid_fraction={DumpFraction(lastRelease?.threshold)} last_release_solid_fraction={DumpFraction(lastRelease?.total)} last_release_head_contact_solid_fraction={DumpFraction(lastRelease?.contact)}\n"
                + FormattableString.Invariant($"stamp_mode={fluid.StampModeCode} groove_ends_closed={fluid.ClosedGrooveEnds} trapped_air_pressure_strength={fluid.TrappedAirPressureStrength:F2}\n")
                + $"pattern_forming_outcome={formingOutcome} {formingHeights} pattern_forming_surface_alive={fluid.FormedStamp != null} pattern_forming_display_mode={mode}{formingInvalidator}{formingStep}\n"
                + FormattableString.Invariant($"furnace={fluid.Furnace} electric_furnace_unlocked={electricFurnaceUnlocked} bubble_stirring_rate_per_particle_s={fluid.EffectiveBubbleStirringRate:F6} bubble_pouring_rate_per_particle={fluid.EffectiveBubblePouringRate:F6}\n")
                + FormattableString.Invariant($"particles={fluid.Count} amount={(fluid.HasPouredInitialState ? "poured" : lowAmount ? "low" : "sufficient")} spacing_mm={fluid.ParticleSpacing:F2} collision_radius_mm={fluid.CollisionRadius:F2} visual_radius_mm={VisualRadius:F2} iterations={WaxFluidSimulation.Iterations} step_ms={WaxFluidSimulation.StepSeconds * 1000f:F3}\n")
                + FormattableString.Invariant($"groove_width_mm={fluid.GrooveWidth:F1} groove_depth_mm={WaxFluidSimulation.GrooveDepth:F1} selected_min_gap_mm={LoweredStampHeights[gapIndex]:F1} current_center_gap_mm={stampHeight:F3} current_head_plane_min_gap_mm={CurrentHeadPlaneMinimumGap:F3} current_collision_low_edge_gap_mm={lowEdgeGap:F3} (geometry provisional)\n")
                + FormattableString.Invariant($"trial={(meltingMode ? "melting" : "stamping")} mode={mode} view={(topView ? "top" : "angled")} close_view={closeView} paused={paused} head_visible={showHead} pressed={pressed} tilt_deg={stampTiltDegrees:F2} stamp_offset_mm={stampOffset:F2} speed_mm_s={PressSpeeds[pressSpeedIndex]:F0} simulated_s={simulatedTime:F3}\n")
                + surfaceSettings
                + $"{powderSettings}\n{penSettings}\n{sheetSettings}\n{reuseSettings}\n"
                + FormattableString.Invariant($"screen={Screen.width}x{Screen.height} camera={demoCamera.pixelWidth}x{demoCamera.pixelHeight} render_scale={RenderScale:F3} render_target_estimate={Mathf.RoundToInt(demoCamera.scaledPixelWidth * RenderScale)}x{Mathf.RoundToInt(demoCamera.scaledPixelHeight * RenderScale)} vSync={QualitySettings.vSyncCount} target_fps={Application.targetFrameRate} editor={Application.isEditor}\n")
                + $"Unity={Application.unityVersion} CPU={SystemInfo.processorType} GPU={SystemInfo.graphicsDeviceName} API={SystemInfo.graphicsDeviceType}\n"
                + "Timing = main-thread wall frame intervals, includes GPU/vSync waits; budget remainder is an estimate. Use PC Profiler for CPU/GPU work times. The 1080p target requires PC measurement.", this);
#if UNITY_EDITOR
            if (HasReleasedImprint && !ShowingCutBuffers && fluid.Count > 0)
                WaxPourShapeChecks.LogPressedColorSection(fluid, this);
#endif
        }

        private static string DumpFraction(float? value) => value.HasValue
            ? FormattableString.Invariant($"{value.Value:F4}") : "n/a";
    }
}
