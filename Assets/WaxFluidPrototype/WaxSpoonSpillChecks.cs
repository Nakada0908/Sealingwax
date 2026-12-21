#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目147: スプーンこぼれトグルの受け入れ計測 4 点を Tick 駆動で検証する。
    public static class WaxSpoonSpillChecks
    {
        private const string Menu = "シーリングワックス/検証/147 スプーンこぼれ";
        private const string Tag = "147 スプーンこぼれ";
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const float HotTemperature = 95f;
        private const float MaxSpoonTiltDegrees = 75f;
        private const float SpoonTiltDegreesPerSecond = 80f;
        private const float OutwardPushSpeed = 200f;
        private const float WeakStirSpeed = 20f;
        private const int ChunkSteps = 12;
        private static IEnumerator<object> trials;

        internal static bool IsRunning => trials != null;

        [MenuItem(Menu)]
        public static void Run()
        {
            if (!CanRun()) return;
            Require(SystemInfo.supportsComputeShaders, $"[{Tag}] Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");
            trials = RunTrials(shader, lit).GetEnumerator();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        internal static IEnumerable<object> RunCore(
            Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders, $"[{Tag}] Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, $"[{Tag}] 流体またはスプーンのシェーダーが見つかりません。");
            foreach (object frame in RunTrials(shader, lit, onJudgmentLine, reportProgress))
                yield return frame;
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() =>
            trials == null
            && !WaxConsolidatedChecks.IsRunning
            && !EditorApplication.isPlayingOrWillChangePlaymode;

        private static void Tick()
        {
            try
            {
                if (!trials.MoveNext()) Stop();
            }
            catch (Exception error)
            {
                Stop();
                Debug.LogException(error);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) Stop();
        }

        private static void Stop()
        {
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            trials?.Dispose();
            trials = null;
        }

        private static IEnumerable<object> RunTrials(
            ComputeShader shader, Shader lit,
            Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            ComputeShader solver = UnityEngine.Object.Instantiate(shader);
            var parent = new GameObject($"{Tag} 検証用") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                using var fluid = new WaxFluidSimulation();
                fluid.Initialize(solver);
                using var stage = new WaxMeltingStage(parent.transform, lit, fluid);
                bool previousContainerWall = fluid.ContainerWallEnabled;
                bool previousSpoonSpill = fluid.SpoonSpillEnabled;
                bool defaultOff = !previousContainerWall && !previousSpoonSpill;
                if (!previousContainerWall)
                {
                    fluid.SetContainerWallEnabled(true);
                    Debug.Log($"[{Tag}] 壁 ON 前提の検証のため容器の壁を一時的に ON に切り替えました（元の値={previousContainerWall}）。");
                }
                try
                {
                    if (reportProgress != null && reportProgress("OFF 回帰を検証中", 0.05f)) yield break;
                    bool offPassed = false;
                    foreach (object frame in CheckOffRegression(fluid, stage, defaultOff, ok => offPassed = ok, onJudgmentLine))
                    {
                        if (reportProgress != null && reportProgress("OFF 回帰を検証中", 0.15f)) yield break;
                        yield return frame;
                    }

                    if (reportProgress != null && reportProgress("ON 非該当ケースを検証中", 0.30f)) yield break;
                    bool nonTriggerPassed = false;
                    foreach (object frame in CheckOnNonTriggerCases(fluid, stage, ok => nonTriggerPassed = ok, onJudgmentLine))
                    {
                        if (reportProgress != null && reportProgress("ON 非該当ケースを検証中", 0.40f)) yield break;
                        yield return frame;
                    }

                    if (reportProgress != null && reportProgress("ON 離脱・着地を検証中", 0.55f)) yield break;
                    bool spillAndLandPassed = false;
                    foreach (object frame in CheckOnSpillAndLanding(fluid, stage, ok => spillAndLandPassed = ok, onJudgmentLine))
                    {
                        if (reportProgress != null && reportProgress("ON 離脱・着地を検証中", 0.65f)) yield break;
                        yield return frame;
                    }

                    if (reportProgress != null && reportProgress("膜の時計分離を検証中", 0.78f)) yield break;
                    bool filmClockPassed = false;
                    foreach (object frame in CheckFilmClockSeparation(fluid, stage, ok => filmClockPassed = ok, onJudgmentLine))
                    {
                        if (reportProgress != null && reportProgress("膜の時計分離を検証中", 0.90f)) yield break;
                        yield return frame;
                    }

                    bool allPassed = offPassed && nonTriggerPassed && spillAndLandPassed && filmClockPassed;
                    if (!allPassed)
                    {
                        string failLine = $"{Tag} FAIL。各測定値はコンソールを参照してください。";
                        onJudgmentLine?.Invoke(failLine);
                        Require(false, failLine);
                    }
                    string passLine = $"{Tag} PASS";
                    onJudgmentLine?.Invoke(passLine);
                    Debug.Log(passLine);
                }
                finally
                {
                    if (fluid.ContainerWallEnabled != previousContainerWall)
                    {
                        fluid.SetContainerWallEnabled(previousContainerWall);
                        Debug.Log($"[{Tag}] 容器の壁を元の設定（{previousContainerWall}）に復旧しました。");
                    }
                    if (fluid.SpoonSpillEnabled != previousSpoonSpill)
                    {
                        fluid.SetSpoonSpillEnabled(previousSpoonSpill);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
                UnityEngine.Object.DestroyImmediate(solver);
            }
        }

        private static IEnumerable<object> CheckOffRegression(
            WaxFluidSimulation fluid, WaxMeltingStage stage, bool defaultOff, Action<bool> done,
            Action<string> onJudgmentLine = null)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetContainerWallEnabled(true);
            fluid.SetSpoonSpillEnabled(false);
            stage.ResetTools();
            float spoonTemp = fluid.TemperatureLimit;
            fluid.SetSpoonTemperature(spoonTemp);
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
            {
                Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, HotTemperature),
                    $"[{Tag}] OFF 回帰用のビーズ {bead + 1} を生成できません。");
            }
            for (int step = 0; step < 60; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == ChunkSteps - 1) yield return null;
            }

            float maxRadius = WaxFluidSimulation.SpoonRadius - fluid.ActiveStirrerMaxRadius;
            Vector2 stirTarget = new(maxRadius, 0f);
            const float angularSpeed = 2f * Mathf.PI * 10f;
            for (int step = 1; step <= 120; step++)
            {
                float angle = angularSpeed * (step * Step);
                Vector2 desired = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * maxRadius;
                Vector2 clamped = WaxFluidDemo.ClampStirDisplacement(
                    desired - stirTarget, Step, WaxFluidDemo.MaxManualStirSpeedMmPerSecond);
                stirTarget += clamped;
                Vector3 stirVelocity = new(clamped.x / Step, 0f, clamped.y / Step);
                stage.StepManualStirrer(stirTarget, stirVelocity);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == 0) yield return null;
            }
            int poolTotal = fluid.ReadPouredCount();
            int poolNormal = fluid.NormalPouredCount;
            int poolSpilled = fluid.SpilledCount;
            bool poolAllInside = AllParticlesInside(fluid);

            // 縁越え直前の高位置粒子を外向きに強く押しても OFF なら流出ゼロ
            PrepareSingleSpillTrial(fluid, stage, spillEnabled: false, out Vector3 targetLocal);
            fluid.SetStirrer(true, new Vector3(targetLocal.x, 8f, targetLocal.z), new Vector3(OutwardPushSpeed, 0f, 0f));
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            int pushTotal = fluid.ReadPouredCount();
            int pushNormal = fluid.NormalPouredCount;
            int pushSpilled = fluid.SpilledCount;
            bool pushAllInside = AllParticlesInside(fluid);

            bool passed = defaultOff
                && poolTotal == 0 && poolNormal == 0 && poolSpilled == 0 && poolAllInside
                && pushTotal == 0 && pushNormal == 0 && pushSpilled == 0 && pushAllInside;
            done(Report(passed,
                $"OFF 回帰: 既定OFF={defaultOff}、強攪拌120step流出={poolTotal}(通常={poolNormal},こぼれ={poolSpilled},全w<0.5={poolAllInside})、"
                + $"縁高外向き強押流出={pushTotal}(通常={pushNormal},こぼれ={pushSpilled},全w<0.5={pushAllInside})",
                onJudgmentLine));
        }

        private static IEnumerable<object> CheckOnNonTriggerCases(
            WaxFluidSimulation fluid, WaxMeltingStage stage, Action<bool> done,
            Action<string> onJudgmentLine = null)
        {
            float limit = WaxFluidSimulation.SpoonRadius - fluid.CollisionRadius;
            float rimHeight = PlusXRimHeight();
            float highY = rimHeight + WaxFluidSimulation.SpillRimHeightMargin + 0.8f;

            // 1) 静置（棒 OFF & 棒 ON・速度ゼロ）
            int stillOff = RunSingleProbe(fluid, stage, new Vector3(limit - 0.3f, highY, 0f),
                stirrerActive: false, Vector3.zero, steps: 20);
            int stillZeroVel = RunSingleProbe(fluid, stage, new Vector3(limit - 0.3f, highY, 0f),
                stirrerActive: true, Vector3.zero, steps: 20);

            // 2) 弱攪拌（半径方向速度が閾値未満）+ 通常自動攪拌の5ビーズプール
            int weakPush = RunSingleProbe(fluid, stage, new Vector3(limit - 0.05f, highY, 0f),
                stirrerActive: true, new Vector3(WeakStirSpeed, 0f, 0f), steps: 5);

            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetContainerWallEnabled(true);
            stage.ResetTools();
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
            {
                Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, HotTemperature),
                    $"[{Tag}] 弱攪拌プール用のビーズ {bead + 1} を生成できません。");
            }
            for (int step = 0; step < 120; step++)
            {
                stage.StepStirrer(true, WaxFluidDemo.DefaultStirringSpeed);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == ChunkSteps - 1) yield return null;
            }
            int weakPool = fluid.ReadPouredCount();

            // 3) 縁未満（高さ不足・半径不足）
            int belowRimHeight = RunSingleProbe(fluid, stage, new Vector3(limit - 0.4f, rimHeight, 0f),
                stirrerActive: true, new Vector3(OutwardPushSpeed, 0f, 0f), steps: 1);
            int insideRimRadius = RunSingleProbe(fluid, stage, new Vector3(10f, highY, 0f),
                stirrerActive: true, new Vector3(OutwardPushSpeed, 0f, 0f), steps: 1);

            // 4) 内向き移動（縁付近・縁外側から中心方向へ）
            int inwardFromInside = RunSingleProbe(fluid, stage, new Vector3(limit - 0.1f, highY, 0f),
                stirrerActive: true, new Vector3(-OutwardPushSpeed, 0f, 0f), steps: 1);
            int inwardFromEdge = RunSingleProbe(fluid, stage, new Vector3(limit + 0.2f, highY, 0f),
                stirrerActive: true, new Vector3(-100f, 0f, 0f), steps: 1);

            bool passed = stillOff == 0 && stillZeroVel == 0
                && weakPush == 0 && weakPool == 0
                && belowRimHeight == 0 && insideRimRadius == 0
                && inwardFromInside == 0 && inwardFromEdge == 0;
            done(Report(passed,
                $"ON 非該当: 静置(棒OFF={stillOff},棒速度0={stillZeroVel})、"
                + $"弱攪拌(単粒子{WeakStirSpeed:F0}mm/s={weakPush},通常プール={weakPool})、"
                + $"縁未満(高さ={belowRimHeight},半径={insideRimRadius})、"
                + $"内向き(内側={inwardFromInside},縁外={inwardFromEdge})",
                onJudgmentLine));
        }

        private static IEnumerable<object> CheckOnSpillAndLanding(
            WaxFluidSimulation fluid, WaxMeltingStage stage, Action<bool> done,
            Action<string> onJudgmentLine = null)
        {
            PrepareSingleSpillTrial(fluid, stage, spillEnabled: true, out Vector3 targetLocal);
            Vector3 controlLocal = new(0f, WaxFluidSimulation.SpoonBaseHeight + fluid.CollisionRadius + 0.5f, 0f);
            AppendLocalParticle(fluid, controlLocal);

            // 1ステップだけ外向きに強く押して対象粒子のみ離脱させる
            fluid.SetStirrer(true, new Vector3(targetLocal.x, 8f, targetLocal.z), new Vector3(OutwardPushSpeed, 0f, 0f));
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);

            int exitTotal = fluid.ReadPouredCount();
            int exitNormal = fluid.NormalPouredCount;
            int exitSpilled = fluid.SpilledCount;
            Vector4[] afterExit = Positions(fluid);
            bool targetExitedOnce = afterExit[0].w >= 0.5f;
            bool controlStayedAtExit = afterExit[1].w < 0.5f;

            // 攪拌を止めて落下・着地を待つ（最大240ステップ＝2秒）
            fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
            float floorThreshold = WaxFluidSimulation.DomainMin.y + fluid.CollisionRadius + 0.1f;
            bool landed = false;
            int landedStep = -1;
            Vector4[] finalPos = afterExit;
            for (int step = 1; step <= 240; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == 0 || step == 240)
                {
                    finalPos = Positions(fluid);
                    if (!landed && finalPos[0].y <= floorThreshold)
                    {
                        landed = true;
                        landedStep = step;
                    }
                    yield return null;
                }
            }

            int finalTotal = fluid.ReadPouredCount();
            int finalNormal = fluid.NormalPouredCount;
            int finalSpilled = fluid.SpilledCount;
            bool controlStayedAtEnd = finalPos[1].w < 0.5f;

            bool passed = exitTotal == 1 && exitSpilled == 1 && exitNormal == 0
                && targetExitedOnce && controlStayedAtExit
                && landed && finalTotal == 1 && finalSpilled == 1 && finalNormal == 0
                && finalPos[0].w >= 0.5f && controlStayedAtEnd;
            done(Report(passed,
                $"ON 離脱・着地: 直後={exitTotal}(こぼれ={exitSpilled},通常={exitNormal},target.w={afterExit[0].w:F1},ctrl.w={afterExit[1].w:F1})、"
                + $"最終={finalTotal}(こぼれ={finalSpilled},通常={finalNormal})、"
                + $"着地={landed}(step={landedStep}, y={finalPos[0].y:F3} <= {floorThreshold:F3}mm, ctrl.w={finalPos[1].w:F1})",
                onJudgmentLine));
        }

        private static IEnumerable<object> CheckFilmClockSeparation(
            WaxFluidSimulation fluid, WaxMeltingStage stage, Action<bool> done,
            Action<string> onJudgmentLine = null)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetContainerWallEnabled(true);
            stage.ResetTools();

            var batch = new WaxBeadMelting(fluid.PortionsPerBead);
            Require(batch.AddBatch(), $"[{Tag}] 膜時計検証の仕込みに失敗しました。");
            batch.Heating = true;
            batch.TemperatureLimit = fluid.TemperatureLimit;

            float simulatedTime = 0f;
            Func<int, int, int, bool> emit = (bead, first, count) =>
                stage.Emit(bead, first, count, batch.Temperature, batch);

            // 加熱してスプーン温度 ≥ 90℃ かつ融解粒子が出るまで進める（最大2400ステップ＝20秒）
            for (int step = 1; step <= 2400; step++)
            {
                batch.Step(Step, fluid.Kind, emit);
                fluid.SetSpoonTemperature(batch.SpoonTemperature);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                simulatedTime += Step;
                if (batch.SpoonTemperature >= 90f && fluid.Count > 0) break;
                if (step % ChunkSteps == 0) yield return null;
            }
            Require(batch.SpoonTemperature >= 90f && fluid.Count > 0,
                $"[{Tag}] 加熱フェーズで十分な温度・融解量に到達しませんでした（T={batch.SpoonTemperature:F1}℃, count={fluid.Count}）。");

            // 加熱中・水平のままこぼれを起こす
            float limit = WaxFluidSimulation.SpoonRadius - fluid.CollisionRadius;
            float rimHeight = PlusXRimHeight();
            Vector3 spillLocal = new(limit - 0.3f, rimHeight + WaxFluidSimulation.SpillRimHeightMargin + 0.8f, 0f);
            AppendLocalParticle(fluid, spillLocal);

            float? firstPourAt = null;
            float? spoonTempAtFirstPour = null;
            fluid.SetStirrer(true, new Vector3(spillLocal.x, 8f, spillLocal.z), new Vector3(OutwardPushSpeed, 0f, 0f));
            for (int step = 0; step < 2; step++)
            {
                batch.Step(Step, fluid.Kind, emit);
                fluid.SetSpoonTemperature(batch.SpoonTemperature);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                simulatedTime += Step;
            }
            fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
            int spillCheckTotal = fluid.ReadPouredCount();
            int spillCheckNormal = fluid.NormalPouredCount;
            int spillCheckSpilled = fluid.SpilledCount;
            if (!firstPourAt.HasValue && fluid.NormalPouredCount > 0)
            {
                firstPourAt = simulatedTime;
                spoonTempAtFirstPour = batch.SpoonTemperature;
            }
            WaxSpoonFilm filmBeforePour = WaxSpoonFilm.TryCreate(batch, fluid.Kind, fluid.NormalPouredCount,
                null, firstPourAt, spoonTempAtFirstPour, 147, DateTime.UtcNow, true);
            float spillTemperature = batch.SpoonTemperature;
            bool spillDidNotStartClock = spillCheckSpilled > 0 && spillCheckNormal == 0
                && !firstPourAt.HasValue && !spoonTempAtFirstPour.HasValue && filmBeforePour == null;

            // 加熱を止めて水平で 1.0 秒冷却
            batch.Heating = false;
            float heatingStoppedAt = simulatedTime;
            for (int step = 1; step <= 120; step++)
            {
                batch.Step(Step, fluid.Kind, emit);
                fluid.SetSpoonTemperature(batch.SpoonTemperature);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                simulatedTime += Step;
                if (step % ChunkSteps == 0) yield return null;
            }

            // 80°/s で 75° まで傾け、初回通常注ぎの時刻・温度を記録
            float tilt = 0f;
            for (int step = 1; step <= 1200; step++)
            {
                tilt = Mathf.Min(MaxSpoonTiltDegrees, tilt + SpoonTiltDegreesPerSecond * Step);
                fluid.SetSpoonPose(tilt, 0f);
                batch.Step(Step, fluid.Kind, emit);
                fluid.SetSpoonTemperature(batch.SpoonTemperature);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                simulatedTime += Step;

                fluid.ReadPouredCount();
                if (!firstPourAt.HasValue && fluid.NormalPouredCount > 0)
                {
                    firstPourAt = simulatedTime;
                    spoonTempAtFirstPour = batch.SpoonTemperature;
                    break;
                }
                if (step % ChunkSteps == 0) yield return null;
            }

            int finalTotal = fluid.ReadPouredCount();
            int finalNormal = fluid.NormalPouredCount;
            int finalSpilled = fluid.SpilledCount;
            WaxSpoonFilm filmAfterPour = WaxSpoonFilm.TryCreate(batch, fluid.Kind, fluid.NormalPouredCount,
                heatingStoppedAt, firstPourAt, spoonTempAtFirstPour, 147, DateTime.UtcNow, true);

            bool countsOk = finalNormal > 0 && finalSpilled > 0 && finalTotal == finalNormal + finalSpilled;
            bool clockOk = firstPourAt.HasValue && spoonTempAtFirstPour.HasValue
                && firstPourAt.Value >= heatingStoppedAt + 1.0f - 0.05f
                && spoonTempAtFirstPour.Value < spillTemperature - 1.0f;
            bool filmOk = filmAfterPour != null
                && Mathf.Approximately(filmAfterPour.HeatingStopToFirstPourSeconds, firstPourAt.Value - heatingStoppedAt)
                && Mathf.Approximately(filmAfterPour.SpoonTemperatureAtFirstPour, spoonTempAtFirstPour.Value);
            bool passed = spillDidNotStartClock && countsOk && clockOk && filmOk;

            string firstPourText = firstPourAt.HasValue ? $"{firstPourAt.Value:F3}s" : "NA";
            string firstTempText = spoonTempAtFirstPour.HasValue ? $"{spoonTempAtFirstPour.Value:F2}℃" : "NA";
            done(Report(passed,
                $"膜の時計分離: こぼれ時(total={spillCheckTotal},通常={spillCheckNormal},こぼれ={spillCheckSpilled},T={spillTemperature:F2}℃,時計未開始={spillDidNotStartClock})、"
                + $"加熱停止={heatingStoppedAt:F3}s、本注ぎ後(total={finalTotal},通常={finalNormal},こぼれ={finalSpilled})、"
                + $"初回通常注ぎ={firstPourText}(T={firstTempText})、膜生成={filmAfterPour != null}",
                onJudgmentLine));
        }

        private static float PlusXRimHeight()
            => WaxFluidSimulation.SpoonBaseHeight
                + WaxFluidSimulation.SpoonCurvature * WaxFluidSimulation.SpoonRadius * WaxFluidSimulation.SpoonRadius;

        private static void PrepareSingleSpillTrial(
            WaxFluidSimulation fluid, WaxMeltingStage stage, bool spillEnabled, out Vector3 targetLocal)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetContainerWallEnabled(true);
            if (!spillEnabled) fluid.SetSpoonSpillEnabled(false);
            stage.ResetTools();
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            float limit = WaxFluidSimulation.SpoonRadius - fluid.CollisionRadius;
            float rimHeight = PlusXRimHeight();
            targetLocal = new Vector3(limit - 0.3f, rimHeight + WaxFluidSimulation.SpillRimHeightMargin + 0.8f, 0f);
            AppendLocalParticle(fluid, targetLocal);
        }

        private static int RunSingleProbe(
            WaxFluidSimulation fluid, WaxMeltingStage stage, Vector3 localPos,
            bool stirrerActive, Vector3 stirrerVelocity, int steps)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetContainerWallEnabled(true);
            stage.ResetTools();
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);
            AppendLocalParticle(fluid, localPos);
            fluid.SetStirrer(stirrerActive, new Vector3(localPos.x, 8f, localPos.z), stirrerVelocity);
            for (int step = 0; step < steps; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            }
            return fluid.ReadPouredCount();
        }

        private static void AppendLocalParticle(WaxFluidSimulation fluid, Vector3 localPos)
        {
            Vector3 world = fluid.SpoonToWorld.MultiplyPoint3x4(localPos);
            var positions = new[] { new Vector4(world.x, world.y, world.z, 0f) };
            Require(fluid.TryAppendParticles(positions, 1, temperature: HotTemperature),
                $"[{Tag}] 検証用粒子の追加に失敗しました（local={localPos}）。");
        }

        private static bool AllParticlesInside(WaxFluidSimulation fluid)
        {
            foreach (Vector4 particle in Positions(fluid))
            {
                if (particle.w >= 0.5f) return false;
            }
            return true;
        }

        private static bool Report(bool passed, string measurement, Action<string> onJudgmentLine = null)
        {
            string line = $"[{Tag}] {(passed ? "PASS" : "FAIL")}　{measurement}";
            if (passed) Debug.Log(line);
            else Debug.LogError(line);
            onJudgmentLine?.Invoke(line);
            return passed;
        }
    }
}
#endif
