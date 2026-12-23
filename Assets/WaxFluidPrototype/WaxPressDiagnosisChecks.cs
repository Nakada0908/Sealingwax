#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目132：注ぎと押印の段階計測（計測のみ・パラメータ変更なし）。
    // 3版（db9942b / 6b303a2d / dbd54de）で同一ファイル・同一条件のまま比較できるよう、
    // 3版共通の読み取り API のみを使用する。
    public static class WaxPressDiagnosisChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/100番台/132 注ぎと押印の段階計測";
        private const string Tag = "132";
        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const float SampleInterval = 0.1f;
        private const float PourDuration = 4.0f;
        private const float FullPourMaxDuration = 20.0f;
        private const float FullPourStagnantSeconds = 1.0f;
        private const int FullPourTargetCount = 4950;
        private const float PourMargin = 10f; // 実プレイ相当：融点 + 10℃（Tenacious = 80℃）
        private const float TargetGap = WaxFluidSimulation.RimPressGap; // 1.8 mm
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight; // 28.0 mm
        private const float PressSpeed = WaxFluidDemo.DefaultPressSpeed; // 22.0 mm/s
        private const float RecessDepthThreshold = 0.05f; // mm（柄のへこみとみなす深さ閾値）
        private const float CenterRadius = WaxFluidSimulation.StampRadius * 0.5f; // 6.25 mm
        private const int MaxPressSteps = 4 * 120;
        private const int MaxHoldSteps = 120 * 120;
        private const int HoldPollSteps = 6; // 0.05 s

        private readonly struct PoolMetrics
        {
            public readonly int PouredCount;
            public readonly int PoolCount;
            public readonly Vector2 Centroid;
            public readonly float RadiusP95;
            public readonly float RadiusMax;
            public readonly float CenterThickP50;
            public readonly float CenterThickP95;
            public readonly float OverGapParticleRatio;
            public readonly float OverGapColumnRatio;

            public PoolMetrics(
                int pouredCount, int poolCount, Vector2 centroid,
                float radiusP95, float radiusMax,
                float centerThickP50, float centerThickP95,
                float overGapParticleRatio, float overGapColumnRatio)
            {
                PouredCount = pouredCount;
                PoolCount = poolCount;
                Centroid = centroid;
                RadiusP95 = radiusP95;
                RadiusMax = radiusMax;
                CenterThickP50 = centerThickP50;
                CenterThickP95 = centerThickP95;
                OverGapParticleRatio = overGapParticleRatio;
                OverGapColumnRatio = overGapColumnRatio;
            }
        }

        private readonly struct TimeSeriesRow
        {
            public readonly float TimeSec;
            public readonly string Phase;
            public readonly float StampGapMm;
            public readonly PoolMetrics Pool;
            public readonly float MeanTempC;
            public readonly float SolidFraction;

            public TimeSeriesRow(float timeSec, string phase, float stampGapMm, PoolMetrics pool,
                float meanTempC, float solidFraction)
            {
                TimeSec = timeSec;
                Phase = phase;
                StampGapMm = stampGapMm;
                Pool = pool;
                MeanTempC = meanTempC;
                SolidFraction = solidFraction;
            }
        }

        private readonly struct PressStageMetrics
        {
            public readonly string Stage;
            public readonly float TimeSec;
            public readonly float ActualGapMm;
            public readonly float ReferenceGapMm;
            public readonly int HeadContactCount;
            public readonly int HeadContactSolidCount;
            public readonly int FootprintParticleCount;
            public readonly int RecessReachCount;
            public readonly string FormingOutcome;
            public readonly string FormingDetail;
            public readonly float TopP5;
            public readonly float TopP50;
            public readonly float TopP95;
            public readonly float TopSpread;
            public readonly float MeanTempC;
            public readonly float SolidFraction;

            public PressStageMetrics(
                string stage, float timeSec, float actualGapMm, float referenceGapMm,
                int headContactCount, int headContactSolidCount, int footprintParticleCount, int recessReachCount,
                string formingOutcome, string formingDetail,
                float topP5, float topP50, float topP95,
                float meanTempC, float solidFraction)
            {
                Stage = stage;
                TimeSec = timeSec;
                ActualGapMm = actualGapMm;
                ReferenceGapMm = referenceGapMm;
                HeadContactCount = headContactCount;
                HeadContactSolidCount = headContactSolidCount;
                FootprintParticleCount = footprintParticleCount;
                RecessReachCount = recessReachCount;
                FormingOutcome = formingOutcome;
                FormingDetail = formingDetail;
                TopP5 = topP5;
                TopP50 = topP50;
                TopP95 = topP95;
                TopSpread = float.IsNaN(topP95) || float.IsNaN(topP5) ? float.NaN : topP95 - topP5;
                MeanTempC = meanTempC;
                SolidFraction = solidFraction;
            }
        }

        private readonly struct ScenarioSpec
        {
            public readonly string Name;
            public readonly string LogTag;
            public readonly bool FullPour;
            public readonly float WaitSeconds;

            public ScenarioSpec(string name, string logTag, bool fullPour, float waitSeconds)
            {
                Name = name;
                LogTag = logTag;
                FullPour = fullPour;
                WaitSeconds = waitSeconds;
            }
        }

        private readonly struct ScenarioSummary
        {
            public readonly ScenarioSpec Spec;
            public readonly float PourEndTime;
            public readonly TimeSeriesRow PressStart;
            public readonly PressStageMetrics FullPress;

            public ScenarioSummary(ScenarioSpec spec, float pourEndTime, TimeSeriesRow pressStart, PressStageMetrics fullPress)
            {
                Spec = spec;
                PourEndTime = pourEndTime;
                PressStart = pressStart;
                FullPress = fullPress;
            }
        }

        private static readonly ScenarioSpec[] Scenarios =
        {
            new ScenarioSpec("standard", Tag, fullPour: false, waitSeconds: 0f),
            new ScenarioSpec("full", "132c full", fullPour: true, waitSeconds: 0f),
            new ScenarioSpec("wait5", "132c wait5", fullPour: false, waitSeconds: 5f),
            new ScenarioSpec("wait10", "132c wait10", fullPour: false, waitSeconds: 10f),
            new ScenarioSpec("fullwait", "132c fullwait", fullPour: true, waitSeconds: 5f),
        };

        [MenuItem(Menu)]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, $"[{Tag}] Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");

            WaxStampHead generatedHead = null;
            try
            {
                var head = WaxStampHead.LoadSnowflake(out generatedHead);
                using var fluid = new WaxFluidSimulation();
                fluid.Initialize(shader);
                fluid.SetStampMode(WaxStampMode.Product, head);
                using var stage = new WaxMeltingStage(null, lit, fluid);

                var summaries = new List<ScenarioSummary>(Scenarios.Length);
                for (int i = 0; i < Scenarios.Length; i++)
                {
                    ScenarioSummary? summary = RunDiagnosis(fluid, stage, head, Scenarios[i], i, Scenarios.Length);
                    if (!summary.HasValue) return;
                    summaries.Add(summary.Value);
                }

                LogComparisonSummary(summaries);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                WaxStampHead.DestroyGenerated(generatedHead);
            }
        }

        private static ScenarioSummary? RunDiagnosis(
            WaxFluidSimulation fluid, WaxMeltingStage stage, WaxStampHead head,
            ScenarioSpec spec, int scenarioIndex, int scenarioCount)
        {
            const WaxKind kind = WaxKind.Tenacious;
            const WaxBaseKind baseKind = WaxBaseKind.Marble;
            string logTag = spec.LogTag;
            int totalParticles = WaxBeadMelting.BeadsPerBatch * WaxBeadMelting.ParticlesPerBead;
            float progressBase = scenarioIndex / (float)scenarioCount;
            float progressSpan = 1f / scenarioCount;

            // 各版の既定パラメータを一切変更せず、同一条件（5ビーズ=5000粒・Tenacious・Marble・融点+10℃）で準備する。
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
                    $"[{logTag}] 計測用のビーズを準備できません。");

            // スプーン内で 1.0 秒静置してから傾け開始（129 / 15 の標準手順と一致）。
            int settleSteps = Mathf.RoundToInt(1f / Dt);
            for (int i = 0; i < settleSteps; i++) fluid.Step(false, RaisedHeight, 0f);

            float collisionRadius = fluid.CollisionRadius;
            float spacing = fluid.ParticleSpacing;
            int sampleSteps = Mathf.RoundToInt(SampleInterval / Dt);
            float maxPourDuration = spec.FullPour ? FullPourMaxDuration : PourDuration;
            int maxPourSteps = Mathf.RoundToInt(maxPourDuration / Dt);

            var rows = new List<TimeSeriesRow>(128);
            Vector4[] previous = Positions(fluid);
            fluid.ReadThermalSummary();
            rows.Add(new TimeSeriesRow(
                0f, "pour", RaisedHeight,
                MeasurePool(previous, previous, true, collisionRadius, spacing, TargetGap),
                fluid.Temperature, fluid.SolidFraction));

            // --- 作業1（前半）：注ぎフェーズ（0.0s ～ 終了条件、0.1s間隔） ---
            float angle = 0f;
            int pourStepCount = 0;
            int bestPouredCount = rows[0].Pool.PouredCount;
            float lastIncreaseTime = 0f;
            for (int step = 1; step <= maxPourSteps; step++)
            {
                float elapsed = step * Dt;
                if (angle < 75f)
                {
                    angle = Mathf.Min(75f, 80f * elapsed);
                    fluid.SetSpoonPose(angle, 0f);
                }
                fluid.Step(false, RaisedHeight, 0f);
                pourStepCount = step;

                if (step % sampleSteps != 0 && step != maxPourSteps) continue;
                if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                    $"132 注ぎと押印の段階計測 ({spec.Name} {scenarioIndex + 1}/{scenarioCount})",
                    $"注ぎ計測中 t={elapsed:F1}s / {maxPourDuration:F1}s",
                    progressBase + progressSpan * 0.35f * (step / (float)maxPourSteps)))
                {
                    Debug.Log($"[{logTag}] 計測を中断しました（注ぎ t={elapsed:F2}s）。");
                    return null;
                }

                Vector4[] positions = Positions(fluid);
                fluid.ReadThermalSummary();
                var metrics = MeasurePool(positions, previous, true, collisionRadius, spacing, TargetGap);
                rows.Add(new TimeSeriesRow(elapsed, "pour", RaisedHeight, metrics, fluid.Temperature, fluid.SolidFraction));
                previous = positions;

                if (spec.FullPour)
                {
                    if (metrics.PouredCount > bestPouredCount)
                    {
                        bestPouredCount = metrics.PouredCount;
                        lastIncreaseTime = elapsed;
                    }
                    bool reachedTarget = metrics.PouredCount >= FullPourTargetCount;
                    bool stagnant = bestPouredCount > 0 && elapsed - lastIncreaseTime >= FullPourStagnantSeconds - 1e-4f;
                    if (reachedTarget || stagnant) break;
                }
            }

            float pourEndTime = pourStepCount * Dt;
            TimeSeriesRow pourEndRow = rows[rows.Count - 1];

            // --- 押印フェーズへ移行 ---
            Require(fluid.CapturePouredWax(), $"[{logTag}] 注ぎ後の蝋が流出しません。");
            fluid.Reset();
            previous = Positions(fluid);
            fluid.ReadThermalSummary();

            // --- プレス前待ちフェーズ（wait5 / wait10 / fullwait のみ） ---
            int waitSteps = Mathf.RoundToInt(spec.WaitSeconds / Dt);
            for (int step = 1; step <= waitSteps; step++)
            {
                fluid.Step(false, RaisedHeight, 0f, 0f, false);
                float elapsed = pourEndTime + step * Dt;

                if (step % sampleSteps != 0 && step != waitSteps) continue;
                if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                    $"132 注ぎと押印の段階計測 ({spec.Name} {scenarioIndex + 1}/{scenarioCount})",
                    $"プレス前待ち計測中 {step * Dt:F1}s / {spec.WaitSeconds:F1}s",
                    progressBase + progressSpan * (0.35f + 0.15f * (step / (float)waitSteps))))
                {
                    Debug.Log($"[{logTag}] 計測を中断しました（待ち t={elapsed:F2}s）。");
                    return null;
                }

                Vector4[] positions = Positions(fluid);
                fluid.ReadThermalSummary();
                var metrics = MeasurePool(positions, previous, false, collisionRadius, spacing, TargetGap);
                rows.Add(new TimeSeriesRow(elapsed, "wait", RaisedHeight, metrics, fluid.Temperature, fluid.SolidFraction));
                previous = positions;
            }

            float pressStartTime = pourEndTime + waitSteps * Dt;
            TimeSeriesRow pressStartRow = rows[rows.Count - 1];

            // --- 作業1（後半）＋作業2：押印降下（接触直前 → 押し切り） ---
            float height = RaisedHeight;
            int pressStep = 0;
            bool contacted = false;
            Vector4[] preContactPositions = (Vector4[])previous.Clone();
            float preContactTime = pressStartTime;
            float preContactHeight = RaisedHeight;
            float preContactTemp = fluid.Temperature;
            float preContactSolid = fluid.SolidFraction;
            bool hasPreContact = false;
            int stagnantSteps = 0;

            while (pressStep < MaxPressSteps)
            {
                float speed = WaxFluidDemo.PressApproachSpeed(height, TargetGap, PressSpeed);
                float candidate = Mathf.MoveTowards(height, TargetGap, speed * Dt);
                float nextHeight = fluid.Step(true, candidate, 0f, 0f, false);
                pressStep++;
                float elapsed = pressStartTime + pressStep * Dt;

                // ヘッドが蝋に近づいたら接触直前を1ステップ精度で捕捉する。
                if (!contacted && nextHeight <= 10f)
                {
                    fluid.ReadThermalSummary(measureHeadContact: true);
                    if (fluid.HeadContactCount > 0)
                    {
                        contacted = true;
                        hasPreContact = true;
                    }
                    else
                    {
                        preContactPositions = Positions(fluid);
                        preContactTime = elapsed;
                        preContactHeight = nextHeight;
                        preContactTemp = fluid.Temperature;
                        preContactSolid = fluid.SolidFraction;
                    }
                }

                bool reachedGap = nextHeight <= TargetGap;
                bool blockedBySolid = nextHeight > candidate + 1e-4f && Mathf.Abs(nextHeight - height) < 1e-4f;
                if (blockedBySolid) stagnantSteps++;
                else stagnantSteps = 0;
                bool pressEnded = reachedGap || stagnantSteps >= 6;

                height = nextHeight;

                if (pressStep % sampleSteps == 0 || pressEnded)
                {
                    if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                        $"132 注ぎと押印の段階計測 ({spec.Name} {scenarioIndex + 1}/{scenarioCount})",
                        $"押印降下中 t={elapsed:F1}s gap={height:F2}mm",
                        progressBase + progressSpan * (0.50f + 0.25f * Mathf.Clamp01((RaisedHeight - height) / (RaisedHeight - TargetGap)))))
                    {
                        Debug.Log($"[{logTag}] 計測を中断しました（押印 t={elapsed:F2}s）。");
                        return null;
                    }

                    Vector4[] positions = Positions(fluid);
                    fluid.ReadThermalSummary(measureHeadContact: true);
                    var metrics = MeasurePool(positions, previous, false, collisionRadius, spacing, TargetGap);
                    rows.Add(new TimeSeriesRow(elapsed, "press", height, metrics, fluid.Temperature, fluid.SolidFraction));
                    previous = positions;
                }

                if (pressEnded) break;
            }

            float pressEndTime = pressStartTime + pressStep * Dt;
            float pressFinalHeight = height;

            // 押し切り時点の成形判定と計測
            fluid.EvaluateProductForming(TargetGap);
            fluid.ReadThermalSummary(measureHeadContact: true);
            Vector4[] fullPressPositions = Positions(fluid);

            var preContactMetrics = MeasurePressStage(
                "pre_contact", preContactTime, preContactHeight, preContactHeight,
                0, 0, preContactPositions, head.Heightfield, collisionRadius, spacing,
                "None", "接触前", preContactTemp, preContactSolid);

            var fullPressMetrics = MeasurePressStage(
                "full_press", pressEndTime, pressFinalHeight, pressFinalHeight,
                fluid.HeadContactCount, fluid.HeadContactSolidCount, fullPressPositions, head.Heightfield,
                collisionRadius, spacing,
                fluid.PatternFormingOutcome.ToString(),
                fluid.PatternFormingResult?.ToString() ?? "未評価",
                fluid.Temperature, fluid.SolidFraction);

            // --- 作業2：離型可能になるまで冷却保持（離型直前） ---
            int holdSteps = 0;
            while (!fluid.CanReleaseHead && holdSteps < MaxHoldSteps)
            {
                for (int i = 0; i < HoldPollSteps; i++) height = fluid.Step(true, TargetGap, 0f, 0f, false);
                holdSteps += HoldPollSteps;
                fluid.ReadThermalSummary(measureHeadContact: true);

                if (holdSteps % (sampleSteps * 5) == 0 && !Application.isBatchMode
                    && EditorUtility.DisplayCancelableProgressBar(
                        $"132 注ぎと押印の段階計測 ({spec.Name} {scenarioIndex + 1}/{scenarioCount})",
                        $"冷却保持中 {holdSteps * Dt:F1}s 固化={fluid.SolidFraction:P1}",
                        progressBase + progressSpan * (0.75f + 0.20f * Mathf.Clamp01(fluid.SolidFraction))))
                {
                    Debug.Log($"[{logTag}] 計測を中断しました（冷却保持 {holdSteps * Dt:F2}s）。");
                    return null;
                }
            }

            float preReleaseTime = pressEndTime + holdSteps * Dt;
            Vector4[] preReleasePositions = Positions(fluid);
            var preReleaseMetrics = MeasurePressStage(
                "pre_release", preReleaseTime, height, height,
                fluid.HeadContactCount, fluid.HeadContactSolidCount, preReleasePositions, head.Heightfield,
                collisionRadius, spacing,
                fluid.PatternFormingOutcome.ToString(),
                fluid.PatternFormingResult?.ToString() ?? "未評価",
                fluid.Temperature, fluid.SolidFraction);

            // --- 作業2：離型（ヘッド上昇完了・離型直後） ---
            int releaseSteps = 0;
            while (height < RaisedHeight)
            {
                height = Mathf.MoveTowards(height, RaisedHeight, PressSpeed * Dt);
                fluid.Step(height < RaisedHeight, height, 0f, 0f, releasing: true);
                releaseSteps++;
            }
            float postReleaseTime = preReleaseTime + releaseSteps * Dt;
            fluid.ReadThermalSummary(measureHeadContact: true);
            Vector4[] postReleasePositions = Positions(fluid);
            // 離型直後はヘッドが離れているため、凹部到達粒子数は押し切り時の実ギャップ基準で比較する。
            var postReleaseMetrics = MeasurePressStage(
                "post_release", postReleaseTime, height, pressFinalHeight,
                fluid.HeadContactCount, fluid.HeadContactSolidCount, postReleasePositions, head.Heightfield,
                collisionRadius, spacing,
                fluid.PatternFormingOutcome.ToString(),
                fluid.PatternFormingResult?.ToString() ?? "未評価",
                fluid.Temperature, fluid.SolidFraction);

            // --- 結果出力（CSV ＋ 要約表 ＋ 作業2ログ） ---
            LogHeaderAndCsv(logTag, spec, fluid, totalParticles, pourTemperature, pourEndTime, pourEndRow, rows);
            LogWork1Summary(logTag, spec, rows, pourEndRow, pressStartRow, pressFinalHeight, pressEndTime);
            LogWork2Stages(logTag, hasPreContact, preContactMetrics, fullPressMetrics, preReleaseMetrics, postReleaseMetrics,
                holdSteps * Dt, fluid.CanReleaseHead);

            return new ScenarioSummary(spec, pourEndTime, pressStartRow, fullPressMetrics);
        }

        private static PoolMetrics MeasurePool(
            Vector4[] positions, Vector4[] previous, bool isPourPhase,
            float collisionRadius, float spacing, float gap)
        {
            List<int> pool = WaxPourShapeChecks.MainPool(positions, previous, out int pouredCount);
            if (!isPourPhase && pool.Count == 0 && positions.Length > 0)
            {
                pouredCount = positions.Length;
                pool = new List<int>(positions.Length);
                for (int i = 0; i < positions.Length; i++) pool.Add(i);
            }
            if (pool.Count == 0)
            {
                return new PoolMetrics(pouredCount, 0, Vector2.zero, float.NaN, float.NaN,
                    float.NaN, float.NaN, float.NaN, float.NaN);
            }

            double sumX = 0, sumZ = 0;
            for (int k = 0; k < pool.Count; k++)
            {
                Vector4 p = positions[pool[k]];
                sumX += p.x;
                sumZ += p.z;
            }
            var centroid = new Vector2((float)(sumX / pool.Count), (float)(sumZ / pool.Count));

            var radii = new List<float>(pool.Count);
            var allColumns = new Dictionary<Vector2Int, float>();
            var centerColumns = new Dictionary<Vector2Int, float>();
            int overGapParticles = 0;
            float centerRadiusSq = CenterRadius * CenterRadius;

            for (int k = 0; k < pool.Count; k++)
            {
                Vector4 p = positions[pool[k]];
                float dx = p.x - centroid.x;
                float dz = p.z - centroid.y;
                float rSq = dx * dx + dz * dz;
                radii.Add(Mathf.Sqrt(rSq) + collisionRadius);

                float top = p.y + collisionRadius;
                if (top > gap) overGapParticles++;

                var cell = new Vector2Int(Mathf.FloorToInt(dx / spacing), Mathf.FloorToInt(dz / spacing));
                if (!allColumns.TryGetValue(cell, out float existingAll) || top > existingAll)
                    allColumns[cell] = top;

                if (rSq <= centerRadiusSq)
                {
                    if (!centerColumns.TryGetValue(cell, out float existingCenter) || top > existingCenter)
                        centerColumns[cell] = top;
                }
            }

            radii.Sort();
            float radiusP95 = PercentileSorted(radii, 0.95f);
            float radiusMax = radii[radii.Count - 1];

            var centerTops = new List<float>(centerColumns.Values);
            centerTops.Sort();
            float centerP50 = centerTops.Count > 0 ? PercentileSorted(centerTops, 0.50f) : float.NaN;
            float centerP95 = centerTops.Count > 0 ? PercentileSorted(centerTops, 0.95f) : float.NaN;

            int overGapCols = 0;
            foreach (float top in allColumns.Values)
            {
                if (top > gap) overGapCols++;
            }

            return new PoolMetrics(
                pouredCount,
                pool.Count,
                centroid,
                radiusP95,
                radiusMax,
                centerP50,
                centerP95,
                overGapParticles / (float)pool.Count,
                allColumns.Count > 0 ? overGapCols / (float)allColumns.Count : float.NaN);
        }

        private static PressStageMetrics MeasurePressStage(
            string stage, float timeSec, float actualGapMm, float referenceGapMm,
            int headContactCount, int headContactSolidCount,
            Vector4[] positions, Texture2D heightfield,
            float collisionRadius, float spacing,
            string formingOutcome, string formingDetail,
            float meanTempC, float solidFraction)
        {
            float stampRadiusSq = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;
            int footprintCount = 0;
            int recessReachCount = 0;
            var footprintColumns = new Dictionary<Vector2Int, float>();

            for (int i = 0; i < positions.Length; i++)
            {
                Vector4 p = positions[i];
                float rSq = p.x * p.x + p.z * p.z;
                if (rSq >= stampRadiusSq) continue;

                footprintCount++;
                float top = p.y + collisionRadius;

                var cell = new Vector2Int(Mathf.FloorToInt(p.x / spacing), Mathf.FloorToInt(p.z / spacing));
                if (!footprintColumns.TryGetValue(cell, out float existing) || top > existing)
                    footprintColumns[cell] = top;

                float depth = WaxStampHeightfield.Sample(heightfield, new Vector2(p.x, p.z));
                if (depth > RecessDepthThreshold && top > referenceGapMm)
                    recessReachCount++;
            }

            var tops = new List<float>(footprintColumns.Values);
            tops.Sort();
            float p5 = tops.Count > 0 ? PercentileSorted(tops, 0.05f) : float.NaN;
            float p50 = tops.Count > 0 ? PercentileSorted(tops, 0.50f) : float.NaN;
            float p95 = tops.Count > 0 ? PercentileSorted(tops, 0.95f) : float.NaN;

            return new PressStageMetrics(
                stage, timeSec, actualGapMm, referenceGapMm,
                headContactCount, headContactSolidCount, footprintCount, recessReachCount,
                formingOutcome, formingDetail,
                p5, p50, p95, meanTempC, solidFraction);
        }

        private static float PercentileSorted(List<float> sorted, float q)
        {
            if (sorted.Count == 0) return float.NaN;
            if (sorted.Count == 1) return sorted[0];
            float index = Mathf.Clamp01(q) * (sorted.Count - 1);
            int low = Mathf.FloorToInt(index);
            int high = Mathf.Min(sorted.Count - 1, low + 1);
            return Mathf.Lerp(sorted[low], sorted[high], index - low);
        }

        private static string F(float value, string format = "F3")
            => float.IsNaN(value) ? "NaN" : value.ToString(format, CultureInfo.InvariantCulture);

        private static void LogHeaderAndCsv(
            string logTag, ScenarioSpec spec,
            WaxFluidSimulation fluid, int totalParticles, float pourTemperature,
            float pourEndTime, TimeSeriesRow pourEndRow, List<TimeSeriesRow> rows)
        {
            var sb = new StringBuilder(8192);
            sb.AppendLine($"[{logTag} CSV] 条件: variant={spec.Name} {fluid.Kind}/{fluid.BaseKind} 投入={totalParticles}粒({WaxBeadMelting.BeadsPerBatch}ビーズ) "
                + $"注ぎ={F(pourEndTime, "F2")}s(全量={spec.FullPour}) 待ち={F(spec.WaitSeconds, "F1")}s "
                + $"注ぎ初温={pourTemperature:F1}℃ 目標ギャップ={TargetGap:F2}mm "
                + $"台放熱={fluid.BaseCooling:F5}/s 冷却緩和={fluid.FreshPourCooling} λ={fluid.HeatConduction:F2} "
                + $"注ぎ終わり重心=({F(pourEndRow.Pool.Centroid.x, "F2")},{F(pourEndRow.Pool.Centroid.y, "F2")})mm");
            sb.AppendLine("t_s,phase,stamp_gap_mm,poured_n,pool_n,radius_p95_mm,radius_max_mm,"
                + "center_thick_p50_mm,center_thick_p95_mm,over_gap_particle_ratio,over_gap_column_ratio,mean_temp_c,solid_frac");

            foreach (TimeSeriesRow row in rows)
            {
                sb.AppendLine(
                    $"{F(row.TimeSec, "F2")},{row.Phase},{F(row.StampGapMm, "F3")},{row.Pool.PouredCount},{row.Pool.PoolCount},"
                    + $"{F(row.Pool.RadiusP95)},{F(row.Pool.RadiusMax)},"
                    + $"{F(row.Pool.CenterThickP50)},{F(row.Pool.CenterThickP95)},"
                    + $"{F(row.Pool.OverGapParticleRatio, "F4")},{F(row.Pool.OverGapColumnRatio, "F4")},"
                    + $"{F(row.MeanTempC, "F2")},{F(row.SolidFraction, "F4")}");
            }
            Debug.Log(sb.ToString());
        }

        private static void LogWork1Summary(
            string logTag, ScenarioSpec spec, List<TimeSeriesRow> rows,
            TimeSeriesRow pourEndRow, TimeSeriesRow pressStartRow,
            float pressFinalHeight, float pressEndTime)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine($"[{logTag} 作業1 要約] 時点別の見かけ半径(p95/max)・中心厚さ(p50/p95)・1.8mm超割合(粒子/カラム):");
            sb.AppendLine("checkpoint | t_s   | phase | pool_n | radius_p95(mm) | radius_max(mm) | center_p50(mm) | center_p95(mm) | over1.8_part | over1.8_col | temp(C) | solid");

            void AppendRow(string label, TimeSeriesRow row)
            {
                sb.AppendLine(
                    $"{label,-10} | {F(row.TimeSec, "F2"),5} | {row.Phase,-5} | {row.Pool.PoolCount,6} | "
                    + $"{F(row.Pool.RadiusP95),14} | {F(row.Pool.RadiusMax),14} | "
                    + $"{F(row.Pool.CenterThickP50),14} | {F(row.Pool.CenterThickP95),14} | "
                    + $"{F(row.Pool.OverGapParticleRatio, "F4"),12} | {F(row.Pool.OverGapColumnRatio, "F4"),11} | "
                    + $"{F(row.MeanTempC, "F2"),7} | {F(row.SolidFraction, "F4")}");
            }

            foreach (float checkpoint in new[] { 1.0f, 2.0f, 3.0f, 4.0f })
            {
                if (checkpoint > pourEndRow.TimeSec + 0.05f) break;
                TimeSeriesRow? match = FindNearest(rows, "pour", checkpoint);
                if (match.HasValue) AppendRow($"pour_{checkpoint:F0}s", match.Value);
            }
            if (spec.FullPour && pourEndRow.TimeSec > 4.05f)
            {
                AppendRow("pour_end", pourEndRow);
            }
            if (spec.WaitSeconds > 0f)
            {
                AppendRow("wait_end", pressStartRow);
            }
            if (rows.Count > 0)
            {
                AppendRow("press_end", rows[rows.Count - 1]);
            }
            sb.AppendLine(
                $"[{logTag} 作業1 補足] 押し切り完了 t={F(pressEndTime, "F2")}s 実ギャップ={F(pressFinalHeight, "F3")}mm（目標={F(TargetGap, "F3")}mm）");
            Debug.Log(sb.ToString());
        }

        private static TimeSeriesRow? FindNearest(List<TimeSeriesRow> rows, string phase, float targetTime)
        {
            TimeSeriesRow? best = null;
            float bestDiff = float.MaxValue;
            foreach (TimeSeriesRow row in rows)
            {
                if (row.Phase != phase) continue;
                float diff = Mathf.Abs(row.TimeSec - targetTime);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = row;
                }
            }
            return best;
        }

        private static void LogWork2Stages(
            string logTag,
            bool hasPreContact,
            PressStageMetrics preContact,
            PressStageMetrics fullPress,
            PressStageMetrics preRelease,
            PressStageMetrics postRelease,
            float holdSeconds,
            bool reachedReleaseReady)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine($"[{logTag} 作業2 押印ギャップ・接触ログ] 冷却保持={F(holdSeconds, "F2")}s 離型可到達={reachedReleaseReady} "
                + $"接触直前捕捉={hasPreContact}（凹部閾値>{F(RecessDepthThreshold, "F2")}mm）");
            sb.AppendLine("stage,t_s,actual_gap_mm,ref_gap_mm,head_contact_n,head_contact_solid_n,footprint_n,"
                + "recess_reach_n,forming_outcome,top_p5_mm,top_p50_mm,top_p95_mm,top_spread_p95_p5_mm,mean_temp_c,solid_frac");

            foreach (PressStageMetrics m in new[] { preContact, fullPress, preRelease, postRelease })
            {
                sb.AppendLine(
                    $"{m.Stage},{F(m.TimeSec, "F2")},{F(m.ActualGapMm)},{F(m.ReferenceGapMm)},"
                    + $"{m.HeadContactCount},{m.HeadContactSolidCount},{m.FootprintParticleCount},"
                    + $"{m.RecessReachCount},{m.FormingOutcome},"
                    + $"{F(m.TopP5)},{F(m.TopP50)},{F(m.TopP95)},{F(m.TopSpread)},"
                    + $"{F(m.MeanTempC, "F2")},{F(m.SolidFraction, "F4")}");
            }

            sb.AppendLine($"[{logTag} 作業2 成形判定詳細] full_press={fullPress.FormingOutcome} ({fullPress.FormingDetail})");
            sb.AppendLine(
                $"[{logTag} 作業2 凹凸代理指標(p95-p5)] 押し切り={F(fullPress.TopSpread)}mm (p5={F(fullPress.TopP5)}, p95={F(fullPress.TopP95)}) "
                + $"→ 離型直前={F(preRelease.TopSpread)}mm → 離型直後={F(postRelease.TopSpread)}mm (p5={F(postRelease.TopP5)}, p95={F(postRelease.TopP95)}) "
                + $"凹部到達粒子: 押し切り={fullPress.RecessReachCount} → 離型直前={preRelease.RecessReachCount} → 離型直後={postRelease.RecessReachCount}");
            Debug.Log(sb.ToString());
        }

        private static void LogComparisonSummary(List<ScenarioSummary> summaries)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("[132c 比較要約] バリアント別（プレス開始時点のプール形状 ／ 押し切り時の凹部到達・凹凸代理・成形判定）:");
            sb.AppendLine(
                "variant  | pour_s | wait_s | pool_n | radius_p95(mm) | center_p50(mm) | center_p95(mm) | "
                + "over1.8_part | over1.8_col | temp(C) | recess_n | spread_p95_p5(mm) | outcome");

            foreach (ScenarioSummary s in summaries)
            {
                PoolMetrics pool = s.PressStart.Pool;
                PressStageMetrics fp = s.FullPress;
                sb.AppendLine(
                    $"{s.Spec.Name,-8} | {F(s.PourEndTime, "F2"),6} | {F(s.Spec.WaitSeconds, "F1"),6} | {pool.PoolCount,6} | "
                    + $"{F(pool.RadiusP95),14} | {F(pool.CenterThickP50),14} | {F(pool.CenterThickP95),14} | "
                    + $"{F(pool.OverGapParticleRatio, "F4"),12} | {F(pool.OverGapColumnRatio, "F4"),11} | "
                    + $"{F(s.PressStart.MeanTempC, "F2"),7} | {fp.RecessReachCount,8} | {F(fp.TopSpread),17} | {fp.FormingOutcome}");
            }

            Debug.Log(sb.ToString());
        }
    }
}
#endif
