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
    // B-5（計測編）：ふちの粗さ・膨らみの条件別計測（計測のみ・挙動変更なし）。
    // Fine 0.50mm で 量 {2, 5, 8}個 × 注ぎ後待ち {0, 5}秒 の計6条件について、
    // 通常の注ぎ→（待ち）→押印 1.8mm→冷却保持→離型の成形済みフィールドを取得し、
    // 1) ふち帯（r 10〜12.5mm）上面の周方向うねり（RMS, Max-Min：最終＋段0）
    // 2) ぷっくり感の半径プロファイル（r帯5区間の上面平均高さ＋上面高さ半減位置 r）
    // 3) 肩 HF RMS（[127] 方式）＋ [120 ガビ計測] 周方向グレイン（相互参照用）
    // を計測して [B-5 計測]（条件ごと1行）と [B-5 まとめ] を出力する。
    // EditorApplication.update の Tick 駆動で1フレームあたりの負荷を分散し、
    // 1条件ごとに GPU リソース（流体・ステージ・描画ターゲット・段キャプチャ）を完結解放する。
    public static class WaxRimConditionChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/B・S・その他/B-5 ふちの粗さ・膨らみ計測";
        private const string MenuCond1 = "シーリングワックス/検証/過去の検証/B・S・その他/B-5 条件1（2粒・待ち0秒）";
        private const string MenuCond2 = "シーリングワックス/検証/過去の検証/B・S・その他/B-5 条件2（2粒・待ち5秒）";
        private const string MenuCond3 = "シーリングワックス/検証/過去の検証/B・S・その他/B-5 条件3（5粒・待ち0秒）";
        private const string MenuCond4 = "シーリングワックス/検証/過去の検証/B・S・その他/B-5 条件4（5粒・待ち5秒）";
        private const string MenuCond5 = "シーリングワックス/検証/過去の検証/B・S・その他/B-5 条件5（8粒・待ち0秒）";
        private const string MenuCond6 = "シーリングワックス/検証/過去の検証/B・S・その他/B-5 条件6（8粒・待ち5秒）";
        private const string Tag = "B-5";

        // Tick 駆動の1フレームあたり CPU 時間予算（項目134b と同じ 50ms 目安）
        private const double TickBudgetMs = 50.0;
        private const int ReadbackSlicesPerTick = 16;

        private static IEnumerator<object> activeRun;

        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float SettleDuration = 1.0f;
        internal const float PourDuration = 4.0f;
        private const float PourMargin = 10f; // 融点 + 10℃（Tenacious = 80℃）
        private const float TargetGap = WaxFluidSimulation.RimPressGap; // 1.8 mm
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight; // 28.0 mm
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed; // 22.0 mm/s
        private const int MaxPressSteps = 4 * 120;
        private const int MaxHoldSteps = WaxHeadReleaseChecks.MaximumWaitSteps;
        private const int HoldPollSteps = WaxHeadReleaseChecks.SweepSampleSteps;
        private const int BubbleSeed = 6202;

        // 描画・密度場設定（8個でも輪郭が収まる視野半径 26mm）
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 26f;
        private const int RenderTargetSize = 1024;
        private const int VolumeWidth = 128;
        private const int VolumeHeight = 96;
        private const int VolumeDepth = 128;
        private const int DensityStageSlotCount = 7;
        private const int Stage0Slot = 0;    // ClearVolume/SplatParticles/NormalizeVolume 直後
        private const int FinalStageSlot = 6; // AddBubbleCarvePass 直後・最終
        internal const int Sections = 512;
        private const int ProfileAzimuthStride = 4; // 512 / 4 = 128方位で半径プロファイル計測

        private const float RimBandInnerMm = 10.0f;
        private const float RimBandOuterMm = 12.5f;

        internal static bool IsRunning => activeRun != null;

        internal readonly struct ConditionSpec
        {
            public readonly int Beads;
            public readonly float WaitSeconds;
            public readonly string Label;

            public ConditionSpec(int beads, float waitSeconds)
            {
                Beads = beads;
                WaitSeconds = waitSeconds;
                Label = beads.ToString(CultureInfo.InvariantCulture) + "個/待"
                    + waitSeconds.ToString("F0", CultureInfo.InvariantCulture) + "s";
            }
        }

        internal static readonly ConditionSpec[] Conditions =
        {
            new ConditionSpec(2, 0f),
            new ConditionSpec(2, 5f),
            new ConditionSpec(5, 0f),
            new ConditionSpec(5, 5f),
            new ConditionSpec(8, 0f),
            new ConditionSpec(8, 5f),
        };

        internal static ConditionSpec Condition3 => Conditions[2];

        private static readonly (float Min, float Max, string Label)[] ProfileBands =
        {
            (0.0f, 5.0f, "0-5"),
            (5.0f, 8.0f, "5-8"),
            (8.0f, 10.0f, "8-10"),
            (10.0f, 11.5f, "10-11.5"),
            (11.5f, 12.5f, "11.5-12.5"),
        };

        internal readonly struct BandUndulationStats
        {
            public readonly int Valid;
            public readonly double Mean;
            public readonly double Rms;
            public readonly double MaxMinusMin;

            public BandUndulationStats(int valid, double mean, double rms, double maxMinusMin)
            {
                Valid = valid;
                Mean = mean;
                Rms = rms;
                MaxMinusMin = maxMinusMin;
            }

            public static BandUndulationStats Empty =>
                new(0, double.NaN, double.NaN, double.NaN);
        }

        internal readonly struct RadialProfileStats
        {
            public readonly double[] BandMeans;
            public readonly double PeakHeight;
            public readonly double HalfHeightRadius;

            public RadialProfileStats(double[] bandMeans, double peakHeight, double halfHeightRadius)
            {
                BandMeans = bandMeans;
                PeakHeight = peakHeight;
                HalfHeightRadius = halfHeightRadius;
            }

            public static RadialProfileStats Empty
            {
                get
                {
                    var means = new double[ProfileBands.Length];
                    for (int i = 0; i < means.Length; i++) means[i] = double.NaN;
                    return new RadialProfileStats(means, double.NaN, double.NaN);
                }
            }
        }

        internal readonly struct ConditionResult
        {
            public readonly ConditionSpec Spec;
            public readonly int ParticleCount;
            public readonly float ActualGapMm;
            public readonly int PressSteps;
            public readonly int PressBoostSteps;
            public readonly bool ReleaseReady;
            public readonly string FormingOutcome;
            public readonly BandUndulationStats FinalRimBand;
            public readonly BandUndulationStats Stage0RimBand;
            public readonly RadialProfileStats Profile;
            public readonly WaxRimMultiHeightMeasurement.ShoulderSummary Shoulder;
            public readonly WaxRimGrainMeasurement.GrainSummary Grain;

            public ConditionResult(
                ConditionSpec spec, int particleCount, float actualGapMm, int pressSteps, int pressBoostSteps,
                bool releaseReady,
                string formingOutcome, BandUndulationStats finalRimBand, BandUndulationStats stage0RimBand,
                RadialProfileStats profile,
                WaxRimMultiHeightMeasurement.ShoulderSummary shoulder,
                WaxRimGrainMeasurement.GrainSummary grain)
            {
                Spec = spec;
                ParticleCount = particleCount;
                ActualGapMm = actualGapMm;
                PressSteps = pressSteps;
                PressBoostSteps = pressBoostSteps;
                ReleaseReady = releaseReady;
                FormingOutcome = formingOutcome;
                FinalRimBand = finalRimBand;
                Stage0RimBand = stage0RimBand;
                Profile = profile;
                Shoulder = shoulder;
                Grain = grain;
            }
        }

        [MenuItem(Menu, true)]
        private static bool CanRunAll() => CanRun();

        [MenuItem(Menu)]
        public static void Run() => StartConditions(Conditions);

        [MenuItem(MenuCond1, true)]
        private static bool CanRunCondition1() => CanRun();

        [MenuItem(MenuCond1)]
        public static void RunCondition1() => StartConditions(new[] { Conditions[0] });

        [MenuItem(MenuCond2, true)]
        private static bool CanRunCondition2() => CanRun();

        [MenuItem(MenuCond2)]
        public static void RunCondition2() => StartConditions(new[] { Conditions[1] });

        [MenuItem(MenuCond3, true)]
        private static bool CanRunCondition3() => CanRun();

        [MenuItem(MenuCond3)]
        public static void RunCondition3() => StartConditions(new[] { Conditions[2] });

        [MenuItem(MenuCond4, true)]
        private static bool CanRunCondition4() => CanRun();

        [MenuItem(MenuCond4)]
        public static void RunCondition4() => StartConditions(new[] { Conditions[3] });

        [MenuItem(MenuCond5, true)]
        private static bool CanRunCondition5() => CanRun();

        [MenuItem(MenuCond5)]
        public static void RunCondition5() => StartConditions(new[] { Conditions[4] });

        [MenuItem(MenuCond6, true)]
        private static bool CanRunCondition6() => CanRun();

        [MenuItem(MenuCond6)]
        public static void RunCondition6() => StartConditions(new[] { Conditions[5] });

        internal readonly struct SingleConditionOverrides
        {
            public readonly string Tag;
            public readonly string Title;
            public readonly Action<WaxFluidSimulation> Apply;
            public readonly Action<WaxFluidSimulation> Restore;
            public readonly Func<float, Vector2> PourOffsetForElapsed;
            public readonly Action<WaxFluidSimulation, bool> OnBeforePressStep;
            public readonly Action<WaxFluidSimulation> OnAfterPress;

            public SingleConditionOverrides(
                string tag = null,
                string title = null,
                Action<WaxFluidSimulation> apply = null,
                Action<WaxFluidSimulation> restore = null,
                Func<float, Vector2> pourOffsetForElapsed = null,
                Action<WaxFluidSimulation, bool> onBeforePressStep = null,
                Action<WaxFluidSimulation> onAfterPress = null)
            {
                Tag = tag;
                Title = title;
                Apply = apply;
                Restore = restore;
                PourOffsetForElapsed = pourOffsetForElapsed;
                OnBeforePressStep = onBeforePressStep;
                OnAfterPress = onAfterPress;
            }
        }

        private static bool CanRun() => activeRun == null && !WaxRimSweepChecks.IsRunning && !EditorApplication.isPlayingOrWillChangePlaymode;

        private static void StartConditions(ConditionSpec[] specs)
        {
            if (!CanRun()) return;
            Require(!EditorApplication.isPlayingOrWillChangePlaymode,
                $"[{Tag}] Play 停止中に実行してください。");
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                $"[{Tag}] Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            string targetLabel = specs.Length == 1
                ? specs[0].Label
                : "全" + specs.Length.ToString(CultureInfo.InvariantCulture) + "条件";
            Debug.Log($"[{Tag}] 計測開始: {targetLabel}（Tick駆動・予算{F((float)TickBudgetMs, "F0")}ms/update）");

            activeRun = RunConditions(specs, shader, lit).GetEnumerator();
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

        private static bool UpdateProgress(string title, string info, float progress)
        {
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar(title, info, Mathf.Clamp01(progress));
        }

        private static IEnumerable<object> RunConditions(ConditionSpec[] specs, ComputeShader shader, Shader lit)
        {
            var tickWatch = Stopwatch.StartNew();
            var directions = new Vector2[Sections];
            for (int i = 0; i < Sections; i++)
            {
                float rad = 2f * Mathf.PI * i / Sections;
                directions[i] = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            }

            var results = new List<ConditionResult>(specs.Length);
            for (int c = 0; c < specs.Length; c++)
            {
                ConditionSpec spec = specs[c];
                ConditionResult? result = null;
                foreach (object _ in RunSingleCondition(
                    c, specs.Length, spec, shader, lit, directions, tickWatch, r => result = r))
                {
                    yield return null;
                }

                if (!result.HasValue) yield break;

                results.Add(result.Value);
                Debug.Log(FormatConditionLine(result.Value));

                // 条件単位の GPU 解放・キュー消化のため1フレーム譲る
                yield return null;
                tickWatch.Restart();
            }

            Debug.Log(FormatSummaryTable(results));
        }

        internal static IEnumerable<object> RunSingleCondition(
            int index, int total, ConditionSpec spec,
            ComputeShader shader, Shader lit, Vector2[] directions,
            Stopwatch tickWatch, Action<ConditionResult> onComplete,
            SingleConditionOverrides overrides = default)
        {
            float progressBase = index / (float)total;
            float progressSpan = 1f / total;
            string logTag = string.IsNullOrEmpty(overrides.Tag) ? Tag : overrides.Tag;
            string title = string.IsNullOrEmpty(overrides.Title)
                ? $"B-5 ふちの粗さ・膨らみ計測 ({index + 1}/{total}: {spec.Label})"
                : overrides.Title;

            ComputeShader solver = null;
            WaxStampHead generatedHead = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;
            GameObject host = null;
            RenderTexture target = null;
            RTHandle[] stageCaptures = null;
            WaxDensityFieldRenderer density = null;
            NativeArray<Vector2> depthCopy = default;
            NativeArray<Vector4> stage0Volume = default;
            NativeArray<Vector4> finalVolume = default;
            bool overridesApplied = false;
            bool overridesRestored = false;

            try
            {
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

                if (overrides.Apply != null)
                {
                    overrides.Apply(fluid);
                    overridesApplied = true;
                }

                float melt = WaxThermalModel.MeltingTemperature(kind);
                float pourTemperature = melt + PourMargin;
                float spoonTemperature = Mathf.Min(fluid.TemperatureLimit, pourTemperature
                    + (pourTemperature - WaxThermalModel.AmbientTemperature)
                    * (WaxThermalModel.LegacyAirExchange / WaxThermalModel.SpoonExchange));
                fluid.SetSpoonTemperature(spoonTemperature);

                var batch = new WaxBeadMelting(fluid.PortionsPerBead);
                var paletteIndices = new int[spec.Beads];
                for (int i = 0; i < spec.Beads; i++)
                    paletteIndices[i] = WaxParticleColor.DefaultBeadPaletteIndex(i % WaxBeadMelting.BeadsPerBatch);
                Require(batch.AddBatch(paletteIndices: paletteIndices),
                    $"[{logTag}] ビーズバッチを準備できません ({spec.Label})。");
                for (int bead = 0; bead < spec.Beads; bead++)
                    Require(stage.Emit(bead, 0, fluid.PortionsPerBead, pourTemperature, batch),
                        $"[{logTag}] 計測用のビーズを準備できません ({spec.Label}, {bead + 1}/{spec.Beads})。");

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
                        if (UpdateProgress(title,
                            "安定待ち中 " + (i + 1).ToString(CultureInfo.InvariantCulture) + "/" + settleSteps.ToString(CultureInfo.InvariantCulture),
                            progressBase + progressSpan * 0.05f * ((i + 1) / (float)settleSteps)))
                        {
                            Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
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
                    Vector2 offsetXZ = overrides.PourOffsetForElapsed != null
                        ? overrides.PourOffsetForElapsed(elapsed)
                        : WaxFluidSimulation.ComputePourScanOffset(angle, elapsed, fluid.PourScanEnabled);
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
                        if (UpdateProgress(title,
                            "注ぎ中 t=" + F(elapsed, "F1") + "s / " + F(PourDuration, "F1") + "s",
                            progressBase + progressSpan * (0.05f + 0.20f * (step / (float)pourSteps))))
                        {
                            Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                Require(fluid.CapturePouredWax(), $"[{logTag}] 注ぎ後の蝋が流出しません ({spec.Label})。");
                fluid.Reset();
                fluid.SetSpoonPose(0f, 0f, 0f);

                yield return null;
                tickWatch.Restart();

                // 押印前待ち（0s / 5s）
                int waitSteps = Mathf.RoundToInt(spec.WaitSeconds / Dt);
                stepsThisTick = 0;
                for (int step = 1; step <= waitSteps; step++)
                {
                    fluid.Step(false, RaisedHeight, 0f, 0f, false);
                    stepsThisTick++;

                    if (stepsThisTick >= maxAsyncSteps || tickWatch.Elapsed.TotalMilliseconds >= TickBudgetMs)
                    {
                        if (UpdateProgress(title,
                            "押印前待ち " + F(step * Dt, "F1") + "s / " + F(spec.WaitSeconds, "F1") + "s",
                            progressBase + progressSpan * (0.25f + 0.15f * (step / (float)waitSteps))))
                        {
                            Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                if (waitSteps > 0)
                {
                    yield return null;
                    tickWatch.Restart();
                }

                // 押印降下（目標ギャップ 1.8mm）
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
                    bool inPressWindow = pressStep > 0
                        && candidate < height
                        && (candidate - WaxFluidSimulation.DomainMin.y) <= WaxFluidSimulation.PressWindowGapThresholdMm;
                    overrides.OnBeforePressStep?.Invoke(fluid, inPressWindow);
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
                        if (UpdateProgress(title,
                            "押印降下中 gap=" + F(height, "F2") + "mm",
                            progressBase + progressSpan * (0.40f + 0.15f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap)))))
                        {
                            Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                overrides.OnAfterPress?.Invoke(fluid);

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
                        if (UpdateProgress(title,
                            "冷却保持中 " + F(holdSteps * Dt, "F1") + "s 固化率=" + F(fluid.SolidFraction * 100f, "F1") + "%",
                            progressBase + progressSpan * (0.55f + 0.25f * Mathf.Clamp01(
                                fluid.SolidFraction / Mathf.Max(1e-4f, fluid.HeadReleaseSolidFraction)))))
                        {
                            Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                    }
                }
                bool releaseReady = fluid.CanReleaseHead;
                if (!releaseReady)
                {
                    Debug.LogWarning($"[{logTag}] {spec.Label} 離型条件未到達のまま離型へ進みます: "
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
                        if (UpdateProgress(title,
                            "ヘッド離型上昇中 height=" + F(height, "F1") + "mm",
                            progressBase + progressSpan * 0.85f))
                        {
                            Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
                            yield break;
                        }
                        yield return null;
                        tickWatch.Restart();
                        stepsThisTick = 0;
                    }
                }

                yield return null;
                tickWatch.Restart();

                // 成形済みフィールドを描画し、項目133 の段キャプチャ（段0・最終）を取得する
                host = new GameObject($"{logTag} 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
                target = new RenderTexture(RenderTargetSize, RenderTargetSize, 24, RenderTextureFormat.ARGB32);
                var camera = host.GetComponent<Camera>();
                var request = WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{logTag}] URP の描画リクエストに対応していません。");

                stageCaptures = CreateStageCaptures();
                density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();
                density.EnableGridCapture();
                density.SetPressedSurface(pressFinalHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);

                density.SetDensityStageCaptures(stageCaptures);
                NativeArray<Vector2> depthTemp = WaxImprintChecks.ReadImprintDepth(camera, request, density, logTag, out int depthSize);
                depthCopy = new NativeArray<Vector2>(depthTemp.Length, Allocator.Persistent);
                depthTemp.CopyTo(depthCopy);
                density.SetDensityStageCaptures(null);

                Vector4[] grid = density.CapturedGridData;
                float threshold = density.DensityThreshold;
                int particleCount = fluid.Count;
                string formingOutcome = fluid.PatternFormingOutcome.ToString();

                // 描画・流体側の GPU リソースは3D読み戻し前に先に解放し、ピーク VRAM を抑える
                density.Dispose();
                density = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                target = null;
                UnityEngine.Object.DestroyImmediate(host);
                host = null;
                stage.Dispose();
                stage = null;
                if (overridesApplied && !overridesRestored && fluid != null)
                {
                    overridesRestored = true;
                    overrides.Restore?.Invoke(fluid);
                }
                fluid.Dispose();
                fluid = null;
                WaxStampHead.DestroyGenerated(generatedHead);
                generatedHead = null;
                UnityEngine.Object.DestroyImmediate(solver);
                solver = null;

                yield return null;
                tickWatch.Restart();

                // 段0 3D ボリュームの読み戻し（スライス分割）＋直後解放
                bool stage0Ok = false;
                bool stage0Cancelled = false;
                foreach (object _ in ReadbackDensityVolumeAsync(
                    stageCaptures[Stage0Slot]?.rt, title, "段0ボリューム読み戻し中",
                    progressBase + progressSpan * 0.86f, progressSpan * 0.05f, tickWatch,
                    (ok, data, cancelled) =>
                    {
                        stage0Ok = ok;
                        stage0Volume = data;
                        stage0Cancelled = cancelled;
                    }))
                {
                    yield return null;
                }
                stageCaptures[Stage0Slot]?.Release();
                stageCaptures[Stage0Slot] = null;
                if (stage0Cancelled)
                {
                    Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
                    yield break;
                }

                yield return null;
                tickWatch.Restart();

                // 最終 3D ボリュームの読み戻し（スライス分割）＋直後解放
                bool finalOk = false;
                bool finalCancelled = false;
                foreach (object _ in ReadbackDensityVolumeAsync(
                    stageCaptures[FinalStageSlot]?.rt, title, "最終ボリューム読み戻し中",
                    progressBase + progressSpan * 0.91f, progressSpan * 0.05f, tickWatch,
                    (ok, data, cancelled) =>
                    {
                        finalOk = ok;
                        finalVolume = data;
                        finalCancelled = cancelled;
                    }))
                {
                    yield return null;
                }
                stageCaptures[FinalStageSlot]?.Release();
                stageCaptures[FinalStageSlot] = null;
                if (finalCancelled)
                {
                    Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
                    yield break;
                }

                yield return null;
                tickWatch.Restart();

                if (UpdateProgress(title, "ふち指標を集計中", progressBase + progressSpan * 0.97f))
                {
                    Debug.Log($"[{logTag}] 計測を中断しました（{spec.Label}）。");
                    yield break;
                }

                BandUndulationStats stage0RimBand = stage0Ok
                    ? MeasureRimBandUndulation(stage0Volume, VolumeWidth, VolumeHeight, VolumeDepth, grid, threshold, directions)
                    : BandUndulationStats.Empty;
                BandUndulationStats finalRimBand = finalOk
                    ? MeasureRimBandUndulation(finalVolume, VolumeWidth, VolumeHeight, VolumeDepth, grid, threshold, directions)
                    : BandUndulationStats.Empty;
                RadialProfileStats profile = finalOk
                    ? MeasureRadialProfile(finalVolume, VolumeWidth, VolumeHeight, VolumeDepth, grid, threshold, directions)
                    : RadialProfileStats.Empty;
                WaxRimMultiHeightMeasurement.ShoulderSummary shoulder = finalOk
                    ? WaxRimMultiHeightMeasurement.MeasureShoulderSummary(depthCopy, depthSize, ViewHalfHeight,
                        finalVolume, VolumeWidth, VolumeHeight, VolumeDepth, grid, threshold)
                    : WaxRimMultiHeightMeasurement.ShoulderSummary.Empty;
                WaxRimGrainMeasurement.GrainSummary grain = finalOk
                    ? WaxRimGrainMeasurement.MeasureSummary(depthCopy, depthSize, ViewHalfHeight,
                        finalVolume, VolumeWidth, VolumeHeight, VolumeDepth, grid, threshold)
                    : WaxRimGrainMeasurement.GrainSummary.Empty;

                onComplete(new ConditionResult(
                    spec, particleCount, pressFinalHeight, pressStep, pressBoostSteps, releaseReady,
                    formingOutcome,
                    finalRimBand, stage0RimBand, profile, shoulder, grain));
            }
            finally
            {
                if (stage0Volume.IsCreated) stage0Volume.Dispose();
                if (finalVolume.IsCreated) finalVolume.Dispose();
                if (depthCopy.IsCreated) depthCopy.Dispose();
                if (stageCaptures != null)
                {
                    foreach (RTHandle capture in stageCaptures) capture?.Release();
                }
                density?.Dispose();
                stage?.Dispose();
                if (overridesApplied && !overridesRestored && fluid != null)
                {
                    overridesRestored = true;
                    overrides.Restore?.Invoke(fluid);
                }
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
                captures[Stage0Slot] = RTHandles.Alloc(descriptor, filterMode: FilterMode.Point, name: "B-5 stage 0");
                captures[FinalStageSlot] = RTHandles.Alloc(descriptor, filterMode: FilterMode.Point, name: "B-5 stage final");
                return captures;
            }
            catch
            {
                foreach (RTHandle capture in captures) capture?.Release();
                throw;
            }
        }

        private static IEnumerable<object> ReadbackDensityVolumeAsync(
            RenderTexture volume, string title, string phaseLabel,
            float progressBase, float progressSpan, Stopwatch tickWatch,
            Action<bool, NativeArray<Vector4>, bool> onComplete)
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
                // PC (D3D11/D3D12) では 3D テクスチャの一括読み戻しが先頭スライスのみになるため、
                // スライス単位で読み戻しつつ Tick ごとにフレームを譲る。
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
                        if (UpdateProgress(title,
                            phaseLabel + " " + (z + 1).ToString(CultureInfo.InvariantCulture) + "/" + depth.ToString(CultureInfo.InvariantCulture),
                            progressBase + progressSpan * ((z + 1) / (float)depth)))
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

        // 1) ふち帯（r 10〜12.5mm）の上面の周方向うねり（RMS と Max-Min）
        private static BandUndulationStats MeasureRimBandUndulation(
            NativeArray<Vector4> volume, int width, int height, int slices,
            Vector4[] grid, float threshold, Vector2[] directions)
        {
            if (grid == null || grid.Length < 2 || !float.IsFinite(grid[0].w) || grid[0].w <= 0f
                || !float.IsFinite(threshold) || threshold <= 0f)
                return BandUndulationStats.Empty;

            float voxel = grid[0].w;
            float radialStep = voxel * 0.5f;
            float heightStep = voxel * 0.5f;
            float bottomY = Mathf.Max(WaxFluidSimulation.DomainMin.y + voxel, grid[0].y + 2f * voxel);
            float topY = grid[0].y + (Mathf.Min(height, Mathf.RoundToInt(grid[1].y)) - 2f) * voxel;
            int radialCount = Mathf.Max(1, Mathf.FloorToInt((RimBandOuterMm - RimBandInnerMm) / radialStep) + 1);

            var sampler = new WaxRimCrossSectionMeasurement.CrossingSampler(
                volume, width, height, slices, grid, threshold, radialStep, radialCount);

            var azimuthHeights = new double[directions.Length];
            int valid = 0;
            double sum = 0d;
            double minVal = double.PositiveInfinity;
            double maxVal = double.NegativeInfinity;

            for (int s = 0; s < directions.Length; s++)
            {
                Vector2 dir = directions[s];
                double bandSum = 0d;
                int bandCount = 0;
                for (int ri = 0; ri < radialCount; ri++)
                {
                    float r = Mathf.Min(RimBandOuterMm, RimBandInnerMm + ri * radialStep);
                    float h = sampler.TopCrossing(dir, r, topY, bottomY, heightStep);
                    if (!float.IsFinite(h)) continue;
                    bandSum += h;
                    bandCount++;
                }
                if (bandCount == 0)
                {
                    azimuthHeights[s] = double.NaN;
                    continue;
                }
                double meanH = bandSum / bandCount;
                azimuthHeights[s] = meanH;
                valid++;
                sum += meanH;
                if (meanH < minVal) minVal = meanH;
                if (meanH > maxVal) maxVal = meanH;
            }

            if (valid == 0) return BandUndulationStats.Empty;

            double mean = sum / valid;
            double sqSum = 0d;
            for (int s = 0; s < directions.Length; s++)
            {
                double h = azimuthHeights[s];
                if (!double.IsFinite(h)) continue;
                double d = h - mean;
                sqSum += d * d;
            }
            double rms = Math.Sqrt(sqSum / valid);
            double maxMinusMin = maxVal - minVal;
            return new BandUndulationStats(valid, mean, rms, maxMinusMin);
        }

        // 2) ぷっくり感の半径プロファイル（r帯5区間の上面平均高さ＋上面高さが半分に落ちる r）
        private static RadialProfileStats MeasureRadialProfile(
            NativeArray<Vector4> volume, int width, int height, int slices,
            Vector4[] grid, float threshold, Vector2[] directions)
        {
            if (grid == null || grid.Length < 2 || !float.IsFinite(grid[0].w) || grid[0].w <= 0f
                || !float.IsFinite(threshold) || threshold <= 0f)
                return RadialProfileStats.Empty;

            float voxel = grid[0].w;
            float radialStep = voxel * 0.5f;
            float heightStep = voxel * 0.5f;
            float bottomY = Mathf.Max(WaxFluidSimulation.DomainMin.y + voxel, grid[0].y + 2f * voxel);
            float topY = grid[0].y + (Mathf.Min(height, Mathf.RoundToInt(grid[1].y)) - 2f) * voxel;
            float maxRadius = ViewHalfHeight - voxel;
            int radialCount = Mathf.Max(1, Mathf.FloorToInt(maxRadius / radialStep));

            var sampler = new WaxRimCrossSectionMeasurement.CrossingSampler(
                volume, width, height, slices, grid, threshold, radialStep, radialCount);

            var bandSums = new double[ProfileBands.Length];
            var bandCounts = new int[ProfileBands.Length];
            var radii = new float[radialCount];
            var radialMeans = new double[radialCount];

            int peakIndex = -1;
            double peakHeight = double.NegativeInfinity;

            for (int ri = 0; ri < radialCount; ri++)
            {
                // TopCrossing は radius > 0 が必要なため 0.5 * radialStep から開始する
                float r = (ri + 0.5f) * radialStep;
                radii[ri] = r;

                int bandIndex = -1;
                for (int b = 0; b < ProfileBands.Length; b++)
                {
                    bool last = b == ProfileBands.Length - 1;
                    if (r >= ProfileBands[b].Min && (last ? r <= ProfileBands[b].Max : r < ProfileBands[b].Max))
                    {
                        bandIndex = b;
                        break;
                    }
                }

                double rSum = 0d;
                int rCount = 0;
                for (int s = 0; s < directions.Length; s += ProfileAzimuthStride)
                {
                    float h = sampler.TopCrossing(directions[s], r, topY, bottomY, heightStep);
                    if (!float.IsFinite(h)) continue;
                    rSum += h;
                    rCount++;
                    if (bandIndex >= 0)
                    {
                        bandSums[bandIndex] += h;
                        bandCounts[bandIndex]++;
                    }
                }

                if (rCount > 0)
                {
                    double meanH = rSum / rCount;
                    radialMeans[ri] = meanH;
                    if (meanH > peakHeight)
                    {
                        peakHeight = meanH;
                        peakIndex = ri;
                    }
                }
                else
                {
                    radialMeans[ri] = double.NaN;
                }
            }

            var bandMeans = new double[ProfileBands.Length];
            for (int b = 0; b < ProfileBands.Length; b++)
                bandMeans[b] = bandCounts[b] > 0 ? bandSums[b] / bandCounts[b] : double.NaN;

            // ふち角の位置：ピーク高さから外側へ向かい、上面平均高さが半分に落ちる r
            double halfHeightRadius = double.NaN;
            if (peakIndex >= 0 && double.IsFinite(peakHeight) && peakHeight > 0d)
            {
                double halfTarget = peakHeight * 0.5d;
                for (int ri = peakIndex; ri + 1 < radialCount; ri++)
                {
                    double h0 = radialMeans[ri];
                    double h1 = radialMeans[ri + 1];
                    if (!double.IsFinite(h0) || h0 < halfTarget) continue;
                    if (!double.IsFinite(h1))
                    {
                        double t = (h0 - halfTarget) / h0;
                        halfHeightRadius = radii[ri] + (radii[ri + 1] - radii[ri]) * t;
                        break;
                    }
                    if (h1 <= halfTarget)
                    {
                        double denom = h0 - h1;
                        double t = denom > 1e-9d ? (h0 - halfTarget) / denom : 0d;
                        halfHeightRadius = radii[ri] + (radii[ri + 1] - radii[ri]) * t;
                        break;
                    }
                }
            }

            return new RadialProfileStats(bandMeans, peakIndex >= 0 ? peakHeight : double.NaN, halfHeightRadius);
        }

        private static string FormatConditionLine(ConditionResult r)
        {
            double[] bm = r.Profile.BandMeans;
            return "[B-5 計測] 条件=" + r.Spec.Label
                + " 粒子数=" + r.ParticleCount.ToString(CultureInfo.InvariantCulture)
                + " 実gap=" + F(r.ActualGapMm, "F2") + "mm"
                + " 押印step=" + r.PressSteps.ToString(CultureInfo.InvariantCulture)
                + "(boost=" + r.PressBoostSteps.ToString(CultureInfo.InvariantCulture) + ")"
                + " 成形=" + r.FormingOutcome
                + " 離型可=" + (r.ReleaseReady ? "Y" : "N")
                + " | ふち帯(10-12.5mm)最終:RMS=" + F(r.FinalRimBand.Rms) + "mm Max-Min=" + F(r.FinalRimBand.MaxMinusMin) + "mm(有効" + r.FinalRimBand.Valid.ToString(CultureInfo.InvariantCulture) + "/" + Sections.ToString(CultureInfo.InvariantCulture) + ")"
                + " 段0:RMS=" + F(r.Stage0RimBand.Rms) + "mm Max-Min=" + F(r.Stage0RimBand.MaxMinusMin) + "mm(有効" + r.Stage0RimBand.Valid.ToString(CultureInfo.InvariantCulture) + "/" + Sections.ToString(CultureInfo.InvariantCulture) + ")"
                + " | 半径プロファイル(0-5/5-8/8-10/10-11.5/11.5-12.5mm)="
                + F(bm[0]) + "/" + F(bm[1]) + "/" + F(bm[2]) + "/" + F(bm[3]) + "/" + F(bm[4]) + "mm"
                + " ふち角r(半減)=" + F(r.Profile.HalfHeightRadius, "F2") + "mm"
                + " | 肩HF_RMS([127])H=" + F(r.Shoulder.HShoulderHighRms) + "mm R=" + F(r.Shoulder.RShoulderHighRms) + "mm"
                + " | グレイン([120])平均R=" + F(r.Grain.MeanRadius, "F2") + "mm HF_RMS=" + F(r.Grain.HighRms) + "mm";
        }

        private static string FormatSummaryTable(List<ConditionResult> results)
        {
            var sb = new StringBuilder(2048);
            string scope = results.Count == 1
                ? "単条件（" + results[0].Spec.Label + "）"
                : results.Count.ToString(CultureInfo.InvariantCulture) + "条件比較";
            sb.AppendLine("[B-5 まとめ] Fine 0.50mm / 押印1.8mm " + scope + "（単位: mm）");
            sb.AppendLine("条件 | 押印step(boost) | 最終帯RMS | 最終帯Max-Min | 段0帯RMS | 段0帯Max-Min | H(0-5/5-8/8-10/10-11.5/11.5-12.5) | ふち角r(半減) | 肩H_HF_RMS[127] | 肩R_HF_RMS[127] | グレインHF_RMS[120] | 平均R[120]");
            for (int i = 0; i < results.Count; i++)
            {
                ConditionResult r = results[i];
                double[] bm = r.Profile.BandMeans;
                sb.AppendLine(
                    r.Spec.Label
                    + " | " + r.PressSteps.ToString(CultureInfo.InvariantCulture)
                        + "(" + r.PressBoostSteps.ToString(CultureInfo.InvariantCulture) + ")"
                    + " | " + F(r.FinalRimBand.Rms)
                    + " | " + F(r.FinalRimBand.MaxMinusMin)
                    + " | " + F(r.Stage0RimBand.Rms)
                    + " | " + F(r.Stage0RimBand.MaxMinusMin)
                    + " | " + F(bm[0]) + "/" + F(bm[1]) + "/" + F(bm[2]) + "/" + F(bm[3]) + "/" + F(bm[4])
                    + " | " + F(r.Profile.HalfHeightRadius, "F2")
                    + " | " + F(r.Shoulder.HShoulderHighRms)
                    + " | " + F(r.Shoulder.RShoulderHighRms)
                    + " | " + F(r.Grain.HighRms)
                    + " | " + F(r.Grain.MeanRadius, "F2"));
            }
            return sb.ToString();
        }

        private static string F(float value, string format = "F3") =>
            float.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";

        private static string F(double value, string format = "F3") =>
            double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : "NA";
    }
}
#endif
