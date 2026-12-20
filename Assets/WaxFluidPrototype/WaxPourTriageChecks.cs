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
        private const string Menu = "シーリングワックス/検証/過去の検証/29 注ぎ切り分け";
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const int MeltLimit = 2400;
        private const int PourSteps = 12 * 120;
        private const int TrialSteps = 30 * 120;
        private const int SampleSteps = 12; // 0.1 s
        private const float StoppedSpeed = 0.5f; // mm/s, landed particles
        private const int DriftSteps = 10 * 120;
        private static IEnumerator<object> trials;

        private readonly struct Result
        {
            internal readonly int Poured;
            internal readonly int Landed;
            internal readonly int SpoonResidue;
            internal readonly float SpoonMaxSpeed;
            internal readonly float Radius;
            internal readonly float? StopSeconds;
            internal readonly float? LandingCompleteSeconds;
            internal readonly float? CenterDrift;
            internal readonly float ColorDrift;
            internal readonly float InitialOppositeNeighbors;
            internal readonly float OppositeNeighbors;
            internal readonly float? HalfPouredSeconds;
            internal readonly float? NinetyPouredSeconds;
            internal readonly int PourEndResidue;

            internal Result(int poured, int landed, int spoonResidue, float spoonMaxSpeed,
                float radius, float? stopSeconds, float? landingCompleteSeconds, float? centerDrift, float colorDrift,
                float initialOppositeNeighbors, float oppositeNeighbors,
                float? halfPouredSeconds, float? ninetyPouredSeconds, int pourEndResidue)
            {
                Poured = poured;
                Landed = landed;
                SpoonResidue = spoonResidue;
                SpoonMaxSpeed = spoonMaxSpeed;
                Radius = radius;
                StopSeconds = stopSeconds;
                LandingCompleteSeconds = landingCompleteSeconds;
                CenterDrift = centerDrift;
                ColorDrift = colorDrift;
                InitialOppositeNeighbors = initialOppositeNeighbors;
                OppositeNeighbors = oppositeNeighbors;
                HalfPouredSeconds = halfPouredSeconds;
                NinetyPouredSeconds = ninetyPouredSeconds;
                PourEndResidue = pourEndResidue;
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
                    summary.AppendLine("1.5g、80°/sで75°まで傾け12秒時点で水平戻し。半径=30秒時点の着地粒子の重心からの最大水平距離(mm)。着地静止=スプーン外の全粒子の着地後、着地粒子が0.5mm/s以下を0.5秒連続で満たす時刻（上限30秒）。残液=30秒時点のスプーン内粒子数と最大速度。重心ドリフト=全流出粒子の着地完了から10秒後の同じ粒子群の水平移動(mm)。");
                    Result runnyCurrent = default;
                    Result tenaciousCurrent = default;
                    foreach (WaxKind kind in new[] { WaxKind.Runny, WaxKind.Tenacious })
                    foreach (float damping in new[] { 0.45f, 0.90f })
                    foreach (float retention in new[] { 0.98f, 0.68f })
                    {
                        Result result = default;
                        foreach (object frame in Measure(fluid, stage, kind, damping, retention, WaxFluidSimulation.DefaultWettingSpread,
                                     WaxFluidSimulation.DefaultViscosityCorrectionFloor, WaxParticleColor.DefaultDiffusion,
                                     false, value => result = value))
                            yield return frame;
                        if (damping == 0.45f && retention == 0.98f)
                        {
                            if (kind == WaxKind.Runny) runnyCurrent = result;
                            else tenaciousCurrent = result;
                        }
                        summary.AppendLine(FormattableString.Invariant(
                            $"{kind} damping={damping:F2} retention={retention:F2}: {FormatFlow(result)}"));
                    }
                    Debug.Log(summary.ToString().TrimEnd());

                    var wettingSummary = new StringBuilder("[29 濡れ比較] damping=0.45、retention=0.98（合否なし）\n");
                    foreach (WaxKind kind in new[] { WaxKind.Runny, WaxKind.Tenacious })
                    {
                        Result current = kind == WaxKind.Runny ? runnyCurrent : tenaciousCurrent;
                        wettingSummary.AppendLine($"{kind} 濡れ={WaxFluidSimulation.DefaultWettingSpread:F2}: {FormatFlow(current)}");
                        Result off = default;
                        foreach (object frame in Measure(fluid, stage, kind, 0.45f, 0.98f, 0f,
                                     WaxFluidSimulation.DefaultViscosityCorrectionFloor, WaxParticleColor.DefaultDiffusion,
                                     false, value => off = value))
                            yield return frame;
                        wettingSummary.AppendLine($"{kind} 濡れ=0.00: {FormatFlow(off)}");
                    }
                    Debug.Log(wettingSummary.ToString().TrimEnd());

                    var correctionSummary = new StringBuilder($"[29 補正スケール比較] damping=0.45、retention=0.98、濡れ={WaxFluidSimulation.DefaultWettingSpread:F2}（合否なし）\n");
                    var outflowSummary = new StringBuilder("[29 流出比較] 1.5g、80°/sで75°まで傾け12秒保持。補正ON=現行μ_ref・フロア、OFF=フロア1.0。50%/90%=全粒子数に対するスプーンからの流出時刻（0.1秒刻み）、最終残量=12秒時点（合否なし）\n");
                    foreach (WaxKind kind in new[] { WaxKind.Runny, WaxKind.Tenacious })
                    {
                        Result current = kind == WaxKind.Runny ? runnyCurrent : tenaciousCurrent;
                        correctionSummary.AppendLine($"{kind} 補正スケール有効: {FormatFlow(current)}");
                        outflowSummary.AppendLine($"{kind} ON: {FormatOutflow(current)}");
                        Result off = default;
                        // A floor of 1 makes clamp(reference / viscosity, 1, 1) exactly 1.
                        foreach (object frame in Measure(fluid, stage, kind, 0.45f, 0.98f, WaxFluidSimulation.DefaultWettingSpread,
                                     1f, WaxParticleColor.DefaultDiffusion, false, value => off = value))
                            yield return frame;
                        correctionSummary.AppendLine($"{kind} 補正スケール無効: {FormatFlow(off)}");
                        outflowSummary.AppendLine($"{kind} OFF: {FormatOutflow(off)}");
                    }
                    Debug.Log(correctionSummary.ToString().TrimEnd());
                    Debug.Log(outflowSummary.ToString().TrimEnd());

                    var colorSummary = new StringBuilder("[29 色比較] 2色ビーズを未撹拌で溶かして注ぐ（合否なし）\n");
                    colorSummary.AppendLine("Runny、damping=0.45、retention=0.98。色変化=融解直後の同一粒子からの平均RGB距離。異色隣接率=初期色が異なる粒子を近傍に持つ割合（融解直後のスプーン内→着地後）。");
                    foreach (float diffusion in new[] { WaxParticleColor.DefaultDiffusion, 0f })
                    {
                        Result result = default;
                        foreach (object frame in Measure(fluid, stage, WaxKind.Runny, 0.45f, 0.98f, WaxFluidSimulation.DefaultWettingSpread,
                                     WaxFluidSimulation.DefaultViscosityCorrectionFloor, diffusion, true, value => result = value))
                            yield return frame;
                        colorSummary.AppendLine(FormattableString.Invariant(
                            $"拡散={diffusion:F3}: {FormatFlow(result)} 色変化={result.ColorDrift:F5} 異色隣接率={result.InitialOppositeNeighbors:P1}→{result.OppositeNeighbors:P1}"));
                    }
                    Debug.Log(colorSummary.ToString().TrimEnd());
                }
                finally
                {
                    fluid.ResetMelting();
                    fluid.SetWaxKind(WaxKind.Tenacious);
                    fluid.SetSpoonCorrectionDamping(0.45f);
                    fluid.SetFreshFloorRetention(WaxFluidSimulation.DefaultFreshFloorRetention);
                    fluid.SetWettingSpread(WaxFluidSimulation.DefaultWettingSpread);
                    fluid.SetViscosityCorrectionFloor(WaxFluidSimulation.DefaultViscosityCorrectionFloor);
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

        private static string FormatFlow(Result result) => FormattableString.Invariant(
            $"着地={result.Landed}/{result.Poured}粒子 半径={result.Radius:F2}mm 着地静止={FormatTime(result.StopSeconds)} 残液={result.SpoonResidue}粒子 最大速度={result.SpoonMaxSpeed:F2}mm/s 着地完了={FormatCompletion(result.LandingCompleteSeconds)} 重心ドリフト(+10s)={FormatDrift(result.CenterDrift)}");

        private static string FormatOutflow(Result result) =>
            $"50%={FormatOutflowTime(result.HalfPouredSeconds)} 90%={FormatOutflowTime(result.NinetyPouredSeconds)} 最終残量={result.PourEndResidue}粒子";

        private static string FormatOutflowTime(float? seconds)
            => seconds.HasValue ? FormattableString.Invariant($"{seconds.Value:F2}s") : ">12s";

        private static string FormatCompletion(float? seconds)
            => seconds.HasValue ? FormattableString.Invariant($"{seconds.Value:F2}s") : "未完了";

        private static string FormatDrift(float? millimeters)
            => millimeters.HasValue ? FormattableString.Invariant($"{millimeters.Value:F3}mm") : "計測不可";

        private static IEnumerable<object> Measure(WaxFluidSimulation fluid, WaxMeltingStage stage,
            WaxKind kind, float damping, float retention, float wettingSpread, float correctionFloor,
            float diffusion, bool measureColors,
            Action<Result> completed)
        {
            fluid.ResetMelting();
            stage.ResetTools();
            fluid.SetWaxKind(kind);
            fluid.SetSpoonCorrectionDamping(damping);
            fluid.SetFreshFloorRetention(retention);
            fluid.SetWettingSpread(wettingSpread);
            fluid.SetViscosityCorrectionFloor(correctionFloor);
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
            Require(beads.SolidGrams == 0m && fluid.Count == WaxBeadMelting.DefaultBatchParticles,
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
            var finalPositions = new Vector4[fluid.Count];
            var finalVelocities = new Vector4[fluid.Count];
            Vector3Int[] finalColors = measureColors ? new Vector3Int[fluid.Count] : null;
            float? stopped = null;
            float? landingComplete = null;
            float? centerDrift = null;
            float? halfPoured = null;
            float? ninetyPoured = null;
            int pourEndResidue = 0;
            int stillSamples = 0;
            int driftStartStep = -1;
            int driftPouredCount = 0;
            bool[] driftCohort = null;
            Vector2 driftStartCenter = Vector2.zero;
            float floorHeight = WaxFluidSimulation.ParticleRadius + WaxFluidSimulation.Spacing;
            for (int step = 1; step <= TrialSteps || (driftStartStep > 0 && step <= driftStartStep + DriftSteps); step++)
            {
                float angle = step <= PourSteps ? Mathf.Min(75f, 80f * step * Step) : 0f;
                if (step <= Mathf.CeilToInt(75f / (80f * Step)) || step == PourSteps + 1)
                    fluid.SetSpoonPose(angle, 0f);
                Advance();
                if (step % SampleSteps == 0 && step <= PourSteps
                    && (step == PourSteps || !halfPoured.HasValue || !ninetyPoured.HasValue))
                {
                    int poured = fluid.ReadPouredCount();
                    if (!halfPoured.HasValue && poured * 2 >= fluid.Count) halfPoured = step * Step;
                    if (!ninetyPoured.HasValue && poured * 10 >= fluid.Count * 9) ninetyPoured = step * Step;
                    if (step == PourSteps) pourEndResidue = fluid.Count - poured;
                }
                if (step % SampleSteps == 0 && step > PourSteps && step <= TrialSteps)
                {
                    fluid.Positions.GetData(positions, 0, 0, positions.Length);
                    fluid.Velocities.GetData(velocities, 0, 0, velocities.Length);
                    int poured = 0, landed = 0;
                    float maxLandedSpeedSquared = 0f;
                    for (int i = 0; i < positions.Length; i++)
                    {
                        if (positions[i].w < 0.5f) continue;
                        poured++;
                        if (positions[i].y > floorHeight) continue;
                        landed++;
                        maxLandedSpeedSquared = Mathf.Max(maxLandedSpeedSquared, ((Vector3)velocities[i]).sqrMagnitude);
                    }
                    bool allLanded = poured > 0 && landed == poured;
                    if (driftStartStep > 0 && (poured != driftPouredCount || !allLanded))
                    {
                        driftStartStep = -1;
                        landingComplete = null;
                        centerDrift = null;
                    }
                    if (driftStartStep < 0 && allLanded)
                    {
                        driftStartStep = step;
                        driftPouredCount = poured;
                        landingComplete = step * Step;
                        driftCohort = new bool[positions.Length];
                        for (int i = 0; i < positions.Length; i++) driftCohort[i] = positions[i].w >= 0.5f;
                        driftStartCenter = CohortCenter(positions, driftCohort);
                    }
                    stillSamples = allLanded && maxLandedSpeedSquared <= StoppedSpeed * StoppedSpeed
                        ? stillSamples + 1 : 0;
                    if (!stopped.HasValue && stillSamples >= 5) stopped = step * Step;
                }
                if (driftStartStep > 0 && step == driftStartStep + DriftSteps)
                {
                    fluid.Positions.GetData(positions, 0, 0, positions.Length);
                    centerDrift = Vector2.Distance(driftStartCenter, CohortCenter(positions, driftCohort));
                }
                if (step == TrialSteps)
                {
                    fluid.Positions.GetData(finalPositions, 0, 0, finalPositions.Length);
                    fluid.Velocities.GetData(finalVelocities, 0, 0, finalVelocities.Length);
                    if (measureColors) fluid.ColorUnits.GetData(finalColors, 0, 0, finalColors.Length);
                }
                if (step % 60 == 0) yield return null;
            }
            completed(Summarize(finalPositions, finalVelocities, initialColors, finalColors,
                stopped, landingComplete, centerDrift, initialOppositeNeighbors, halfPoured, ninetyPoured, pourEndResidue));
        }

        private static Vector2 CohortCenter(Vector4[] positions, bool[] cohort)
        {
            Vector2 center = Vector2.zero;
            int count = 0;
            for (int i = 0; i < positions.Length; i++)
            {
                if (!cohort[i]) continue;
                center += new Vector2(positions[i].x, positions[i].z);
                count++;
            }
            return center / count;
        }

        private static Result Summarize(Vector4[] positions, Vector4[] velocities, Vector3Int[] initial, Vector3Int[] final,
            float? stopped, float? landingComplete, float? centerDrift, float initialOppositeNeighbors,
            float? halfPoured, float? ninetyPoured, int pourEndResidue)
        {
            int poured = 0, landed = 0;
            Vector2 center = Vector2.zero;
            double colorDrift = 0;
            float spoonMaxSpeed = 0f;
            float floorHeight = WaxFluidSimulation.ParticleRadius + WaxFluidSimulation.Spacing;
            for (int i = 0; i < positions.Length; i++)
            {
                if (positions[i].w < 0.5f)
                {
                    spoonMaxSpeed = Mathf.Max(spoonMaxSpeed, ((Vector3)velocities[i]).magnitude);
                    continue;
                }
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
            return new Result(poured, landed, positions.Length - poured, spoonMaxSpeed,
                radius, stopped, landingComplete, centerDrift, (float)(colorDrift / poured),
                initialOppositeNeighbors, initial != null ? OppositeNeighborRate(positions, initial, true) : 0f,
                halfPoured, ninetyPoured, pourEndResidue);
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
