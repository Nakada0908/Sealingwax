#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目133 / 133b：ふちの段別密度キャプチャ（計測のみ・パラメータ変更なし）。
    // 標準の押印シナリオ（項目132と同条件：5ビーズ・Tenacious・大理石・雪の結晶ヘッド・ギャップ1.8mm）を
    // 注ぎ→押印→冷却保持（離型条件到達）→ヘッド離型完了まで進め、離型後の完成シール状態に対して
    // 現行 WaxDensityFieldRenderer の各段直後の密度場を float32 生データ＋JSON で保存し、
    // 保存データから肩〜稜線帯域の方位方向うねり（[127]/[131] 準拠）の段別比較表（CSV）を出力する。
    public static class WaxStageCaptureChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/100番台/133 ふちの段別密度キャプチャ";
        private const string Tag = "133";

        // 項目132 標準シナリオと同一条件
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float PourDuration = 4.0f;
        private const float PourMargin = 10f; // 融点 + 10℃（Tenacious = 80℃）
        private const float TargetGap = WaxFluidSimulation.RimPressGap; // 1.8 mm
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight; // 28.0 mm
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed; // 22.0 mm/s
        private const int MaxPressSteps = 4 * 120;
        private const int MaxHoldSteps = WaxHeadReleaseChecks.MaximumWaitSteps;
        private const int HoldPollSteps = WaxHeadReleaseChecks.SweepSampleSteps;

        // 描画・計測設定
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 22f;
        private const int RenderTargetSize = 1024;
        private const int VolumeWidth = 128;
        private const int VolumeHeight = 96;
        private const int VolumeDepth = 128;
        private const int DensityStageSlotCount = 7; // DensityPass.CaptureDensityStage のスロット数 (0..6)
        private const int Sections = 512;
        private const float InnerReach = 3f;
        private const float OuterReach = 3f;
        private const double MinimumEvaluatedWavelength = 0.75d;

        private readonly struct StageSpec
        {
            public readonly int SlotIndex;
            public readonly string Id;
            public readonly string AssumedName;
            public readonly string ActualBoundary;

            public StageSpec(int slotIndex, string id, string assumedName, string actualBoundary)
            {
                SlotIndex = slotIndex;
                Id = id;
                AssumedName = assumedName;
                ActualBoundary = actualBoundary;
            }
        }

        // DensityPass.RecordRenderGraph の実コード境界との対応。
        // ※ slot 5 は項目104パス撤去跡で slot 4 と同一（パス無し）のためスキップ（null）。
        private static readonly StageSpec[] Stages =
        {
            new StageSpec(0, "0_normalize", "正規化",
                "ClearVolume/SplatParticles/NormalizeVolume 直後 (DensityStageCaptures[0])"),
            new StageSpec(1, "1_blur", "ぼかし",
                "AddBlurPass (X/Y/Z分離ぼかし) [+AddSpoonBlurPass] 直後 (DensityStageCaptures[1])"),
            new StageSpec(2, "2_polish", "補正",
                "AddPolishPass(rim:false) + AddPolishPass(rim:true) 直後 (DensityStageCaptures[2])"),
            new StageSpec(3, "3_warp", "ワープ",
                "AddOutlinePass + AddRimHeightPass 直後 (DensityStageCaptures[3])"),
            new StageSpec(4, "4_forming", "成形",
                "AddFormedStampPass 直後 (DensityStageCaptures[4]; 成形未成立時は前段と同一)"),
            new StageSpec(6, "6_bubble_carve", "気泡",
                "AddBubbleCarvePass (CarveBubblePits) 直後・最終 (DensityStageCaptures[6])"),
        };

        private readonly struct AzimuthSeriesStats
        {
            public readonly int Valid;
            public readonly int Missing;
            public readonly double Mean;
            public readonly double AdjacentRms;
            public readonly double HighRms;
            public readonly double HighP95;
            public readonly double HighMax;
            public readonly double Band2To4;
            public readonly double[] Residuals;

            public AzimuthSeriesStats(
                int valid, int missing, double mean, double adjacentRms,
                double highRms, double highP95, double highMax, double band2To4,
                double[] residuals)
            {
                Valid = valid;
                Missing = missing;
                Mean = mean;
                AdjacentRms = adjacentRms;
                HighRms = highRms;
                HighP95 = highP95;
                HighMax = highMax;
                Band2To4 = band2To4;
                Residuals = residuals;
            }

            public static AzimuthSeriesStats Empty()
            {
                var res = new double[Sections];
                for (int i = 0; i < Sections; i++) res[i] = double.NaN;
                return new AzimuthSeriesStats(0, Sections, double.NaN, double.NaN,
                    double.NaN, double.NaN, double.NaN, double.NaN, res);
            }
        }

        private readonly struct StageAnalysis
        {
            public readonly StageSpec Spec;
            public readonly bool ReadbackOk;
            public readonly string RawFileName;
            public readonly string JsonFileName;
            public readonly AzimuthSeriesStats HShoulder;
            public readonly AzimuthSeriesStats RShoulder;
            public readonly AzimuthSeriesStats HCrest;
            public readonly AzimuthSeriesStats RCrest;

            public StageAnalysis(
                StageSpec spec, bool readbackOk, string rawFileName, string jsonFileName,
                AzimuthSeriesStats hShoulder, AzimuthSeriesStats rShoulder,
                AzimuthSeriesStats hCrest, AzimuthSeriesStats rCrest)
            {
                Spec = spec;
                ReadbackOk = readbackOk;
                RawFileName = rawFileName;
                JsonFileName = jsonFileName;
                HShoulder = hShoulder;
                RShoulder = rShoulder;
                HCrest = hCrest;
                RCrest = rCrest;
            }
        }

        private readonly struct CaptureContextInfo
        {
            public readonly string CapturedAtUtc;
            public readonly string CapturedAtLocal;
            public readonly float PressSimTimeSec;
            public readonly int PressParticleCount;
            public readonly float PressMeanTempC;
            public readonly float PressSolidFraction;
            public readonly string PressFormingOutcome;
            public readonly bool PressFormedStampActive;
            public readonly float HoldDurationSec;
            public readonly float ReleaseDurationSec;
            public readonly bool ReleaseReady;
            public readonly float ReleasedHeadHeightMm;
            public readonly float SimTimeSec;
            public readonly float PourEndTimeSec;
            public readonly float PourTemperatureC;
            public readonly float ActualGapMm;
            public readonly int ParticleCount;
            public readonly float ParticleSpacingMm;
            public readonly float MeanTempC;
            public readonly float SolidFraction;
            public readonly string FormingOutcome;
            public readonly bool FormedStampActive;
            public readonly Vector4[] Grid;
            public readonly float DensityThreshold;
            public readonly float BlurRadius;
            public readonly float BlurStrength;
            public readonly float EdgePreservationStrength;
            public readonly float RimWidth;
            public readonly float RimStrength;
            public readonly float PressedSurfacePolish;
            public readonly float PressedRimPolishWeight;
            public readonly float OutlineSmoothingStrength;
            public readonly float RimHeightSmoothingStrength;
            public readonly float FormedEdgeSmoothingStrength;

            public CaptureContextInfo(
                string capturedAtUtc, string capturedAtLocal,
                float pressSimTimeSec, int pressParticleCount, float pressMeanTempC, float pressSolidFraction,
                string pressFormingOutcome, bool pressFormedStampActive,
                float holdDurationSec, float releaseDurationSec, bool releaseReady, float releasedHeadHeightMm,
                float simTimeSec, float pourEndTimeSec, float pourTemperatureC, float actualGapMm,
                int particleCount, float particleSpacingMm, float meanTempC, float solidFraction,
                string formingOutcome, bool formedStampActive, Vector4[] grid,
                WaxDensityFieldRenderer density)
            {
                CapturedAtUtc = capturedAtUtc;
                CapturedAtLocal = capturedAtLocal;
                PressSimTimeSec = pressSimTimeSec;
                PressParticleCount = pressParticleCount;
                PressMeanTempC = pressMeanTempC;
                PressSolidFraction = pressSolidFraction;
                PressFormingOutcome = pressFormingOutcome;
                PressFormedStampActive = pressFormedStampActive;
                HoldDurationSec = holdDurationSec;
                ReleaseDurationSec = releaseDurationSec;
                ReleaseReady = releaseReady;
                ReleasedHeadHeightMm = releasedHeadHeightMm;
                SimTimeSec = simTimeSec;
                PourEndTimeSec = pourEndTimeSec;
                PourTemperatureC = pourTemperatureC;
                ActualGapMm = actualGapMm;
                ParticleCount = particleCount;
                ParticleSpacingMm = particleSpacingMm;
                MeanTempC = meanTempC;
                SolidFraction = solidFraction;
                FormingOutcome = formingOutcome;
                FormedStampActive = formedStampActive;
                Grid = grid;
                DensityThreshold = density.DensityThreshold;
                BlurRadius = density.BlurRadius;
                BlurStrength = density.BlurStrength;
                EdgePreservationStrength = density.EdgePreservationStrength;
                RimWidth = density.RimWidth;
                RimStrength = density.RimStrength;
                PressedSurfacePolish = density.PressedSurfacePolish;
                PressedRimPolishWeight = density.PressedRimPolishWeight;
                OutlineSmoothingStrength = density.OutlineSmoothingStrength;
                RimHeightSmoothingStrength = density.RimHeightSmoothingStrength;
                FormedEdgeSmoothingStrength = density.FormedEdgeSmoothingStrength;
            }
        }

        [MenuItem(Menu)]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                $"[{Tag}] Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            var host = new GameObject($"{Tag} 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(RenderTargetSize, RenderTargetSize, 24, RenderTextureFormat.ARGB32);
            WaxStampHead generatedHead = null;
            ComputeShader solver = null;
            RTHandle[] stageCaptures = null;
            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                var camera = host.GetComponent<Camera>();
                var request = WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{Tag}] URP の描画リクエストに対応していません。");

                var head = WaxStampHead.LoadSnowflake(out generatedHead);
                using var fluid = new WaxFluidSimulation();
                fluid.Initialize(solver);
                fluid.SetStampMode(WaxStampMode.Product, head);
                using var stage = new WaxMeltingStage(null, lit, fluid);

                // --- 項目132 標準条件と同一セットアップ（5ビーズ・Tenacious・大理石・雪の結晶・ギャップ1.8mm） ---
                const WaxKind kind = WaxKind.Tenacious;
                const WaxBaseKind baseKind = WaxBaseKind.Marble;
                fluid.SetBaseKind(baseKind);
                fluid.ResetMelting();
                fluid.SetWaxKind(kind);
                stage.ResetTools();
                fluid.SetBubbleSeed(6202);

                float melt = WaxThermalModel.MeltingTemperature(kind);
                float pourTemperature = melt + PourMargin;
                float spoonTemperature = Mathf.Min(fluid.TemperatureLimit, pourTemperature
                    + (pourTemperature - WaxThermalModel.AmbientTemperature)
                    * (WaxThermalModel.LegacyAirExchange / WaxThermalModel.SpoonExchange));
                fluid.SetSpoonTemperature(spoonTemperature);

                for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                    Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, pourTemperature),
                        $"[{Tag}] 計測用のビーズを準備できません。");

                int settleSteps = Mathf.RoundToInt(1f / Dt);
                for (int i = 0; i < settleSteps; i++) fluid.Step(false, RaisedHeight, 0f);

                // 注ぎフェーズ（4.0s）
                int pourSteps = Mathf.RoundToInt(PourDuration / Dt);
                float angle = 0f;
                for (int step = 1; step <= pourSteps; step++)
                {
                    float elapsed = step * Dt;
                    if (angle < 75f)
                    {
                        angle = Mathf.Min(75f, 80f * elapsed);
                        fluid.SetSpoonPose(angle, 0f);
                    }
                    fluid.Step(false, RaisedHeight, 0f);

                    if (step % 12 == 0 && !Application.isBatchMode
                        && EditorUtility.DisplayCancelableProgressBar(
                            "133 ふちの段別密度キャプチャ",
                            "注ぎシミュレーション中 t=" + F(elapsed, "F1") + "s / " + F(PourDuration, "F1") + "s",
                            0.25f * (step / (float)pourSteps)))
                    {
                        Debug.Log($"[{Tag}] キャプチャを中断しました（注ぎ中）。");
                        return;
                    }
                }
                float pourEndTime = pourSteps * Dt;

                // 押印フェーズへ移行
                Require(fluid.CapturePouredWax(), $"[{Tag}] 注ぎ後の蝋が流出しません。");
                fluid.Reset();
                fluid.ReadPressStart(0f, 0f);

                float height = RaisedHeight;
                int pressStep = 0;
                int stagnantSteps = 0;
                while (pressStep < MaxPressSteps)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                    float candidate = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                    float nextHeight = fluid.Step(true, candidate, 0f, 0f, false);
                    pressStep++;

                    bool reachedGap = nextHeight <= TargetGap;
                    bool blockedBySolid = nextHeight > candidate + 1e-4f && Mathf.Abs(nextHeight - height) < 1e-4f;
                    if (blockedBySolid) stagnantSteps++;
                    else stagnantSteps = 0;
                    height = nextHeight;

                    if (pressStep % 12 == 0 && !Application.isBatchMode
                        && EditorUtility.DisplayCancelableProgressBar(
                            "133 ふちの段別密度キャプチャ",
                            "押印降下中 gap=" + F(height, "F2") + "mm",
                            0.25f + 0.20f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap))))
                    {
                        Debug.Log($"[{Tag}] キャプチャを中断しました（押印中）。");
                        return;
                    }

                    if (reachedGap || stagnantSteps >= 6) break;
                }

                float pressEndTime = pourEndTime + pressStep * Dt;
                float pressFinalHeight = height;
                fluid.EvaluateProductForming(TargetGap);
                fluid.ReadThermalSummary(measureHeadContact: true);

                int pressParticleCount = fluid.Count;
                float pressMeanTempC = fluid.Temperature;
                float pressSolidFraction = fluid.SolidFraction;
                string pressFormingOutcome = fluid.PatternFormingOutcome.ToString();
                bool pressFormedStampActive = fluid.FormedStamp != null;

                // --- 冷却保持フェーズ（離型条件到達まで保持） ---
                int holdSteps = 0;
                while (!fluid.CanReleaseHead && holdSteps < MaxHoldSteps)
                {
                    for (int i = 0; i < HoldPollSteps && holdSteps < MaxHoldSteps; i++, holdSteps++)
                        height = fluid.Step(true, TargetGap, 0f, 0f, false);
                    fluid.ReadThermalSummary(measureHeadContact: true);

                    if (holdSteps % 60 == 0 && !Application.isBatchMode
                        && EditorUtility.DisplayCancelableProgressBar(
                            "133 ふちの段別密度キャプチャ",
                            "冷却保持中 " + F(holdSteps * Dt, "F1") + "s 固化率=" + F(fluid.SolidFraction * 100f, "F1") + "%",
                            0.45f + 0.25f * Mathf.Clamp01(fluid.SolidFraction / Mathf.Max(1e-4f, fluid.HeadReleaseSolidFraction))))
                    {
                        Debug.Log($"[{Tag}] キャプチャを中断しました（冷却保持中 t={F(holdSteps * Dt, "F2")}s）。");
                        return;
                    }
                }
                float holdDurationSec = holdSteps * Dt;
                if (!fluid.CanReleaseHead)
                {
                    Debug.LogError(
                        $"[{Tag}] 離型条件に未到達のためキャプチャを打ち切りました: "
                        + "保持=" + F(holdDurationSec, "F2") + "s / 上限=" + F(MaxHoldSteps * Dt, "F1") + "s "
                        + "固化率=" + F(fluid.SolidFraction, "F4")
                        + " (目標=" + F(fluid.HeadReleaseSolidFraction, "F2") + ") "
                        + "ヘッド接触固化率=" + (fluid.HeadContactSolidFraction.HasValue ? F(fluid.HeadContactSolidFraction.Value, "F4") : "NA")
                        + " 平均温度=" + F(fluid.Temperature, "F2") + "C");
                    return;
                }

                // --- 離型フェーズ（ヘッド上昇完了） ---
                int releaseSteps = 0;
                while (height < RaisedHeight)
                {
                    height = Mathf.MoveTowards(height, RaisedHeight, PressSpeed * Dt);
                    fluid.Step(height < RaisedHeight, height, 0f, 0f, releasing: true);
                    releaseSteps++;

                    if (releaseSteps % 12 == 0 && !Application.isBatchMode
                        && EditorUtility.DisplayCancelableProgressBar(
                            "133 ふちの段別密度キャプチャ",
                            "ヘッド離型上昇中 height=" + F(height, "F1") + "mm",
                            0.70f + 0.05f * Mathf.Clamp01((height - pressFinalHeight) / Mathf.Max(1e-4f, RaisedHeight - pressFinalHeight))))
                    {
                        Debug.Log($"[{Tag}] キャプチャを中断しました（離型上昇中）。");
                        return;
                    }
                }
                float releaseDurationSec = releaseSteps * Dt;
                float simTimeSec = pressEndTime + holdDurationSec + releaseDurationSec;
                fluid.ReadThermalSummary(measureHeadContact: true);

                // --- 離型完了後の最終粒子状態に対して密度場レンダラを構築し、既存フック（DensityStageCaptures）で段別キャプチャ ---
                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();
                density.EnableGridCapture();
                density.SetPressedSurface(pressFinalHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);

                stageCaptures = CreateStageCaptures();
                density.SetDensityStageCaptures(stageCaptures);
                NativeArray<Vector2> depth = WaxImprintChecks.ReadImprintDepth(camera, request, density, Tag, out int depthSize);
                density.SetDensityStageCaptures(null);

                Vector4[] grid = density.CapturedGridData;
                DateTime nowLocal = DateTime.Now;
                string stamp = nowLocal.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                string outputDir = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "StageCapture133", stamp);
                Directory.CreateDirectory(outputDir);

                var info = new CaptureContextInfo(
                    DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    nowLocal.ToString("o", CultureInfo.InvariantCulture),
                    pressEndTime, pressParticleCount, pressMeanTempC, pressSolidFraction,
                    pressFormingOutcome, pressFormedStampActive,
                    holdDurationSec, releaseDurationSec, true, height,
                    simTimeSec, pourEndTime, pourTemperature, pressFinalHeight,
                    fluid.Count, fluid.ParticleSpacing, fluid.Temperature, fluid.SolidFraction,
                    fluid.PatternFormingOutcome.ToString(), fluid.FormedStamp != null, grid, density);

                // 全段共通の 512 方位・深度輪郭基準
                var directions = new Vector2[Sections];
                var viewLimits = new float[Sections];
                for (int i = 0; i < Sections; i++)
                {
                    float rad = 2f * Mathf.PI * i / Sections;
                    Vector2 dir = new(Mathf.Cos(rad), Mathf.Sin(rad));
                    directions[i] = dir;
                    viewLimits[i] = (ViewHalfHeight - 2f * ViewHalfHeight / depthSize)
                        / Mathf.Max(Mathf.Abs(dir.x), Mathf.Abs(dir.y));
                }
                float[] edges = WaxImprintChecks.ReadOutlineRadii(depth.ToArray(), depthSize, ViewHalfHeight, directions, 2.5f);

                // 各段の読み戻し → float32生データ保存 → 保存データから再読込して計測 → JSON保存
                var analyses = new List<StageAnalysis>(Stages.Length);
                for (int i = 0; i < Stages.Length; i++)
                {
                    StageSpec spec = Stages[i];
                    if (!Application.isBatchMode)
                    {
                        EditorUtility.DisplayProgressBar(
                            "133 ふちの段別密度キャプチャ",
                            "段別保存・解析中 " + (i + 1) + "/" + Stages.Length + " (" + spec.AssumedName + ")",
                            0.75f + 0.23f * ((i + 1) / (float)Stages.Length));
                    }

                    string rawName = "stage_" + spec.Id + ".f32";
                    string jsonName = "stage_" + spec.Id + ".json";
                    string rawPath = Path.Combine(outputDir, rawName);
                    string jsonPath = Path.Combine(outputDir, jsonName);

                    RenderTexture rt = stageCaptures[spec.SlotIndex]?.rt;
                    float[] field = ReadbackDensityVolume(rt);
                    if (field == null)
                    {
                        var empty = new StageAnalysis(spec, false, rawName, jsonName,
                            AzimuthSeriesStats.Empty(), AzimuthSeriesStats.Empty(),
                            AzimuthSeriesStats.Empty(), AzimuthSeriesStats.Empty());
                        analyses.Add(empty);
                        File.WriteAllText(jsonPath, BuildStageJson(info, empty), Encoding.UTF8);
                        continue;
                    }

                    WriteFloat32Raw(rawPath, field);
                    float[] savedField = ReadFloat32Raw(rawPath, VolumeWidth * VolumeHeight * VolumeDepth);
                    StageAnalysis analysis = AnalyzeStage(spec, rawName, jsonName, savedField,
                        VolumeWidth, VolumeHeight, VolumeDepth, grid, info.DensityThreshold,
                        directions, viewLimits, edges);
                    analyses.Add(analysis);
                    File.WriteAllText(jsonPath, BuildStageJson(info, analysis), Encoding.UTF8);
                }

                string csv = BuildComparisonCsv(analyses);
                string csvPath = Path.Combine(outputDir, "stage_comparison.csv");
                File.WriteAllText(csvPath, csv, Encoding.UTF8);

                string manifestPath = Path.Combine(outputDir, "capture_manifest.json");
                File.WriteAllText(manifestPath, BuildManifestJson(info, outputDir, analyses), Encoding.UTF8);

                LogReport(info, outputDir, analyses, csv);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                if (stageCaptures != null)
                {
                    foreach (RTHandle capture in stageCaptures) capture?.Release();
                }
                WaxStampHead.DestroyGenerated(generatedHead);
                UnityEngine.Object.DestroyImmediate(solver);
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static RTHandle[] CreateStageCaptures()
        {
            var descriptor = new RenderTextureDescriptor(VolumeWidth, VolumeHeight, GraphicsFormat.R16G16B16A16_SFloat, 0)
            {
                dimension = TextureDimension.Tex3D,
                volumeDepth = VolumeDepth,
                msaaSamples = 1,
                enableRandomWrite = false
            };
            var captures = new RTHandle[DensityStageSlotCount];
            try
            {
                for (int i = 0; i < Stages.Length; i++)
                {
                    StageSpec spec = Stages[i];
                    captures[spec.SlotIndex] = RTHandles.Alloc(descriptor, filterMode: FilterMode.Point,
                        name: "133 stage " + spec.Id);
                }
                return captures;
            }
            catch
            {
                foreach (RTHandle capture in captures) capture?.Release();
                throw;
            }
        }

        private static float[] ReadbackDensityVolume(RenderTexture volume)
        {
            if (volume == null || volume.dimension != TextureDimension.Tex3D) return null;
            int width = volume.width;
            int height = volume.height;
            int depth = volume.volumeDepth;
            int sliceSize = width * height;
            var result = new float[sliceSize * depth];

            // PC (D3D11) では 3D テクスチャの一括読み戻しが先頭スライスのみになるため、スライス単位で読み戻す。
            for (int z = 0; z < depth; z++)
            {
                var slice = AsyncGPUReadback.Request(volume, 0, 0, width, 0, height, z, 1,
                    GraphicsFormat.R32G32B32A32_SFloat);
                slice.WaitForCompletion();
                if (slice.hasError) return null;
                NativeArray<Vector4> data = slice.GetData<Vector4>();
                int dstOffset = z * sliceSize;
                for (int i = 0; i < sliceSize; i++) result[dstOffset + i] = data[i].x;
            }
            return result;
        }

        private static void WriteFloat32Raw(string path, float[] values)
        {
            var bytes = new byte[values.Length * sizeof(float)];
            Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(path, bytes);
        }

        private static float[] ReadFloat32Raw(string path, int expectedCount)
        {
            byte[] bytes = File.ReadAllBytes(path);
            Require(bytes.Length == expectedCount * sizeof(float),
                $"[{Tag}] 保存した float32 ファイルサイズが一致しません: {path}");
            var values = new float[expectedCount];
            Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
            return values;
        }

        private static StageAnalysis AnalyzeStage(
            StageSpec spec, string rawFileName, string jsonFileName,
            float[] density, int width, int height, int slices,
            Vector4[] grid, float threshold,
            Vector2[] directions, float[] viewLimits, float[] edges)
        {
            if (grid == null || grid.Length < 2 || !float.IsFinite(grid[0].w) || grid[0].w <= 0f
                || !float.IsFinite(threshold) || threshold <= 0f)
            {
                return new StageAnalysis(spec, false, rawFileName, jsonFileName,
                    AzimuthSeriesStats.Empty(), AzimuthSeriesStats.Empty(),
                    AzimuthSeriesStats.Empty(), AzimuthSeriesStats.Empty());
            }

            float voxel = grid[0].w;
            float radialStep = voxel * 0.5f;
            float heightStep = voxel * 0.5f;
            int radiusCount = Mathf.CeilToInt((InnerReach + OuterReach) / radialStep) + 1;
            float bottomY = Mathf.Max(WaxFluidSimulation.DomainMin.y + voxel, grid[0].y + 2f * voxel);
            float topY = grid[0].y + (Mathf.Min(height, Mathf.RoundToInt(grid[1].y)) - 2f) * voxel;
            int heightCount = Mathf.Max(0, Mathf.FloorToInt((topY - bottomY) / heightStep) + 1);

            var sampler = new Float32FieldSampler(density, width, height, slices, grid, threshold, radialStep, radiusCount);

            // 基準半径（中腹 y = 0.9mm）
            float anchorY = TargetGap * 0.5f;
            double midSum = 0d;
            int midValid = 0;
            for (int s = 0; s < Sections; s++)
            {
                float edge = edges[s];
                if (edge <= InnerReach || edge >= viewLimits[s] - voxel) continue;
                float r = sampler.OuterCrossing(directions[s], edge, anchorY);
                if (float.IsFinite(r)) { midSum += r; midValid++; }
            }
            double midMeanRadius = midValid > 0 ? midSum / midValid : double.NaN;

            // 1) [127] 稜線 Hcrest / Rcrest
            var crestHeight = new float[Sections];
            var crestRadius = new float[Sections];
            var topHeights = new float[radiusCount];
            for (int s = 0; s < Sections; s++)
            {
                crestHeight[s] = float.NaN;
                crestRadius[s] = float.NaN;
                float edge = edges[s];
                if (edge <= InnerReach || edge >= viewLimits[s] - voxel) continue;

                float startR = edge - InnerReach;
                int peak = -1;
                for (int r = 0; r < radiusCount; r++)
                {
                    float h = sampler.TopCrossing(directions[s], startR + r * radialStep, topY, bottomY, heightStep);
                    topHeights[r] = h;
                    if (float.IsFinite(h) && (peak < 0 || h > topHeights[peak])) peak = r;
                }
                if (peak > 0 && peak < radiusCount - 1
                    && float.IsFinite(topHeights[peak - 1]) && float.IsFinite(topHeights[peak + 1]))
                {
                    float hPrev = topHeights[peak - 1], hMid = topHeights[peak], hNext = topHeights[peak + 1];
                    float denom = hPrev - 2f * hMid + hNext;
                    float delta = denom < -1e-6f ? Mathf.Clamp(0.5f * (hPrev - hNext) / denom, -0.5f, 0.5f) : 0f;
                    crestRadius[s] = startR + (peak + delta) * radialStep;
                    crestHeight[s] = hMid - 0.25f * (hPrev - hNext) * delta;
                }
            }

            AzimuthSeriesStats rCrestStats = AnalyzeSeries(crestRadius, double.NaN, voxel);
            double crestRefRadius = double.IsFinite(rCrestStats.Mean) ? rCrestStats.Mean : midMeanRadius;
            AzimuthSeriesStats hCrestStats = AnalyzeSeries(crestHeight, crestRefRadius, voxel);

            // 2) [131] 45度肩点 Hshoulder / Rshoulder
            var shoulderHeight = new float[Sections];
            var shoulderRadius = new float[Sections];
            var contourRadii = new float[heightCount];
            var normalElevations = new float[heightCount];
            for (int s = 0; s < Sections; s++)
            {
                shoulderHeight[s] = float.NaN;
                shoulderRadius[s] = float.NaN;
                float edge = edges[s];
                if (edge <= InnerReach || edge >= viewLimits[s] - voxel) continue;

                Vector2 dir = directions[s];
                int runStart = -1, runEnd = -1, bestStart = -1, bestEnd = -1;
                for (int i = 0; i < heightCount; i++)
                {
                    contourRadii[i] = sampler.OuterCrossing(dir, edge, bottomY + i * heightStep);
                    if (float.IsFinite(contourRadii[i]))
                    {
                        if (runStart < 0) runStart = i;
                        runEnd = i;
                    }
                    else if (runStart >= 0)
                    {
                        if (bestStart < 0 || runEnd - runStart > bestEnd - bestStart)
                        {
                            bestStart = runStart;
                            bestEnd = runEnd;
                        }
                        runStart = -1;
                    }
                }
                if (runStart >= 0 && (bestStart < 0 || runEnd - runStart > bestEnd - bestStart))
                {
                    bestStart = runStart;
                    bestEnd = runEnd;
                }
                if (bestStart < 0 || bestEnd - bestStart < 2) continue;

                int middle = (bestStart + bestEnd) / 2;
                for (int i = middle; i <= bestEnd; i++)
                {
                    Vector3 normal = sampler.OutwardNormal(dir, contourRadii[i], bottomY + i * heightStep);
                    float radialDot = normal.x * dir.x + normal.z * dir.y;
                    if (!float.IsFinite(normal.y) || !float.IsFinite(radialDot) || radialDot <= 0f)
                    {
                        normalElevations[i] = float.NaN;
                        continue;
                    }
                    normalElevations[i] = Mathf.Asin(Mathf.Clamp(normal.y, -1f, 1f)) * Mathf.Rad2Deg;
                }

                for (int i = middle; i < bestEnd; i++)
                {
                    float e0 = normalElevations[i], e1 = normalElevations[i + 1];
                    if (!float.IsFinite(e0) || !float.IsFinite(e1)) continue;
                    if (e0 <= 45f && e1 >= 45f)
                    {
                        float t = Mathf.Approximately(e0, e1) ? 0f : (45f - e0) / (e1 - e0);
                        shoulderRadius[s] = Mathf.Lerp(contourRadii[i], contourRadii[i + 1], t);
                        shoulderHeight[s] = bottomY + (i + t) * heightStep;
                        break;
                    }
                }
            }

            AzimuthSeriesStats rShoulderStats = AnalyzeSeries(shoulderRadius, double.NaN, voxel);
            double shoulderRefRadius = double.IsFinite(rShoulderStats.Mean) ? rShoulderStats.Mean : midMeanRadius;
            AzimuthSeriesStats hShoulderStats = AnalyzeSeries(shoulderHeight, shoulderRefRadius, voxel);

            return new StageAnalysis(spec, true, rawFileName, jsonFileName,
                hShoulderStats, rShoulderStats, hCrestStats, rCrestStats);
        }

        private static AzimuthSeriesStats AnalyzeSeries(float[] values, double referenceRadius, double voxel)
        {
            int valid = 0, adjacent = 0;
            double sum = 0d, diffSquares = 0d;
            for (int i = 0; i < Sections; i++)
            {
                if (!float.IsFinite(values[i])) continue;
                valid++;
                sum += values[i];
                float next = values[(i + 1) % Sections];
                if (!float.IsFinite(next)) continue;
                adjacent++;
                double d = next - values[i];
                diffSquares += d * d;
            }
            int missing = Sections - valid;
            double mean = valid > 0 ? sum / valid : double.NaN;
            double adjacentRms = adjacent > 0 ? Math.Sqrt(diffSquares / adjacent) : double.NaN;

            double radiusForPitch = double.IsFinite(referenceRadius) && referenceRadius > 0d ? referenceRadius : mean;
            double pitch = double.IsFinite(radiusForPitch) && radiusForPitch > 0d
                ? 2d * Math.PI * radiusForPitch / Sections : double.NaN;
            double minimumWavelength = double.IsFinite(pitch)
                ? Math.Max(MinimumEvaluatedWavelength, 2d * Math.Max(pitch, voxel))
                : Math.Max(MinimumEvaluatedWavelength, 2d * voxel);

            var residuals = new double[Sections];
            for (int i = 0; i < Sections; i++) residuals[i] = double.NaN;

            double highRms = double.NaN, highP95 = double.NaN, highMax = double.NaN, band2To4 = double.NaN;
            if (valid > 0 && double.IsFinite(pitch) && pitch > 0d)
            {
                int window = Math.Max(3, (int)Math.Round(4d / pitch) | 1);
                int halfWindow = window / 2;
                var absHigh = new List<double>(valid);
                double highSquares = 0d;

                for (int i = 0; i < Sections; i++)
                {
                    if (!float.IsFinite(values[i])) continue;
                    double localSum = 0d;
                    int localCount = 0;
                    for (int j = -halfWindow; j <= halfWindow; j++)
                    {
                        float sample = values[(i + j + Sections) % Sections];
                        if (!float.IsFinite(sample)) continue;
                        localSum += sample;
                        localCount++;
                    }
                    if (localCount < 3) continue;
                    double res = values[i] - localSum / localCount;
                    residuals[i] = res;
                    highSquares += res * res;
                    absHigh.Add(Math.Abs(res));
                }

                if (absHigh.Count > 0)
                {
                    highRms = Math.Sqrt(highSquares / absHigh.Count);
                    absHigh.Sort();
                    highP95 = Percentile(absHigh, 0.95d);
                    highMax = absHigh[absHigh.Count - 1];
                }

                if (valid == Sections)
                {
                    double band2Squares = 0d;
                    bool hasBand2 = false;
                    for (int frequency = 1; frequency <= Sections / 2; frequency++)
                    {
                        double wavelength = Sections * pitch / frequency;
                        if (wavelength < Math.Max(minimumWavelength, 2d) || wavelength >= 4d) continue;
                        double real = 0d, imag = 0d;
                        for (int i = 0; i < Sections; i++)
                        {
                            double phase = 2d * Math.PI * frequency * i / Sections;
                            real += residuals[i] * Math.Cos(phase);
                            imag += residuals[i] * Math.Sin(phase);
                        }
                        band2Squares += (real * real + imag * imag) * 2d / (Sections * Sections);
                        hasBand2 = true;
                    }
                    if (hasBand2) band2To4 = Math.Sqrt(band2Squares);
                }
            }

            return new AzimuthSeriesStats(valid, missing, mean, adjacentRms,
                highRms, highP95, highMax, band2To4, residuals);
        }

        private static void ComputeFinalProjection(
            double[] stageResiduals, double[] finalResiduals,
            out int commonValid, out double corrFinal, out double finalProjRms)
        {
            commonValid = 0;
            corrFinal = double.NaN;
            finalProjRms = double.NaN;
            if (stageResiduals == null || finalResiduals == null) return;

            double dot = 0d, normS = 0d, normF = 0d;
            for (int i = 0; i < Sections; i++)
            {
                double s = stageResiduals[i];
                double f = finalResiduals[i];
                if (!double.IsFinite(s) || !double.IsFinite(f)) continue;
                commonValid++;
                dot += s * f;
                normS += s * s;
                normF += f * f;
            }
            if (commonValid < 3 || normF <= 1e-12d) return;

            double sqrtF = Math.Sqrt(normF);
            finalProjRms = dot / (sqrtF * Math.Sqrt(commonValid));
            if (normS > 1e-12d) corrFinal = dot / (Math.Sqrt(normS) * sqrtF);
        }

        private static string BuildComparisonCsv(List<StageAnalysis> analyses)
        {
            var sb = new StringBuilder(4096);
            sb.AppendLine(
                "metric,stage_slot,stage_id,assumed_stage,valid_n,missing_n,mean_mm,"
                + "hf_rms_mm,hf_p95_mm,hf_max_mm,band2_4_mm,delta_rms_mm,"
                + "common_final_n,corr_final,final_proj_rms_mm,delta_final_proj_mm");

            AppendMetricCsvRows(sb, "Hshoulder", analyses, a => a.HShoulder);
            AppendMetricCsvRows(sb, "Rshoulder", analyses, a => a.RShoulder);
            AppendMetricCsvRows(sb, "Hcrest", analyses, a => a.HCrest);
            AppendMetricCsvRows(sb, "Rcrest", analyses, a => a.RCrest);
            return sb.ToString();
        }

        private static void AppendMetricCsvRows(
            StringBuilder sb, string metricName, List<StageAnalysis> analyses,
            Func<StageAnalysis, AzimuthSeriesStats> selector)
        {
            AzimuthSeriesStats finalStats = analyses.Count > 0 ? selector(analyses[analyses.Count - 1]) : AzimuthSeriesStats.Empty();
            double prevRms = double.NaN;
            double prevProj = double.NaN;

            for (int i = 0; i < analyses.Count; i++)
            {
                StageAnalysis stage = analyses[i];
                AzimuthSeriesStats st = selector(stage);
                ComputeFinalProjection(st.Residuals, finalStats.Residuals,
                    out int commonValid, out double corrFinal, out double finalProjRms);

                double deltaRms = i > 0 && double.IsFinite(st.HighRms) && double.IsFinite(prevRms)
                    ? st.HighRms - prevRms : double.NaN;
                double deltaProj = i > 0 && double.IsFinite(finalProjRms) && double.IsFinite(prevProj)
                    ? finalProjRms - prevProj : double.NaN;

                sb.AppendLine(
                    metricName + "," + stage.Spec.SlotIndex + "," + stage.Spec.Id + "," + stage.Spec.AssumedName + ","
                    + st.Valid + "," + st.Missing + "," + F(st.Mean) + ","
                    + F(st.HighRms) + "," + F(st.HighP95) + "," + F(st.HighMax) + "," + F(st.Band2To4) + ","
                    + F(deltaRms) + "," + commonValid + "," + F(corrFinal) + ","
                    + F(finalProjRms) + "," + F(deltaProj));

                prevRms = st.HighRms;
                prevProj = finalProjRms;
            }
        }

        private static string BuildOriginSummary(List<StageAnalysis> analyses)
        {
            var sb = new StringBuilder(1024);
            sb.AppendLine($"[{Tag} 起源段サマリ] 最終段（気泡削り後）のうねり成分に対する各段の寄与（欠測はNA、0埋めなし）:");
            AppendMetricOrigin(sb, "Hshoulder", analyses, a => a.HShoulder);
            AppendMetricOrigin(sb, "Rshoulder", analyses, a => a.RShoulder);
            AppendMetricOrigin(sb, "Hcrest", analyses, a => a.HCrest);
            AppendMetricOrigin(sb, "Rcrest", analyses, a => a.RCrest);
            return sb.ToString();
        }

        private static void AppendMetricOrigin(
            StringBuilder sb, string metricName, List<StageAnalysis> analyses,
            Func<StageAnalysis, AzimuthSeriesStats> selector)
        {
            if (analyses.Count == 0)
            {
                sb.AppendLine("  " + metricName + ": データなし");
                return;
            }

            AzimuthSeriesStats finalStats = selector(analyses[analyses.Count - 1]);
            if (!double.IsFinite(finalStats.HighRms))
            {
                sb.AppendLine("  " + metricName + ": 最終段が欠測 (有効=" + finalStats.Valid + "/" + Sections + ") → 判定不可(NA)");
                return;
            }

            double bestContrib = double.NegativeInfinity;
            string bestStage = "NA";
            double prevProj = double.NaN;

            for (int i = 0; i < analyses.Count; i++)
            {
                AzimuthSeriesStats st = selector(analyses[i]);
                ComputeFinalProjection(st.Residuals, finalStats.Residuals, out _, out _, out double proj);
                double contrib = i == 0 ? proj
                    : (double.IsFinite(proj) && double.IsFinite(prevProj) ? proj - prevProj : double.NaN);
                if (double.IsFinite(contrib) && contrib > bestContrib)
                {
                    bestContrib = contrib;
                    bestStage = analyses[i].Spec.Id + "(" + analyses[i].Spec.AssumedName + ")";
                }
                prevProj = proj;
            }

            sb.AppendLine(
                "  " + metricName + ": 最終hf_rms=" + F(finalStats.HighRms) + "mm hf_p95=" + F(finalStats.HighP95)
                + "mm 有効=" + finalStats.Valid + "/" + Sections
                + " | 最終残存成分の最大増加段=" + bestStage + " (寄与=" + F(bestContrib) + "mm)");
        }

        private static void LogReport(
            CaptureContextInfo info, string outputDir, List<StageAnalysis> analyses, string csv)
        {
            var header = new StringBuilder(2048);
            header.AppendLine($"[{Tag} ふちの段別密度キャプチャ] 計測のみ・パラメータ変更なし（5ビーズ・Tenacious・Marble・雪の結晶・目標ギャップ{F(TargetGap, "F1")}mm）");
            header.AppendLine($"[{Tag}] 保存先: {outputDir}");
            header.AppendLine(
                $"[{Tag}] 押し切り状態: t={F(info.PressSimTimeSec, "F2")}s 実ギャップ={F(info.ActualGapMm)}mm "
                + $"粒子数={info.PressParticleCount} 平均温度={F(info.PressMeanTempC, "F2")}C 固化率={F(info.PressSolidFraction, "F4")} "
                + $"成形判定={info.PressFormingOutcome} FormedStamp={info.PressFormedStampActive}");
            header.AppendLine(
                $"[{Tag}] 離型後状態（キャプチャ時点）: t={F(info.SimTimeSec, "F2")}s "
                + $"(保持={F(info.HoldDurationSec, "F2")}s 離型上昇={F(info.ReleaseDurationSec, "F2")}s) "
                + $"離型条件到達={info.ReleaseReady} ヘッド高さ={F(info.ReleasedHeadHeightMm, "F1")}mm "
                + $"粒子数={info.ParticleCount} 平均温度={F(info.MeanTempC, "F2")}C 固化率={F(info.SolidFraction, "F4")} "
                + $"成形判定={info.FormingOutcome} FormedStamp={info.FormedStampActive} "
                + $"ボクセル幅={F(info.Grid[0].w, "F4")}mm しきい値={F(info.DensityThreshold)}");
            header.AppendLine($"[{Tag}] 段の対応表（想定段名 ↔ 実コード境界）:");
            for (int i = 0; i < analyses.Count; i++)
            {
                StageSpec spec = analyses[i].Spec;
                header.AppendLine("  " + spec.AssumedName + " -> " + spec.ActualBoundary + " | file=" + analyses[i].RawFileName);
            }
            header.AppendLine("  (注: DensityStageCaptures[5] は項目104パス撤去跡で stage 4 と同一のため未使用)");
            Debug.Log(header.ToString());

            Debug.Log($"[{Tag} 段別比較CSV]\n" + csv);
            Debug.Log(BuildOriginSummary(analyses));
        }

        private static string BuildStageJson(CaptureContextInfo info, StageAnalysis analysis)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("{");
            sb.AppendLine("  \"item\": 133,");
            sb.AppendLine("  \"stage_slot\": " + analysis.Spec.SlotIndex + ",");
            sb.AppendLine("  \"stage_id\": " + JsonString(analysis.Spec.Id) + ",");
            sb.AppendLine("  \"assumed_stage\": " + JsonString(analysis.Spec.AssumedName) + ",");
            sb.AppendLine("  \"actual_boundary\": " + JsonString(analysis.Spec.ActualBoundary) + ",");
            sb.AppendLine("  \"readback_ok\": " + (analysis.ReadbackOk ? "true" : "false") + ",");
            sb.AppendLine("  \"raw_file\": " + JsonString(analysis.RawFileName) + ",");
            sb.AppendLine("  \"data_type\": \"float32_le\",");
            sb.AppendLine("  \"layout\": \"z_y_x\",");
            sb.AppendLine("  \"volume_dims\": [" + VolumeWidth + ", " + VolumeHeight + ", " + VolumeDepth + "],");
            sb.AppendLine("  \"captured_at_utc\": " + JsonString(info.CapturedAtUtc) + ",");
            sb.AppendLine("  \"captured_at_local\": " + JsonString(info.CapturedAtLocal) + ",");
            sb.AppendLine("  \"sim_time_s\": " + JsonNumber(info.SimTimeSec) + ",");
            sb.AppendLine("  \"pour_end_time_s\": " + JsonNumber(info.PourEndTimeSec) + ",");
            sb.AppendLine("  \"scenario\": {");
            sb.AppendLine("    \"wax_kind\": \"Tenacious\",");
            sb.AppendLine("    \"base_kind\": \"Marble\",");
            sb.AppendLine("    \"stamp_head\": \"SnowflakeProduct\",");
            sb.AppendLine("    \"beads\": " + WaxBeadMelting.BeadsPerBatch + ",");
            sb.AppendLine("    \"particle_count\": " + info.ParticleCount + ",");
            sb.AppendLine("    \"particle_spacing_mm\": " + JsonNumber(info.ParticleSpacingMm) + ",");
            sb.AppendLine("    \"pour_temp_c\": " + JsonNumber(info.PourTemperatureC) + ",");
            sb.AppendLine("    \"target_gap_mm\": " + JsonNumber(TargetGap) + ",");
            sb.AppendLine("    \"actual_gap_mm\": " + JsonNumber(info.ActualGapMm) + ",");
            sb.AppendLine("    \"mean_temp_c\": " + JsonNumber(info.MeanTempC) + ",");
            sb.AppendLine("    \"solid_fraction\": " + JsonNumber(info.SolidFraction) + ",");
            sb.AppendLine("    \"forming_outcome\": " + JsonString(info.FormingOutcome) + ",");
            sb.AppendLine("    \"formed_stamp_active\": " + (info.FormedStampActive ? "true" : "false"));
            sb.AppendLine("  },");
            sb.AppendLine("  \"grid\": {");
            sb.AppendLine("    \"origin_mm\": [" + JsonNumber(info.Grid[0].x) + ", " + JsonNumber(info.Grid[0].y) + ", " + JsonNumber(info.Grid[0].z) + "],");
            sb.AppendLine("    \"voxel_size_mm\": " + JsonNumber(info.Grid[0].w) + ",");
            sb.AppendLine("    \"active_dims\": [" + JsonNumber(info.Grid[1].x) + ", " + JsonNumber(info.Grid[1].y) + ", " + JsonNumber(info.Grid[1].z) + "]");
            sb.AppendLine("  },");
            sb.AppendLine("  \"renderer_params\": {");
            sb.AppendLine("    \"density_threshold\": " + JsonNumber(info.DensityThreshold) + ",");
            sb.AppendLine("    \"blur_radius_mm\": " + JsonNumber(info.BlurRadius) + ",");
            sb.AppendLine("    \"blur_strength\": " + JsonNumber(info.BlurStrength) + ",");
            sb.AppendLine("    \"edge_preservation_strength\": " + JsonNumber(info.EdgePreservationStrength) + ",");
            sb.AppendLine("    \"rim_width_mm\": " + JsonNumber(info.RimWidth) + ",");
            sb.AppendLine("    \"rim_strength\": " + JsonNumber(info.RimStrength) + ",");
            sb.AppendLine("    \"pressed_surface_polish\": " + JsonNumber(info.PressedSurfacePolish) + ",");
            sb.AppendLine("    \"pressed_rim_polish_weight\": " + JsonNumber(info.PressedRimPolishWeight) + ",");
            sb.AppendLine("    \"outline_smoothing_strength\": " + JsonNumber(info.OutlineSmoothingStrength) + ",");
            sb.AppendLine("    \"rim_height_smoothing_strength\": " + JsonNumber(info.RimHeightSmoothingStrength) + ",");
            sb.AppendLine("    \"formed_edge_smoothing_strength\": " + JsonNumber(info.FormedEdgeSmoothingStrength));
            sb.AppendLine("  },");
            sb.AppendLine("  \"metrics\": {");
            sb.AppendLine("    \"Hshoulder\": " + BuildMetricJson(analysis.HShoulder) + ",");
            sb.AppendLine("    \"Rshoulder\": " + BuildMetricJson(analysis.RShoulder) + ",");
            sb.AppendLine("    \"Hcrest\": " + BuildMetricJson(analysis.HCrest) + ",");
            sb.AppendLine("    \"Rcrest\": " + BuildMetricJson(analysis.RCrest));
            sb.AppendLine("  }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string BuildMetricJson(AzimuthSeriesStats st)
        {
            return "{ \"valid_n\": " + st.Valid
                + ", \"missing_n\": " + st.Missing
                + ", \"mean_mm\": " + JsonNumber(st.Mean)
                + ", \"hf_rms_mm\": " + JsonNumber(st.HighRms)
                + ", \"hf_p95_mm\": " + JsonNumber(st.HighP95)
                + ", \"hf_max_mm\": " + JsonNumber(st.HighMax)
                + ", \"band2_4_mm\": " + JsonNumber(st.Band2To4)
                + " }";
        }

        private static string BuildManifestJson(CaptureContextInfo info, string outputDir, List<StageAnalysis> analyses)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("{");
            sb.AppendLine("  \"item\": 133,");
            sb.AppendLine("  \"output_dir\": " + JsonString(outputDir) + ",");
            sb.AppendLine("  \"captured_at_utc\": " + JsonString(info.CapturedAtUtc) + ",");
            sb.AppendLine("  \"sim_time_s\": " + JsonNumber(info.SimTimeSec) + ",");
            sb.AppendLine("  \"actual_gap_mm\": " + JsonNumber(info.ActualGapMm) + ",");
            sb.AppendLine("  \"forming_outcome\": " + JsonString(info.FormingOutcome) + ",");
            sb.AppendLine("  \"comparison_csv\": \"stage_comparison.csv\",");
            sb.AppendLine("  \"stages\": [");
            for (int i = 0; i < analyses.Count; i++)
            {
                StageAnalysis a = analyses[i];
                string comma = i + 1 < analyses.Count ? "," : "";
                sb.AppendLine("    { \"slot\": " + a.Spec.SlotIndex
                    + ", \"id\": " + JsonString(a.Spec.Id)
                    + ", \"assumed_stage\": " + JsonString(a.Spec.AssumedName)
                    + ", \"actual_boundary\": " + JsonString(a.Spec.ActualBoundary)
                    + ", \"raw_file\": " + JsonString(a.RawFileName)
                    + ", \"json_file\": " + JsonString(a.JsonFileName)
                    + ", \"readback_ok\": " + (a.ReadbackOk ? "true" : "false")
                    + " }" + comma);
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private readonly struct Float32FieldSampler
        {
            private readonly float[] volume;
            private readonly int width, height, slices, radiusCount;
            private readonly float originX, originY, originZ, voxel;
            private readonly float activeX, activeY, activeZ;
            private readonly float threshold, radialStep;

            public Float32FieldSampler(
                float[] volume, int width, int height, int slices,
                Vector4[] grid, float threshold, float radialStep, int radiusCount)
            {
                this.volume = volume;
                this.width = width;
                this.height = height;
                this.slices = slices;
                originX = grid[0].x;
                originY = grid[0].y;
                originZ = grid[0].z;
                voxel = grid[0].w;
                activeX = Mathf.Min(width, grid[1].x);
                activeY = Mathf.Min(height, grid[1].y);
                activeZ = Mathf.Min(slices, grid[1].z);
                this.threshold = threshold;
                this.radialStep = radialStep;
                this.radiusCount = radiusCount;
            }

            public float OuterCrossing(Vector2 direction, float edge, float y)
            {
                float outer = edge + OuterReach;
                float outside = SampleDensity(direction * outer, y);
                if (!float.IsFinite(outside) || outside >= threshold) return float.NaN;
                float prevR = outer;
                for (int i = 1; i < radiusCount; i++)
                {
                    float inner = Mathf.Max(edge - InnerReach, outer - i * radialStep);
                    float inside = SampleDensity(direction * inner, y);
                    if (!float.IsFinite(inside)) return float.NaN;
                    if (inside >= threshold)
                        return Mathf.Lerp(inner, prevR, (inside - threshold) / (inside - outside));
                    outside = inside;
                    prevR = inner;
                }
                return float.NaN;
            }

            public float TopCrossing(Vector2 direction, float radius, float topY, float bottomY, float heightStep)
            {
                if (radius <= 0f || topY <= bottomY || heightStep <= 0f) return float.NaN;
                Vector2 xz = direction * radius;
                float above = SampleDensity(xz, topY);
                if (!float.IsFinite(above) || above >= threshold) return float.NaN;
                int steps = Mathf.CeilToInt((topY - bottomY) / heightStep) + 1;
                float prevY = topY;
                for (int i = 1; i < steps; i++)
                {
                    float y = Mathf.Max(bottomY, topY - i * heightStep);
                    float below = SampleDensity(xz, y);
                    if (!float.IsFinite(below)) return float.NaN;
                    if (below >= threshold)
                        return Mathf.Lerp(y, prevY, (below - threshold) / (below - above));
                    above = below;
                    prevY = y;
                }
                return float.NaN;
            }

            public Vector3 OutwardNormal(Vector2 direction, float radius, float y)
            {
                if (!float.IsFinite(radius) || radius <= 0f || !float.IsFinite(y))
                    return new Vector3(float.NaN, float.NaN, float.NaN);
                Vector2 xz = direction * radius;
                float dx = SampleDensity(xz - new Vector2(voxel, 0f), y) - SampleDensity(xz + new Vector2(voxel, 0f), y);
                float dy = SampleDensity(xz, y - voxel) - SampleDensity(xz, y + voxel);
                float dz = SampleDensity(xz - new Vector2(0f, voxel), y) - SampleDensity(xz + new Vector2(0f, voxel), y);
                if (!float.IsFinite(dx) || !float.IsFinite(dy) || !float.IsFinite(dz))
                    return new Vector3(float.NaN, float.NaN, float.NaN);
                Vector3 outward = new(dx, dy, dz);
                float sqrMag = outward.sqrMagnitude;
                if (!float.IsFinite(sqrMag) || sqrMag <= 1e-8f)
                    return new Vector3(float.NaN, float.NaN, float.NaN);
                return outward / Mathf.Sqrt(sqrMag);
            }

            private float SampleDensity(Vector2 xz, float y)
            {
                float x = (xz.x - originX) / voxel - 0.5f;
                float gy = (y - originY) / voxel - 0.5f;
                float z = (xz.y - originZ) / voxel - 0.5f;
                int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(gy), iz = Mathf.FloorToInt(z);
                if (ix < 0 || iy < 0 || iz < 0 || ix + 1 >= activeX || iy + 1 >= activeY || iz + 1 >= activeZ)
                    return float.NaN;
                int index = (iz * height + iy) * width + ix;
                int nextZ = height * width;
                float fx = x - ix, fy = gy - iy, fz = z - iz;
                float lower = Mathf.Lerp(
                    Mathf.Lerp(volume[index], volume[index + 1], fx),
                    Mathf.Lerp(volume[index + width], volume[index + width + 1], fx), fy);
                float upper = Mathf.Lerp(
                    Mathf.Lerp(volume[index + nextZ], volume[index + nextZ + 1], fx),
                    Mathf.Lerp(volume[index + nextZ + width], volume[index + nextZ + width + 1], fx), fy);
                return Mathf.Lerp(lower, upper, fz);
            }
        }

        private static double Percentile(List<double> sorted, double fraction)
        {
            double index = (sorted.Count - 1) * fraction;
            int lower = (int)Math.Floor(index), upper = (int)Math.Ceiling(index);
            return sorted[lower] + (sorted[upper] - sorted[lower]) * (index - lower);
        }

        private static string F(float value, string format = "F3") =>
            float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string F(double value, string format = "F3") =>
            double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string JsonNumber(double value) =>
            double.IsFinite(value) ? value.ToString("G9", CultureInfo.InvariantCulture) : "null";

        private static string JsonString(string text)
        {
            if (text == null) return "null";
            var sb = new StringBuilder(text.Length + 2);
            sb.Append('"');
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
#endif
