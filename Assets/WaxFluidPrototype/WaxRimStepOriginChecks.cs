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
    // 項目157：ふち段差の初出段階の特定計測（計測のみ・描画/シェーダー/ソルバ変更なし・新規UAVなし）。
    // B-5 条件3（5粒・待ち0秒・Fine 0.50mm・Tenacious・大理石・雪の結晶ヘッド・押印1.8mm）を
    // 自動で用意し、完成シールの同一フレームについて半径 10.5〜13.5mm の放射方向深度断面を段階別に照合する：
    //   段階A: slot 0（密度生成直後: ClearVolume/SplatParticles/NormalizeVolume）
    //   段階B: slot 1（ぼかし後: AddBlurPass [+AddSpoonBlurPass]）
    //   段階B2: slot 2（研磨後: AddPolishPass surface+rim、実在中間段）
    //   段階B3: slot 3（ワープ後: AddOutlinePass+AddRimHeightPass、実在中間段）
    //   段階C: slot 4（肩成形・成形適用後: AddFormedStampPass）
    //   段階C2: slot 6（気泡掘削後: AddBubbleCarvePass、最終3D密度場・実在中間段）
    //   段階D: 最終描画深度（Pass 1 の実ヒット深度 + Pass 0 GPU 形状/照明法線）
    // ※ slot 5 は項目104パス撤去跡（パス無しで slot 4 と同一）のためスキップ。
    // 各段の最大段差 Δy、その半径位置 r、段差幅（mm / voxel換算）、および同位置の形状法線と照明法線の差を出力し、
    // 最後に [157 まとめ] として段別1行＋帯が初出する段階の判定材料を出す。
    public static class WaxRimStepOriginChecks
    {
        private const string Menu = "シーリングワックス/検証/個別チェック/段差の初出段階（157）";
        private const string Tag = "157";

        private const double TickBudgetMs = 50.0;
        private const int ReadbackSlicesPerTick = 16;

        private static IEnumerator<object> activeRun;

        // B-5 条件3 相当のシナリオ定数（WaxRimConditionChecks.RunSingleCondition と一致）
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

        // 描画・密度場設定（WaxRimConditionChecks と同一）
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 26f;
        private const int RenderTargetSize = 1024;
        private const int VolumeWidth = 128;
        private const int VolumeHeight = 96;
        private const int VolumeDepth = 128;
        private const int DensityStageSlotCount = 7;

        // 放射断面・段差解析パラメータ
        private const int AzimuthCount = 64; // 512方位の部分集合（5.625°刻み、0°/45°/90°を含む）
        private const float RadialEvalMinMm = 10.50f;
        private const float RadialEvalMaxMm = 13.50f;
        private const float RadialStepMm = 0.05f;
        private const int TrendHalfWindow = 10; // ±0.50mm（幅 1.00mm ≈ 2.67 voxel）
        private const int MinTrendSamples = 7;
        private const int EvalStart = TrendHalfWindow; // r = 10.50mm
        private const int EvalEnd = TrendHalfWindow + 60; // r = 13.50mm (61点)
        private const int TotalRadialSamples = EvalEnd + TrendHalfWindow + 1; // r = 10.00..14.00mm (81点)
        private const float NominalVoxelMm = 0.375f; // 基準換算表示用
        private const float FormedStampRadiusMm = WaxFluidSimulation.StampRadius; // 12.5mm
        private const double EmergeThresholdMm = 0.020d; // 初出段階の目安しきい値（判定材料として表示）

        // 項目144（WaxDensityRaymarch.shader の既定プロパティ値）
        private const float ShoulderNormalSmoothing = 1.0f;
        private const float ShoulderNormalStepVoxels = 2.5f;
        private const float ShoulderSideLo = 0.05f;
        private const float ShoulderSideHi = 0.25f;
        private const float ShoulderTopLo = 0.82f;
        private const float ShoulderTopHi = 0.95f;

        internal static bool IsRunning => activeRun != null;

        private readonly struct StageSpec
        {
            public readonly string Key;
            public readonly string Label;
            public readonly int SlotIndex;
            public readonly string ActualBoundary;
            public readonly bool IsMainStage;

            public StageSpec(string key, string label, int slotIndex, string actualBoundary, bool isMainStage)
            {
                Key = key;
                Label = label;
                SlotIndex = slotIndex;
                ActualBoundary = actualBoundary;
                IsMainStage = isMainStage;
            }
        }

        // DensityPass.RecordRenderGraph の実在境界との対応（slot 5 はパス無しのため除外）
        private static readonly StageSpec[] VolumeStages =
        {
            new StageSpec("A",  "段階A(密度生成直後)", 0, "slot0 ClearVolume/SplatParticles/NormalizeVolume直後", true),
            new StageSpec("B",  "段階B(ぼかし後)",     1, "slot1 AddBlurPass[+AddSpoonBlurPass]直後", true),
            new StageSpec("B2", "段階B2(研磨後)",      2, "slot2 AddPolishPass(surface+rim)直後", false),
            new StageSpec("B3", "段階B3(ワープ後)",    3, "slot3 AddOutlinePass+AddRimHeightPass直後", false),
            new StageSpec("C",  "段階C(肩成形・成形後)", 4, "slot4 AddFormedStampPass直後", true),
            new StageSpec("C2", "段階C2(気泡掘削後)",  6, "slot6 AddBubbleCarvePass直後(最終3D密度場)", false),
        };

        private static readonly StageSpec StageDSpec = new StageSpec(
            "D", "段階D(最終描画深度)", -1, "Pass1実ヒット深度 + Pass0 GPU形状/照明法線", true);

        private readonly struct StepEvent
        {
            public readonly bool Valid;
            public readonly double DeltaY;
            public readonly double RiserRadius;
            public readonly double WidthMm;

            public StepEvent(bool valid, double deltaY, double riserRadius, double widthMm)
            {
                Valid = valid;
                DeltaY = deltaY;
                RiserRadius = riserRadius;
                WidthMm = widthMm;
            }
        }

        private readonly struct StageStats
        {
            public readonly StageSpec Spec;
            public readonly bool DataOk;
            public readonly int ValidAzimuths;
            public readonly int StepAzimuths;
            public readonly double StepDeltaYMedian;
            public readonly double StepDeltaYMax;
            public readonly double StepRadiusAtMedian; // 最大段差イベントの中央値相当方位の半径（参考）
            public readonly double StepRadiusMedian;
            public readonly double StepRadiusAtMax;
            public readonly double StepWidthMmMedian;
            public readonly double StepWidthMmAtMax;
            public readonly double ResidualRmsMedian;
            public readonly double RawAdjDeltaYMax;
            public readonly int NormalValidCount;
            public readonly double NormalDiffDegMedian;
            public readonly double NormalDiffDegMax;
            public readonly double GeomNormalYMedian;
            public readonly double GeomNormalYAtMax;

            public StageStats(
                StageSpec spec, bool dataOk, int validAzimuths, int stepAzimuths,
                double stepDeltaYMedian, double stepDeltaYMax,
                double stepRadiusAtMedian, double stepRadiusMedian, double stepRadiusAtMax,
                double stepWidthMmMedian, double stepWidthMmAtMax,
                double residualRmsMedian, double rawAdjDeltaYMax,
                int normalValidCount, double normalDiffDegMedian, double normalDiffDegMax,
                double geomNormalYMedian, double geomNormalYAtMax)
            {
                Spec = spec;
                DataOk = dataOk;
                ValidAzimuths = validAzimuths;
                StepAzimuths = stepAzimuths;
                StepDeltaYMedian = stepDeltaYMedian;
                StepDeltaYMax = stepDeltaYMax;
                StepRadiusAtMedian = stepRadiusAtMedian;
                StepRadiusMedian = stepRadiusMedian;
                StepRadiusAtMax = stepRadiusAtMax;
                StepWidthMmMedian = stepWidthMmMedian;
                StepWidthMmAtMax = stepWidthMmAtMax;
                ResidualRmsMedian = residualRmsMedian;
                RawAdjDeltaYMax = rawAdjDeltaYMax;
                NormalValidCount = normalValidCount;
                NormalDiffDegMedian = normalDiffDegMedian;
                NormalDiffDegMax = normalDiffDegMax;
                GeomNormalYMedian = geomNormalYMedian;
                GeomNormalYAtMax = geomNormalYAtMax;
            }

            public static StageStats Empty(StageSpec spec, bool dataOk) => new(
                spec, dataOk, 0, 0,
                double.NaN, double.NaN,
                double.NaN, double.NaN, double.NaN,
                double.NaN, double.NaN,
                double.NaN, double.NaN,
                0, double.NaN, double.NaN,
                double.NaN, double.NaN);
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

            public RunContextInfo(
                int particleCount, float actualGapMm, int pressSteps, int pressBoostSteps,
                bool releaseReady, string formingOutcome, bool formedStampActive,
                float voxelMm, float threshold, int depthSize)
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
            }
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() =>
            activeRun == null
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

            Debug.Log($"[{Tag}] 計測開始: ふち段差の初出段階（B-5条件3相当: {Beads}粒/待{WaitSeconds:F0}s、半径 {RadialEvalMinMm:F2}〜{RadialEvalMaxMm:F2}mm、Tick駆動）");

            activeRun = RunRoutine(shader, lit).GetEnumerator();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        internal static IEnumerable<object> RunCore(
            Action<string> onSummary = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode,
                $"[{Tag}] Play 停止中に実行してください。");
            Require(SystemInfo.supportsComputeShaders
                && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                $"[{Tag}] Compute Shader・GPU 読み戻し・ARGBFloat 描画が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            Debug.Log($"[{Tag}] 計測開始: ふち段差の初出段階（B-5条件3相当: {Beads}粒/待{WaitSeconds:F0}s、半径 {RadialEvalMinMm:F2}〜{RadialEvalMaxMm:F2}mm、Tick駆動）");

            foreach (object frame in RunRoutine(shader, lit, onSummary, reportProgress))
                yield return frame;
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

        private static bool UpdateProgress(string info, float progress, Func<string, float, bool> reportProgress = null)
        {
            if (reportProgress != null) return reportProgress(info, Mathf.Clamp01(progress));
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar("157 段差の初出段階", info, Mathf.Clamp01(progress));
        }

        private static IEnumerable<object> RunRoutine(
            ComputeShader shader, Shader lit,
            Action<string> onSummary = null,
            Func<string, float, bool> reportProgress = null)
        {
            var tickWatch = Stopwatch.StartNew();
            var directions = new Vector2[AzimuthCount];
            for (int i = 0; i < AzimuthCount; i++)
            {
                float rad = 2f * Mathf.PI * i / AzimuthCount;
                directions[i] = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            }
            var radii = new float[TotalRadialSamples];
            float radialOrigin = RadialEvalMinMm - TrendHalfWindow * RadialStepMm; // 10.00mm
            for (int k = 0; k < TotalRadialSamples; k++)
                radii[k] = radialOrigin + k * RadialStepMm;

            ComputeShader solver = null;
            WaxStampHead generatedHead = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;
            GameObject host = null;
            RenderTexture target = null;
            RTHandle[] stageCaptures = null;
            WaxDensityFieldRenderer density = null;
            NativeArray<Vector4> geomNormalsCopy = default;
            NativeArray<Vector4> lightNormalsCopy = default;
            NativeArray<Vector2> depthCopy = default;
            NativeArray<Vector4> currentVolume = default;

            try
            {
                // 1) B-5 条件3 相当の自動準備（5粒・待ち0秒・押印→冷却保持→離型）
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
                            0.05f * ((i + 1) / (float)settleSteps),
                            reportProgress))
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
                            0.05f + 0.15f * (step / (float)pourSteps),
                            reportProgress))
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
                            0.20f + 0.15f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap)),
                            reportProgress))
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
                                fluid.SolidFraction / Mathf.Max(1e-4f, fluid.HeadReleaseSolidFraction)),
                            reportProgress))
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
                        if (UpdateProgress("ヘッド離型上昇中 height=" + F(height, "F1") + "mm", 0.65f, reportProgress))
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

                // 2) 同一フレームで GPU 形状法線・GPU 照明法線・最終深度・全密度段階を取得（新規 UAV なし）
                if (UpdateProgress("GPU 法線・深度・密度段階を取得中", 0.68f, reportProgress))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }

                host = new GameObject($"{Tag} 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
                target = new RenderTexture(RenderTargetSize, RenderTargetSize, 24,
                    RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                var camera = host.GetComponent<Camera>();
                var request = WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                // Linear 空間で法線 RGB をガンマ変換・トーンマップせず読み戻す
                camera.allowHDR = true;
                camera.backgroundColor = Color.clear;
                camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{Tag}] URP の描画リクエストに対応していません。");

                density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f };
                Require(density.Error == null, density.Error);
                density.SetPressedSurface(pressFinalHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);

                // Render 1: Pass 0 で GPU 形状法線（CaptureDepth=false のまま先に実行）
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.GeometryNormal;
                geomNormalsCopy = ReadRenderTargetLinear(camera, request, target, "形状法線");
                yield return null;
                tickWatch.Restart();

                // Render 2: Pass 0 で GPU 照明法線（CaptureDepth=false のまま実行）
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.LightingNormal;
                lightNormalsCopy = ReadRenderTargetLinear(camera, request, target, "照明法線");
                yield return null;
                tickWatch.Restart();

                // Render 3: Pass 1 で実ヒット深度 + 全密度段階キャプチャ + Grid
                density.DebugDisplayMode = WaxRaymarchDebugDisplayMode.Normal;
                density.EnableDepthCapture();
                density.EnableGridCapture();
                stageCaptures = CreateStageCaptures();
                density.SetDensityStageCaptures(stageCaptures);
                NativeArray<Vector2> depthTemp = WaxImprintChecks.ReadImprintDepth(
                    camera, request, density, Tag, out int depthSize);
                depthCopy = new NativeArray<Vector2>(depthTemp.Length, Allocator.Persistent);
                depthTemp.CopyTo(depthCopy);
                density.SetDensityStageCaptures(null);

                Vector4[] grid = density.CapturedGridData;
                float threshold = density.DensityThreshold;
                int particleCount = fluid.Count;
                string formingOutcome = fluid.PatternFormingOutcome.ToString();
                bool formedStampActive = fluid.FormedStamp != null;
                float voxelMm = (grid != null && grid.Length > 0 && float.IsFinite(grid[0].w) && grid[0].w > 0f)
                    ? grid[0].w : float.NaN;

                // 3D ボリューム読み戻し前に描画・流体側 GPU リソースを解放しピーク VRAM を抑える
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
                WaxStampHead.DestroyGenerated(generatedHead);
                generatedHead = null;
                UnityEngine.Object.DestroyImmediate(solver);
                solver = null;

                yield return null;
                tickWatch.Restart();

                // 3) 3D 密度段階を1段ずつスライス読み戻し → 即解析 → 即解放
                var allStats = new List<StageStats>(VolumeStages.Length + 1);
                for (int si = 0; si < VolumeStages.Length; si++)
                {
                    StageSpec spec = VolumeStages[si];
                    float pBase = 0.70f + 0.25f * (si / (float)VolumeStages.Length);
                    float pSpan = 0.25f / VolumeStages.Length;

                    bool readOk = false;
                    bool cancelled = false;
                    foreach (object _ in ReadbackDensityVolumeAsync(
                        stageCaptures[spec.SlotIndex]?.rt, spec.Label + " 読み戻し中",
                        pBase, pSpan, tickWatch,
                        (ok, data, wasCancelled) =>
                        {
                            readOk = ok;
                            currentVolume = data;
                            cancelled = wasCancelled;
                        },
                        reportProgress))
                    {
                        yield return null;
                    }
                    stageCaptures[spec.SlotIndex]?.Release();
                    stageCaptures[spec.SlotIndex] = null;
                    if (cancelled)
                    {
                        Debug.Log($"[{Tag}] 計測を中断しました。");
                        yield break;
                    }

                    StageStats stats = readOk && float.IsFinite(voxelMm)
                        ? AnalyzeVolumeStage(spec, currentVolume, grid, threshold, directions, radii)
                        : StageStats.Empty(spec, readOk);

                    if (currentVolume.IsCreated) currentVolume.Dispose();
                    currentVolume = default;

                    allStats.Add(stats);
                    Debug.Log(FormatStageProgressLine(stats, voxelMm));

                    yield return null;
                    tickWatch.Restart();
                }

                // 4) 段階D（最終描画深度 + GPU 形状/照明法線）
                if (UpdateProgress("段階D（最終描画深度）を集計中", 0.96f, reportProgress))
                {
                    Debug.Log($"[{Tag}] 計測を中断しました。");
                    yield break;
                }
                StageStats stageD = AnalyzeDepthStage(
                    StageDSpec, depthCopy, geomNormalsCopy, lightNormalsCopy, depthSize,
                    voxelMm, directions, radii);
                allStats.Add(stageD);
                Debug.Log(FormatStageProgressLine(stageD, voxelMm));

                var info = new RunContextInfo(
                    particleCount, pressFinalHeight, pressStep, pressBoostSteps,
                    releaseReady, formingOutcome, formedStampActive,
                    voxelMm, threshold, depthSize);
                string summary = FormatSummary(info, allStats);
                Debug.Log(summary);
                onSummary?.Invoke(summary);
            }
            finally
            {
                if (currentVolume.IsCreated) currentVolume.Dispose();
                if (depthCopy.IsCreated) depthCopy.Dispose();
                if (geomNormalsCopy.IsCreated) geomNormalsCopy.Dispose();
                if (lightNormalsCopy.IsCreated) lightNormalsCopy.Dispose();
                if (stageCaptures != null)
                {
                    foreach (RTHandle capture in stageCaptures) capture?.Release();
                }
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
                for (int i = 0; i < VolumeStages.Length; i++)
                {
                    int slot = VolumeStages[i].SlotIndex;
                    captures[slot] = RTHandles.Alloc(descriptor, filterMode: FilterMode.Point,
                        name: $"157 stage {slot}");
                }
                return captures;
            }
            catch
            {
                foreach (RTHandle capture in captures) capture?.Release();
                throw;
            }
        }

        private static IEnumerable<object> ReadbackDensityVolumeAsync(
            RenderTexture volume, string phaseLabel,
            float progressBase, float progressSpan, Stopwatch tickWatch,
            Action<bool, NativeArray<Vector4>, bool> onComplete,
            Func<string, float, bool> reportProgress = null)
        {
            if (volume == null || volume.dimension != TextureDimension.Tex3D)
            {
                onComplete(false, default, false);
                yield break;
            }

            int width = volume.width;
            int height = volume.height;
            int depth = volume.volumeDepth;
            int sliceSize = width * height;
            var result = new NativeArray<Vector4>(sliceSize * depth, Allocator.Persistent);
            bool ownershipTransferred = false;
            try
            {
                int slicesThisTick = 0;
                for (int z = 0; z < depth; z++)
                {
                    var slice = AsyncGPUReadback.Request(volume, 0, 0, width, 0, height, z, 1,
                        GraphicsFormat.R32G32B32A32_SFloat);
                    slice.WaitForCompletion();
                    if (slice.hasError)
                    {
                        onComplete(false, default, false);
                        yield break;
                    }
                    slice.GetData<Vector4>().CopyTo(result.GetSubArray(z * sliceSize, sliceSize));
                    slicesThisTick++;

                    if (slicesThisTick >= ReadbackSlicesPerTick || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(
                            phaseLabel + " " + (z + 1).ToString(CultureInfo.InvariantCulture) + "/" + depth.ToString(CultureInfo.InvariantCulture),
                            progressBase + progressSpan * ((z + 1) / (float)depth),
                            reportProgress))
                        {
                            onComplete(false, default, true);
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        slicesThisTick = 0;
                    }
                }

                ownershipTransferred = true;
                onComplete(true, result, false);
            }
            finally
            {
                if (!ownershipTransferred && result.IsCreated) result.Dispose();
            }
        }

        private static StageStats AnalyzeVolumeStage(
            StageSpec spec, NativeArray<Vector4> volume, Vector4[] grid, float threshold,
            Vector2[] directions, float[] radii)
        {
            if (grid == null || grid.Length < 2 || !float.IsFinite(grid[0].w) || grid[0].w <= 0f
                || !float.IsFinite(threshold) || threshold <= 0f)
                return StageStats.Empty(spec, false);

            float voxel = grid[0].w;
            float heightStep = voxel * 0.25f;
            float bottomY = Mathf.Max(WaxFluidSimulation.DomainMin.y, grid[0].y + voxel);
            float topY = grid[0].y + (Mathf.Min(VolumeHeight, Mathf.RoundToInt(grid[1].y)) - 2f) * voxel;
            if (topY <= bottomY) return StageStats.Empty(spec, false);

            var sampler = new WaxRimCrossSectionMeasurement.CrossingSampler(
                volume, VolumeWidth, VolumeHeight, VolumeDepth, grid, threshold, RadialStepMm, TotalRadialSamples);

            var heights = new float[TotalRadialSamples];
            var usable = new bool[TotalRadialSamples];
            var residuals = new double[TotalRadialSamples];

            var stepDeltaYs = new List<double>(AzimuthCount);
            var stepRadii = new List<double>(AzimuthCount);
            var stepWidthsMm = new List<double>(AzimuthCount);
            var residualRmsList = new List<double>(AzimuthCount);
            var normalDiffsDeg = new List<double>(AzimuthCount);
            var geomNormalYs = new List<double>(AzimuthCount);

            int validAzimuths = 0;
            double globalRawAdjMax = double.NaN;
            double globalMaxDeltaY = double.NegativeInfinity;
            double globalMaxRadius = double.NaN;
            double globalMaxWidthMm = double.NaN;
            double globalMaxGeomY = double.NaN;

            for (int a = 0; a < directions.Length; a++)
            {
                Vector2 dir = directions[a];
                for (int k = 0; k < TotalRadialSamples; k++)
                    heights[k] = sampler.TopCrossing(dir, radii[k], topY, bottomY, heightStep);

                StepEvent ev = AnalyzeRadialProfile(
                    heights, radii, usable, residuals,
                    out double resRms, out double rawAdjMax);

                if (double.IsFinite(resRms))
                {
                    validAzimuths++;
                    residualRmsList.Add(resRms);
                }
                if (double.IsFinite(rawAdjMax) && (!double.IsFinite(globalRawAdjMax) || rawAdjMax > globalRawAdjMax))
                    globalRawAdjMax = rawAdjMax;

                if (!ev.Valid) continue;

                stepDeltaYs.Add(ev.DeltaY);
                stepRadii.Add(ev.RiserRadius);
                stepWidthsMm.Add(ev.WidthMm);

                // 同位置の形状法線と項目144照明法線（密度場からの解析近似）
                float rStep = (float)ev.RiserRadius;
                float yStep = SampleHeightAtRadius(heights, radii, rStep);
                double geomY = double.NaN;
                if (float.IsFinite(yStep))
                {
                    Vector2 xz = dir * rStep;
                    Vector3 worldPos = new(xz.x, yStep, xz.y);
                    if (TryComputeVolumeNormals(volume, grid, worldPos, out Vector3 nGeom, out Vector3 nLight))
                    {
                        geomY = nGeom.y;
                        double angleDeg = Math.Acos(Math.Max(-1d, Math.Min(1d, (double)Vector3.Dot(nGeom, nLight))))
                            * (180d / Math.PI);
                        if (double.IsFinite(angleDeg))
                        {
                            normalDiffsDeg.Add(angleDeg);
                            geomNormalYs.Add(geomY);
                        }
                    }
                }

                if (ev.DeltaY > globalMaxDeltaY)
                {
                    globalMaxDeltaY = ev.DeltaY;
                    globalMaxRadius = ev.RiserRadius;
                    globalMaxWidthMm = ev.WidthMm;
                    globalMaxGeomY = geomY;
                }
            }

            return BuildStageStats(
                spec, true, validAzimuths,
                stepDeltaYs, stepRadii, stepWidthsMm, residualRmsList,
                globalRawAdjMax, globalMaxDeltaY, globalMaxRadius, globalMaxWidthMm, globalMaxGeomY,
                normalDiffsDeg, geomNormalYs);
        }

        private static StageStats AnalyzeDepthStage(
            StageSpec spec, NativeArray<Vector2> depth,
            NativeArray<Vector4> geomNormals, NativeArray<Vector4> lightNormals,
            int size, float voxelMm, Vector2[] directions, float[] radii)
        {
            if (!depth.IsCreated || size <= 0 || depth.Length != size * size)
                return StageStats.Empty(spec, false);

            bool hasGpuNormals = geomNormals.IsCreated && lightNormals.IsCreated
                && geomNormals.Length == size * size && lightNormals.Length == size * size;

            var heights = new float[TotalRadialSamples];
            var usable = new bool[TotalRadialSamples];
            var residuals = new double[TotalRadialSamples];

            var stepDeltaYs = new List<double>(AzimuthCount);
            var stepRadii = new List<double>(AzimuthCount);
            var stepWidthsMm = new List<double>(AzimuthCount);
            var residualRmsList = new List<double>(AzimuthCount);
            var normalDiffsDeg = new List<double>(AzimuthCount);
            var geomNormalYs = new List<double>(AzimuthCount);

            int validAzimuths = 0;
            double globalRawAdjMax = double.NaN;
            double globalMaxDeltaY = double.NegativeInfinity;
            double globalMaxRadius = double.NaN;
            double globalMaxWidthMm = double.NaN;
            double globalMaxGeomY = double.NaN;

            float pixel = 2f * ViewHalfHeight / size;
            float center = 0.5f * size - 0.5f;

            for (int a = 0; a < directions.Length; a++)
            {
                Vector2 dir = directions[a];
                for (int k = 0; k < TotalRadialSamples; k++)
                    heights[k] = DepthHeightAt(depth, size, pixel, center, dir, radii[k]);

                StepEvent ev = AnalyzeRadialProfile(
                    heights, radii, usable, residuals,
                    out double resRms, out double rawAdjMax);

                if (double.IsFinite(resRms))
                {
                    validAzimuths++;
                    residualRmsList.Add(resRms);
                }
                if (double.IsFinite(rawAdjMax) && (!double.IsFinite(globalRawAdjMax) || rawAdjMax > globalRawAdjMax))
                    globalRawAdjMax = rawAdjMax;

                if (!ev.Valid) continue;

                stepDeltaYs.Add(ev.DeltaY);
                stepRadii.Add(ev.RiserRadius);
                stepWidthsMm.Add(ev.WidthMm);

                double geomY = double.NaN;
                if (hasGpuNormals)
                {
                    Vector2 texel = dir * ((float)ev.RiserRadius / pixel) + new Vector2(center, center);
                    if (TrySampleDecodedNormal(geomNormals, size, texel, out Vector3 nGeom)
                        && TrySampleDecodedNormal(lightNormals, size, texel, out Vector3 nLight))
                    {
                        geomY = nGeom.y;
                        double angleDeg = Math.Acos(Math.Max(-1d, Math.Min(1d, (double)Vector3.Dot(nGeom, nLight))))
                            * (180d / Math.PI);
                        if (double.IsFinite(angleDeg))
                        {
                            normalDiffsDeg.Add(angleDeg);
                            geomNormalYs.Add(geomY);
                        }
                    }
                }

                if (ev.DeltaY > globalMaxDeltaY)
                {
                    globalMaxDeltaY = ev.DeltaY;
                    globalMaxRadius = ev.RiserRadius;
                    globalMaxWidthMm = ev.WidthMm;
                    globalMaxGeomY = geomY;
                }
            }

            return BuildStageStats(
                spec, true, validAzimuths,
                stepDeltaYs, stepRadii, stepWidthsMm, residualRmsList,
                globalRawAdjMax, globalMaxDeltaY, globalMaxRadius, globalMaxWidthMm, globalMaxGeomY,
                normalDiffsDeg, geomNormalYs);
        }

        private static StageStats BuildStageStats(
            StageSpec spec, bool dataOk, int validAzimuths,
            List<double> stepDeltaYs, List<double> stepRadii, List<double> stepWidthsMm,
            List<double> residualRmsList,
            double globalRawAdjMax, double globalMaxDeltaY, double globalMaxRadius,
            double globalMaxWidthMm, double globalMaxGeomY,
            List<double> normalDiffsDeg, List<double> geomNormalYs)
        {
            double stepDeltaYMed = double.NaN;
            double stepRadiusAtMed = double.NaN;
            if (stepDeltaYs.Count > 0)
            {
                var order = new int[stepDeltaYs.Count];
                for (int i = 0; i < order.Length; i++) order[i] = i;
                Array.Sort(order, (i, j) => stepDeltaYs[i].CompareTo(stepDeltaYs[j]));
                int mid = order.Length / 2;
                if ((order.Length & 1) == 1)
                {
                    stepDeltaYMed = stepDeltaYs[order[mid]];
                    stepRadiusAtMed = stepRadii[order[mid]];
                }
                else
                {
                    stepDeltaYMed = 0.5d * (stepDeltaYs[order[mid - 1]] + stepDeltaYs[order[mid]]);
                    stepRadiusAtMed = 0.5d * (stepRadii[order[mid - 1]] + stepRadii[order[mid]]);
                }
            }

            return new StageStats(
                spec,
                dataOk,
                validAzimuths,
                stepDeltaYs.Count,
                stepDeltaYMed,
                stepDeltaYs.Count > 0 ? globalMaxDeltaY : double.NaN,
                stepRadiusAtMed,
                MedianOf(stepRadii),
                stepDeltaYs.Count > 0 ? globalMaxRadius : double.NaN,
                MedianOf(stepWidthsMm),
                stepDeltaYs.Count > 0 ? globalMaxWidthMm : double.NaN,
                MedianOf(residualRmsList),
                globalRawAdjMax,
                normalDiffsDeg.Count,
                MedianOf(normalDiffsDeg),
                MaxOf(normalDiffsDeg),
                MedianOf(geomNormalYs),
                globalMaxGeomY);
        }

        // WaxRimTipMeasurement.HeightAt と同一の双線形補間（4隅の有効性を要求）
        private static float DepthHeightAt(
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

        private static bool TrySampleDecodedNormal(
            NativeArray<Vector4> pixels, int size, Vector2 texel, out Vector3 normal)
        {
            int x = Mathf.RoundToInt(texel.x);
            int y = Mathf.RoundToInt(texel.y);
            if (x < 0 || y < 0 || x >= size || y >= size)
            {
                normal = default;
                return false;
            }
            Vector4 p = pixels[y * size + x];
            if (p.w <= 0.5f || !float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z))
            {
                normal = default;
                return false;
            }
            Vector3 n = new(p.x * 2f - 1f, p.y * 2f - 1f, p.z * 2f - 1f);
            float sqr = n.sqrMagnitude;
            if (!float.IsFinite(sqr) || sqr <= 1e-6f)
            {
                normal = default;
                return false;
            }
            normal = n / Mathf.Sqrt(sqr);
            return true;
        }

        private static float SampleHeightAtRadius(float[] heights, float[] radii, float r)
        {
            if (!float.IsFinite(r)) return float.NaN;
            if (r <= radii[0]) return heights[0];
            int last = radii.Length - 1;
            if (r >= radii[last]) return heights[last];
            float pos = (r - radii[0]) / RadialStepMm;
            int idx = Mathf.Clamp(Mathf.FloorToInt(pos), 0, last - 1);
            float h0 = heights[idx];
            float h1 = heights[idx + 1];
            if (!float.IsFinite(h0) || !float.IsFinite(h1)) return float.NaN;
            return Mathf.Lerp(h0, h1, pos - idx);
        }

        // WaxDensityRaymarch.shader の ReadField + 項目144 照明法線（肩帯域平滑化）を CPU 再現
        private static bool TryComputeVolumeNormals(
            NativeArray<Vector4> volume, Vector4[] grid, Vector3 worldPos,
            out Vector3 nGeom, out Vector3 nLight)
        {
            float voxel = grid[0].w;
            Vector3 size = new(grid[1].x, grid[1].y, grid[1].z);
            Vector3 pos = (worldPos - new Vector3(grid[0].x, grid[0].y, grid[0].z)) / voxel;

            Vector3 outward = ComputeGradientOutward(volume, pos, size, 1.0f);
            float sqr = outward.sqrMagnitude;
            if (!float.IsFinite(sqr) || sqr <= 1e-8f)
            {
                nGeom = default;
                nLight = default;
                return false;
            }
            nGeom = outward / Mathf.Sqrt(sqr);
            nLight = nGeom;

            float shoulderBand = SmoothStep(ShoulderSideLo, ShoulderSideHi, nGeom.y)
                * (1f - SmoothStep(ShoulderTopLo, ShoulderTopHi, nGeom.y));
            float shoulderWeight = Mathf.Clamp01(ShoulderNormalSmoothing) * shoulderBand;
            if (shoulderWeight > 0f)
            {
                Vector3 wideOutward = ComputeGradientOutward(volume, pos, size, Mathf.Max(1f, ShoulderNormalStepVoxels));
                float wideSqr = wideOutward.sqrMagnitude;
                if (float.IsFinite(wideSqr) && wideSqr > 1e-8f)
                {
                    Vector3 wideNormal = wideOutward / Mathf.Sqrt(wideSqr);
                    float align = SmoothStep(0f, 0.25f, Vector3.Dot(wideNormal, nGeom));
                    Vector3 blended = Vector3.Lerp(nGeom, wideNormal, shoulderWeight * align);
                    float blendedSqr = blended.sqrMagnitude;
                    if (float.IsFinite(blendedSqr) && blendedSqr > 1e-8f)
                        nLight = blended / Mathf.Sqrt(blendedSqr);
                }
            }
            return true;
        }

        private static Vector3 ComputeGradientOutward(
            NativeArray<Vector4> volume, Vector3 pos, Vector3 size, float stepVoxels)
        {
            float dx = ReadFieldClamped(volume, pos + new Vector3(-stepVoxels, 0f, 0f), size)
                     - ReadFieldClamped(volume, pos + new Vector3(stepVoxels, 0f, 0f), size);
            float dy = ReadFieldClamped(volume, pos + new Vector3(0f, -stepVoxels, 0f), size)
                     - ReadFieldClamped(volume, pos + new Vector3(0f, stepVoxels, 0f), size);
            float dz = ReadFieldClamped(volume, pos + new Vector3(0f, 0f, -stepVoxels), size)
                     - ReadFieldClamped(volume, pos + new Vector3(0f, 0f, stepVoxels), size);
            return new Vector3(dx, dy, dz);
        }

        // WaxDensityRaymarch.shader の ReadField と同等のクランプ付き三線形補間
        private static float ReadFieldClamped(NativeArray<Vector4> volume, Vector3 pos, Vector3 size)
        {
            float maxX = Mathf.Min(VolumeWidth, size.x) - 0.5f;
            float maxY = Mathf.Min(VolumeHeight, size.y) - 0.5f;
            float maxZ = Mathf.Min(VolumeDepth, size.z) - 0.5f;
            float cx = Mathf.Clamp(pos.x, 0.5f, maxX) - 0.5f;
            float cy = Mathf.Clamp(pos.y, 0.5f, maxY) - 0.5f;
            float cz = Mathf.Clamp(pos.z, 0.5f, maxZ) - 0.5f;
            int ix = Mathf.Clamp(Mathf.FloorToInt(cx), 0, VolumeWidth - 2);
            int iy = Mathf.Clamp(Mathf.FloorToInt(cy), 0, VolumeHeight - 2);
            int iz = Mathf.Clamp(Mathf.FloorToInt(cz), 0, VolumeDepth - 2);
            float fx = Mathf.Clamp01(cx - ix);
            float fy = Mathf.Clamp01(cy - iy);
            float fz = Mathf.Clamp01(cz - iz);

            int index = (iz * VolumeHeight + iy) * VolumeWidth + ix;
            int nextZ = VolumeHeight * VolumeWidth;
            float lower = Mathf.Lerp(
                Mathf.Lerp(volume[index].x, volume[index + 1].x, fx),
                Mathf.Lerp(volume[index + VolumeWidth].x, volume[index + VolumeWidth + 1].x, fx), fy);
            float upper = Mathf.Lerp(
                Mathf.Lerp(volume[index + nextZ].x, volume[index + nextZ + 1].x, fx),
                Mathf.Lerp(volume[index + nextZ + VolumeWidth].x, volume[index + nextZ + VolumeWidth + 1].x, fx), fy);
            return Mathf.Lerp(lower, upper, fz);
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float denom = Mathf.Max(1e-4f, edge1 - edge0);
            float t = Mathf.Clamp01((x - edge0) / denom);
            return t * t * (3f - 2f * t);
        }

        // 1方位の放射断面から局所2次トレンド残差を求め、極値間の最大単調段差イベントを抽出する
        private static StepEvent AnalyzeRadialProfile(
            float[] heights, float[] radii, bool[] usable, double[] residuals,
            out double residualRms, out double rawAdjMax)
        {
            int n = heights.Length;
            for (int k = 0; k < n; k++)
            {
                bool prevOk = k > 0 && float.IsFinite(heights[k - 1]);
                bool currOk = float.IsFinite(heights[k]);
                bool nextOk = k + 1 < n && float.IsFinite(heights[k + 1]);
                usable[k] = prevOk && currOk && nextOk;
                residuals[k] = double.NaN;
            }

            rawAdjMax = double.NaN;
            for (int k = EvalStart; k < EvalEnd; k++)
            {
                if (!usable[k] || !usable[k + 1]) continue;
                double d = Math.Abs((double)heights[k + 1] - heights[k]);
                if (!double.IsFinite(rawAdjMax) || d > rawAdjMax) rawAdjMax = d;
            }

            double sqSum = 0d;
            int resCount = 0;
            for (int k = EvalStart; k <= EvalEnd; k++)
            {
                if (!usable[k]) continue;
                if (TryFitLocalQuadratic(heights, radii, usable, k, out double trend))
                {
                    double e = heights[k] - trend;
                    residuals[k] = e;
                    sqSum += e * e;
                    resCount++;
                }
            }
            residualRms = resCount > 0 ? Math.Sqrt(sqSum / resCount) : double.NaN;

            // 評価区間内の連続有効区間ごとに、残差の極値間の単調区間を抽出して最大 Δy を採用
            StepEvent best = default;
            int idx = EvalStart;
            while (idx <= EvalEnd)
            {
                while (idx <= EvalEnd && !double.IsFinite(residuals[idx])) idx++;
                int segStart = idx;
                while (idx <= EvalEnd && double.IsFinite(residuals[idx])) idx++;
                int segEnd = idx - 1;
                if (segEnd - segStart < 1) continue;

                var extrema = new List<int> { segStart };
                int prevSign = 0;
                for (int i = segStart; i < segEnd; i++)
                {
                    double diff = residuals[i + 1] - residuals[i];
                    int sign = diff > 1e-9d ? 1 : diff < -1e-9d ? -1 : 0;
                    if (sign == 0) continue;
                    if (prevSign != 0 && sign != prevSign)
                    {
                        if (extrema[extrema.Count - 1] != i) extrema.Add(i);
                    }
                    prevSign = sign;
                }
                if (extrema[extrema.Count - 1] != segEnd) extrema.Add(segEnd);

                for (int eIdx = 0; eIdx + 1 < extrema.Count; eIdx++)
                {
                    int a = extrema[eIdx];
                    int b = extrema[eIdx + 1];
                    double dy = Math.Abs(residuals[b] - residuals[a]);
                    if (dy <= 0d) continue;

                    double weightedR = 0d;
                    double weightSum = 0d;
                    for (int i = a; i < b; i++)
                    {
                        double w = Math.Abs(residuals[i + 1] - residuals[i]);
                        weightedR += 0.5d * (radii[i] + radii[i + 1]) * w;
                        weightSum += w;
                    }
                    double riserR = weightSum > 1e-12d
                        ? weightedR / weightSum
                        : 0.5d * (radii[a] + radii[b]);
                    double widthMm = radii[b] - radii[a];

                    if (!best.Valid || dy > best.DeltaY)
                        best = new StepEvent(true, dy, riserR, widthMm);
                }
            }

            return best;
        }

        // u = r[j] - r[center] で c0 + c1*u + c2*u^2 を最小二乗適合し、c0 を返す（特異時は1次回帰）
        private static bool TryFitLocalQuadratic(
            float[] heights, float[] radii, bool[] usable, int center, out double c0)
        {
            c0 = double.NaN;
            // center を含む連続有効区間を求める
            int left = center;
            while (left > 0 && usable[left - 1]) left--;
            int right = center;
            while (right + 1 < usable.Length && usable[right + 1]) right++;

            int winStart = center - TrendHalfWindow;
            int winEnd = center + TrendHalfWindow;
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

            int count = winEnd - winStart + 1;
            if (count < MinTrendSamples) return false;

            double r0 = radii[center];
            double s0 = 0d, s1 = 0d, s2 = 0d, s3 = 0d, s4 = 0d;
            double b0 = 0d, b1 = 0d, b2 = 0d;
            for (int j = winStart; j <= winEnd; j++)
            {
                double u = radii[j] - r0;
                double u2 = u * u;
                double y = heights[j];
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

            // 特異時は 1 次回帰へフォールバック
            double det = s0 * s2 - s1 * s1;
            if (Math.Abs(det) <= 1e-12d) return false;
            c0 = (b0 * s2 - b1 * s1) / det;
            return double.IsFinite(c0);
        }

        // 部分ピボット付きガウス消去で 3x3 連立方程式を解き、x0 のみ返す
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

        private static string FormatStageProgressLine(StageStats s, float voxelMm)
        {
            double widthVox = ToVoxels(s.StepWidthMmMedian, voxelMm);
            return "[157 段階] " + s.Spec.Label
                + " 有効方位=" + s.ValidAzimuths.ToString(CultureInfo.InvariantCulture) + "/" + AzimuthCount.ToString(CultureInfo.InvariantCulture)
                + " 最大段差Δy(中央値/最大)=" + F(s.StepDeltaYMedian) + "/" + F(s.StepDeltaYMax) + "mm"
                + " 半径r(中央値/最大時)=" + F(s.StepRadiusMedian, "F2") + "/" + F(s.StepRadiusAtMax, "F2") + "mm"
                + " 幅=" + F(s.StepWidthMmMedian) + "mm(" + F(widthVox, "F2") + "vox)"
                + " 残差RMS=" + F(s.ResidualRmsMedian) + "mm"
                + " 法線差(中央値/最大)=" + F(s.NormalDiffDegMedian, "F2") + "/" + F(s.NormalDiffDegMax, "F2") + "°"
                + " nGeom.y=" + F(s.GeomNormalYMedian, "F2");
        }

        private static string FormatSummary(RunContextInfo info, List<StageStats> stats)
        {
            var sb = new StringBuilder(3072);
            string voxelLabel = float.IsFinite(info.VoxelMm) ? F(info.VoxelMm, "F3") + "mm" : "NA";
            sb.AppendLine("[157 まとめ] ふち段差の初出段階（B-5条件3相当: "
                + Beads.ToString(CultureInfo.InvariantCulture) + "粒/待" + F(WaitSeconds, "F0") + "s"
                + " Fine0.50mm/Tenacious/押印1.8mm/実gap=" + F(info.ActualGapMm, "F2") + "mm"
                + " 粒子数=" + info.ParticleCount.ToString(CultureInfo.InvariantCulture)
                + " 押印step=" + info.PressSteps.ToString(CultureInfo.InvariantCulture)
                + "(boost=" + info.PressBoostSteps.ToString(CultureInfo.InvariantCulture) + ")"
                + " 成形=" + info.FormingOutcome
                + "(Stamp=" + (info.FormedStampActive ? "Y" : "N") + ")"
                + " 離型可=" + (info.ReleaseReady ? "Y" : "N") + "）");
            sb.AppendLine("条件: 半径" + F(RadialEvalMinMm, "F2") + "〜" + F(RadialEvalMaxMm, "F2") + "mm 刻み"
                + F(RadialStepMm, "F2") + "mm(" + (EvalEnd - EvalStart + 1).ToString(CultureInfo.InvariantCulture) + "点) "
                + AzimuthCount.ToString(CultureInfo.InvariantCulture) + "方位 実voxel=" + voxelLabel
                + "（基準" + F(NominalVoxelMm, "F3") + "mm） threshold=" + F(info.Threshold, "F3")
                + " 深度解像度=" + info.DepthSize.ToString(CultureInfo.InvariantCulture)
                + " 窓=±" + F(TrendHalfWindow * RadialStepMm, "F2") + "mm(2次トレンド残差)");
            sb.AppendLine("境界対応: A=slot0(生成直後) / B=slot1(ぼかし後) / B2=slot2(研磨後) / B3=slot3(ワープ後) / C=slot4(肩成形・成形後) / C2=slot6(気泡掘削後) / D=Pass1深度+Pass0 GPU法線（slot5はパス無し）");
            sb.AppendLine("段階 | 有効 | Δy中央値(mm) | Δy最大(mm) | r中央値(mm) | r最大時(mm) | 幅中央値(mm/vox) | 幅最大時(vox) | 残差RMS(mm) | 生隣接Δy最大 | 法線差中央値/最大(°) | nGeom.y中央値/最大時");

            for (int i = 0; i < stats.Count; i++)
            {
                StageStats s = stats[i];
                double widthVoxMed = ToVoxels(s.StepWidthMmMedian, info.VoxelMm);
                double widthVoxMax = ToVoxels(s.StepWidthMmAtMax, info.VoxelMm);
                sb.AppendLine(
                    s.Spec.Label
                    + " | " + s.StepAzimuths.ToString(CultureInfo.InvariantCulture) + "/" + AzimuthCount.ToString(CultureInfo.InvariantCulture)
                    + " | " + F(s.StepDeltaYMedian)
                    + " | " + F(s.StepDeltaYMax)
                    + " | " + F(s.StepRadiusMedian, "F2")
                    + " | " + F(s.StepRadiusAtMax, "F2")
                    + " | " + F(s.StepWidthMmMedian) + "/" + F(widthVoxMed, "F2")
                    + " | " + F(widthVoxMax, "F2")
                    + " | " + F(s.ResidualRmsMedian)
                    + " | " + F(s.RawAdjDeltaYMax)
                    + " | " + F(s.NormalDiffDegMedian, "F2") + "/" + F(s.NormalDiffDegMax, "F2")
                    + " | " + F(s.GeomNormalYMedian, "F2") + "/" + F(s.GeomNormalYAtMax, "F2"));
            }

            // 「帯が初出する段階」の判定材料
            StageStats sA = FindStage(stats, "A");
            StageStats sB = FindStage(stats, "B");
            StageStats sB2 = FindStage(stats, "B2");
            StageStats sB3 = FindStage(stats, "B3");
            StageStats sC = FindStage(stats, "C");
            StageStats sC2 = FindStage(stats, "C2");
            StageStats sD = FindStage(stats, "D");

            sb.AppendLine("判定材料(段間増分 Δ(Δy中央値) / Δ(残差RMS中央値), mm): "
                + PairDelta("A→B", sA, sB) + " | "
                + PairDelta("B→B2", sB, sB2) + " | "
                + PairDelta("B2→B3", sB2, sB3) + " | "
                + PairDelta("B3→C", sB3, sC) + " | "
                + PairDelta("B→C", sB, sC) + " | "
                + PairDelta("C→C2", sC, sC2) + " | "
                + PairDelta("C2→D", sC2, sD) + " | "
                + PairDelta("C→D", sC, sD));

            string mainMaxJump = FindLargestJump(new[] { sA, sB, sC, sD });
            string allMaxJump = FindLargestJump(stats.ToArray());
            string firstMain = FindFirstStageAtOrAbove(new[] { sA, sB, sC, sD }, EmergeThresholdMm);
            string firstAll = FindFirstStageAtOrAbove(stats.ToArray(), EmergeThresholdMm);

            sb.AppendLine("判定材料(最大増分の遷移段): 主要4段=" + mainMaxJump + " / 全7段=" + allMaxJump);
            sb.AppendLine("判定材料(Δy中央値>=" + F(EmergeThresholdMm) + "mmの初出段): 主要4段=" + firstMain + " / 全7段=" + firstAll);

            // 144 切り分けメモ（段階Dの実測に基づく数値サマリ）
            if (double.IsFinite(sD.StepRadiusMedian) && double.IsFinite(sD.GeomNormalYMedian))
            {
                bool insideFormed = sD.StepRadiusMedian < FormedStampRadiusMm;
                bool inShoulderBand = sD.GeomNormalYMedian >= ShoulderSideLo && sD.GeomNormalYMedian <= ShoulderTopHi;
                double dWidthVox = ToVoxels(sD.StepWidthMmMedian, info.VoxelMm);
                double dWidthNomVox = ToVoxels(sD.StepWidthMmMedian, NominalVoxelMm);
                sb.AppendLine("判定材料(144切り分け@段階D): r中央値=" + F(sD.StepRadiusMedian, "F2") + "mm("
                    + (insideFormed ? "成形円内<12.5mm" : "肩外側>=12.5mm")
                    + ") nGeom.y=" + F(sD.GeomNormalYMedian, "F2")
                    + "(" + (inShoulderBand ? "144帯域内" : "144帯域外") + ")"
                    + " 法線差(中央値/最大)=" + F(sD.NormalDiffDegMedian, "F2") + "/" + F(sD.NormalDiffDegMax, "F2") + "°"
                    + " 幅=" + F(dWidthVox, "F2") + "vox(実voxel) / " + F(dWidthNomVox, "F2") + "vox(0.375mm基準)");
            }
            else
            {
                sb.AppendLine("判定材料(144切り分け@段階D): NA（有効な段差位置または法線サンプル不足）");
            }

            return sb.ToString();
        }

        private static StageStats FindStage(List<StageStats> stats, string key)
        {
            for (int i = 0; i < stats.Count; i++)
            {
                if (stats[i].Spec.Key == key) return stats[i];
            }
            return StageStats.Empty(new StageSpec(key, key, -1, "", false), false);
        }

        private static string PairDelta(string label, StageStats from, StageStats to)
        {
            double dy = (double.IsFinite(from.StepDeltaYMedian) && double.IsFinite(to.StepDeltaYMedian))
                ? to.StepDeltaYMedian - from.StepDeltaYMedian : double.NaN;
            double rms = (double.IsFinite(from.ResidualRmsMedian) && double.IsFinite(to.ResidualRmsMedian))
                ? to.ResidualRmsMedian - from.ResidualRmsMedian : double.NaN;
            return label + ":" + SignedF(dy) + "/" + SignedF(rms);
        }

        private static string FindLargestJump(StageStats[] ordered)
        {
            string bestLabel = "NA";
            double bestJump = double.NegativeInfinity;
            for (int i = 0; i + 1 < ordered.Length; i++)
            {
                if (!double.IsFinite(ordered[i].StepDeltaYMedian) || !double.IsFinite(ordered[i + 1].StepDeltaYMedian))
                    continue;
                double jump = ordered[i + 1].StepDeltaYMedian - ordered[i].StepDeltaYMedian;
                if (jump > bestJump)
                {
                    bestJump = jump;
                    bestLabel = ordered[i].Spec.Key + "→" + ordered[i + 1].Spec.Key + "(" + SignedF(jump) + "mm)";
                }
            }
            return bestLabel;
        }

        private static string FindFirstStageAtOrAbove(StageStats[] ordered, double thresholdMm)
        {
            for (int i = 0; i < ordered.Length; i++)
            {
                if (double.IsFinite(ordered[i].StepDeltaYMedian) && ordered[i].StepDeltaYMedian >= thresholdMm)
                    return ordered[i].Spec.Key + "(" + F(ordered[i].StepDeltaYMedian) + "mm)";
            }
            return "該当なし";
        }

        private static double ToVoxels(double mm, float voxelMm) =>
            (double.IsFinite(mm) && float.IsFinite(voxelMm) && voxelMm > 0f) ? mm / voxelMm : double.NaN;

        private static string F(float value, string format = "F3") =>
            float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string F(double value, string format = "F3") =>
            double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string SignedF(double value, string format = "F3") =>
            double.IsFinite(value) ? (value >= 0d ? "+" : "") + value.ToString(format, CultureInfo.InvariantCulture) : "NA";
    }
}
#endif
