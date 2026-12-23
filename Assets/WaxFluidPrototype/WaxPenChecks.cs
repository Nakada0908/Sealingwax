#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxPenChecks
    {
        private const int Size = 256;
        private const float HalfSize = 15f;
        private const float CameraY = 32f;
        private const float StampOffset = 2.25f;
        private const float Tilt = 8f * Mathf.Deg2Rad;
        private const float Bottom = 1f;
        private const int RaisedLayers = 7;
        private const float Top = Bottom + (RaisedLayers - 1) * WaxFluidSimulation.Spacing;
        private const float ThroughChipZ = 6.75f;
        private const float ShallowChipZ = 9.75f;
        private const string BakeMenu = "シーリングワックス/検証/個別チェック/ペン焼き込みの完了・期限と再試行（188・191c・193-2）";
        private static IEnumerator<object> bakeTrial;
        internal static bool IsBakeRunning => bakeTrial != null;

        [MenuItem(BakeMenu)]
        public static void RunBakeLifecycle()
        {
            if (!CanRunBakeLifecycle()) return;
            bakeTrial = RunBakeLifecycleCore().GetEnumerator();
            EditorApplication.update += TickBakeLifecycle;
            AssemblyReloadEvents.beforeAssemblyReload += StopBakeLifecycle;
            EditorApplication.playModeStateChanged += OnBakePlayModeChanged;
        }

        [MenuItem(BakeMenu, true)]
        private static bool CanRunBakeLifecycle() => bakeTrial == null && !WaxConsolidatedChecks.IsRunning
            && !EditorApplication.isPlayingOrWillChangePlaymode;

        private static void TickBakeLifecycle()
        {
            try
            {
                if (!bakeTrial.MoveNext()) StopBakeLifecycle();
            }
            catch (Exception error)
            {
                StopBakeLifecycle();
                Debug.LogException(error);
            }
        }

        private static void OnBakePlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) StopBakeLifecycle();
        }

        private static void StopBakeLifecycle()
        {
            EditorApplication.update -= TickBakeLifecycle;
            AssemblyReloadEvents.beforeAssemblyReload -= StopBakeLifecycle;
            EditorApplication.playModeStateChanged -= OnBakePlayModeChanged;
            bakeTrial?.Dispose();
            bakeTrial = null;
        }

        internal static IEnumerable<object> RunBakeLifecycleCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            if (reportProgress?.Invoke("ペン焼き込み・期限切れを検証中", 0f) == true) yield break;
            foreach (object frame in CheckBakeLifecycle())
            {
                if (reportProgress?.Invoke("ペン焼き込み・期限切れを検証中", 0.5f) == true) yield break;
                yield return frame;
            }
            onJudgmentLine?.Invoke("PASS 188 / 193-2 ペン焼き込みと期限切れ後の再試行");
        }

        private static IEnumerable<object> CheckBakeLifecycle()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                "188 検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "188 流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            LoadImprint(fluid);
            var cameraObject = new GameObject("188 ペン焼き込み検証", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            try
            {
                var camera = ConfigureCheckCamera(cameraObject, target);
                using var renderer = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(renderer.Error == null, renderer.Error);
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "188 URP の検証カメラを描画できません。");
                var origin = new Vector2(StampOffset, 0f);
                float stampHeight = Top + WaxFluidSimulation.Spacing + WaxFluidSimulation.ParticleRadius - WaxFluidSimulation.GrooveDepth;
                var pen = WaxPenCoating.ReadImprint(fluid, WaxPenColor.Blue, WaxPenPattern.StraightGroove,
                    StampOffset, Tilt, stampHeight, WaxPenCoating.DefaultHeightTolerance);
                var gold = WaxPenCoating.ReadImprint(fluid, WaxPenColor.Gold, WaxPenPattern.StraightGroove,
                    StampOffset, Tilt, stampHeight, WaxPenCoating.DefaultHeightTolerance);
                var stalePen = WaxPenCoating.ReadImprint(fluid, WaxPenColor.Blue, WaxPenPattern.StraightGroove,
                    StampOffset, Tilt, stampHeight, WaxPenCoating.DefaultHeightTolerance, WaxPenTarget.Both);
                var oldPoint = origin + new Vector2(5f, 0f); // Wax at the side of the raised stripe.
                var extraPoint = origin + new Vector2(-5f, 0f);
                int oldIndex = TexelIndex(oldPoint);
                int extraIndex = TexelIndex(extraPoint);

                int TexelIndex(Vector2 point)
                {
                    Vector2 texel = (point - origin + Vector2.one * WaxFreehandPenLayer.HalfExtent) / WaxFreehandPenLayer.TexelSize;
                    return Mathf.FloorToInt(texel.y) * WaxFreehandPenLayer.Resolution + Mathf.FloorToInt(texel.x);
                }

                Color32[] SeedOldStroke()
                {
                    renderer.PaintFreehandPen(origin, oldPoint, oldPoint, 1f, WaxPenColor.Ivory);
                    return Pixels();
                }

                Color32[] Pixels() => renderer.FreehandPen.Texture.GetRawTextureData<Color32>().ToArray();

                Color32[] original = SeedOldStroke();
                Require(original[oldIndex].a == 255, "188 旧線の検証位置が塗られていません。");

                // F toggles Enabled. Stop rendering entirely after the readback is issued.
                renderer.TracePen(origin, pen);
                Require(renderer.PenBakeBusy, "188 なぞり要求が受理されません。");
                renderer.TracePen(origin, gold);
                Require(renderer.Pen?.Color == WaxPenColor.Blue, "188 Busy 中の連打でなぞりが置き換わりました。");
                renderer.PaintFreehandPen(origin, origin, origin, 1f, WaxPenColor.Gold);
                Require(SamePixels(original, Pixels()), "188 Busy 中に自由描きが合成されました。");
                RenderPipeline.SubmitRenderRequest(camera, request);
                renderer.Enabled = false;
                foreach (object frame in WaitForBake(renderer)) yield return frame;
                Color32[] blueBaked = Pixels();
                Require(renderer.PenBakeError == null && !renderer.Pen.HasValue && renderer.FreehandPen.HasStrokes
                    && HasBlueInk(blueBaked) && blueBaked[oldIndex].Equals(original[oldIndex]),
                    "188 表示無効中に焼き込み結果が回収されません。");

                // Toggle before even the first render. Rendering the bake must not draw the surface.
                renderer.ClearPenCoatings();
                original = SeedOldStroke();
                RenderPipeline.SubmitRenderRequest(camera, request);
                Vector4[] disabledDisplay = ReadPixels<Vector4>(target);
                renderer.Enabled = true;
                renderer.TracePen(origin, gold);
                renderer.Enabled = false;
                RenderPipeline.SubmitRenderRequest(camera, request);
                Vector4[] bakeDisplay = ReadPixels<Vector4>(target);
                for (int i = 0; i < bakeDisplay.Length; i++)
                    Require(!ColorChanged(disabledDisplay[i], bakeDisplay[i]),
                        "188 表示無効中の焼き込みが画面に蝋を描画しました。");
                foreach (object frame in WaitForBake(renderer)) yield return frame;
                Color32[] goldReference = Pixels();
                Require(renderer.PenBakeError == null && !renderer.Pen.HasValue && renderer.FreehandPen.HasStrokes
                    && !SamePixels(original, goldReference) && goldReference[oldIndex].Equals(original[oldIndex]),
                    "188 表示無効中に要求された焼き込みが完了しません。");

                // ResetTrial clears the coatings. A readback issued before that clear
                // must never write into the next drawing, even if a new bake starts immediately.
                renderer.TracePen(origin, stalePen);
                RenderPipeline.SubmitRenderRequest(camera, request);
                Require(renderer.PenBakeBusy, "188 Reset 前の GPU 読み戻しが待機状態になりません。");
                renderer.ClearSurfaceCoatings();
                Require(!renderer.PenBakeBusy && !renderer.FreehandPen.HasStrokes && !renderer.Pen.HasValue,
                    "188 Reset でペンの状態が初期化されません。");
                LoadImprint(fluid);
                SeedOldStroke();
                renderer.TracePen(origin, gold);
                RenderPipeline.SubmitRenderRequest(camera, request);
                foreach (object frame in WaitForBake(renderer)) yield return frame;
                // Both requests use the same GPU queue; leave the editor time to deliver any stale callback.
                for (int i = 0; i < 4; i++) yield return null;
                Color32[] afterReset = Pixels();
                Require(renderer.PenBakeError == null && !renderer.Pen.HasValue && !HasBlueInk(afterReset)
                    && !SamePixels(original, afterReset) && afterReset[oldIndex].Equals(original[oldIndex]),
                    "188 Reset 前のなぞりが新しい描画へ混入しました。");

                // Inject a readback failure after the real RenderGraph and GPU work.
                renderer.FailNextPenBakeForChecks = true;
                renderer.TracePen(origin, pen);
                RenderPipeline.SubmitRenderRequest(camera, request);
                foreach (object frame in WaitForBake(renderer)) yield return frame;
                Require(renderer.PenBakeError != null && !renderer.Pen.HasValue && SamePixels(afterReset, Pixels()),
                    "188 読み戻し失敗で成功済みの描画が変化しました。");
                renderer.PaintFreehandPen(origin, extraPoint, extraPoint, 1f, WaxPenColor.Ivory);
                Color32[] beforeRetry = Pixels();
                Require(beforeRetry[extraIndex].a == 255 && !SamePixels(afterReset, beforeRetry),
                    "188 読み戻し失敗後に自由描きを再開できません。");
                renderer.TracePen(origin, pen);
                Require(renderer.PenBakeError == null && renderer.PenBakeBusy, "188 失敗後に新線を再試行できません。");
                RenderPipeline.SubmitRenderRequest(camera, request);
                foreach (object frame in WaitForBake(renderer)) yield return frame;
                Color32[] retried = Pixels();
                Require(renderer.PenBakeError == null && !renderer.Pen.HasValue && HasBlueInk(retried)
                    && retried[oldIndex].Equals(original[oldIndex]) && retried[extraIndex].Equals(beforeRetry[extraIndex]),
                    "188 再試行した線と旧線を同じレイヤーに保持できません。");

                // No camera render at all after accepting a new trace.
                renderer.Enabled = false;
                renderer.TracePen(origin, gold);
                Require(renderer.PenBakeBusy, "193-2 なぞり要求が受理されません。");
                foreach (object frame in WaitForBake(renderer)) yield return frame;
                Require(!renderer.PenBakeBusy && !renderer.Pen.HasValue && renderer.PenBakeError != null
                    && SamePixels(retried, Pixels()), "193-2 期限超過後の取消で旧線が失われたか Busy が残りました。");
                renderer.PaintFreehandPen(origin, extraPoint, extraPoint, 1f, WaxPenColor.Blue);
                Color32[] afterTimeoutStroke = Pixels();
                Require(!SamePixels(retried, afterTimeoutStroke), "193-2 期限超過後に自由描きができません。");
                renderer.TracePen(origin, gold);
                Require(renderer.PenBakeBusy && renderer.PenBakeError == null, "193-2 期限超過後に再試行できません。");
                RenderPipeline.SubmitRenderRequest(camera, request);
                foreach (object frame in WaitForBake(renderer)) yield return frame;
                Require(renderer.PenBakeError == null && renderer.FreehandPen.HasStrokes,
                    "193-2 期限超過後のなぞり再試行が失敗しました。");
                retried = Pixels();
                renderer.Enabled = true;
                RenderPipeline.SubmitRenderRequest(camera, request);
                Require(SamePixels(retried, Pixels()), "188 表示復帰で自動なぞりが二重合成されました。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
            Debug.Log("188 ペン焼き込み PASS");
        }

        private static IEnumerable<object> WaitForBake(WaxDensityFieldRenderer renderer)
        {
            double deadline = EditorApplication.timeSinceStartup + 10.0;
            while (renderer.PenBakeBusy && EditorApplication.timeSinceStartup < deadline)
                yield return null;
            Require(!renderer.PenBakeBusy, "188 焼き込みの Busy が解除されません（10秒）。");
        }

        private static bool SamePixels(Color32[] a, Color32[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!a[i].Equals(b[i])) return false;
            return true;
        }

        private static bool HasBlueInk(Color32[] pixels) => Array.Exists(pixels, pixel => pixel.a > 20 && pixel.b > pixel.r + 10);

        [MenuItem("シーリングワックス/検証/過去の検証/09-4 ペンのなぞり")]
        public static void Run()
        {
            CheckLayerOrder();
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                "検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            LoadImprint(fluid);

            var cameraObject = new GameObject("ペン検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            WaxStampHead generated = null;
            try
            {
                var camera = ConfigureCheckCamera(cameraObject, target);
                using var renderer = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(renderer.Error == null, renderer.Error);
                renderer.EnableDepthCapture();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "URP の検証カメラを描画できません。");

                // Deliberately set the head above the measured crest to exercise the relief measurement.
                float stampHeight = Top + WaxFluidSimulation.Spacing + WaxFluidSimulation.ParticleRadius - WaxFluidSimulation.GrooveDepth;
                var pen = WaxPenCoating.ReadImprint(fluid, WaxPenColor.Blue, WaxPenPattern.StraightGroove,
                    StampOffset, Tilt, stampHeight, WaxPenCoating.DefaultHeightTolerance);
                Require(pen.Target == WaxPenTarget.Pattern, "ペンの初期塗布対象が柄ではありません。");
                Require(Mathf.Abs(pen.MinimumHeight - (Top - WaxPenCoating.DefaultHeightTolerance)) < 0.01f,
                    "凹凸の断面から傾いた凸部の高さを取得できません。");

                var bare = Capture();
                renderer.Pen = pen;
                var patternOnly = Capture();
                CheckTrace(pen, bare, patternOnly);
                renderer.Pen = null;
                renderer.Powder = new WaxPowderCoating(WaxPowderColor.Ivory, new Vector2(StampOffset, 0f), 11f);
                var powder = Capture();
                int grooveCenter = Size * (Size / 2) + Size / 2;
                Require(ColorChanged(bare.Color[grooveCenter], powder.Color[grooveCenter]),
                    "併用検証で溝にパウダーが付きません。");
                renderer.Pen = pen;
                CheckTrace(pen, powder, Capture());

                renderer.Powder = null;
                renderer.Pen = null;
                LoadImprint(fluid, forTargets: true);
                var targetBare = Capture();
                var targetPattern = CaptureTarget(WaxPenTarget.Pattern);
                CheckTargets(targetBare, targetPattern, CaptureTarget(WaxPenTarget.Rim), CaptureTarget(WaxPenTarget.Both),
                    CaptureTarget(WaxPenTarget.None));

                renderer.Pen = null;
                var head = WaxStampHead.LoadSnowflake(out generated);
                fluid.SetStampMode(WaxStampMode.Product, head);
                float productStampHeight = LoadProductImprint(fluid, head);
                var productBare = Capture();
                var productPen = WaxPenCoating.ReadImprint(fluid, WaxPenColor.Blue, WaxPenPattern.StampHeightfield,
                    StampOffset, 0f, productStampHeight, WaxPenCoating.DefaultHeightTolerance, WaxPenTarget.Pattern,
                    head.Heightfield, head.MaximumDepth);
                var productPattern = CaptureProductTarget(WaxPenTarget.Pattern);
                CheckProductTargets(head, productPen, productBare, productPattern,
                    CaptureProductTarget(WaxPenTarget.Rim), CaptureProductTarget(WaxPenTarget.Both),
                    CaptureProductTarget(WaxPenTarget.None));

                (Vector4[] Color, Vector2[] Depth) CaptureTarget(WaxPenTarget penTarget)
                {
                    renderer.Pen = WaxPenCoating.ReadImprint(fluid, pen.Color, pen.Pattern,
                        StampOffset, Tilt, stampHeight, WaxPenCoating.DefaultHeightTolerance, penTarget);
                    return Capture();
                }

                (Vector4[] Color, Vector2[] Depth) CaptureProductTarget(WaxPenTarget penTarget)
                {
                    renderer.Pen = WaxPenCoating.ReadImprint(fluid, WaxPenColor.Blue, WaxPenPattern.StampHeightfield,
                        StampOffset, 0f, productStampHeight, WaxPenCoating.DefaultHeightTolerance, penTarget,
                        head.Heightfield, head.MaximumDepth);
                    return Capture();
                }

                (Vector4[] Color, Vector2[] Depth) Capture()
                {
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    return (ReadPixels<Vector4>(target), ReadPixels<Vector2>(renderer.CapturedDepth));
                }
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
            Debug.Log("09-4 選んだ柄の凸部に青い線が付き、溝と欠けには付かず、パウダーと併用できることを確認しました。");
            Debug.Log("09-6 ふち／柄／両方／なしの各設定で、選んだ対象にだけペンの色が付くことを確認しました。");
            Debug.Log("09-6 柄ヘッド（雪の結晶）でも、選んだ対象にだけペンの色が付くことを確認しました。");
        }

        private static Camera ConfigureCheckCamera(GameObject cameraObject, RenderTexture target)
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
            camera.transform.SetPositionAndRotation(new Vector3(StampOffset, CameraY, 0f), Quaternion.Euler(90f, 0f, 0f));
            camera.GetUniversalAdditionalCameraData();
            return camera;
        }

        private static void CheckLayerOrder()
        {
            using var layer = new WaxFreehandPenLayer();
            layer.SetOrigin(Vector2.zero);
            layer.PaintSegment(Vector2.zero, Vector2.zero, 1f, WaxPenColor.Blue);
            var trace = new NativeArray<Color32>(
                WaxFreehandPenLayer.Resolution * WaxFreehandPenLayer.Resolution, Allocator.Temp);
            int center = (WaxFreehandPenLayer.Resolution / 2) * WaxFreehandPenLayer.Resolution
                + WaxFreehandPenLayer.Resolution / 2;
            trace[center] = new Color32(250, 173, 61, 255);
            Require(layer.CompositeTrace(trace), "自動なぞりを自由描きレイヤーへ合成できません。");
            Color32 afterTrace = layer.Texture.GetRawTextureData<Color32>()[center];
            Require(afterTrace.r > 240 && afterTrace.b < 80, "後から描いた自動なぞりが上になりません。");
            layer.PaintSegment(Vector2.zero, Vector2.zero, 1f, WaxPenColor.Blue);
            Color32 afterFreehand = layer.Texture.GetRawTextureData<Color32>()[center];
            Require(afterFreehand.b > 220 && afterFreehand.r < 80, "後から描いた自由描きが上になりません。");
            trace.Dispose();
        }

        private static void LoadImprint(WaxFluidSimulation fluid, bool forTargets = false)
        {
            // A tilted stripe interrupted by a 3 mm trench, shallow chips and holes.
            // The high surface at the sides and beyond the stamp tests the pattern mask.
            var positions = new List<Vector4>();
            const float spacing = WaxFluidSimulation.Spacing;
            float slope = Mathf.Tan(Tilt);
            for (int z = -19; z <= 19; z++)
            for (int x = -10; x <= 10; x++)
            {
                float localX = x * spacing;
                float worldZ = z * spacing;
                float absZ = Mathf.Abs(worldZ);
                // Indent the sides and keep the pattern clear of the perimeter in the target check.
                if (forTargets && absZ <= 2.25f && Mathf.Abs(localX) > 5.25f) continue;
                var chipOffset = new Vector2(localX, absZ - ThroughChipZ);
                if (!forTargets && chipOffset.sqrMagnitude < 1.8f * 1.8f) continue;
                bool crest = Mathf.Abs(localX) < 1.5f && absZ >= 1.5f && (!forTargets || absZ <= 11.25f);
                int layers = crest || Mathf.Abs(localX) >= 4.5f ? RaisedLayers : RaisedLayers - 3;
                chipOffset.y = absZ - ShallowChipZ;
                if (crest && chipOffset.sqrMagnitude < 1.4f * 1.4f) layers -= 2;
                for (int y = 0; y < layers; y++)
                    positions.Add(new Vector4(StampOffset + localX, Bottom + y * spacing + slope * localX, worldZ, 1f));
            }
            var colors = new Vector3Int[positions.Count];
            Array.Fill(colors, WaxParticleColor.RedUnits);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions.ToArray(), positions.Count, colors, WaxThermalModel.AmbientTemperature),
                "溝と欠けのある検証用の蝋を生成できません。");
            fluid.ReadThermalSummary();
            Require(fluid.CanReleaseHead, "検証用の蝋が固まっていません。");
        }

        private static float LoadProductImprint(WaxFluidSimulation fluid, WaxStampHead head)
        {
            const float spacing = WaxFluidSimulation.Spacing;
            const float discRadius = 12f;
            const float reliefThreshold = 0.30f;
            const int landLayers = RaisedLayers - 3;
            int reliefLayers = landLayers + Mathf.Max(1, Mathf.RoundToInt(head.MaximumDepth / spacing));
            int halfColumns = Mathf.CeilToInt(discRadius / spacing);
            var positions = new List<Vector4>();
            for (int z = -halfColumns; z <= halfColumns; z++)
            for (int x = -halfColumns; x <= halfColumns; x++)
            {
                var local = new Vector2(x * spacing, z * spacing);
                if (local.sqrMagnitude > discRadius * discRadius) continue;
                float depth = WaxStampHeightfield.Sample(head.Heightfield, local);
                int layers = depth >= reliefThreshold ? reliefLayers : landLayers;
                for (int y = 0; y < layers; y++)
                    positions.Add(new Vector4(StampOffset + local.x, Bottom + y * spacing, local.y, 1f));
            }
            var colors = new Vector3Int[positions.Count];
            Array.Fill(colors, WaxParticleColor.RedUnits);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions.ToArray(), positions.Count, colors, WaxThermalModel.AmbientTemperature),
                "柄ヘッド検証用の蝋を生成できません。");
            fluid.ReadThermalSummary();
            Require(fluid.CanReleaseHead, "柄ヘッド検証用の蝋が固まっていません。");
            float reliefTop = Bottom + (reliefLayers - 1) * spacing;
            return reliefTop - head.MaximumDepth + fluid.CollisionRadius;
        }

        private static T[] ReadPixels<T>(RenderTexture texture) where T : struct
        {
            Require(texture != null && texture.width == Size && texture.height == Size, "検証用の描画先が見つかりません。");
            var readback = AsyncGPUReadback.Request(texture);
            readback.WaitForCompletion();
            Require(!readback.hasError, "ペン検証の画像を GPU から読み取れません。");
            return readback.GetData<T>().ToArray();
        }

        private static bool ColorChanged(Vector4 before, Vector4 after)
        {
            const float tolerance = 0.002f;
            Vector3 delta = after - before;
            return delta.sqrMagnitude > tolerance * tolerance;
        }

        private static void CheckTargets((Vector4[] Color, Vector2[] Depth) bare,
            (Vector4[] Color, Vector2[] Depth) patternOnly, (Vector4[] Color, Vector2[] Depth) rimOnly,
            (Vector4[] Color, Vector2[] Depth) both, (Vector4[] Color, Vector2[] Depth) none)
        {
            const float pixelSize = 2f * HalfSize / Size;
            const float stampRadius = WaxFluidSimulation.StampRadius;
            // Allow for one nominal voxel and the pixel sampling of the rendered silhouette.
            const float maxRimDistance = 3f + WaxFluidSimulation.Spacing * 0.5f + pixelSize;
            int paintedIndent = 0;
            int paintedSide = 0;
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                int index = z * Size + x;
                var localXZ = new Vector2((x + 0.5f) * pixelSize - HalfSize, (z + 0.5f) * pixelSize - HalfSize);
                float depth = bare.Depth[index].x;
                Vector4 bareColor = bare.Color[index];
                bool paintedPattern = ColorChanged(bareColor, patternOnly.Color[index]);
                bool paintedEdge = ColorChanged(bareColor, rimOnly.Color[index]);
                Require(!paintedEdge || (depth > 0f && !paintedPattern
                    && DistanceToWaxEdge(bare.Depth, x, z, pixelSize, maxRimDistance) <= maxRimDistance),
                    "「ふち」でふちの外、または柄の凸部にペンの色が付きました。");
                Require(!paintedPattern || localXZ.magnitude < stampRadius, "「柄」でふちにペンの色が付きました。");

                Vector4 expectedBoth = paintedEdge ? rimOnly.Color[index] : patternOnly.Color[index];
                Require(!ColorChanged(expectedBoth, both.Color[index]), "「両方」の描画がふちと柄を合わせた色と一致しません。");
                Require(!ColorChanged(bareColor, none.Color[index]), "「なし」でペンの色が付きました。");
                Require(Mathf.Abs(depth - rimOnly.Depth[index].x) < 0.001f && Mathf.Abs(depth - both.Depth[index].x) < 0.001f
                    && Mathf.Abs(depth - none.Depth[index].x) < 0.001f, "塗布対象を変えると蝋の表面深度が変わりました。");

                if (!paintedEdge || rimOnly.Color[index].z <= rimOnly.Color[index].x + 0.15f) continue;
                float absZ = Mathf.Abs(localXZ.y);
                if (absZ < 1.5f) paintedIndent++;
                if (absZ > 4f && absZ < 7f) paintedSide++;
            }
            Require(paintedIndent > 100 && paintedSide > 100,
                $"ふちの描画を確認できません。くぼんだ青いふち {paintedIndent}／側面の青いふち {paintedSide}");
        }

        private static void CheckProductTargets(WaxStampHead head, WaxPenCoating pen,
            (Vector4[] Color, Vector2[] Depth) bare, (Vector4[] Color, Vector2[] Depth) patternOnly,
            (Vector4[] Color, Vector2[] Depth) rimOnly, (Vector4[] Color, Vector2[] Depth) both,
            (Vector4[] Color, Vector2[] Depth) none)
        {
            const float pixelSize = 2f * HalfSize / Size;
            const float stampRadius = WaxFluidSimulation.StampRadius;
            const float depthTolerance = 0.02f;
            const float patternDepthThreshold = 0.05f;
            const float maxRimDistance = 3f + WaxFluidSimulation.Spacing * 0.5f + pixelSize;
            float dilation = Mathf.Max(pixelSize, WaxStampHeightfield.Pitch);
            int paintedPatternCount = 0;
            int paintedRimCount = 0;
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                int index = z * Size + x;
                var localXZ = new Vector2((x + 0.5f) * pixelSize - HalfSize, (z + 0.5f) * pixelSize - HalfSize);
                float depth = bare.Depth[index].x;
                bool hasWax = depth > 0f;
                float height = CameraY - depth;
                Vector4 bareColor = bare.Color[index];
                bool paintedPattern = ColorChanged(bareColor, patternOnly.Color[index]);
                bool paintedEdge = ColorChanged(bareColor, rimOnly.Color[index]);

                if (paintedPattern)
                {
                    Require(hasWax && localXZ.magnitude < stampRadius
                        && MaxSampledDepth(head.Heightfield, localXZ, dilation) >= patternDepthThreshold - 0.01f
                        && height >= pen.MinimumHeight - depthTolerance,
                        "柄ヘッドの「柄」で範囲外、または盛り上がっていない箇所にペンの色が付きました。");
                    if (patternOnly.Color[index].z > patternOnly.Color[index].x + 0.15f)
                        paintedPatternCount++;
                }
                Require(!paintedEdge || (hasWax && !paintedPattern
                    && DistanceToWaxEdge(bare.Depth, x, z, pixelSize, maxRimDistance) <= maxRimDistance),
                    "柄ヘッドの「ふち」でふちの外、または柄の凸部にペンの色が付きました。");
                if (paintedEdge && rimOnly.Color[index].z > rimOnly.Color[index].x + 0.15f)
                    paintedRimCount++;

                Vector4 expectedBoth = paintedEdge ? rimOnly.Color[index] : patternOnly.Color[index];
                Require(!ColorChanged(expectedBoth, both.Color[index]), "柄ヘッドの「両方」の描画がふちと柄を合わせた色と一致しません。");
                Require(!ColorChanged(bareColor, none.Color[index]), "柄ヘッドの「なし」でペンの色が付きました。");
                Require(Mathf.Abs(depth - patternOnly.Depth[index].x) < 0.001f
                    && Mathf.Abs(depth - rimOnly.Depth[index].x) < 0.001f
                    && Mathf.Abs(depth - both.Depth[index].x) < 0.001f
                    && Mathf.Abs(depth - none.Depth[index].x) < 0.001f,
                    "柄ヘッドで塗布対象を変えると蝋の表面深度が変わりました。");
            }
            Require(paintedPatternCount > 100 && paintedRimCount > 100,
                $"柄ヘッドの描画を確認できません。青い柄 {paintedPatternCount}／青いふち {paintedRimCount}");

            // Verify the inner rim paint transition is gradual along open radial lines (+Z / -Z).
            int centerColumn = Size / 2;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float plateau = 0f;
                int plateauSamples = 0;
                for (int step = 0; step < Size / 2; step++)
                {
                    int z = sign > 0 ? Size / 2 + step : Size / 2 - 1 - step;
                    int index = z * Size + centerColumn;
                    if (bare.Depth[index].x <= 0f) continue;
                    float radius = Mathf.Abs((z + 0.5f) * pixelSize - HalfSize);
                    if (radius < 10.5f || radius > 11.0f) continue;
                    plateau += ((Vector3)(rimOnly.Color[index] - bare.Color[index])).magnitude;
                    plateauSamples++;
                }
                Require(plateauSamples > 0 && plateau > 0.01f,
                    "柄ヘッドの「ふち」の内側遷移を計測する平坦部を取得できません。");
                plateau /= plateauSamples;

                float innermostPainted = float.PositiveInfinity;
                float outermostUnpainted = 0f;
                for (int step = 0; step < Size / 2; step++)
                {
                    int z = sign > 0 ? Size / 2 + step : Size / 2 - 1 - step;
                    int index = z * Size + centerColumn;
                    if (bare.Depth[index].x <= 0f) continue;
                    float radius = Mathf.Abs((z + 0.5f) * pixelSize - HalfSize);
                    if (radius < 7.0f || radius > 11.0f) continue;
                    float fraction = ((Vector3)(rimOnly.Color[index] - bare.Color[index])).magnitude / plateau;
                    if (fraction >= 0.95f && radius < innermostPainted) innermostPainted = radius;
                }
                for (int step = 0; step < Size / 2; step++)
                {
                    int z = sign > 0 ? Size / 2 + step : Size / 2 - 1 - step;
                    int index = z * Size + centerColumn;
                    if (bare.Depth[index].x <= 0f) continue;
                    float radius = Mathf.Abs((z + 0.5f) * pixelSize - HalfSize);
                    if (radius < 7.0f || radius >= innermostPainted) continue;
                    float fraction = ((Vector3)(rimOnly.Color[index] - bare.Color[index])).magnitude / plateau;
                    if (fraction <= 0.05f && radius > outermostUnpainted) outermostUnpainted = radius;
                }
                float transitionSpan = innermostPainted - outermostUnpainted;
                Require(innermostPainted < float.PositiveInfinity && outermostUnpainted > 0f && transitionSpan >= 0.50f,
                    $"柄ヘッドの「ふち」の内側遷移が急峻すぎます。幅 {transitionSpan:F2} mm");
            }
        }

        private static float MaxSampledDepth(Texture2D heightfield, Vector2 localXZ, float step)
        {
            float maximum = 0f;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                maximum = Mathf.Max(maximum, WaxStampHeightfield.Sample(heightfield, localXZ + new Vector2(dx * step, dz * step)));
            return maximum;
        }

        private static float DistanceToWaxEdge(Vector2[] depth, int x, int z, float pixelSize, float maxDistance)
        {
            int reach = Mathf.CeilToInt(maxDistance / pixelSize + 0.5f);
            int nearestSquared = (reach + 1) * (reach + 1);
            for (int row = Mathf.Max(0, z - reach); row <= Mathf.Min(Size - 1, z + reach); row++)
            {
                int dz = row - z;
                int rowStart = row * Size;
                for (int column = Mathf.Max(0, x - reach); column <= Mathf.Min(Size - 1, x + reach); column++)
                {
                    int dx = column - x;
                    int distanceSquared = dx * dx + dz * dz;
                    if (distanceSquared < nearestSquared && depth[rowStart + column].x <= 0f)
                        nearestSquared = distanceSquared;
                }
            }
            return (Mathf.Sqrt(nearestSquared) - 0.5f) * pixelSize;
        }

        private static void CheckTrace(WaxPenCoating pen, (Vector4[] Color, Vector2[] Depth) before,
            (Vector4[] Color, Vector2[] Depth) after)
        {
            const float pixelSize = 2f * HalfSize / Size;
            const float depthTolerance = 0.02f;
            float slope = Mathf.Tan(Tilt);
            int paintedCrest = 0, groove = 0, throughChip = 0, shallowChip = 0, outsidePattern = 0, outsideStamp = 0;
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                int index = z * Size + x;
                float localX = (x + 0.5f) * pixelSize - HalfSize;
                float localZ = (z + 0.5f) * pixelSize - HalfSize;
                float absX = Mathf.Abs(localX);
                float absZ = Mathf.Abs(localZ);
                float depth = before.Depth[index].x;
                bool hasWax = depth > 0f;
                float height = CameraY - depth - slope * localX;
                bool changed = ColorChanged(before.Color[index], after.Color[index]);
                bool inside = absX < pen.Width * 0.5f && localX * localX + localZ * localZ
                    < WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;
                Require(Mathf.Abs(depth - after.Depth[index].x) < 0.001f, "ペンでなぞると蝋の表面深度が変わりました。");
                Require(!changed || (hasWax && inside && height >= pen.MinimumHeight - depthTolerance),
                    "柄の範囲外、または盛り上がっていない箇所にペンの色が付きました。");

                if (absX > 5.2f && absX < 6f && absZ < 4f && hasWax && height >= pen.MinimumHeight)
                {
                    Require(!changed, "柄の外にある高い蝋にペンの色が付きました。");
                    outsidePattern++;
                }
                if (absX >= 0.35f) continue;
                if (absZ > 3f && absZ < 4.25f && hasWax && changed && after.Color[index].z > after.Color[index].x + 0.15f)
                    paintedCrest++;
                if (absZ < 0.4f && hasWax && height < Top - 1f && !changed) groove++;
                if (Mathf.Abs(absZ - ThroughChipZ) < 0.4f && !hasWax && !changed) throughChip++;
                if (Mathf.Abs(absZ - ShallowChipZ) < 0.4f && hasWax && height < Top - 0.8f && !changed) shallowChip++;
                if (absZ > 12.75f && absZ < 13.5f && hasWax && height >= pen.MinimumHeight && !changed) outsideStamp++;
            }
            Require(paintedCrest > 50 && groove > 20 && throughChip > 20 && shallowChip > 20
                && outsidePattern > 100 && outsideStamp > 20,
                $"描画を確認できません。青い凸部 {paintedCrest}／溝 {groove}／穴 {throughChip}／浅い欠け {shallowChip}／柄の外 {outsidePattern}／ヘッドの外 {outsideStamp}");
        }
    }
}
#endif
