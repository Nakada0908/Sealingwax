#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSolidificationChecks
    {
        // 小さい配置で実際のGPUカーネルを実行する。時間・距離の判定値は試作用の仮設定。
        [MenuItem("シーリングワックス/検証/過去の検証/05-2 固まり方")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using (var fluid = new WaxFluidSimulation())
            {
                fluid.Initialize(shader);
                // 計画書どおり、赤ベース＋金フィルムより先に単色の片面試験を行う。
                CheckOneSidedReheat(fluid, -1);
                CheckOneSidedReheat(fluid, 1);
                CheckSolidLiquidContact(fluid);
                CheckSpoonMotion(fluid);
                CheckUnsupportedSolidFalls(fluid);
                foreach (WaxKind kind in Enum.GetValues(typeof(WaxKind)))
                foreach (WaxBaseKind substrate in new[] { WaxBaseKind.Marble, WaxBaseKind.SiliconeMat })
                    CheckCoolingAndHold(fluid, kind, substrate);
                fluid.SetBaseThermal(45f, fluid.BaseCapacityRatio, fluid.BaseCooling);
                CheckCoolingAndHold(fluid, WaxKind.Tenacious, WaxBaseKind.Marble);
                fluid.SetBaseThermal(WaxThermalModel.DefaultBaseTemperature, fluid.BaseCapacityRatio, fluid.BaseCooling);
                CheckWaitingBeforePress(fluid);
                CheckBatchConservationAndReset(fluid);
            }
            WaxThermalChecks.Run(); // 05-1 → 04-2 → 04-1 → 03-2 → 03-1 の既存回帰検証も含む。
            Debug.Log("05-2 固まり方のGPU検証に合格しました。単色の左右片面温め直し・再固化後の形状保持、自然冷却、固液接触、スプーンの剛体移動と再融解、押すまでの待ち時間による溝の充填差、1.5g・赤0.6g・金0.9gの保存、再実行、および03-1～05-1を確認済み。実際の印影と描画負荷はPCの試験シーンで確認してください。");
        }

        private static void CheckOneSidedReheat(WaxFluidSimulation fluid, int side)
        {
            var points = new List<Vector4>();
            foreach (int sign in new[] { -1, 1 })
            for (int y = 0; y < 2; y++)
            for (int z = 0; z < 2; z++)
            for (int x = 0; x < 2; x++)
                points.Add(new Vector4(sign * (4f + x * WaxFluidSimulation.Spacing),
                    WaxFluidSimulation.ParticleRadius + y * WaxFluidSimulation.Spacing,
                    (z - 0.5f) * WaxFluidSimulation.Spacing, 1f));
            Vector4[] initial = points.ToArray();
            Prepare(fluid, initial, WaxThermalModel.AmbientTemperature);
            fluid.SetReheating(side);
            Steps(fluid, 180, true);
            Vector4[] hot = Positions(fluid);
            Vector4[] thermal = Thermal(fluid);
            bool deformed = false;
            for (int i = 0; i < hot.Length; i++)
            {
                if (initial[i].x * side > 0f)
                {
                    Require(thermal[i].z == 0f && thermal[i].x >= fluid.RemeltingTemperature,
                        "照射した側が再流動しません。");
                    deformed |= Vector3.Distance(initial[i], hot[i]) > 0.05f;
                }
                else
                {
                    Require(thermal[i].z == 1f && thermal[i].x < fluid.SolidificationTemperature,
                        "照射していない側まで溶けています。");
                    Same(initial[i], hot[i], "片面を温めると反対側の固化蝋まで移動しました。");
                }
            }
            Require(deformed, "温めた側に実際の変形がありません。");
            CheckTotals(fluid, initial.Length, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, initial.Length));
            fluid.SetReheating(0);
            // 旧レートでの再固化予測約4.3秒と5秒の判定枠を、項目98(×0.7)・項目129b(×0.5)の冷却倍率0.35で伸ばす。
            // 台・ヘッド接触は倍率の対象外なので、5/0.35秒は放熱だけで見た上限側の判定枠。
            float coolingWait = 5f / 0.35f;
            Steps(fluid, Mathf.RoundToInt(coolingWait / WaxFluidSimulation.StepSeconds), true);
            fluid.ReadThermalSummary();
            Require(fluid.SolidCount == fluid.Count, $"片面加熱を止めて{coolingWait:F2}秒以内に全粒子が再固化しません。");
            Vector4[] cooled = Positions(fluid);
            // ヘッドを押し込んでも、その後に力学上のヘッドがなくても、固化位置を保持する。
            Steps(fluid, 120, true, 1.1f);
            Steps(fluid, 240);
            SameAll(cooled, Positions(fluid), "片面再固化後の形状が時間経過やヘッドで変わりました。");
            CheckTotals(fluid, initial.Length, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, initial.Length));
            fluid.Reset();
            SameAll(initial, Positions(fluid), "片面試験をリセットしても初期位置に戻りません。");
            Require(fluid.ReheatSide == 0 && Thermal(fluid)[0].z == 1f, "再実行に加熱や相の履歴が残っています。");
        }

        private static void CheckCoolingAndHold(WaxFluidSimulation fluid, WaxKind kind, WaxBaseKind substrate)
        {
            const float start = WaxThermalModel.InitialWaxTemperature;
            Prepare(fluid, new[] { new Vector4(6f, WaxFluidSimulation.ParticleRadius, 0f, 1f) }, start, kind);
            fluid.SetBaseKind(substrate);
            // 各土台上の露出粒子が固化温度に達する予測時刻の前後を調べる。
            float solid = fluid.SolidificationTemperature;
            Require(fluid.ReadBaseTemperature() == fluid.BaseInitialTemperature, "自然冷却試験に台の余熱が残っています。");
            float seconds = WaxThermalChecks.ContactSteps(fluid, start, solid) * WaxFluidSimulation.StepSeconds;
            Steps(fluid, Mathf.RoundToInt((seconds - 0.125f) / WaxFluidSimulation.StepSeconds));
            fluid.ReadThermalSummary();
            Require(fluid.SolidCount == 0 && fluid.Temperature > solid,
                $"{kind} が {substrate} 上で予測より早く固まりました（予測 {seconds:F3}秒）。");
            Steps(fluid, Mathf.RoundToInt(0.25f / WaxFluidSimulation.StepSeconds));
            fluid.ReadThermalSummary();
            Require(fluid.SolidCount == 1 && fluid.Temperature <= solid,
                $"{kind} が {substrate} 上で予測どおりに固まりません（予測 {seconds:F3}秒）。");
            float tray = fluid.BaseTemperature;
            Require(fluid.BaseInitialTemperature == WaxThermalModel.AmbientTemperature
                ? tray > fluid.BaseInitialTemperature : tray < fluid.BaseInitialTemperature, "台の受熱または放熱が不正です。");
            Vector4[] fixedPoints = Positions(fluid);
            for (int step = 0; step < 360; step++)
                fluid.Step(true, 1.1f, step % 2 == 0 ? 0.1f : -0.1f, step % 3 - 1f);
            Steps(fluid, 240);
            SameAll(fixedPoints, Positions(fluid), "冷えて固まった粒子が位置を保持しません。");
            CheckTotals(fluid, 1, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits));
            Debug.Log($"05-2 {kind}/{substrate} {start}→{solid}℃、台 {fluid.BaseInitialTemperature}→{tray:F4}℃、予測 {seconds:F3}秒 ±0.125秒で固化・位置保持を確認。");
        }

        private static void CheckSolidLiquidContact(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            var solid = new Vector4(0f, WaxFluidSimulation.ParticleRadius, 0f, 1f);
            var liquid = new Vector4(0f, WaxFluidSimulation.ParticleRadius + 0.75f * WaxFluidSimulation.Spacing, 0f, 1f);
            Require(fluid.TryAppendParticles(new[] { solid }, 1, new[] { WaxParticleColor.RedUnits }, 25f)
                && fluid.TryAppendParticles(new[] { liquid }, 1, new[] { WaxParticleColor.GoldUnits }, 80f)
                && fluid.CapturePouredWax(), "固液接触の検証を準備できません。");
            fluid.Reset();
            Steps(fluid, 8);
            var positions = Positions(fluid);
            var thermal = Thermal(fluid);
            Same(solid, positions[0], "液体との接触で固化部が押し動かされました。");
            Require(thermal[0].z == 1f && thermal[1].z == 0f && Vector3.Distance(liquid, positions[1]) > 0.01f,
                "固液接触で液体側だけが動く状態になりません。");
            Require(Vector3.Distance(positions[0], positions[1]) >= WaxFluidSimulation.ParticleRadius * 2f - 0.001f,
                "液体が固化部の衝突球にめり込んでいます。");
            var colors = new Vector3Int[2];
            fluid.ColorUnits.GetData(colors, 0, 0, 2);
            Require(colors[0] == WaxParticleColor.RedUnits && colors[1] == WaxParticleColor.GoldUnits, "固化部の色が拡散で変わりました。");
            CheckTotals(fluid, 2, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits) + WaxParticleColor.GoldUnits);
        }

        private static void CheckSpoonMotion(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            float x = 8f;
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * x * x
                + WaxFluidSimulation.ParticleRadius * Mathf.Sqrt(1f + 4f * WaxFluidSimulation.SpoonCurvature
                    * WaxFluidSimulation.SpoonCurvature * x * x);
            // (x, y, 0) はスプーンのローカル座標。投入はワールド座標で行うため、現在の姿勢（リセット直後は (0,0)）で変換してから渡す。
            // SetStirrer は引数がローカル座標（内部で変換する）ので、そちらは spoonLocal のまま渡す。
            var spoonLocal = new Vector3(x, y, 0f);
            Vector3 spoonWorld = fluid.SpoonToWorld.MultiplyPoint3x4(spoonLocal);
            var initial = new[] { new Vector4(spoonWorld.x, spoonWorld.y, spoonWorld.z, 0f), new Vector4(-6f, WaxFluidSimulation.ParticleRadius, 0f, 1f) };
            Require(fluid.TryAppendParticles(initial, 2, null, 25f), "スプーン内の固化蝋を準備できません。");
            fluid.SetStirrer(true, spoonLocal, Vector3.forward * 24f);
            Steps(fluid, 120);
            SameAll(initial, Positions(fluid), "かき混ぜ棒で固化蝋が流れました。");
            fluid.SetSpoonPose(30f, 2f);
            Vector4[] moved = Positions(fluid);
            Vector3 expected = fluid.SpoonToWorld.MultiplyPoint3x4(spoonLocal);
            Require(Vector3.Distance(expected, moved[0]) < 0.00001f, "固化蝋がスプーンに剛体追従しません。");
            Same(initial[1], moved[1], "スプーンを動かすと注いだ固化蝋まで移動します。");
            Steps(fluid, 120);
            SameAll(moved, Positions(fluid), "スプーンの移動後に固化蝋が変形しました。");
            fluid.SetSpoonTemperature(100f);
            Steps(fluid, 120);
            var thermal = Thermal(fluid);
            Require(thermal[0].z == 0f && thermal[1].z == 1f, "スプーン接触部だけの再融解ができません。");
            Require(fluid.ReadPouredCount() == 0, "固化や剛体追従で注いだ量が増えました。");
            CheckTotals(fluid, 2, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits) + WaxParticleColor.GoldUnits);
        }

        private static void CheckUnsupportedSolidFalls(WaxFluidSimulation fluid)
        {
            float radius = WaxFluidSimulation.ParticleRadius;
            float spacing = WaxFluidSimulation.Spacing;
            var initial = new[]
            {
                new Vector4(6f, 3f, 0f, 1f),
                new Vector4(0f, radius, 0f, 1f),
                new Vector4(0f, radius + spacing, 0f, 1f),
                new Vector4(spacing, radius + spacing, 0f, 1f),
                new Vector4(-6f, 3f, 0f, 1f),
                new Vector4(-6f + spacing, 3f, 0f, 1f)
            };
            Prepare(fluid, initial, 80f);
            fluid.SetAllParticleTemperaturesForDebug(25f);
            Require(Thermal(fluid)[0].z == 1f, "空中の粒子を固化できません。");

            // リセット直後の最初のステップはグリッド無効のため全粒子が固定される（改訂節のガードが優先）。
            // 接地・連結した固化粒子はその後も動かず、孤立・空中対の固化粒子はグリッド有効化後に落ち始めること。
            Steps(fluid, 1);
            Vector4[] firstStep = Positions(fluid);
            Same(initial[1], firstStep[1], "トレイ上の固化粒子が動きました。");
            Same(initial[2], firstStep[2], "接地粒子の上の固化粒子が動きました。");
            Same(initial[3], firstStep[3], "接地塊に連なる張り出しの固化粒子が動きました。");
            Steps(fluid, 5);
            Vector4[] falling = Positions(fluid);
            Require(falling[0].y < initial[0].y, "支持のない単体の固化粒子が空中に留まりました。");
            Require(falling[4].y < initial[4].y && falling[5].y < initial[5].y,
                "支持のない2粒子対の固化粒子が空中に留まりました。");

            Steps(fluid, 300);
            Vector4[] landed = Positions(fluid);
            Vector4[] thermal = Thermal(fluid);
            Require(Mathf.Abs(landed[0].y - radius) < 0.001f && thermal[0].z == 1f,
                "空中で固化した単体粒子がトレイに着地し、固化状態を保てません。");
            Require(Mathf.Abs(landed[4].y - radius) < 0.001f && thermal[4].z == 1f
                && Mathf.Abs(landed[5].y - radius) < 0.001f && thermal[5].z == 1f,
                "空中で固化した2粒子対がトレイに着地し、固化状態を保てません。");
            Same(initial[1], landed[1], "トレイ上の固化粒子が動きました。");
            Same(initial[2], landed[2], "接地粒子の上の固化粒子が動きました。");
            Same(initial[3], landed[3], "接地塊に連なる張り出しの固化粒子が動きました。");
            Steps(fluid, 60);
            SameAll(landed, Positions(fluid), "着地後または支持のある固化粒子が位置を保持しません。");
        }

        private static void CheckWaitingBeforePress(WaxFluidSimulation fluid)
        {
            var points = new List<Vector4>();
            for (int y = 0; y < 6; y++)
            for (int z = -5; z <= 5; z++)
            for (int x = -5; x <= 5; x++)
                points.Add(new Vector4(x * WaxFluidSimulation.Spacing, WaxFluidSimulation.ParticleRadius
                    + y * WaxFluidSimulation.Spacing, z * WaxFluidSimulation.Spacing, 1f));
            var initial = points.ToArray();
            Prepare(fluid, initial, 80f);
            fluid.Step(true, 2.3f, 0f);
            int immediateFill = GrooveFill(fluid);
            Prepare(fluid, initial, 80f);
            Require(fluid.ReadBaseTemperature() == WaxThermalModel.DefaultBaseTemperature, "待機試験の台の初温が不正です。");
            float wait = 0f;
            // 空気冷却しか受けない上層も含む。読み戻しは0.5秒おき、最大40秒で打ち切る。
            for (int step = 0; step < 80; step++)
            {
                Steps(fluid, 60);
                wait += 60 * WaxFluidSimulation.StepSeconds;
                fluid.ReadThermalSummary();
                if (fluid.SolidCount == fluid.Count) break;
            }
            Require(fluid.SolidCount == fluid.Count && fluid.BaseTemperature > fluid.BaseInitialTemperature,
                "待ち時間の試験で全固化または台の受熱を確認できません。");
            Vector4[] frozen = Positions(fluid);
            Steps(fluid, 60, true);
            SameAll(frozen, Positions(fluid), "待って固まった蝋を押すと形が変わります。");
            int delayedFill = GrooveFill(fluid);
            Require(immediateFill > delayedFill, "待ち時間を変えても溝の充填・欠けに差が出ません。");
            Debug.Log($"05-2 仮の溝充填指標：すぐ押す {immediateFill} 粒子／{wait:F1}秒待って押す {delayedFill} 粒子。台 {fluid.BaseInitialTemperature:F1}→{fluid.BaseTemperature:F2}℃。");
        }

        private static int GrooveFill(WaxFluidSimulation fluid)
        {
            int filled = 0;
            foreach (Vector4 point in Positions(fluid))
                if (Mathf.Abs(point.x) < fluid.GrooveWidth * 0.5f && point.y > 2.3f
                    && point.y <= 2.3f + WaxFluidSimulation.GrooveDepth - WaxFluidSimulation.ParticleRadius + 0.001f)
                    filled++;
            return filled;
        }

        private static void CheckBatchConservationAndReset(WaxFluidSimulation fluid)
        {
            fluid.ResetSolidificationTrial();
            Require(fluid.SolidCount == fluid.Count && fluid.IsSolidificationTrial, "単色固化試験の初期化に失敗しました。");
            Vector4[] points = Positions(fluid);
            var colors = new Vector3Int[points.Length];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = i < WaxBeadMelting.ParticlesPerBead * 2 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(points, points.Length, colors, 25f) && fluid.CapturePouredWax(),
                "二色1.5gの固化検証を準備できません。");
            fluid.Reset();
            CheckBatchTotals(fluid);
            Steps(fluid, 60, true);
            SameAll(points, Positions(fluid), "1.5gの固化蝋が押されて流れました。");
            fluid.SetReheating(-1);
            Steps(fluid, 120, true);
            fluid.ReadThermalSummary();
            int reheatedSolid = fluid.SolidCount;
            Require(reheatedSolid > 0 && reheatedSolid < fluid.Count, "1.5gの蝋に固液共存がありません。");
            CheckBatchTotals(fluid);
            fluid.SetReheating(0);
            Steps(fluid, 480, true);
            fluid.ReadThermalSummary();
            Require(fluid.SolidCount > reheatedSolid, "1.5gの蝋が加熱停止後に再固化しません。");
            CheckBatchTotals(fluid);
            fluid.Reset();
            SameAll(points, Positions(fluid), "再実行で固化位置が変わりました。");
            Require(fluid.ReheatSide == 0 && fluid.SolidCount == fluid.Count, "リセットで相や照射を復元できません。");
            fluid.ResetMelting();
            Require(fluid.Count == 0 && fluid.SolidCount == 0 && fluid.ReheatSide == 0,
                "空のスプーンに前回の固化・照射が残っています。");
            Require(fluid.TryAppendParticles(new[] { new Vector4(0f, 8f, 0f, 0f) }, 1, null, 80f),
                "固化試験後に新しい液体を生成できません。");
            Require(Thermal(fluid)[0].z == 0f, "新しい液体に古い固化フラグが残っています。");
        }

        private static void CheckBatchTotals(WaxFluidSimulation fluid)
        {
            fluid.ReadThermalSummary();
            Require(fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m
                && (fluid.SolidCount * WaxBeadMelting.GramsPerParticle
                    + (fluid.Count - fluid.SolidCount) * WaxBeadMelting.GramsPerParticle) == 1.5m,
                "固化分＋流動分が投入量1.5gと一致しません。");
            CheckTotals(fluid, WaxBeadMelting.DefaultBatchParticles, WaxParticleColor.BatchColorUnits);
        }

        private static void Prepare(WaxFluidSimulation fluid, Vector4[] positions, float temperature,
            WaxKind kind = WaxKind.Runny)
        {
            fluid.ResetMelting();
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetWaxKind(kind);
            fluid.SetGrooveWidth(WaxFluidSimulation.DefaultGrooveWidth);
            var colors = new Vector3Int[positions.Length];
            Array.Fill(colors, WaxParticleColor.RedUnits);
            Require(fluid.TryAppendParticles(positions, positions.Length, colors, temperature) && fluid.CapturePouredWax(),
                "固化検証用の配置を準備できません。");
            fluid.Reset();
        }

        private static void CheckTotals(WaxFluidSimulation fluid, int count, WaxColorTotals expectedColor)
        {
            RequireTotals(fluid, count, expectedColor, "固化・再融解で粒子数または整数の色総量が変わりました。");
            var colors = new Vector3Int[count];
            fluid.ColorUnits.GetData(colors, 0, 0, count);
            RequireValidColors(colors, "色成分が範囲外です。");
        }

        private static void Steps(WaxFluidSimulation fluid, int count, bool stamp = false, float height = 2.3f)
        {
            for (int step = 0; step < count; step++) fluid.Step(stamp, height, 0f);
        }

        private static Vector4[] Thermal(WaxFluidSimulation fluid)
        {
            var data = new Vector4[fluid.Count];
            fluid.ThermalState.GetData(data, 0, 0, data.Length);
            return data;
        }
    }
}
#endif
