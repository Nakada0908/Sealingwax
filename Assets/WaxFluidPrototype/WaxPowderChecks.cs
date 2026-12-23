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
    public static class WaxPowderChecks
    {
        private const int ImageSize = 256;
        private const float HalfSize = 11f; // mm

        [MenuItem("シーリングワックス/検証/過去の検証/09/09-3 パウダーの付着")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                "検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            LoadGroovedWax(fluid);

            var cameraObject = new GameObject("パウダー検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(ImageSize, ImageSize, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = HalfSize;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 100f;
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.1f, 0.15f, 0.2f);
                camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.transform.SetPositionAndRotation(Vector3.up * 30f, Quaternion.Euler(90f, 0f, 0f));
                camera.GetUniversalAdditionalCameraData();

                using var renderer = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(renderer.Error == null, renderer.Error);
                renderer.EnableDepthCapture();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "URP の検証カメラを描画できません。");

                RenderPipeline.SubmitRenderRequest(camera, request);
                Vector4[] bare = ReadPixels<Vector4>(target);
                Vector2[] bareDepth = ReadPixels<Vector2>(renderer.CapturedDepth);

                // The circle crosses the left rim, leaving bare wax on the right and empty rays inside the brush.
                var brush = new WaxPowderCoating(WaxPowderColor.Blue, new Vector2(-2.5f, 0f), 7f);
                renderer.Powder = brush;
                RenderPipeline.SubmitRenderRequest(camera, request);
                CheckCoating(brush, bare, bareDepth, ReadPixels<Vector4>(target), ReadPixels<Vector2>(renderer.CapturedDepth));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
            Debug.Log("09-3 選んだ範囲の青いパウダー、蝋の外への付着なし、塗布前後で同じ溝深さと塗布後の陰影を確認しました。");
        }

        private static void LoadGroovedWax(WaxFluidSimulation fluid)
        {
            // A stationary disc with a 3 mm channel and three fewer particle layers in its floor.
            var positions = new List<Vector4>();
            const float spacing = WaxFluidSimulation.Spacing;
            const int radius = 10;
            for (int z = -radius; z <= radius; z++)
            for (int x = -radius; x <= radius; x++)
            {
                if (x * x + z * z > radius * radius) continue;
                int layers = Mathf.Abs(x * spacing) < 1.5f ? 4 : 7;
                for (int y = 0; y < layers; y++)
                    positions.Add(new Vector4(x * spacing, y * spacing + WaxFluidSimulation.ParticleRadius, z * spacing, 1f));
            }
            var colors = new Vector3Int[positions.Count];
            Array.Fill(colors, WaxParticleColor.RedUnits);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions.ToArray(), positions.Count, colors, WaxThermalModel.AmbientTemperature),
                "溝付きの検証用の蝋を生成できません。");
            fluid.ReadThermalSummary();
            Require(fluid.CanReleaseHead, "検証用の蝋が固まっていません。");
        }

        private static T[] ReadPixels<T>(RenderTexture texture) where T : struct
        {
            Require(texture != null && texture.width == ImageSize && texture.height == ImageSize,
                "検証用の描画先が見つからないか、解像度が一致しません。");
            var readback = AsyncGPUReadback.Request(texture);
            readback.WaitForCompletion();
            Require(!readback.hasError, "パウダー検証の画像を GPU から読み取れません。");
            return readback.GetData<T>().ToArray();
        }

        private static void CheckCoating(WaxPowderCoating brush, Vector4[] bare, Vector2[] bareDepth, Vector4[] coated,
            Vector2[] coatedDepth)
        {
            const float pixelWidth = 2f * HalfSize / ImageSize;
            const float colorTolerance = 0.002f;
            int tintedWax = 0, bareWax = 0, emptyInBrush = 0;
            float floorDepth = 0f, shoulderDepth = 0f, leftWall = 0f, rightWall = 0f;
            int floorPixels = 0, shoulderPixels = 0, leftWallPixels = 0, rightWallPixels = 0;
            float outerRadiusSquared = brush.Radius * brush.Radius;
            for (int y = 0; y < ImageSize; y++)
            for (int x = 0; x < ImageSize; x++)
            {
                int index = y * ImageSize + x;
                float worldX = (x + 0.5f) * pixelWidth - HalfSize;
                float worldZ = (y + 0.5f) * pixelWidth - HalfSize;
                // All checks are symmetric in Z, so render target Y direction is immaterial.
                bool inside = (new Vector2(worldX, worldZ) - brush.Center).sqrMagnitude < outerRadiusSquared;
                bool hasWax = bareDepth[index].x > 0f;
                Vector3 colorDelta = coated[index] - bare[index];
                bool changed = colorDelta.sqrMagnitude > colorTolerance * colorTolerance;
                Require(Mathf.Abs(bareDepth[index].x - coatedDepth[index].x) < 0.001f,
                    "パウダーを載せると蝋の表面深度が変わりました。");
                if (!hasWax || !inside)
                {
                    Require(!changed, "蝋のない箇所、または選択範囲の外にパウダーが付きました。");
                    if (inside) emptyInBrush++;
                    if (hasWax) bareWax++;
                    continue;
                }

                if (changed && coated[index].z > coated[index].x + 0.10f) tintedWax++;
                if (Mathf.Abs(worldZ) > 2f) continue;
                float absX = Mathf.Abs(worldX);
                if (absX < 0.4f)
                {
                    floorDepth += coatedDepth[index].x;
                    floorPixels++;
                }
                else if (absX > 2.8f && absX < 3.2f)
                {
                    shoulderDepth += coatedDepth[index].x;
                    shoulderPixels++;
                }
                else if (absX > 0.85f && absX < 1.55f)
                {
                    float luminance = Vector3.Dot(coated[index], new Vector3(0.213f, 0.715f, 0.072f));
                    if (worldX < 0f)
                    {
                        leftWall += luminance;
                        leftWallPixels++;
                    }
                    else
                    {
                        rightWall += luminance;
                        rightWallPixels++;
                    }
                }
            }
            Require(tintedWax > 1000 && bareWax > 300 && emptyInBrush > 300,
                "選択した範囲をまたぐ蝋と空間、および青い塗布面を確認できません。");
            Require(floorPixels > 0 && shoulderPixels > 0 && floorDepth / floorPixels > shoulderDepth / shoulderPixels + 0.6f,
                "塗布後の表面に溝の深さを確認できません。");
            Require(leftWallPixels > 0 && rightWallPixels > 0
                && Mathf.Abs(leftWall / leftWallPixels - rightWall / rightWallPixels) > 0.025f,
                "塗布後の溝の左右に読み取れる陰影がありません。");
        }
    }
}
#endif
