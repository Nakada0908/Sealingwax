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
        private const float CameraY = 50f;
        private const float HalfView = 24f;
        private const int ImageSize = 256;
        private const float HeightTolerance = Spacing; // mm, one particle spacing.

        [MenuItem("シーリングワックス/検証/27 スプーン傾斜時の描画")]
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
                camera.GetUniversalAdditionalCameraData();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "27 の検証カメラを URP で描画できません。");

                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture(spoonSurface: true);
                foreach (float tilt in new[] { 0f, 15f, 30f, 45f, 60f, 75f })
                {
                    fluid.ResetMelting();
                    fluid.SetSpoonPose(tilt, 3f);
                    Vector3 floor = fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.up * BaseHeight);
                    SeedPool(fluid, tilt, floor);
                    camera.transform.SetPositionAndRotation(new Vector3(floor.x, CameraY, floor.z), Quaternion.Euler(90f, 0f, 0f));
                    Vector4[] particles = Capture(0f);
                    Vector4[] analytic = Capture(WaxFluidDemo.SpoonSurfaceTiltWeight(tilt));
                    CheckSurface(tilt, fluid, floor, particles, analytic);
                }
                Debug.Log("27 合格：0/15/30/45/60° の液面高と 75° の粒子描画への復帰を確認。");

                Vector4[] Capture(float strength)
                {
                    density.SetSpoonSurfaceStrength(strength);
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    var depth = density.CapturedDepth;
                    Require(depth != null, "27 描画深度が見つかりません。");
                    var readback = AsyncGPUReadback.Request(depth);
                    readback.WaitForCompletion();
                    Require(!readback.hasError, "27 描画深度を読み取れません。");
                    return readback.GetData<Vector4>().ToArray();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void SeedPool(WaxFluidSimulation fluid, float tilt, Vector3 floor)
        {
            // A settled pool on a world-space lattice, with the top centers half a spacing
            // below a horizontal plane. Keep this input fixed across both GPU renders.
            float sin = Mathf.Sin(tilt * Mathf.Deg2Rad);
            float cos = Mathf.Cos(tilt * Mathf.Deg2Rad);
            float lowX = -Mathf.Min(Radius, sin / (2f * Curvature * cos));
            float bottom = sin * lowX + cos * Curvature * lowX * lowX;
            float height = tilt == 0f ? LegacyLevel(WaxBeadMelting.MaximumParticles) : 5.5f;
            var worldToSpoon = fluid.SpoonToWorld.inverse;
            var particles = new List<Vector4>();
            int reach = Mathf.CeilToInt(2f * Radius / Spacing);
            const float particleRadius = WaxFluidSimulation.ParticleRadius;
            const float centerRadius = Radius - particleRadius;
            for (float dy = height - 0.5f * Spacing; dy > 0f; dy -= Spacing)
            for (int z = -reach; z <= reach; z++)
            for (int x = -reach; x <= reach; x++)
            {
                Vector3 world = floor + new Vector3(x * Spacing, bottom + dy, z * Spacing);
                Vector3 local = worldToSpoon.MultiplyPoint3x4(world);
                float r2 = local.x * local.x + local.z * local.z;
                float gap = (local.y - BaseHeight - Curvature * r2) / Mathf.Sqrt(1f + 4f * Curvature * Curvature * r2);
                if (r2 < centerRadius * centerRadius && gap >= particleRadius)
                    particles.Add(new Vector4(world.x, world.y, world.z, 0f));
            }
            Require(fluid.TryAppendParticles(particles.ToArray(), particles.Count), $"27 {tilt}° の粒子を配置できません。");
        }

        private static void CheckSurface(float tilt, WaxFluidSimulation fluid, Vector3 floor, Vector4[] particles, Vector4[] analytic)
        {
            int firstHit = Array.FindIndex(analytic, pixel => pixel.x > 0f);
            Require(firstHit >= 0, $"27 {tilt}° の液面が描画されません。");
            float level = analytic[firstHit].z;
            float blend = analytic[firstHit].w;
            float expectedBlend = tilt <= 45f ? 1f : tilt == 60f ? 0.5f : 0f;
            Require(Mathf.Abs(blend - expectedBlend) < 0.0001f, $"27 {tilt}° spoonBlend={blend:F4} / {expectedBlend:F4}");
            if (tilt == 75f)
            {
                SameAll(particles, analytic, "27 75° の描画が粒子描画と一致しません。");
                Debug.Log($"[27] 75° spoonBlend={blend:F3}、粒子描画と一致。");
                return;
            }
            if (tilt == 0f)
                Require(Mathf.Abs(level - LegacyLevel(fluid.Count)) < 0.00001f, "27 水平時の液面が従来の体積式と一致しません。");

            var worldToSpoon = fluid.SpoonToWorld.inverse;
            const float guard = 3f * Spacing; // Exclude the rounded meniscus, rim and wall.
            int count = 0;
            double particleTotal = 0, analyticTotal = 0, particleSquares = 0, analyticSquares = 0;
            for (int i = 0; i < analytic.Length; i++)
            {
                if (analytic[i].x <= 0f || particles[i].x <= 0f) continue;
                float dx = ((i % ImageSize + 0.5f) / ImageSize - 0.5f) * (2f * HalfView);
                float dz = ((i / ImageSize + 0.5f) / ImageSize - 0.5f) * (2f * HalfView);
                Vector3 local = worldToSpoon.MultiplyPoint3x4(floor + new Vector3(dx, level, dz));
                float r2 = local.x * local.x + local.z * local.z;
                if (r2 >= (Radius - guard) * (Radius - guard) || local.y - BaseHeight - Curvature * r2 < guard) continue;
                double particleY = CameraY - particles[i].x - floor.y;
                double analyticY = CameraY - analytic[i].x - floor.y;
                particleTotal += particleY;
                analyticTotal += analyticY;
                particleSquares += particleY * particleY;
                analyticSquares += analyticY * analyticY;
                count++;
            }
            Require(count >= 32, $"27 {tilt}° の液面内部の比較に十分な画素がありません（{count}画素）。");
            double particleMean = particleTotal / count;
            double analyticMean = analyticTotal / count;
            double particleRms = Math.Sqrt(Math.Max(0, particleSquares / count - particleMean * particleMean));
            double analyticRms = Math.Sqrt(Math.Max(0, analyticSquares / count - analyticMean * analyticMean));
            Debug.Log($"[27] {tilt}° spoonBlend={blend:F3}、level={level:F3} mm（world Y={floor.y + level:F3} mm）、"
                + $"粒子面／合成面={particleMean:F3}／{analyticMean:F3} mm、"
                + $"高さ RMS={particleRms:F4}／{analyticRms:F4} mm（{count}画素）。");
            if (tilt == 0f)
                Require(Math.Abs(analyticMean - level) <= 0.5f * Spacing, "27 水平時の描画が従来の液面高と一致しません。");
            Require(Math.Abs(level - particleMean) <= HeightTolerance && Math.Abs(analyticMean - particleMean) <= HeightTolerance,
                $"27 {tilt}° の液面高が粒子のみの描画と {HeightTolerance:F2} mm 以内で一致しません。");
        }

        private static float LegacyLevel(int count) => Mathf.Sqrt(2f * Curvature * (Spacing * Spacing * Spacing) * count / Mathf.PI);
    }
}
#endif
