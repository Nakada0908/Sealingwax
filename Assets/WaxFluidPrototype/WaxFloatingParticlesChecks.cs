#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目184: 注ぎ後に宙に静止する蝋粒子が残らないことを Tick 駆動で検証する。
    public static class WaxFloatingParticlesChecks
    {
        private const string Menu = "シーリングワックス/検証/個別チェック/184 空中静止粒子";
        private const string Tag = "184 空中静止粒子";
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const int ChunkSteps = 12;
        private const float StaticSpeedThreshold = 0.5f; // mm/s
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

                if (reportProgress != null && reportProgress("冷却中の空中液滴を検証中", 0.05f)) yield break;
                bool dropletPassed = false;
                foreach (object frame in CheckCoolingMidAirDroplet(fluid, stage, ok => dropletPassed = ok, onJudgmentLine))
                {
                    if (reportProgress != null && reportProgress("冷却中の空中液滴を検証中", 0.15f)) yield break;
                    yield return frame;
                }

                if (reportProgress != null && reportProgress("固化池上の複数空中滴を検証中", 0.30f)) yield break;
                bool multiPassed = false;
                foreach (object frame in CheckMultiDropletAboveSolidPool(fluid, ok => multiPassed = ok, onJudgmentLine))
                {
                    if (reportProgress != null && reportProgress("固化池上の複数空中滴を検証中", 0.45f)) yield break;
                    yield return frame;
                }

                if (reportProgress != null && reportProgress("冷却注ぎ通しを検証中", 0.55f)) yield break;
                bool fullPourPassed = false;
                foreach (object frame in CheckFullCoolingPour(fluid, stage, ok => fullPourPassed = ok, onJudgmentLine))
                {
                    if (reportProgress != null && reportProgress("冷却注ぎ通しを検証中", 0.75f)) yield break;
                    yield return frame;
                }

                if (reportProgress != null && reportProgress("接地固化・スプーン回帰を検証中", 0.85f)) yield break;
                bool regressionPassed = false;
                foreach (object frame in CheckGroundedAndSpoonRegression(fluid, ok => regressionPassed = ok, onJudgmentLine))
                {
                    if (reportProgress != null && reportProgress("接地固化・スプーン回帰を検証中", 0.95f)) yield break;
                    yield return frame;
                }

                bool longBranchPassed = CheckLongGroundedBranch(solver, onJudgmentLine);
                bool boundaryPassed = CheckSupportBoundary(onJudgmentLine);
                bool allPassed = dropletPassed && multiPassed && fullPourPassed && regressionPassed
                    && longBranchPassed && boundaryPassed;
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
                UnityEngine.Object.DestroyImmediate(parent);
                UnityEngine.Object.DestroyImmediate(solver);
            }
        }

        private static IEnumerable<object> CheckCoolingMidAirDroplet(
            WaxFluidSimulation fluid, WaxMeltingStage stage, Action<bool> done, Action<string> onJudgmentLine)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Tenacious);
            stage.ResetTools();
            fluid.SetSpoonTemperature(52f);
            fluid.SetSpoonPose(75f, 0f);

            float spacing = fluid.ParticleSpacing;
            var drop = BuildDroplet(new Vector3(0f, 10f, 0f), spacing, w: 1f);
            float startTemp = fluid.SolidificationTemperature + 0.2f;
            Require(fluid.TryAppendParticles(drop, drop.Length, null, startTemp),
                $"[{Tag}] 空中液滴を準備できません。");

            for (int step = 1; step <= 360; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == 0) yield return null;
            }
            fluid.SetSpoonPose(0f, 0f);
            for (int step = 1; step <= 120; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == 0) yield return null;
            }

            int totalFloating = CountFloatingStaticParticles(fluid, out int pouredFloating, out int spoonFloating, out float maxFloatingY);
            Vector4[] positions = Positions(fluid);
            float maxY = float.NegativeInfinity;
            int solidCount = 0;
            Vector4[] thermal = Thermal(fluid);
            for (int i = 0; i < positions.Length; i++)
            {
                maxY = Mathf.Max(maxY, positions[i].y);
                if (thermal[i].z > 0.5f) solidCount++;
            }
            bool landedNearTray = maxY <= WaxFluidSimulation.DomainMin.y + fluid.CollisionRadius + 3f * spacing;
            bool passed = pouredFloating == 0 && totalFloating == 0 && landedNearTray;
            done(Report(passed,
                $"冷却空中液滴(12粒子, {startTemp:F1}℃): 空中静止粒子数={totalFloating}(池={pouredFloating},スプーン={spoonFloating}), "
                + $"maxY={maxY:F2}mm, maxFloatingY={maxFloatingY:F2}mm, solid={solidCount}/{positions.Length}",
                onJudgmentLine));
        }

        private static IEnumerable<object> CheckMultiDropletAboveSolidPool(
            WaxFluidSimulation fluid, Action<bool> done, Action<string> onJudgmentLine)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Tenacious);
            float spacing = fluid.ParticleSpacing;
            float radius = fluid.CollisionRadius;

            var particles = new List<Vector4>();
            for (int layer = 0; layer < 2; layer++)
            for (int z = -2; z <= 2; z++)
            for (int x = -2; x <= 2; x++)
                particles.Add(new Vector4(x * spacing, WaxFluidSimulation.DomainMin.y + radius + layer * spacing, z * spacing, 1f));
            int poolCount = particles.Count;

            particles.Add(new Vector4(-4f, 6f, 0f, 1f));
            particles.Add(new Vector4(-4f + spacing, 6f, 0f, 1f));
            particles.Add(new Vector4(4f, 8f, 0f, 1f));
            particles.Add(new Vector4(4f + spacing, 8f, 0f, 1f));
            particles.AddRange(BuildDroplet(new Vector3(0f, 12f, 0f), spacing, w: 1f));

            Vector4[] initial = particles.ToArray();
            Require(fluid.TryAppendParticles(initial, initial.Length, null, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), $"[{Tag}] 固化池＋複数空中滴を準備できません。");
            fluid.Reset();

            for (int step = 1; step <= 360; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == 0) yield return null;
            }

            int totalFloating = CountFloatingStaticParticles(fluid, out int pouredFloating, out int spoonFloating, out float maxFloatingY);
            Vector4[] finalPos = Positions(fluid);
            float poolMaxDrift = 0f;
            for (int i = 0; i < poolCount; i++)
                poolMaxDrift = Mathf.Max(poolMaxDrift, Vector3.Distance(initial[i], finalPos[i]));
            bool passed = pouredFloating == 0 && totalFloating == 0 && poolMaxDrift <= 0.001f;
            done(Report(passed,
                $"固化池上の複数空中滴(2粒子×2＋12粒子): 空中静止粒子数={totalFloating}(池={pouredFloating},スプーン={spoonFloating}), "
                + $"maxFloatingY={maxFloatingY:F2}mm, 池最大移動={poolMaxDrift:F5}mm",
                onJudgmentLine));
        }

        private static IEnumerable<object> CheckFullCoolingPour(
            WaxFluidSimulation fluid, WaxMeltingStage stage, Action<bool> done, Action<string> onJudgmentLine)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Tenacious);
            stage.ResetTools();
            float spoonTemp = fluid.TemperatureLimit;
            float waxTemp = WaxThermalModel.SpoonEquilibrium(spoonTemp);
            fluid.SetSpoonTemperature(spoonTemp);
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, waxTemp),
                    $"[{Tag}] 注ぎ通し用のビーズ {bead + 1} を生成できません。");

            // 冷却しながら注ぐ（スプーンは 0.2/s で冷え、約4.69秒で壁際が固化温度に到達する）
            fluid.SetSpoonPose(75f, 0f);
            for (int step = 1; step <= 600; step++)
            {
                spoonTemp = WaxThermalModel.AmbientTemperature
                    + (spoonTemp - WaxThermalModel.AmbientTemperature) * Mathf.Exp(-WaxThermalModel.SpoonCoolingExchange * Step);
                fluid.SetSpoonTemperature(spoonTemp);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == 0) yield return null;
            }
            fluid.SetSpoonPose(0f, 0f);
            const int settlingSteps = 300;
            var previousPositions = new Vector4[fluid.Count];
            for (int step = 1; step <= settlingSteps; step++)
            {
                spoonTemp = WaxThermalModel.AmbientTemperature
                    + (spoonTemp - WaxThermalModel.AmbientTemperature) * Mathf.Exp(-WaxThermalModel.SpoonCoolingExchange * Step);
                fluid.SetSpoonTemperature(spoonTemp);
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step == settlingSteps - ChunkSteps)
                    fluid.Positions.GetData(previousPositions, 0, 0, previousPositions.Length);
                if (step % ChunkSteps == 0) yield return null;
            }

            int poured = fluid.ReadPouredCount();
            int totalFloating = CountFloatingStaticParticles(fluid, out int pouredFloating, out int spoonFloating,
                out float maxFloatingY, previousPositions, onJudgmentLine);
            bool passed = poured > 0 && pouredFloating == 0 && spoonFloating == 0 && totalFloating == 0;
            done(Report(passed,
                $"冷却注ぎ通し(5ビーズ, 75°×5s→0°×2.5s): 流出={poured}/{fluid.Count}, "
                + $"空中静止粒子数={totalFloating}(池={pouredFloating},スプーン={spoonFloating}), "
                + $"maxFloatingY={maxFloatingY:F2}mm, 終スプーン温度={spoonTemp:F1}℃",
                onJudgmentLine));
        }

        private static IEnumerable<object> CheckGroundedAndSpoonRegression(
            WaxFluidSimulation fluid, Action<bool> done, Action<string> onJudgmentLine)
        {
            float spacing = fluid.ParticleSpacing;
            float radius = fluid.CollisionRadius;

            // 1) 接地6層ブロック＋張り出しは完全不動
            var blockList = new List<Vector4>();
            for (int y = 0; y < 6; y++)
            for (int z = 0; z <= 1; z++)
            for (int x = 0; x <= 1; x++)
                blockList.Add(new Vector4(x * spacing, WaxFluidSimulation.DomainMin.y + radius + y * spacing, z * spacing, 1f));
            blockList.Add(new Vector4(2f * spacing, WaxFluidSimulation.DomainMin.y + radius + spacing, 0f, 1f));
            Vector4[] blockInitial = blockList.ToArray();

            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Tenacious);
            Require(fluid.TryAppendParticles(blockInitial, blockInitial.Length, null, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), $"[{Tag}] 接地ブロックを準備できません。");
            fluid.Reset();
            for (int step = 1; step <= 120; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == 0) yield return null;
            }
            Vector4[] blockAfter = Positions(fluid);
            float blockMaxDrift = 0f;
            for (int i = 0; i < blockInitial.Length; i++)
                blockMaxDrift = Mathf.Max(blockMaxDrift, Vector3.Distance(blockInitial[i], blockAfter[i]));

            // 2) スプーン底に接する固化粒子は剛体追従し、ボウル上方3mmの固化粒子はボウル底へ落下する
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Tenacious);
            fluid.SetSpoonTemperature(WaxThermalModel.AmbientTemperature);
            Vector3 attachedLocal = new(4f, SpoonFloorLocal(4f, 0f, radius), 0f);
            Vector3 detachedLocal = new(0f, SpoonFloorLocal(0f, 0f, radius) + 3f, 0f);
            Vector3 attachedWorld = fluid.SpoonToWorld.MultiplyPoint3x4(attachedLocal);
            Vector3 detachedWorld = fluid.SpoonToWorld.MultiplyPoint3x4(detachedLocal);
            Require(fluid.TryAppendParticles(new[]
            {
                new Vector4(attachedWorld.x, attachedWorld.y, attachedWorld.z, 0f),
                new Vector4(detachedWorld.x, detachedWorld.y, detachedWorld.z, 0f)
            }, 2, null, WaxThermalModel.AmbientTemperature), $"[{Tag}] スプーン内固化テスト粒子を準備できません。");

            fluid.SetSpoonPose(30f, 2f);
            Vector3 expectedAttached = fluid.SpoonToWorld.MultiplyPoint3x4(attachedLocal);
            Vector4[] moved = Positions(fluid);
            float rigidError = Vector3.Distance(expectedAttached, moved[0]);
            for (int step = 1; step <= 120; step++)
            {
                fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                if (step % ChunkSteps == 0) yield return null;
            }
            Vector4[] afterSpoon = Positions(fluid);
            float holdError = Vector3.Distance(expectedAttached, afterSpoon[0]);
            int spoonFloatingTotal = CountFloatingStaticParticles(fluid, out int spoonPouredFloating, out int spoonContainedFloating, out _);
            int spoonPouredCount = fluid.ReadPouredCount();
            bool passed = blockMaxDrift == 0f
                && rigidError < 0.001f && holdError < 0.001f
                && spoonFloatingTotal == 0 && spoonPouredFloating == 0 && spoonContainedFloating == 0
                && spoonPouredCount == 0 && afterSpoon[1].w < 0.5f;
            done(Report(passed,
                $"接地・スプーン回帰: 接地ブロック最大移動={blockMaxDrift:F6}mm, 剛体追従誤差={rigidError:F5}mm, 保持誤差={holdError:F5}mm, "
                + $"スプーン空中静止粒子数={spoonFloatingTotal}(池={spoonPouredFloating},スプーン={spoonContainedFloating}), 誤流出={spoonPouredCount}",
                onJudgmentLine));
        }

        private static bool CheckLongGroundedBranch(ComputeShader shader, Action<string> onJudgmentLine)
        {
            using var fluid = new WaxFluidSimulation(WaxParticleResolution.Fine);
            fluid.Initialize(shader);
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Tenacious);
            float radius = fluid.CollisionRadius;
            float pitch = 0.75f * fluid.NeighborSupport;
            // Each particle has only its immediate neighbors in range. The foot
            // is the sole anchor, and the low branch is excluded by the floating-static check.
            const int edges = 64;
            var initial = new Vector4[edges + 1];
            initial[0] = new Vector4(-24f, radius, 0f, 1f);
            for (int i = 1; i <= edges; i++)
                initial[i] = new Vector4(-24f + (i - 1) * pitch, radius + pitch, 0f, 1f);
            Require(fluid.TryAppendParticles(initial, initial.Length, null, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), $"[{Tag}] Fine 長枝を準備できません。");
            fluid.Reset();
            fluid.SetThermalFrozenForMeasurement(true);

            // The first Step after Reset rebuilds the support grid. The next Step
            // must actually traverse the entire branch before predicting motion.
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            SameAll(initial, Positions(fluid), $"[{Tag}] Fine 長枝の初期状態が変化しました。");
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            Vector3Int solidDispatch = fluid.ReadSolidSupportDispatchForCheck();
            Vector4[] after = Positions(fluid);
            float maxDrift = 0f;
            for (int i = 0; i < initial.Length; i++)
                maxDrift = Mathf.Max(maxDrift, Vector3.Distance(initial[i], after[i]));
            float tipDrift = Vector3.Distance(initial[edges], after[edges]);

            // Remelt one bridge particle, keeping the rest solid. Support must be
            // computed afresh; the distal branch should fall while the foot stays fixed.
            const int bridge = 8;
            Vector4[] thermal = Thermal(fluid);
            thermal[bridge].x = fluid.RemeltingTemperature + 1f;
            thermal[bridge].z = 0f;
            fluid.ThermalState.SetData(thermal, 0, 0, thermal.Length);
            fluid.SetThermalFrozenForMeasurement(true);
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            Vector4[] cut = Positions(fluid);
            float rootDrift = 0f;
            for (int i = 0; i < bridge; i++)
                rootDrift = Mathf.Max(rootDrift, Vector3.Distance(after[i], cut[i]));
            float cutTipDrop = after[edges].y - cut[edges].y;
            bool branchPassed = Report(maxDrift <= 0.001f && rootDrift <= 0.001f && cutTipDrop > 0.001f,
                $"Fine 長枝({edges}辺): 最大移動={maxDrift:F6}mm, 末端移動={tipDrift:F6}mm, "
                + $"橋の再加熱後 接地側移動={rootDrift:F6}mm, 末端落下={cutTipDrop:F6}mm", onJudgmentLine);

            fluid.SetAllParticleTemperaturesForDebug(fluid.RemeltingTemperature + 1f);
            fluid.SetThermalFrozenForMeasurement(true);
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            Vector3Int liquidDispatch = fluid.ReadSolidSupportDispatchForCheck();

            // One solid in the final, partially occupied group must restore the
            // whole particle range immediately after a liquid-only step.
            thermal = Thermal(fluid);
            thermal[edges].x = WaxThermalModel.AmbientTemperature;
            thermal[edges].z = 1f;
            fluid.ThermalState.SetData(thermal, 0, 0, thermal.Length);
            fluid.SetThermalFrozenForMeasurement(true);
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            Vector3Int restoredDispatch = fluid.ReadSolidSupportDispatchForCheck();
            bool dispatchPassed = Report(solidDispatch == new Vector3Int(2, 1, 1)
                && liquidDispatch == new Vector3Int(0, 1, 1) && restoredDispatch == solidDispatch,
                $"187B 支持伝播グループ数: 固体={solidDispatch}, 液体のみ={liquidDispatch}, 再固化={restoredDispatch}", onJudgmentLine);
            return branchPassed && dispatchPassed;
        }

        private static bool CheckSupportBoundary(Action<string> onJudgmentLine)
        {
            const int edges = 65;
            const float pitch = 0.75f;
            const float support = 1f;
            bool passed = true;
            foreach (bool bent in new[] { false, true })
            {
                var points = new Vector4[edges + 1];
                var thermal = new Vector4[points.Length];
                var contained = new bool[points.Length];
                var supported = new bool[points.Length];
                var queue = new Queue<int>();
                for (int i = 0; i <= edges; i++)
                {
                    int vertical = bent ? Mathf.Min(32, i) : i;
                    points[i] = new Vector4((i - vertical) * pitch, vertical * pitch, 0f, 1f);
                    thermal[i].z = 1f;
                }
                supported[0] = true;
                queue.Enqueue(0);
                PropagateSupport(points, thermal, contained, support * support, supported, queue);
                bool boundary = !supported[edges];
                for (int i = 0; i < edges; i++) boundary &= supported[i];
                passed &= Report(boundary,
                    $"193-3 {(bent ? "L字" : "直線")}65辺: 64辺までは支持、65辺目は保証外で重力落下", onJudgmentLine);
            }
            return passed;
        }

        private static Vector4[] BuildDroplet(Vector3 origin, float spacing, float w)
        {
            var list = new List<Vector4>(12);
            for (int ix = 0; ix < 2; ix++)
            for (int iy = 0; iy < 2; iy++)
            for (int iz = -1; iz <= 1; iz++)
                list.Add(new Vector4(origin.x + ix * spacing, origin.y + iy * spacing, origin.z + iz * spacing, w));
            return list.ToArray();
        }

        private static float SpoonFloorLocal(float x, float z, float radius)
        {
            float r2 = x * x + z * z;
            float k = WaxFluidSimulation.SpoonCurvature;
            return WaxMeltingStage.Floor(x, z) + radius * Mathf.Sqrt(1f + 4f * k * k * r2);
        }

        private static void PropagateSupport(Vector4[] positions, Vector4[] thermal, bool[] contained,
            float supportSq, bool[] supported, Queue<int> queue)
        {
            // Synchronous GPU propagation advances by at most one edge per pass.
            for (int pass = 0; pass < WaxFluidSimulation.SolidSupportPropagationPasses && queue.Count > 0; pass++)
            {
                int frontier = queue.Count;
                for (int i = 0; i < frontier; i++)
                {
                    int current = queue.Dequeue();
                    Vector3 curPos = positions[current];
                    for (int next = 0; next < positions.Length; next++)
                    {
                        if (supported[next] || thermal[next].z <= 0.5f || contained[next] != contained[current]) continue;
                        Vector3 delta = (Vector3)positions[next] - curPos;
                        if (delta.sqrMagnitude >= supportSq) continue;
                        supported[next] = true;
                        queue.Enqueue(next);
                    }
                }
            }
        }

        private static int CountFloatingStaticParticles(
            WaxFluidSimulation fluid, out int pouredFloating, out int spoonFloating, out float maxFloatingY,
            Vector4[] previousPositions = null, Action<string> onJudgmentLine = null)
        {
            pouredFloating = 0;
            spoonFloating = 0;
            maxFloatingY = 0f;
            int count = fluid.Count;
            if (count == 0)
            {
                if (previousPositions != null)
                    ReportFloatingClassification(fluid, Array.Empty<Vector4>(), Array.Empty<Vector4>(),
                        previousPositions, new List<int>(), onJudgmentLine);
                return 0;
            }

            var positions = new Vector4[count];
            var velocities = new Vector4[count];
            var thermal = new Vector4[count];
            fluid.Positions.GetData(positions, 0, 0, count);
            fluid.Velocities.GetData(velocities, 0, 0, count);
            fluid.ThermalState.GetData(thermal, 0, 0, count);

            bool spoonActive = fluid.SpoonActive;
            Matrix4x4 worldToSpoon = fluid.SpoonToWorld.inverse;
            float radius = fluid.CollisionRadius;
            float spacing = fluid.ParticleSpacing;
            float supportSq = fluid.NeighborSupport * fluid.NeighborSupport;
            float floorY = WaxFluidSimulation.DomainMin.y + radius;
            float rimLimit = WaxFluidSimulation.SpoonRadius - radius;

            var supported = new bool[count];
            var contained = new bool[count];
            var localY = new float[count];
            var spoonFloorY = new float[count];
            var queue = new Queue<int>();

            for (int i = 0; i < count; i++)
            {
                bool inSpoon = spoonActive && positions[i].w < 0.5f;
                contained[i] = inSpoon;
                if (inSpoon)
                {
                    Vector3 local = worldToSpoon.MultiplyPoint3x4(positions[i]);
                    localY[i] = local.y;
                    spoonFloorY[i] = SpoonFloorLocal(local.x, local.z, radius);
                    if (thermal[i].z > 0.5f && new Vector2(local.x, local.z).magnitude <= rimLimit + 0.01f
                        && local.y <= spoonFloorY[i] + 0.25f * spacing)
                    {
                        supported[i] = true;
                        queue.Enqueue(i);
                    }
                }
                else if (thermal[i].z > 0.5f && positions[i].y <= floorY + 0.001f)
                {
                    supported[i] = true;
                    queue.Enqueue(i);
                }
            }

            PropagateSupport(positions, thermal, contained, supportSq, supported, queue);

            var candidates = previousPositions != null ? new List<int>() : null;
            for (int i = 0; i < count; i++)
            {
                float speed = new Vector3(velocities[i].x, velocities[i].y, velocities[i].z).magnitude;
                if (speed >= StaticSpeedThreshold || supported[i]) continue;
                // 液体は支持グラフの対象外（伝播は固体のみ）で、池の表面で静止している液体を
                // 「空中静止」と数えてしまう。項目184 の対象は空中で固まって止まった滴＝固体だけなので、
                // 液体の候補は数えない（2026-12-23 の分類計測で候補239件が全て液体・下に液体ありと確定）。
                if (thermal[i].z <= 0.5f) continue;
                if (contained[i])
                {
                    if (localY[i] > spoonFloorY[i] + 2f * spacing)
                    {
                        spoonFloating++;
                        maxFloatingY = Mathf.Max(maxFloatingY, positions[i].y);
                        candidates?.Add(i);
                    }
                }
                else if (positions[i].y > floorY + 2f * spacing)
                {
                    pouredFloating++;
                    maxFloatingY = Mathf.Max(maxFloatingY, positions[i].y);
                    candidates?.Add(i);
                }
            }
            if (candidates != null)
                ReportFloatingClassification(fluid, positions, thermal, previousPositions, candidates, onJudgmentLine);
            return pouredFloating + spoonFloating;
        }

        [Flags]
        private enum DirectContact
        {
            None = 0,
            Solid = 1,
            Liquid = 2,
            Surface = 4
        }

        private static void ReportFloatingClassification(WaxFluidSimulation fluid, Vector4[] positions,
            Vector4[] thermal, Vector4[] previousPositions, List<int> candidates, Action<string> onJudgmentLine)
        {
            float spacing = fluid.ParticleSpacing;
            float radius = fluid.CollisionRadius;
            float supportSq = fluid.NeighborSupport * fluid.NeighborSupport;
            float floorY = WaxFluidSimulation.DomainMin.y + radius;
            float rimLimit = WaxFluidSimulation.SpoonRadius - radius;
            Matrix4x4 worldToSpoon = fluid.SpoonToWorld.inverse;
            float displacementThreshold = StaticSpeedThreshold * ChunkSteps * Step;
            // 固体/液体 × 直下の接触フラグの組合せ × 実変位が静止閾値内/外。
            var counts = new int[2, (int)(DirectContact.Solid | DirectContact.Liquid | DirectContact.Surface) + 1, 2];
            foreach (int i in candidates)
            {
                Vector3 position = positions[i];
                DirectContact contact = DirectContact.None;
                for (int j = 0; j < positions.Length; j++)
                {
                    if (j == i || positions[j].w >= WaxFluidSimulation.OutsideTrayParticle) continue;
                    Vector3 delta = position - (Vector3)positions[j];
                    float horizontalSq = delta.x * delta.x + delta.z * delta.z;
                    if (delta.y <= 0f || horizontalSq > spacing * spacing || delta.sqrMagnitude >= supportSq) continue;
                    contact |= thermal[j].z > 0.5f ? DirectContact.Solid : DirectContact.Liquid;
                }
                if (position.y >= WaxFluidSimulation.DomainMin.y && position.y <= floorY + 0.001f)
                    contact |= DirectContact.Surface;
                if (fluid.SpoonActive)
                {
                    Vector3 local = worldToSpoon.MultiplyPoint3x4(position);
                    if (new Vector2(local.x, local.z).magnitude <= rimLimit + 0.01f
                        && local.y >= WaxMeltingStage.Floor(local.x, local.z)
                        && local.y <= SpoonFloorLocal(local.x, local.z, radius) + 0.25f * spacing)
                        contact |= DirectContact.Surface;
                }

                int phase = thermal[i].z > 0.5f ? 0 : 1;
                int movement = Vector3.Distance(position, previousPositions[i]) < displacementThreshold ? 0 : 1;
                counts[phase, (int)contact, movement]++;
            }

            var phases = new List<string>();
            for (int phase = 0; phase < counts.GetLength(0); phase++)
            {
                int total = 0;
                var contacts = new List<string>();
                for (int contact = 0; contact < counts.GetLength(1); contact++)
                {
                    int stationary = counts[phase, contact, 0];
                    int moving = counts[phase, contact, 1];
                    total += stationary + moving;
                    contacts.Add($"{(DirectContact)contact}={stationary}/{moving}");
                }
                phases.Add($"{(phase == 0 ? "固体" : "液体")}={total}[{string.Join(" | ", contacts)}]");
            }
            string line = $"[184 分類] 冷却注ぎ通し: 候補={candidates.Count}, "
                + $"実変位({ChunkSteps}step/{ChunkSteps * Step:F2}s, <{displacementThreshold:F3}mm)=静止/移動, {string.Join(", ", phases)}";
            onJudgmentLine?.Invoke(line);
            Debug.Log(line);
        }

        private static Vector4[] Thermal(WaxFluidSimulation fluid)
        {
            var data = new Vector4[fluid.Count];
            fluid.ThermalState.GetData(data, 0, 0, data.Length);
            return data;
        }

        private static bool Report(bool passed, string detail, Action<string> onJudgmentLine)
        {
            string line = $"[{Tag}] {(passed ? "PASS" : "FAIL")} {detail}";
            onJudgmentLine?.Invoke(line);
            if (passed) Debug.Log(line);
            else Debug.LogError(line);
            return passed;
        }
    }

    internal sealed partial class WaxFluidSimulation
    {
        internal Vector3Int ReadSolidSupportDispatchForCheck()
        {
            var args = new uint[3];
            solidSupportDispatch.GetData(args);
            return new Vector3Int((int)args[0], (int)args[1], (int)args[2]);
        }
    }
}
#endif
