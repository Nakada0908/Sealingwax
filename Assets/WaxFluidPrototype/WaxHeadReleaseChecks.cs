#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal sealed partial class WaxFluidSimulation
    {
        internal ComputeBuffer ReleaseCheckVelocities => velocities;
    }

    public static class WaxHeadReleaseChecks
    {
        private const float SweepHeight = WaxFluidSimulation.ReferencePressGap;
        private const float SweepSpeed = 22f;
        internal const int SweepSampleSteps = 6; // 0.05 seconds after reaching full pressure.
        // 項目129b: 冷却×0.5（項目98の×0.7と合わせ×0.35）に合わせた検証の観測上限。離型判定や実際の保持時間は変えない。
        internal const int MaximumWaitSteps = 120 * 120;
        private const int DragObservationSteps = 12; // Observe another 0.10 s after adhesion cuts off.
        private const float MinimumReliefRetention = 0.90f;
        private const float MaximumReliefChange = 0.25f; // mm

        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/05-3 ヘッドを外す")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using (var fluid = new WaxFluidSimulation())
            {
                fluid.Initialize(shader);
                // 仮の試験条件。GUIと同じ3段階の上昇速度、既存の傾き・位置ずらしを使う。
                foreach (float speed in new[] { 5f, 22f, 50f })
                {
                    CheckLiquidContact(fluid, speed, -10f, -6f);
                    CheckLiquidContact(fluid, speed, 0f, 0f);
                    CheckLiquidContact(fluid, speed, 10f, 6f);
                    CheckEarlyAndColdImprint(fluid, speed);
                }
                CheckCoolingTimes(fluid);
                CheckReleaseSweep(fluid);
                CheckBatchConservation(fluid);
                CheckReset(fluid);
            }
            WaxSolidificationChecks.Run(); // 05-2 → 05-1 → 04-2 → 04-1 → 03-2 → 03-1 の回帰検証。
            Debug.Log("05-3 GPU検証 PASS：離型基準の比較、3段階の速度、傾き・位置ずらし、液体だけの付着、"
                + "固化部の位置と色、冷却時間、質量と色の保存、リセット、既存の回帰検証。");
        }

        [MenuItem("シーリングワックス/検証/過去の検証/100番台/123 固化前の上昇解禁と成形")]
        public static void RunLiftGate()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using (var fluid = new WaxFluidSimulation())
            {
                fluid.Initialize(shader);
                var points = new[]
                {
                    new Vector4(0f, WaxFluidSimulation.ParticleRadius, 0f, 1f),
                    new Vector4(3f, WaxFluidSimulation.ParticleRadius, 0f, 1f),
                    new Vector4(20f, WaxFluidSimulation.ParticleRadius, 0f, 1f)
                };
                Prepare(fluid, points, new[] { WaxParticleColor.RedUnits, WaxParticleColor.GoldUnits,
                    WaxParticleColor.RedUnits }, 80f);
                fluid.Step(true, SweepHeight, 0f);
                // Item 130: CanLiftHead is informational only; lifting is not gated.
                // The information itself must still be correct in both states.
                fluid.ReadThermalSummary(measureHeadContact: true);
                Require(!fluid.CanLiftHead, "[123] 未固化なのに固化表示（情報）が有効になっています。");

                fluid.SetAllParticleTemperaturesForDebug(WaxThermalModel.AmbientTemperature);
                // An unrelated warm particle outside the circular footprint must not change the display.
                fluid.ThermalState.SetData(new[] { new Vector4(80f, 1f, 0f, 0f) }, 0, 2, 1);
                fluid.ReadThermalSummary(measureHeadContact: true);
                Require(fluid.CanLiftHead, "[123] ヘッド下が完全固化しても固化表示（情報）が有効になりません。");
                Require(fluid.HeadFootprintCount == 2 && fluid.HeadFootprintSolidCount == 2,
                    "[123] ヘッドの円形範囲と固化粒子数が一致しません。");
            }
            Debug.Log("[123] 上昇解禁 PASS：上昇操作に固化ゲートは無く、固化表示（情報）は未固化で無効・完全固化で有効。既存 [95] 成形検証を開始します。");
            WaxPatternFormingChecks.Run();
        }

        private static void CheckLiquidContact(WaxFluidSimulation fluid, float speed, float degrees, float offset)
        {
            float tilt = degrees * Mathf.Deg2Rad;
            float height = 2.3f + Mathf.Abs(Mathf.Tan(tilt))
                * (WaxFluidSimulation.StampRadius + WaxFluidSimulation.ParticleRadius);
            var points = new[]
            {
                new Vector4(offset + 6f, height + Mathf.Tan(tilt) * 6f - WaxFluidSimulation.ParticleRadius, 0f, 1f),
                new Vector4(offset, height + WaxFluidSimulation.GrooveDepth - WaxFluidSimulation.ParticleRadius, 0f, 1f),
                new Vector4(offset + 6f, height, 20f, 1f), // ヘッドの円形範囲外。
                new Vector4(offset - 6f, height - Mathf.Tan(tilt) * 6f - WaxFluidSimulation.ParticleRadius, 0f, 1f)
            };
            var colors = new[] { WaxParticleColor.RedUnits, WaxParticleColor.GoldUnits, WaxParticleColor.RedUnits, WaxParticleColor.GoldUnits };
            Prepare(fluid, points, colors, 80f);
            // 最後の1粒だけ固化。固液共存中でも固化部は引きずられない。
            fluid.ThermalState.SetData(new[] { new Vector4(25f, 1f, 1f, 0f) }, 0, 3, 1);
            fluid.Step(true, height, tilt, offset);
            fluid.ReadThermalSummary(true);
            Require(fluid.HeadContactCount == 3 && fluid.HeadContactSolidCount == 1,
                "接触層の計測が下面・溝・ヘッドの円形範囲と一致しません。");
            float raised = height + speed * WaxFluidSimulation.StepSeconds;
            fluid.Step(true, raised, tilt, offset);
            Vector4[] withoutAdhesion = Positions(fluid);
            fluid.Reset();
            fluid.ThermalState.SetData(new[] { new Vector4(25f, 1f, 1f, 0f) }, 0, 3, 1);
            fluid.Step(true, height, tilt, offset);
            fluid.Step(true, raised, tilt, offset, true);
            Vector4[] withAdhesion = Positions(fluid);
            // 仮の検証許容値: 付着あり／なしの差が1ステップの上昇量の半分を超えること。
            for (int i = 0; i < 2; i++)
                Require(withAdhesion[i].y > withoutAdhesion[i].y + speed * WaxFluidSimulation.StepSeconds * 0.5f,
                    "下面または溝に接した液体が上昇ヘッドに引きずられません。");
            Same(withoutAdhesion[2], withAdhesion[2], "ヘッドの範囲外の液体まで引きずられました。");
            Same(points[3], withAdhesion[3], "ヘッドを上げると固化粒子が移動しました。");
            CheckTotals(fluid, points.Length, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 2) + WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 2));

            // 仮の最大付着行程を越えると、接触位置にある液体でも付着力を受けない。
            float detachedHeight = height + WaxFluidSimulation.HeadAdhesionTravel + speed * WaxFluidSimulation.StepSeconds;
            fluid.Step(true, detachedHeight, tilt, offset, true);
            // 上昇の慣性が落ち着いてから接触層へ戻す。相も液体に戻し、固化で止まっただけの偽陽性を避ける。
            for (int step = 0; step < 120; step++) fluid.Step(true, detachedHeight, tilt, offset, true);
            var contact = new Vector4(points[0].x,
                detachedHeight + Mathf.Tan(tilt) * 6f
                - WaxFluidSimulation.ParticleRadius, 0f, 1f);
            fluid.Positions.SetData(new[] { contact }, 0, 0, 1);
            fluid.ThermalState.SetData(new[] { new Vector4(80f, 1f, 0f, 0f) }, 0, 0, 1);
            fluid.Step(true, detachedHeight + speed * WaxFluidSimulation.StepSeconds, tilt, offset, true);
            Require(Positions(fluid)[0].y < contact.y, "付着行程を越えても液体がヘッドに残り続けます。");
        }

        private static void CheckEarlyAndColdImprint(WaxFluidSimulation fluid, float speed)
        {
            // 仮の制御配置: 十分に離した3粒に、下面と溝の2 mmの凹凸・赤金赤の色位置を持たせる。
            // この試験は離型自体を分離して確認する。実際の待ち時間は下の自然冷却試験で測る。
            const float height = 2.3f;
            var imprint = new[]
            {
                new Vector4(-6f, height - WaxFluidSimulation.ParticleRadius, 0f, 1f),
                new Vector4(0f, height + WaxFluidSimulation.GrooveDepth - WaxFluidSimulation.ParticleRadius, 0f, 1f),
                new Vector4(6f, height - WaxFluidSimulation.ParticleRadius, 0f, 1f)
            };
            var colors = new[] { WaxParticleColor.RedUnits, WaxParticleColor.GoldUnits, WaxParticleColor.RedUnits };
            WaxColorTotals imprintColors = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 2) + WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 1);
            Prepare(fluid, imprint, colors, 80f);
            fluid.Step(true, height, 0f);
            Vector4[] before = Positions(fluid);
            Lift(fluid, height, speed);
            for (int i = 0; i < 120; i++) fluid.Step(false, 28f, 0f);
            Vector4[] early = Positions(fluid);
            // 仮の検証許容値: 凹凸の変化0.25 mm、色を運ぶ粒子の変位0.05 mm以上。
            Require(Mathf.Abs(Relief(before) - Relief(early)) > 0.25f,
                "早い離型で凹凸が変わりません。");
            Require(Vector3.Distance(before[0], early[0]) > 0.05f
                && Vector3.Distance(before[1], early[1]) > 0.05f,
                "早い離型で赤と金の空間配置に変化がありません。");
            CheckTotals(fluid, imprint.Length, imprintColors);

            // 固化粒子は前ステップの格子に近傍粒子がないと落ちる。各印影粒の下を床までつなぐ。
            float floor = WaxFluidSimulation.ParticleRadius;
            float layer = WaxFluidSimulation.Spacing;
            var coldImprint = new[]
            {
                imprint[0], imprint[1], imprint[2],
                new Vector4(-6f, floor, 0f, 1f),
                new Vector4(-6f, floor + layer, 0f, 1f),
                new Vector4(0f, floor, 0f, 1f),
                new Vector4(0f, floor + layer, 0f, 1f),
                new Vector4(0f, floor + 2f * layer, 0f, 1f),
                new Vector4(0f, floor + 3f * layer, 0f, 1f),
                new Vector4(0f, floor + 4f * layer, 0f, 1f),
                new Vector4(6f, floor, 0f, 1f),
                new Vector4(6f, floor + layer, 0f, 1f)
            };
            var coldColors = new[]
            {
                colors[0], colors[1], colors[2],
                colors[0], colors[0],
                colors[1], colors[1], colors[1], colors[1], colors[1],
                colors[2], colors[2]
            };
            WaxColorTotals coldImprintColors = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 6)
                + WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 6);
            Prepare(fluid, coldImprint, coldColors, WaxThermalModel.AmbientTemperature);
            fluid.ReadThermalSummary();
            Require(fluid.CanReleaseHead, "全粒子が固化しても離型可の目安になりません。");
            fluid.Step(true, height, 0f);
            Lift(fluid, height, speed);
            for (int i = 0; i < 240; i++) fluid.Step(false, 28f, 0f);
            SameAll(coldImprint, Positions(fluid), "冷えた凹凸が離型または時間経過で変形しました。");
            SameColors(coldColors, Colors(fluid));
            CheckTotals(fluid, coldImprint.Length, coldImprintColors);
        }

        private static void CheckCoolingTimes(WaxFluidSimulation fluid)
        {
            foreach (WaxKind wax in System.Enum.GetValues(typeof(WaxKind)))
            foreach (float temperature in new[] { WaxThermalModel.MeltingTemperature(wax),
                WaxThermalModel.InitialWaxTemperature, WaxThermalModel.DefaultTemperatureLimit })
            foreach (float speed in new[] { 5f, 22f, 50f })
            {
                float marble = CoolingTime(fluid, wax, WaxBaseKind.Marble, temperature, speed);
                float silicone = CoolingTime(fluid, wax, WaxBaseKind.SiliconeMat, temperature, speed);
                Require(marble < silicone, "土台を変えても離型目安までの待ち時間に差が出ません。");
            }
        }

        private static float CoolingTime(WaxFluidSimulation fluid, WaxKind wax, WaxBaseKind substrate,
            float temperature, float speed)
        {
            var initial = new[] { new Vector4(6f, WaxFluidSimulation.ParticleRadius, 0f, 1f) };
            Prepare(fluid, initial, new[] { WaxParticleColor.RedUnits }, temperature, wax);
            fluid.SetBaseKind(substrate);
            // 仮の短い押し行程。粒子は土台に接触し、既存05-1の熱交換だけで自然に冷える。
            int expected = WaxThermalChecks.ContactSteps(fluid, temperature, fluid.SolidificationTemperature);
            float height = 2.3f + WaxFluidSimulation.Spacing;
            while (height > 2.3f)
            {
                height = Mathf.MoveTowards(height, 2.3f, speed * WaxFluidSimulation.StepSeconds);
                fluid.Step(true, height, 0f);
                expected--;
            }
            fluid.ReadThermalSummary(true);
            Require(!fluid.CanReleaseHead, "冷却前から離型可になっています。");
            // 融点からの短い待ち時間も比較できるよう、離型比較と同じ0.05秒刻みで測る。
            int waitSteps = 0;
            while (waitSteps < MaximumWaitSteps && !fluid.CanReleaseHead)
            {
                for (int step = 0; step < SweepSampleSteps; step++) fluid.Step(true, height, 0f);
                waitSteps += SweepSampleSteps;
                fluid.ReadThermalSummary(true);
            }
            float wait = waitSteps * WaxFluidSimulation.StepSeconds;
            Require(fluid.CanReleaseHead && fluid.Temperature <= fluid.SolidificationTemperature,
                "自然冷却後に離型の目安に達しません。");
            float tray = fluid.BaseTemperature;
            Require(Mathf.Abs(waitSteps - expected) <= SweepSampleSteps + 1 && tray > fluid.BaseInitialTemperature,
                $"有限熱容量の台で離型待ちが予測と異なります（{waitSteps}/{expected}ステップ、台{tray:F4}℃）。");
            Vector4[] cooled = Positions(fluid);
            Vector3Int[] colors = Colors(fluid);
            Lift(fluid, height, speed);
            SameAll(cooled, Positions(fluid), "自然冷却した蝋が離型で移動しました。");
            SameColors(colors, Colors(fluid));
            CheckTotals(fluid, 1, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits));
            Debug.Log($"05-3 小配置の仮計測：{wax}（固化 {fluid.SolidificationTemperature:F0}℃以下）／"
                + $"{(substrate == WaxBaseKind.Marble ? "大理石" : "シリコンマット")}／初温 {temperature:F0}℃／"
                + $"押す・上げる {speed:F0}mm/s／押し切り後 {wait:F2}秒／固化100%／台 {fluid.BaseInitialTemperature:F1}→{tray:F4}℃。"
                + $"計測刻み{SweepSampleSteps * WaxFluidSimulation.StepSeconds:F2}秒。実物や1.5gの秒数ではありません。");
            return wait;
        }

        private static void CheckBatchConservation(WaxFluidSimulation fluid)
        {
            fluid.ResetSolidificationTrial();
            Vector4[] points = Positions(fluid);
            var colors = new Vector3Int[points.Length];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = i < WaxBeadMelting.ParticlesPerBead * 2 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;
            foreach (WaxKind wax in System.Enum.GetValues(typeof(WaxKind)))
            foreach (WaxBaseKind substrate in new[] { WaxBaseKind.Marble, WaxBaseKind.SiliconeMat })
            {
                Prepare(fluid, points, colors, 80f, wax);
                fluid.SetBaseKind(substrate);
                for (int step = 0; step < 30; step++) fluid.Step(true, 2.3f, 0f);
                CheckBatchTotals(fluid);
                Lift(fluid, 2.3f, 22f);
                CheckBatchTotals(fluid);
                // 自然冷却した実際の押印配置でも、離型前後の粒子ごとの位置・配合を照合する。
                fluid.Reset();
                for (int sample = 0; sample < MaximumWaitSteps / 60; sample++)
                {
                    for (int step = 0; step < 60; step++) fluid.Step(true, 2.3f, 0f);
                    fluid.ReadThermalSummary();
                    if (fluid.CanReleaseHead) break;
                }
                Require(fluid.CanReleaseHead, "1.5gの押印が120秒以内に固まりません。");
                Vector4[] cooled = Positions(fluid);
                Vector3Int[] cooledColors = Colors(fluid);
                Lift(fluid, 2.3f, 22f);
                SameAll(cooled, Positions(fluid), "自然冷却した1.5gの印影が離型で変わりました。");
                SameColors(cooledColors, Colors(fluid));
                CheckBatchTotals(fluid);
            }
        }

        internal static IEnumerable<object> CheckTemperatureRelease(
            System.Action<string> onJudgmentLine, System.Func<string, float, bool> reportProgress)
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.ResetSolidificationTrial();
            fluid.SetAllParticleTemperaturesForDebug(WaxThermalModel.InitialWaxTemperature);
            fluid.Step(true, SweepHeight, 0f);
            fluid.ReadThermalSummary(true);
            int hold = 0;
            while (fluid.PouredTemperature > 40f)
            {
                Require(hold < MaximumWaitSteps, "[213] 120秒以内に注いだ蝋が40℃まで冷えません。");
                for (int i = 0; i < SweepSampleSteps; i++) fluid.Step(true, SweepHeight, 0f);
                hold += SweepSampleSteps;
                fluid.ReadThermalSummary(true);
                if (hold % 60 == 0)
                {
                    if (reportProgress?.Invoke("1.5gの押印を冷却中", hold / (float)MaximumWaitSteps) == true) yield break;
                    yield return null;
                }
            }
            Debug.Log($"[213] 平均40℃到達時 hold={hold * WaxFluidSimulation.StepSeconds:F2}秒"
                + $" PouredTemperature={fluid.PouredTemperature:R}℃"
                + $" HeadContactSolidCount/HeadContactCount={fluid.HeadContactSolidCount}/{fluid.HeadContactCount}"
                + $" HeadContactSolidFraction={fluid.HeadContactSolidFraction?.ToString("R") ?? "NA"}");

            const float graceSeconds = 1.0f;
            int graceSteps = Mathf.RoundToInt(graceSeconds / WaxFluidSimulation.StepSeconds);
            int extraSteps = 0;
            while (!fluid.CanReleaseHead && extraSteps < graceSteps)
            {
                fluid.Step(true, SweepHeight, 0f);
                extraSteps++;
                fluid.ReadThermalSummary(true);
            }

            string timing = $"平均40℃到達後の猶予 {graceSeconds:F1}秒、追加 {extraSteps * WaxFluidSimulation.StepSeconds:F3}秒";
            bool passed = fluid.CanReleaseHead;
            Require(passed, passed ? string.Empty : $"FAIL 213 標準1.5g {timing}、離型不可。"
                + TemperatureReleaseFailure(fluid, hold + extraSteps));
            onJudgmentLine?.Invoke($"PASS 213 標準1.5g 押し切り後 {hold * WaxFluidSimulation.StepSeconds:F2}秒で平均40℃到達、{timing}、離型可");
            CheckTemperatureBoundary(fluid);
            onJudgmentLine?.Invoke("PASS 213 台の外に未固化の蝋がある場合は41℃で待機、40℃で離型可、上昇後も離型条件を保持（マット上の塗布は不可）");
        }

        private static string TemperatureReleaseFailure(WaxFluidSimulation fluid, int hold)
        {
            string message = "[213] 標準の押印で平均40℃到達時に離型できません。"
                + $" hold={hold * WaxFluidSimulation.StepSeconds:F2}秒 PouredTemperature={fluid.PouredTemperature:R}℃"
                + $" ThermalPouredCount={fluid.ThermalPouredCount} SolidCount/Count={fluid.SolidCount}/{fluid.Count}"
                + $" HeadContactSolidCount/HeadContactCount={fluid.HeadContactSolidCount}/{fluid.HeadContactCount}"
                + $" HeadContactSolidFraction={fluid.HeadContactSolidFraction?.ToString("R") ?? "NA"}"
                + $" CanReleaseHead={fluid.CanReleaseHead}";
            if (fluid.HeadContactSolidCount >= fluid.HeadContactCount) return message;

            // 213 の水平な溝付きヘッドと単一蝋種の配置で、SummarizeHeadContact と同じ接触層を調べる。
            Vector4[] positions = Positions(fluid);
            var thermal = new Vector4[fluid.Count];
            fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
            const float radiusSquared = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;
            int shown = 0;
            for (int i = 0; i < positions.Length && shown < 5; i++)
            {
                Vector4 p = positions[i];
                if (!(p.x * p.x + p.z * p.z < radiusSquared)) continue;
                float depth = Mathf.Abs(p.x) < fluid.GrooveWidth * 0.5f ? WaxFluidSimulation.GrooveDepth : 0f;
                float ceiling = SweepHeight - fluid.CollisionRadius + depth;
                if (!(Mathf.Abs(ceiling - p.y) < fluid.ParticleSpacing)) continue;

                Vector4 state = thermal[i];
                bool wasLiquid = state.z <= 0.5f;
                bool liquid = state.y < 0f ? wasLiquid : WaxKindAggregation.IsLiquid((uint)fluid.Kind, state.x, wasLiquid);
                if (!liquid) continue;
                message += $"\n未固化の接触粒子[{i}] (x,y,z)=({p.x:R}, {p.y:R}, {p.z:R})mm 温度={state.x:R}℃";
                shown++;
            }
            return message;
        }

        private static void CheckTemperatureBoundary(WaxFluidSimulation fluid)
        {
            // 台の外に5%を移し、池の温度だけを変えて境界を検証する。
            var positions = Positions(fluid);
            var thermal = new Vector4[fluid.Count];
            int outside = fluid.Count / 20;
            for (int i = 0; i < outside; i++)
            {
                positions[i] = new Vector4(32f, 0f, 0f, WaxFluidSimulation.OutsideTrayParticle);
                thermal[i] = new Vector4(80f, -1f, 0f, 0f);
            }
            fluid.Positions.SetData(positions);

            void SetPoolTemperature(float temperature)
            {
                for (int i = outside; i < thermal.Length; i++) thermal[i] = new Vector4(temperature, 1f, 1f, 0f);
                fluid.ThermalState.SetData(thermal);
                fluid.ReadThermalSummary(true);
            }

            SetPoolTemperature(41f);
            Require(fluid.SolidFraction < 0.98f && fluid.HeadContactSolidFraction == 1f && !fluid.CanReleaseHead,
                "[213] 平均41℃で離型可能になりました。");
            SetPoolTemperature(40f);
            Require(fluid.PouredTemperature == 40f && fluid.Temperature > 40f && fluid.CanReleaseHead,
                "[213] 台の外の温かい蝋が平均40℃での離型を妨げています。");
            fluid.SetHeadReleaseSolidFraction(1f);
            Require(!fluid.CanReleaseHead, "[213] 100%設定で未固化の蝋が離型可能になりました。");
            fluid.SetHeadReleaseSolidFraction(WaxFluidSimulation.DefaultHeadReleaseSolidFraction);
            fluid.ReadThermalSummary();
            Require(!fluid.CanReleaseHead, "[213] 接触層の確認前に離型可能になりました。");
            fluid.ReadThermalSummary(true);
            // こぼれた蝋が廃棄される前に、上昇開始と完了の両方を通す。
            LiftStep(fluid, SweepHeight, SweepSpeed, true);
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f, releasing: true);
            fluid.ReadPouredCount();
            fluid.ReadThermalSummary();
            Require(fluid.SolidFraction < 0.98f && fluid.CanReleaseHead,
                "[213] ヘッドを上げた後に離型条件が失われました。");
            var host = new GameObject("213 完成台ゲート確認") { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            var demo = host.AddComponent<WaxFluidDemo>();
            try
            {
                Require(!demo.CanPaintFinishedPieceOnTray,
                    "[213] ヘッド上昇のみで完成品確定前にペン塗布ゲートが開いています。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
            fluid.SetReheating(1);
            Require(!fluid.CanReleaseHead, "[213] 再加熱で前回の接触層の判定が残っています。");
        }

        private static void CheckReleaseSweep(WaxFluidSimulation fluid)
        {
            fluid.ResetSolidificationTrial();
            Vector4[] points = Positions(fluid);
            var colors = new Vector3Int[points.Length];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = i < WaxBeadMelting.ParticlesPerBead * 2 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;

            float threshold = WaxFluidSimulation.DefaultHeadReleaseSolidFraction;
            Debug.Log($"05-3 比較条件：1.5g、初温80℃、水平、隙間 {SweepHeight:F1}mm、"
                + $"上昇 {SweepSpeed:F0}mm/s、待ち時間刻み {SweepSampleSteps * WaxFluidSimulation.StepSeconds:F2}秒。"
                + $"離型 PASS：3断面以上で凸部あり、断面数を保持、高さ保持率 {MinimumReliefRetention:P0} 以上、"
                + $"高さ変化 {MaximumReliefChange:F2}mm 以下、接触液体なし、液体上昇と付着あり／なしの差がそれぞれ "
                + $"{WaxFluidSimulation.HeadAdhesionTravel:F1}mm 以下。");

            bool allPassed = true;
            foreach (WaxKind wax in System.Enum.GetValues(typeof(WaxKind)))
            foreach (WaxBaseKind substrate in new[] { WaxBaseKind.Marble, WaxBaseKind.SiliconeMat })
            {
                bool hotFailed = true;
                // 冷却前からの詳細比較は従来の基準蝋だけ。既定値前後と完全固化は全種類で比較する。
                if (wax == WaxKind.Tenacious)
                {
                    hotFailed = !MeasureRelease(fluid, points, colors, wax, substrate, 0f, false, "冷却前").clean;
                    MeasureRelease(fluid, points, colors, wax, substrate, 0.50f, false, "全体50%");
                    MeasureRelease(fluid, points, colors, wax, substrate, 0.75f, false, "全体75%");
                    MeasureRelease(fluid, points, colors, wax, substrate, 0f, true, "接触層のみ");
                }
                MeasureRelease(fluid, points, colors, wax, substrate, threshold - 0.01f, true, "既定値の1ポイント下");
                var early = MeasureRelease(fluid, points, colors, wax, substrate, threshold, true, "既定値");
                var fullySolid = MeasureRelease(fluid, points, colors, wax, substrate, 1f, true, "全体100%");
                float saved = fullySolid.wait - early.wait;
                bool passed = hotFailed && early.clean && fullySolid.clean && saved > 0f;
                allPassed &= passed;
                Debug.Log($"05-3 {wax}/{substrate} {(passed ? "PASS" : "FAIL")}："
                    + $"待ち時間 {early.wait:F2}秒（新基準）／{fullySolid.wait:F2}秒（100%）／短縮 {saved:F2}秒。");
            }
            fluid.SetHeadReleaseSolidFraction(threshold);
            Require(allPassed, "冷却前・既定値・100%の離型判定、または待ち時間の短縮が期待と異なります。");
        }

        private static (float wait, bool clean) MeasureRelease(WaxFluidSimulation fluid, Vector4[] points, Vector3Int[] colors,
            WaxKind wax, WaxBaseKind substrate, float target, bool useReleaseCriterion, string label)
        {
            Prepare(fluid, points, colors, WaxThermalModel.InitialWaxTemperature, wax);
            fluid.SetBaseKind(substrate);
            fluid.Step(true, SweepHeight, 0f);
            fluid.SetHeadReleaseSolidFraction(target);
            int waitSteps = 0;
            while (true)
            {
                fluid.ReadThermalSummary(true);
                if (useReleaseCriterion ? fluid.CanReleaseHead : fluid.SolidFraction >= target) break;
                Require(waitSteps < MaximumWaitSteps, $"05-3 {wax}/{substrate} {label} FAIL：120秒以内に基準未到達。");
                for (int step = 0; step < SweepSampleSteps; step++) fluid.Step(true, SweepHeight, 0f);
                waitSteps += SweepSampleSteps;
            }

            float wait = waitSteps * WaxFluidSimulation.StepSeconds;
            float tray = fluid.BaseTemperature;
            float solid = fluid.SolidFraction;
            int contact = fluid.HeadContactCount;
            int solidContact = fluid.HeadContactSolidCount;
            if (useReleaseCriterion && solid < 1f)
            {
                fluid.SetHeadReleaseSolidFraction(1f);
                Require(!fluid.CanReleaseHead, "100%設定で未固化の蝋が離型可になっています。");
                fluid.SetHeadReleaseSolidFraction(target);
            }
            var before = WaxImprintProfile.Read(fluid, 0f, 0f);
            Vector4[] start = Positions(fluid);
            Vector3Int[] startColors = Colors(fluid);
            var startColorState = new WaxColorState[fluid.Count];
            fluid.ColorUnits.GetData(startColorState, 0, 0, startColorState.Length);
            var thermal = new Vector4[fluid.Count];
            fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
            if (target == 0f && !useReleaseCriterion)
                Require(!fluid.CanReleaseHead && solid == 0f, "冷却前の押印が離型可になっています。");
            var speeds = new Vector4[fluid.Count];
            fluid.ReleaseCheckVelocities.GetData(speeds, 0, 0, speeds.Length);

            int observedSteps = Mathf.CeilToInt(WaxFluidSimulation.HeadAdhesionTravel
                / (SweepSpeed * WaxFluidSimulation.StepSeconds)) + DragObservationSteps;
            var positions = new Vector4[fluid.Count];
            var liftTrace = new float[observedSteps * fluid.Count];
            float rise = 0f;
            float height = SweepHeight;
            for (int step = 0; height < WaxFluidDemo.RaisedStampHeight; step++)
            {
                height = LiftStep(fluid, height, SweepSpeed, true);
                if (step >= observedSteps) continue;
                fluid.Positions.GetData(positions, 0, 0, positions.Length);
                for (int i = 0; i < positions.Length; i++)
                {
                    float verticalRise = positions[i].y - start[i].y;
                    liftTrace[step * positions.Length + i] = verticalRise;
                    if (thermal[i].z < 0.5f) rise = Mathf.Max(rise, verticalRise);
                }
            }
            for (int step = 0; step < 120; step++) fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            var after = WaxImprintProfile.Read(fluid, 0f, 0f);
            var final = Positions(fluid);
            var finalColors = Colors(fluid);
            for (int i = 0; i < final.Length; i++)
            {
                if (thermal[i].z < 0.5f) continue;
                Same(start[i], final[i], "離型時に固化していた粒子が移動しました。");
                Require(startColors[i] == finalColors[i], "離型時に固化していた粒子の色が変わりました。");
            }
            CheckBatchTotals(fluid);

            float drag = 0f;
            if (solid < 1f)
            {
                // Replay from the same particle state. With open groove ends and this gap,
                // the releasing flag only affects adhesion during upward motion in this trial.
                fluid.Reset();
                fluid.Positions.SetData(start);
                fluid.ReleaseCheckVelocities.SetData(speeds);
                fluid.ThermalState.SetData(thermal);
                fluid.ColorUnits.SetData(startColorState);
                height = SweepHeight;
                for (int step = 0; step < observedSteps; step++)
                {
                    height = LiftStep(fluid, height, SweepSpeed, false);
                    fluid.Positions.GetData(positions, 0, 0, positions.Length);
                    for (int i = 0; i < positions.Length; i++)
                        if (thermal[i].z < 0.5f)
                            drag = Mathf.Max(drag, liftTrace[step * positions.Length + i] - (positions[i].y - start[i].y));
                }
            }

            float retained = before.MeanHeight > 0f ? after.MeanHeight / before.MeanHeight : 0f;
            bool clean = before.Detected && after.RaisedSections >= before.RaisedSections
                && retained >= MinimumReliefRetention && Mathf.Abs(after.MeanHeight - before.MeanHeight) <= MaximumReliefChange
                && contact > 0 && solidContact == contact
                && rise <= WaxFluidSimulation.HeadAdhesionTravel && drag <= WaxFluidSimulation.HeadAdhesionTravel;
            Debug.Log($"05-3 {wax}/{substrate} {label}：離型 {(clean ? "PASS" : "FAIL")}／台 {fluid.BaseInitialTemperature:F1}→{tray:F2}℃／待ち {wait:F3}秒／固化 {solid:P2}、"
                + $"接触層 {solidContact}/{contact}／凸部 {before.MeanHeight:F3}→{after.MeanHeight:F3}mm（{retained:P1}、"
                + $"{before.RaisedSections}→{after.RaisedSections}断面）／液体の最大上昇 {rise:F3}mm／付着による上昇差 {drag:F3}mm。");
            return (wait, clean);
        }

        private static void CheckReset(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            fluid.SetHeadReleaseSolidFraction(0f);
            fluid.ReadThermalSummary(true);
            Require(!fluid.CanReleaseHead && fluid.Count == 0, "空のスプーンが離型可になっています。");
            fluid.SetHeadReleaseSolidFraction(WaxFluidSimulation.DefaultHeadReleaseSolidFraction);
            // 仮のリセット試験: 既存の2.3 mmの隙間から0.1 / 0.2 mmだけ上げる。
            var point = new[] { new Vector4(6f, 2.3f - WaxFluidSimulation.ParticleRadius, 0f, 1f) };
            Prepare(fluid, point, new[] { WaxParticleColor.RedUnits }, 80f);
            fluid.Step(true, 2.3f, 0f);
            fluid.Step(true, 2.4f, 0f, 0f, true);
            fluid.Reset();
            // 前の上昇・付着履歴を参照せず、最初のステップでは引きずらない。
            fluid.Step(true, 2.5f, 0f, 0f, true);
            Require(Positions(fluid)[0].y < point[0].y, "リセット後に前回の離型履歴が残っています。");
        }

        private static void Prepare(WaxFluidSimulation fluid, Vector4[] points, Vector3Int[] colors, float temperature,
            WaxKind wax = WaxKind.Runny)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(wax);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetGrooveWidth(WaxFluidSimulation.DefaultGrooveWidth);
            Require(fluid.TryAppendParticles(points, points.Length, colors, temperature) && fluid.CapturePouredWax(),
                "離型検証の粒子を準備できません。");
            fluid.Reset();
            Require(fluid.ReadBaseTemperature() == WaxThermalModel.DefaultBaseTemperature
                && fluid.BaseCapacityRatio == WaxThermalModel.DefaultBaseCapacityRatio
                && fluid.BaseCooling == WaxThermalModel.DefaultBaseCooling, "離型比較の台の初期条件が不正です。");
        }

        private static void Lift(WaxFluidSimulation fluid, float height, float speed)
        {
            while (height < WaxFluidDemo.RaisedStampHeight) height = LiftStep(fluid, height, speed, true);
        }

        private static float LiftStep(WaxFluidSimulation fluid, float height, float speed, bool releasing)
        {
            height = Mathf.MoveTowards(height, WaxFluidDemo.RaisedStampHeight, speed * WaxFluidSimulation.StepSeconds);
            fluid.Step(height < WaxFluidDemo.RaisedStampHeight, height, 0f, 0f, releasing);
            return height;
        }

        private static float Relief(Vector4[] points) => points[1].y - (points[0].y + points[2].y) * 0.5f;

        private static void CheckBatchTotals(WaxFluidSimulation fluid)
        {
            Require(fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m, "離型で投入量1.5gが変わりました。");
            CheckTotals(fluid, WaxBeadMelting.DefaultBatchParticles, WaxParticleColor.BatchColorUnits);
        }

        private static void CheckTotals(WaxFluidSimulation fluid, int count, WaxColorTotals expectedColor)
        {
            RequireTotals(fluid, count, expectedColor, "離型で質量または色の総量が変わりました。");
            RequireValidColors(Colors(fluid), "離型後の色成分が範囲外です。");
            // 仮の床位置の検証許容差は既存チェックと同じ0.001 mm。
            foreach (Vector4 point in Positions(fluid))
                Require(!float.IsNaN(point.sqrMagnitude) && !float.IsInfinity(point.sqrMagnitude)
                    && point.y >= WaxFluidSimulation.ParticleRadius - 0.001f, "離型後に非数または床抜けがあります。");
        }

        private static Vector3Int[] Colors(WaxFluidSimulation fluid)
        {
            var data = new Vector3Int[fluid.Count];
            fluid.ReadParticleColors(data, data.Length);
            return data;
        }

        private static void SameColors(Vector3Int[] expected, Vector3Int[] actual)
        {
            Require(expected.Length == actual.Length, "離型前後で色の粒子数が変わりました。");
            for (int i = 0; i < expected.Length; i++)
                Require(expected[i] == actual[i], "固化した粒子の配合が離型で変わりました。");
        }
    }
}
#endif
