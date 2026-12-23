#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // 項目171：ガビ判別計測（深度・法線・色・反射の分離・計測のみ・挙動変更なし・新規UAVなし）。
    // 標準押印（項目157 と同一条件：5粒・待ち0秒・Fine 0.50mm・Tenacious・大理石・雪の結晶ヘッド・
    // 押印目標 gap=1.8mm）で完成シールを1つ作り、同一フレームから次のチャンネルを分離取得して
    // 帯ごと（ふち帯 r=10.50〜13.50mm / 面内側・平坦 r=0.00〜10.00mm / 参考：面内側・全域）の
    // 高周波の荒さ（2次トレンド残差 HF RMS、項目157 と同じ物差し）を出す。
    //
    // ※ WaxRaymarchDebugDisplayMode.HitMask は (1,1,1,1) の白マスク出力で生色ではないため、
    //    シェーダ無改造で既存の SetFinish(gloss, rim, relief) 経路を利用して厳密に分離する：
    //    WaxDensityRaymarch.shader の出力式 = color * relief + _WaxGloss * reflection + glitter
    //    （標準5粒シールでは glitter=0、薄シート/粉/ペンなし、relief は _WaxRelief=0 で定数 0.78）。
    //    1) 深度: Pass 1 CaptureDepth（実ヒット深度・無照明浮動小数点）
    //    2) 形状法線: DebugDisplayMode = GeometryNormal（Pass 0 ARGBFloat Linear HDR）
    //    3) 照明法線: DebugDisplayMode = LightingNormal（Pass 0 ARGBFloat Linear HDR）
    //    4) 生色: DebugDisplayMode = Normal + SetFinish(0, 0.3, 0) を 0.78 で割って復元
    //    5) 反射成分:
    //       - 純反射成分: NormalShaded(0.85, 0.3, 1) - DiffuseOnly(0, 0.3, 1) = 0.85 * reflection
    //       - 通常−生色残差: NormalShaded - RawColor = color * (relief - 1) + 0.85 * reflection
    //       - 参考：拡散陰影残差: DiffuseOnly - RawColor = color * (relief - 1)
    public static class WaxGrainDiscriminationChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/計測（143〜172）/ガビ判別計測（171）";
        private const string Tag = "171";
        private const string ProgressTitle = "171 ガビ判別計測（深度・法線・色・反射）";

        private const double TickBudgetMs = 50.0;

        private static IEnumerator<object> activeRun;

        // 標準押印条件（項目157 WaxRimStepOriginChecks と一致）
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float SettleDuration = 1.0f;
        private const float PourDuration = WaxRimConditionChecks.PourDuration; // 4.0s
        private const float PourMargin = 10f; // 融点 + 10℃（Tenacious = 80℃）
        private const float TargetGap = WaxFluidSimulation.RimPressGap; // 1.8 mm
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight; // 28.0 mm
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed; // 22.0 mm/s
        private const int MaxPressSteps = 4 * 120;
        private const int MaxHoldSteps = WaxHeadReleaseChecks.MaximumWaitSteps;
        private const int HoldPollSteps = WaxHeadReleaseChecks.SweepSampleSteps;
        private const int BubbleSeed = 6202;
        private const int Beads = 5;
        private const float WaitSeconds = 0f;

        // 描画設定（項目157 と同一）
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 26f;
        private const int RenderTargetSize = 1024;

        // 既定仕上げ値（WaxFluidSurfaceRenderer / WaxDensityFieldRenderer と同一）
        private const float DefaultGloss = 0.85f;
        private const float DefaultRim = 0.3f;
        private const float DefaultRelief = 1f;
        // WaxDensityRaymarch.shader: relief = lerp(0.78, saturate(...), _WaxRelief) → _WaxRelief=0 で厳密に 0.78
        private const float UnlitReliefConstant = 0.78f;

        // 放射断面・HF RMS パラメータ（項目157 と同一）
        private const int AzimuthCount = 64; // 5.625°刻み
        private const float RadialStepMm = 0.05f;
        private const int TrendHalfWindow = 10; // ±0.50mm（幅 1.00mm）
        private const int MinTrendSamples = 7;

        // 帯1: ふち帯（項目157 と同じ r=10.50〜13.50mm、窓分を含めた全範囲 10.00〜14.00mm）
        private const float RimEvalMinMm = 10.50f;
        private const float RimEvalMaxMm = 13.50f;
        private const int RimEvalStart = TrendHalfWindow; // r = 10.50mm
        private const int RimEvalEnd = TrendHalfWindow + 60; // r = 13.50mm (61点)
        private const int RimTotalSamples = RimEvalEnd + TrendHalfWindow + 1; // r = 10.00..14.00mm (81点)

        // 帯2: 面内側（r=0.00〜10.00mm、窓分を含めた全範囲 0.00〜10.50mm）
        private const float InnerEvalMinMm = 0.00f;
        private const float InnerEvalMaxMm = 10.00f;
        private const int InnerEvalStart = 0; // r = 0.00mm
        private const int InnerEvalEnd = 200; // r = 10.00mm (201点)
        private const int InnerTotalSamples = InnerEvalEnd + TrendHalfWindow + 1; // r = 0.00..10.50mm (211点)

        // 面内側の平坦領域マスク（雪の結晶柄の凹凸・ぼかし裾を除外）
        private const float PlainRecessThresholdMm = 0.05f;
        private const float PlainGuardOffsetMm = 0.40f;

        // Rec.709 輝度係数（linear RGB）
        private const double LumaR = 0.2126d;
        private const double LumaG = 0.7152d;
        private const double LumaB = 0.0722d;

        internal static bool IsRunning => activeRun != null;

        private readonly struct ScalarChannelStats
        {
            public readonly int ValidAzimuths;
            public readonly int ValidPoints;
            public readonly double Median;
            public readonly double Max;

            public ScalarChannelStats(int validAzimuths, int validPoints, double median, double max)
            {
                ValidAzimuths = validAzimuths;
                ValidPoints = validPoints;
                Median = median;
                Max = max;
            }
        }

        private readonly struct ColorChannelStats
        {
            public readonly int ValidAzimuths;
            public readonly int ValidPoints;
            public readonly double RgbMedian;
            public readonly double RgbMax;
            public readonly double LumaMedian;
            public readonly double LumaMax;

            public ColorChannelStats(
                int validAzimuths, int validPoints,
                double rgbMedian, double rgbMax,
                double lumaMedian, double lumaMax)
            {
                ValidAzimuths = validAzimuths;
                ValidPoints = validPoints;
                RgbMedian = rgbMedian;
                RgbMax = rgbMax;
                LumaMedian = lumaMedian;
                LumaMax = lumaMax;
            }
        }

        private readonly struct BandMetrics
        {
            public readonly string Label;
            public readonly float EvalMinMm;
            public readonly float EvalMaxMm;
            public readonly int TotalEvalGridPoints;
            public readonly int MaskPassedPoints;
            public readonly ScalarChannelStats DepthMm;
            public readonly ScalarChannelStats GeomNormalDeg;
            public readonly ScalarChannelStats LightNormalDeg;
            public readonly ScalarChannelStats GeomVsLightAngleDeg;
            public readonly ColorChannelStats RawColor;
            public readonly ColorChannelStats PureReflection;
            public readonly ColorChannelStats NormalMinusRaw;
            public readonly ColorChannelStats DiffuseMinusRaw;
            public readonly ColorChannelStats NormalShaded;

            public BandMetrics(
                string label, float evalMinMm, float evalMaxMm,
                int totalEvalGridPoints, int maskPassedPoints,
                ScalarChannelStats depthMm,
                ScalarChannelStats geomNormalDeg,
                ScalarChannelStats lightNormalDeg,
                ScalarChannelStats geomVsLightAngleDeg,
                ColorChannelStats rawColor,
                ColorChannelStats pureReflection,
                ColorChannelStats normalMinusRaw,
                ColorChannelStats diffuseMinusRaw,
                ColorChannelStats normalShaded)
            {
                Label = label;
                EvalMinMm = evalMinMm;
                EvalMaxMm = evalMaxMm;
                TotalEvalGridPoints = totalEvalGridPoints;
                MaskPassedPoints = maskPassedPoints;
                DepthMm = depthMm;
                GeomNormalDeg = geomNormalDeg;
                LightNormalDeg = lightNormalDeg;
                GeomVsLightAngleDeg = geomVsLightAngleDeg;
                RawColor = rawColor;
                PureReflection = pureReflection;
                NormalMinusRaw = normalMinusRaw;
                DiffuseMinusRaw = diffuseMinusRaw;
                NormalShaded = normalShaded;
            }
        }

        private readonly struct MaskConsistency
        {
            public readonly int DepthHitPixels;
            public readonly int GeomMismatch;
            public readonly int LightMismatch;
            public readonly int UnlitMismatch;
            public readonly int DiffuseMismatch;
            public readonly int ShadedMismatch;
            public readonly int TotalPixels;

            public MaskConsistency(
                int depthHitPixels,
                int geomMismatch, int lightMismatch, int unlitMismatch,
                int diffuseMismatch, int shadedMismatch, int totalPixels)
            {
                DepthHitPixels = depthHitPixels;
                GeomMismatch = geomMismatch;
                LightMismatch = lightMismatch;
                UnlitMismatch = unlitMismatch;
                DiffuseMismatch = diffuseMismatch;
                ShadedMismatch = shadedMismatch;
                TotalPixels = totalPixels;
            }
        }

        private readonly struct RunContextInfo
        {
            public readonly int ParticleCount;
            public readonly float ActualGapMm;
            public readonly int PressSteps;
            public readonly int PressBoostSteps;
            public readonly bool ReleaseReady;
            public readonly string FormingOutcome;
            public readonly bool FormedStampActive;
            public readonly float VoxelMm;
            public readonly float Threshold;
            public readonly int DepthSize;
            public readonly bool HeightfieldAvailable;
            public readonly float ColorCutoff;
            public readonly float ColorEmphasisStrength;
            public readonly MaskConsistency Mask;

            public RunContextInfo(
                int particleCount, float actualGapMm, int pressSteps, int pressBoostSteps,
                bool releaseReady, string formingOutcome, bool formedStampActive,
                float voxelMm, float threshold, int depthSize,
                bool heightfieldAvailable, float colorCutoff, float colorEmphasisStrength,
                MaskConsistency mask)
            {
                ParticleCount = particleCount;
                ActualGapMm = actualGapMm;
                PressSteps = pressSteps;
                PressBoostSteps = pressBoostSteps;
                ReleaseReady = releaseReady;
                FormingOutcome = formingOutcome;
                FormedStampActive = formedStampActive;
                VoxelMm = voxelMm;
                Threshold = threshold;
                DepthSize = depthSize;
                HeightfieldAvailable = heightfieldAvailable;
                ColorCutoff = colorCutoff;
                ColorEmphasisStrength = colorEmphasisStrength;
                Mask = mask;
            }
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() =>
            activeRun == null
            && !WaxRimStepOriginChecks.IsRunning
            && !WaxSealCrossSectionChecks.IsRunning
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
            Require(SystemInfo.supportsComputeShaders
                && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                $"[{Tag}] Compute Shader・GPU 読み戻し・ARGBFloat 描画が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            Debug.Log($"[{Tag}] 計測開始: ガビ判別計測（深度・法線・色・反射の分離、標準押印: {Beads}粒/待{WaitSeconds:F0}s/Fine0.50mm/Tenacious/押印{F(TargetGap, "F1")}mm）");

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

        private static int MaxAsyncStepsPerTick(int particleCount)
        {
            if (particleCount >= 20000) return 4;
            if (particleCount >= 12000) return 8;
            return 16;
        }

        private static bool UpdateProgress(string info, float progress)
        {
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar(ProgressTitle, info, Mathf.Clamp01(progress));
        }

        private static IEnumerable<object> RunRoutine(ComputeShader shader, Shader lit)
        {
            var tickWatch = Stopwatch.StartNew();
            var directions = new Vector2[AzimuthCount];
            for (int i = 0; i < AzimuthCount; i++)
            {
                float rad = 2f * Mathf.PI * i / AzimuthCount;
                directions[i] = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            }

            var rimRadii = new float[RimTotalSamples];
            float rimOrigin = RimEvalMinMm - TrendHalfWindow * RadialStepMm; // 10.00mm
            for (int k = 0; k < RimTotalSamples; k++)
                rimRadii[k] = rimOrigin + k * RadialStepMm;

            var innerRadii = new float[InnerTotalSamples];
            for (int k = 0; k < InnerTotalSamples; k++)
                innerRadii[k] = InnerEvalMinMm + k * RadialStepMm;

            ComputeShader solver = null;
            WaxStampHead generatedHead = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;
            GameObject host = null;
            RenderTexture target = null;
            WaxDensityFieldRenderer density = null;

            NativeArray<Vector4> geomNormalsCopy = default;
            NativeArray<Vector4> lightNormalsCopy = default;
            NativeArray<Vector4> unlitScaledCopy = default;
            NativeArray<Vector4> diffuseOnlyCopy = default;
            NativeArray<Vector4> normalShadedCopy = default;
            NativeArray<Vector2> depthCopy = default;

            try
            {
                // 1) 標準押印条件の自動準備（項目157 と同一：5粒・待ち0秒・Fine 0.50mm・Tenacious・大理石・雪の結晶ヘッド）
                solver = UnityEngine.Object.Instantiate(shader);
                WaxStampHead head = WaxStampHead.LoadSnowflake(out generatedHead);
                fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
                fluid.Initialize(solver);
                fluid.SetStampMode(WaxStampMode.Product, head);
                stage = new WaxMeltingStage(null, lit, fluid);

                const WaxKind kind = WaxKind.Tenacious;
                const WaxBaseKind baseKind = WaxBaseKind.Marble;
                fluid.SetBaseKind(baseKind);
                fluid.ResetMelting();
                fluid.SetWaxKind(kind);
                stage.ResetTools();
                fluid.SetBubbleSeed(BubbleSeed);

                float melt = WaxThermalModel.MeltingTemperature(kind);
                float pourTemperature = melt + PourMargin;
                float spoonTemperature = Mathf.Min(fluid.TemperatureLimit, pourTemperature
                    + (pourTemperature - WaxThermalModel.AmbientTemperature)
                    * (WaxThermalModel.LegacyAirExchange / WaxThermalModel.SpoonExchange));
                fluid.SetSpoonTemperature(spoonTemperature);

                var batch = new WaxBeadMelting(fluid.PortionsPerBead);
                var paletteIndices = new int[Beads];
                for (int i = 0; i < Beads; i++)
                    paletteIndices[i] = WaxParticleColor.DefaultBeadPaletteIndex(i % WaxBeadMelting.BeadsPerBatch);
                Require(batch.AddBatch(paletteIndices: paletteIndices), $"[{Tag}] ビーズバッチを準備できません。");
                for (int bead = 0; bead < Beads; bead++)
                    Require(stage.Emit(bead, 0, fluid.PortionsPerBead, pourTemperature, batch),
                        $"[{Tag}] 計測用のビーズを準備できません ({bead + 1}/{Beads})。");

                int maxAsyncSteps = MaxAsyncStepsPerTick(fluid.Count);

                // 安定待ち（1.0s）
                int settleSteps = Mathf.RoundToInt(SettleDuration / Dt);
                int stepsThisTick = 0;
                for (int i = 0; i < settleSteps; i++)
                {
                    fluid.Step(false, RaisedHeight, 0f);
                    stepsThisTick++;
                    if (stepsThisTick >= maxAsyncSteps || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            "安定待ち中 " + (i + 1).ToString(CultureInfo.InvariantCulture) + "/" + settleSteps.ToString(CultureInfo.InvariantCulture),
                            0.05f * ((i + 1) / (float)settleSteps)))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                // 注ぎフェーズ（4.0s）
                int pourSteps = Mathf.RoundToInt(PourDuration / Dt);
                float lastAngle = float.NaN;
                Vector2 lastOffset = new(float.NaN, float.NaN);
                stepsThisTick = 0;
                for (int step = 1; step <= pourSteps; step++)
                {
                    float elapsed = step * Dt;
                    float angle = Mathf.Min(75f, 80f * elapsed);
                    Vector2 offsetXZ = WaxFluidSimulation.ComputePourScanOffset(angle, elapsed, fluid.PourScanEnabled);
                    if (angle != lastAngle || offsetXZ != lastOffset)
                    {
                        fluid.SetSpoonPose(angle, offsetXZ.x, offsetXZ.y);
                        lastAngle = angle;
                        lastOffset = offsetXZ;
                    }
                    fluid.Step(false, RaisedHeight, 0f);
                    stepsThisTick++;

                    if (stepsThisTick >= maxAsyncSteps || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            "注ぎ中 t=" + F(elapsed, "F1") + "s / " + F(PourDuration, "F1") + "s",
                            0.05f + 0.15f * (step / (float)pourSteps)))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                Require(fluid.CapturePouredWax(), $"[{Tag}] 注ぎ後の蝋が流出しません。");
                fluid.Reset();
                fluid.SetSpoonPose(0f, 0f, 0f);

                yield return null;
                tickWatch.Restart();

                // 押印降下（目標ギャップ 1.8mm、待ち0秒）
                fluid.ReadPressStart(0f, 0f);
                float height = RaisedHeight;
                int pressStep = 0;
                int pressBoostSteps = 0;
                int stagnantSteps = 0;
                stepsThisTick = 0;
                while (pressStep < MaxPressSteps)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                    float candidate = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                    float nextHeight = fluid.Step(true, candidate, 0f, 0f, false);
                    pressStep++;
                    if (fluid.PressWindowBoostActive) pressBoostSteps++;
                    stepsThisTick++;

                    bool reachedGap = nextHeight <= TargetGap;
                    bool blockedBySolid = nextHeight > candidate + 1e-4f && Mathf.Abs(nextHeight - height) < 1e-4f;
                    if (blockedBySolid) stagnantSteps++;
                    else stagnantSteps = 0;
                    height = nextHeight;

                    if (reachedGap || stagnantSteps >= 6) break;

                    if (stepsThisTick >= maxAsyncSteps || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            "押印降下中 gap=" + F(height, "F2") + "mm",
                            0.20f + 0.15f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap))))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                float pressFinalHeight = height;
                fluid.EvaluateProductForming(TargetGap);
                fluid.ReadThermalSummary(measureHeadContact: true);

                // 冷却保持（離型条件到達まで）
                int holdSteps = 0;
                while (!fluid.CanReleaseHead && holdSteps < MaxHoldSteps)
                {
                    for (int i = 0; i < HoldPollSteps && holdSteps < MaxHoldSteps; i++, holdSteps++)
                        height = fluid.Step(true, TargetGap, 0f, 0f, false);
                    fluid.ReadThermalSummary(measureHeadContact: true);

                    if (tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs || fluid.Count >= 12000)
                    {
                        if (UpdateProgress(
                            "冷却保持中 " + F(holdSteps * Dt, "F1") + "s 固化率=" + F(fluid.SolidFraction * 100f, "F1") + "%",
                            0.35f + 0.25f * Mathf.Clamp01(
                                fluid.SolidFraction / Mathf.Max(1e-4f, fluid.HeadReleaseSolidFraction))))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                    }
                }
                bool releaseReady = fluid.CanReleaseHead;
                if (!releaseReady)
                {
                    Debug.LogWarning($"[{Tag}] 離型条件未到達のまま離型へ進みます: "
                        + "保持=" + F(holdSteps * Dt, "F1") + "s 固化率=" + F(fluid.SolidFraction, "F4"));
                }

                yield return null;
                tickWatch.Restart();

                // ヘッド離型上昇
                stepsThisTick = 0;
                while (height < RaisedHeight)
                {
                    height = Mathf.MoveTowards(height, RaisedHeight, PressSpeed * Dt);
                    fluid.Step(height < RaisedHeight, height, 0f, 0f, releasing: true);
                    stepsThisTick++;
                    if (stepsThisTick >= maxAsyncSteps || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress("ヘッド離型上昇中 height=" + F(height, "F1") + "mm", 0.65f))
                        {
                            Debug.Log($"[{Tag}] 計測を中断しました。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                // 2) 同一完成フレームから 6 レンダーを取得（新規 UAV なし）
                host = new GameObject($"{Tag} 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
                target = new RenderTexture(RenderTargetSize, RenderTargetSize, 24,
                    RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                var camera = host.GetComponent<Camera>();
                var request = WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                camera.allowHDR = true;
                camera.backgroundColor = Color.clear;
                camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{Tag}] URP の描画リクエストに対応していません。");

                density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f };
                Require(density.Error == null, density.Error);
                density.SetPressedSurface(pressFinalHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);

                // Render 1: 形状法線（Pass 0）
                if (UpdateProgress("形状法線を取得中 (1/6)", 0.70f))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.GeometryNormal;
                density.SetFinish(DefaultGloss, DefaultRim, DefaultRelief);
                geomNormalsCopy = ReadRenderTargetLinear(camera, request, target, "形状法線");
                yield return null;
                tickWatch.Restart();

                // Render 2: 照明法線（Pass 0）
                if (UpdateProgress("照明法線を取得中 (2/6)", 0.74f))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.LightingNormal;
                density.SetFinish(DefaultGloss, DefaultRim, DefaultRelief);
                lightNormalsCopy = ReadRenderTargetLinear(camera, request, target, "照明法線");
                yield return null;
                tickWatch.Restart();

                // Render 3: 無照明スケール生色（Pass 0, SetFinish(0, 0.3, 0) → 0.78 * color）
                if (UpdateProgress("生色(無照明)を取得中 (3/6)", 0.78f))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.Normal;
                density.SetFinish(0f, DefaultRim, 0f);
                unlitScaledCopy = ReadRenderTargetLinear(camera, request, target, "生色(無照明)");
                yield return null;
                tickWatch.Restart();

                // Render 4: 拡散のみ（Pass 0, SetFinish(0, 0.3, 1) → color * relief）
                if (UpdateProgress("拡散のみを取得中 (4/6)", 0.82f))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.Normal;
                density.SetFinish(0f, DefaultRim, DefaultRelief);
                diffuseOnlyCopy = ReadRenderTargetLinear(camera, request, target, "拡散のみ");
                yield return null;
                tickWatch.Restart();

                // Render 5: 通常表示（Pass 0, SetFinish(0.85, 0.3, 1) → color * relief + 0.85 * reflection）
                if (UpdateProgress("通常表示を取得中 (5/6)", 0.86f))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.Normal;
                density.SetFinish(DefaultGloss, DefaultRim, DefaultRelief);
                normalShadedCopy = ReadRenderTargetLinear(camera, request, target, "通常表示");
                yield return null;
                tickWatch.Restart();

                // Render 6: 実ヒット深度 + Grid（Pass 1）
                if (UpdateProgress("実ヒット深度を取得中 (6/6)", 0.90f))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.Normal;
                density.SetFinish(DefaultGloss, DefaultRim, DefaultRelief);
                density.EnableDepthCapture();
                density.EnableGridCapture();
                NativeArray<Vector2> depthTemp = WaxImprintChecks.ReadImprintDepth(
                    camera, request, density, Tag, out int depthSize);
                Require(depthSize == RenderTargetSize,
                    $"[{Tag}] 深度解像度がカラー解像度と一致しません: depth={depthSize}, color={RenderTargetSize}");
                depthCopy = new NativeArray<Vector2>(depthTemp.Length, Allocator.Persistent);
                depthTemp.CopyTo(depthCopy);

                Vector4[] grid = density.CapturedGridData;
                float threshold = density.DensityThreshold;
                float colorCutoff = density.ColorCutoff;
                float colorEmphasisStrength = density.ColorEmphasisStrength;
                int particleCount = fluid.Count;
                string formingOutcome = fluid.PatternFormingOutcome.ToString();
                bool formedStampActive = fluid.FormedStamp != null;
                float voxelMm = (grid != null && grid.Length > 0 && float.IsFinite(grid[0].w) && grid[0].w > 0f)
                    ? grid[0].w : float.NaN;
                Texture2D heightfield = head != null ? head.Heightfield : null;

                // GPU リソースは解析前に解放する（generatedHead / head.Heightfield は平坦領域判定で使用するため finally まで保持）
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

                yield return null;
                tickWatch.Restart();

                // 3) マスク整合性チェック
                if (UpdateProgress("マスク整合性と各帯 HF RMS を集計中", 0.94f))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                MaskConsistency mask = CheckMaskConsistency(
                    depthCopy, geomNormalsCopy, lightNormalsCopy,
                    unlitScaledCopy, diffuseOnlyCopy, normalShadedCopy);

                // 4) 帯別解析
                BandMetrics rimBand = AnalyzeBand(
                    "ふち帯(10.50-13.50)", RimEvalMinMm, RimEvalMaxMm,
                    rimRadii, RimEvalStart, RimEvalEnd,
                    heightfield: null, requirePlainMask: false,
                    depthCopy, geomNormalsCopy, lightNormalsCopy,
                    unlitScaledCopy, diffuseOnlyCopy, normalShadedCopy,
                    depthSize, directions);

                yield return null;
                tickWatch.Restart();

                if (UpdateProgress("面内側（平坦・全域）を集計中", 0.97f))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                BandMetrics innerPlainBand = AnalyzeBand(
                    "面内側・平坦(0-10)", InnerEvalMinMm, InnerEvalMaxMm,
                    innerRadii, InnerEvalStart, InnerEvalEnd,
                    heightfield, requirePlainMask: true,
                    depthCopy, geomNormalsCopy, lightNormalsCopy,
                    unlitScaledCopy, diffuseOnlyCopy, normalShadedCopy,
                    depthSize, directions);

                BandMetrics innerAllBand = AnalyzeBand(
                    "参考:面内側・全域(0-10)", InnerEvalMinMm, InnerEvalMaxMm,
                    innerRadii, InnerEvalStart, InnerEvalEnd,
                    heightfield: null, requirePlainMask: false,
                    depthCopy, geomNormalsCopy, lightNormalsCopy,
                    unlitScaledCopy, diffuseOnlyCopy, normalShadedCopy,
                    depthSize, directions);

                var info = new RunContextInfo(
                    particleCount, pressFinalHeight, pressStep, pressBoostSteps,
                    releaseReady, formingOutcome, formedStampActive,
                    voxelMm, threshold, depthSize,
                    heightfield != null, colorCutoff, colorEmphasisStrength, mask);

                Debug.Log(FormatSummary(info, rimBand, innerPlainBand, innerAllBand));
            }
            finally
            {
                if (depthCopy.IsCreated) depthCopy.Dispose();
                if (geomNormalsCopy.IsCreated) geomNormalsCopy.Dispose();
                if (lightNormalsCopy.IsCreated) lightNormalsCopy.Dispose();
                if (unlitScaledCopy.IsCreated) unlitScaledCopy.Dispose();
                if (diffuseOnlyCopy.IsCreated) diffuseOnlyCopy.Dispose();
                if (normalShadedCopy.IsCreated) normalShadedCopy.Dispose();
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

        private static NativeArray<Vector4> ReadRenderTargetLinear(
            Camera camera, UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target, string label)
        {
            RenderPipeline.SubmitRenderRequest(camera, request);
            var readback = AsyncGPUReadback.Request(target, 0, GraphicsFormat.R32G32B32A32_SFloat);
            readback.WaitForCompletion();
            Require(!readback.hasError, $"[{Tag}] {label}の読み戻しに失敗しました。");
            var data = readback.GetData<Vector4>();
            var copy = new NativeArray<Vector4>(data.Length, Allocator.Persistent);
            data.CopyTo(copy);
            return copy;
        }

        private static MaskConsistency CheckMaskConsistency(
            NativeArray<Vector2> depth,
            NativeArray<Vector4> geomNormals,
            NativeArray<Vector4> lightNormals,
            NativeArray<Vector4> unlitScaled,
            NativeArray<Vector4> diffuseOnly,
            NativeArray<Vector4> normalShaded)
        {
            int n = depth.Length;
            int depthHits = 0;
            int geomMismatch = 0;
            int lightMismatch = 0;
            int unlitMismatch = 0;
            int diffuseMismatch = 0;
            int shadedMismatch = 0;

            for (int i = 0; i < n; i++)
            {
                float d = depth[i].x;
                bool dHit = d > 0f && float.IsFinite(d);
                if (dHit) depthHits++;
                if ((geomNormals[i].w > 0.5f) != dHit) geomMismatch++;
                if ((lightNormals[i].w > 0.5f) != dHit) lightMismatch++;
                if ((unlitScaled[i].w > 0.5f) != dHit) unlitMismatch++;
                if ((diffuseOnly[i].w > 0.5f) != dHit) diffuseMismatch++;
                if ((normalShaded[i].w > 0.5f) != dHit) shadedMismatch++;
            }

            return new MaskConsistency(
                depthHits, geomMismatch, lightMismatch,
                unlitMismatch, diffuseMismatch, shadedMismatch, n);
        }

        private static bool IsPlainInnerPoint(Texture2D heightfield, Vector2 xz)
        {
            if (heightfield == null) return false;
            if (WaxStampHeightfield.Sample(heightfield, xz) >= PlainRecessThresholdMm) return false;
            if (WaxStampHeightfield.Sample(heightfield, xz + new Vector2(PlainGuardOffsetMm, 0f)) >= PlainRecessThresholdMm) return false;
            if (WaxStampHeightfield.Sample(heightfield, xz + new Vector2(-PlainGuardOffsetMm, 0f)) >= PlainRecessThresholdMm) return false;
            if (WaxStampHeightfield.Sample(heightfield, xz + new Vector2(0f, PlainGuardOffsetMm)) >= PlainRecessThresholdMm) return false;
            if (WaxStampHeightfield.Sample(heightfield, xz + new Vector2(0f, -PlainGuardOffsetMm)) >= PlainRecessThresholdMm) return false;
            return true;
        }

        private static BandMetrics AnalyzeBand(
            string label, float evalMinMm, float evalMaxMm,
            float[] radii, int evalStart, int evalEnd,
            Texture2D heightfield, bool requirePlainMask,
            NativeArray<Vector2> depth,
            NativeArray<Vector4> geomNormals,
            NativeArray<Vector4> lightNormals,
            NativeArray<Vector4> unlitScaled,
            NativeArray<Vector4> diffuseOnly,
            NativeArray<Vector4> normalShaded,
            int size, Vector2[] directions)
        {
            int n = radii.Length;
            float pixel = 2f * ViewHalfHeight / size;
            float center = 0.5f * size - 0.5f;
            float invUnlit = 1f / UnlitReliefConstant;

            var allowed = new bool[n];
            var usable = new bool[n];
            var depthVals = new float[n];
            var geomVals = new Vector3[n];
            var lightVals = new Vector3[n];
            var rawVals = new Vector3[n];
            var pureReflVals = new Vector3[n];
            var normMinusRawVals = new Vector3[n];
            var diffMinusRawVals = new Vector3[n];
            var shadedVals = new Vector3[n];

            var depthValid = new bool[n];
            var geomValid = new bool[n];
            var lightValid = new bool[n];
            var rawValid = new bool[n];
            var pureReflValid = new bool[n];
            var normMinusRawValid = new bool[n];
            var diffMinusRawValid = new bool[n];
            var shadedValid = new bool[n];

            var depthRmsList = new List<double>(AzimuthCount);
            var geomRmsList = new List<double>(AzimuthCount);
            var lightRmsList = new List<double>(AzimuthCount);
            var geomVsLightList = new List<double>(AzimuthCount);
            var rawRgbList = new List<double>(AzimuthCount);
            var rawYList = new List<double>(AzimuthCount);
            var pureReflRgbList = new List<double>(AzimuthCount);
            var pureReflYList = new List<double>(AzimuthCount);
            var normMinusRawRgbList = new List<double>(AzimuthCount);
            var normMinusRawYList = new List<double>(AzimuthCount);
            var diffMinusRawRgbList = new List<double>(AzimuthCount);
            var diffMinusRawYList = new List<double>(AzimuthCount);
            var shadedRgbList = new List<double>(AzimuthCount);
            var shadedYList = new List<double>(AzimuthCount);

            int depthPts = 0, geomPts = 0, lightPts = 0, gvlPts = 0;
            int rawPts = 0, pureReflPts = 0, normMinusRawPts = 0, diffMinusRawPts = 0, shadedPts = 0;
            int totalEvalGridPoints = AzimuthCount * (evalEnd - evalStart + 1);
            int maskPassedPoints = 0;

            for (int a = 0; a < directions.Length; a++)
            {
                Vector2 dir = directions[a];
                for (int k = 0; k < n; k++)
                {
                    float r = radii[k];
                    bool allow = !requirePlainMask || IsPlainInnerPoint(heightfield, dir * r);
                    allowed[k] = allow;
                    if (allow && k >= evalStart && k <= evalEnd) maskPassedPoints++;

                    if (!allow)
                    {
                        depthValid[k] = false;
                        geomValid[k] = false;
                        lightValid[k] = false;
                        rawValid[k] = false;
                        pureReflValid[k] = false;
                        normMinusRawValid[k] = false;
                        diffMinusRawValid[k] = false;
                        shadedValid[k] = false;
                        continue;
                    }

                    Vector2 texel = dir * (r / pixel) + new Vector2(center, center);

                    float h = DepthHeightAt(depth, size, texel);
                    depthVals[k] = h;
                    depthValid[k] = float.IsFinite(h);

                    bool gOk = TrySampleBilinearNormal(geomNormals, size, texel, out Vector3 nGeom);
                    geomVals[k] = nGeom;
                    geomValid[k] = gOk;

                    bool lOk = TrySampleBilinearNormal(lightNormals, size, texel, out Vector3 nLight);
                    lightVals[k] = nLight;
                    lightValid[k] = lOk;

                    bool uOk = TrySampleBilinearColor(unlitScaled, size, texel, out Vector3 unlit);
                    Vector3 raw = uOk ? unlit * invUnlit : default;
                    rawVals[k] = raw;
                    rawValid[k] = uOk;

                    bool dOk = TrySampleBilinearColor(diffuseOnly, size, texel, out Vector3 diff);
                    bool sOk = TrySampleBilinearColor(normalShaded, size, texel, out Vector3 shaded);

                    shadedVals[k] = shaded;
                    shadedValid[k] = sOk;

                    pureReflVals[k] = (sOk && dOk) ? (shaded - diff) : default;
                    pureReflValid[k] = sOk && dOk;

                    normMinusRawVals[k] = (sOk && uOk) ? (shaded - raw) : default;
                    normMinusRawValid[k] = sOk && uOk;

                    diffMinusRawVals[k] = (dOk && uOk) ? (diff - raw) : default;
                    diffMinusRawValid[k] = dOk && uOk;
                }

                // 深度 HF RMS (mm)
                if (ComputeScalarHfRms(depthVals, depthValid, radii, usable, evalStart, evalEnd,
                    out double dRms, out int dCount))
                {
                    depthRmsList.Add(dRms);
                    depthPts += dCount;
                }

                // 形状法線 HF RMS (°)
                if (ComputeNormalHfRmsDeg(geomVals, geomValid, radii, usable, evalStart, evalEnd,
                    out double gRms, out int gCount))
                {
                    geomRmsList.Add(gRms);
                    geomPts += gCount;
                }

                // 照明法線 HF RMS (°)
                if (ComputeNormalHfRmsDeg(lightVals, lightValid, radii, usable, evalStart, evalEnd,
                    out double lRms, out int lCount))
                {
                    lightRmsList.Add(lRms);
                    lightPts += lCount;
                }

                // 参考: 形状法線と照明法線の直接角度差 RMS (°)
                double gvlSq = 0d;
                int gvlCount = 0;
                for (int k = evalStart; k <= evalEnd; k++)
                {
                    if (!geomValid[k] || !lightValid[k]) continue;
                    double dot = Math.Max(-1d, Math.Min(1d, (double)Vector3.Dot(geomVals[k], lightVals[k])));
                    double deg = Math.Acos(dot) * (180d / Math.PI);
                    if (double.IsFinite(deg))
                    {
                        gvlSq += deg * deg;
                        gvlCount++;
                    }
                }
                if (gvlCount > 0)
                {
                    geomVsLightList.Add(Math.Sqrt(gvlSq / gvlCount));
                    gvlPts += gvlCount;
                }

                // 生色 / 純反射 / 通常−生色 / 拡散−生色 / 通常表示
                if (ComputeColorHfRms(rawVals, rawValid, radii, usable, evalStart, evalEnd,
                    out double rr, out double ry, out int rc))
                {
                    rawRgbList.Add(rr);
                    rawYList.Add(ry);
                    rawPts += rc;
                }
                if (ComputeColorHfRms(pureReflVals, pureReflValid, radii, usable, evalStart, evalEnd,
                    out double pr, out double py, out int pc))
                {
                    pureReflRgbList.Add(pr);
                    pureReflYList.Add(py);
                    pureReflPts += pc;
                }
                if (ComputeColorHfRms(normMinusRawVals, normMinusRawValid, radii, usable, evalStart, evalEnd,
                    out double nr, out double ny, out int nc))
                {
                    normMinusRawRgbList.Add(nr);
                    normMinusRawYList.Add(ny);
                    normMinusRawPts += nc;
                }
                if (ComputeColorHfRms(diffMinusRawVals, diffMinusRawValid, radii, usable, evalStart, evalEnd,
                    out double dr, out double dy, out int dc))
                {
                    diffMinusRawRgbList.Add(dr);
                    diffMinusRawYList.Add(dy);
                    diffMinusRawPts += dc;
                }
                if (ComputeColorHfRms(shadedVals, shadedValid, radii, usable, evalStart, evalEnd,
                    out double sr, out double sy, out int sc))
                {
                    shadedRgbList.Add(sr);
                    shadedYList.Add(sy);
                    shadedPts += sc;
                }
            }

            return new BandMetrics(
                label, evalMinMm, evalMaxMm, totalEvalGridPoints, maskPassedPoints,
                new ScalarChannelStats(depthRmsList.Count, depthPts, MedianOf(depthRmsList), MaxOf(depthRmsList)),
                new ScalarChannelStats(geomRmsList.Count, geomPts, MedianOf(geomRmsList), MaxOf(geomRmsList)),
                new ScalarChannelStats(lightRmsList.Count, lightPts, MedianOf(lightRmsList), MaxOf(lightRmsList)),
                new ScalarChannelStats(geomVsLightList.Count, gvlPts, MedianOf(geomVsLightList), MaxOf(geomVsLightList)),
                new ColorChannelStats(rawRgbList.Count, rawPts, MedianOf(rawRgbList), MaxOf(rawRgbList), MedianOf(rawYList), MaxOf(rawYList)),
                new ColorChannelStats(pureReflRgbList.Count, pureReflPts, MedianOf(pureReflRgbList), MaxOf(pureReflRgbList), MedianOf(pureReflYList), MaxOf(pureReflYList)),
                new ColorChannelStats(normMinusRawRgbList.Count, normMinusRawPts, MedianOf(normMinusRawRgbList), MaxOf(normMinusRawRgbList), MedianOf(normMinusRawYList), MaxOf(normMinusRawYList)),
                new ColorChannelStats(diffMinusRawRgbList.Count, diffMinusRawPts, MedianOf(diffMinusRawRgbList), MaxOf(diffMinusRawRgbList), MedianOf(diffMinusRawYList), MaxOf(diffMinusRawYList)),
                new ColorChannelStats(shadedRgbList.Count, shadedPts, MedianOf(shadedRgbList), MaxOf(shadedRgbList), MedianOf(shadedYList), MaxOf(shadedYList)));
        }

        // 項目157 WaxRimStepOriginChecks.DepthHeightAt と同一の 4 隅有効チェック付き双線形補間
        private static float DepthHeightAt(NativeArray<Vector2> depth, int size, Vector2 texel)
        {
            int x = Mathf.FloorToInt(texel.x);
            int z = Mathf.FloorToInt(texel.y);
            if (x < 0 || z < 0 || x + 1 >= size || z + 1 >= size) return float.NaN;
            int index = z * size + x;
            float a = depth[index].x;
            float b = depth[index + 1].x;
            float c = depth[index + size].x;
            float d = depth[index + size + 1].x;
            if (a <= 0f || b <= 0f || c <= 0f || d <= 0f
                || !float.IsFinite(a) || !float.IsFinite(b) || !float.IsFinite(c) || !float.IsFinite(d))
                return float.NaN;
            float fx = texel.x - x;
            float fy = texel.y - z;
            return CameraY - Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static bool TrySampleBilinearNormal(
            NativeArray<Vector4> pixels, int size, Vector2 texel, out Vector3 normal)
        {
            normal = default;
            int x = Mathf.FloorToInt(texel.x);
            int y = Mathf.FloorToInt(texel.y);
            if (x < 0 || y < 0 || x + 1 >= size || y + 1 >= size) return false;
            int index = y * size + x;
            Vector4 a = pixels[index];
            Vector4 b = pixels[index + 1];
            Vector4 c = pixels[index + size];
            Vector4 d = pixels[index + size + 1];
            if (!IsValidColorPixel(a) || !IsValidColorPixel(b) || !IsValidColorPixel(c) || !IsValidColorPixel(d))
                return false;
            float fx = texel.x - x;
            float fy = texel.y - y;
            Vector3 ab = Vector3.Lerp(DecodeNormal(a), DecodeNormal(b), fx);
            Vector3 cd = Vector3.Lerp(DecodeNormal(c), DecodeNormal(d), fx);
            Vector3 n = Vector3.Lerp(ab, cd, fy);
            float sqr = n.sqrMagnitude;
            if (!float.IsFinite(sqr) || sqr <= 1e-6f) return false;
            normal = n / Mathf.Sqrt(sqr);
            return true;
        }

        private static Vector3 DecodeNormal(Vector4 p) =>
            new(p.x * 2f - 1f, p.y * 2f - 1f, p.z * 2f - 1f);

        private static bool TrySampleBilinearColor(
            NativeArray<Vector4> pixels, int size, Vector2 texel, out Vector3 rgb)
        {
            rgb = default;
            int x = Mathf.FloorToInt(texel.x);
            int y = Mathf.FloorToInt(texel.y);
            if (x < 0 || y < 0 || x + 1 >= size || y + 1 >= size) return false;
            int index = y * size + x;
            Vector4 a = pixels[index];
            Vector4 b = pixels[index + 1];
            Vector4 c = pixels[index + size];
            Vector4 d = pixels[index + size + 1];
            if (!IsValidColorPixel(a) || !IsValidColorPixel(b) || !IsValidColorPixel(c) || !IsValidColorPixel(d))
                return false;
            float fx = texel.x - x;
            float fy = texel.y - y;
            Vector3 ab = Vector3.Lerp(new Vector3(a.x, a.y, a.z), new Vector3(b.x, b.y, b.z), fx);
            Vector3 cd = Vector3.Lerp(new Vector3(c.x, c.y, c.z), new Vector3(d.x, d.y, d.z), fx);
            rgb = Vector3.Lerp(ab, cd, fy);
            return float.IsFinite(rgb.x) && float.IsFinite(rgb.y) && float.IsFinite(rgb.z);
        }

        private static bool IsValidColorPixel(Vector4 p) =>
            p.w > 0.5f && float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);

        private static void BuildUsableFlags(bool[] valid, bool[] usable)
        {
            int n = valid.Length;
            for (int k = 0; k < n; k++)
            {
                bool prevOk = k > 0 && valid[k - 1];
                bool currOk = valid[k];
                bool nextOk = k + 1 < n && valid[k + 1];
                usable[k] = prevOk && currOk && nextOk;
            }
        }

        private static bool ComputeScalarHfRms(
            float[] values, bool[] valid, float[] radii, bool[] usable,
            int evalStart, int evalEnd, out double rms, out int count)
        {
            rms = double.NaN;
            count = 0;
            BuildUsableFlags(valid, usable);
            double sqSum = 0d;
            for (int k = evalStart; k <= evalEnd; k++)
            {
                if (!usable[k]) continue;
                if (!TryGetLocalQuadraticWindow(radii, usable, k, out int winStart, out int winEnd)) continue;
                if (!TryFitLocalQuadraticScalar(values, radii, winStart, winEnd, k, out double trend)) continue;
                double e = values[k] - trend;
                sqSum += e * e;
                count++;
            }
            if (count <= 0) return false;
            rms = Math.Sqrt(sqSum / count);
            return double.IsFinite(rms);
        }

        private static bool ComputeNormalHfRmsDeg(
            Vector3[] values, bool[] valid, float[] radii, bool[] usable,
            int evalStart, int evalEnd, out double rmsDeg, out int count)
        {
            rmsDeg = double.NaN;
            count = 0;
            BuildUsableFlags(valid, usable);
            double sqSum = 0d;
            for (int k = evalStart; k <= evalEnd; k++)
            {
                if (!usable[k]) continue;
                if (!TryGetLocalQuadraticWindow(radii, usable, k, out int winStart, out int winEnd)) continue;
                if (!TryFitLocalQuadraticVector3(values, radii, winStart, winEnd, k, out Vector3 trend)) continue;
                float sqr = trend.sqrMagnitude;
                if (!float.IsFinite(sqr) || sqr <= 1e-6f) continue;
                Vector3 nTrend = trend / Mathf.Sqrt(sqr);
                double dot = Math.Max(-1d, Math.Min(1d, (double)Vector3.Dot(values[k], nTrend)));
                double deg = Math.Acos(dot) * (180d / Math.PI);
                if (!double.IsFinite(deg)) continue;
                sqSum += deg * deg;
                count++;
            }
            if (count <= 0) return false;
            rmsDeg = Math.Sqrt(sqSum / count);
            return double.IsFinite(rmsDeg);
        }

        private static bool ComputeColorHfRms(
            Vector3[] values, bool[] valid, float[] radii, bool[] usable,
            int evalStart, int evalEnd, out double rgbRms, out double lumaRms, out int count)
        {
            rgbRms = double.NaN;
            lumaRms = double.NaN;
            count = 0;
            BuildUsableFlags(valid, usable);
            double rgbSqSum = 0d;
            double ySqSum = 0d;
            for (int k = evalStart; k <= evalEnd; k++)
            {
                if (!usable[k]) continue;
                if (!TryGetLocalQuadraticWindow(radii, usable, k, out int winStart, out int winEnd)) continue;
                if (!TryFitLocalQuadraticVector3(values, radii, winStart, winEnd, k, out Vector3 trend)) continue;
                double dr = values[k].x - trend.x;
                double dg = values[k].y - trend.y;
                double db = values[k].z - trend.z;
                double dy = LumaR * dr + LumaG * dg + LumaB * db;
                rgbSqSum += dr * dr + dg * dg + db * db;
                ySqSum += dy * dy;
                count++;
            }
            if (count <= 0) return false;
            rgbRms = Math.Sqrt(rgbSqSum / count);
            lumaRms = Math.Sqrt(ySqSum / count);
            return double.IsFinite(rgbRms) && double.IsFinite(lumaRms);
        }

        // 項目157 WaxRimStepOriginChecks.TryFitLocalQuadratic と同一の窓取得ロジック
        private static bool TryGetLocalQuadraticWindow(
            float[] radii, bool[] usable, int center, out int winStart, out int winEnd)
        {
            int left = center;
            while (left > 0 && usable[left - 1]) left--;
            int right = center;
            while (right + 1 < radii.Length && usable[right + 1]) right++;

            winStart = center - TrendHalfWindow;
            winEnd = center + TrendHalfWindow;
            if (winStart < left)
            {
                int shift = left - winStart;
                winStart = left;
                winEnd = Math.Min(right, winEnd + shift);
            }
            if (winEnd > right)
            {
                int shift = winEnd - right;
                winEnd = right;
                winStart = Math.Max(left, winStart - shift);
            }

            return winEnd - winStart + 1 >= MinTrendSamples;
        }

        private static bool TryFitLocalQuadraticScalar(
            float[] values, float[] radii, int winStart, int winEnd, int center, out double c0)
        {
            c0 = double.NaN;
            double r0 = radii[center];
            double s0 = 0d, s1 = 0d, s2 = 0d, s3 = 0d, s4 = 0d;
            double b0 = 0d, b1 = 0d, b2 = 0d;
            for (int j = winStart; j <= winEnd; j++)
            {
                double u = radii[j] - r0;
                double u2 = u * u;
                double y = values[j];
                s0 += 1d;
                s1 += u;
                s2 += u2;
                s3 += u2 * u;
                s4 += u2 * u2;
                b0 += y;
                b1 += u * y;
                b2 += u2 * y;
            }

            if (SolveLinear3x3(
                s0, s1, s2, b0,
                s1, s2, s3, b1,
                s2, s3, s4, b2,
                out double q0))
            {
                c0 = q0;
                return true;
            }

            double det = s0 * s2 - s1 * s1;
            if (Math.Abs(det) <= 1e-12d) return false;
            c0 = (b0 * s2 - b1 * s1) / det;
            return double.IsFinite(c0);
        }

        private static bool TryFitLocalQuadraticVector3(
            Vector3[] values, float[] radii, int winStart, int winEnd, int center, out Vector3 c0)
        {
            c0 = default;
            double r0 = radii[center];
            double s0 = 0d, s1 = 0d, s2 = 0d, s3 = 0d, s4 = 0d;
            double bx0 = 0d, bx1 = 0d, bx2 = 0d;
            double by0 = 0d, by1 = 0d, by2 = 0d;
            double bz0 = 0d, bz1 = 0d, bz2 = 0d;
            for (int j = winStart; j <= winEnd; j++)
            {
                double u = radii[j] - r0;
                double u2 = u * u;
                double u3 = u2 * u;
                Vector3 v = values[j];
                s0 += 1d;
                s1 += u;
                s2 += u2;
                s3 += u3;
                s4 += u2 * u2;
                bx0 += v.x; bx1 += u * v.x; bx2 += u2 * v.x;
                by0 += v.y; by1 += u * v.y; by2 += u2 * v.y;
                bz0 += v.z; bz1 += u * v.z; bz2 += u2 * v.z;
            }

            if (SolveLinear3x3(s0, s1, s2, bx0, s1, s2, s3, bx1, s2, s3, s4, bx2, out double qx)
                && SolveLinear3x3(s0, s1, s2, by0, s1, s2, s3, by1, s2, s3, s4, by2, out double qy)
                && SolveLinear3x3(s0, s1, s2, bz0, s1, s2, s3, bz1, s2, s3, s4, bz2, out double qz))
            {
                c0 = new Vector3((float)qx, (float)qy, (float)qz);
                return true;
            }

            double det = s0 * s2 - s1 * s1;
            if (Math.Abs(det) <= 1e-12d) return false;
            double lx = (bx0 * s2 - bx1 * s1) / det;
            double ly = (by0 * s2 - by1 * s1) / det;
            double lz = (bz0 * s2 - bz1 * s1) / det;
            if (!double.IsFinite(lx) || !double.IsFinite(ly) || !double.IsFinite(lz)) return false;
            c0 = new Vector3((float)lx, (float)ly, (float)lz);
            return true;
        }

        // 部分ピボット付きガウス消去で 3x3 連立方程式を解き、x0 のみ返す（項目157 と同一）
        private static bool SolveLinear3x3(
            double a00, double a01, double a02, double b0,
            double a10, double a11, double a12, double b1,
            double a20, double a21, double a22, double b2,
            out double x0)
        {
            x0 = double.NaN;
            double[,] m =
            {
                { a00, a01, a02, b0 },
                { a10, a11, a12, b1 },
                { a20, a21, a22, b2 },
            };

            for (int col = 0; col < 3; col++)
            {
                int pivot = col;
                double maxAbs = Math.Abs(m[col, col]);
                for (int row = col + 1; row < 3; row++)
                {
                    double cand = Math.Abs(m[row, col]);
                    if (cand > maxAbs)
                    {
                        maxAbs = cand;
                        pivot = row;
                    }
                }
                if (maxAbs <= 1e-12d) return false;
                if (pivot != col)
                {
                    for (int j = col; j < 4; j++)
                        (m[col, j], m[pivot, j]) = (m[pivot, j], m[col, j]);
                }

                double inv = 1d / m[col, col];
                for (int row = col + 1; row < 3; row++)
                {
                    double factor = m[row, col] * inv;
                    for (int j = col + 1; j < 4; j++)
                        m[row, j] -= factor * m[col, j];
                    m[row, col] = 0d;
                }
            }

            double x2 = m[2, 3] / m[2, 2];
            double x1 = (m[1, 3] - m[1, 2] * x2) / m[1, 1];
            double res0 = (m[0, 3] - m[0, 1] * x1 - m[0, 2] * x2) / m[0, 0];
            if (!double.IsFinite(res0) || !double.IsFinite(x1) || !double.IsFinite(x2)) return false;
            x0 = res0;
            return true;
        }

        private static double MedianOf(List<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            var sorted = new double[values.Count];
            values.CopyTo(sorted);
            Array.Sort(sorted);
            int mid = sorted.Length / 2;
            return (sorted.Length & 1) == 1
                ? sorted[mid]
                : 0.5d * (sorted[mid - 1] + sorted[mid]);
        }

        private static double MaxOf(List<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            double max = double.NegativeInfinity;
            for (int i = 0; i < values.Count; i++)
            {
                if (values[i] > max) max = values[i];
            }
            return double.IsFinite(max) ? max : double.NaN;
        }

        private static string FormatSummary(
            RunContextInfo info,
            BandMetrics rim,
            BandMetrics innerPlain,
            BandMetrics innerAll)
        {
            var sb = new StringBuilder(4096);
            string voxelLabel = float.IsFinite(info.VoxelMm) ? F(info.VoxelMm, "F3") + "mm" : "NA";
            sb.AppendLine("[171 まとめ] ガビ判別計測（深度・法線・色・反射の分離 / 標準押印: "
                + Beads.ToString(CultureInfo.InvariantCulture) + "粒/待" + F(WaitSeconds, "F0") + "s"
                + " Fine0.50mm/Tenacious/Marble/雪の結晶/目標gap=" + F(TargetGap, "F2") + "mm"
                + "/実gap=" + F(info.ActualGapMm, "F2") + "mm"
                + " 粒子数=" + info.ParticleCount.ToString(CultureInfo.InvariantCulture)
                + " 押印step=" + info.PressSteps.ToString(CultureInfo.InvariantCulture)
                + "(boost=" + info.PressBoostSteps.ToString(CultureInfo.InvariantCulture) + ")"
                + " 成形=" + info.FormingOutcome
                + "(Stamp=" + (info.FormedStampActive ? "Y" : "N") + ")"
                + " 離型可=" + (info.ReleaseReady ? "Y" : "N") + "）");
            sb.AppendLine("条件: " + AzimuthCount.ToString(CultureInfo.InvariantCulture) + "方位(5.625°刻み)"
                + " 半径刻み=" + F(RadialStepMm, "F2") + "mm"
                + " 窓=±" + F(TrendHalfWindow * RadialStepMm, "F2") + "mm(2次トレンド残差)"
                + " 実voxel=" + voxelLabel
                + " threshold=" + F(info.Threshold, "F3")
                + " 解像度=" + info.DepthSize.ToString(CultureInfo.InvariantCulture)
                + " ColorCutoff=" + F(info.ColorCutoff, "F2")
                + " ColorEmphasis=" + F(info.ColorEmphasisStrength, "F2")
                + " Heightfield=" + (info.HeightfieldAvailable ? "Y" : "N")
                + " 平坦マスク通過(面内側)=" + innerPlain.MaskPassedPoints.ToString(CultureInfo.InvariantCulture)
                + "/" + innerPlain.TotalEvalGridPoints.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("マスク一致(基準=深度ヒット"
                + info.Mask.DepthHitPixels.ToString(CultureInfo.InvariantCulture) + "/"
                + info.Mask.TotalPixels.ToString(CultureInfo.InvariantCulture) + "px): "
                + "形状法線不一致=" + info.Mask.GeomMismatch.ToString(CultureInfo.InvariantCulture)
                + " 照明法線不一致=" + info.Mask.LightMismatch.ToString(CultureInfo.InvariantCulture)
                + " 生色不一致=" + info.Mask.UnlitMismatch.ToString(CultureInfo.InvariantCulture)
                + " 拡散のみ不一致=" + info.Mask.DiffuseMismatch.ToString(CultureInfo.InvariantCulture)
                + " 通常表示不一致=" + info.Mask.ShadedMismatch.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("取得経路: ※DebugDisplayMode.HitMask は (1,1,1,1) 白マスクのため生色ではなく既存 SetFinish 経路で分離。"
                + " 生色=SetFinish(0,0.3,0)/0.78 | 純反射=通常(0.85,0.3,1)-拡散のみ(0,0.3,1) | 通常−生色残差=通常-生色 | 拡散陰影残差=拡散のみ-生色");

            sb.AppendLine("チャンネル(単位) | ふち帯(10.50-13.50) 中央値/最大 [有効] | 面内側・平坦(0-10) 中央値/最大 [有効] | 参考:面内側・全域(0-10) 中央値/最大 [有効]");
            AppendScalarRow(sb, "1. 深度 (mm)", rim.DepthMm, innerPlain.DepthMm, innerAll.DepthMm, "F4");
            AppendScalarRow(sb, "2. 形状法線 (°)", rim.GeomNormalDeg, innerPlain.GeomNormalDeg, innerAll.GeomNormalDeg, "F3");
            AppendScalarRow(sb, "3. 照明法線 (°)", rim.LightNormalDeg, innerPlain.LightNormalDeg, innerAll.LightNormalDeg, "F3");
            AppendColorRow(sb, "4. 生色 RGB (lin)", rim.RawColor, innerPlain.RawColor, innerAll.RawColor, useLuma: false);
            AppendColorRow(sb, "4. 生色 輝度Y (lin)", rim.RawColor, innerPlain.RawColor, innerAll.RawColor, useLuma: true);
            AppendColorRow(sb, "5a. 純反射 RGB (lin)", rim.PureReflection, innerPlain.PureReflection, innerAll.PureReflection, useLuma: false);
            AppendColorRow(sb, "5a. 純反射 輝度Y (lin)", rim.PureReflection, innerPlain.PureReflection, innerAll.PureReflection, useLuma: true);
            AppendColorRow(sb, "5b. 通常-生色残差 RGB", rim.NormalMinusRaw, innerPlain.NormalMinusRaw, innerAll.NormalMinusRaw, useLuma: false);
            AppendColorRow(sb, "5b. 通常-生色残差 Y", rim.NormalMinusRaw, innerPlain.NormalMinusRaw, innerAll.NormalMinusRaw, useLuma: true);
            AppendColorRow(sb, "参考: 拡散陰影残差 RGB", rim.DiffuseMinusRaw, innerPlain.DiffuseMinusRaw, innerAll.DiffuseMinusRaw, useLuma: false);
            AppendColorRow(sb, "参考: 拡散陰影残差 Y", rim.DiffuseMinusRaw, innerPlain.DiffuseMinusRaw, innerAll.DiffuseMinusRaw, useLuma: true);
            AppendColorRow(sb, "参考: 通常表示 RGB", rim.NormalShaded, innerPlain.NormalShaded, innerAll.NormalShaded, useLuma: false);
            AppendColorRow(sb, "参考: 通常表示 Y", rim.NormalShaded, innerPlain.NormalShaded, innerAll.NormalShaded, useLuma: true);
            AppendScalarRow(sb, "参考: 形状-照明法線差 (°)", rim.GeomVsLightAngleDeg, innerPlain.GeomVsLightAngleDeg, innerAll.GeomVsLightAngleDeg, "F3");

            // 判定材料
            double rimDepthVox = Ratio(rim.DepthMm.Median, info.VoxelMm);
            double rimNormalRatio = Ratio(rim.LightNormalDeg.Median, rim.GeomNormalDeg.Median);
            double rimRawOverShaded = Ratio(rim.RawColor.LumaMedian, rim.NormalShaded.LumaMedian);
            double rimReflOverShaded = Ratio(rim.PureReflection.LumaMedian, rim.NormalShaded.LumaMedian);
            double rimResidOverShaded = Ratio(rim.NormalMinusRaw.LumaMedian, rim.NormalShaded.LumaMedian);

            double innerRawOverShaded = Ratio(innerPlain.RawColor.LumaMedian, innerPlain.NormalShaded.LumaMedian);
            double innerOverRimRawY = Ratio(innerPlain.RawColor.LumaMedian, rim.RawColor.LumaMedian);
            double innerOverRimRawRgb = Ratio(innerPlain.RawColor.RgbMedian, rim.RawColor.RgbMedian);

            sb.AppendLine("判定材料(ふち帯中央値): 深度HF=" + F(rim.DepthMm.Median, "F4") + "mm(" + F(rimDepthVox, "F3") + "vox)"
                + " | 照明/形状法線HF比=" + F(rimNormalRatio, "F2") + "x(" + F(rim.LightNormalDeg.Median, "F3") + "/" + F(rim.GeomNormalDeg.Median, "F3") + "°)"
                + " | 輝度Y比 vs通常表示: 生色=" + F(rimRawOverShaded, "F2")
                + " 純反射=" + F(rimReflOverShaded, "F2")
                + " 通常-生色=" + F(rimResidOverShaded, "F2"));
            sb.AppendLine("判定材料(面内側・平坦中央値): 深度HF=" + F(innerPlain.DepthMm.Median, "F4") + "mm"
                + " 照明/形状法線HF=" + F(innerPlain.LightNormalDeg.Median, "F3") + "/" + F(innerPlain.GeomNormalDeg.Median, "F3") + "°"
                + " 生色Y/純反射Y/通常Y=" + F(innerPlain.RawColor.LumaMedian, "F4") + "/" + F(innerPlain.PureReflection.LumaMedian, "F4") + "/" + F(innerPlain.NormalShaded.LumaMedian, "F4")
                + " | 生色Y/通常Y=" + F(innerRawOverShaded, "F2")
                + " | 面内側/ふち帯の生色比(Y/RGB)=" + F(innerOverRimRawY, "F2") + "/" + F(innerOverRimRawRgb, "F2"));
            sb.AppendLine("判定基準:");
            sb.AppendLine("  - 深度の HF が小さいのに照明法線／反射の HF が大きい → 描画側（法線・光沢）が主犯。");
            sb.AppendLine("  - 深度自体の HF が大きい → 実形状（密度場／粒子離散）側が主犯。");
            sb.AppendLine("  - ふち帯は滑らかで面内側の生色 HF だけ大きい → 色場側が主犯。");
            return sb.ToString();
        }

        private static void AppendScalarRow(
            StringBuilder sb, string name,
            ScalarChannelStats rim, ScalarChannelStats innerPlain, ScalarChannelStats innerAll,
            string format)
        {
            sb.AppendLine(name
                + " | " + FormatScalarCell(rim, format)
                + " | " + FormatScalarCell(innerPlain, format)
                + " | " + FormatScalarCell(innerAll, format));
        }

        private static void AppendColorRow(
            StringBuilder sb, string name,
            ColorChannelStats rim, ColorChannelStats innerPlain, ColorChannelStats innerAll,
            bool useLuma)
        {
            sb.AppendLine(name
                + " | " + FormatColorCell(rim, useLuma)
                + " | " + FormatColorCell(innerPlain, useLuma)
                + " | " + FormatColorCell(innerAll, useLuma));
        }

        private static string FormatScalarCell(ScalarChannelStats s, string format) =>
            F(s.Median, format) + "/" + F(s.Max, format)
            + " [" + s.ValidAzimuths.ToString(CultureInfo.InvariantCulture) + "/" + AzimuthCount.ToString(CultureInfo.InvariantCulture) + "]";

        private static string FormatColorCell(ColorChannelStats c, bool useLuma)
        {
            double med = useLuma ? c.LumaMedian : c.RgbMedian;
            double max = useLuma ? c.LumaMax : c.RgbMax;
            return F(med, "F4") + "/" + F(max, "F4")
                + " [" + c.ValidAzimuths.ToString(CultureInfo.InvariantCulture) + "/" + AzimuthCount.ToString(CultureInfo.InvariantCulture) + "]";
        }

        private static double Ratio(double numerator, double denominator) =>
            (double.IsFinite(numerator) && double.IsFinite(denominator) && Math.Abs(denominator) > 1e-12d)
                ? numerator / denominator
                : double.NaN;

        private static string F(float value, string format = "F3") =>
            float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string F(double value, string format = "F3") =>
            double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";
    }
}
#endif
