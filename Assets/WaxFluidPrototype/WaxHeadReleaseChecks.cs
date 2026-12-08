#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Sealingwax.Prototype
{
    public static class WaxHeadReleaseChecks
    {
        [MenuItem("シーリングワックス/検証/05-3 ヘッドを外す")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using (var fluid = new WaxFluidSimulation())
            {
                // 仮の試験条件。GUIと同じ3段階の上昇速度、既存の傾き・位置ずらしを使う。
                foreach (float speed in new[] { 5f, 22f, 50f })
                {
                    CheckLiquidContact(fluid, speed, -10f, -6f);
                    CheckLiquidContact(fluid, speed, 0f, 0f);
                    CheckLiquidContact(fluid, speed, 10f, 6f);
                    CheckEarlyAndColdImprint(fluid, speed);
                }
                CheckCoolingTimes(fluid);
                CheckBatchConservation(fluid);
                CheckReset(fluid);
            }
            WaxSolidificationChecks.Run(); // 05-2 → 05-1 → 04-2 → 04-1 → 03-2 → 03-1 の回帰検証。
            Debug.Log("05-3 ヘッドを外すのGPU検証に合格しました。3段階の速度、傾き・位置ずらし、液体だけの付着、早い離型の凹凸・色位置の変化、冷えた凹凸と粒子ごとの色の完全保持、設定別の冷却時間、1.5g・赤0.6g・金0.9gの保存、リセット、および既存の検証を確認済み。実際の印影・筋と描画負荷はPCの試験シーンでも確認してください。");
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
            var colors = new[] { WaxParticleColor.Units, 0, WaxParticleColor.Units, 0 };
            Prepare(fluid, points, colors, 80f);
            // 最後の1粒だけ固化。固液共存中でも固化部は引きずられない。
            fluid.ThermalState.SetData(new[] { new Vector4(25f, 1f, 1f, 0f) }, 0, 3, 1);
            fluid.Step(true, height, tilt, offset);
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
            CheckTotals(fluid, points.Length, 2L * WaxParticleColor.Units);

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
            var colors = new[] { WaxParticleColor.Units, 0, WaxParticleColor.Units };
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
            CheckTotals(fluid, imprint.Length, 2L * WaxParticleColor.Units);

            Prepare(fluid, imprint, colors, WaxThermalModel.AmbientTemperature);
            fluid.ReadThermalSummary();
            Require(fluid.CanReleaseHead, "全粒子が固化しても離型可の目安になりません。");
            fluid.Step(true, height, 0f);
            Lift(fluid, height, speed);
            for (int i = 0; i < 240; i++) fluid.Step(false, 28f, 0f);
            SameAll(imprint, Positions(fluid), "冷えた凹凸が離型または時間経過で変形しました。");
            SameColors(colors, Colors(fluid));
            CheckTotals(fluid, imprint.Length, 2L * WaxParticleColor.Units);
        }

        private static void CheckCoolingTimes(WaxFluidSimulation fluid)
        {
            foreach (WaxKind wax in new[] { WaxKind.Runny, WaxKind.Tenacious })
            foreach (float temperature in new[] { 60f, 80f })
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
            Prepare(fluid, initial, new[] { WaxParticleColor.Units }, temperature);
            fluid.SetWaxKind(wax);
            fluid.SetBaseKind(substrate);
            // 仮の短い押し行程。粒子は土台に接触し、既存05-1の熱交換だけで自然に冷える。
            float height = 2.3f + WaxFluidSimulation.Spacing;
            while (height > 2.3f)
            {
                height = Mathf.MoveTowards(height, 2.3f, speed * WaxFluidSimulation.StepSeconds);
                fluid.Step(true, height, 0f);
            }
            fluid.ReadThermalSummary();
            Require(!fluid.CanReleaseHead, "冷却前から全粒子が固化しています。");
            float wait = 0f;
            // 仮の検証上限40秒・計測刻み0.5秒。表示の目安と同じ判定を使う。
            for (int sample = 0; sample < 80 && !fluid.CanReleaseHead; sample++)
            {
                for (int step = 0; step < 60; step++) fluid.Step(true, height, 0f);
                wait += 60 * WaxFluidSimulation.StepSeconds;
                fluid.ReadThermalSummary();
            }
            Require(fluid.CanReleaseHead && fluid.Temperature <= WaxThermalModel.SolidificationTemperature,
                "自然冷却後に離型の目安に達しません。");
            Vector4[] cooled = Positions(fluid);
            int[] colors = Colors(fluid);
            Lift(fluid, height, speed);
            SameAll(cooled, Positions(fluid), "自然冷却した蝋が離型で移動しました。");
            SameColors(colors, Colors(fluid));
            CheckTotals(fluid, 1, WaxParticleColor.Units);
            Debug.Log($"05-3 小配置の仮計測：{(wax == WaxKind.Runny ? "サラサラな蝋" : "粘り強い蝋")}／"
                + $"{(substrate == WaxBaseKind.Marble ? "大理石" : "シリコンマット")}／初温 {temperature:F0}℃／"
                + $"押す・上げる {speed:F0}mm/s／押し切り後 {wait:F2}秒／固化100%。計測刻み0.5秒。実物や1.5gの秒数ではありません。");
            return wait;
        }

        private static void CheckBatchConservation(WaxFluidSimulation fluid)
        {
            fluid.ResetSolidificationTrial();
            Vector4[] points = Positions(fluid);
            var colors = new int[points.Length];
            for (int i = 0; i < colors.Length; i++)
                colors[i] = i < WaxBeadMelting.ParticlesPerBead * 2 ? WaxParticleColor.Units : 0;
            foreach (WaxKind wax in new[] { WaxKind.Runny, WaxKind.Tenacious })
            foreach (WaxBaseKind substrate in new[] { WaxBaseKind.Marble, WaxBaseKind.SiliconeMat })
            {
                Prepare(fluid, points, colors, 80f);
                fluid.SetWaxKind(wax);
                fluid.SetBaseKind(substrate);
                for (int step = 0; step < 30; step++) fluid.Step(true, 2.3f, 0f);
                CheckBatchTotals(fluid);
                Lift(fluid, 2.3f, 22f);
                CheckBatchTotals(fluid);
                // 自然冷却した実際の押印配置でも、離型前後の粒子ごとの位置・配合を照合する。
                fluid.Reset();
                for (int sample = 0; sample < 80; sample++)
                {
                    for (int step = 0; step < 60; step++) fluid.Step(true, 2.3f, 0f);
                    fluid.ReadThermalSummary();
                    if (fluid.CanReleaseHead) break;
                }
                Require(fluid.CanReleaseHead, "1.5gの押印が40秒以内に固まりません。");
                Vector4[] cooled = Positions(fluid);
                int[] cooledColors = Colors(fluid);
                Lift(fluid, 2.3f, 22f);
                SameAll(cooled, Positions(fluid), "自然冷却した1.5gの印影が離型で変わりました。");
                SameColors(cooledColors, Colors(fluid));
                CheckBatchTotals(fluid);
            }
        }

        private static void CheckReset(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            fluid.ReadThermalSummary();
            Require(!fluid.CanReleaseHead && fluid.Count == 0, "空のスプーンが離型可になっています。");
            // 仮のリセット試験: 既存の2.3 mmの隙間から0.1 / 0.2 mmだけ上げる。
            var point = new[] { new Vector4(6f, 2.3f - WaxFluidSimulation.ParticleRadius, 0f, 1f) };
            Prepare(fluid, point, new[] { WaxParticleColor.Units }, 80f);
            fluid.Step(true, 2.3f, 0f);
            fluid.Step(true, 2.4f, 0f, 0f, true);
            fluid.Reset();
            // 前の上昇・付着履歴を参照せず、最初のステップでは引きずらない。
            fluid.Step(true, 2.5f, 0f, 0f, true);
            Require(Positions(fluid)[0].y < point[0].y, "リセット後に前回の離型履歴が残っています。");
        }

        private static void Prepare(WaxFluidSimulation fluid, Vector4[] points, int[] colors, float temperature)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetGrooveWidth(WaxFluidSimulation.DefaultGrooveWidth);
            Require(fluid.TryAppendParticles(points, points.Length, colors, temperature) && fluid.CapturePouredWax(),
                "離型検証の粒子を準備できません。");
            fluid.Reset();
        }

        private static void Lift(WaxFluidSimulation fluid, float height, float speed)
        {
            while (height < 28f)
            {
                height = Mathf.MoveTowards(height, 28f, speed * WaxFluidSimulation.StepSeconds);
                fluid.Step(height < 28f, height, 0f, 0f, true);
            }
        }

        private static float Relief(Vector4[] points) => points[1].y - (points[0].y + points[2].y) * 0.5f;

        private static void CheckBatchTotals(WaxFluidSimulation fluid)
        {
            Require(fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m, "離型で投入量1.5gが変わりました。");
            CheckTotals(fluid, WaxBeadMelting.MaximumParticles, WaxParticleColor.BatchRedUnits);
            Require(WaxParticleColor.Grams(fluid.ReadColorTotals()) == 0.6m
                && WaxParticleColor.Grams((long)fluid.Count * WaxParticleColor.Units - fluid.ReadColorTotals()) == 0.9m,
                "離型で赤0.6gまたは金0.9gが変わりました。");
        }

        private static void CheckTotals(WaxFluidSimulation fluid, int count, long red)
        {
            Require(fluid.Count == count && fluid.ReadColorTotals() == red && fluid.ColorErrorUnits == 0,
                "離型で質量または色の総量が変わりました。");
            foreach (int color in Colors(fluid))
                Require(color >= 0 && color <= WaxParticleColor.Units, "離型後の色成分が範囲外です。");
            // 仮の床位置の検証許容差は既存チェックと同じ0.001 mm。
            foreach (Vector4 point in Positions(fluid))
                Require(!float.IsNaN(point.sqrMagnitude) && !float.IsInfinity(point.sqrMagnitude)
                    && point.y >= WaxFluidSimulation.ParticleRadius - 0.001f, "離型後に非数または床抜けがあります。");
        }

        private static Vector4[] Positions(WaxFluidSimulation fluid)
        {
            var data = new Vector4[fluid.Count];
            fluid.Positions.GetData(data, 0, 0, data.Length);
            return data;
        }

        private static int[] Colors(WaxFluidSimulation fluid)
        {
            var data = new int[fluid.Count];
            fluid.RedUnits.GetData(data, 0, 0, data.Length);
            return data;
        }

        private static void SameAll(Vector4[] expected, Vector4[] actual, string message)
        {
            Require(expected.Length == actual.Length, message);
            for (int i = 0; i < expected.Length; i++) Same(expected[i], actual[i], message);
        }

        private static void Same(Vector4 expected, Vector4 actual, string message) => Require(expected.Equals(actual), message);

        private static void SameColors(int[] expected, int[] actual)
        {
            Require(expected.Length == actual.Length, "離型前後で色の粒子数が変わりました。");
            for (int i = 0; i < expected.Length; i++)
                Require(expected[i] == actual[i], "固化した粒子の配合が離型で変わりました。");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
