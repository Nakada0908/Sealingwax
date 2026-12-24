#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // 項目168：完成シールの断面形状 計測（ぷっくり感の形状判定・計測のみ）。
    // 標準条件（5粒 / Fine 0.50mm / Tenacious / Marble / ろうそく炉100℃ / 注ぎ走査OFF / 壁OFF /
    // 待0s / 目標gap=1.1mm）で押印→冷却保持→離型まで実行し、最終描画深度から以下を記録する：
    //   1) 中心を通る断面の高さプロファイル（r=0〜14mm、0.25mm刻み、8方位の中央値・ばらつき）。
    //      実測外縁が14mmを超える場合は 14.25mm〜外縁も別ブロック [168 延長プロファイル] に併記。
    //   2) 代表値：中心高（r=0〜3mm平均）、ふち最高点の高さと半径位置、外側+1mm/+2mm地点の高さ。
    //   3) 同体積・半径の「半円筒（半円断面）」系プロファイル（A1 半楕円 / A2 正半円 / B 全体半楕円体）の参考値。
    // ソルバ・デモ・シェーダー・既定値は一切変更しない。新規 UAV なし。
    public static class WaxSealCrossSectionChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/計測（143〜172）/完成シールの断面形状（168）";
        private const string Tag = "168";
        private const string ProgressTitle = "168 完成シールの断面形状";

        private const double TickBudgetMs = 50.0;
        private const int MaxAsyncStepsPerTick = 8;

        // 標準条件（WaxPourPressCoolingChecks と同一 + 157 の冷却保持・離型）
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float PourDuration = 4.0f;
        private const float MaxSpoonTiltDegrees = 75f;
        private const float SpoonTiltDegreesPerSecond = 80f;
        private const int MaxMeltSteps = 3000;
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight;
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed;
        internal const float TargetGap = 1.1f;
        private const int MaxPressSteps = 4 * 120;
        private const int StopStagnantSteps = 6;
        private const int MaxHoldSteps = WaxHeadReleaseChecks.MaximumWaitSteps;
        private const int HoldPollSteps = WaxHeadReleaseChecks.SweepSampleSteps;
        private const int BubbleSeed = 6202;
        private const float RecessDepthThreshold = 0.05f;

        // 描画深度取得（5粒・gap 1.1mm で外縁が 14mm を超えても余裕で収まる視野半径 26mm）
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 26f;
        private const int RenderTargetSize = 1024;

        // 断面計測パラメータ
        private const int AzimuthCount = 8; // 0°, 45°, 90°, 135°, 180°, 225°, 270°, 315°
        private const float RequiredMaxRadiusMm = 14.0f;
        private const float ProfileStepMm = 0.25f;
        private const int RequiredProfileCount = 57; // r = 0.00..14.00mm (0.25mm 刻み)
        private const int ExtendedProfileCount = 97; // r = 0.00..24.00mm (0.25mm 刻み)
        private const float CenterRadiusMaxMm = 3.0f;
        private const int CenterProfileEndIndex = 12; // r = 3.00mm
        private const float RimSearchMinMm = 10.0f; // 雪の結晶柄は r < 9.6mm のため r >= 10.0mm はふち領域
        private const float RimSearchMaxMm = 24.5f;
        private const float RimSearchStepMm = 0.05f;
        private const float OuterSearchStartMm = 25.0f;
        private const float StampRadiusMm = WaxFluidSimulation.StampRadius; // 12.5mm

        private static IEnumerator<object> activeRun;

        internal static bool IsRunning => activeRun != null;

        private readonly struct DistributionStats
        {
            public readonly int Valid;
            public readonly int Total;
            public readonly double Median;
            public readonly double Iqr;
            public readonly double StdDev;
            public readonly double Min;
            public readonly double Max;

            public DistributionStats(int valid, int total, double median, double iqr, double stdDev, double min, double max)
            {
                Valid = valid;
                Total = total;
                Median = median;
                Iqr = iqr;
                StdDev = stdDev;
                Min = min;
                Max = max;
            }
        }

        private readonly struct AzimuthMetrics
        {
            public readonly float Degrees;
            public readonly double CenterMean;
            public readonly double PeakHeight;
            public readonly double PeakRadius;
            public readonly double HeightPlus1;
            public readonly double HeightPlus2;
            public readonly double Drop1;
            public readonly double Drop2;
            public readonly double Ratio1;
            public readonly double Ratio2;
            public readonly double OuterRadius;

            public AzimuthMetrics(
                float degrees,
                double centerMean,
                double peakHeight,
                double peakRadius,
                double heightPlus1,
                double heightPlus2,
                double drop1,
                double drop2,
                double ratio1,
                double ratio2,
                double outerRadius)
            {
                Degrees = degrees;
                CenterMean = centerMean;
                PeakHeight = peakHeight;
                PeakRadius = peakRadius;
                HeightPlus1 = heightPlus1;
                HeightPlus2 = heightPlus2;
                Drop1 = drop1;
                Drop2 = drop2;
                Ratio1 = ratio1;
                Ratio2 = ratio2;
                OuterRadius = outerRadius;
            }
        }

        private readonly struct VolumeInfo
        {
            public readonly double TotalVolumeMm3;
            public readonly double InnerVolumeMm3;
            public readonly double OuterVolumeMm3;
            public readonly double TotalAreaMm2;
            public readonly double EquivalentRadiusMm;
            public readonly double Outline256MeanRadiusMm;
            public readonly int Outline256Valid;
            public readonly int ValidPixels;

            public VolumeInfo(
                double totalVolumeMm3,
                double innerVolumeMm3,
                double outerVolumeMm3,
                double totalAreaMm2,
                double equivalentRadiusMm,
                double outline256MeanRadiusMm,
                int outline256Valid,
                int validPixels)
            {
                TotalVolumeMm3 = totalVolumeMm3;
                InnerVolumeMm3 = innerVolumeMm3;
                OuterVolumeMm3 = outerVolumeMm3;
                TotalAreaMm2 = totalAreaMm2;
                EquivalentRadiusMm = equivalentRadiusMm;
                Outline256MeanRadiusMm = outline256MeanRadiusMm;
                Outline256Valid = outline256Valid;
                ValidPixels = validPixels;
            }
        }

        private readonly struct RunContextInfo
        {
            public readonly int TargetParticleCount;
            public readonly int PouredCount;
            public readonly int MeltSteps;
            public readonly int PourSteps;
            public readonly int PressSteps;
            public readonly int PressBoostSteps;
            public readonly bool ReachedTarget;
            public readonly bool BlockedBySolid;
            public readonly float ActualGapMm;
            public readonly int HoldSteps;
            public readonly bool ReleaseReady;
            public readonly float SolidFractionAtRelease;
            public readonly string FormingOutcome;
            public readonly bool FormedStampActive;
            public readonly float VoxelMm;
            public readonly int DepthSize;
            public readonly float PixelMm;

            public RunContextInfo(
                int targetParticleCount,
                int pouredCount,
                int meltSteps,
                int pourSteps,
                int pressSteps,
                int pressBoostSteps,
                bool reachedTarget,
                bool blockedBySolid,
                float actualGapMm,
                int holdSteps,
                bool releaseReady,
                float solidFractionAtRelease,
                string formingOutcome,
                bool formedStampActive,
                float voxelMm,
                int depthSize,
                float pixelMm)
            {
                TargetParticleCount = targetParticleCount;
                PouredCount = pouredCount;
                MeltSteps = meltSteps;
                PourSteps = pourSteps;
                PressSteps = pressSteps;
                PressBoostSteps = pressBoostSteps;
                ReachedTarget = reachedTarget;
                BlockedBySolid = blockedBySolid;
                ActualGapMm = actualGapMm;
                HoldSteps = holdSteps;
                ReleaseReady = releaseReady;
                SolidFractionAtRelease = solidFractionAtRelease;
                FormingOutcome = formingOutcome;
                FormedStampActive = formedStampActive;
                VoxelMm = voxelMm;
                DepthSize = depthSize;
                PixelMm = pixelMm;
            }
        }

        private readonly struct ProfileSummary
        {
            public readonly DistributionStats[] RadiusStats;
            public readonly double[] MedianHeights;
            public readonly double CenterMeanFromMedianProfile;
            public readonly int CenterMeanFromMedianValid;
            public readonly double DiskCenterAllMean;
            public readonly int DiskCenterAllCount;
            public readonly double DiskCenterPlainMean;
            public readonly int DiskCenterPlainCount;
            public readonly AzimuthMetrics[] Azimuths;
            public readonly DistributionStats CenterMeanByAzimuth;
            public readonly DistributionStats PeakHeight;
            public readonly DistributionStats PeakRadius;
            public readonly DistributionStats HeightPlus1;
            public readonly DistributionStats HeightPlus2;
            public readonly DistributionStats Drop1;
            public readonly DistributionStats Drop2;
            public readonly DistributionStats Ratio1;
            public readonly DistributionStats Ratio2;
            public readonly DistributionStats OuterRadius;
            public readonly double MedianProfilePeakHeight;
            public readonly double MedianProfilePeakRadius;
            public readonly double MedianProfilePlus1;
            public readonly double MedianProfilePlus2;
            public readonly double MaxOuterRadius;
            public readonly VolumeInfo Volume;

            public ProfileSummary(
                DistributionStats[] radiusStats,
                double[] medianHeights,
                double centerMeanFromMedianProfile,
                int centerMeanFromMedianValid,
                double diskCenterAllMean,
                int diskCenterAllCount,
                double diskCenterPlainMean,
                int diskCenterPlainCount,
                AzimuthMetrics[] azimuths,
                DistributionStats centerMeanByAzimuth,
                DistributionStats peakHeight,
                DistributionStats peakRadius,
                DistributionStats heightPlus1,
                DistributionStats heightPlus2,
                DistributionStats drop1,
                DistributionStats drop2,
                DistributionStats ratio1,
                DistributionStats ratio2,
                DistributionStats outerRadius,
                double medianProfilePeakHeight,
                double medianProfilePeakRadius,
                double medianProfilePlus1,
                double medianProfilePlus2,
                double maxOuterRadius,
                VolumeInfo volume)
            {
                RadiusStats = radiusStats;
                MedianHeights = medianHeights;
                CenterMeanFromMedianProfile = centerMeanFromMedianProfile;
                CenterMeanFromMedianValid = centerMeanFromMedianValid;
                DiskCenterAllMean = diskCenterAllMean;
                DiskCenterAllCount = diskCenterAllCount;
                DiskCenterPlainMean = diskCenterPlainMean;
                DiskCenterPlainCount = diskCenterPlainCount;
                Azimuths = azimuths;
                CenterMeanByAzimuth = centerMeanByAzimuth;
                PeakHeight = peakHeight;
                PeakRadius = peakRadius;
                HeightPlus1 = heightPlus1;
                HeightPlus2 = heightPlus2;
                Drop1 = drop1;
                Drop2 = drop2;
                Ratio1 = ratio1;
                Ratio2 = ratio2;
                OuterRadius = outerRadius;
                MedianProfilePeakHeight = medianProfilePeakHeight;
                MedianProfilePeakRadius = medianProfilePeakRadius;
                MedianProfilePlus1 = medianProfilePlus1;
                MedianProfilePlus2 = medianProfilePlus2;
                MaxOuterRadius = maxOuterRadius;
                Volume = volume;
            }
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() =>
            activeRun == null
            && !WaxRimStepOriginChecks.IsRunning
            && !WaxRimConditionChecks.IsRunning
            && !WaxRimSweepChecks.IsRunning
            && !WaxConsolidatedChecks.IsRunning
            && !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(Menu)]
        public static void Run()
        {
            if (!CanRun()) return;
            Require(!EditorApplication.isPlayingOrWillChangePlaymode,
                $"[{Tag}] Play 停止中に実行してください。");
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                $"[{Tag}] Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            Debug.Log($"[{Tag}] 計測開始: 完成シールの断面形状（5粒 / Fine 0.50mm / Tenacious / Marble / ろうそく炉100℃ / 注ぎ走査OFF / 壁OFF / 待0s / 目標gap={F(TargetGap, "F2")}mm）");
            activeRun = RunRoutine(shader, lit).GetEnumerator();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void Tick()
        {
            try
            {
                if (activeRun == null || !activeRun.MoveNext()) Stop();
            }
            catch (Exception error)
            {
                Stop();
                Debug.LogException(error);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                Debug.Log($"[{Tag}] PlayMode 切替のため計測を安全に中断しました。");
                Stop();
            }
        }

        private static void Stop()
        {
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            var current = activeRun;
            activeRun = null;
            try
            {
                current?.Dispose();
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
            }
        }

        private static bool UpdateProgress(string info, float progress)
        {
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar(ProgressTitle, info, Mathf.Clamp01(progress));
        }

        private static IEnumerable<object> RunRoutine(ComputeShader shader, Shader lit)
        {
            var tickWatch = Stopwatch.StartNew();
            ComputeShader solver = null;
            WaxStampHead generatedHead = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;
            GameObject host = null;
            RenderTexture target = null;
            WaxDensityFieldRenderer density = null;
            NativeArray<Vector2> depthCopy = default;

            try
            {
                // 標準セットアップ（WaxPourPressCoolingChecks と同一）
                solver = UnityEngine.Object.Instantiate(shader);
                WaxStampHead head = WaxStampHead.LoadSnowflake(out generatedHead);
                fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
                fluid.Initialize(solver);
                fluid.SetStampMode(WaxStampMode.Product, head);
                fluid.SetBaseKind(WaxBaseKind.Marble);
                fluid.ResetMelting();
                fluid.SetWaxKind(WaxKind.Tenacious);
                fluid.SetFurnace(WaxFurnace.Candle);
                fluid.SetFluorineSpoon(false);
                fluid.SetSpoonWallAdhesionEnabled(false);
                fluid.SetContainerWallEnabled(false);
                fluid.SetPourScanEnabled(false);
                fluid.SetColorExchange(0f, fluid.ColorStirringExchange);
                fluid.SetBubbleSeed(BubbleSeed);

                stage = new WaxMeltingStage(null, lit, fluid);
                stage.ResetTools();

                var beads = new WaxBeadMelting(fluid.PortionsPerBead)
                {
                    TemperatureLimit = fluid.TemperatureLimit,
                };
                Require(beads.AddBatch(), $"[{Tag}] 標準5粒バッチの準備に失敗しました。");
                int targetParticleCount = beads.BatchParticleCount;
                stage.BeginBeadDrop(beads);
                beads.Heating = true;

                bool Emit(int bead, int first, int count) =>
                    stage.Emit(bead, first, count, beads.Temperature, beads);

                // フェーズ1: 全溶融
                int meltSteps = 0;
                int stepsThisTick = 0;
                while ((beads.SolidGrams > 0m || fluid.Count < targetParticleCount) && meltSteps < MaxMeltSteps)
                {
                    beads.Step(Dt, fluid.Kind, Emit);
                    stage.StepBeadDrop(beads, Dt);
                    fluid.SetSpoonTemperature(beads.SpoonTemperature);
                    fluid.Step(false, RaisedHeight, 0f);
                    meltSteps++;
                    stepsThisTick++;

                    if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            $"全溶融準備中 ({fluid.Count}/{targetParticleCount}粒, {meltSteps}step)",
                            0.12f * (meltSteps / (float)MaxMeltSteps)))
                        {
                            Debug.Log($"[{Tag}] 全溶融準備中に中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }
                Require(beads.SolidGrams == 0m && fluid.Count == targetParticleCount,
                    $"[{Tag}] {MaxMeltSteps} ステップ以内に全溶融しませんでした (solid={beads.SolidGrams}g, count={fluid.Count}/{targetParticleCount})。");

                yield return null;
                tickWatch.Restart();

                // フェーズ2: 注ぎ（4.0s、注ぎ走査 OFF）
                int pourSteps = Mathf.RoundToInt(PourDuration / Dt);
                float angle = 0f;
                stepsThisTick = 0;
                for (int step = 1; step <= pourSteps; step++)
                {
                    float elapsed = step * Dt;
                    if (angle < MaxSpoonTiltDegrees)
                    {
                        angle = Mathf.Min(MaxSpoonTiltDegrees, SpoonTiltDegreesPerSecond * elapsed);
                        if (angle > 0f) beads.Heating = false;
                        fluid.SetSpoonPose(angle, 0f, 0f);
                    }
                    beads.Step(Dt, fluid.Kind, Emit);
                    stage.StepBeadDrop(beads, Dt);
                    fluid.SetSpoonTemperature(beads.SpoonTemperature);
                    fluid.Step(false, RaisedHeight, 0f);
                    stepsThisTick++;

                    if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            $"注ぎ中 t={F(elapsed, "F1")}s / {F(PourDuration, "F1")}s",
                            0.12f + 0.13f * (step / (float)pourSteps)))
                        {
                            Debug.Log($"[{Tag}] 注ぎ中に中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                // フェーズ3: 注ぎ完了捕捉（待ち0s）
                Require(fluid.CapturePouredWax(), $"[{Tag}] 注ぎ後の蝋が流出しません。");
                fluid.Reset();
                fluid.SetSpoonPose(0f, 0f, 0f);
                int pouredCount = fluid.Count;

                yield return null;
                tickWatch.Restart();

                // フェーズ4: 押印降下（目標 gap 1.1mm）
                fluid.ReadPressStart(0f, 0f);
                float height = RaisedHeight;
                int pressSteps = 0;
                int pressBoostSteps = 0;
                int stagnantSteps = 0;
                bool reachedTarget = false;
                bool blockedBySolid = false;
                stepsThisTick = 0;
                while (pressSteps < MaxPressSteps)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                    float candidate = Mathf.Max(TargetGap, Mathf.MoveTowards(height, TargetGap, speed * Dt));
                    float nextHeight = fluid.Step(true, candidate, 0f, 0f, false);
                    pressSteps++;
                    if (fluid.PressWindowBoostActive) pressBoostSteps++;
                    stepsThisTick++;

                    bool stopped = nextHeight > candidate;
                    blockedBySolid = stopped;
                    bool reachedGap = !stopped && nextHeight <= TargetGap;
                    if (stopped && Mathf.Abs(nextHeight - height) < 1e-4f)
                        stagnantSteps++;
                    else
                        stagnantSteps = 0;

                    height = nextHeight;
                    if (reachedGap)
                    {
                        reachedTarget = true;
                        break;
                    }
                    if (stagnantSteps >= StopStagnantSteps) break;

                    if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            $"押印降下中 gap={F(height, "F2")}mm ({pressSteps}step)",
                            0.25f + 0.15f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap))))
                        {
                            Debug.Log($"[{Tag}] 押印降下中に中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                // フェーズ5: 製品柄成形評価
                float pressFinalHeight = height;
                fluid.EvaluateProductForming(TargetGap);
                fluid.ReadThermalSummary(measureHeadContact: true);

                // フェーズ6: 冷却保持（離型条件到達まで）
                int holdSteps = 0;
                while (!fluid.CanReleaseHead && holdSteps < MaxHoldSteps)
                {
                    for (int i = 0; i < HoldPollSteps && holdSteps < MaxHoldSteps; i++, holdSteps++)
                        height = fluid.Step(true, TargetGap, 0f, 0f, false);
                    fluid.ReadThermalSummary(measureHeadContact: true);

                    if (tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs || fluid.Count >= 12000)
                    {
                        if (UpdateProgress(
                            $"冷却保持中 {F(holdSteps * Dt, "F1")}s 固化率={F(fluid.SolidFraction * 100f, "F1")}%",
                            0.40f + 0.35f * Mathf.Clamp01(
                                fluid.SolidFraction / Mathf.Max(1e-4f, fluid.HeadReleaseSolidFraction))))
                        {
                            Debug.Log($"[{Tag}] 冷却保持中に中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                    }
                }
                bool releaseReady = fluid.CanReleaseHead;
                float solidFractionAtRelease = fluid.SolidFraction;
                if (!releaseReady)
                {
                    Debug.LogWarning($"[{Tag}] 離型条件未到達のまま離型へ進みます: "
                        + $"保持={F(holdSteps * Dt, "F1")}s 固化率={F(solidFractionAtRelease, "F4")}");
                }

                yield return null;
                tickWatch.Restart();

                // フェーズ7: ヘッド離型上昇
                stepsThisTick = 0;
                while (height < RaisedHeight)
                {
                    height = Mathf.MoveTowards(height, RaisedHeight, PressSpeed * Dt);
                    fluid.Step(height < RaisedHeight, height, 0f, 0f, releasing: true);
                    stepsThisTick++;
                    if (stepsThisTick >= MaxAsyncStepsPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress($"ヘッド離型上昇中 height={F(height, "F1")}mm", 0.80f))
                        {
                            Debug.Log($"[{Tag}] ヘッド離型上昇中に中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                // フェーズ8: 完成シールの最終描画深度取得（新規 UAV なし）
                if (UpdateProgress("最終描画深度を取得中", 0.88f))
                {
                    Debug.Log($"[{Tag}] 深度取得前に中断しました。");
                    yield break;
                }

                host = new GameObject($"{Tag} 計測カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
                target = new RenderTexture(RenderTargetSize, RenderTargetSize, 24, RenderTextureFormat.ARGB32);
                var camera = host.GetComponent<Camera>();
                UniversalRenderPipeline.SingleCameraRequest request =
                    WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{Tag}] URP の描画リクエストに対応していません。");

                density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f };
                Require(density.Error == null, $"[{Tag}] 密度レンダラー初期化失敗: {density.Error}");
                density.EnableDepthCapture();
                density.EnableGridCapture();
                density.SetPressedSurface(pressFinalHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);

                NativeArray<Vector2> depthTemp = WaxImprintChecks.ReadImprintDepth(
                    camera, request, density, Tag, out int depthSize);
                depthCopy = new NativeArray<Vector2>(depthTemp.Length, Allocator.Persistent);
                depthTemp.CopyTo(depthCopy);

                Vector4[] grid = density.CapturedGridData;
                float voxelMm = (grid != null && grid.Length > 0 && float.IsFinite(grid[0].w) && grid[0].w > 0f)
                    ? grid[0].w : float.NaN;
                string formingOutcome = fluid.PatternFormingOutcome.ToString();
                bool formedStampActive = fluid.FormedStamp != null;
                Texture2D heightfield = head.Heightfield;
                float pixelMm = depthSize > 0 ? 2f * ViewHalfHeight / depthSize : float.NaN;

                // 断面解析前に GPU リソースを解放
                density.Dispose();
                density = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                target = null;
                UnityEngine.Object.DestroyImmediate(host);
                host = null;
                stage.Dispose();
                stage = null;
                fluid.Dispose();
                fluid = null;
                UnityEngine.Object.DestroyImmediate(solver);
                solver = null;

                if (UpdateProgress("断面プロファイルを集計中", 0.95f))
                {
                    Debug.Log($"[{Tag}] 集計前に中断しました。");
                    yield break;
                }

                ProfileSummary summary = AnalyzeCrossSection(depthCopy, depthSize, heightfield);

                var info = new RunContextInfo(
                    targetParticleCount,
                    pouredCount,
                    meltSteps,
                    pourSteps,
                    pressSteps,
                    pressBoostSteps,
                    reachedTarget,
                    blockedBySolid,
                    pressFinalHeight,
                    holdSteps,
                    releaseReady,
                    solidFractionAtRelease,
                    formingOutcome,
                    formedStampActive,
                    voxelMm,
                    depthSize,
                    pixelMm);

                Debug.Log(FormatSummaryBlock(info, summary));
                Debug.Log(FormatProfileBlock(summary, 0, RequiredProfileCount - 1,
                    "[168 断面プロファイル] 中心を通る断面高さ（r=0.00〜14.00mm、0.25mm刻み、8方位）"));
                if (double.IsFinite(summary.MaxOuterRadius) && summary.MaxOuterRadius > RequiredMaxRadiusMm)
                {
                    int extEnd = Math.Min(
                        ExtendedProfileCount - 1,
                        Mathf.CeilToInt((float)(summary.MaxOuterRadius / ProfileStepMm)));
                    if (extEnd >= RequiredProfileCount)
                    {
                        Debug.Log(FormatProfileBlock(summary, RequiredProfileCount, extEnd,
                            $"[168 延長プロファイル] 実測外縁が14mm超のため延長表示（r=14.25〜{F(extEnd * ProfileStepMm, "F2")}mm、0.25mm刻み、8方位）"));
                    }
                }
                Debug.Log(FormatAzimuthBlock(summary));
            }
            finally
            {
                if (depthCopy.IsCreated) depthCopy.Dispose();
                density?.Dispose();
                stage?.Dispose();
                fluid?.Dispose();
                WaxStampHead.DestroyGenerated(generatedHead);
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }
            }
        }

        private static ProfileSummary AnalyzeCrossSection(
            NativeArray<Vector2> depth, int size, Texture2D heightfield)
        {
            float pixel = 2f * ViewHalfHeight / size;
            float center = 0.5f * size - 0.5f;

            var directions = new Vector2[AzimuthCount];
            var degrees = new float[AzimuthCount];
            for (int a = 0; a < AzimuthCount; a++)
            {
                float deg = a * (360f / AzimuthCount);
                degrees[a] = deg;
                float rad = deg * Mathf.Deg2Rad;
                directions[a] = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            }

            // 1) 8方位 × 0.25mm刻み（0..24mm）の高さプロファイル
            var samplesByRadius = new List<double>[ExtendedProfileCount];
            for (int k = 0; k < ExtendedProfileCount; k++)
                samplesByRadius[k] = new List<double>(AzimuthCount);

            var centerMeans = new List<double>(AzimuthCount);
            var peakHeights = new List<double>(AzimuthCount);
            var peakRadii = new List<double>(AzimuthCount);
            var plus1List = new List<double>(AzimuthCount);
            var plus2List = new List<double>(AzimuthCount);
            var drop1List = new List<double>(AzimuthCount);
            var drop2List = new List<double>(AzimuthCount);
            var ratio1List = new List<double>(AzimuthCount);
            var ratio2List = new List<double>(AzimuthCount);
            var outerRadii = new List<double>(AzimuthCount);
            var azimuths = new AzimuthMetrics[AzimuthCount];

            for (int a = 0; a < AzimuthCount; a++)
            {
                Vector2 dir = directions[a];
                double cSum = 0d;
                int cCount = 0;
                for (int k = 0; k < ExtendedProfileCount; k++)
                {
                    float r = k * ProfileStepMm;
                    float h = DepthHeightAt(depth, size, pixel, center, dir, r);
                    if (float.IsFinite(h))
                    {
                        samplesByRadius[k].Add(h);
                        if (k <= CenterProfileEndIndex)
                        {
                            cSum += h;
                            cCount++;
                        }
                    }
                }
                double cMean = cCount > 0 ? cSum / cCount : double.NaN;
                if (double.IsFinite(cMean)) centerMeans.Add(cMean);

                // 2) ふち最高点（r=10.00〜24.50mm、0.05mm刻み）と外側+1mm/+2mm
                double pHeight = double.NegativeInfinity;
                double pRadius = double.NaN;
                int rimSteps = Mathf.RoundToInt((RimSearchMaxMm - RimSearchMinMm) / RimSearchStepMm);
                for (int i = 0; i <= rimSteps; i++)
                {
                    float r = RimSearchMinMm + i * RimSearchStepMm;
                    float h = DepthHeightAt(depth, size, pixel, center, dir, r);
                    if (float.IsFinite(h) && h > pHeight)
                    {
                        pHeight = h;
                        pRadius = r;
                    }
                }

                double hPlus1 = double.NaN;
                double hPlus2 = double.NaN;
                double drop1 = double.NaN;
                double drop2 = double.NaN;
                double ratio1 = double.NaN;
                double ratio2 = double.NaN;
                if (double.IsFinite(pRadius) && double.IsFinite(pHeight))
                {
                    peakHeights.Add(pHeight);
                    peakRadii.Add(pRadius);

                    float hp1 = DepthHeightAt(depth, size, pixel, center, dir, (float)pRadius + 1.0f);
                    float hp2 = DepthHeightAt(depth, size, pixel, center, dir, (float)pRadius + 2.0f);
                    if (float.IsFinite(hp1))
                    {
                        hPlus1 = hp1;
                        drop1 = pHeight - hPlus1;
                        ratio1 = pHeight > 1e-6d ? hPlus1 / pHeight : double.NaN;
                        plus1List.Add(hPlus1);
                        drop1List.Add(drop1);
                        if (double.IsFinite(ratio1)) ratio1List.Add(ratio1);
                    }
                    if (float.IsFinite(hp2))
                    {
                        hPlus2 = hp2;
                        drop2 = pHeight - hPlus2;
                        ratio2 = pHeight > 1e-6d ? hPlus2 / pHeight : double.NaN;
                        plus2List.Add(hPlus2);
                        drop2List.Add(drop2);
                        if (double.IsFinite(ratio2)) ratio2List.Add(ratio2);
                    }
                }
                else
                {
                    pHeight = double.NaN;
                }

                // 外縁半径（25.0mm から内側へ 0.05mm 刻み）
                double rOuter = double.NaN;
                int outerSteps = Mathf.RoundToInt(OuterSearchStartMm / RimSearchStepMm);
                for (int i = 0; i < outerSteps; i++)
                {
                    float r = OuterSearchStartMm - i * RimSearchStepMm;
                    if (r <= 0f) break;
                    int tx = Mathf.RoundToInt(dir.x * (r / pixel) + center);
                    int ty = Mathf.RoundToInt(dir.y * (r / pixel) + center);
                    if ((uint)tx >= (uint)size || (uint)ty >= (uint)size) continue;
                    if (depth[ty * size + tx].x > 0f && float.IsFinite(depth[ty * size + tx].x))
                    {
                        rOuter = r;
                        break;
                    }
                }
                if (double.IsFinite(rOuter)) outerRadii.Add(rOuter);

                azimuths[a] = new AzimuthMetrics(
                    degrees[a], cMean, pHeight, pRadius,
                    hPlus1, hPlus2, drop1, drop2, ratio1, ratio2, rOuter);
            }

            var radiusStats = new DistributionStats[ExtendedProfileCount];
            var medianHeights = new double[ExtendedProfileCount];
            for (int k = 0; k < ExtendedProfileCount; k++)
            {
                radiusStats[k] = ComputeDistribution(samplesByRadius[k], AzimuthCount);
                medianHeights[k] = radiusStats[k].Median;
            }

            // 主指標: 8方位中央値プロファイルの r=0.00〜3.00mm（13点）平均
            double medCenterSum = 0d;
            int medCenterValid = 0;
            for (int k = 0; k <= CenterProfileEndIndex; k++)
            {
                if (double.IsFinite(medianHeights[k]))
                {
                    medCenterSum += medianHeights[k];
                    medCenterValid++;
                }
            }
            double centerMeanFromMed = medCenterValid > 0 ? medCenterSum / medCenterValid : double.NaN;

            // 参考: 8方位中央値プロファイル（r >= 10.0mm）上の最高点と +1mm / +2mm
            int rimStartIdx = Mathf.RoundToInt(RimSearchMinMm / ProfileStepMm);
            double medPeakH = double.NegativeInfinity;
            int medPeakIdx = -1;
            for (int k = rimStartIdx; k < ExtendedProfileCount; k++)
            {
                if (double.IsFinite(medianHeights[k]) && medianHeights[k] > medPeakH)
                {
                    medPeakH = medianHeights[k];
                    medPeakIdx = k;
                }
            }
            double medPeakR = double.NaN;
            double medPlus1 = double.NaN;
            double medPlus2 = double.NaN;
            if (medPeakIdx >= 0)
            {
                medPeakR = medPeakIdx * ProfileStepMm;
                int plus1Idx = medPeakIdx + Mathf.RoundToInt(1.0f / ProfileStepMm);
                int plus2Idx = medPeakIdx + Mathf.RoundToInt(2.0f / ProfileStepMm);
                if (plus1Idx < ExtendedProfileCount) medPlus1 = medianHeights[plus1Idx];
                if (plus2Idx < ExtendedProfileCount) medPlus2 = medianHeights[plus2Idx];
            }
            else
            {
                medPeakH = double.NaN;
            }

            // 3) 2D 円盤中心高・体積・面積・256方位平均外縁半径
            double pixelArea = (double)pixel * pixel;
            double centerRadiusSq = (double)CenterRadiusMaxMm * CenterRadiusMaxMm;
            double stampRadiusSq = (double)StampRadiusMm * StampRadiusMm;
            double totalVol = 0d;
            double innerVol = 0d;
            double outerVol = 0d;
            double totalArea = 0d;
            int validPixels = 0;

            double diskAllSum = 0d;
            int diskAllCount = 0;
            double diskPlainSum = 0d;
            int diskPlainCount = 0;

            for (int y = 0; y < size; y++)
            {
                float wz = (y - center) * pixel;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float d = depth[row + x].x;
                    if (d <= 0f || !float.IsFinite(d)) continue;
                    double h = (double)CameraY - d;
                    if (h <= 0d || !double.IsFinite(h)) continue;

                    float wx = (x - center) * pixel;
                    double rSq = (double)wx * wx + (double)wz * wz;
                    double vol = h * pixelArea;

                    validPixels++;
                    totalArea += pixelArea;
                    totalVol += vol;
                    if (rSq <= stampRadiusSq) innerVol += vol;
                    else outerVol += vol;

                    if (rSq <= centerRadiusSq)
                    {
                        diskAllSum += h;
                        diskAllCount++;
                        if (heightfield != null && WaxStampHeightfield.Sample(heightfield, new Vector2(wx, wz)) < RecessDepthThreshold)
                        {
                            diskPlainSum += h;
                            diskPlainCount++;
                        }
                    }
                }
            }

            double eqRadius = totalArea > 0d ? Math.Sqrt(totalArea / Math.PI) : double.NaN;
            double diskAllMean = diskAllCount > 0 ? diskAllSum / diskAllCount : double.NaN;
            double diskPlainMean = diskPlainCount > 0 ? diskPlainSum / diskPlainCount : double.NaN;

            // 256方位外縁半径（既存 WaxImprintChecks.ReadOutlineRadii を再利用）
            Vector2[] outlineDirs = WaxImprintChecks.RimOutlineDirections();
            float[] outlineRadii256 = WaxImprintChecks.ReadOutlineRadii(
                depth.ToArray(), size, ViewHalfHeight, outlineDirs, innerRadius: 2.5f);
            double outlineSum = 0d;
            int outlineValid = 0;
            for (int i = 0; i < outlineRadii256.Length; i++)
            {
                float r = outlineRadii256[i];
                if (r > 0f && float.IsFinite(r))
                {
                    outlineSum += r;
                    outlineValid++;
                }
            }
            double outlineMean = outlineValid > 0 ? outlineSum / outlineValid : double.NaN;

            DistributionStats outerStats = ComputeDistribution(outerRadii, AzimuthCount);
            double maxOuterRadius = double.IsFinite(outerStats.Max) ? outerStats.Max : double.NaN;
            if (double.IsFinite(outlineMean) && (!double.IsFinite(maxOuterRadius) || outlineMean > maxOuterRadius))
                maxOuterRadius = outlineMean;

            var volumeInfo = new VolumeInfo(
                totalVol, innerVol, outerVol, totalArea, eqRadius, outlineMean, outlineValid, validPixels);

            return new ProfileSummary(
                radiusStats,
                medianHeights,
                centerMeanFromMed,
                medCenterValid,
                diskAllMean,
                diskAllCount,
                diskPlainMean,
                diskPlainCount,
                azimuths,
                ComputeDistribution(centerMeans, AzimuthCount),
                ComputeDistribution(peakHeights, AzimuthCount),
                ComputeDistribution(peakRadii, AzimuthCount),
                ComputeDistribution(plus1List, AzimuthCount),
                ComputeDistribution(plus2List, AzimuthCount),
                ComputeDistribution(drop1List, AzimuthCount),
                ComputeDistribution(drop2List, AzimuthCount),
                ComputeDistribution(ratio1List, AzimuthCount),
                ComputeDistribution(ratio2List, AzimuthCount),
                outerStats,
                medPeakH,
                medPeakR,
                medPlus1,
                medPlus2,
                maxOuterRadius,
                volumeInfo);
        }

        // 221: 157 の密度断面と 168 の描画深度を共通の放射格子で集計する。
        internal sealed class RimProfile
        {
            internal const int Directions = 256;
            private const float Radius = WaxFluidSimulation.StampRadius;
            private readonly float[] radii;
            private readonly float plane;
            private readonly RimMetrics[] metrics = new RimMetrics[Directions];
            internal readonly string Name;
            internal readonly float[][] Heights = new float[Directions][];

            internal RimProfile(string name, float[] radii, float plane)
            {
                Name = name;
                this.radii = radii;
                this.plane = plane;
                for (int a = 0; a < Directions; a++)
                {
                    Heights[a] = new float[radii.Length];
                    Array.Fill(Heights[a], float.NaN);
                }
            }

            private sealed class RimMetrics
            {
                internal float Outer = float.NaN;
                internal float PeakOffset = float.NaN;
                internal float PeakAbovePlane = float.NaN;
                internal float Rise = float.NaN;
                internal float ValleyRadius = float.NaN;
                internal float ValleyDepth = float.NaN;
                internal float ValleyWidth = float.NaN;
                internal float ValleyAbovePlane = float.NaN;
            }

            private RimMetrics Measure(float[] h)
            {
                var result = new RimMetrics();
                int peak = -1;
                for (int k = 0; k < h.Length; k++)
                {
                    if (!float.IsFinite(h[k])) continue;
                    result.Outer = radii[k];
                    if (radii[k] >= Radius && (peak < 0 || h[k] > h[peak])) peak = k;
                }
                if (peak < 0) return result;
                result.PeakOffset = radii[peak] - Radius;
                result.PeakAbovePlane = h[peak] - plane;
                int start = peak;
                while (start > 0 && h[start - 1] <= h[start]) start--;
                if (h[start] < h[peak]) result.Rise = radii[start];

                // 欠測をまたがず、下降→底（平坦部を含む）→上昇を満たす谷だけを採用。
                for (int left = 1; left < peak; left++)
                {
                    if (!(h[left - 1] > h[left])) continue;
                    int right = left;
                    while (right < peak && h[right + 1] == h[left]) right++;
                    if (right == peak || !(h[right + 1] > h[left])) continue;
                    int inner = left - 1;
                    int outer = right + 1;
                    while (inner > 0 && h[inner - 1] >= h[inner]) inner--;
                    while (outer < peak && h[outer + 1] >= h[outer]) outer++;
                    float depth = Mathf.Min(h[inner], h[outer]) - h[left];
                    if (float.IsFinite(result.ValleyDepth) && depth <= result.ValleyDepth) continue;
                    float half = h[left] + depth * 0.5f;
                    result.ValleyRadius = (radii[left] + radii[right]) * 0.5f;
                    result.ValleyAbovePlane = h[left] - plane;
                    result.ValleyDepth = depth;
                    result.ValleyWidth = HalfDepthRadius(h, right, 1, half) - HalfDepthRadius(h, left, -1, half);
                }
                return result;
            }

            private float HalfDepthRadius(float[] h, int k, int direction, float half)
            {
                while (h[k + direction] < half) k += direction;
                int next = k + direction;
                return Mathf.Lerp(radii[k], radii[next], (half - h[k]) / (h[next] - h[k]));
            }

            internal void Summarize()
            {
                int valleys = 0, below = 0, clipped = 0;
                for (int a = 0; a < Directions; a++)
                {
                    RimMetrics m = metrics[a] = Measure(Heights[a]);
                    if (float.IsFinite(m.ValleyDepth)) valleys++;
                    if (m.ValleyAbovePlane < 0f) below++;
                    if (m.Outer == radii[radii.Length - 1]) clipped++;
                }
                var sb = new StringBuilder($"[221 {Name}] 谷={valleys}/{Directions} P未満={below}/{valleys} 視野端到達={clipped}\n");
                AppendStats(sb, "外縁", m => m.Outer);
                AppendStats(sb, "r_peak−R", m => m.PeakOffset);
                AppendStats(sb, "H_peak−P", m => m.PeakAbovePlane);
                AppendStats(sb, "立上りr", m => m.Rise);
                AppendStats(sb, "谷r", m => m.ValleyRadius);
                AppendStats(sb, "谷深さ", m => m.ValleyDepth);
                AppendStats(sb, "谷半深幅", m => m.ValleyWidth);
                AppendStats(sb, "谷底−P", m => m.ValleyAbovePlane);
                Debug.Log(sb.ToString());
            }

            private void AppendStats(StringBuilder sb, string label, Func<RimMetrics, float> select)
            {
                var values = new List<double>(Directions);
                int min = 0, max = 0;
                for (int a = 0; a < Directions; a++)
                {
                    float value = select(metrics[a]);
                    if (!float.IsFinite(value)) continue;
                    if (values.Count == 0 || value < select(metrics[min])) min = a;
                    if (values.Count == 0 || value > select(metrics[max])) max = a;
                    values.Add(value);
                }
                if (values.Count == 0)
                {
                    sb.AppendLine(label + " NA");
                    return;
                }
                values.Sort();
                double[] sorted = values.ToArray();
                sb.AppendLine($"{label} n={sorted.Length} 中央値={F(PercentileSorted(sorted, 0.5))} "
                    + $"p10={F(PercentileSorted(sorted, 0.1))} p90={F(PercentileSorted(sorted, 0.9))} "
                    + $"min={F(sorted[0])}@{Degrees(min)}° max={F(sorted[sorted.Length - 1])}@{Degrees(max)}°");
            }

            private static string Degrees(int a) => F(360d * a / Directions, "F4");

            internal void Compare(RimProfile before)
            {
                float delta = float.NaN, radius = float.NaN, deepest = float.NaN;
                int direction = 0, deepDirection = 0, lost = 0, gained = 0, paired = 0;
                for (int a = 0; a < Directions; a++)
                {
                    for (int k = 0; k < radii.Length; k++)
                    {
                        float old = before.Heights[a][k], current = Heights[a][k];
                        if (float.IsFinite(old) && !float.IsFinite(current)) lost++;
                        if (!float.IsFinite(old) && float.IsFinite(current)) gained++;
                        float change = current - old;
                        if (!float.IsFinite(change)) continue;
                        paired++;
                        if (float.IsFinite(delta) && Mathf.Abs(change) <= Mathf.Abs(delta)) continue;
                        delta = change;
                        radius = radii[k];
                        direction = a;
                    }
                    if (!float.IsFinite(metrics[a].PeakOffset) || !float.IsFinite(before.metrics[a].PeakOffset)) continue;
                    float depth = float.IsFinite(metrics[a].ValleyDepth) ? metrics[a].ValleyDepth : 0f;
                    float previous = float.IsFinite(before.metrics[a].ValleyDepth) ? before.metrics[a].ValleyDepth : 0f;
                    if (float.IsFinite(deepest) && depth - previous <= deepest) continue;
                    deepest = depth - previous;
                    deepDirection = a;
                }
                Debug.Log($"[221 {before.Name}→{Name}] 最大|ΔH|の符号付き差={F(delta)}mm r={F(radius)}mm "
                    + $"θ={Degrees(direction)}° 谷深さ最大増分={F(deepest)}mm θ={Degrees(deepDirection)}° "
                    + $"共通={paired} 消失={lost} 新規={gained}");
            }

            internal void WriteMetrics(System.IO.TextWriter writer)
            {
                for (int a = 0; a < Directions; a++)
                {
                    RimMetrics m = metrics[a];
                    writer.WriteLine($"{Name},{Degrees(a)},{F(m.Outer)},{F(m.PeakOffset)},{F(m.PeakAbovePlane)},"
                        + $"{F(m.Rise)},{F(m.ValleyRadius)},{F(m.ValleyDepth)},{F(m.ValleyWidth)},"
                        + $"{F(m.ValleyAbovePlane)},{(float.IsFinite(m.ValleyAbovePlane) ? (m.ValleyAbovePlane < 0f ? "1" : "0") : "NA")}");
                }
            }
        }

        // 4隅有効チェック付き双線形補間
        internal static float DepthHeightAt(
            NativeArray<Vector2> depth, int size, float pixel, float center, Vector2 direction, float radius)
        {
            float tx = direction.x * (radius / pixel) + center;
            float ty = direction.y * (radius / pixel) + center;
            int x = Mathf.FloorToInt(tx);
            int z = Mathf.FloorToInt(ty);
            if (x < 0 || z < 0 || x + 1 >= size || z + 1 >= size) return float.NaN;
            int index = z * size + x;
            float a = depth[index].x;
            float b = depth[index + 1].x;
            float c = depth[index + size].x;
            float d = depth[index + size + 1].x;
            if (a <= 0f || b <= 0f || c <= 0f || d <= 0f
                || !float.IsFinite(a) || !float.IsFinite(b) || !float.IsFinite(c) || !float.IsFinite(d))
                return float.NaN;
            float fx = tx - x;
            float fy = ty - z;
            return CameraY - Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static DistributionStats ComputeDistribution(List<double> values, int total)
        {
            if (values == null || values.Count == 0)
            {
                return new DistributionStats(0, total, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
            }

            var sorted = new double[values.Count];
            values.CopyTo(sorted);
            Array.Sort(sorted);

            int n = sorted.Length;
            double median = PercentileSorted(sorted, 0.5d);
            double q25 = PercentileSorted(sorted, 0.25d);
            double q75 = PercentileSorted(sorted, 0.75d);
            double iqr = n >= 2 ? q75 - q25 : double.NaN;

            double stdDev = double.NaN;
            if (n >= 2)
            {
                double sum = 0d;
                for (int i = 0; i < n; i++) sum += sorted[i];
                double mean = sum / n;
                double sq = 0d;
                for (int i = 0; i < n; i++)
                {
                    double diff = sorted[i] - mean;
                    sq += diff * diff;
                }
                stdDev = Math.Sqrt(sq / n);
            }

            return new DistributionStats(n, total, median, iqr, stdDev, sorted[0], sorted[n - 1]);
        }

        internal static double PercentileSorted(double[] sorted, double fraction)
        {
            if (sorted == null || sorted.Length == 0) return double.NaN;
            if (sorted.Length == 1) return sorted[0];
            double index = (sorted.Length - 1) * fraction;
            int lo = (int)Math.Floor(index);
            int hi = (int)Math.Ceiling(index);
            double t = index - lo;
            return sorted[lo] + (sorted[hi] - sorted[lo]) * t;
        }

        private static double SolveSemiCircularRimRadius(double rIn, double targetVolume)
        {
            if (!(targetVolume > 0d) || !double.IsFinite(targetVolume)) return double.NaN;
            // π^2 * (rIn + a) * a^2 = targetVolume（a > 0 で狭義単調増加）
            double piSq = Math.PI * Math.PI;
            double lo = 0d;
            double hi = Math.Max(1d, Math.Sqrt(targetVolume / (piSq * Math.Max(rIn, 1e-3d))));
            while (piSq * (rIn + hi) * hi * hi < targetVolume && hi < 1e4d) hi *= 2d;
            for (int iter = 0; iter < 64; iter++)
            {
                double mid = 0.5d * (lo + hi);
                double vol = piSq * (rIn + mid) * mid * mid;
                if (vol < targetVolume) lo = mid;
                else hi = mid;
            }
            return 0.5d * (lo + hi);
        }

        private static string FormatSummaryBlock(RunContextInfo info, ProfileSummary s)
        {
            var sb = new StringBuilder(3072);
            sb.AppendLine($"[{Tag} まとめ] 標準条件（5粒/Fine0.50mm/Tenacious/Marble/ろうそく炉100℃/注ぎ走査OFF/壁OFF/待0s/目標gap={F(TargetGap, "F2")}mm）");
            sb.AppendLine($"実行結果: 溶融={info.TargetParticleCount}粒({info.MeltSteps}step) 注ぎ={info.PouredCount}粒({info.PourSteps}step) "
                + $"押印={info.PressSteps}step(boost={info.PressBoostSteps}) 実gap={F(info.ActualGapMm, "F3")}mm 到達={(info.ReachedTarget ? "Y" : "N")} 固化停止={(info.BlockedBySolid ? "Y" : "N")} "
                + $"成形={info.FormingOutcome}(Stamp={(info.FormedStampActive ? "Y" : "N")}) 保持={F(info.HoldSteps * Dt, "F1")}s 離型可={(info.ReleaseReady ? "Y" : "N")} 固化率={F(info.SolidFractionAtRelease * 100f, "F1")}%");
            sb.AppendLine($"深度条件: {info.DepthSize}x{info.DepthSize}px pixel={F(info.PixelMm, "F4")}mm voxel={F(info.VoxelMm, "F3")}mm 視野半径={F(ViewHalfHeight, "F1")}mm 有効画素={s.Volume.ValidPixels}");
            sb.AppendLine($"体積・半径: V_total={F(s.Volume.TotalVolumeMm3, "F1")}mm3 V_in(r<=12.5)={F(s.Volume.InnerVolumeMm3, "F1")}mm3 V_out(r>12.5)={F(s.Volume.OuterVolumeMm3, "F1")}mm3 "
                + $"Area={F(s.Volume.TotalAreaMm2, "F1")}mm2 R_equiv={F(s.Volume.EquivalentRadiusMm, "F3")}mm R_outer256平均={F(s.Volume.Outline256MeanRadiusMm, "F3")}mm({s.Volume.Outline256Valid}/256)");

            sb.AppendLine("--- 実測代表値（8方位、欠測=NA） ---");
            sb.AppendLine($"中心高(r=0〜3mm): 中央値プロファイル13点平均={F(s.CenterMeanFromMedianProfile)}mm({s.CenterMeanFromMedianValid}/13) "
                + $"方位別平均={FormatDist(s.CenterMeanByAzimuth, "mm")}");
            sb.AppendLine($"中心高(2D円盤r<=3mm): 全有効画素={F(s.DiskCenterAllMean)}mm(n={s.DiskCenterAllCount}) 非模様部={F(s.DiskCenterPlainMean)}mm(n={s.DiskCenterPlainCount})");
            sb.AppendLine($"ふち最高点高さ(r>=10mm,0.05mm刻み): {FormatDist(s.PeakHeight, "mm")}");
            sb.AppendLine($"ふち最高点半径(r>=10mm,0.05mm刻み): {FormatDist(s.PeakRadius, "mm")}");
            sb.AppendLine($"最高点+1mm高さ: {FormatDist(s.HeightPlus1, "mm")} / 降下量={FormatDist(s.Drop1, "mm")} / 比={FormatDist(s.Ratio1, "")}");
            sb.AppendLine($"最高点+2mm高さ: {FormatDist(s.HeightPlus2, "mm")} / 降下量={FormatDist(s.Drop2, "mm")} / 比={FormatDist(s.Ratio2, "")}");
            sb.AppendLine($"外縁半径(8方位): {FormatDist(s.OuterRadius, "mm")}");
            sb.AppendLine($"参考(中央値プロファイル0.25mm刻み,r>=10mm): peakH={F(s.MedianProfilePeakHeight)}mm @ r={F(s.MedianProfilePeakRadius, "F2")}mm +1mm={F(s.MedianProfilePlus1)}mm +2mm={F(s.MedianProfilePlus2)}mm");

            // 3) 比較参考値（半円筒 / 半円断面 / 全体半楕円体）
            double rRef = double.IsFinite(s.OuterRadius.Median) ? s.OuterRadius.Median : s.Volume.EquivalentRadiusMm;
            string rRefSource = double.IsFinite(s.OuterRadius.Median) ? "8方位外縁中央値" : "R_equiv";
            sb.AppendLine($"--- 比較参考値（半円筒/半円断面、基準半径R_ref={F(rRef, "F3")}mm [{rRefSource}]） ---");

            // A1: ふち半楕円断面（同V_out、rIn=12.5mm〜R_ref）
            double rIn = StampRadiusMm;
            double vOut = s.Volume.OuterVolumeMm3;
            if (double.IsFinite(rRef) && rRef > rIn && vOut > 0d)
            {
                double a = 0.5d * (rRef - rIn);
                double rMid = 0.5d * (rIn + rRef);
                double hRim = vOut / (Math.PI * Math.PI * rMid * a);
                double aspect = hRim / a;
                double a1Plus1 = a >= 1d ? hRim * Math.Sqrt(1d - 1d / (a * a)) : double.NaN;
                double a1Plus2 = a >= 2d ? hRim * Math.Sqrt(1d - 4d / (a * a)) : double.NaN;
                sb.AppendLine($"参考A1(ふち半楕円・同V_out・同R_ref): 中心高(実測)={F(s.CenterMeanFromMedianProfile)}mm "
                    + $"半幅a={F(a)}mm peakH={F(hRim)}mm @ r={F(rMid)}mm(比H/a={F(aspect, "F2")}) +1mm={F(a1Plus1)}mm +2mm={F(a1Plus2)}mm");
            }
            else
            {
                sb.AppendLine("参考A1(ふち半楕円・同V_out・同R_ref): NA（R_ref<=12.5mm または V_out<=0）");
            }

            // A2: ふち正半円断面（アスペクト比1:1、同V_out、rIn=12.5mm）
            double aSemi = SolveSemiCircularRimRadius(rIn, vOut);
            if (double.IsFinite(aSemi))
            {
                double rPeakSemi = rIn + aSemi;
                double rOuterSemi = rIn + 2d * aSemi;
                double a2Plus1 = aSemi >= 1d ? Math.Sqrt(aSemi * aSemi - 1d) : double.NaN;
                double a2Plus2 = aSemi >= 2d ? Math.Sqrt(aSemi * aSemi - 4d) : double.NaN;
                sb.AppendLine($"参考A2(ふち正半円1:1・同V_out): a=peakH={F(aSemi)}mm @ r={F(rPeakSemi)}mm 外縁={F(rOuterSemi)}mm +1mm={F(a2Plus1)}mm +2mm={F(a2Plus2)}mm");
            }
            else
            {
                sb.AppendLine("参考A2(ふち正半円1:1・同V_out): NA（V_out<=0）");
            }

            // B: 全体半楕円体（同V_total、同R_ref）
            double vTot = s.Volume.TotalVolumeMm3;
            if (double.IsFinite(rRef) && rRef > 0d && vTot > 0d)
            {
                double h0 = 3d * vTot / (2d * Math.PI * rRef * rRef);
                double cSum = 0d;
                int cCnt = 0;
                for (int k = 0; k <= CenterProfileEndIndex; k++)
                {
                    double r = k * ProfileStepMm;
                    if (r > rRef) continue;
                    cSum += h0 * Math.Sqrt(1d - (r / rRef) * (r / rRef));
                    cCnt++;
                }
                double bCenter = cCnt > 0 ? cSum / cCnt : double.NaN;
                double bAt1 = rRef >= 1d ? h0 * Math.Sqrt(1d - 1d / (rRef * rRef)) : double.NaN;
                double bAt2 = rRef >= 2d ? h0 * Math.Sqrt(1d - 4d / (rRef * rRef)) : double.NaN;
                double bRimMinus2 = rRef >= 2d ? h0 * Math.Sqrt(1d - Math.Pow((rRef - 2d) / rRef, 2d)) : double.NaN;
                double bRimMinus1 = rRef >= 1d ? h0 * Math.Sqrt(1d - Math.Pow((rRef - 1d) / rRef, 2d)) : double.NaN;
                sb.AppendLine($"参考B(全体半楕円体・同V_total・同R_ref): 中心高(r=0〜3)={F(bCenter)}mm peakH={F(h0)}mm@r=0 "
                    + $"h(1mm)={F(bAt1)}mm h(2mm)={F(bAt2)}mm h(R-2mm)={F(bRimMinus2)}mm h(R-1mm)={F(bRimMinus1)}mm");
            }
            else
            {
                sb.AppendLine("参考B(全体半楕円体・同V_total・同R_ref): NA（R_ref<=0 または V_total<=0）");
            }

            return sb.ToString();
        }

        private static string FormatProfileBlock(ProfileSummary s, int startIndex, int endIndex, string header)
        {
            var sb = new StringBuilder(3072);
            sb.AppendLine(header);
            sb.AppendLine("r(mm) | 中央値 | IQR | SD | 最小 | 最大 | 有効");
            for (int k = startIndex; k <= endIndex; k++)
            {
                DistributionStats d = s.RadiusStats[k];
                sb.AppendLine(
                    $"{F(k * ProfileStepMm, "F2")} | {F(d.Median)} | {F(d.Iqr)} | {F(d.StdDev)} | {F(d.Min)} | {F(d.Max)} | {d.Valid}/{d.Total}");
            }
            return sb.ToString();
        }

        private static string FormatAzimuthBlock(ProfileSummary s)
        {
            var sb = new StringBuilder(1536);
            sb.AppendLine($"[{Tag} 方位別代表値] 8方位（欠測=NA）");
            sb.AppendLine("方位(°) | 中心高(r0-3) | peakH | peakR | +1mm | +2mm | Δ1 | Δ2 | +1/p | +2/p | 外縁R");
            for (int i = 0; i < s.Azimuths.Length; i++)
            {
                AzimuthMetrics m = s.Azimuths[i];
                sb.AppendLine(
                    $"{F(m.Degrees, "F0")} | {F(m.CenterMean)} | {F(m.PeakHeight)} | {F(m.PeakRadius, "F2")} | "
                    + $"{F(m.HeightPlus1)} | {F(m.HeightPlus2)} | {F(m.Drop1)} | {F(m.Drop2)} | "
                    + $"{F(m.Ratio1)} | {F(m.Ratio2)} | {F(m.OuterRadius, "F2")}");
            }
            return sb.ToString();
        }

        private static string FormatDist(DistributionStats d, string unit)
        {
            string u = string.IsNullOrEmpty(unit) ? "" : unit;
            return $"中央値={F(d.Median)}{u} IQR={F(d.Iqr)}{u} SD={F(d.StdDev)}{u} min={F(d.Min)}{u} max={F(d.Max)}{u} ({d.Valid}/{d.Total})";
        }

        private static string F(float value, string format = "F3") =>
            float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string F(double value, string format = "F3") =>
            double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";
    }
}
#endif
