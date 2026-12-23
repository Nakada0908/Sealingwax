#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
using Debug = UnityEngine.Debug;

namespace Sealingwax.Prototype
{
    // 項目161／161b／161c：中心集中と melting 相カクつきの再現計測（Fine 0.50mm × 8粒 = 27,000粒子）。
    // 計測専用。項目173 で手動条件の暴走時早期終了（近傍>200 かつ maxCell>100 記録の5秒後）を追加。新規 UAV なし。
    public static class WaxCentreFlowPerfChecks
    {
        private const string Menu = "シーリングワックス/検証/過去の検証/計測（143〜172）/中心集中とカクつき計測（161）";
        private const string Tag = "161";
        private const string Menu161b = "シーリングワックス/検証/過去の検証/計測（143〜172）/中心集中とカクつき計測・手動＋デモ環境（161b）";
        private const string Tag161b = "161b";
        private const string Menu161c = "シーリングワックス/検証/個別チェック/161c 攪拌速度しきい値計測";
        private const string Tag161c = "161c";
        private const string Menu207 = "シーリングワックス/検証/個別チェック/207 へら120暴走の切り分け計測";
        private const string Tag207 = "207";

        private const float ManualSpeed120 = 120f;
        private const float ManualSpeed180 = 180f;
        private const float ManualSpeed240 = 240f;
        private const int RunawayNeighborThreshold = 200;
        private const int RunawayMaxCellThreshold = 100;
        private const int RunawayEarlyStopAfterSeconds = 5;

        private const float Dt = WaxFluidSimulation.StepSeconds;
        private const int StepsPerSecond = 120;
        private const int StirDurationSeconds = 30;
        private const int StirDurationSteps = StirDurationSeconds * StepsPerSecond;
        private const int ShortStirDurationSeconds = 3;
        private const int ShortStirDurationSteps = ShortStirDurationSeconds * StepsPerSecond;
        private const int ShortSampleIntervalSteps = StepsPerSecond / 10; // 0.1 秒
        private const int MaxStepsPerFrame = 8; // WaxFluidDemo.MaxStepsPerFrame と同値
        private const float StirringSpeed = WaxFluidDemo.DefaultStirringSpeed;
        private const float AutoStirringOrbitRadius = 8f; // WaxMeltingStage.StirringOrbitRadius と同値
        private const int ManualReversalSteps = StepsPerSecond / 2; // 0.5 秒ごとに反転
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight;
        private const int BubbleSeed = 6202;

        // 描画設定（WaxFluidDemo / 項目143 と同じ固定カメラ）
        private const int ViewportWidth = 1280;
        private const int ViewportHeight = 720;
        private const int DemoViewportWidth = 1920;
        private const int DemoViewportHeight = 1080;
        private const float CameraOrthoSize = 32f;

        // 自動攪拌（円運動）の 1 ステップあたり実効速度 (mm/s)
        private static readonly float AutoStirringEffectiveSpeedMmPerSec =
            2f * AutoStirringOrbitRadius * Mathf.Sin(0.5f * StirringSpeed * Dt) / Dt;

        // 溶融準備フェーズ（全溶融まで加熱のみ）
        private const int MeltStepsPerTick = 12;
        private const int MaxMeltSteps = 3000; // 安全上限（25.0s）

        // 中心集中・近傍数の定義
        private const float CentreRadiusMm = 5.0f;
        private const float CentreRadiusSqMm = CentreRadiusMm * CentreRadiusMm;
        private const int SampleParticleCount = 512;

        private const double FrameBudgetBaseDelta = 1.0 / 60.0;

        // 8粒パレット（多色にして colorIsUniform == false とし、混色パスも動作させる）
        private static readonly int[] EightBeadPaletteIndices =
        {
            WaxParticleColor.RedIndex,
            WaxParticleColor.RedIndex,
            WaxParticleColor.GoldIndex,
            WaxParticleColor.GoldIndex,
            WaxParticleColor.GoldIndex,
            WaxParticleColor.RedIndex,
            WaxParticleColor.GoldIndex,
            WaxParticleColor.GoldIndex,
        };

        private enum StirMode
        {
            Auto,
            ManualThrash,
        }

        private readonly struct ConditionSpec
        {
            public readonly WaxStirrerShape Shape;
            public readonly string Label;
            public readonly StirMode Mode;
            public readonly float ManualSpeedMmPerSec;
            public readonly int ViewportWidth;
            public readonly int ViewportHeight;
            public readonly bool IncludeDemoStageProps;
            public readonly float SpatulaGripScale;
            public readonly float GripFadeFloor;
            public readonly int GripFadeStartNeighbors;

            public ConditionSpec(
                WaxStirrerShape shape,
                string label,
                StirMode mode,
                float manualSpeedMmPerSec,
                int viewportWidth,
                int viewportHeight,
                bool includeDemoStageProps,
                float spatulaGripScale = WaxFluidSimulation.SpatulaMaxStepDisplacementSpacing,
                float gripFadeFloor = WaxFluidSimulation.StirrerGripFadeFloor,
                int gripFadeStartNeighbors = WaxFluidSimulation.StirrerGripFadeStartNeighbors)
            {
                Shape = shape;
                Label = label;
                Mode = mode;
                ManualSpeedMmPerSec = manualSpeedMmPerSec;
                ViewportWidth = viewportWidth;
                ViewportHeight = viewportHeight;
                IncludeDemoStageProps = includeDemoStageProps;
                SpatulaGripScale = spatulaGripScale;
                GripFadeFloor = gripFadeFloor;
                GripFadeStartNeighbors = gripFadeStartNeighbors;
            }
        }

        private static readonly ConditionSpec[] Conditions161 =
        {
            new(WaxStirrerShape.Spatula, "へら", StirMode.Auto, 0f, ViewportWidth, ViewportHeight, false),
            new(WaxStirrerShape.Rod, "棒", StirMode.Auto, 0f, ViewportWidth, ViewportHeight, false),
        };

        private static readonly ConditionSpec[] Conditions161b =
        {
            new(WaxStirrerShape.Spatula, "手動240/へら", StirMode.ManualThrash, WaxFluidDemo.MaxManualStirSpeedMmPerSecond, ViewportWidth, ViewportHeight, false),
            new(WaxStirrerShape.Rod, "手動240/棒", StirMode.ManualThrash, WaxFluidDemo.MaxManualStirSpeedMmPerSecond, ViewportWidth, ViewportHeight, false),
            new(WaxStirrerShape.Spatula, "デモ1080p・自動/へら", StirMode.Auto, 0f, DemoViewportWidth, DemoViewportHeight, true),
            new(WaxStirrerShape.Rod, "デモ1080p・自動/棒", StirMode.Auto, 0f, DemoViewportWidth, DemoViewportHeight, true),
        };

        private static readonly ConditionSpec[] Conditions161c =
        {
            new(WaxStirrerShape.Spatula, "手動120/へら", StirMode.ManualThrash, ManualSpeed120, ViewportWidth, ViewportHeight, false),
            new(WaxStirrerShape.Rod, "手動120/棒", StirMode.ManualThrash, ManualSpeed120, ViewportWidth, ViewportHeight, false),
            new(WaxStirrerShape.Spatula, "手動180/へら", StirMode.ManualThrash, ManualSpeed180, ViewportWidth, ViewportHeight, false),
            new(WaxStirrerShape.Rod, "手動180/棒", StirMode.ManualThrash, ManualSpeed180, ViewportWidth, ViewportHeight, false),
            new(WaxStirrerShape.Spatula, "手動240/へら", StirMode.ManualThrash, ManualSpeed240, ViewportWidth, ViewportHeight, false),
            new(WaxStirrerShape.Rod, "手動240/棒", StirMode.ManualThrash, ManualSpeed240, ViewportWidth, ViewportHeight, false),
        };

        // 既定条件に対し、1 要因ずつ変更する。
        private static readonly ConditionSpec[] Conditions207 =
        {
            Create207Condition(),
            Create207Condition(spatulaGripScale: 1.5f),
            Create207Condition(spatulaGripScale: 1.0f),
            Create207Condition(gripFadeFloor: 0.10f),
            Create207Condition(gripFadeFloor: 0.0f),
            Create207Condition(gripFadeStartNeighbors: 120),
        };

        private static ConditionSpec Create207Condition(
            float spatulaGripScale = WaxFluidSimulation.SpatulaMaxStepDisplacementSpacing,
            float gripFadeFloor = WaxFluidSimulation.StirrerGripFadeFloor,
            int gripFadeStartNeighbors = WaxFluidSimulation.StirrerGripFadeStartNeighbors)
            => new(WaxStirrerShape.Spatula,
                $"手動120/へら 握り={F(spatulaGripScale, "F1")} フェード下限={F(gripFadeFloor, "F2")} 開始={gripFadeStartNeighbors}",
                StirMode.ManualThrash, ManualSpeed120, ViewportWidth, ViewportHeight, false,
                spatulaGripScale, gripFadeFloor, gripFadeStartNeighbors);

        private static IEnumerator<object> activeRun;

        private sealed class LoadAccumulator
        {
            public readonly List<int> Steps = new();
            public readonly List<double> FrameMs = new();

            public int Count => FrameMs.Count;

            public void Clear()
            {
                Steps.Clear();
                FrameMs.Clear();
            }

            public void Record(int steps, double frameMs)
            {
                Steps.Add(steps);
                FrameMs.Add(frameMs);
            }

            public LoadSummary Summarize()
            {
                int n = FrameMs.Count;
                if (n == 0)
                {
                    return new LoadSummary(0, double.NaN, double.NaN, double.NaN, double.NaN, 0, 0);
                }

                double stepSum = 0.0;
                int stepMax = 0;
                int cappedCount = 0;
                double frameSumMs = 0.0;
                var sortedFrames = new List<double>(FrameMs);

                for (int i = 0; i < n; i++)
                {
                    int s = Steps[i];
                    stepSum += s;
                    if (s > stepMax) stepMax = s;
                    if (s >= MaxStepsPerFrame) cappedCount++;
                    frameSumMs += FrameMs[i];
                }

                sortedFrames.Sort();
                double frameAvg = frameSumMs / n;
                double frameP95 = PercentileSorted(sortedFrames, 0.95);
                double avgFps = frameSumMs > 0.0 ? 1000.0 * n / frameSumMs : double.NaN;
                double stepAvg = stepSum / n;
                return new LoadSummary(n, avgFps, frameAvg, frameP95, stepAvg, stepMax, cappedCount);
            }
        }

        private readonly struct LoadSummary
        {
            public readonly int Frames;
            public readonly double AvgFps;
            public readonly double FrameAvgMs;
            public readonly double FrameP95Ms;
            public readonly double StepAvg;
            public readonly int StepMax;
            public readonly int CappedCount;

            public LoadSummary(
                int frames,
                double avgFps,
                double frameAvgMs,
                double frameP95Ms,
                double stepAvg,
                int stepMax,
                int cappedCount)
            {
                Frames = frames;
                AvgFps = avgFps;
                FrameAvgMs = frameAvgMs;
                FrameP95Ms = frameP95Ms;
                StepAvg = stepAvg;
                StepMax = stepMax;
                CappedCount = cappedCount;
            }
        }

        private readonly struct SpeedSummary
        {
            public readonly int Count;
            public readonly double AvgMmPerSec;
            public readonly double MaxMmPerSec;

            public SpeedSummary(int count, double avgMmPerSec, double maxMmPerSec)
            {
                Count = count;
                AvgMmPerSec = avgMmPerSec;
                MaxMmPerSec = maxMmPerSec;
            }
        }

        private sealed class SpeedAccumulator
        {
            private int count;
            private double sum;
            private double max = double.NegativeInfinity;

            public void Clear()
            {
                count = 0;
                sum = 0.0;
                max = double.NegativeInfinity;
            }

            public void Record(double speedMmPerSec)
            {
                count++;
                sum += speedMmPerSec;
                if (speedMmPerSec > max) max = speedMmPerSec;
            }

            public SpeedSummary Summarize()
            {
                if (count == 0)
                {
                    return new SpeedSummary(0, double.NaN, double.NaN);
                }
                return new SpeedSummary(count, sum / count, max);
            }
        }

        private sealed class StirrerDriver
        {
            private readonly StirMode mode;
            private readonly float maxRadius;
            private readonly float maxSpeedMmPerSec;
            private readonly float orbitAngularStep;
            private Vector2 manualPos;
            private float orbitAngle;
            private float recipAxisAngle;
            private float recipSign = 1f;
            private int stepIndex;

            public StirrerDriver(StirMode mode, float maxRadius, float maxSpeedMmPerSec)
            {
                this.mode = mode;
                this.maxRadius = maxRadius;
                this.maxSpeedMmPerSec = maxSpeedMmPerSec;
                float chordRatio = maxRadius > 1e-6f
                    ? (maxSpeedMmPerSec * Dt) / (2f * maxRadius)
                    : 0f;
                orbitAngularStep = 2f * Mathf.Asin(Mathf.Clamp(chordRatio, 0f, 1f));
                manualPos = new Vector2(maxRadius, 0f);
            }

            public float Step(WaxMeltingStage stage)
            {
                if (mode == StirMode.Auto)
                {
                    stage.StepStirrer(true, StirringSpeed);
                    return AutoStirringEffectiveSpeedMmPerSec;
                }

                int block = stepIndex / ManualReversalSteps;
                int phase = block % 4;
                int stepInBlock = stepIndex % ManualReversalSteps;

                Vector2 desired;
                Vector2 recipAxis = Vector2.right;

                if (phase == 0 || phase == 1)
                {
                    if (stepInBlock == 0 && phase == 0)
                    {
                        orbitAngle = manualPos.sqrMagnitude > 1e-6f
                            ? Mathf.Atan2(manualPos.y, manualPos.x)
                            : 0f;
                    }
                    if (manualPos.magnitude < maxRadius - 1e-3f)
                    {
                        Vector2 radialDir = manualPos.sqrMagnitude > 1e-6f
                            ? manualPos.normalized
                            : new Vector2(Mathf.Cos(orbitAngle), Mathf.Sin(orbitAngle));
                        orbitAngle = Mathf.Atan2(radialDir.y, radialDir.x);
                        desired = radialDir * maxRadius;
                    }
                    else
                    {
                        orbitAngle += (phase == 0 ? 1f : -1f) * orbitAngularStep;
                        desired = new Vector2(Mathf.Cos(orbitAngle), Mathf.Sin(orbitAngle)) * maxRadius;
                    }
                }
                else
                {
                    if (stepInBlock == 0)
                    {
                        if (phase == 2)
                        {
                            recipAxisAngle = (block / 4) * (Mathf.PI * 0.25f);
                            Vector2 initAxis = new(Mathf.Cos(recipAxisAngle), Mathf.Sin(recipAxisAngle));
                            recipSign = Vector2.Dot(manualPos, initAxis) >= 0f ? -1f : 1f;
                        }
                        else
                        {
                            Vector2 axis = new(Mathf.Cos(recipAxisAngle), Mathf.Sin(recipAxisAngle));
                            Vector2 reversedEndpoint = axis * (-recipSign * maxRadius);
                            if (Vector2.Distance(manualPos, reversedEndpoint) > 1e-3f)
                            {
                                recipSign = -recipSign;
                            }
                        }
                    }
                    recipAxis = new Vector2(Mathf.Cos(recipAxisAngle), Mathf.Sin(recipAxisAngle));
                    desired = recipAxis * (recipSign * maxRadius);
                }

                Vector2 clamped = WaxFluidDemo.ClampStirDisplacement(
                    desired - manualPos, Dt, maxSpeedMmPerSec);
                Vector2 nextPos = Vector2.ClampMagnitude(manualPos + clamped, maxRadius);
                Vector2 actualDelta = nextPos - manualPos;
                manualPos = nextPos;

                if (phase == 2 || phase == 3)
                {
                    if (Vector2.Distance(manualPos, recipAxis * (recipSign * maxRadius)) <= 1e-3f)
                    {
                        recipSign = -recipSign;
                    }
                }

                stage.StepManualStirrer(manualPos, new Vector3(actualDelta.x / Dt, 0f, actualDelta.y / Dt));
                stepIndex++;
                return actualDelta.magnitude / Dt;
            }
        }

        private readonly struct SpatialSample
        {
            public readonly int TotalCount;
            public readonly int InSpoonCount;
            public readonly int CentreCount;
            public readonly double CentrePercent;
            public readonly int NeighborMax;
            public readonly double NeighborAvg;
            public readonly int CandidateMax;
            public readonly int MaxCellCount;

            public SpatialSample(
                int totalCount,
                int inSpoonCount,
                int centreCount,
                int neighborMax,
                double neighborAvg,
                int candidateMax,
                int maxCellCount)
            {
                TotalCount = totalCount;
                InSpoonCount = inSpoonCount;
                CentreCount = centreCount;
                CentrePercent = inSpoonCount > 0 ? 100.0 * centreCount / inSpoonCount : double.NaN;
                NeighborMax = neighborMax;
                NeighborAvg = neighborAvg;
                CandidateMax = candidateMax;
                MaxCellCount = maxCellCount;
            }
        }

        private readonly struct ProbeSample
        {
            public readonly double UnsplitStepMs;
            public readonly double PassSumMs;
            public readonly double DensityPbfMs;
            public readonly double ViscosityMs;
            public readonly double TemperatureMs;
            public readonly double ColorExchangeMs;
            public readonly double OtherPhysicsMs;
            public readonly double RenderFrameMs;

            public ProbeSample(
                double unsplitStepMs,
                WaxFluidSimulation.StepPassTiming timing,
                double renderFrameMs)
            {
                UnsplitStepMs = unsplitStepMs;
                PassSumMs = timing.SumMs;
                DensityPbfMs = timing.DensityPbfMs;
                ViscosityMs = timing.ViscosityMs;
                TemperatureMs = timing.TemperatureMs;
                ColorExchangeMs = timing.ColorExchangeMs;
                OtherPhysicsMs = timing.OtherPhysicsMs;
                RenderFrameMs = renderFrameMs;
            }
        }

        private sealed class ProbeAccumulator
        {
            public int Count;
            private double unsplitSum;
            private double passSum;
            private double densitySum;
            private double viscositySum;
            private double temperatureSum;
            private double colorSum;
            private double otherSum;
            private double renderSum;

            public void Record(ProbeSample s)
            {
                Count++;
                unsplitSum += s.UnsplitStepMs;
                passSum += s.PassSumMs;
                densitySum += s.DensityPbfMs;
                viscositySum += s.ViscosityMs;
                temperatureSum += s.TemperatureMs;
                colorSum += s.ColorExchangeMs;
                otherSum += s.OtherPhysicsMs;
                renderSum += s.RenderFrameMs;
            }

            public double AvgUnsplitMs => Count > 0 ? unsplitSum / Count : double.NaN;
            public double AvgPassSumMs => Count > 0 ? passSum / Count : double.NaN;
            public double AvgDensityMs => Count > 0 ? densitySum / Count : double.NaN;
            public double AvgViscosityMs => Count > 0 ? viscositySum / Count : double.NaN;
            public double AvgTemperatureMs => Count > 0 ? temperatureSum / Count : double.NaN;
            public double AvgColorMs => Count > 0 ? colorSum / Count : double.NaN;
            public double AvgOtherMs => Count > 0 ? otherSum / Count : double.NaN;
            public double AvgRenderMs => Count > 0 ? renderSum / Count : double.NaN;
        }

        private sealed class CpuSpatialGrid
        {
            private readonly Vector3 gridMin;
            private readonly Vector3Int gridSize;
            private readonly float supportSq;
            private readonly float inverseSupport;
            private readonly int[] cellHeads;
            private readonly int[] cellCounts;
            private readonly int[] next;
            private readonly List<int> occupiedCells = new();

            public CpuSpatialGrid(Vector3 gridMin, Vector3Int gridSize, float support, int capacity)
            {
                this.gridMin = gridMin;
                this.gridSize = gridSize;
                supportSq = support * support;
                inverseSupport = 1f / support;
                int totalCells = gridSize.x * gridSize.y * gridSize.z;
                cellHeads = new int[totalCells];
                cellCounts = new int[totalCells];
                Array.Fill(cellHeads, -1);
                next = new int[capacity];
            }

            private Vector3Int CellOf(Vector3 p)
            {
                int cx = Mathf.Clamp(Mathf.FloorToInt((p.x - gridMin.x) * inverseSupport), 0, gridSize.x - 1);
                int cy = Mathf.Clamp(Mathf.FloorToInt((p.y - gridMin.y) * inverseSupport), 0, gridSize.y - 1);
                int cz = Mathf.Clamp(Mathf.FloorToInt((p.z - gridMin.z) * inverseSupport), 0, gridSize.z - 1);
                return new Vector3Int(cx, cy, cz);
            }

            private int Flatten(int x, int y, int z) => x + gridSize.x * (y + gridSize.y * z);

            public SpatialSample Measure(Vector4[] positions, int count, Matrix4x4 worldToSpoon, int sampleCount)
            {
                if (count <= 0)
                {
                    return new SpatialSample(0, 0, 0, 0, double.NaN, 0, 0);
                }

                occupiedCells.Clear();
                int maxCell = 0;
                int inSpoonCount = 0;
                int centreCount = 0;

                for (int i = 0; i < count; i++)
                {
                    Vector4 p = positions[i];
                    if (p.w < 0.5f)
                    {
                        inSpoonCount++;
                        Vector3 local = worldToSpoon.MultiplyPoint3x4(new Vector3(p.x, p.y, p.z));
                        float rSq = local.x * local.x + local.z * local.z;
                        if (rSq <= CentreRadiusSqMm) centreCount++;
                    }

                    Vector3Int c = CellOf(new Vector3(p.x, p.y, p.z));
                    int flat = Flatten(c.x, c.y, c.z);
                    int head = cellHeads[flat];
                    if (head < 0) occupiedCells.Add(flat);
                    next[i] = head;
                    cellHeads[flat] = i;
                    int cellCount = cellCounts[flat] + 1;
                    cellCounts[flat] = cellCount;
                    if (cellCount > maxCell) maxCell = cellCount;
                }

                int samples = Math.Min(sampleCount, count);
                int nbrMax = 0;
                long nbrSum = 0;
                int candMax = 0;

                for (int s = 0; s < samples; s++)
                {
                    int idx = (int)((long)s * count / samples);
                    Vector4 pv = positions[idx];
                    float px = pv.x;
                    float py = pv.y;
                    float pz = pv.z;
                    Vector3Int center = CellOf(new Vector3(px, py, pz));
                    int minX = Math.Max(0, center.x - 1);
                    int maxX = Math.Min(gridSize.x - 1, center.x + 1);
                    int minY = Math.Max(0, center.y - 1);
                    int maxY = Math.Min(gridSize.y - 1, center.y + 1);
                    int minZ = Math.Max(0, center.z - 1);
                    int maxZ = Math.Min(gridSize.z - 1, center.z + 1);

                    int nbrCount = 0;
                    int candCount = 0;

                    for (int z = minZ; z <= maxZ; z++)
                    for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        int flat = Flatten(x, y, z);
                        candCount += cellCounts[flat];
                        int j = cellHeads[flat];
                        while (j >= 0)
                        {
                            if (j != idx)
                            {
                                Vector4 qv = positions[j];
                                float dx = px - qv.x;
                                float dy = py - qv.y;
                                float dz = pz - qv.z;
                                float d2 = dx * dx + dy * dy + dz * dz;
                                if (d2 < supportSq) nbrCount++;
                            }
                            j = next[j];
                        }
                    }

                    if (nbrCount > nbrMax) nbrMax = nbrCount;
                    nbrSum += nbrCount;
                    if (candCount > candMax) candMax = candCount;
                }

                for (int i = 0; i < occupiedCells.Count; i++)
                {
                    int flat = occupiedCells[i];
                    cellHeads[flat] = -1;
                    cellCounts[flat] = 0;
                }

                double nbrAvg = samples > 0 ? nbrSum / (double)samples : double.NaN;
                return new SpatialSample(count, inSpoonCount, centreCount, nbrMax, nbrAvg, candMax, maxCell);
            }
        }

        private sealed class InitialFlowState207
        {
            private Vector4[] positions;
            private Vector4[] velocities;
            private Vector4[] thermal;
            private float[] viscosities;
            private int[] cellHeads;
            private int[] next;
            private int meltSteps;

            public void CaptureOrRestore(WaxFluidSimulation fluid, int preparedSteps)
            {
                if (positions == null)
                {
                    meltSteps = preparedSteps;
                    positions = ReadBuffer<Vector4>(fluid.Positions, fluid.Count);
                    velocities = ReadBuffer<Vector4>(fluid.Velocities, fluid.Count);
                    thermal = ReadBuffer<Vector4>(fluid.ThermalState, fluid.Count);
                    viscosities = ReadBuffer<float>(fluid.Viscosities, fluid.Count);
                    cellHeads = ReadBuffer<int>(fluid.SurfaceCellHeads, fluid.SurfaceCellHeads.count);
                    next = ReadBuffer<int>(fluid.SurfaceNext, fluid.SurfaceNext.count);
                    return;
                }

                Require(preparedSteps == meltSteps && fluid.Count == positions.Length,
                    $"[{Tag207}] 全溶融準備のステップ数または粒子数が既定ランと異なります。");
                // 全溶融直後は前ステップのグリッドが有効なので、粒子と対応するリストも復元する。
                fluid.Positions.SetData(positions);
                fluid.Velocities.SetData(velocities);
                fluid.ThermalState.SetData(thermal);
                fluid.Viscosities.SetData(viscosities);
                fluid.SurfaceCellHeads.SetData(cellHeads);
                fluid.SurfaceNext.SetData(next);
            }

            private static T[] ReadBuffer<T>(ComputeBuffer buffer, int count) where T : struct
            {
                var values = new T[count];
                buffer.GetData(values, 0, 0, count);
                return values;
            }
        }

        private sealed class ConditionResult
        {
            public string Label;
            public StirMode Mode;
            public float ManualSpeedMmPerSec;
            public int ViewportWidth;
            public int ViewportHeight;
            public bool IncludeDemoStageProps;
            public int ParticleCount;
            public float NeighborSupportMm;
            public int MeltSteps;
            public LoadSummary TotalLoad;
            public SpeedSummary TotalSpeed;
            public int SlowestSecond;
            public double SlowestSecondFps = double.NaN;
            public double SlowestSecondP95Ms = double.NaN;
            public SpatialSample StartSpatial;
            public SpatialSample EndSpatial;
            public double MaxCentrePercent = double.NaN;
            public int MaxCentreSecond;
            public int PeakNeighborMax;
            public int PeakNeighborSecond;
            public int PeakMaxCell;
            public int PeakMaxCellSecond;
            public int? RunawayNeighborSecond;
            public int? RunawayMaxCellSecond;
            public int? RunawayStartStep207;
            public int MeasuredSeconds;
            public bool EarlyStopped;
            public int? EarlyStopTriggerSecond;
            public ProbeAccumulator Probes = new();
            public float EndSpoonTemp;
            public float EndWaxTemp;
            public float EndSolidPercent;
            public bool Completed;
        }

        [MenuItem(Menu)]
        public static void Run()
            => StartRun(
                Tag,
                "161 中心集中とカクつき計測",
                Conditions161,
                $"[{Tag}] 計測開始: Fine 0.50mm / 8粒(27,000粒子) / Tenacious / Candle(100℃) / へら→棒 各{StirDurationSeconds}s / {ViewportWidth}x{ViewportHeight}");

        [MenuItem(Menu, true)]
        private static bool CanRun() => activeRun == null && !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(Menu161b)]
        public static void Run161b()
            => StartRun(
                Tag161b,
                "161b 中心集中とカクつき計測（手動＋デモ環境）",
                Conditions161b,
                $"[{Tag161b}] 計測開始: Fine 0.50mm / 8粒(27,000粒子) / Tenacious / Candle(100℃) / 手動{F(WaxFluidDemo.MaxManualStirSpeedMmPerSecond, "F0")}mm/s(0.5s反転往復+円)×2 + デモ{DemoViewportWidth}x{DemoViewportHeight}・自動×2 各{StirDurationSeconds}s / 手動暴走時は開始+{RunawayEarlyStopAfterSeconds}sで早期終了");

        [MenuItem(Menu161b, true)]
        private static bool CanRun161b() => CanRun();

        [MenuItem(Menu161c)]
        public static void Run161c()
            => StartRun(
                Tag161c,
                "161c 攪拌速度しきい値計測（120・180・240）",
                Conditions161c,
                $"[{Tag161c}] 計測開始: Fine 0.50mm / 8粒(27,000粒子) / Tenacious / Candle(100℃) / 手動 {F(ManualSpeed120, "F0")}・{F(ManualSpeed180, "F0")}・{F(ManualSpeed240, "F0")}mm/s(0.5s反転往復+円) × へら/棒 各{StirDurationSeconds}s / {ViewportWidth}x{ViewportHeight} / 暴走しきい値: 近傍>{RunawayNeighborThreshold}, maxCell>{RunawayMaxCellThreshold}（手動暴走時は開始+{RunawayEarlyStopAfterSeconds}sで早期終了）");

        [MenuItem(Menu161c, true)]
        private static bool CanRun161c() => CanRun();

        [MenuItem(Menu207)]
        public static void Run207()
            => StartRun(
                Tag207,
                "207 へら120暴走の切り分け計測",
                Conditions207,
                $"[{Tag207}] 計測開始: 161c 手動120/へら / 全溶融後 各{ShortStirDurationSeconds}s / "
                + $"{F(ShortSampleIntervalSteps * Dt, "F2")}s刻み / 暴走しきい値: 近傍>{RunawayNeighborThreshold} または maxCell>{RunawayMaxCellThreshold}");

        [MenuItem(Menu207, true)]
        private static bool CanRun207() => CanRun();

        private static void StartRun(string tag, string progressTitle, ConditionSpec[] conditions, string startLog)
        {
            if (!CanRun()) return;
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                $"[{tag}] Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{tag}] 流体またはスプーンのシェーダーが見つかりません。");

            Debug.Log(startLog);
            activeRun = RunAllConditions(tag, progressTitle, conditions, shader, lit).GetEnumerator();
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

        private static IEnumerable<object> RunAllConditions(
            string tag,
            string progressTitle,
            ConditionSpec[] conditions,
            ComputeShader shader,
            Shader lit)
        {
            var host = new GameObject($"{tag} 計測カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var lightObject = new GameObject($"{tag} 計測ライト", typeof(Light)) { hideFlags = HideFlags.HideAndDontSave };
            lightObject.transform.SetParent(host.transform, false);
            var stageParent = new GameObject($"{tag} 計測ステージ") { hideFlags = HideFlags.HideAndDontSave };
            ComputeShader solver = null;

            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                var camera = host.GetComponent<Camera>();

                Light key = lightObject.GetComponent<Light>();
                key.type = LightType.Directional;
                key.intensity = 1.35f;
                lightObject.transform.rotation = Quaternion.Euler(48f, -35f, 0f);

                var results = new List<ConditionResult>(conditions.Length);
                var initialState207 = tag == Tag207 ? new InitialFlowState207() : null;
                for (int c = 0; c < conditions.Length; c++)
                {
                    ConditionSpec spec = conditions[c];
                    var result = new ConditionResult
                    {
                        Label = spec.Label,
                        Mode = spec.Mode,
                        ManualSpeedMmPerSec = spec.ManualSpeedMmPerSec,
                        ViewportWidth = spec.ViewportWidth,
                        ViewportHeight = spec.ViewportHeight,
                        IncludeDemoStageProps = spec.IncludeDemoStageProps,
                    };
                    foreach (object step in RunSingleCondition(
                        tag, progressTitle, solver, lit, camera, stageParent.transform,
                        spec, c, conditions.Length, result, initialState207))
                    {
                        yield return step;
                    }
                    if (!result.Completed) yield break;
                    results.Add(result);
                }

                if (tag == Tag207) Log207Summary(results);
                else LogFinalSummary(tag, results);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
                if (stageParent != null) UnityEngine.Object.DestroyImmediate(stageParent);
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private static IEnumerable<object> RunSingleCondition(
            string tag,
            string progressTitle,
            ComputeShader solver,
            Shader lit,
            Camera camera,
            Transform stageParent,
            ConditionSpec spec,
            int conditionIndex,
            int conditionCount,
            ConditionResult result,
            InitialFlowState207 initialState207)
        {
            WaxStirrerShape shape = spec.Shape;
            string label = spec.Label;
            RenderTexture target = null;
            GameObject tray = null;
            Material trayMaterial = null;
            WaxFluidSimulation fluid = null;
            WaxMeltingStage stage = null;
            WaxDensityFieldRenderer density = null;

            try
            {
                target = new RenderTexture(spec.ViewportWidth, spec.ViewportHeight, 24, RenderTextureFormat.ARGB32);
                UniversalRenderPipeline.SingleCameraRequest request = ConfigureCamera(
                    camera, target, spec.ViewportWidth, spec.ViewportHeight, spec.IncludeDemoStageProps);
                Require(RenderPipeline.SupportsRenderRequest(camera, request),
                    $"[{tag}] {label}: URP の描画リクエストに対応していません。");

                if (spec.IncludeDemoStageProps)
                {
                    trayMaterial = new Material(lit);
                    trayMaterial.SetColor("_BaseColor", new Color(0.19f, 0.27f, 0.33f));
                    trayMaterial.SetFloat("_Smoothness", 0.24f);
                    trayMaterial.SetFloat("_Metallic", 0.05f);
                    tray = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    tray.name = "Wax Tray";
                    tray.hideFlags = HideFlags.HideAndDontSave;
                    tray.transform.SetParent(stageParent, false);
                    tray.transform.localPosition = new Vector3(0f, -1f, 0f);
                    tray.transform.localScale = new Vector3(62f, 2f, 62f);
                    tray.GetComponent<Collider>().enabled = false;
                    tray.GetComponent<MeshRenderer>().sharedMaterial = trayMaterial;
                }

                fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
                fluid.Initialize(solver);
                fluid.SetBaseKind(WaxBaseKind.Marble);
                fluid.ResetMelting();
                fluid.SetWaxKind(WaxKind.Tenacious);
                fluid.SetFurnace(WaxFurnace.Candle);
                fluid.SetFluorineSpoon(false);
                fluid.SetSpoonWallAdhesionEnabled(false);
                fluid.SetSpoonSpillEnabled(false);
                fluid.SetContainerWallEnabled(false);
                fluid.SetColorExchange(0f, fluid.ColorStirringExchange);
                fluid.SetBubbleSeed(BubbleSeed);
                fluid.SetStirrerShape(shape);

                stage = new WaxMeltingStage(stageParent, lit, fluid);
                stage.ResetTools();

                var beads = new WaxBeadMelting(fluid.PortionsPerBead)
                {
                    TemperatureLimit = fluid.TemperatureLimit,
                };
                Require(beads.AddBatch(paletteIndices: EightBeadPaletteIndices),
                    $"[{tag}] {label}: 8粒バッチの準備に失敗しました。");
                int expectedParticles = 8 * WaxBeadMelting.FineParticlesPerBead;
                Require(beads.BatchParticleCount == expectedParticles,
                    $"[{tag}] {label}: 粒子数想定外 {beads.BatchParticleCount} != {expectedParticles}");
                stage.BeginBeadDrop(beads);
                beads.Heating = true;

                Func<int, int, int, bool> emit = (bead, first, count) =>
                    stage.Emit(bead, first, count, beads.Temperature, beads);

                density = new WaxDensityFieldRenderer(camera, fluid)
                {
                    Enabled = true,
                    UseMatteRim = true,
                };
                Require(density.Error == null, $"[{tag}] {label}: 密度レンダラーの初期化に失敗しました: {density.Error}");
                density.SetPressedSurface(null, 0f, 0f, fluid.GrooveWidth, 0f);
                density.MatteStamp = Vector4.zero;
                if (spec.IncludeDemoStageProps)
                {
                    density.SetFinish(0.85f, 0.3f, 1f);
                    density.GlitterBrightness = WaxGlitter.DefaultBrightness;
                    density.GlitterTransmissionDepth = WaxGlitter.DefaultTransmissionDepth;
                    density.GlitterAuroraShift = WaxGlitter.DefaultAuroraShift;
                }

                int targetParticleCount = beads.BatchParticleCount;
                result.ParticleCount = targetParticleCount;
                result.NeighborSupportMm = fluid.NeighborSupport;

                float baseProgress = conditionIndex / (float)conditionCount;
                float sliceProgress = 1f / conditionCount;

                // --- フェーズ 1：加熱して全溶融（攪拌オフ） ---
                int meltSteps = 0;
                while ((beads.SolidGrams > 0m || fluid.Count < targetParticleCount) && meltSteps < MaxMeltSteps)
                {
                    int batchLimit = Mathf.Min(MeltStepsPerTick, MaxMeltSteps - meltSteps);
                    for (int i = 0; i < batchLimit && (beads.SolidGrams > 0m || fluid.Count < targetParticleCount); i++)
                    {
                        AdvanceOneStep(fluid, stage, beads, emit, stirrerDriver: null, profilePasses: false);
                        meltSteps++;
                    }
                    float frac = meltSteps / (float)MaxMeltSteps;
                    if (UpdateProgress(
                        progressTitle,
                        $"[{conditionIndex + 1}/{conditionCount} {label}] 全溶融準備中 ({fluid.Count}/{targetParticleCount}粒, {meltSteps}step)",
                        baseProgress + sliceProgress * (0.15f * frac)))
                    {
                        Debug.Log($"[{tag}] {label}: 全溶融準備中に中断しました。");
                        yield break;
                    }
                    yield return null;
                }
                Require(beads.SolidGrams == 0m && fluid.Count == targetParticleCount,
                    $"[{tag}] {label}: {MaxMeltSteps} ステップ以内に全溶融しませんでした (solid={beads.SolidGrams}g, count={fluid.Count}/{targetParticleCount})。");
                result.MeltSteps = meltSteps;

                var positionBuffer = new Vector4[targetParticleCount];
                var spatialGrid = new CpuSpatialGrid(
                    WaxFluidSimulation.GridMin,
                    fluid.GridSize,
                    fluid.NeighborSupport,
                    targetParticleCount);

                if (initialState207 != null)
                {
                    // 全溶融までは全条件共通。既定ランと同じ粒子状態から攪拌を始める。
                    initialState207.CaptureOrRestore(fluid, meltSteps);
                    fluid.SetSpatulaGripForMeasurement(
                        spec.SpatulaGripScale, spec.GripFadeStartNeighbors, spec.GripFadeFloor);
                    foreach (object step in Run207Measurement(
                        progressTitle, spec, fluid, stage, beads, emit, spatialGrid, positionBuffer,
                        conditionIndex, conditionCount, result))
                    {
                        yield return step;
                    }
                    yield break;
                }

                // --- 開始時 (t=00s) スナップショット ---
                fluid.ReadThermalSummary(false);
                fluid.Positions.GetData(positionBuffer, 0, 0, fluid.Count);
                SpatialSample startSpatial = spatialGrid.Measure(
                    positionBuffer, fluid.Count, fluid.SpoonToWorld.inverse, SampleParticleCount);
                result.StartSpatial = startSpatial;
                result.MaxCentrePercent = startSpatial.CentrePercent;
                result.MaxCentreSecond = 0;
                result.PeakNeighborMax = startSpatial.NeighborMax;
                result.PeakNeighborSecond = 0;
                result.PeakMaxCell = startSpatial.MaxCellCount;
                result.PeakMaxCellSecond = 0;
                if (startSpatial.NeighborMax > RunawayNeighborThreshold) result.RunawayNeighborSecond = 0;
                if (startSpatial.MaxCellCount > RunawayMaxCellThreshold) result.RunawayMaxCellSecond = 0;

                string startModeText = spec.Mode == StirMode.Auto
                    ? spec.Mode.ToString()
                    : $"{spec.Mode}({F(spec.ManualSpeedMmPerSec, "F0")}mm/s)";

                Debug.Log(
                    $"[{tag} {label} t=00s] 全溶融完了(meltSteps={meltSteps}) | "
                    + $"条件={spec.ViewportWidth}x{spec.ViewportHeight} mode={startModeText} demoProps={spec.IncludeDemoStageProps} | "
                    + $"温度 スプーン={F(beads.SpoonTemperature, "F1")}℃ 蝋平均={F(fluid.Temperature, "F1")}℃ 固化={F(fluid.SolidFraction * 100f, "F1")}% | "
                    + $"中心(r<={F(CentreRadiusMm, "F0")}mm)={startSpatial.CentreCount}/{startSpatial.InSpoonCount}({F(startSpatial.CentrePercent, "F1")}%) | "
                    + $"近傍(標本{SampleParticleCount},h={F(fluid.NeighborSupport, "F2")}mm) max={startSpatial.NeighborMax} avg={F(startSpatial.NeighborAvg, "F1")}(candMax={startSpatial.CandidateMax},maxCell={startSpatial.MaxCellCount})");

                // --- フェーズ 2：攪拌 30 秒間の計測 ---
                float maxManualRadius = WaxFluidSimulation.SpoonRadius - fluid.ActiveStirrerMaxRadius;
                var stirrerDriver = new StirrerDriver(spec.Mode, maxManualRadius, spec.ManualSpeedMmPerSec);
                var secLoad = new LoadAccumulator();
                var totalLoad = new LoadAccumulator();
                var secSpeed = new SpeedAccumulator();
                var totalSpeed = new SpeedAccumulator();
                var frameWatch = new Stopwatch();
                var probeWatch = new Stopwatch();

                int stirSteps = 0;
                int nextSampleSecond = 1;
                bool pendingSecondSample = false;
                double accumulator = 0.0;
                double lastFrameWallSeconds = FrameBudgetBaseDelta;

                while (stirSteps < StirDurationSteps || nextSampleSecond <= StirDurationSeconds)
                {
                    if (pendingSecondSample)
                    {
                        pendingSecondSample = false;
                        int sec = nextSampleSecond;
                        nextSampleSecond++;

                        LoadSummary secSummary = secLoad.Summarize();
                        secLoad.Clear();
                        SpeedSummary secSpeedSummary = secSpeed.Summarize();
                        secSpeed.Clear();
                        if (!double.IsNaN(secSummary.AvgFps)
                            && (double.IsNaN(result.SlowestSecondFps) || secSummary.AvgFps < result.SlowestSecondFps))
                        {
                            result.SlowestSecond = sec;
                            result.SlowestSecondFps = secSummary.AvgFps;
                            result.SlowestSecondP95Ms = secSummary.FrameP95Ms;
                        }

                        // frameWatch 外で中心集中・近傍数計測（CPU 空間グリッド）
                        int count = fluid.Count;
                        fluid.Positions.GetData(positionBuffer, 0, 0, count);
                        SpatialSample spatial = spatialGrid.Measure(
                            positionBuffer, count, fluid.SpoonToWorld.inverse, SampleParticleCount);

                        if (!double.IsNaN(spatial.CentrePercent)
                            && (double.IsNaN(result.MaxCentrePercent) || spatial.CentrePercent > result.MaxCentrePercent))
                        {
                            result.MaxCentrePercent = spatial.CentrePercent;
                            result.MaxCentreSecond = sec;
                        }
                        if (spatial.NeighborMax > result.PeakNeighborMax)
                        {
                            result.PeakNeighborMax = spatial.NeighborMax;
                            result.PeakNeighborSecond = sec;
                        }
                        if (spatial.MaxCellCount > result.PeakMaxCell)
                        {
                            result.PeakMaxCell = spatial.MaxCellCount;
                            result.PeakMaxCellSecond = sec;
                        }
                        if (!result.RunawayNeighborSecond.HasValue && spatial.NeighborMax > RunawayNeighborThreshold)
                        {
                            result.RunawayNeighborSecond = sec;
                        }
                        if (!result.RunawayMaxCellSecond.HasValue && spatial.MaxCellCount > RunawayMaxCellThreshold)
                        {
                            result.RunawayMaxCellSecond = sec;
                        }
                        result.EndSpatial = spatial;
                        result.MeasuredSeconds = sec;

                        // 別 Tick で step 時間内訳プローブ（lastFrameWallSeconds と accumulator を汚染しない）
                        ProbeSample probe = RunPassProbe(
                            fluid, stage, beads, emit, stirrerDriver, camera, request, target, probeWatch);
                        result.Probes.Record(probe);
                        if (stirSteps < StirDurationSteps) stirSteps += 2;

                        Debug.Log(
                            $"[{tag} {label} t={sec:D2}s] "
                            + $"frames={secSummary.Frames} frameAvg={F(secSummary.FrameAvgMs, "F2")}ms frameP95={F(secSummary.FrameP95Ms, "F2")}ms "
                            + $"steps/f={F(secSummary.StepAvg, "F2")}(max={secSummary.StepMax},cap{MaxStepsPerFrame}={secSummary.CappedCount}/{secSummary.Frames}) | "
                            + $"道具速度(mm/s) avg={F(secSpeedSummary.AvgMmPerSec, "F1")} max={F(secSpeedSummary.MaxMmPerSec, "F1")} | "
                            + $"中心(r<={F(CentreRadiusMm, "F0")}mm)={spatial.CentreCount}/{spatial.InSpoonCount}({F(spatial.CentrePercent, "F1")}%) | "
                            + $"近傍(標本{SampleParticleCount}) max={spatial.NeighborMax} avg={F(spatial.NeighborAvg, "F1")}(candMax={spatial.CandidateMax},maxCell={spatial.MaxCellCount}) | "
                            + $"step(ms) 非分割={F(probe.UnsplitStepMs, "F2")} pass計={F(probe.PassSumMs, "F2")}"
                            + $"(PBF={F(probe.DensityPbfMs, "F2")} 粘度={F(probe.ViscosityMs, "F2")} 温度={F(probe.TemperatureMs, "F2")} 混色={F(probe.ColorExchangeMs, "F2")} 他={F(probe.OtherPhysicsMs, "F2")}) "
                            + $"描画={F(probe.RenderFrameMs, "F2")}");

                        if (spec.Mode == StirMode.ManualThrash
                            && result.RunawayNeighborSecond.HasValue
                            && result.RunawayMaxCellSecond.HasValue)
                        {
                            int bothRunawaySecond = Math.Max(
                                result.RunawayNeighborSecond.Value,
                                result.RunawayMaxCellSecond.Value);
                            if (sec >= bothRunawaySecond + RunawayEarlyStopAfterSeconds && sec < StirDurationSeconds)
                            {
                                result.EarlyStopped = true;
                                result.EarlyStopTriggerSecond = bothRunawaySecond;
                                Debug.Log(
                                    $"[{tag} {label} t={sec:D2}s] 暴走開始(近傍>{RunawayNeighborThreshold}=t={result.RunawayNeighborSecond.Value:D2}s, "
                                    + $"maxCell>{RunawayMaxCellThreshold}=t={result.RunawayMaxCellSecond.Value:D2}s)から{RunawayEarlyStopAfterSeconds}s経過したため条件を早期終了しました。");
                                break;
                            }
                        }

                        if (UpdateProgress(
                            progressTitle,
                            $"[{conditionIndex + 1}/{conditionCount} {label}] 計測 {sec}/{StirDurationSeconds}s",
                            baseProgress + sliceProgress * (0.15f + 0.85f * (sec / (float)StirDurationSeconds))))
                        {
                            Debug.Log($"[{tag}] {label}: 計測中に中断しました (t={sec}s)。");
                            yield break;
                        }
                        yield return null;
                        continue;
                    }

                    if (stirSteps >= StirDurationSteps) break;

                    double effectiveDelta = Math.Max(FrameBudgetBaseDelta, lastFrameWallSeconds);
                    accumulator = Math.Min(accumulator + effectiveDelta, MaxStepsPerFrame * (double)Dt);
                    int stepsThisFrame = 0;

                    frameWatch.Restart();
                    while (accumulator >= Dt && stirSteps < StirDurationSteps)
                    {
                        float toolSpeed = AdvanceOneStep(fluid, stage, beads, emit, stirrerDriver, profilePasses: false);
                        secSpeed.Record(toolSpeed);
                        totalSpeed.Record(toolSpeed);
                        accumulator -= Dt;
                        stepsThisFrame++;
                        stirSteps++;
                    }
                    RunFrameReadbacksAndRender(fluid, stage, beads, camera, request, target);
                    frameWatch.Stop();

                    double frameMs = frameWatch.Elapsed.TotalMilliseconds;
                    lastFrameWallSeconds = frameWatch.Elapsed.TotalSeconds;
                    if (stepsThisFrame > 0)
                    {
                        secLoad.Record(stepsThisFrame, frameMs);
                        totalLoad.Record(stepsThisFrame, frameMs);
                    }

                    if (nextSampleSecond <= StirDurationSeconds && stirSteps >= nextSampleSecond * StepsPerSecond)
                    {
                        pendingSecondSample = true;
                    }

                    float stirFrac = stirSteps / (float)StirDurationSteps;
                    if (UpdateProgress(
                        progressTitle,
                        $"[{conditionIndex + 1}/{conditionCount} {label}] 攪拌中 {stirSteps * Dt:F1}/{StirDurationSeconds}s ({stepsThisFrame}step, {frameMs:F1}ms)",
                        baseProgress + sliceProgress * (0.15f + 0.85f * stirFrac)))
                    {
                        Debug.Log($"[{tag}] {label}: 攪拌計測中に中断しました。");
                        yield break;
                    }
                    yield return null;
                }

                fluid.ReadThermalSummary(false);
                result.TotalLoad = totalLoad.Summarize();
                result.TotalSpeed = totalSpeed.Summarize();
                result.EndSpoonTemp = beads.SpoonTemperature;
                result.EndWaxTemp = fluid.Temperature;
                result.EndSolidPercent = fluid.SolidFraction * 100f;
                result.Completed = true;
            }
            finally
            {
                if (fluid != null) fluid.ProfileStepPasses = false;
                density?.Dispose();
                stage?.Dispose();
                fluid?.Dispose();
                if (tray != null) UnityEngine.Object.DestroyImmediate(tray);
                if (trayMaterial != null) UnityEngine.Object.DestroyImmediate(trayMaterial);
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }
            }
        }

        private static IEnumerable<object> Run207Measurement(
            string progressTitle,
            ConditionSpec spec,
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Func<int, int, int, bool> emit,
            CpuSpatialGrid spatialGrid,
            Vector4[] positionBuffer,
            int conditionIndex,
            int conditionCount,
            ConditionResult result)
        {
            float maxManualRadius = WaxFluidSimulation.SpoonRadius - fluid.ActiveStirrerMaxRadius;
            var stirrerDriver = new StirrerDriver(spec.Mode, maxManualRadius, spec.ManualSpeedMmPerSec);
            fluid.ReadThermalSummary(false);

            // 物理ステップ数で採取時刻を固定し、全条件で同じ軌道を 360 ステップ進める。
            for (int sampleStep = 0; sampleStep <= ShortStirDurationSteps; sampleStep += ShortSampleIntervalSteps)
            {
                if (sampleStep > 0)
                {
                    for (int i = 0; i < ShortSampleIntervalSteps; i++)
                    {
                        AdvanceOneStep(fluid, stage, beads, emit, stirrerDriver, profilePasses: false);
                    }
                }

                int count = fluid.Count;
                fluid.Positions.GetData(positionBuffer, 0, 0, count);
                SpatialSample spatial = spatialGrid.Measure(
                    positionBuffer, count, fluid.SpoonToWorld.inverse, SampleParticleCount);
                if (sampleStep == 0) result.StartSpatial = spatial;
                result.EndSpatial = spatial;
                result.PeakNeighborMax = Math.Max(result.PeakNeighborMax, spatial.NeighborMax);
                result.PeakMaxCell = Math.Max(result.PeakMaxCell, spatial.MaxCellCount);
                if (!double.IsNaN(spatial.CentrePercent)
                    && (double.IsNaN(result.MaxCentrePercent) || spatial.CentrePercent > result.MaxCentrePercent))
                {
                    result.MaxCentrePercent = spatial.CentrePercent;
                }
                if (!result.RunawayStartStep207.HasValue
                    && (spatial.NeighborMax > RunawayNeighborThreshold || spatial.MaxCellCount > RunawayMaxCellThreshold))
                {
                    result.RunawayStartStep207 = sampleStep;
                }

                string time = F(sampleStep * Dt, "F2");
                Debug.Log($"[{Tag207} {spec.Label} t={time}s] "
                    + $"近傍max(標本{SampleParticleCount})={spatial.NeighborMax} maxCell={spatial.MaxCellCount} "
                    + $"中心={spatial.CentreCount}/{spatial.InSpoonCount}({F(spatial.CentrePercent, "F1")}%)");

                float progress = (conditionIndex + 0.15f + 0.85f * sampleStep / ShortStirDurationSteps) / conditionCount;
                if (UpdateProgress(progressTitle,
                    $"[{conditionIndex + 1}/{conditionCount} {spec.Label}] 計測 {time}/{ShortStirDurationSeconds}s", progress))
                {
                    Debug.Log($"[{Tag207}] {spec.Label}: 計測中に中断しました (t={time}s)。");
                    yield break;
                }
                yield return null;
            }

            result.MeasuredSeconds = ShortStirDurationSeconds;
            result.Completed = true;
        }

        private static void Log207Summary(List<ConditionResult> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[{Tag207} まとめ] 近傍標本={SampleParticleCount}粒 / 中心半径={F(CentreRadiusMm, "F0")}mm / "
                + $"暴走開始=近傍>{RunawayNeighborThreshold} または maxCell>{RunawayMaxCellThreshold} / "
                + $"0〜{ShortStirDurationSeconds}sのピーク（{F(ShortSampleIntervalSteps * Dt, "F2")}s刻み）");
            foreach (ConditionResult r in results)
            {
                string onset = r.RunawayStartStep207.HasValue
                    ? $"t={F(r.RunawayStartStep207.Value * Dt, "F2")}s" : "なし";
                sb.AppendLine($"[{Tag207} まとめ] {r.Label} | 暴走開始={onset} | "
                    + $"近傍maxピーク={r.PeakNeighborMax} maxCellピーク={r.PeakMaxCell} 中心比ピーク={F(r.MaxCentrePercent, "F1")}% | "
                    + $"t=0s (近傍max={r.StartSpatial.NeighborMax} maxCell={r.StartSpatial.MaxCellCount} 中心比={F(r.StartSpatial.CentrePercent, "F1")}%, meltSteps={r.MeltSteps}) | "
                    + $"t={r.MeasuredSeconds}s (近傍max={r.EndSpatial.NeighborMax} maxCell={r.EndSpatial.MaxCellCount} 中心比={F(r.EndSpatial.CentrePercent, "F1")}%)");
            }
            sb.AppendLine($"[{Tag207} まとめ] 環境: GPU={SystemInfo.graphicsDeviceName} / API={SystemInfo.graphicsDeviceType} / Unity={Application.unityVersion}");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static float AdvanceOneStep(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Func<int, int, int, bool> emit,
            StirrerDriver stirrerDriver,
            bool profilePasses)
        {
            beads.Step(Dt, fluid.Kind, emit);
            stage.StepBeadDrop(beads, Dt);
            fluid.SetSpoonTemperature(beads.SpoonTemperature);
            float toolSpeedMmPerSec;
            if (stirrerDriver != null)
            {
                toolSpeedMmPerSec = stirrerDriver.Step(stage);
            }
            else
            {
                stage.StepStirrer(false, StirringSpeed);
                toolSpeedMmPerSec = 0f;
            }
            fluid.ProfileStepPasses = profilePasses;
            try
            {
                fluid.Step(false, RaisedHeight, 0f);
            }
            finally
            {
                fluid.ProfileStepPasses = false;
            }
            return toolSpeedMmPerSec;
        }

        private static void RunFrameReadbacksAndRender(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Camera camera,
            UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target)
        {
            fluid.UpdatePouredCount();
            fluid.UpdateColorTotals();
            fluid.UpdateThermalSummary(false);
            fluid.UpdateBubbleSummary();
            stage.Update(true, beads);
            RenderPipeline.SubmitRenderRequest(camera, request);
            SyncTexture(target);
        }

        private static ProbeSample RunPassProbe(
            WaxFluidSimulation fluid,
            WaxMeltingStage stage,
            WaxBeadMelting beads,
            Func<int, int, int, bool> emit,
            StirrerDriver stirrerDriver,
            Camera camera,
            UniversalRenderPipeline.SingleCameraRequest request,
            RenderTexture target,
            Stopwatch watch)
        {
            // 非分割 1 step（GPU 完了待ち込み）
            watch.Restart();
            AdvanceOneStep(fluid, stage, beads, emit, stirrerDriver, profilePasses: false);
            SyncBuffer(fluid.Positions);
            watch.Stop();
            double unsplitMs = watch.Elapsed.TotalMilliseconds;

            // パス分割 1 step（#if UNITY_EDITOR フックで各パスを同期計測）
            AdvanceOneStep(fluid, stage, beads, emit, stirrerDriver, profilePasses: true);
            WaxFluidSimulation.StepPassTiming timing = fluid.LastStepPassTiming;

            // 描画 1 frame（GPU 完了待ち込み）
            stage.Update(true, beads);
            watch.Restart();
            RenderPipeline.SubmitRenderRequest(camera, request);
            SyncTexture(target);
            watch.Stop();
            double renderMs = watch.Elapsed.TotalMilliseconds;

            return new ProbeSample(unsplitMs, timing, renderMs);
        }

        private static void LogFinalSummary(string tag, List<ConditionResult> results)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[{tag} まとめ] 条件: Fine 0.50mm / 8粒(27,000粒) / Tenacious / Candle(100℃) / 各{StirDurationSeconds}s / ortho={F(CameraOrthoSize, "F0")} / 近傍標本=均等抽出{SampleParticleCount}粒 / 手動暴走時は開始+{RunawayEarlyStopAfterSeconds}sで早期終了");
            for (int i = 0; i < results.Count; i++)
            {
                ConditionResult r = results[i];
                LoadSummary l = r.TotalLoad;
                SpeedSummary sp = r.TotalSpeed;
                ProbeAccumulator p = r.Probes;
                string modeDesc = r.Mode == StirMode.Auto
                    ? $"自動{F(StirringSpeed, "F2")}rad/s"
                    : $"手動上限{F(r.ManualSpeedMmPerSec, "F0")}mm/s(0.5s反転往復+円)";
                string demoDesc = r.IncludeDemoStageProps ? "デモprops+HDR" : "計測環境";
                string earlyStopText = r.EarlyStopped
                    ? $" / 早期終了(t={r.MeasuredSeconds:D2}s/{StirDurationSeconds}s, 暴走開始t={r.EarlyStopTriggerSecond.Value:D2}s+{RunawayEarlyStopAfterSeconds}s)"
                    : string.Empty;
                sb.AppendLine(
                    $"[{tag} まとめ] [{r.Label}] ({r.ViewportWidth}x{r.ViewportHeight}, {modeDesc}, {demoDesc}) FPS相当={F(l.AvgFps, "F1")}(frameAvg={F(l.FrameAvgMs, "F2")}ms, p95={F(l.FrameP95Ms, "F2")}ms, 最遅1s帯 t={r.SlowestSecond:D2}s:{F(r.SlowestSecondFps, "F1")}fps/p95={F(r.SlowestSecondP95Ms, "F2")}ms) / "
                    + $"steps/f avg={F(l.StepAvg, "F2")} max={l.StepMax}(cap{MaxStepsPerFrame}={l.CappedCount}/{l.Frames}) / frames={l.Frames} / "
                    + $"道具実効速度(mm/s): avg={F(sp.AvgMmPerSec, "F1")} max={F(sp.MaxMmPerSec, "F1")}{earlyStopText}");
                sb.AppendLine(
                    $"[{tag} まとめ] [{r.Label}] 中心粒子比(r<={F(CentreRadiusMm, "F0")}mm): {F(r.StartSpatial.CentrePercent, "F1")}% → {F(r.EndSpatial.CentrePercent, "F1")}% (最大 {F(r.MaxCentrePercent, "F1")}% @t={r.MaxCentreSecond:D2}s) / "
                    + $"近傍数最大(標本{SampleParticleCount},h={F(r.NeighborSupportMm, "F2")}mm): {r.StartSpatial.NeighborMax} → {r.EndSpatial.NeighborMax} (ピーク {r.PeakNeighborMax} @t={r.PeakNeighborSecond:D2}s) / "
                    + $"maxCell: {r.StartSpatial.MaxCellCount} → {r.EndSpatial.MaxCellCount} (ピーク {r.PeakMaxCell} @t={r.PeakMaxCellSecond:D2}s) / "
                    + $"暴走開始: 近傍>{RunawayNeighborThreshold}={FormatOnsetSecond(r.RunawayNeighborSecond)}, maxCell>{RunawayMaxCellThreshold}={FormatOnsetSecond(r.RunawayMaxCellSecond)}");
                sb.AppendLine(
                    $"[{tag} まとめ] [{r.Label}] step時間平均(N={p.Count}回, ms): 非分割={F(p.AvgUnsplitMs, "F2")} pass計={F(p.AvgPassSumMs, "F2")} "
                    + $"(PBF={F(p.AvgDensityMs, "F2")} 粘度={F(p.AvgViscosityMs, "F2")} 温度={F(p.AvgTemperatureMs, "F2")} 混色={F(p.AvgColorMs, "F2")} 他={F(p.AvgOtherMs, "F2")}) 描画={F(p.AvgRenderMs, "F2")} / "
                    + $"終了時状態: スプーン={F(r.EndSpoonTemp, "F1")}℃ 蝋平均={F(r.EndWaxTemp, "F1")}℃ 固化={F(r.EndSolidPercent, "F1")}%");
            }
            sb.AppendLine(
                $"[{tag} まとめ一覧] 条件 | FPS相当 | frameAvg(ms) | frameP95(ms) | cap{MaxStepsPerFrame} | 道具実効avg/max(mm/s) | 近傍maxピーク | maxCellピーク | PBF平均(ms) | 暴走開始(近傍>{RunawayNeighborThreshold}) | 暴走開始(maxCell>{RunawayMaxCellThreshold}) | 計測時間");
            for (int i = 0; i < results.Count; i++)
            {
                ConditionResult r = results[i];
                LoadSummary l = r.TotalLoad;
                SpeedSummary sp = r.TotalSpeed;
                ProbeAccumulator p = r.Probes;
                string durationText = r.EarlyStopped ? $"{r.MeasuredSeconds:D2}s(早期終了)" : $"{r.MeasuredSeconds:D2}s";
                sb.AppendLine(
                    $"[{tag} まとめ一覧] {r.Label} | {F(l.AvgFps, "F1")} | {F(l.FrameAvgMs, "F2")} | {F(l.FrameP95Ms, "F2")} | "
                    + $"{l.CappedCount}/{l.Frames} | {F(sp.AvgMmPerSec, "F1")}/{F(sp.MaxMmPerSec, "F1")} | "
                    + $"{r.PeakNeighborMax}(@t={r.PeakNeighborSecond:D2}s) | {r.PeakMaxCell}(@t={r.PeakMaxCellSecond:D2}s) | "
                    + $"{F(p.AvgDensityMs, "F2")} | {FormatOnsetSecond(r.RunawayNeighborSecond)} | {FormatOnsetSecond(r.RunawayMaxCellSecond)} | {durationText}");
            }
            sb.AppendLine($"[{tag} まとめ] 環境: GPU={SystemInfo.graphicsDeviceName} / API={SystemInfo.graphicsDeviceType} / Unity={Application.unityVersion}");
            Debug.Log(sb.ToString().TrimEnd());
        }

        private static string FormatOnsetSecond(int? sec)
            => sec.HasValue ? $"t={sec.Value:D2}s" : "なし";

        private static void SyncBuffer(ComputeBuffer buffer)
        {
            AsyncGPUReadbackRequest req = AsyncGPUReadback.Request(buffer, 16, 0);
            req.WaitForCompletion();
        }

        private static void SyncTexture(RenderTexture rt)
        {
            AsyncGPUReadbackRequest req = AsyncGPUReadback.Request(rt, 0, 0, 1, 0, 1, 0, 1);
            req.WaitForCompletion();
        }

        private static UniversalRenderPipeline.SingleCameraRequest ConfigureCamera(
            Camera camera,
            RenderTexture target,
            int width,
            int height,
            bool demoMode)
        {
            camera.orthographic = true;
            camera.orthographicSize = CameraOrthoSize;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 200f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.065f, 0.081f, 0.105f);
            camera.allowHDR = demoMode;
            camera.aspect = width / (float)height;
            camera.transform.position = new Vector3(58f, 52f, -72f);
            camera.transform.LookAt(new Vector3(0f, 5f, 0f));
            return new UniversalRenderPipeline.SingleCameraRequest { destination = target };
        }

        private static bool UpdateProgress(string progressTitle, string info, float progress)
        {
            if (Application.isBatchMode) return false;
            return EditorUtility.DisplayCancelableProgressBar(progressTitle, info, Mathf.Clamp01(progress));
        }

        private static double PercentileSorted(List<double> sorted, double q)
        {
            int n = sorted.Count;
            if (n == 0) return double.NaN;
            int idx = Mathf.Clamp((int)Math.Ceiling(n * q) - 1, 0, n - 1);
            return sorted[idx];
        }

        private static string F(double value, string format)
            => double.IsNaN(value) ? "NA" : value.ToString(format, CultureInfo.InvariantCulture);
    }
}
#endif
