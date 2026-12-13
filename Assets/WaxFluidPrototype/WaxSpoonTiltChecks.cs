#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxSpoonTiltChecks
    {
        private const float Spacing = WaxFluidSimulation.Spacing;
        private const float Radius = WaxFluidSimulation.SpoonRadius;
        private const float Curvature = WaxFluidSimulation.SpoonCurvature;
        private const float BaseHeight = WaxFluidSimulation.SpoonBaseHeight;
        private const float ParticleRadius = WaxFluidSimulation.ParticleRadius;
        private const float CameraY = 50f;
        private const float HalfView = 24f;
        private const int ImageSize = 256;
        private const float SpoonOffset = 3f;
        private const float TrayPatchX = 8f;

        [MenuItem("シーリングワックス/検証/27 スプーン傾斜時の描画（ぼかし）")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback,
                "27 検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "27 流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);

            var host = new GameObject("27 スプーン傾斜時の描画 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(ImageSize, ImageSize, 24, RenderTextureFormat.ARGB32);
            try
            {
                var camera = host.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = HalfView;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 100f;
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "27 の検証カメラを URP で描画できません。");

                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();
                foreach (float tilt in new[] { 0f, 15f, 30f, 45f, 60f })
                {
                    fluid.ResetMelting();
                    fluid.SetSpoonPose(tilt, SpoonOffset);
                    Vector3 floor = fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.up * BaseHeight);
                    float level = SeedPool(fluid, tilt, floor);
                    density.SetLevelSpoon(floor, tilt == 0f ? 1f : 0f);
                    AimAt(floor);
                    var before = Capture(0f);
                    var after = Capture(WaxDensityFieldRenderer.DefaultSpoonBlurStrength);
                    CheckSurface(tilt, fluid.SpoonToWorld.inverse, floor, level, before, after);
                    if (tilt == 60f) CheckTrayPatch(before, after);
                }

                // Drive the regular solver through a pour and compare both settings on each frozen frame.
                fluid.ResetMelting();
                fluid.SetSpoonPose(0f, SpoonOffset);
                SeedPool(fluid, 0f, fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.up * BaseHeight));
                fluid.SetSpoonTemperature(fluid.TemperatureLimit);
                int stepsPerSecond = Mathf.RoundToInt(1f / WaxFluidSimulation.StepSeconds);
                for (int step = 1; step <= stepsPerSecond; step++)
                {
                    fluid.SetSpoonPose(75f * step / stepsPerSecond, SpoonOffset);
                    fluid.Step(false, 28f, 0f);
                }
                density.SetLevelSpoon(fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.up * BaseHeight), 0f);
                AimAt(Vector3.zero);
                CheckPourFrame();
                int firstPoured = fluid.ReadPouredCount();
                for (int step = 0; step < 2 * stepsPerSecond; step++)
                    fluid.Step(false, 28f, 0f);
                int poured = fluid.ReadPouredCount();
                Require(poured > 0 && poured >= firstPoured, $"27 75° で流出を確認できません（{firstPoured} → {poured}粒子）。");
                CheckPourFrame();
                Debug.Log($"[27] 75° 流出 {firstPoured} → {poured}/{fluid.Count}粒子、両時点の描画深度は追加ぼかし OFF/ON で一致。");
                Debug.Log("[27] PASS 水平の解析液面、傾斜時の高さ RMS、トレイ上の蝋、75° の注ぎ。");

                void AimAt(Vector3 center)
                {
                    camera.transform.SetPositionAndRotation(new Vector3(center.x, CameraY, center.z), Quaternion.Euler(90f, 0f, 0f));
                }

                Vector2[] Capture(float strength)
                {
                    density.SpoonBlurStrength = strength;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    var depth = density.CapturedDepth;
                    Require(depth != null && depth.width == ImageSize && depth.height == ImageSize,
                        "27 の検証カメラをフル解像度で描画できません。");
                    var readback = AsyncGPUReadback.Request(depth);
                    readback.WaitForCompletion();
                    Require(!readback.hasError, "27 描画深度を読み取れません。");
                    return readback.GetData<Vector2>().ToArray();
                }

                void CheckPourFrame()
                {
                    var before = Capture(0f);
                    var after = Capture(WaxDensityFieldRenderer.DefaultSpoonBlurStrength);
                    CheckBlend(75f, before, 0f);
                    Require(before.AsSpan().SequenceEqual(after), "27 75° の注ぎの描画深度が OFF/ON で異なります。");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static float SeedPool(WaxFluidSimulation fluid, float tilt, Vector3 floor)
        {
            float sin = Mathf.Sin(tilt * Mathf.Deg2Rad);
            float cos = Mathf.Cos(tilt * Mathf.Deg2Rad);
            float lowX = -Mathf.Min(Radius, sin / (2f * Curvature * cos));
            float bottom = sin * lowX + cos * Curvature * lowX * lowX;
            float height = tilt == 0f ? LegacyLevel(WaxBeadMelting.MaximumParticles) : 5.5f;
            var worldToSpoon = fluid.SpoonToWorld.inverse;
            var particles = new List<Vector4>();
            int reach = Mathf.CeilToInt(2f * Radius / Spacing);
            const float centerRadius = Radius - ParticleRadius;
            for (int layer = 0; (layer + 0.5f) * Spacing < height; layer++)
            for (int z = -reach; z <= reach; z++)
            for (int x = -reach; x <= reach; x++)
            {
                // Keep the world-grid top plane horizontal, with small gaps to resolve its particle-scale ripples.
                if (tilt > 0f && layer == 0 && (x + reach) % 5 < 2 && (z + reach) % 5 < 2) continue;
                var world = floor + new Vector3(x * Spacing, bottom + height - (layer + 0.5f) * Spacing, z * Spacing);
                Vector3 local = worldToSpoon.MultiplyPoint3x4(world);
                float r2 = local.x * local.x + local.z * local.z;
                if (r2 < centerRadius * centerRadius && BowlGap(local, r2) >= ParticleRadius)
                    particles.Add(new Vector4(world.x, world.y, world.z, 0f));
            }
            if (tilt == 60f)
            {
                for (int layer = 0; layer < 2; layer++)
                for (int z = -2; z <= 2; z++)
                for (int x = -2; x <= 2; x++)
                    particles.Add(new Vector4(floor.x + TrayPatchX + x * Spacing, ParticleRadius + layer * Spacing, z * Spacing, 1f));
            }
            Require(fluid.TryAppendParticles(particles.ToArray(), particles.Count, temperature: fluid.TemperatureLimit),
                $"27 {tilt}° の粒子を配置できません。");
            return tilt == 0f ? LegacyLevel(particles.Count) : bottom + height;
        }

        private static void CheckSurface(float tilt, Matrix4x4 worldToSpoon, Vector3 floor, float level, Vector2[] before, Vector2[] after)
        {
            float expectedBlend = tilt == 0f ? 1f : 0f;
            CheckBlend(tilt, before, expectedBlend);
            CheckBlend(tilt, after, expectedBlend);
            const float guard = 3f * Spacing; // Exclude the meniscus, lip and bowl wall from the RMS.
            double sumBefore = 0, sumAfter = 0, squaresBefore = 0, squaresAfter = 0;
            int count = 0;
            for (int i = 0; i < after.Length; i++)
            {
                Vector2 offset = PixelOffset(i);
                Vector3 local = worldToSpoon.MultiplyPoint3x4(floor + new Vector3(offset.x, level, offset.y));
                float r2 = local.x * local.x + local.z * local.z;
                if (r2 >= (Radius - guard) * (Radius - guard) || BowlGap(local, r2) < guard) continue;
                if (before[i].x <= 0f || after[i].x <= 0f)
                    throw new InvalidOperationException($"27 {tilt}° の液面内部に未描画の画素があります（{i}）。");
                double yBefore = CameraY - before[i].x - floor.y;
                double yAfter = CameraY - after[i].x - floor.y;
                sumBefore += yBefore;
                sumAfter += yAfter;
                squaresBefore += yBefore * yBefore;
                squaresAfter += yAfter * yAfter;
                count++;
            }
            Require(count >= 32, $"27 {tilt}° の液面内の測定点が不足しています（{count}画素）。");
            double meanBefore = sumBefore / count;
            double meanAfter = sumAfter / count;
            double rmsBefore = Math.Sqrt(Math.Max(0, squaresBefore / count - meanBefore * meanBefore));
            double rmsAfter = Math.Sqrt(Math.Max(0, squaresAfter / count - meanAfter * meanAfter));
            Debug.Log($"[27] {tilt}° spoonBlend={expectedBlend:F1}、高さ RMS OFF/ON {rmsBefore:F4}/{rmsAfter:F4} mm、"
                + $"平均高 {meanBefore:F3}/{meanAfter:F3} mm（{count}画素）。");
            if (tilt == 0f)
            {
                Require(before.AsSpan().SequenceEqual(after), "27 水平時の解析液面の描画深度が OFF/ON で異なります。");
                Require(rmsAfter <= 0.02 && Math.Abs(meanAfter - level) <= 0.5f * Spacing,
                    "27 水平時の液面が従来の平らな液面高と一致しません。");
                return;
            }
            Require(rmsAfter > 0.001 && rmsAfter <= 0.9 * rmsBefore,
                $"27 {tilt}° の追加ぼかしで粒子の起伏を残しつつ高さ RMS が 10% 以上減りませんでした。");
            Require(Math.Abs(meanAfter - meanBefore) <= 0.25f * Spacing, $"27 {tilt}° の平均液面高が許容差を超えて変化しました。");
        }

        private static void CheckBlend(float tilt, Vector2[] pixels, float expected)
        {
            int hit = Array.FindIndex(pixels, pixel => pixel.x > 0f);
            Require(hit >= 0, $"27 {tilt}° の液面が描画されません。");
            Require(pixels[hit].y == expected, $"27 {tilt}° spoonBlend={pixels[hit].y:F4} / {expected:F4}");
        }

        private static void CheckTrayPatch(Vector2[] before, Vector2[] after)
        {
            int hits = 0;
            for (int i = 0; i < before.Length; i++)
            {
                Vector2 offset = PixelOffset(i);
                if (Mathf.Abs(offset.x - TrayPatchX) > Spacing || Mathf.Abs(offset.y) > Spacing) continue;
                if (before[i].x > CameraY - 2f * Spacing) hits++;
                if (!before[i].Equals(after[i]))
                    throw new InvalidOperationException("27 60° でトレイ上の蝋の描画深度が OFF/ON で異なります。");
            }
            Require(hits > 0, "27 トレイ上の検証用の蝋が描画されません。");
        }

        private static Vector2 PixelOffset(int index)
        {
            var pixel = new Vector2(index % ImageSize + 0.5f, index / ImageSize + 0.5f);
            return pixel * (2f * HalfView / ImageSize) - Vector2.one * HalfView;
        }

        private static float BowlGap(Vector3 local, float r2)
            => (local.y - BaseHeight - Curvature * r2) / Mathf.Sqrt(1f + 4f * Curvature * Curvature * r2);

        private static float LegacyLevel(int count) => Mathf.Sqrt(2f * Curvature * (Spacing * Spacing * Spacing) * count / Mathf.PI);
    }
}
#endif
