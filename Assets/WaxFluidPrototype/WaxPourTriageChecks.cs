#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // An observation menu: every run starts with freshly melted, unstirred beads.
    internal static class WaxPourTriageChecks
    {
        private const string Menu = "シーリングワックス/検証/29 注ぎ切り分け";
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const int MeltLimit = 2400;
        private const int PourSteps = 12 * 120;
        private const int TrialSteps = 30 * 120;
        private const int SampleSteps = 12; // 0.1 s
        private const float StoppedSpeed = 0.5f; // mm/s, all particles
        private static IEnumerator<object> trials;

        private readonly struct Result
        {
            internal readonly int Poured;
            internal readonly float Radius;
            internal readonly float? StopSeconds;
            internal readonly float ColorDrift;
            internal readonly float InitialOppositeNeighbors;
            internal readonly float OppositeNeighbors;

            internal Result(int poured, float radius, float? stopSeconds, float colorDrift,
                float initialOppositeNeighbors, float oppositeNeighbors)
            {
                Poured = poured;
                Radius = radius;
                StopSeconds = stopSeconds;
                ColorDrift = colorDrift;
                InitialOppositeNeighbors = initialOppositeNeighbors;
                OppositeNeighbors = oppositeNeighbors;
            }
        }

        [MenuItem(Menu)]
        internal static void Run()
        {
            if (!CanRun()) return;
            Require(SystemInfo.supportsComputeShaders, "29 Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "29 流体またはスプーンのシェーダーが見つかりません。");
            trials = RunTrials(shader, lit).GetEnumerator();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem(Menu, true)]
        private static bool CanRun() => trials == null && !EditorApplication.isPlayingOrWillChangePlaymode;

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

        private static IEnumerable<object> RunTrials(ComputeShader shader, Shader lit)
        {
            // A private shader instance keeps the menu's temporary uniforms out of other simulations.
            ComputeShader solver = UnityEngine.Object.Instantiate(shader);
            try
            {
                using var fluid = new WaxFluidSimulation();
                fluid.Initialize(solver);
                using var stage = new WaxMeltingStage(null, lit, fluid);
                try
                {
                    var summary = new StringBuilder("[29 まとめ] 注ぎ切り分け（合否なし）\n");
                    summary.AppendLine("1.5g、80°/sで75°まで傾け12秒時点で水平戻し。半径=着地粒子の重心からの最大水平距離(mm)、静止=傾け始めから全粒子が0.5mm/s以下を0.5秒連続で満たす時刻（上限30秒）。");
                    foreach (WaxKind kind in new[] { WaxKind.Runny, WaxKind.Tenacious })
                    foreach (float damping in new[] { 0.45f, 0.90f })
                    foreach (float retention in new[] { 0.98f, 0.68f })
                    {
                        Result result = default;
                        foreach (object frame in Measure(fluid, stage, kind, damping, retention,
                                     WaxParticleColor.DefaultDiffusion, false, value => result = value))
                            yield return frame;
                        summary.AppendLine(FormattableString.Invariant(
                            $"{kind} damping={damping:F2} retention={retention:F2}: 注ぎ={result.Poured}粒子 半径={result.Radius:F2}mm 静止={FormatTime(result.StopSeconds)}"));
                    }
                    Debug.Log(summary.ToString().TrimEnd());

                    var colorSummary = new StringBuilder("[29 色比較] 2色ビーズを未撹拌で溶かして注ぐ（合否なし）\n");
                    colorSummary.AppendLine("Runny、damping=0.45、retention=0.98。色変化=融解直後の同一粒子からの平均RGB距離。異色隣接率=初期色が異なる粒子を近傍に持つ割合（融解直後のスプーン内→着地後）。");
                    foreach (float diffusion in new[] { WaxParticleColor.DefaultDiffusion, 0f })
                    {
                        Result result = default;
                        foreach (object frame in Measure(fluid, stage, WaxKind.Runny, 0.45f, 0.98f,
                                     diffusion, true, value => result = value))
                            yield return frame;
                        colorSummary.AppendLine(FormattableString.Invariant(
                            $"拡散={diffusion:F3}: 注ぎ={result.Poured}粒子 静止={FormatTime(result.StopSeconds)} 色変化={result.ColorDrift:F5} 異色隣接率={result.InitialOppositeNeighbors:P1}→{result.OppositeNeighbors:P1}"));
                    }
                    Debug.Log(colorSummary.ToString().TrimEnd());
                }
                finally
                {
                    fluid.ResetMelting();
                    fluid.SetWaxKind(WaxKind.Tenacious);
                    fluid.SetSpoonCorrectionDamping(0.45f);
                    fluid.SetFreshFloorRetention(WaxFluidSimulation.DefaultFreshFloorRetention);
                    fluid.SetColorExchange(WaxParticleColor.DefaultDiffusion, WaxParticleColor.DefaultStirringExchange);
                    fluid.SetSpoonTemperature(WaxThermalModel.AmbientTemperature);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(solver);
            }
        }

        private static string FormatTime(float? seconds)
            => seconds.HasValue ? FormattableString.Invariant($"{seconds.Value:F2}s") : ">30s";

        private static IEnumerable<object> Measure(WaxFluidSimulation fluid, WaxMeltingStage stage,
            WaxKind kind, float damping, float retention, float diffusion, bool measureColors,
            Action<Result> completed)
        {
            fluid.ResetMelting();
            stage.ResetTools();
            fluid.SetWaxKind(kind);
            fluid.SetSpoonCorrectionDamping(damping);
            fluid.SetFreshFloorRetention(retention);
            fluid.SetColorExchange(diffusion, WaxParticleColor.DefaultStirringExchange);
            var beads = new WaxBeadMelting { Heating = true };
            Require(beads.AddBatch(), "29 ビーズを投入できません。");
            bool Emit(int bead, int first, int count) => stage.Emit(bead, first, count, beads.Temperature, beads);
            void Advance()
            {
                beads.Step(Step, fluid.Kind, Emit);
                fluid.SetSpoonTemperature(beads.SpoonTemperature);
                fluid.Step(false, 28f, 0f);
            }
            int meltStep = 0;
            while (meltStep < MeltLimit && beads.SolidGrams > 0m)
            {
                Advance();
                if (++meltStep % 60 == 0) yield return null;
            }
            Require(beads.SolidGrams == 0m && fluid.Count == WaxBeadMelting.MaximumParticles,
                "29 ビーズが溶け切りません。");
            Vector3Int[] initialColors = null;
            var positions = new Vector4[fluid.Count];
            float initialOppositeNeighbors = 0f;
            if (measureColors)
            {
                initialColors = new Vector3Int[fluid.Count];
                fluid.ColorUnits.GetData(initialColors, 0, 0, initialColors.Length);
                fluid.Positions.GetData(positions, 0, 0, positions.Length);
                initialOppositeNeighbors = OppositeNeighborRate(positions, initialColors, false);
            }
            var velocities = new Vector4[fluid.Count];
            float? stopped = null;
            int stillSamples = 0;
            for (int step = 1; step <= TrialSteps; step++)
            {
                float angle = step <= PourSteps ? Mathf.Min(75f, 80f * step * Step) : 0f;
                if (step <= Mathf.CeilToInt(75f / (80f * Step)) || step == PourSteps + 1)
                    fluid.SetSpoonPose(angle, 0f);
                Advance();
                if (step % SampleSteps == 0 && step > PourSteps)
                {
                    fluid.Velocities.GetData(velocities, 0, 0, velocities.Length);
                    bool still = true;
                    foreach (Vector4 v in velocities)
                    {
                        if (((Vector3)v).sqrMagnitude <= StoppedSpeed * StoppedSpeed) continue;
                        still = false;
                        break;
                    }
                    stillSamples = still ? stillSamples + 1 : 0;
                    if (stillSamples >= 5)
                    {
                        stopped = step * Step;
                        break;
                    }
                }
                if (step % 60 == 0) yield return null;
            }
            fluid.Positions.GetData(positions, 0, 0, positions.Length);
            Vector3Int[] finalColors = null;
            if (measureColors)
            {
                finalColors = new Vector3Int[fluid.Count];
                fluid.ColorUnits.GetData(finalColors, 0, 0, finalColors.Length);
            }
            completed(Summarize(positions, initialColors, finalColors, stopped, initialOppositeNeighbors));
        }

        private static Result Summarize(Vector4[] positions, Vector3Int[] initial, Vector3Int[] final,
            float? stopped, float initialOppositeNeighbors)
        {
            int poured = 0, landed = 0;
            Vector2 center = Vector2.zero;
            double colorDrift = 0;
            float floorHeight = WaxFluidSimulation.ParticleRadius + WaxFluidSimulation.Spacing;
            for (int i = 0; i < positions.Length; i++)
            {
                if (positions[i].w < 0.5f) continue;
                poured++;
                if (initial != null)
                    colorDrift += Vector3.Distance((Vector3)initial[i], (Vector3)final[i]) / WaxParticleColor.Units;
                if (positions[i].y > floorHeight) continue;
                center += new Vector2(positions[i].x, positions[i].z);
                landed++;
            }
            Require(landed > 0, "29 着地粒子を観測できませんでした。");
            center /= landed;
            float radius = 0f;
            for (int i = 0; i < positions.Length; i++)
            {
                if (positions[i].w < 0.5f || positions[i].y > floorHeight) continue;
                radius = Mathf.Max(radius, Vector2.Distance(center, new Vector2(positions[i].x, positions[i].z)));
            }
            return new Result(poured, radius, stopped, (float)(colorDrift / poured),
                initialOppositeNeighbors, initial != null ? OppositeNeighborRate(positions, initial, true) : 0f);
        }

        private static float OppositeNeighborRate(Vector4[] positions, Vector3Int[] initial, bool landedOnly)
        {
            int sampled = 0, opposite = 0;
            float floorHeight = WaxFluidSimulation.ParticleRadius + WaxFluidSimulation.Spacing;
            for (int i = 0; i < positions.Length; i += 10)
            {
                if (landedOnly && (positions[i].w < 0.5f || positions[i].y > floorHeight)) continue;
                sampled++;
                bool red = IsRed(initial[i]);
                for (int j = 0; j < positions.Length; j++)
                {
                    if (landedOnly && (positions[j].w < 0.5f || positions[j].y > floorHeight)) continue;
                    if (red == IsRed(initial[j])) continue;
                    if (((Vector3)(positions[i] - positions[j])).sqrMagnitude > WaxFluidSimulation.Support * WaxFluidSimulation.Support) continue;
                    opposite++;
                    break;
                }
            }
            return sampled > 0 ? opposite / (float)sampled : 0f;
        }

        private static bool IsRed(Vector3Int color)
            => color.x < (WaxParticleColor.RedUnits.x + WaxParticleColor.GoldUnits.x) / 2;
    }
}
#endif
