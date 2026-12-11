using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using Unity.Collections;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;
#endif

namespace Sealingwax.Prototype
{
    internal readonly struct WaxImprintProfile
    {
        internal const int SectionCount = 5;
        private const float MinimumRelief = 0.5f;

        internal readonly int RaisedSections;
        internal readonly float MeanHeight;
        internal readonly float MaxHeight;
        internal readonly float MeanWidth;
        internal readonly float? RaisedTop; // Particle height after removing the stamp slope.
        internal bool Detected => RaisedSections >= 3;

        private WaxImprintProfile(int raisedSections, float meanHeight, float maxHeight, float meanWidth, float? raisedTop)
        {
            RaisedSections = raisedSections;
            MeanHeight = meanHeight;
            MaxHeight = maxHeight;
            MeanWidth = meanWidth;
            RaisedTop = raisedTop;
        }

        internal string Summary => $"{(Detected ? "凸部あり" : "凸部を確認できず")} "
            + $"（{RaisedSections}/{SectionCount}断面、高さ {MeanHeight:F2} mm／幅 {MeanWidth:F2} mm）";

        internal static WaxImprintProfile Read(WaxFluidSimulation fluid, float offset, float tilt)
        {
            var positions = new Vector4[fluid.Count];
            fluid.Positions.GetData(positions, 0, 0, positions.Length);
            return Measure(positions, fluid.GrooveWidth, offset, tilt);
        }

#if UNITY_EDITOR
        internal static WaxImprintProfile ReadSurface(NativeArray<Vector2> pixels, int width, int height,
            float halfSize, float cameraY, float grooveWidth)
        {
            // The validation camera looks straight down at the centered, level imprint.
            float pixelSize = 2f * halfSize / height;
            return Measure(SurfacePositions(), grooveWidth, 0f, 0f);

            IEnumerable<Vector4> SurfacePositions()
            {
                for (int z = 0; z < height; z++)
                for (int x = 0; x < width; x++)
                {
                    float depth = pixels[z * width + x].x;
                    if (depth <= 0f) continue;
                    yield return new Vector4((x + 0.5f - width * 0.5f) * pixelSize, cameraY - depth,
                        (z + 0.5f - height * 0.5f) * pixelSize, 0f);
                }
            }
        }
#endif

        private static WaxImprintProfile Measure(IEnumerable<Vector4> positions, float width, float offset, float tilt)
        {
            // Walk five transverse strips in the center of the stamp. Compare top
            // heights against the higher of the two adjacent shoulders.
            int grooveBins = Mathf.Max(1, Mathf.CeilToInt(width / WaxFluidSimulation.Spacing));
            int bins = grooveBins + 4;
            float binWidth = width / grooveBins;
            float left = -width * 0.5f - 2f * binWidth;
            const float stripWidth = 2.5f;
            const float firstZ = -SectionCount * stripWidth * 0.5f;
            float slope = Mathf.Tan(tilt);
            var tops = new float[SectionCount * bins];
            Array.Fill(tops, float.NegativeInfinity);

            foreach (Vector4 position in positions)
            {
                float x = position.x - offset;
                int bin = Mathf.FloorToInt((x - left) / binWidth);
                int section = Mathf.FloorToInt((position.z - firstZ) / stripWidth);
                if ((uint)bin >= (uint)bins || (uint)section >= (uint)SectionCount) continue;
                int index = section * bins + bin;
                tops[index] = Mathf.Max(tops[index], position.y - slope * x);
            }

            int raisedSections = 0;
            float heightTotal = 0f, maxHeight = 0f, widthTotal = 0f;
            float? raisedTop = null;
            for (int section = 0; section < SectionCount; section++)
            {
                int index = section * bins;
                float leftShoulder = Mathf.Max(tops[index], tops[index + 1]);
                float rightShoulder = Mathf.Max(tops[index + bins - 2], tops[index + bins - 1]);
                if (float.IsNegativeInfinity(leftShoulder) || float.IsNegativeInfinity(rightShoulder)) continue;
                float shoulder = Mathf.Max(leftShoulder, rightShoulder);

                int run = 0, longestRun = 0;
                float height = 0f;
                for (int bin = 2; bin < 2 + grooveBins; bin++)
                {
                    float relief = tops[index + bin] - shoulder;
                    height = Mathf.Max(height, relief);
                    run = relief >= MinimumRelief ? run + 1 : 0;
                    longestRun = Mathf.Max(longestRun, run);
                }
                maxHeight = Mathf.Max(maxHeight, height);
                float raisedWidth = longestRun * binWidth;
                // Count a ridge only if at least half the designed width rises
                // above both shoulders. A stray high particle cannot pass a 3 mm groove.
                if (longestRun * 2 < grooveBins) continue;
                raisedSections++;
                raisedTop = Mathf.Max(raisedTop ?? float.NegativeInfinity, shoulder + height);
                heightTotal += height;
                widthTotal += raisedWidth;
            }

            float divisor = Mathf.Max(1, raisedSections);
            return new WaxImprintProfile(raisedSections, heightTotal / divisor, maxHeight, widthTotal / divisor, raisedTop);
        }
    }

#if UNITY_EDITOR
    public static class WaxImprintChecks
    {
        [MenuItem("シーリングワックス/検証/解像度：押印後の凹凸")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.ResetTrappedAirTrial(false);
            Require(!WaxImprintProfile.Read(fluid, 0f, 0f).Detected, "押す前の平らな蝋を凸部として検出しました。");

            const float pressedHeight = WaxFluidDemo.AirTrialEndHeight;
            const float travelPerStep = WaxFluidDemo.AirTrialPressSpeed * WaxFluidSimulation.StepSeconds;
            float height = WaxFluidDemo.AirTrialStartHeight;
            while (height > pressedHeight)
            {
                height = Mathf.MoveTowards(height, pressedHeight, travelPerStep);
                fluid.Step(true, height, 0f);
            }
            // Match the 05-3 cooling limit and readback cadence.
            for (int interval = 0; interval < 80 && !fluid.CanReleaseHead; interval++)
            {
                for (int step = 0; step < 60; step++) fluid.Step(true, pressedHeight, 0f);
                fluid.ReadThermalSummary();
            }
            Require(fluid.CanReleaseHead, "押印した蝋が40秒以内に固まりません。");

            const float raisedHeight = 28f;
            while (height < raisedHeight)
            {
                height = Mathf.MoveTowards(height, raisedHeight, travelPerStep);
                fluid.Step(height < raisedHeight, height, 0f, releasing: true);
            }

            var profile = WaxImprintProfile.Read(fluid, 0f, 0f);
            Require(fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m
                && fluid.ReadColorTotals() == WaxParticleColor.BatchRedUnits,
                "押印・離型で質量または色の総量が変わりました。");
            Require(profile.Detected, $"押印・固化・離型後の断面：{profile.Summary}");
            Debug.Log($"解像度の検証に合格しました。幅3 mmの溝で{profile.Summary}、最大高 {profile.MaxHeight:F2} mm。");
            ReportRenderedRelief(fluid);
        }

        private static void ReportRenderedRelief(WaxFluidSimulation fluid)
        {
            const int size = 512;
            const float halfSize = 20f;
            const float cameraY = 50f;
            var cameraObject = new GameObject("押印後の凹凸 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = halfSize;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 100f;
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.transform.SetPositionAndRotation(Vector3.up * cameraY, Quaternion.Euler(90f, 0f, 0f));
                camera.targetTexture = target;
                camera.GetUniversalAdditionalCameraData();

                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                if (!SystemInfo.supportsAsyncGPUReadback || !RenderPipeline.SupportsRenderRequest(camera, request))
                {
                    Debug.LogWarning("描画深度の計測には URP の検証カメラ描画と GPU 読み戻しが必要です。");
                    return;
                }

                using (var surface = new WaxFluidSurfaceRenderer(camera, fluid) { Enabled = true })
                {
                    if (surface.Error != null) Debug.LogWarning(surface.Error);
                    else
                    {
                        surface.EnableDepthCapture();
                        foreach (float strength in new[] { 0f, WaxFluidSurfaceRenderer.DefaultAnisotropyStrength })
                        {
                            surface.AnisotropyStrength = strength;
                            RenderPipeline.SubmitRenderRequest(camera, request);
                            ReportDepth(surface.CapturedDepth, $"異方性 {strength:F2}");
                        }
                    }
                }

                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                if (density.Error != null)
                {
                    Debug.LogWarning(density.Error);
                    return;
                }
                density.EnableDepthCapture();
                density.UseEdgePreservingBlur = false;
                foreach (var (strength, radius) in new[]
                {
                    (0f, WaxDensityFieldRenderer.DefaultBlurRadius),
                    (0.5f, WaxDensityFieldRenderer.DefaultBlurRadius),
                    (0.75f, WaxDensityFieldRenderer.DefaultBlurRadius),
                    (WaxDensityFieldRenderer.DefaultBlurStrength, WaxDensityFieldRenderer.DefaultBlurRadius),
                    (WaxDensityFieldRenderer.DefaultBlurStrength, WaxDensityFieldRenderer.MaxBlurRadius)
                })
                {
                    ReportDensityDepth(strength, radius, "等方ぼかし");
                }

                // Compare range weighting on the same taps, at the same blur strength and radius.
                density.UseEdgePreservingBlur = true;
                density.UseRimRounding = false;
                foreach (float edgeStrength in new[] { 0f, WaxDensityFieldRenderer.DefaultEdgePreservationStrength })
                {
                    density.EdgePreservationStrength = edgeStrength;
                    string method = edgeStrength > 0f ? $"エッジ保持オン {edgeStrength:F2}" : "エッジ保持オフ（範囲重みなし）";
                    ReportDensityDepth(WaxDensityFieldRenderer.DefaultBlurStrength, WaxDensityFieldRenderer.DefaultBlurRadius, method);
                }

                density.UseRimRounding = true;
                density.EdgePreservationStrength = WaxDensityFieldRenderer.DefaultEdgePreservationStrength;
                ReportDensityDepth(WaxDensityFieldRenderer.DefaultBlurStrength, WaxDensityFieldRenderer.DefaultBlurRadius,
                    $"ふち平滑化オン／幅 {density.RimWidth:F2} mm／強さ {density.RimStrength:F2}");

                void ReportDensityDepth(float strength, float radius, string method)
                {
                    density.BlurStrength = strength;
                    density.BlurRadius = radius;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    ReportDepth(density.CapturedDepth, $"レイマーチ {method}／ぼかし強さ {strength:F2}／半径 {radius:F3} mm");
                }

                // Measure each rendered surface with the same section rules as the particle check.
                void ReportDepth(RenderTexture depth, string method)
                {
                    if (depth == null)
                    {
                        Debug.LogWarning($"描画後の表面深度が見つかりません（{method}）。");
                        return;
                    }
                    var readback = AsyncGPUReadback.Request(depth);
                    readback.WaitForCompletion();
                    if (readback.hasError)
                    {
                        Debug.LogWarning($"描画後の表面深度を読み取れません（{method}）。");
                        return;
                    }
                    var profile = WaxImprintProfile.ReadSurface(readback.GetData<Vector2>(), depth.width, depth.height,
                        halfSize, cameraY, fluid.GrooveWidth);
                    Debug.Log($"描画後の幅3 mm溝（{method}）：{profile.Summary}、最大高 {profile.MaxHeight:F2} mm。");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
#endif
}
