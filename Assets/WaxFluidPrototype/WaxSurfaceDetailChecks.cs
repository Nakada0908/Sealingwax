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
    public static class WaxSurfaceDetailChecks
    {
        private const int Size = 384;
        private const float HalfSize = 16f;
        private const float Spacing = WaxFluidSimulation.Spacing;
        private const float Top = 3f * Spacing + 2f * WaxFluidSimulation.ParticleRadius;
        private static readonly Vector4 Pit = new(3f, Top, 0f, 0.5f);

        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/11-2～4 外周の冷え・ピット・シワの輪")]
        public static void Run()
        {
            CheckWrinkleTemperatures();
            WaxEscapePit selected = CheckSelection();
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                "検証には Compute Shader と GPU 読み戻しが必要です。");
            var solver = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(solver != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(solver);
            LoadDisc(fluid);
            var cameraObject = new GameObject("表面の見た目 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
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
                camera.backgroundColor = Color.black;
                camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.transform.SetPositionAndRotation(Vector3.up * 32f, Quaternion.Euler(90f, 0f, 0f));
                camera.GetUniversalAdditionalCameraData();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "URP の検証カメラを描画できません。");

                using var density = new WaxDensityFieldRenderer(camera, fluid) { UseRimRounding = false };
                using var splat = new WaxFluidSurfaceRenderer(camera, fluid);
                Require(density.Error == null, density.Error);
                Require(splat.Error == null, splat.Error);
                density.EnableDepthCapture();
                splat.EnableDepthCapture();
                foreach (bool raymarch in new[] { true, false })
                {
                    string method = raymarch ? "レイマーチ" : "スプラッティング";
                    density.Enabled = raymarch;
                    splat.Enabled = !raymarch;
                    var bare = Capture(default);
                    var pit = default(WaxSurfaceDetails).WithPit(selected.PositionRadius);
                    Compare(method + " ピット", bare, Capture(pit), p => (p - new Vector2(Pit.x, Pit.z)).magnitude <= Pit.w);
                    var above = default(WaxSurfaceDetails).WithPit(Pit + new Vector4(0f, 3f, 0f, 0f));
                    Compare(method + " 別の高さ", bare, Capture(above), null);
                    var cool = new WaxSurfaceDetails(WaxSurfaceDetails.WrinkleStrength(55f, 60f), 0f, Top, 0f, 3f);
                    Compare(method + " 低温押印", bare, Capture(cool),
                        p => p.magnitude > 11f && p.magnitude < 12.2f && Mathf.Abs(p.x) > 1.8f);
                    var warm = new WaxSurfaceDetails(WaxSurfaceDetails.WrinkleStrength(65f, 60f), 0f, Top, 0f, 3f);
                    Compare(method + " 適温押印後に冷却", bare, Capture(warm), null);
                    if (!raymarch) continue;

                    // No pen or rim filter. Only this lighting effect requests the distance buffer.
                    Compare("冷えた外周", bare, Capture(default, true), p => p.magnitude > 12f, matte: true);
                    var thermal = new Vector4[fluid.Count];
                    var positions = Positions(fluid);
                    for (int i = 0; i < thermal.Length; i++)
                        thermal[i] = positions[i].x < 0f ? new Vector4(25f, 1f, 1f, 0f) : new Vector4(80f, 1f, 0f, 1f);
                    fluid.ThermalState.SetData(thermal);
                    Compare("右半分を再加熱", bare, Capture(default, true),
                        p => p.magnitude > 12f && p.x < WaxFluidSimulation.Support + Spacing, matte: true);
                    fluid.SetAllParticleTemperaturesForDebug(80f);
                    Compare("全体を再加熱", bare, Capture(default, true), null);
                    Array.Fill(thermal, new Vector4(61f, 1f, 0f, 0f));
                    fluid.ThermalState.SetData(thermal);
                    Compare("低露出の液体", bare, Capture(default, true), null);
                    Array.Fill(thermal, new Vector4(61f, 1f, 0f, 0.75f));
                    fluid.ThermalState.SetData(thermal);
                    Compare("高露出の液体", bare, Capture(default, true), p => p.magnitude > 12f, matte: true);
                    fluid.SetAllParticleTemperaturesForDebug(25f);
                }

                (Vector4[] color, Vector2[] depth) Capture(WaxSurfaceDetails details, bool matte = false)
                {
                    density.UseMatteRim = matte;
                    density.Details = splat.Details = details;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    return (Read<Vector4>(target), ReadDepth(density.Enabled ? density.CapturedDepth : splat.CapturedDepth));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
            Debug.Log("[11-2～4] 外周の局所冷却、ピットの抽選・再生、シワの温度条件、陰影の範囲と深度の不変を確認しました。");
        }

        private static void CheckWrinkleTemperatures()
        {
            foreach (WaxKind kind in Enum.GetValues(typeof(WaxKind)))
            {
                float solid = WaxThermalModel.SolidificationTemperature(kind);
                float threshold = Mathf.Max(55f, solid);
                float Strength(float t) => WaxSurfaceDetails.WrinkleStrength(t, solid);
                Require(Strength(threshold - 5f) == 1f && Strength(threshold - 2.5f) == 0.5f
                    && Strength(threshold - 1.25f) == 0.15625f && Strength(threshold) == 0f
                    && Strength(75f) == 0f && Strength(100f) == 0f, $"{kind} のシワの温度条件が不正です。");
            }
        }

        private static WaxEscapePit CheckSelection()
        {
            var bubbles = new WaxBubble[5];
            bubbles[0] = new WaxBubble { State = new Vector4(3f, 0f, 0f, 0f), PositionRadius = Pit };
            bubbles[1] = new WaxBubble { State = new Vector4(2f, 1f, 0f, 0f), PositionRadius = Pit };
            var miss = WaxEscapePit.Prepare(42, 0f);
            var hit = WaxEscapePit.Prepare(42, 1f);
            Require(!hit.Observe(bubbles), "スプーン内の脱出や固化残留に跡が付きました。");
            bubbles[2] = new WaxBubble { State = new Vector4(3f, 1f, 0f, 0f), PositionRadius = Pit,
                OffsetHost = new Vector4(0f, 0f, 0f, -1f) };
            bubbles[3] = bubbles[4] = bubbles[2];
            Require(hit.Observe(bubbles) && hit.Number == 3 && hit.PositionRadius.Equals(Pit),
                "同時脱出で先頭の泡が選ばれません。");
            bubbles[0] = bubbles[2];
            bubbles[0].PositionRadius.x = -3f;
            Require(!hit.Observe(bubbles) && hit.Number == 3 && !miss.Observe(bubbles) && miss.Number == 0,
                "採用後に別の泡へ切り替わるか、外れた仕込みで跡が付きました。");
            var replay = hit.ForReplay();
            bubbles[2].State.x = 1f;
            Require(!replay.Observe(bubbles) && replay.PositionRadius.w == 0f, "再生中に脱出より先に跡が付きました。");
            bubbles[2].State.x = 3f;
            Require(replay.Seed == hit.Seed && replay.Observe(bubbles) && replay.PositionRadius.Equals(Pit),
                "再生時に同じ泡を選べません。");
            replay.CheckHeadContact(Top, 0f, 0f);
            Require(!replay.Observe(bubbles) && replay.PositionRadius.w == 0f, "押し直した面に跡が戻りました。");
            replay = hit.ForReplay();
            replay.Invalidate();
            Require(!replay.Observe(bubbles), "再加熱で失効した泡を再採用しました。");
            return hit;
        }

        private static void LoadDisc(WaxFluidSimulation fluid)
        {
            var points = new List<Vector4>();
            for (int x = -19; x <= 19; x++)
            for (int z = -19; z <= 19; z++)
            {
                if (x * x + z * z > 19 * 19) continue;
                for (int y = 0; y < 4; y++)
                    points.Add(new Vector4(x * Spacing, WaxFluidSimulation.ParticleRadius + y * Spacing, z * Spacing, 1f));
            }
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(points.ToArray(), points.Count, temperature: 25f) && fluid.CapturePouredWax(),
                "表面検証用の冷えた円盤を準備できません。");
            fluid.Reset();
        }

        private static Vector2[] ReadDepth(RenderTexture texture)
        {
            if (texture.graphicsFormat == UnityEngine.Experimental.Rendering.GraphicsFormat.R32G32B32A32_SFloat)
            {
                Vector4[] rgba = Read<Vector4>(texture);
                var result = new Vector2[rgba.Length];
                for (int i = 0; i < rgba.Length; i++) result[i] = new Vector2(rgba[i].x, 0f);
                return result;
            }
            return Read<Vector2>(texture);
        }

        private static T[] Read<T>(RenderTexture texture) where T : struct
        {
            Require(texture != null && texture.width == Size && texture.height == Size, "検証画像の解像度が違います。");
            var readback = AsyncGPUReadback.Request(texture);
            readback.WaitForCompletion();
            Require(!readback.hasError, "検証画像の読み戻しに失敗しました。");
            return readback.GetData<T>().ToArray();
        }

        private static void Compare(string label, (Vector4[] color, Vector2[] depth) before,
            (Vector4[] color, Vector2[] depth) after, Func<Vector2, bool> allowed, bool matte = false)
        {
            int changed = 0;
            for (int i = 0; i < before.depth.Length; i++)
            {
                if (before.depth[i].x != after.depth[i].x)
                    throw new InvalidOperationException($"{label} で深度または輪郭が変わりました。画素 {i}");
                Vector3 delta = after.color[i] - before.color[i];
                if (delta.sqrMagnitude <= 0.002f * 0.002f) continue;
                var p = new Vector2(i % Size + 0.5f, i / Size + 0.5f) * (2f * HalfSize / Size) - Vector2.one * HalfSize;
                if (allowed == null || before.depth[i].x <= 0f || !allowed(p))
                    throw new InvalidOperationException($"{label} で対象外の {p}mm に陰影が出ました。");
                if (matte && delta.x + delta.y + delta.z > 0f)
                    throw new InvalidOperationException($"{label} で反射が増えました。");
                changed++;
            }
            Require(allowed == null || changed > 0, $"{label} の陰影が確認できません。");
            Debug.Log($"[11] {label}、陰影差 {changed}画素、深度・輪郭差 0画素");
        }
    }
}
#endif
