#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static partial class WaxThermalChecks
    {
        internal static IEnumerable<object> CheckKindTable(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("種類別の物性定数表", 0f) == true) yield break;

            Vector4[] table = WaxThermalModel.BuildKindTable();
            var kinds = (WaxKind[])Enum.GetValues(typeof(WaxKind));
            Require(table.Length == 5 && table.Length == kinds.Length, "239b1 物性定数表の種類数が不正です。");
            foreach (WaxKind kind in kinds)
            {
                Vector4 row = table[(int)kind];
                Require(row.x == WaxThermalModel.MeltingTemperature(kind)
                    && row.y == WaxThermalModel.SolidificationTemperature(kind)
                    && row.z == WaxThermalModel.ReferenceViscosity(kind)
                    && row.w == WaxThermalModel.ViscosityTemperatureScale(kind),
                    $"239b1 {kind} の物性定数表が熱モデルと一致しません。");
            }
            onJudgmentLine?.Invoke("[239b1] PASS 全5種類の融点・固化点・80℃の粘度・粘度温度スケールが熱モデルと一致しました。");
            yield break;
        }

        internal static IEnumerable<object> CheckKindAggregation(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("種類別の相判定と液体割合", 0f) == true) yield break;

            const int perKind = 100;
            var kinds = new uint[2 * perKind];
            var temperatures = new float[kinds.Length];
            var wasLiquid = new bool[kinds.Length];
            Array.Fill(kinds, (uint)WaxKind.Tenacious, 0, perKind);
            Array.Fill(kinds, (uint)WaxKind.GlueGun, perKind, perKind);

            void CheckMixed(float temperature, int tenaciousLiquid, int glueLiquid)
            {
                Array.Fill(temperatures, temperature);
                var result = WaxKindAggregation.Aggregate(kinds, temperatures, wasLiquid);
                Require(result.ParticleCountFor(WaxKind.Tenacious) == perKind
                    && result.ParticleCountFor(WaxKind.GlueGun) == perKind
                    && result.LiquidCountFor(WaxKind.Tenacious) == tenaciousLiquid
                    && result.LiquidCountFor(WaxKind.GlueGun) == glueLiquid
                    && result.LiquidFraction == (tenaciousLiquid + glueLiquid) / (float)kinds.Length,
                    $"239b3 {temperature}℃の混合バッチの集計が不正です。");
            }

            CheckMixed(80f, perKind, 0);
            CheckMixed(90f, perKind, perKind);
            Array.Fill(wasLiquid, true);
            CheckMixed(65f, perKind, 0);
            Array.Fill(wasLiquid, false, 0, perKind);
            CheckMixed(65f, 0, 0);
            onJudgmentLine?.Invoke("[239b3] PASS 粘性とグルー各100粒子の80℃・90℃の融解と65℃の相の維持");

            foreach (WaxKind kind in Enum.GetValues(typeof(WaxKind)))
            {
                float solid = WaxThermalModel.SolidificationTemperature(kind);
                float melt = WaxThermalModel.RemeltingTemperature(kind);
                foreach (float temperature in new[] { solid - 1f, solid, (solid + melt) * 0.5f, melt, melt + 1f })
                {
                    foreach (bool previous in new[] { false, true })
                    {
                        // 従来の単一種判定では固化点以下で固体、融点以上で液体、その間は直前の相。
                        bool expected = previous ? temperature > solid : temperature >= melt;
                        var result = WaxKindAggregation.Aggregate(new[] { (uint)kind },
                            new[] { temperature }, new[] { previous });
                        Require(result.ParticleCountFor(kind) == 1
                            && result.LiquidCountFor(kind) == (expected ? 1 : 0)
                            && result.LiquidFraction == (expected ? 1f : 0f),
                            $"239b3 {kind} {temperature}℃ 前回液体={previous} の単一種判定が不一致です。");
                    }
                }
            }
            onJudgmentLine?.Invoke("[239b3] PASS 全種類の両境界と各温度帯で前回の両相を単一種判定と照合");

            var validOnly = WaxKindAggregation.Aggregate(
                new[] { uint.MaxValue, (uint)WaxKind.Tenacious, (uint)WaxKind.GlueGun },
                new[] { 90f, 90f }, new[] { false, false, false });
            Require(validOnly.ParticleCount == 1 && validOnly.LiquidCount == 1 && validOnly.LiquidFraction == 1f,
                "239b3 範囲外の種類IDまたは温度欠落の粒子が集計に含まれました。");
            var empty = WaxKindAggregation.Aggregate(kinds, temperatures, Array.Empty<bool>());
            Require(empty.ParticleCount == 0 && empty.LiquidFraction == 0f,
                "239b3 前回相が空のときの集計が不正です。");
            onJudgmentLine?.Invoke("[239b3] PASS 範囲外の種類IDと長さの不一致を含む入力");
            yield break;
        }

        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/05-1 温度と粘度")]
        public static void Run()
        {
            // Existing menus form a regression chain: 04-2 → 04-1 → 03-2 → 03-1.
            WaxParticleColorChecks.RunMarbleSurface();
            CheckTemperatureAndViscosity();
            Debug.Log("05-1 温度と粘度の検証に合格しました。加熱時の温度上限、GPUの温度・粘度式、同温度での流動差、スプーン・土台・ヘッドの接触、土台ごとの押印温度帯までの時間、温度の引き継ぎと再実行、全設定の1.5g・赤0.6g・金0.9g、および03-1～04-2を確認済み。広がり方と押印形状の差は試験シーンでも確認してください。");
        }

        internal static void CheckTemperatureAndViscosity()
        {
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            CheckPhaseTemperatures(fluid);
            CheckViscosityAndFlow(fluid);
            CheckContacts(fluid);
            CheckTemperatureLimit(fluid);
            CheckCoolingWindow(fluid);
            CheckBatchConservation(fluid);
            CheckViscosityCurve(fluid);
        }

        // モデルとは独立した回帰値。粘度は100/80/74/72.5/60℃、移動距離は大理石上・落下中の順。
        private static (float melt, float[] curve, Vector2 at80, Vector2 at100) Expected(WaxKind kind) => kind switch
        {
            WaxKind.Runny => (60f, new[] { 0.066f, 0.180f, 0.243f, 0.262f, 0.489f },
                new Vector2(0.369f, 1.175f), new Vector2(0.395f, 1.421f)),
            WaxKind.Tenacious or WaxKind.GlitterTenacious => (70f, new[] { 0.387f, 0.540f, 0.597f, 0.612f, 0.754f },
                new Vector2(0.308f, 0.718f), new Vector2(0.331f, 0.869f)),
            WaxKind.Sunflower => (77f, new[] { 0.484f, 0.675f, 0.746f, 0.765f, 0.940f },
                new Vector2(0.292f, 0.619f), new Vector2(0.316f, 0.768f)),
            WaxKind.GlueGun => (85f, new[] { 0.512f, 0.715f, 0.790f, 0.810f, 0.940f },
                new Vector2(0.287f, 0.594f), new Vector2(0.312f, 0.742f)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        private static void CheckPhaseTemperatures(WaxFluidSimulation fluid)
        {
            foreach (WaxKind kind in Enum.GetValues(typeof(WaxKind)))
            {
                fluid.ResetMelting();
                fluid.SetWaxKind(kind);
                float melt = fluid.MeltingTemperature;
                float solid = fluid.SolidificationTemperature;
                Require(melt == Expected(kind).melt && solid == melt - 10f && fluid.RemeltingTemperature == melt,
                    $"{kind} の融点・固化・再融解の関係が不正です。");

                // 80℃上限では透明グルースティック（融点85℃）は溶けない。上限100℃なら全種類が溶ける。
                var beads = new WaxBeadMelting { Heating = true };
                Require(beads.AddBatch(), "融点検証用のビーズを投入できません。");
                foreach (float limit in new[] { WaxThermalModel.InitialWaxTemperature, WaxThermalModel.DefaultTemperatureLimit })
                {
                    beads.TemperatureLimit = limit;
                    for (int step = 0; step < 500 && beads.SolidGrams == beads.InputGrams; step++)
                    {
                        beads.Step(0.02f, kind, static (bead, first, count) => true);
                        Require((beads.SolidGrams < beads.InputGrams) == (beads.Temperature >= melt),
                            $"{kind} のビーズの融解開始が融点 {melt}℃と一致しません（{beads.Temperature:F3}℃）。");
                    }
                    Require((beads.SolidGrams < beads.InputGrams) == (WaxThermalModel.SpoonEquilibrium(limit) > melt),
                        $"{kind} の上限 {limit}℃での融解判定が不正です。");
                    if (beads.SolidGrams < beads.InputGrams) break;
                }
                Require(beads.SolidGrams < beads.InputGrams, $"{kind} のビーズが溶け始めません。");

                // スプーンの固体を融点直下、流出済みの液体を固化温度直上に置く。
                Require(fluid.TryAppendParticles(new[] { new Vector4(0f, 8f, 0f, 0f) }, 1, temperature: solid),
                    "再融解用の粒子を準備できません。");
                fluid.SetAllParticleTemperaturesForDebug(melt - 0.5f);
                Require(fluid.TryAppendParticles(new[] { new Vector4(6f, 8f, 0f, 1f) }, 1, temperature: solid + 0.05f),
                    "固化用の粒子を準備できません。");
                fluid.SetSpoonTemperature(fluid.TemperatureLimit);
                var thermal = new Vector4[2];
                // 窓は12ステップ：4ステップ（1/30秒）では冷却側が約0.038℃しか進まず、
                // 固化温度+0.05℃から相転移に届かないための延長（2026-12-20 実測 50.012℃）。
                // ステップごとの相の整合と1ステップ目のヒステリシス確認は従来どおり。
                for (int step = 0; step <= 12; step++)
                {
                    if (step > 0) fluid.Step(false, 28f, 0f);
                    fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
                    Require(thermal[0].z == (thermal[0].x < melt ? 1f : 0f)
                        && thermal[1].z == (thermal[1].x <= solid ? 1f : 0f),
                        $"{kind} の相が不正です（加熱 {thermal[0].x:F3}℃、冷却 {thermal[1].x:F3}℃、{step}ステップ）。");
                    if (step == 1) Require(thermal[0].z == 1f && thermal[1].z == 0f, $"{kind} が中間温度で相を保てません。");
                }
                Require(thermal[0].z == 0f,
                    $"{kind} が再融解しません（加熱側 {thermal[0].x:F3}℃、融点 {melt}℃、相 {thermal[0].z}）。");
                Require(thermal[1].z == 1f,
                    $"{kind} が再固化しません（冷却側 {thermal[1].x:F3}℃、固化 {solid}℃、相 {thermal[1].z}）。");
                Debug.Log($"[05-1] {kind} 融点 {melt}℃、ビーズ初回放出 {beads.Temperature:F2}℃、固化 {solid}℃、再融解 {fluid.RemeltingTemperature}℃");
            }
        }

        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/05-1 デバッグ温度設定")]
        public static void RunDebugTemperature()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();
            var pair = new[] { new Vector4(0f, 8f, 0f, 0f), new Vector4(6f, 8f, 0f, 1f) };
            Require(fluid.TryAppendParticles(pair, pair.Length), "温度設定用の粒子を準備できません。");
            var thermal = new Vector4[pair.Length];

            void Check(float temperature, int spoonSolid, int pouredSolid)
            {
                fluid.SetAllParticleTemperaturesForDebug(temperature);
                fluid.ThermalState.GetData(thermal, 0, 0, pair.Length);
                Same(new Vector4(temperature, 0f, spoonSolid, 0f), thermal[0], $"スプーン内の熱状態が不正です（{temperature}℃）。");
                Same(new Vector4(temperature, 1f, pouredSolid, 0.75f), thermal[1], $"注いだ蝋の熱状態が不正です（{temperature}℃）。");
                Require(fluid.Temperature == temperature && fluid.PouredTemperature == temperature
                    && fluid.ThermalPouredCount == 1 && fluid.SolidCount == spoonSolid + pouredSolid,
                    "温度設定直後の表示値が粒子の状態と一致しません。");
            }

            foreach (WaxKind kind in Enum.GetValues(typeof(WaxKind)))
            {
                fluid.SetWaxKind(kind);
                fluid.ThermalState.SetData(new[] { new Vector4(80f, 0f, 0f, 0f), new Vector4(25f, 1f, 1f, 0.75f) });
                float middle = (fluid.SolidificationTemperature + fluid.RemeltingTemperature) * 0.5f;
                Check(middle, 0, 1);
                Check(fluid.SolidificationTemperature, 1, 1);
                Check(middle, 1, 1);
                Check(fluid.RemeltingTemperature, 0, 0);

                // 一時停止中の種類変更だけで、温度を変えずに固化・再融解と表示が切り替わる。
                if (kind == WaxKind.Runny) continue;
                float solid = fluid.SolidificationTemperature;
                float runnyMelt = WaxThermalModel.MeltingTemperature(WaxKind.Runny);
                fluid.SetWaxKind(WaxKind.Runny);
                Check(solid, 0, 0);
                fluid.SetWaxKind(kind);
                Require(fluid.Temperature == solid && fluid.SolidCount == pair.Length
                    && Mathf.Abs(fluid.AverageViscosity - WaxThermalModel.ViscosityAt(solid, kind)) < 0.00001f,
                    $"{kind} への変更で固化と粘度が反映されません。");
                Check(runnyMelt, 1, 1);
                fluid.SetWaxKind(WaxKind.Runny);
                Require(fluid.Temperature == runnyMelt && fluid.SolidCount == 0, $"{kind} からの変更で再融解が反映されません。");
            }

            Require(fluid.TemperatureLimit == 100f, "通常の既定上限が100℃ではありません。");
            Check(100f, 0, 0);

            // 通常上限を下げた場合だけ、設定済みの2粒子は上限を超えた100℃から自然に冷える。
            fluid.SetTemperatureLimit(90f);
            Check(100f, 0, 0);
            Require(fluid.TemperatureLimit == 90f
                && fluid.TryAppendParticles(new[] { new Vector4(-6f, 8f, 0f, 0f) }, 1, temperature: 100f),
                "通常の温度上限または追加粒子の準備が不正です。");
            fluid.Step(false, 28f, 0f);
            var after = new Vector4[fluid.Count];
            var viscosity = new float[fluid.Count];
            fluid.ThermalState.GetData(after, 0, 0, fluid.Count);
            fluid.Viscosities.GetData(viscosity, 0, 0, fluid.Count);
            for (int i = 0; i < pair.Length; i++)
            {
                Require(after[i].x > fluid.TemperatureLimit && after[i].x < 100f
                    && Mathf.Abs(viscosity[i] - WaxThermalModel.ViscosityAt(after[i].x, fluid.Kind)) < 0.00001f,
                    $"デバッグ設定後の粒子{i}の冷却または粘度が不正です。");
            }
            Require(after[2].x <= fluid.TemperatureLimit, "追加した粒子が温度上限を超えています。");
            fluid.SetTemperatureLimit(WaxThermalModel.InitialWaxTemperature);
            fluid.Step(false, 28f, 0f);
            Require(ReadTemperature(fluid) <= fluid.TemperatureLimit, "温度上限の変更が反映されません。");
            Debug.Log("05-1 デバッグ温度設定の検証に合格しました。");
        }

        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/05-1 スプーン内の加熱")]
        public static void RunSpoonHeating()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var beads = new WaxBeadMelting { Heating = true };
            Require(beads.AddBatch(), "ビーズを投入できません。");
            Func<int, int, int, bool> emit = (bead, first, count) => stage.Emit(bead, first, count, beads.Temperature, beads);
            var thermal = new Vector4[WaxBeadMelting.DefaultBatchParticles];

            // 水平・撹拌なし。融解後も加熱を続け、底から離れた粒子が冷えていかないか調べる。
            const float dt = WaxFluidSimulation.StepSeconds;
            int step = 0;
            bool passed = true;
            foreach (int seconds in new[] { 15, 20, 25 })
            {
                int end = Mathf.RoundToInt(seconds / dt);
                for (; step < end; step++)
                {
                    beads.Step(dt, fluid.Kind, emit);
                    fluid.SetSpoonTemperature(beads.SpoonTemperature);
                    fluid.Step(false, 28f, 0f);
                }
                Require(beads.SolidGrams == 0m && fluid.Count == WaxBeadMelting.DefaultBatchParticles
                    && fluid.ReadPouredCount() == 0, "水平なスプーンに全量の蝋が残っていません。");
                passed &= CheckSpoonPool(fluid, thermal, seconds);
            }

            // 注ぎ量と固化数は比較用に記録する。加熱の合否には使わない。
            fluid.SetSpoonPose(75f, 0f);
            int pourSteps = Mathf.RoundToInt(4f / dt);
            for (int i = 0; i < pourSteps; i++) fluid.Step(false, 28f, 0f);
            int poured = fluid.ReadPouredCount();
            fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
            int frozen = 0;
            double pouredSum = 0;
            foreach (Vector4 state in thermal)
            {
                if (state.y < 0.5f) continue;
                pouredSum += state.x;
                if (state.z >= 0.5f) frozen++;
            }
            string pouredStats = poured > 0
                ? $"流出分の平均 {pouredSum / poured:F2}℃、固化 {frozen}粒子（{frozen / (float)poured:P2}）" : "流出なし";
            Debug.Log($"[05-1 スプーン加熱] {fluid.Kind} / {fluid.BaseKind}、75°で4秒後の流出 {poured}/{fluid.Count}粒子"
                + $"（{poured / (float)fluid.Count:P2}）、{pouredStats}");
            Require(passed, "05-1 スプーン内の加熱に失敗しました。各時点の温度分布を確認してください。");
        }

        private static bool CheckSpoonPool(WaxFluidSimulation fluid, Vector4[] thermal, int seconds)
        {
            Vector4[] positions = Positions(fluid);
            fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
            float minimum = WaxThermalModel.SpoonEquilibrium(fluid.TemperatureLimit) - 1f;
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            double sum = 0, bottomSum = 0, upperSum = 0;
            int bottom = 0, upper = 0, cold = 0, frozen = 0;
            for (int i = 0; i < fluid.Count; i++)
            {
                // 水平・移動なしなのでワールド座標とスプーン座標は一致する。
                Vector4 pos = positions[i];
                float gap = pos.y - SpoonFloor(fluid, pos.x, pos.z);
                float temperature = thermal[i].x;
                Require(pos.w < 0.5f && float.IsFinite(gap) && float.IsFinite(temperature),
                    "スプーン内の粒子の位置・分類または温度が不正です。");
                min = Mathf.Min(min, temperature);
                max = Mathf.Max(max, temperature);
                sum += temperature;
                if (temperature < minimum) cold++;
                if (thermal[i].z >= 0.5f) frozen++;
                if (gap < 0.20f) { bottom++; bottomSum += temperature; }
                if (gap >= WaxFluidSimulation.PreviousSpacing) { upper++; upperSum += temperature; }
            }

            static string Layer(double total, int count) => count == 0 ? "該当なし" : $"{total / count:F2}℃（{count}粒子）";
            bool pass = cold == 0 && frozen == 0 && max <= fluid.TemperatureLimit && max - min <= 1f;
            ReportCoolingCheck(pass, $"スプーン加熱 {seconds}秒 / 最小・平均・最大 {min:F2}・{sum / fluid.Count:F2}・{max:F2}℃、"
                + $"底から0.20mm未満の平均 {Layer(bottomSum, bottom)}、{WaxFluidSimulation.PreviousSpacing:F2}mm以上の平均 {Layer(upperSum, upper)}、"
                + $"{minimum:F2}℃未満 {cold}/{fluid.Count}粒子、固化 {frozen}粒子"
                + $"（合格は全粒子が液体で{minimum:F2}℃～{fluid.TemperatureLimit:F1}℃、温度幅1℃以内）");
            return pass;
        }

        private static float SpoonFloor(WaxFluidSimulation fluid, float x, float z)
        {
            const float curvature = WaxFluidSimulation.SpoonCurvature;
            float r2 = x * x + z * z;
            return WaxMeltingStage.Floor(x, z)
                + fluid.CollisionRadius * Mathf.Sqrt(1f + 4f * curvature * curvature * r2);
        }

        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/05-1 熱モデル（外側から冷える）")]
        public static void RunCooling()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            bool surface = CheckSurfaceCooling(fluid);
            bool contacts = CheckCoolingContacts(fluid);
            var (time, shape) = CheckPouredSealCooling(fluid);
            Require(surface && contacts && time && shape, "05-1 熱モデルの検証に失敗しました。各計測値を確認してください。");
        }

        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/05-1 注いだ2滴の合流")]
        public static void RunPour()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            // 床摩擦だけを同じ粘度で比較し、実注ぎの合流は既定の冷却緩和で調べる。
            fluid.SetHeatTransfer(false, 0f);
            CheckFreshFloorFriction(fluid);
            fluid.SetHeatTransfer(true, 0f);
            bool passed = true;
            foreach (WaxKind kind in Enum.GetValues(typeof(WaxKind)))
            foreach (WaxBaseKind substrate in new[] { WaxBaseKind.Marble, WaxBaseKind.SiliconeMat })
            {
                fluid.SetBaseKind(substrate);
                foreach (float offset in new[] { 0f, 1.5f, 3f, 4.5f })
                {
                    passed &= CheckDropContact(fluid, kind, offset);
                }
            }
            Require(passed, "05-1 注いだ2滴の合流に失敗しました。各土台と注ぎ位置の計測値を確認してください。");
        }

        private static void CheckFreshFloorFriction(WaxFluidSimulation fluid)
        {
            // Follow one real crossing, then isolate the contact response from the other particles.
            fluid.ResetMelting();
            fluid.SetSpoonPose(75f, 0f);
            float x = -WaxFluidSimulation.SpoonRadius;
            Vector4 lip = fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(x, SpoonFloor(fluid, x, 0f), 0f));
            Require(fluid.TryAppendParticles(new[] { lip }, 1), "注ぎ口の検証粒子を準備できません。");
            fluid.Step(false, 28f, 0f);
            var velocities = new Vector4[4];
            fluid.ReleaseCheckVelocities.GetData(velocities, 0, 0, 1);
            float duration = velocities[0].w;
            Require(fluid.ReadPouredCount() == 1 && duration > 0f, "流出時に床摩擦緩和が始まりません。");

            void Check(float temperature, bool hot)
            {
                fluid.ResetMelting();
                var positions = new Vector4[4];
                for (int i = 0; i < positions.Length; i++)
                    positions[i] = new Vector4(0f, WaxFluidSimulation.ParticleRadius, 4f * i - 6f, 1f);
                Require(fluid.TryAppendParticles(positions, positions.Length, temperature: temperature),
                    "床摩擦の検証粒子を準備できません。");
                velocities[0] = new Vector4(16f, 0f, 0f, duration);
                velocities[1] = new Vector4(16f, 0f, 0f, duration / 4f);
                velocities[2] = new Vector4(16f, 0f, 0f, WaxFluidSimulation.StepSeconds);
                velocities[3] = new Vector4(16f, 0f, 0f, 0f);
                fluid.ReleaseCheckVelocities.SetData(velocities);
                fluid.Step(false, 28f, 0f);
                fluid.ReleaseCheckVelocities.GetData(velocities);
                float fresh = velocities[0].x, fading = velocities[1].x, expired = velocities[2].x;
                bool pass = Mathf.Approximately(expired, velocities[3].x) && velocities[2].w == -duration
                    && (hot ? fresh > fading && fading > expired : Mathf.Approximately(fresh, expired));
                string report = $"[05-1 床摩擦] {temperature}℃、緩和時間 {duration:F2}秒、"
                    + $"流出直後 / 緩和中 / 終了 / 既存粒子の速度 {fresh:F3} / {fading:F3} / {expired:F3} / {velocities[3].x:F3} mm/s";
                Require(pass, report);
                Debug.Log(report);
            }

            Check(WaxThermalModel.InitialWaxTemperature, true);
            Check(fluid.MeltingTemperature, false);
        }

        // 傾けたスプーンの縁に液体を2列×2層×3粒置く。15 の作業時間試験と共通。
        private static void EmitDrop(WaxFluidSimulation fluid, Vector4[] positions, float shift, float start)
        {
            const float spacing = WaxFluidSimulation.Spacing;
            const float radius = WaxFluidSimulation.ParticleRadius;
            fluid.SetSpoonPose(75f, shift);
            int index = 0;
            for (int row = 0; row < 2; row++)
            {
                float x = -WaxFluidSimulation.SpoonRadius + radius + 0.06f + row * spacing;
                for (int layer = 0; layer < 2; layer++)
                {
                    for (int column = -1; column <= 1; column++)
                    {
                        float z = column * spacing;
                        float y = SpoonFloor(fluid, x, z) + layer * spacing;
                        positions[index++] = fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(x, y, z));
                    }
                }
            }
            Require(fluid.TryAppendParticles(positions, index, temperature: start), "検証用の滴を追加できません。");
        }

        private static bool CheckDropContact(WaxFluidSimulation fluid, WaxKind kind, float offset)
        {
            const int count = 12;
            const float spacing = WaxFluidSimulation.Spacing;
            const float radius = WaxFluidSimulation.ParticleRadius;
            const float dt = WaxFluidSimulation.StepSeconds;
            int delay = Mathf.RoundToInt(0.75f / dt);
            int end = delay + Mathf.RoundToInt(1.5f / dt);
            var positions = new Vector4[2 * count];
            var thermal = new Vector4[2 * count];

            // 融点から10℃以上余裕があれば従来の80℃。高融点の蝋は2滴目の着地まで
            // 1滴目が液体でいられるよう、CPU検証と同じく十分に加熱した平衡温度で注ぐ。
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            float start = WaxThermalModel.InitialWaxTemperature >= fluid.MeltingTemperature + 10f
                ? WaxThermalModel.InitialWaxTemperature : WaxThermalModel.SpoonEquilibrium(fluid.TemperatureLimit);
            fluid.SetSpoonTemperature(fluid.TemperatureLimit);

            float initialBase = fluid.ReadBaseTemperature();
            EmitDrop(fluid, positions, 0f, start);
            float nearest = float.PositiveInfinity;
            int consecutive = 0;
            int longest = 0;
            bool landed = false;
            for (int step = 0; step < end; step++)
            {
                if (step == delay)
                {
                    Require(fluid.ReadPouredCount() == count, "1滴目がスプーンに残っています。");
                    EmitDrop(fluid, positions, offset, start);
                }
                fluid.Step(false, 28f, 0f);
                if (step < delay && landed)
                {
                    continue;
                }
                fluid.Positions.GetData(positions, 0, 0, fluid.Count);
                fluid.ThermalState.GetData(thermal, 0, 0, fluid.Count);
                float distance = float.PositiveInfinity;
                for (int i = 0; i < count; i++)
                {
                    landed |= positions[i].w >= 0.5f && positions[i].y <= radius + 0.001f;
                    if (!landed || positions[i].w < 0.5f || thermal[i].z >= 0.5f)
                    {
                        continue;
                    }
                    for (int j = count; j < fluid.Count; j++)
                    {
                        if (positions[j].w >= 0.5f && thermal[j].z < 0.5f)
                        {
                            distance = Mathf.Min(distance, Vector3.Distance(positions[i], positions[j]));
                        }
                    }
                }
                nearest = Mathf.Min(nearest, distance);
                consecutive = distance < 2f * spacing ? consecutive + 1 : 0;
                longest = Mathf.Max(longest, consecutive);
            }

            //一瞬かすめただけの接触は数えず、液体同士が支持半径内に0.1秒以上とどまることを確認する。
            float finalBase = fluid.ReadBaseTemperature();
            bool pass = initialBase == WaxThermalModel.DefaultBaseTemperature && finalBase > initialBase
                && fluid.ReadPouredCount() == 2 * count && longest >= Mathf.RoundToInt(0.1f / dt);
            ReportCoolingCheck(pass, $"2滴の合流 / {kind} {start:F2}℃ / {fluid.BaseKind}、ずれ {offset:F1}mm、"
                + $"冷却緩和={fluid.FreshPourCooling} λ={fluid.HeatConduction:F1}/秒、"
                + $"台 {initialBase:F2}→{finalBase:F4}℃、液体間の最短距離 {nearest:F3}mm、接触継続 {longest * dt:F3}秒");
            return pass;
        }

        private static bool CheckSurfaceCooling(WaxFluidSimulation fluid)
        {
            const int side = 5;
            const int layer = side * side;
            const int center = layer / 2;
            const int bulk = 2 * layer + center;
            const int surface = 4 * layer + center;
            const float spacing = WaxFluidSimulation.Spacing;
            var positions = new Vector4[side * layer];
            int index = 0;
            // No tray/head contact during the two sampled steps. Same wax, temperature and motion input.
            for (int y = 0; y < side; y++)
            for (int z = -2; z <= 2; z++)
            for (int x = -2; x <= 2; x++)
                positions[index++] = new Vector4(x * spacing, 8f + y * spacing, z * spacing, 1f);

            PrepareCoolingWax(fluid, positions);
            fluid.Step(false, 28f, 0f); // Populate the exposure from the final neighborhood.
            var first = new Vector4[fluid.Count];
            var second = new Vector4[fluid.Count];
            fluid.ThermalState.GetData(first, 0, 0, first.Length);
            fluid.Step(false, 28f, 0f);
            fluid.ThermalState.GetData(second, 0, 0, second.Length);
            float surfaceRate = MeasuredCoolingRate(first[surface].x, second[surface].x);
            float bulkRate = MeasuredCoolingRate(first[bulk].x, second[bulk].x);
            float expectedSurfaceRate = Mathf.Lerp(fluid.BulkCooling, fluid.AirCooling, first[surface].w);
            float expectedBulkRate = Mathf.Lerp(fluid.BulkCooling, fluid.AirCooling, first[bulk].w);
            bool pass = first[surface].w >= 0.75f && first[bulk].w <= 0.25f
                && surfaceRate >= bulkRate + 0.0245f
                && Mathf.Abs(surfaceRate - expectedSurfaceRate) <= 0.005f
                && Mathf.Abs(bulkRate - expectedBulkRate) <= 0.005f;
            ReportCoolingCheck(pass, $"表面と内部 / 露出 {first[surface].w:F3}・{first[bulk].w:F3}"
                + $"、冷却 {surfaceRate:F3}・{bulkRate:F3}/秒（計算値 {expectedSurfaceRate:F3}・{expectedBulkRate:F3}/秒、"
                + $"表面と内部の実測差 {surfaceRate - bulkRate:F3}/秒）。合格は表面が 0.0245/秒以上速く、各計算値との差 0.005/秒以内。");

            //溝の外に1層だけ置き、上面が開いているときとヘッドで塞いだときを比べる。
            const float radius = WaxFluidSimulation.ParticleRadius;
            var film = new Vector4[layer];
            for (int i = 0; i < layer; i++)
            {
                film[i] = new Vector4(6f + (i % side - 2) * spacing, radius, (i / side - 2) * spacing, 1f);
            }
            PrepareCoolingWax(fluid, film);
            fluid.Step(false, 28f, 0f);
            fluid.ThermalState.GetData(first, 0, 0, layer);
            PrepareCoolingWax(fluid, film);
            fluid.Step(true, 2f * radius, 0f);
            fluid.ThermalState.GetData(second, 0, 0, layer);
            bool filmPass = first[center].w >= 0.75f && second[center].w <= 0.25f;
            ReportCoolingCheck(filmPass, $"薄膜中央の露出 / 上面開放 {first[center].w:F3}、上下接触 {second[center].w:F3}");
            return pass && filmPass;
        }

        private static bool CheckCoolingContacts(WaxFluidSimulation fluid)
        {
            float air = ProbeCoolingRate(fluid, WaxBaseKind.Marble, 8f);
            float marble = ProbeCoolingRate(fluid, WaxBaseKind.Marble, WaxFluidSimulation.ParticleRadius);
            float silicone = ProbeCoolingRate(fluid, WaxBaseKind.SiliconeMat, WaxFluidSimulation.ParticleRadius);
            float head = ProbeCoolingRate(fluid, WaxBaseKind.Marble, 8f, touchHead: true);
            bool pass = Mathf.Abs(air - fluid.AirCooling) <= 0.005f
                && Mathf.Abs(marble - (air + fluid.MarbleExchange)) <= 0.005f
                && Mathf.Abs(silicone - (air + fluid.SiliconeMatExchange)) <= 0.005f
                && Mathf.Abs(head - (air + fluid.HeadExchange)) <= 0.005f
                && air < silicone && silicone < marble && marble < head;
            ReportCoolingCheck(pass, $"初温{fluid.BaseInitialTemperature:F0}℃での接触 / 外気 {air:F3}、シリコンマット {silicone:F3}、大理石 {marble:F3}、ヘッド {head:F3}/秒"
                + "（この順に増加、外気と接触の計算値との差 0.005/秒以内）");
            return pass;
        }

        private static float ProbeCoolingRate(WaxFluidSimulation fluid, WaxBaseKind substrate, float height,
            bool touchHead = false)
        {
            fluid.SetBaseKind(substrate);
            PrepareCoolingWax(fluid, new[] { new Vector4(6f, height, 0f, 1f) });
            fluid.Step(false, 28f, 0f);
            float before = ReadTemperature(fluid);
            float baseBefore = fluid.ReadBaseTemperature();
            // x = 6 mm is outside the groove. Measure one step from exact contact with the underside.
            float headHeight = touchHead ? Positions(fluid)[0].y + WaxFluidSimulation.ParticleRadius : 28f;
            fluid.Step(touchHead, headHeight, 0f);
            float after = ReadTemperature(fluid);
            float baseAfter = fluid.ReadBaseTemperature();
            Require(height == Radius ? baseAfter > baseBefore : baseAfter == baseBefore,
                "台の受熱が接触状態と一致しません。");
            return MeasuredCoolingRate(before, after);
        }

        private static float MeasuredCoolingRate(float before, float after)
        {
            const float ambient = WaxThermalModel.AmbientTemperature;
            return -Mathf.Log((after - ambient) / (before - ambient)) / WaxFluidSimulation.StepSeconds;
        }

        private static (bool time, bool shape) CheckPouredSealCooling(WaxFluidSimulation fluid)
        {
            var positions = new List<Vector4>();
            int[] radii = { 6, 7, 7, 6, 5 };
            for (int y = 0; y < radii.Length; y++)
            {
                int radius = radii[y];
                for (int z = -radius; z <= radius; z++)
                for (int x = -radius; x <= radius; x++)
                    if (x * x + z * z <= radius * radius)
                        positions.Add(new Vector4(x * WaxFluidSimulation.Spacing,
                            WaxFluidSimulation.ParticleRadius + (y + 1) * WaxFluidSimulation.Spacing,
                            z * WaxFluidSimulation.Spacing, 1f));
            }

            fluid.SetBaseKind(WaxBaseKind.SiliconeMat);
            SetSealCoolingRates(fluid, WaxThermalModel.LegacyAirExchange, WaxThermalModel.LegacyAirExchange);
            PrepareCoolingWax(fluid, positions.ToArray());
            for (int step = 0; step < 30; step++) fluid.Step(false, 28f, 0f);
            // Both runs start at 80°C and zero velocity from this identical settled footprint.
            Vector4[] start = Positions(fluid);
            var thermal = new Vector4[fluid.Count];
            fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
            var surface = new List<int>();
            var bulk = new List<int>();
            for (int i = 0; i < start.Length; i++)
            {
                if (start[i].y <= WaxFluidSimulation.ParticleRadius + WaxFluidSimulation.PreviousSpacing) continue;
                if (thermal[i].w >= 0.67f) surface.Add(i);
                if (thermal[i].w <= 0.25f) bulk.Add(i);
            }
            Require(surface.Count >= 10 && bulk.Count >= 10, "注いだ蝋の表面・内部を十分に採取できません。");

            var before = MeasureSealCooling(fluid, start, surface, bulk, measureShape: false);
            SetSealCoolingRates(fluid, WaxThermalModel.DefaultAirCooling, WaxThermalModel.DefaultBulkCooling);
            var after = MeasureSealCooling(fluid, start, surface, bulk, measureShape: true);
            bool timePass = before.FinalBase > fluid.BaseInitialTemperature && after.FinalBase > fluid.BaseInitialTemperature
                && Faster(before.SurfaceTime, after.SurfaceTime) && Faster(before.BulkTime, after.BulkTime)
                && Faster(before.FullTime, after.FullTime) && after.SurfaceTime + 0.1f <= after.BulkTime;
            ReportCoolingCheck(timePass, $"{fluid.Kind} 80℃→{fluid.SolidificationTemperature:F0}℃ / 旧一律→現行既定：表面 {before.SurfaceTime:F2}→{after.SurfaceTime:F2}秒 (50%/{surface.Count}粒子)、"
                + $"内部 {before.BulkTime:F2}→{after.BulkTime:F2}秒 (50%/{bulk.Count}粒子)、全体 {before.FullTime:F2}→{after.FullTime:F2}秒 (100%/{start.Length}粒子)。"
                + $"外気・内部は旧一律 {WaxThermalModel.LegacyAirExchange:F3}/秒、現行 {fluid.AirCooling:F3}・{fluid.BulkCooling:F3}/秒。"
                + $"シリコン台の初温 {fluid.BaseInitialTemperature:F1}℃、終了 {before.FinalBase:F2}→{after.FinalBase:F2}℃。合格は0.10秒刻みで全時間が20%以上短縮し、表面が内部より0.10秒以上先行。");

            var initial = MeasureFootprint(start);
            bool shapePass = after.FrozenRimDirections >= 12 && after.LiquidBulkAtShell >= 0.5f
                && after.FixedRimTravel <= 0.001f
                && Mathf.Abs(after.ShellRadius - initial.radius) <= 0.10f * initial.radius
                && after.ShellRoundness >= Mathf.Max(0.85f, initial.roundness - 0.10f)
                && Mathf.Abs(after.HeldRadius - after.ShellRadius) <= 0.03f * after.ShellRadius
                && after.HeldRoundness >= Mathf.Max(0.85f, after.ShellRoundness - 0.03f);
            ReportCoolingCheck(shapePass, $"丸み / 固化前→外殻固化 {after.ShellTime:F2}秒→0.50秒後："
                + $"平均半径 {initial.radius:F3}→{after.ShellRadius:F3}→{after.HeldRadius:F3}mm、"
                + $"丸さ（最小/最大半径）{initial.roundness:F3}→{after.ShellRoundness:F3}→{after.HeldRoundness:F3}、"
                + $"固化した方向 {after.FrozenRimDirections}/16、内部の液体 {after.LiquidBulkAtShell:P1}、固定縁の最大移動 {after.FixedRimTravel:F4}mm。"
                + "合格は12方向以上、内部の液体50%以上、縁の移動0.001mm以内、丸さ0.85以上。"
                + "外殻固化まで半径の変化10%・丸さの低下0.10以内、その後の0.50秒間は3%・0.03以内。");
            return (timePass, shapePass);
        }

        private sealed class SealCoolingMeasurement
        {
            internal float FinalBase;
            internal float SurfaceTime = float.NaN;
            internal float BulkTime = float.NaN;
            internal float FullTime = float.NaN;
            internal float ShellTime = float.NaN;
            internal int FrozenRimDirections;
            internal float LiquidBulkAtShell;
            internal float ShellRadius;
            internal float ShellRoundness;
            internal float HeldRadius;
            internal float HeldRoundness;
            internal float FixedRimTravel;
        }

        private static SealCoolingMeasurement MeasureSealCooling(WaxFluidSimulation fluid, Vector4[] start,
            List<int> surface, List<int> bulk, bool measureShape)
        {
            PrepareCoolingWax(fluid, start);
            Require(fluid.ReadBaseTemperature() == WaxThermalModel.DefaultBaseTemperature, "シリコン台に前試行の余熱があります。");
            int sampleSteps = Mathf.RoundToInt(0.1f / WaxFluidSimulation.StepSeconds);
            int holdSteps = 5 * sampleSteps;
            int limitSteps = 240 * sampleSteps;
            var result = new SealCoolingMeasurement();
            var thermal = new Vector4[fluid.Count];
            float solid = fluid.SolidificationTemperature;
            bool IsSolid(Vector4 state) => state.z > 0.5f && state.x <= solid;
            int CountSolid(List<int> cohort)
            {
                int count = 0;
                foreach (int id in cohort)
                    if (IsSolid(thermal[id])) count++;
                return count;
            }

            var fixedRim = new List<int>();
            Vector4[] shell = null;
            int shellStep = 0;
            for (int step = sampleSteps; step <= limitSteps; step += sampleSteps)
            {
                for (int i = 0; i < sampleSteps; i++) fluid.Step(false, 28f, 0f);
                fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
                float time = step * WaxFluidSimulation.StepSeconds;
                int coldBulk = CountSolid(bulk);
                if (float.IsNaN(result.SurfaceTime) && CountSolid(surface) * 2 >= surface.Count)
                    result.SurfaceTime = time;
                if (float.IsNaN(result.BulkTime) && coldBulk * 2 >= bulk.Count) result.BulkTime = time;
                if (float.IsNaN(result.FullTime) && Array.TrueForAll(thermal, IsSolid)) result.FullTime = time;

                if (measureShape && shell == null)
                {
                    Vector4[] current = Positions(fluid);
                    var footprint = MeasureFootprint(current);
                    fixedRim.Clear();
                    foreach (int id in footprint.rim)
                        if (IsSolid(thermal[id])) fixedRim.Add(id);
                    if (fixedRim.Count >= 12)
                    {
                        shell = current;
                        shellStep = step;
                        result.ShellTime = time;
                        result.ShellRadius = footprint.radius;
                        result.ShellRoundness = footprint.roundness;
                        result.FrozenRimDirections = fixedRim.Count;
                        result.LiquidBulkAtShell = 1f - coldBulk / (float)bulk.Count;
                    }
                }
                if (shell != null && step == shellStep + holdSteps)
                {
                    Vector4[] held = Positions(fluid);
                    var footprint = MeasureFootprint(held);
                    result.HeldRadius = footprint.radius;
                    result.HeldRoundness = footprint.roundness;
                    foreach (int id in fixedRim)
                        result.FixedRimTravel = Mathf.Max(result.FixedRimTravel, Vector3.Distance(shell[id], held[id]));
                }
                if (!float.IsNaN(result.FullTime) && (!measureShape || (shell != null && step >= shellStep + holdSteps))) break;
            }
            result.FinalBase = fluid.ReadBaseTemperature();
            return result;
        }

        private static (float radius, float roundness, int[] rim) MeasureFootprint(Vector4[] positions)
        {
            Vector2 center = Vector2.zero;
            foreach (Vector4 position in positions) center += new Vector2(position.x, position.z);
            center /= positions.Length;
            var rim = new int[16];
            float sum = 0f;
            float minimum = float.PositiveInfinity;
            float maximum = 0f;
            for (int i = 0; i < rim.Length; i++)
            {
                float angle = 2f * Mathf.PI * i / rim.Length;
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float extent = float.NegativeInfinity;
                for (int id = 0; id < positions.Length; id++)
                {
                    float projection = Vector2.Dot(new Vector2(positions[id].x, positions[id].z) - center, direction);
                    if (projection <= extent) continue;
                    extent = projection;
                    rim[i] = id;
                }
                sum += extent;
                minimum = Mathf.Min(minimum, extent);
                maximum = Mathf.Max(maximum, extent);
            }
            return (sum / rim.Length, minimum / maximum, rim);
        }

        private static bool Faster(float before, float after) => after <= 0.8f * before;

        private static void SetSealCoolingRates(WaxFluidSimulation fluid, float air, float bulk) => fluid.SetCoolingRates(
            air, bulk, WaxThermalModel.DefaultMarbleExchange, WaxThermalModel.DefaultSiliconeMatExchange, WaxThermalModel.DefaultHeadExchange);

        private static void PrepareCoolingWax(WaxFluidSimulation fluid, Vector4[] positions)
        {
            fluid.ResetMelting();
            var gold = new Vector3Int[positions.Length];
            Array.Fill(gold, WaxParticleColor.GoldUnits);
            Require(fluid.TryAppendParticles(positions, positions.Length, gold) && fluid.CapturePouredWax(),
                "冷却検証用の蝋を準備できません。");
            fluid.Reset();
        }

        private static void ReportCoolingCheck(bool pass, string measurements)
        {
            string message = $"[05-1 熱モデル] {(pass ? "PASS" : "FAIL")} {measurements}";
            if (pass) Debug.Log(message);
            else Debug.LogError(message);
        }

        private static readonly int[] ReleaseDecompositionSteps = { 0, 1, 2, 5, 10, 20, 40, 60 };

        private readonly struct ReleaseDecompositionSample
        {
            internal readonly int Step;
            internal readonly Vector2 SignedCenterDeltaXZ;
            internal readonly float MaxDisplacement;
            internal readonly float MeanPathLength;
            internal readonly float MedianDisplacement;
            internal readonly float P95Displacement;

            internal ReleaseDecompositionSample(
                int step,
                Vector2 signedCenterDeltaXZ,
                float maxDisplacement,
                float meanPathLength,
                float medianDisplacement,
                float p95Displacement)
            {
                Step = step;
                SignedCenterDeltaXZ = signedCenterDeltaXZ;
                MaxDisplacement = maxDisplacement;
                MeanPathLength = meanPathLength;
                MedianDisplacement = medianDisplacement;
                P95Displacement = p95Displacement;
            }
        }

        private readonly struct StirDecompositionReport
        {
            internal readonly WaxKind Kind;
            internal readonly float TargetTemperature;
            internal readonly float MeasuredTemperature;
            internal readonly float MeasuredViscosity;
            internal readonly Vector2 StirCenterDeltaXZ;
            internal readonly ReleaseDecompositionSample[] Samples;

            internal StirDecompositionReport(
                WaxKind kind,
                float targetTemperature,
                float measuredTemperature,
                float measuredViscosity,
                Vector2 stirCenterDeltaXZ,
                ReleaseDecompositionSample[] samples)
            {
                Kind = kind;
                TargetTemperature = targetTemperature;
                MeasuredTemperature = measuredTemperature;
                MeasuredViscosity = measuredViscosity;
                StirCenterDeltaXZ = stirCenterDeltaXZ;
                Samples = samples;
            }
        }

        private readonly struct ControlledViscositySample
        {
            internal readonly WaxKind Kind;
            internal readonly float TargetTemperature;
            internal readonly float Temperature;
            internal readonly float Viscosity;
            internal readonly float VelocityRetention;
            internal readonly float ExpectedRetention;
            internal readonly float UpperMeanZ;
            internal readonly float LowerMeanZ;
            internal readonly float ShearRemaining;
            internal readonly float ShearDecay;
            internal readonly float ExchangeDecay;
            internal readonly float InterlayerAlpha;
            internal readonly float ExpectedShearRemaining;
            internal readonly float ExpectedShearDecay;

            internal ControlledViscositySample(
                WaxKind kind,
                float targetTemperature,
                float temperature,
                float viscosity,
                float velocityRetention,
                float expectedRetention,
                float upperMeanZ,
                float lowerMeanZ,
                float shearRemaining,
                float shearDecay,
                float exchangeDecay,
                float interlayerAlpha,
                float expectedShearRemaining,
                float expectedShearDecay)
            {
                Kind = kind;
                TargetTemperature = targetTemperature;
                Temperature = temperature;
                Viscosity = viscosity;
                VelocityRetention = velocityRetention;
                ExpectedRetention = expectedRetention;
                UpperMeanZ = upperMeanZ;
                LowerMeanZ = lowerMeanZ;
                ShearRemaining = shearRemaining;
                ShearDecay = shearDecay;
                ExchangeDecay = exchangeDecay;
                InterlayerAlpha = interlayerAlpha;
                ExpectedShearRemaining = expectedShearRemaining;
                ExpectedShearDecay = expectedShearDecay;
            }
        }

        private static void CheckViscosityAndFlow(WaxFluidSimulation fluid)
        {
            foreach (WaxKind kind in Enum.GetValues(typeof(WaxKind)))
            {
                var expected = Expected(kind);
                CheckPouredTravel(fluid, kind, 80f, expected.at80.x, expected.at80.y);
                CheckPouredTravel(fluid, kind, 100f, expected.at100.x, expected.at100.y);
            }

            // 1. 攪拌→解放シナリオは計測の分解（報告のみ・合否なし）として残す。
            StirAndReleaseCore(fluid, WaxKind.Runny, 80f, out float runnyTemperature, out float runnyViscosity,
                collectDecomposition: true, out StirDecompositionReport runnyReport);
            StirAndReleaseCore(fluid, WaxKind.Tenacious, 80f, out float thickTemperature, out float thickViscosity,
                collectDecomposition: true, out StirDecompositionReport thickReport);
            Require(Mathf.Abs(runnyTemperature - thickTemperature) < 0.0001f, "蝋の種類で同条件の温度が変わっています。");
            Require(thickViscosity > runnyViscosity * 2f,
                $"同温度で蝋の種類による粘度の差が出ません（Runny μ={runnyViscosity:F6}、Tenacious μ={thickViscosity:F6}）。");
            LogReleaseDecomposition(runnyReport);
            LogReleaseDecomposition(thickReport);

            StirAndRelease(fluid, WaxKind.Runny, 55f, out _, out float coldViscosity);
            Require(coldViscosity > runnyViscosity, "同じ蝋を冷やしても粘度が増しません。");

            // 2. 粘度の合否ゲートは棒オフの層状制御試験へ分離する。
            CheckControlledViscosity(fluid);
        }

        private static void CheckPouredTravel(WaxFluidSimulation fluid, WaxKind kind, float temperature,
            float expectedMarble, float expectedAir)
        {
            // 粒子間の影響を避け、大理石上と落下中の水平移動を別々の軸で測る。
            // 期待値は Tools/check_viscosity_curve.py と同じく、冷却と接触抵抗を含む0.1秒分。
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            var start = new[] { new Vector4(0f, WaxFluidSimulation.ParticleRadius, 0f, 1f), new Vector4(0f, 8f, 0f, 1f) };
            Require(fluid.TryAppendParticles(start, start.Length, temperature: temperature), "注いだ蝋の流動検証を準備できません。");
            fluid.ReleaseCheckVelocities.SetData(new[] { new Vector4(16f, 0f, 0f, 0f), new Vector4(0f, 0f, 16f, 0f) });
            int steps = Mathf.RoundToInt(0.1f / WaxFluidSimulation.StepSeconds);
            for (int i = 0; i < steps; i++) fluid.Step(false, 28f, 0f);
            Vector4[] end = Positions(fluid);
            bool pass = Mathf.Abs(end[0].x - expectedMarble) < 0.001f && Mathf.Abs(end[1].z - expectedAir) < 0.001f;
            string report = $"[05-1 水平移動] {(pass ? "PASS" : "FAIL")} {kind} / 初温 {temperature:F0}℃、初速16mm/s、"
                + $"0.1秒後の大理石上 {end[0].x:F4}mm（期待値 {expectedMarble:F3}）、落下中 {end[1].z:F4}mm（期待値 {expectedAir:F3}）";
            Require(pass, report);
            Debug.Log(report);
        }

        private static void CheckViscosityCurve(WaxFluidSimulation fluid)
        {
            float[] temperatures = { 100f, 80f, 74f, 72.5f, 60f };
            foreach (WaxKind kind in Enum.GetValues(typeof(WaxKind)))
            {
                float[] expected = Expected(kind).curve;
                for (int i = 0; i < temperatures.Length; i++)
                    CheckViscositySample(fluid, kind, temperatures[i], expected[i]);
                Require(WaxThermalModel.ViscosityAt(WaxThermalModel.SolidificationTemperature(kind), kind)
                    < WaxThermalModel.MaximumViscosity, $"{kind} が液体のうちに粘度上限に達します。");
            }
        }

        private static void CheckViscositySample(WaxFluidSimulation fluid, WaxKind kind, float target, float expected)
        {
            float modeled = WaxThermalModel.ViscosityAt(target, kind);
            float travel = StirAndRelease(fluid, kind, target, out float temperature, out float measured);
            bool pass = Mathf.Abs(modeled - expected) < 0.0005f;
            string report = $"[05-1 粘度曲線] {(pass ? "PASS" : "FAIL")} {kind} / "
                + $"CPU {target:F1}℃ μ={modeled:F6}（期待値 {expected:F3}）、"
                + $"GPU {temperature:F3}℃ μ={measured:F6}、撹拌後の移動 {travel:F4}mm";
            Require(pass, report);
            Debug.Log(report);
        }

        private static float StirAndRelease(WaxFluidSimulation fluid, WaxKind kind, float temperature,
            out float measuredTemperature, out float measuredViscosity)
            => StirAndReleaseCore(fluid, kind, temperature, out measuredTemperature, out measuredViscosity,
                collectDecomposition: false, out _);

        private static float StirAndReleaseCore(WaxFluidSimulation fluid, WaxKind kind, float temperature,
            out float measuredTemperature, out float measuredViscosity,
            bool collectDecomposition, out StirDecompositionReport report)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            fluid.SetSpoonTemperature(temperature);
            // 粒子間粘性を働かせるため、スプーン底に近接した小さな蝋だまりを置く。
            const int side = 5;
            const int layers = 2;
            const int stirSteps = 24;
            const int releaseSteps = 60;
            var particles = new Vector4[side * side * layers];
            var colors = new Vector3Int[particles.Length];
            int index = 0;
            for (int layer = 0; layer < layers; layer++)
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                float localX = (x - (side - 1) * 0.5f) * WaxFluidSimulation.Spacing;
                float localZ = (z - (side - 1) * 0.5f) * WaxFluidSimulation.Spacing;
                float localY = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius
                    + WaxFluidSimulation.SpoonCurvature * (localX * localX + localZ * localZ)
                    + layer * WaxFluidSimulation.Spacing;
                Vector3 world = fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(localX, localY, localZ));
                particles[index] = new Vector4(world.x, world.y, world.z, 0f);
                colors[index++] = WaxParticleColor.RedUnits;
            }
            Vector2 initialCenterXZ = MeanXZ(particles);
            Require(fluid.TryAppendParticles(particles, particles.Length, colors, temperature),
                "流動比較用の液体を生成できません。");
            float stirY = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius
                + WaxFluidSimulation.Spacing;
            for (int step = 0; step < stirSteps; step++)
            {
                // SetStirrer の位置と速度はスプーンローカル。位置だけ世界座標にしない。
                float localZ = -2.4f + 24f * WaxFluidSimulation.StepSeconds * step;
                fluid.SetStirrer(true, new Vector3(0f, stirY, localZ), Vector3.forward * 24f);
                fluid.Step(false, 28f, 0f);
            }
            fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
            var before = new Vector4[particles.Length];
            fluid.Positions.GetData(before, 0, 0, before.Length);
            Vector2 beforeCenterXZ = MeanXZ(before);
            Vector2 stirCenterDeltaXZ = beforeCenterXZ - initialCenterXZ;

            Vector4[] after;
            ReleaseDecompositionSample[] samples = null;
            if (collectDecomposition)
            {
                int count = particles.Length;
                var previous = new Vector4[count];
                Array.Copy(before, previous, count);
                var current = new Vector4[count];
                var cumulativePath = new float[count];
                var displacements = new float[count];
                samples = new ReleaseDecompositionSample[ReleaseDecompositionSteps.Length];
                samples[0] = new ReleaseDecompositionSample(0, Vector2.zero, 0f, 0f, 0f, 0f);
                int sampleCursor = 1;
                for (int step = 1; step <= releaseSteps; step++)
                {
                    fluid.Step(false, 28f, 0f);
                    fluid.Positions.GetData(current, 0, 0, count);
                    for (int i = 0; i < count; i++)
                        cumulativePath[i] += Vector3.Distance(previous[i], current[i]);
                    if (sampleCursor < ReleaseDecompositionSteps.Length && step == ReleaseDecompositionSteps[sampleCursor])
                    {
                        Vector2 deltaXZ = MeanXZ(current) - beforeCenterXZ;
                        float pathSum = 0f;
                        for (int i = 0; i < count; i++)
                        {
                            displacements[i] = Vector3.Distance(current[i], before[i]);
                            pathSum += cumulativePath[i];
                        }
                        Array.Sort(displacements);
                        samples[sampleCursor++] = new ReleaseDecompositionSample(
                            step,
                            deltaXZ,
                            displacements[count - 1],
                            pathSum / count,
                            Percentile(displacements, 0.50f),
                            Percentile(displacements, 0.95f));
                    }
                    (previous, current) = (current, previous);
                }
                after = previous;
            }
            else
            {
                for (int step = 0; step < releaseSteps; step++) fluid.Step(false, 28f, 0f);
                after = new Vector4[particles.Length];
                fluid.Positions.GetData(after, 0, 0, after.Length);
            }

            measuredTemperature = ReadTemperature(fluid);
            var viscosity = new float[1];
            fluid.Viscosities.GetData(viscosity, 0, 0, 1);
            measuredViscosity = viscosity[0];
            Require(Mathf.Abs(measuredViscosity - WaxThermalModel.ViscosityAt(measuredTemperature, kind)) < 0.00001f,
                "GPUの粘度が温度から計算した係数と一致しません。");
            Require(fluid.Count == particles.Length
                && fluid.ReadColorTotals() == WaxColorTotals.FromUnits(WaxParticleColor.RedUnits) * particles.Length,
                "温度・粘度を変えると質量または色が変わりました。");
            report = collectDecomposition
                ? new StirDecompositionReport(kind, temperature, measuredTemperature, measuredViscosity, stirCenterDeltaXZ, samples)
                : default;
            Vector2 afterCenterXZ = MeanXZ(after);
            return Vector2.Distance(beforeCenterXZ, afterCenterXZ);
        }

        private static Vector2 MeanXZ(Vector4[] positions)
        {
            Vector2 sum = Vector2.zero;
            for (int i = 0; i < positions.Length; i++)
                sum += new Vector2(positions[i].x, positions[i].z);
            return sum / positions.Length;
        }

        private static float Percentile(float[] sorted, float fraction)
        {
            float pos = Mathf.Clamp01(fraction) * (sorted.Length - 1);
            int lower = Mathf.FloorToInt(pos);
            int upper = Mathf.Min(lower + 1, sorted.Length - 1);
            return Mathf.Lerp(sorted[lower], sorted[upper], pos - lower);
        }

        private static void LogReleaseDecomposition(StirDecompositionReport report)
        {
            var sb = new StringBuilder();
            sb.Append($"[06-2 粘度分解] {report.Kind} {report.TargetTemperature:F0}℃ ")
              .Append($"(T={report.MeasuredTemperature:F3}℃ μ={report.MeasuredViscosity:F6} ")
              .Append($"攪拌ΔXZ=({report.StirCenterDeltaXZ.x:+0.000;-0.000},{report.StirCenterDeltaXZ.y:+0.000;-0.000})mm)");
            for (int i = 0; i < report.Samples.Length; i++)
            {
                ReleaseDecompositionSample s = report.Samples[i];
                sb.Append($" | +{s.Step}:")
                  .Append($"ΔXZ=({s.SignedCenterDeltaXZ.x:+0.000;-0.000},{s.SignedCenterDeltaXZ.y:+0.000;-0.000})")
                  .Append($" max={s.MaxDisplacement:F3} path={s.MeanPathLength:F3}")
                  .Append($" p50={s.MedianDisplacement:F3} p95={s.P95Displacement:F3}");
            }
            Debug.Log(sb.ToString());
        }

        private static void CheckControlledViscosity(WaxFluidSimulation fluid)
        {
            ControlledViscositySample runny = RunControlledViscosityTrial(fluid, WaxKind.Runny, 80f);
            ControlledViscositySample tenacious = RunControlledViscosityTrial(fluid, WaxKind.Tenacious, 80f);
            ControlledViscositySample coldRunny = RunControlledViscosityTrial(fluid, WaxKind.Runny, 55f);

            // ソルバ式 v' = (v + μ Σw(v_j - v)/(1 + Σw)) * r(μ), r(μ) = 0.78^(μ/0.42) から最小分離幅を導出。
            float minRetSep = 0.5f * (runny.ExpectedRetention - tenacious.ExpectedRetention);
            float minDecaySep = 0.5f * (tenacious.ExpectedShearDecay - runny.ExpectedShearDecay);
            float alphaMean = 0.5f * (runny.InterlayerAlpha + tenacious.InterlayerAlpha);
            float minExchangeSep = 0.5f * 2f * (tenacious.Viscosity - runny.Viscosity) * alphaMean;

            float minColdRetSep = 0.5f * (runny.ExpectedRetention - coldRunny.ExpectedRetention);
            float minColdDecaySep = 0.5f * (coldRunny.ExpectedShearDecay - runny.ExpectedShearDecay);
            float coldAlphaMean = 0.5f * (runny.InterlayerAlpha + coldRunny.InterlayerAlpha);
            float minColdExchangeSep = 0.5f * 2f * (coldRunny.Viscosity - runny.Viscosity) * coldAlphaMean;

            bool sameTempAndMu = Mathf.Abs(runny.Temperature - tenacious.Temperature) < 0.0001f
                && tenacious.Viscosity > runny.Viscosity * 2f
                && coldRunny.Viscosity > runny.Viscosity * 2f;
            bool retentionFormulaMatch = Mathf.Abs(runny.VelocityRetention - runny.ExpectedRetention) < 0.005f
                && Mathf.Abs(tenacious.VelocityRetention - tenacious.ExpectedRetention) < 0.005f
                && Mathf.Abs(coldRunny.VelocityRetention - coldRunny.ExpectedRetention) < 0.005f;
            bool retentionOrderPass = (runny.VelocityRetention - tenacious.VelocityRetention) >= minRetSep
                && (runny.VelocityRetention - coldRunny.VelocityRetention) >= minColdRetSep;
            bool shearOrderPass = runny.ShearRemaining > 0f && tenacious.ShearRemaining > 0f && coldRunny.ShearRemaining > 0f
                && (tenacious.ShearDecay - runny.ShearDecay) >= minDecaySep
                && (tenacious.ExchangeDecay - runny.ExchangeDecay) >= minExchangeSep
                && (coldRunny.ShearDecay - runny.ShearDecay) >= minColdDecaySep
                && (coldRunny.ExchangeDecay - runny.ExchangeDecay) >= minColdExchangeSep;
            bool pass = sameTempAndMu && retentionFormulaMatch && retentionOrderPass && shearOrderPass;

            string FormatSample(ControlledViscositySample s) =>
                $"{s.Kind} {s.TargetTemperature:F0}℃(T={s.Temperature:F3}℃ μ={s.Viscosity:F6} α={s.InterlayerAlpha:F4} "
                + $"保持率={s.VelocityRetention:F4}/理論{s.ExpectedRetention:F4} "
                + $"層間減衰={s.ShearDecay:F4}/理論{s.ExpectedShearDecay:F4} 交換減衰={s.ExchangeDecay:F4})";

            string report = $"[06-2 粘度制御] {(pass ? "PASS" : "FAIL")} "
                + "根拠式: v'=(v+μ*Σw(v_j-v)/(1+Σw))*r(μ), r(μ)=0.78^(μ/0.42), 1step層間減衰理論 1-r(μ)*(1-2μα) | "
                + $"{FormatSample(runny)} | {FormatSample(tenacious)} | {FormatSample(coldRunny)} | "
                + $"80℃差(R-T保持={runny.VelocityRetention - tenacious.VelocityRetention:F4}≥{minRetSep:F4}, "
                + $"T-R減衰={tenacious.ShearDecay - runny.ShearDecay:F4}≥{minDecaySep:F4}, "
                + $"T-R交換={tenacious.ExchangeDecay - runny.ExchangeDecay:F4}≥{minExchangeSep:F4}) "
                + $"温度差(R80-R55保持={runny.VelocityRetention - coldRunny.VelocityRetention:F4}≥{minColdRetSep:F4}, "
                + $"R55-R80減衰={coldRunny.ShearDecay - runny.ShearDecay:F4}≥{minColdDecaySep:F4}, "
                + $"R55-R80交換={coldRunny.ExchangeDecay - runny.ExchangeDecay:F4}≥{minColdExchangeSep:F4})";
            if (pass) Debug.Log(report);
            else Debug.LogError(report);
            Require(pass, report);
        }

        private static ControlledViscositySample RunControlledViscosityTrial(
            WaxFluidSimulation fluid, WaxKind kind, float temperature)
        {
            const int side = 5;
            const int layers = 2;
            const int perLayer = side * side;
            const int count = perLayer * layers;
            const float initialUpperSpeed = 24f;
            float baseLocalY = WaxFluidSimulation.SpoonBaseHeight + 8f;

            fluid.ResetMelting();
            fluid.SetWaxKind(kind);
            fluid.SetSpoonTemperature(temperature);
            fluid.SetStirrer(false, Vector3.zero, Vector3.zero);

            var particles = new Vector4[count];
            var colors = new Vector3Int[count];
            var initialVelocities = new Vector4[count];
            int index = 0;
            for (int layer = 0; layer < layers; layer++)
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                float localX = (x - (side - 1) * 0.5f) * WaxFluidSimulation.Spacing;
                float localZ = (z - (side - 1) * 0.5f) * WaxFluidSimulation.Spacing;
                float localY = baseLocalY + layer * WaxFluidSimulation.Spacing;
                Vector3 world = fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(localX, localY, localZ));
                particles[index] = new Vector4(world.x, world.y, world.z, 0f);
                colors[index] = WaxParticleColor.RedUnits;
                initialVelocities[index] = layer == 1 ? new Vector4(0f, 0f, initialUpperSpeed, 0f) : Vector4.zero;
                index++;
            }

            Require(fluid.TryAppendParticles(particles, count, colors, temperature),
                "粘度制御試験の粒子を準備できません。");
            fluid.ReleaseCheckVelocities.SetData(initialVelocities, 0, 0, count);
            fluid.Step(false, 28f, 0f);

            var thermal = new Vector4[count];
            var viscosities = new float[count];
            var positions = new Vector4[count];
            var velocities = new Vector4[count];
            fluid.ThermalState.GetData(thermal, 0, 0, count);
            fluid.Viscosities.GetData(viscosities, 0, 0, count);
            fluid.Positions.GetData(positions, 0, 0, count);
            fluid.ReleaseCheckVelocities.GetData(velocities, 0, 0, count);

            Require(fluid.Count == count
                && fluid.ReadColorTotals() == WaxColorTotals.FromUnits(WaxParticleColor.RedUnits) * count,
                "粘度制御試験で質量または色が変わりました。");
            Matrix4x4 worldToSpoon = fluid.SpoonToWorld.inverse;
            for (int i = 0; i < count; i++)
            {
                Vector3 local = worldToSpoon.MultiplyPoint3x4(new Vector3(positions[i].x, positions[i].y, positions[i].z));
                Require(positions[i].w < 0.5f && thermal[i].z < 0.5f
                    && local.y > SpoonFloor(fluid, local.x, local.z) + 0.01f,
                    $"粘度制御試験の粒子{i}がスプーン内の浮遊液体状態を保てません。");
            }
            float measuredTemperature = thermal[0].x;
            float measuredViscosity = viscosities[0];
            Require(Mathf.Abs(measuredViscosity - WaxThermalModel.ViscosityAt(measuredTemperature, kind)) < 0.00001f,
                "粘度制御試験でGPUの粘度が温度から計算した係数と一致しません。");

            float lowerSum = 0f;
            float upperSum = 0f;
            for (int i = 0; i < perLayer; i++)
            {
                lowerSum += velocities[i].z;
                upperSum += velocities[perLayer + i].z;
            }
            float lowerMeanZ = lowerSum / perLayer;
            float upperMeanZ = upperSum / perLayer;
            float meanZ = 0.5f * (lowerMeanZ + upperMeanZ);
            float velocityRetention = meanZ / (0.5f * initialUpperSpeed);
            float expectedRetention = Mathf.Pow(0.78f, measuredViscosity / 0.42f);
            float shearRemaining = (upperMeanZ - lowerMeanZ) / initialUpperSpeed;
            float shearDecay = 1f - shearRemaining;
            float exchangeDecay = velocityRetention > 0f ? 1f - shearRemaining / velocityRetention : float.NaN;

            float supportSq = WaxFluidSimulation.Support * WaxFluidSimulation.Support;
            float invSupportSq = 1f / supportSq;
            float alphaSum = 0f;
            for (int i = 0; i < count; i++)
            {
                Vector3 pi = new(positions[i].x, positions[i].y, positions[i].z);
                bool upperI = i >= perLayer;
                float weightSum = 0f;
                float interlayerWeight = 0f;
                for (int j = 0; j < count; j++)
                {
                    if (j == i) continue;
                    Vector3 pj = new(positions[j].x, positions[j].y, positions[j].z);
                    float d2 = (pi - pj).sqrMagnitude;
                    if (d2 >= supportSq) continue;
                    float q = Mathf.Max(0f, 1f - d2 * invSupportSq);
                    float w = q * q * q;
                    weightSum += w;
                    if (upperI != (j >= perLayer)) interlayerWeight += w;
                }
                alphaSum += interlayerWeight / (1f + weightSum);
            }
            float interlayerAlpha = alphaSum / count;
            float expectedShearRemaining = expectedRetention * (1f - 2f * measuredViscosity * interlayerAlpha);
            float expectedShearDecay = 1f - expectedShearRemaining;

            return new ControlledViscositySample(
                kind,
                temperature,
                measuredTemperature,
                measuredViscosity,
                velocityRetention,
                expectedRetention,
                upperMeanZ,
                lowerMeanZ,
                shearRemaining,
                shearDecay,
                exchangeDecay,
                interlayerAlpha,
                expectedShearRemaining,
                expectedShearDecay);
        }

        private static void CheckContacts(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            fluid.SetSpoonTemperature(100f);
            Require(fluid.TryAppendParticles(new[]
            {
                new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius, 0f, 0f)
            }, 1, null, 30f), "スプーンの接触検証を準備できません。");
            for (int i = 0; i < 120; i++) fluid.Step(false, 28f, 0f);
            float melt = fluid.MeltingTemperature;
            Require(ReadTemperature(fluid) > melt, "加熱したスプーンから蝋へ熱が伝わりません。");

            // スプーン内と流出済みの同温粒子を、落下前の1ステップだけ比較する。
            const float dt = WaxFluidSimulation.StepSeconds;
            const float ambient = WaxThermalModel.AmbientTemperature;
            float poured = ambient + (melt - ambient) * Mathf.Exp(-fluid.BulkCooling * dt);
            var pair = new[] { new Vector4(0f, 8f, 0f, 0f), new Vector4(6f, 8f, 0f, 1f) };
            var thermal = new Vector4[pair.Length];
            foreach (float spoon in new[] { ambient, WaxThermalModel.DefaultTemperatureLimit })
            {
                fluid.ResetMelting();
                fluid.SetSpoonTemperature(spoon);
                Require(fluid.TryAppendParticles(pair, pair.Length, null, melt), "スプーン上層の検証を準備できません。");
                fluid.Step(false, 28f, 0f);
                fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
                // 中央の粒子は SpoonRestHeight を差し引くと冷たいスプーンの接触範囲内にある。
                Vector3 local = fluid.SpoonToWorld.inverse.MultiplyPoint3x4(new Vector3(pair[0].x, pair[0].y, pair[0].z));
                float gap = local.y - (WaxFluidSimulation.SpoonBaseHeight + fluid.CollisionRadius);
                float spoonTemperature = Mathf.Min(spoon, fluid.TemperatureLimit);
                float contact = spoonTemperature > melt ? 1f
                    : Mathf.Clamp01(1f - gap / WaxFluidSimulation.PreviousSpacing);
                float expected = WaxThermalModel.Exchange(melt, spoonTemperature,
                    WaxThermalModel.SpoonExchange * contact, dt);
                Require(Mathf.Abs(thermal[0].x - expected) < 0.001f, "スプーン上層の加熱または放熱が不正です。");
                Require(Mathf.Abs(thermal[1].x - poured) < 0.001f, "流出済みの蝋の初回冷却が不正です。");
            }

            PrepareDepositedParticle(fluid, 80f, 8f);
            fluid.Step(false, 28f, 0f);
            float air = ReadTemperature(fluid);
            Require(air < 80f && air > 79f, "落下中の蝋の室温への放熱が不正です。");
            PrepareDepositedParticle(fluid, 80f, 8f);
            // x=6 is outside the groove; its head underside touches y=8.
            fluid.Step(true, 8f + WaxFluidSimulation.ParticleRadius, 0f);
            Require(ReadTemperature(fluid) < air - 0.1f, "接触したヘッドへ熱が逃げません。");
        }

        private static void CheckCoolingWindow(WaxFluidSimulation fluid)
        {
            var marble = CoolingWindow(fluid, WaxBaseKind.Marble);
            var silicone = CoolingWindow(fluid, WaxBaseKind.SiliconeMat);
            Require(marble.begin < silicone.begin && marble.end - marble.begin < silicone.end - silicone.begin,
                "大理石とシリコンマットで押せるまでの時間・押印温度帯の長さが変わりません。");
            fluid.SetBaseThermal(45f, fluid.BaseCapacityRatio, fluid.BaseCooling);
            var warm = CoolingWindow(fluid, WaxBaseKind.Marble);
            Require(warm.begin > marble.begin && warm.end > marble.end, "台の予熱で押印温度帯が遅くなりません。");
            fluid.SetBaseThermal(WaxThermalModel.DefaultBaseTemperature, fluid.BaseCapacityRatio, fluid.BaseCooling);
            Debug.Log($"05-1 仮の単粒子接触試験：予熱45℃の大理石 {warm.begin:F3}～{warm.end:F3}秒、25℃の大理石の押印目安 {marble.begin:F3}～{marble.end:F3}秒、シリコンマット {silicone.begin:F3}～{silicone.end:F3}秒。実物の秒数ではありません。");
        }

        private static void CheckTemperatureLimit(WaxFluidSimulation fluid)
        {
            const float lowerLimit = WaxThermalModel.InitialWaxTemperature;
            var beads = new WaxBeadMelting { Heating = true };
            for (int step = 0; step < 3600; step++) beads.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, null);
            Require(Mathf.Abs(beads.Temperature - WaxThermalModel.SpoonEquilibrium(beads.TemperatureLimit)) < 0.1f
                && beads.SpoonTemperature > 99.9f
                && beads.Temperature <= WaxThermalModel.DefaultTemperatureLimit
                && beads.SpoonTemperature <= WaxThermalModel.DefaultTemperatureLimit,
                "30秒加熱後のビーズまたはスプーンの温度が100℃上限の想定範囲外です。");
            beads.TemperatureLimit = lowerLimit;
            beads.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, null);
            Require(beads.Temperature <= lowerLimit && beads.SpoonTemperature <= lowerLimit,
                "加熱中に上限を下げてもビーズやスプーンの温度に反映されません。");

            fluid.ResetMelting();
            var position = new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.ParticleRadius, 0f, 0f);
            Require(fluid.TemperatureLimit == 100f && fluid.TryAppendParticles(new[] { position }, 1, null, 120f)
                && ReadTemperature(fluid) == fluid.TemperatureLimit,
                "液体の投入時に既定の温度上限が反映されません。");
            fluid.SetTemperatureLimit(120f);
            Require(fluid.TemperatureLimit == 100f, "温度上限を100℃より高く設定できてしまいます。");
            fluid.SetSpoonTemperature(120f);
            fluid.SetTemperatureLimit(70f);
            Require(fluid.TemperatureLimit == lowerLimit, "温度上限の下限が初期温度と一致しません。");
            fluid.Step(false, 28f, 0f);
            Require(ReadTemperature(fluid) <= lowerLimit, "液体の熱更新に新しい上限が反映されません。");
            fluid.SetTemperatureLimit(WaxThermalModel.DefaultTemperatureLimit);
        }

        // 05-1～3 の単粒子（流出タイマーなし）。接触中の平均温度を倍精度の解析解で求める。
        internal static int ContactSteps(WaxFluidSimulation fluid, float start, float end)
        {
            const double dt = WaxFluidSimulation.StepSeconds;
            const double room = WaxThermalModel.AmbientTemperature;
            double contact = fluid.BaseKind == WaxBaseKind.Marble ? fluid.MarbleExchange : fluid.SiliconeMatExchange;
            double capacity = fluid.BaseCapacityRatio * WaxBeadMelting.DefaultBatchParticles;
            double tray = fluid.BaseInitialTemperature;
            double wax = start;
            for (int step = 1; step <= WaxHeadReleaseChecks.MaximumWaitSteps; step++)
            {
                double air = step == 1 ? fluid.BulkCooling : fluid.AirCooling;
                double target = (room * air + tray * contact) / (air + contact);
                double x = (air + contact) * dt;
                double decay = Math.Exp(-x);
                double mean = target + (wax - target) * (1 - decay) / x;
                double heat = Math.Round((mean - tray) * contact * dt * WaxThermalModel.BaseHeatScale)
                    / WaxThermalModel.BaseHeatScale;
                tray = room + (tray - room + heat / capacity) * Math.Exp(-fluid.BaseCooling * dt);
                double next = target + (wax - target) * decay;
                if (wax <= WaxThermalModel.CoolingTailTemperature && target < wax)
                    next = Math.Max(room, Math.Min(next, wax - WaxThermalModel.CoolingTailSpeed * dt));
                wax = next;
                if (wax <= end) return step;
            }
            throw new InvalidOperationException("単粒子の接触冷却が120秒以内に目標温度に達しません。");
        }

        private static (float begin, float end) CoolingWindow(WaxFluidSimulation fluid, WaxBaseKind kind)
        {
            fluid.SetBaseKind(kind);
            PrepareDepositedParticle(fluid, 80f, WaxFluidSimulation.ParticleRadius);
            float begin = -1f;
            float end = -1f;
            float previous = 80f;
            for (int step = 1; step <= 1200; step++)
            {
                fluid.Step(false, 28f, 0f);
                float temperature = ReadTemperature(fluid);
                Require(temperature <= previous && temperature >= WaxThermalModel.AmbientTemperature,
                    "土台への放熱で温度が逆転または行き過ぎています。");
                previous = temperature;
                if (begin < 0f && temperature <= WaxThermalModel.StampReadyMaximum)
                    begin = step * WaxFluidSimulation.StepSeconds;
                if (temperature > WaxThermalModel.StampReadyMinimum) continue;
                end = step * WaxFluidSimulation.StepSeconds;
                break;
            }
            float expectedBegin = ContactSteps(fluid, 80f, WaxThermalModel.StampReadyMaximum) * Dt;
            float expectedEnd = ContactSteps(fluid, 80f, WaxThermalModel.StampReadyMinimum) * Dt;
            Require(begin >= 0f && end > begin && Mathf.Abs(begin - expectedBegin) < 2f * Dt
                && Mathf.Abs(end - expectedEnd) < 2f * Dt, "有限熱容量の台で押印温度帯の通過時刻が予測と異なります。");
            return (begin, end);
        }

        private static void PrepareDepositedParticle(WaxFluidSimulation fluid, float temperature, float height)
        {
            fluid.ResetMelting();
            var position = new Vector4(6f, height, 0f, 1f);
            Require(fluid.TryAppendParticles(new[] { position }, 1, null, temperature) && fluid.CapturePouredWax(),
                "注いだ蝋の温度検証を準備できません。");
            fluid.Reset();
            Require(ReadTemperature(fluid) == temperature, "注ぐ→押印の切替で温度が変わりました。");
            fluid.Step(false, 28f, 0f);
            fluid.Reset();
            Require(ReadTemperature(fluid) == temperature, "再実行時に注いだときの温度を再現できません。");
        }

        private static void CheckBatchConservation(WaxFluidSimulation fluid)
        {
            fluid.Reset(false, true);
            var positions = new Vector4[WaxBeadMelting.DefaultBatchParticles];
            fluid.Positions.GetData(positions, 0, 0, positions.Length);
            var colors = new Vector3Int[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i].w = 1f;
                colors[i] = i < WaxBeadMelting.ParticlesPerBead * 2 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;
            }
            foreach (WaxKind wax in Enum.GetValues(typeof(WaxKind)))
            foreach (WaxBaseKind substrate in new[] { WaxBaseKind.Marble, WaxBaseKind.SiliconeMat })
            {
                fluid.ResetMelting();
                fluid.SetWaxKind(wax);
                fluid.SetBaseKind(substrate);
                Require(fluid.TryAppendParticles(positions, positions.Length, colors, WaxThermalModel.DefaultTemperatureLimit),
                    "1.5gの検証を準備できません。");
                for (int step = 0; step < 30; step++) fluid.Step(false, 28f, 0f);
                int poured = fluid.ReadPouredCount();
                // Injected deposited particles already have w=1, so the transition counter stays zero.
                Require(poured == 0 && fluid.CapturePouredWax(), "注いだ蝋の分類が不正です。");
                fluid.Reset();
                for (int step = 0; step < 30; step++) fluid.Step(true, 2.3f, 0f);
                Require(fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m, "熱設定で1.5gが変わりました。");
                Require(fluid.ReadColorTotals() == WaxParticleColor.BatchColorUnits
                    && fluid.ColorErrorUnits.IsZero, "熱設定でRGB各成分の保存が崩れました。");
            }
        }

        private static float ReadTemperature(WaxFluidSimulation fluid)
        {
            var thermal = new Vector4[1];
            fluid.ThermalState.GetData(thermal, 0, 0, 1);
            return thermal[0].x;
        }
    }
}
#endif
