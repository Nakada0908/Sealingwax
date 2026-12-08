#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // Like 03-2, run the real GPU kernels without editing a scene or prefab.
    public static class WaxParticleColorChecks
    {
        [MenuItem("シーリングワックス/検証/04-2 マーブル表面")]
        public static void RunMarbleSurface()
        {
            Run(); // 03-1・03-2・04-1の質量と色の総量も再確認する。
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            CheckStampOffset(fluid);
            CheckSurfaceFilter();
            Debug.Log("04-2 マーブル表面の検証に合格しました。左右の押す位置・正負の傾き・溝位置と色の保存、表面の細い筋・均一色・形状の平滑化・空画素を確認済み。実際に注いで押した筋と押し跡はF・V・Xキーまたは画面のボタンで確認してください。");
        }

        [MenuItem("シーリングワックス/検証/04-1 色の総量保存")]
        public static void Run()
        {
            WaxBeadMeltingChecks.RunMixPour(); // Includes the 03-1 integer mass regression checks.
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);

            foreach (bool lowAmount in new[] { false, true })
            {
                fluid.Reset(lowAmount, true);
                long red = fluid.ExpectedRedUnits;
                Require(red > 0 && red < (long)fluid.Count * WaxParticleColor.Units, "初期配置に２色がありません。");
                CheckTotals(fluid, red, "押印の初期配置");
                Steps(fluid, 120);
                CheckTotals(fluid, red, "押印の途中");
            }

            CheckLocalExchange(fluid);
            CheckBatch(fluid);
            fluid.ResetMelting();
            Require(fluid.Count == 0 && fluid.ExpectedRedUnits == 0 && fluid.ReadColorTotals() == 0,
                "空のスプーンに前回の色が残っています。");
            Debug.Log("04-1 色の総量保存に合格しました。初期・融解途中・未撹拌・撹拌途中・撹拌後・注ぎ後・押印引き継ぎ・再実行を確認済み。赤0.600000g＋金0.900000g＝1.5g、色の許容差は±0.000001g。粒子表示と表面表示の筋は試験シーンでも確認してください。");
        }

        private static void CheckLocalExchange(WaxFluidSimulation fluid)
        {
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * 64f
                + WaxFluidSimulation.ParticleRadius * Mathf.Sqrt(1f + 4f * WaxFluidSimulation.SpoonCurvature
                    * WaxFluidSimulation.SpoonCurvature * 64f);
            var positions = new[]
            {
                new Vector4(8f, y, 0f, 0f),
                new Vector4(8f, y + WaxFluidSimulation.Spacing, 0f, 0f),
                new Vector4(-8f, y, 0f, 0f) // Outside the other particles' support and rod influence.
            };
            var colors = new[] { WaxParticleColor.Units, 0, WaxParticleColor.Units };
            long expected = 2L * WaxParticleColor.Units;
            fluid.ResetMelting();
            Require(!fluid.TryAppendParticles(positions, 3, new[] { -1, 0, 0 })
                && fluid.Count == 0 && fluid.ExpectedRedUnits == 0, "不正な色の生成失敗時に量が変わりました。");
            Require(fluid.TryAppendParticles(positions, 3, colors), "交換試験の粒子を生成できません。");
            Steps(fluid, 240);
            CheckTotals(fluid, expected, "未撹拌");
            int[] idle = ReadColors(fluid);
            Require(idle[0] - idle[1] > WaxParticleColor.Units * 0.8f, "混ぜていないのに色の境界が消えました。");

            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions, 3, colors), "撹拌試験の粒子を生成できません。");
            // Use the same rod interaction as 03-2. Follow the pair to keep it inside the rod's influence.
            var current = new Vector4[3];
            for (int step = 0; step < 240; step++)
            {
                fluid.Positions.GetData(current, 0, 0, 3);
                Vector3 tip = new(current[0].x, current[0].y, current[0].z);
                fluid.SetStirrer(true, tip, Vector3.forward * 24f);
                fluid.Step(false, 28f, 0f);
                if (step == 3)
                {
                    CheckTotals(fluid, expected, "筋が残る撹拌途中");
                    int[] partial = ReadColors(fluid);
                    Require(partial[0] > partial[1] && partial[0] < WaxParticleColor.Units && partial[1] > 0,
                        "筋が残る途中の色交換を確認できません。");
                }
            }
            CheckTotals(fluid, expected, "均一に近い撹拌後");
            int[] mixed = ReadColors(fluid);
            Require(Math.Abs(mixed[0] - mixed[1]) < WaxParticleColor.Units * 0.1f,
                "同じ配合で混ぜ続けても均一に近づきません。");
            Require(mixed[2] == WaxParticleColor.Units, "離れた粒子の色が交換されました。");
        }

        private static void CheckStampOffset(WaxFluidSimulation fluid)
        {
            // 離れた4粒で、左右の外縁と中心の溝がヘッドと一緒に動くことを確認。
            var initial = new[]
            {
                new Vector4(-15f, 8f, 0f, 1f), new Vector4(-6f, 8f, 0f, 1f),
                new Vector4(6f, 8f, 0f, 1f), new Vector4(15f, 8f, 0f, 1f)
            };
            var colors = new[] { WaxParticleColor.Units, 0, WaxParticleColor.Units, 0 };
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(initial, initial.Length, colors) && fluid.CapturePouredWax(),
                "押す位置の検証用粒子を引き継げません。");
            var positions = new Vector4[initial.Length];
            foreach (float offset in new[] { -6f, 0f, 6f })
            foreach (float degrees in new[] { -10f, 0f, 10f })
            {
                fluid.Reset();
                float tilt = degrees * Mathf.Deg2Rad;
                float height = 2.3f + Mathf.Abs(Mathf.Tan(tilt))
                    * (WaxFluidSimulation.StampRadius + WaxFluidSimulation.ParticleRadius);
                fluid.Step(true, height, tilt, offset);
                fluid.Positions.GetData(positions);
                for (int i = 0; i < positions.Length; i++)
                {
                    float localX = initial[i].x - offset;
                    if (Mathf.Abs(localX) >= WaxFluidSimulation.StampRadius + WaxFluidSimulation.ParticleRadius)
                    {
                        Require(positions[i].y > 7.9f, "ヘッドの外側の粒子まで押されています。");
                        continue;
                    }
                    float expected = height + Mathf.Tan(tilt) * localX - WaxFluidSimulation.ParticleRadius
                        + (Mathf.Abs(localX) < fluid.GrooveWidth * 0.5f ? WaxFluidSimulation.GrooveDepth : 0f);
                    Require(Mathf.Abs(positions[i].y - expected) < 0.0001f,
                        "押す位置・傾き・溝の衝突位置が一致しません。");
                }
                Require(fluid.Count == initial.Length, "押す位置の変更で質量が変わりました。");
                CheckTotals(fluid, 2L * WaxParticleColor.Units, "押す位置と傾きを変えた後");
            }
        }

        private static void CheckSurfaceFilter()
        {
            Shader shader = Resources.Load<Shader>("WaxFluidSurface");
            Require(shader != null && shader.isSupported && !ShaderUtil.ShaderHasError(shader),
                "表面シェーダーを利用できません。");
            const int size = 64;
            var source = new Texture2D(size, size, TextureFormat.RGFloat, false, true)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var horizontal = new RenderTexture(size, size, 0, RenderTextureFormat.RGFloat, RenderTextureReadWrite.Linear)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var smoothed = new RenderTexture(horizontal.descriptor)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var readback = new Texture2D(size, size, TextureFormat.RGFloat, false, true);
            var material = new Material(shader);
            RenderTexture previous = RenderTexture.active;
            try
            {
                Require(horizontal.Create() && smoothed.Create(), "表面検証用の浮動小数点画像を生成できません。");
                var pixels = new Vector2[size * size];
                for (int y = 4; y < size - 4; y++)
                for (int x = 4; x < size - 4; x++)
                {
                    // 2画素幅の筋、均一に混ぜた領域、小さな深度の突起。
                    float red = x >= 44 && x < 56 ? 0.4f : (x / 2 % 2 == 0 ? 0.8f : 0.2f);
                    float depth = x >= 31 && x <= 32 && y >= 31 && y <= 32 ? 10.2f : 10f;
                    pixels[y * size + x] = new Vector2(depth, red);
                }
                source.SetPixelData(pixels, 0);
                source.Apply(false, false);
                using (var commands = new CommandBuffer())
                {
                    DrawFilter(commands, material, source, horizontal, new Vector4(3f / size, 0f, 0f, 0f));
                    DrawFilter(commands, material, horizontal, smoothed, new Vector4(0f, 3f / size, 0f, 0f));
                    Graphics.ExecuteCommandBuffer(commands);
                }
                RenderTexture.active = smoothed;
                readback.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                readback.Apply(false, false);
                Color redPixel = readback.GetPixel(32, 32);
                Require(redPixel.g > 0.75f && readback.GetPixel(34, 32).g < 0.25f,
                    "表面のぼかしで細い赤・金の筋が消えています。");
                Require(redPixel.r > 10f && redPixel.r < 10.2f, "筋を残す設定で形状の平滑化が失われています。");
                Require(Mathf.Abs(readback.GetPixel(48, 32).g - 0.4f) < 0.00001f,
                    "均一に混ざった色が表面表示で変わっています。");
                Require(readback.GetPixel(0, 32).r == 0f && readback.GetPixel(0, 32).g == 0f,
                    "空画素に深度または色がにじんでいます。");
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(horizontal);
                UnityEngine.Object.DestroyImmediate(smoothed);
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        private static void DrawFilter(CommandBuffer commands, Material material, Texture source,
            RenderTexture destination, Vector4 step)
        {
            var properties = new MaterialPropertyBlock();
            properties.SetTexture("_WaxDepthTexture", source);
            properties.SetVector("_WaxBlurStep", step);
            properties.SetFloat("_WaxBlurSigma", WaxFluidSimulation.Spacing * 0.5f);
            // 表面描画と同じ仮設定で、形状と色のフィルター範囲を分ける。
            properties.SetVector("_WaxColorBlurStep", step * 0.25f);
            properties.SetFloat("_WaxColorBlurSigma", 0.12f);
            commands.SetRenderTarget(destination);
            commands.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3, 1, properties);
        }

        private static void CheckBatch(WaxFluidSimulation fluid)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "ビーズ検証用のシェーダーが見つかりません。");
            var parent = new GameObject("色の総量検証用") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                fluid.ResetMelting();
                using var stage = new WaxMeltingStage(parent.transform, lit, fluid);
                var model = new WaxBeadMelting();
                Require(model.AddBatch(), "ビーズを投入できません。");
                CheckBatchTotals(fluid, model, "全量が固形の初期状態");
                model.Heating = true;
                bool sawPartial = false;
                Func<int, int, int, bool> emit = (bead, first, count) => stage.Emit(bead, first, count, model.Temperature);
                for (int step = 0; step < 1800; step++)
                {
                    model.Step(WaxFluidSimulation.StepSeconds, emit);
                    fluid.SetSpoonTemperature(model.SpoonTemperature);
                    stage.StepStirrer(false, 3f);
                    fluid.Step(false, 28f, 0f);
                    if (step % 120 == 0)
                    {
                        CheckBatchTotals(fluid, model, "融解途中");
                        sawPartial |= fluid.Count > 0 && model.SolidGrams > 0m;
                    }
                }
                Require(sawPartial && model.SolidGrams == 0m && fluid.Count == WaxBeadMelting.MaximumParticles,
                    "固液共存を経て全量1.5gが溶けませんでした。");
                CheckBatchTotals(fluid, model, "未撹拌の融解後");
                double unmixedVariance = Variance(ReadColors(fluid));
                Require(unmixedVariance > 0.05, "混ぜる前に色の筋が消えています。");
                for (int step = 0; step < 1440; step++)
                {
                    stage.StepStirrer(true, 3f);
                    fluid.Step(false, 28f, 0f);
                    if (step == 239)
                    {
                        CheckBatchTotals(fluid, model, "棒で撹拌途中");
                    }
                }
                CheckBatchTotals(fluid, model, "棒で撹拌後");
                Require(Variance(ReadColors(fluid)) < unmixedVariance, "03-2のかき混ぜ棒で色が混ざりません。");

                fluid.SetStirrer(false, Vector3.zero, Vector3.zero);
                fluid.SetSpoonPose(75f, 0f);
                Steps(fluid, 1200);
                CheckBatchTotals(fluid, model, "注いだ後");
                int pouredCount = fluid.ReadPouredCount();
                Require(pouredCount > 0, "色の付いた蝋を注げませんでした。");
                var positions = new Vector4[fluid.Count];
                fluid.Positions.GetData(positions, 0, 0, positions.Length);
                int[] colors = ReadColors(fluid);
                var pouredColors = new List<int>();
                long containedRed = 0;
                long pouredRed = 0;
                for (int i = 0; i < colors.Length; i++)
                {
                    if (positions[i].w >= 0.5f)
                    {
                        pouredColors.Add(colors[i]);
                        pouredRed += colors[i];
                    }
                    else
                    {
                        containedRed += colors[i];
                    }
                }
                Require(pouredColors.Count == pouredCount && containedRed + pouredRed == WaxParticleColor.BatchRedUnits,
                    "スプーン内と注いだ分の色が投入量と一致しません。");
                Require((fluid.Count - pouredCount) * WaxBeadMelting.GramsPerParticle
                    + pouredCount * WaxBeadMelting.GramsPerParticle == 1.5m, "残量＋注いだ量が1.5gではありません。");
                Require(fluid.CapturePouredWax(), "注いだ色を保存できません。");
                fluid.Reset();
                Require(fluid.Count == pouredCount, "押印への引き継ぎで量が変わりました。");
                CheckTotals(fluid, pouredRed, "押印に引き継いだ後");
                int[] captured = ReadColors(fluid);
                for (int i = 0; i < captured.Length; i++)
                {
                    Require(captured[i] == pouredColors[i], "押印への切替で粒子の色が変わりました。");
                }
                for (int step = 0; step < 60; step++)
                {
                    fluid.Step(true, 2.3f, 0f);
                }
                CheckTotals(fluid, pouredRed, "引き継いだ蝋の押印後");
                fluid.Reset();
                CheckTotals(fluid, pouredRed, "注いだ配置の再実行");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static void CheckBatchTotals(WaxFluidSimulation fluid, WaxBeadMelting model, string phase)
        {
            long solidRed = 0;
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
            {
                solidRed += (long)model.RemainingParticles(bead) * WaxParticleColor.BeadRedUnits(bead);
            }
            Require(model.SolidGrams + fluid.Count * WaxBeadMelting.GramsPerParticle == model.InputGrams,
                phase + "：固形分＋液体分が投入量と一致しません。");
            CheckTotals(fluid, WaxParticleColor.BatchRedUnits - solidRed, phase);
        }

        private static void CheckTotals(WaxFluidSimulation fluid, long expectedRed, string phase)
        {
            int[] colors = ReadColors(fluid);
            long red = 0;
            long gold = 0;
            foreach (int color in colors)
            {
                Require(color >= 0 && color <= WaxParticleColor.Units, phase + "：色成分が範囲外です。");
                red += color;
                gold += WaxParticleColor.Units - color;
            }
            long expectedGold = (long)fluid.Count * WaxParticleColor.Units - expectedRed;
            Require(Math.Abs(WaxParticleColor.Grams(red - expectedRed)) <= WaxParticleColor.ToleranceGrams
                && Math.Abs(WaxParticleColor.Grams(gold - expectedGold)) <= WaxParticleColor.ToleranceGrams,
                phase + "：赤または金の総量が許容差を超えています。");
            Require(red == expectedRed && fluid.ReadColorTotals() == red && fluid.ColorErrorUnits == 0,
                phase + "：整数の色総量または画面計測が一致しません。");
        }

        private static int[] ReadColors(WaxFluidSimulation fluid)
        {
            var colors = new int[fluid.Count];
            if (colors.Length > 0)
            {
                fluid.RedUnits.GetData(colors, 0, 0, colors.Length);
            }
            return colors;
        }

        private static double Variance(int[] colors)
        {
            double mean = 0;
            foreach (int color in colors)
            {
                mean += color / (double)WaxParticleColor.Units;
            }
            mean /= colors.Length;
            double variance = 0;
            foreach (int color in colors)
            {
                variance += Math.Pow(color / (double)WaxParticleColor.Units - mean, 2);
            }
            return variance / colors.Length;
        }

        private static void Steps(WaxFluidSimulation fluid, int count)
        {
            for (int step = 0; step < count; step++)
            {
                fluid.Step(false, 28f, 0f);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
#endif
