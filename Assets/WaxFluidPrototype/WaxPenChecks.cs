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
        private const string Menu = "シーリングワックス/検証/個別チェック/203 ペンの溝吸着と自由塗り";
        private static readonly Vector2 Origin = new(StampOffset, 0f);

        [MenuItem(Menu, true)]
        private static bool CanRun() => !WaxConsolidatedChecks.IsRunning
            && !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("シーリングワックス/検証/過去の検証/09/09-4 ペンのなぞり")]
        public static void RunLegacy() => Run();

        [MenuItem(Menu)]
        public static void Run()
        {
            if (!CanRun()) return;
            foreach (object _ in RunCore(line => Debug.Log(line))) { }
        }

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                "ペン検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            LoadImprint(fluid);

            var cameraObject = new GameObject("203 ペン吸着検証", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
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

                float stampHeight = Top + fluid.CollisionRadius - WaxFluidSimulation.GrooveDepth;
                var picker = new WaxFreehandSurfacePicker();
                picker.Build(fluid, Origin, stampHeight, WaxFluidDemo.VisualRadius, null, Tilt);
                if (reportProgress?.Invoke("直線溝の吸着と自由塗りを検証中", 0f) == true) yield break;
                CheckStraightStrokes(renderer, picker, fluid.GrooveWidth);
                CheckNearestGroove(fluid, renderer, stampHeight);
                CheckFreehandStrokes(renderer, picker);
                onJudgmentLine?.Invoke("PASS 203 溝上・溝近傍・横断・欠け・最寄りの溝の吸着判定");
                onJudgmentLine?.Invoke("PASS 203 自由塗り・円盤内のふち塗り・円盤外と蝋のない場所の無着色");
                yield return null;

                CheckColorsAndRadius(renderer, picker);
                WaxFluidDemo.CheckPenCoatingGate(fluid, renderer, stampHeight, StampOffset, Tilt);
                onJudgmentLine?.Invoke("PASS 203 色の重ね順・半径の範囲・表面コーティングゲート・全面消去");
                yield return null;

                if (reportProgress?.Invoke("ペン合成と柄ヘッドを検証中", 0.5f) == true) yield break;
                renderer.ClearSurfaceCoatings();
                var bare = Capture();
                renderer.Powder = new WaxPowderCoating(WaxPowderColor.Ivory, Origin, 11f);
                var powder = Capture();
                int grooveCenter = Size * (Size / 2) + Size / 2;
                Require(ColorChanged(bare.Color[grooveCenter], powder.Color[grooveCenter]),
                    "併用検証で溝の途切れた蝋にパウダーが付きません。");
                float nearEdge = fluid.GrooveWidth * 0.5f + 0.25f;
                Paint(renderer, picker, new Vector2(-nearEdge, 3.75f), new Vector2(nearEdge, 3.75f), 0.8f);
                var snapped = Capture();
                CheckRenderedStroke(powder, snapped, local => Mathf.Abs(local.x) < fluid.GrooveWidth * 0.5f + 0.15f
                    && Mathf.Abs(local.y - 3.75f) < 0.95f);
                Paint(renderer, picker, new Vector2(5f, 3f), new Vector2(5f, 4.5f), 0.8f);
                Paint(renderer, picker, new Vector2(4.5f, 11.25f), new Vector2(5f, 11.25f), 0.8f);
                CheckRenderedStroke(snapped, Capture(), local => local.magnitude < WaxFluidSimulation.StampRadius
                    && ((Mathf.Abs(local.x - 5f) < 0.95f && local.y > 2.05f && local.y < 5.45f)
                        || (local.x > 3.55f && local.x < 5.95f && Mathf.Abs(local.y - 11.25f) < 0.95f)));
                renderer.ClearPenCoatings();
                var erased = Capture();
                for (int i = 0; i < erased.Color.Length; i++)
                    Require(!ColorChanged(powder.Color[i], erased.Color[i]), "全面消去後にペンの色が残りました。");
                Require(renderer.Powder.HasValue, "ペンの全面消去でパウダーも消えました。");
                renderer.ClearSurfaceCoatings();
                onJudgmentLine?.Invoke("PASS 203 ペンレイヤーの描画合成・パウダーとの併用と消去");
                yield return null;

                var head = WaxStampHead.LoadSnowflake(out generated);
                fluid.SetStampMode(WaxStampMode.Product, head);
                float productStampHeight = LoadProductImprint(fluid, head);
                picker.Build(fluid, Origin, productStampHeight, WaxFluidDemo.VisualRadius, head.Heightfield, 0f);
                CheckProductStrokes(renderer, picker, head.Heightfield);
                onJudgmentLine?.Invoke("PASS 203 柄ヘッドの経路に沿う吸着・柄のない面への自由塗り");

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
        }

        private static void CheckStraightStrokes(WaxDensityFieldRenderer renderer, WaxFreehandSurfacePicker picker, float width)
        {
            const float radius = 0.6f;
            var a = new Vector2(0f, 3f);
            var b = new Vector2(0f, 4.5f);
            Paint(renderer, picker, a, b, radius);
            Require(renderer.FreehandPen.HasStrokes && Pixel(renderer, a).a == 255 && Pixel(renderer, b).a == 255
                && Pixel(renderer, (a + b) * 0.5f).a == 255, "溝上のドラッグに途切れがあります。");
            renderer.ClearPenCoatings();

            // The point is outside the design strip but within the snap distance of its nearest edge.
            var near = new Vector2(width * 0.5f + 0.25f, 3.75f);
            float snapDistance = radius * WaxFreehandPenLayer.SnapRadiusMultiplier;
            Require(picker.TrySnapToGroove(Origin + near, snapDistance, out Vector2Int snapped),
                "溝から少し外れた位置が吸着しませんでした。");
            Require(!picker.TrySnapToGroove(Origin + near,
                WaxFreehandPenLayer.MinRadius * WaxFreehandPenLayer.SnapRadiusMultiplier, out _),
                "ブラシ半径に合わせて吸着範囲が狭まりません。");
            Vector2 snapPoint = LocalTexel(snapped.y * WaxFreehandPenLayer.Resolution + snapped.x);
            Require(snapPoint.x > 0.6f && snapPoint.x < width * 0.5f
                && (snapPoint - near).magnitude <= snapDistance, "ペンが最寄りの溝へ吸着しませんでした。");
            Paint(renderer, picker, near, near, radius);
            Require(Pixel(renderer, snapPoint).a == 255 && Pixel(renderer, near).a == 0,
                "吸着先が塗れないか、溝の外側が塗れました。");

            renderer.ClearPenCoatings();
            Paint(renderer, picker, new Vector2(-5f, 3.75f), new Vector2(5f, 3.75f), radius);
            Require(Pixel(renderer, new Vector2(0f, 3.75f)).a == 255 && PaintedCount(renderer) > 50,
                "溝を横切る1ストロークで吸着範囲を通過しても色が付きません。");
            Require(Pixel(renderer, new Vector2(-5f, 3.75f)).a == 255
                && Pixel(renderer, new Vector2(5f, 3.75f)).a == 255 && Pixel(renderer, near).a == 0,
                "横断ストロークで吸着と自由塗りが切り替わりません。");
            RequirePaintOnly(renderer, local => Mathf.Abs(local.x) <= 5f + radius
                && Mathf.Abs(local.y - 3.75f) <= radius + WaxFreehandPenLayer.TexelSize,
                "横断ストロークがドラッグから離れた位置を塗りました。");

            renderer.ClearPenCoatings();
            Paint(renderer, picker, new Vector2(0f, -12f), new Vector2(0f, 12f), radius);
            Require(Pixel(renderer, new Vector2(0f, -3.75f)).a == 255
                && Pixel(renderer, new Vector2(0f, 3.75f)).a == 255, "途切れの両側の柄を塗れません。");
            Require(Pixel(renderer, Vector2.zero).a > 200
                && Pixel(renderer, new Vector2(0f, ShallowChipZ)).a > 200,
                "溝が途切れた箇所や浅い欠けの蝋に自由塗りができません。");
            Require(Pixel(renderer, new Vector2(0f, ThroughChipZ)).a == 0,
                "蝋のない欠けにも色が付きました。");
            RequirePaintOnly(renderer, local => Mathf.Abs(local.x) < width * 0.5f
                && local.magnitude < WaxFluidSimulation.StampRadius, "長いストロークが塗布範囲の外へはみ出しました。");
        }

        private static void CheckFreehandStrokes(WaxDensityFieldRenderer renderer, WaxFreehandSurfacePicker picker)
        {
            const float radius = 0.6f;
            var start = new Vector2(5f, 3f);
            var end = new Vector2(5f, 4.5f);
            renderer.ClearPenCoatings();
            Paint(renderer, picker, start, end, radius);
            Require(renderer.FreehandPen.HasStrokes && Pixel(renderer, start).a == 255
                && Pixel(renderer, end).a == 255 && Pixel(renderer, (start + end) * 0.5f).a == 255,
                "吸着範囲外のドラッグ位置に自由塗りができません。");
            RequirePaintOnly(renderer, local =>
                (local - new Vector2(start.x, Mathf.Clamp(local.y, start.y, end.y))).sqrMagnitude < radius * radius,
                "自由塗りがドラッグ位置からブラシ半径を超えてはみ出しました。");

            renderer.ClearPenCoatings();
            // The fixture has wax beyond the stamp disc, including near the end of the groove.
            var outside = new Vector2(0f, WaxFluidSimulation.StampRadius + 0.25f);
            Require(picker.SampleHeight(Origin.x + outside.x, Origin.y + outside.y) > 0f,
                "円盤外の検証位置に蝋がありません。");
            Paint(renderer, picker, outside, outside + Vector2.up, 0.8f);
            Paint(renderer, picker, new Vector2(5f, 12.5f), new Vector2(6f, 12.5f), 0.8f);
            Paint(renderer, picker, new Vector2(10f, 0f), new Vector2(10f, 1f), 0.8f);
            Require(!renderer.FreehandPen.HasStrokes && PaintedCount(renderer) == 0,
                "円盤外または蝋のない位置のドラッグで色が付きました。");

            // A freehand brush crossing the disc edge must still paint the part inside.
            var rim = new Vector2(5f, 11.25f);
            Paint(renderer, picker, new Vector2(4.5f, rim.y), rim, 0.8f);
            Require(Pixel(renderer, rim).a == 255, "成形円盤のふちに色が付きません。");
            RequirePaintOnly(renderer, local => local.sqrMagnitude
                < WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius, "ブラシが円盤外へはみ出しました。");

            renderer.ClearPenCoatings();
            Paint(renderer, picker, new Vector2(7f, 0f), new Vector2(7.5f, 0f), 3f);
            Require(Pixel(renderer, new Vector2(7f, 0f)).a > 200 && Pixel(renderer, new Vector2(10f, 0f)).a == 0,
                "自由塗りのブラシが蝋の境界を越えました。");
        }

        private static void CheckNearestGroove(WaxFluidSimulation fluid, WaxDensityFieldRenderer renderer, float stampHeight)
        {
            // Two separate parallel grooves closer together than the brush radius.
            const int size = WaxStampHeightfield.Size;
            var depths = new ushort[size * size];
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                Vector2 local = WaxStampHeightfield.TexelCenter(x, z);
                if (Mathf.Abs(local.y - 3.75f) < 1f && Mathf.Abs(Mathf.Abs(local.x) - 0.4f) < 0.15f)
                    depths[z * size + x] = (ushort)Mathf.RoundToInt(0.3f / WaxStampHeightfield.DepthUnit);
            }
            Texture2D heightfield = WaxStampHeightfield.CreateTexture(depths, "203 nearest groove fixture");
            try
            {
                var picker = new WaxFreehandSurfacePicker();
                picker.Build(fluid, Origin, stampHeight, WaxFluidDemo.VisualRadius, heightfield, Tilt);
                renderer.ClearPenCoatings();
                var point = new Vector2(-0.1f, 3.75f);
                const float radius = 0.9f;
                Require(picker.TrySnapToGroove(Origin + point, radius * WaxFreehandPenLayer.SnapRadiusMultiplier,
                    out Vector2Int snapped), "近接する二本の溝に吸着しません。");
                Vector2 nearest = LocalTexel(snapped.y * WaxFreehandPenLayer.Resolution + snapped.x);
                Require(nearest.x < 0f && Mathf.Abs(nearest.x + 0.25f) < WaxFreehandPenLayer.TexelSize,
                    "二本のうち近い溝の端に吸着しません。");
                Paint(renderer, picker, point, point, radius);
                Require(Pixel(renderer, new Vector2(-0.4f, 3.75f)).a > 200
                    && Pixel(renderer, new Vector2(0.4f, 3.75f)).a == 0, "隣の別の溝にも色が付きました。");
                RequirePaintOnly(renderer, local => local.x < 0f
                    && WaxStampHeightfield.Sample(heightfield, local) >= 0.05f, "吸着した溝以外も塗りました。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(heightfield);
            }
        }

        private static void CheckColorsAndRadius(WaxDensityFieldRenderer renderer, WaxFreehandSurfacePicker picker)
        {
            var point = new Vector2(0f, 3.75f);
            var other = new Vector2(0f, -3.75f);
            renderer.ClearPenCoatings();
            Paint(renderer, picker, point, point, 0.8f, WaxPenColor.Blue);
            Color32 blue = Pixel(renderer, point);
            Require(blue.Equals(new Color32(36, 117, 235, 255)), "青のペン色が変わりました。");
            Paint(renderer, picker, other, other, 0.8f, WaxPenColor.Ivory);
            Color32 ivory = Pixel(renderer, other);
            Require(ivory.Equals(new Color32(240, 227, 194, 255)) && Pixel(renderer, point).Equals(blue),
                "色変更で以前の線が変わりました。");
            Paint(renderer, picker, point, point, 0.8f, WaxPenColor.Gold);
            Require(Pixel(renderer, point).Equals(new Color32(250, 173, 61, 255)) && Pixel(renderer, other).Equals(ivory),
                "後から描いた金色が上に重ならないか、別の線が変わりました。");

            renderer.ClearPenCoatings();
            Paint(renderer, picker, point, point, WaxFreehandPenLayer.MinRadius);
            Color32[] small = Pixels(renderer);
            int smallCount = PaintedCount(renderer);
            Require(WaxFreehandPenLayer.MinRadius == 0.15f && smallCount > 0, "最小半径 0.15mm で塗れません。");
            renderer.ClearPenCoatings();
            Paint(renderer, picker, point, point, 0.01f);
            Require(SamePixels(small, Pixels(renderer)), "ペン半径の下限が効きません。");
            renderer.ClearPenCoatings();
            Paint(renderer, picker, point, point, WaxFreehandPenLayer.MaxRadius);
            Color32[] large = Pixels(renderer);
            Require(WaxFreehandPenLayer.MaxRadius == 5f && PaintedCount(renderer) > smallCount * 10,
                "最大半径 5.0mm の塗布範囲が最小半径より広がりません。");
            renderer.ClearPenCoatings();
            Paint(renderer, picker, point, point, 10f);
            Require(SamePixels(large, Pixels(renderer)), "ペン半径の上限が効きません。");
            renderer.ClearSurfaceCoatings();
            Require(!renderer.FreehandPen.HasStrokes && PaintedCount(renderer) == 0, "全面消去で色が残りました。");
        }

        private static void CheckProductStrokes(WaxDensityFieldRenderer renderer, WaxFreehandSurfacePicker picker,
            Texture2D heightfield)
        {
            // A horizontal drag across the actual snowflake, with a much smaller brush than the head.
            // Find a row with both a deep pattern and bare land using the original head data.
            float row = 0f;
            Vector2 pattern = default;
            Vector2 land = default;
            bool found = false;
            for (float z = -6f; z <= 6f && !found; z += 0.5f)
            {
                bool hasPattern = false, hasLand = false;
                for (float x = -8f; x <= 8f; x += 0.25f)
                {
                    var local = new Vector2(x, z);
                    float depth = WaxStampHeightfield.Sample(heightfield, local);
                    if (depth >= 0.30f)
                    {
                        pattern = local;
                        hasPattern = true;
                    }
                    if (depth == 0f)
                    {
                        bool clear = true;
                        for (int dz = -4; dz <= 4; dz++)
                        for (int dx = -4; dx <= 4; dx++)
                            clear &= WaxStampHeightfield.Sample(heightfield, local + new Vector2(dx, dz) * 0.25f) < 0.05f;
                        if (clear)
                        {
                            land = local;
                            hasLand = true;
                        }
                    }
                }
                if (hasPattern && hasLand)
                {
                    row = z;
                    found = true;
                }
            }
            Require(found, "検証用の柄と柄のない位置を取得できません。");
            const float radius = 0.5f;
            Paint(renderer, picker, pattern, pattern, radius);
            Require(Pixel(renderer, pattern).a > 100, "柄ヘッドの柄に沿って色が付きません。");
            RequirePaintOnly(renderer, local => WaxStampHeightfield.Sample(heightfield, local) >= 0.05f
                && (local - pattern).magnitude <= radius * (1f + WaxFreehandPenLayer.SnapRadiusMultiplier),
                "柄への吸着で高さテクスチャの経路またはブラシ範囲から外れました。");
            renderer.ClearPenCoatings();
            Paint(renderer, picker, land, land, radius);
            Require(Pixel(renderer, land).a > 200, "柄ヘッドの溝のない部分に自由塗りができません。");
            RequirePaintOnly(renderer, local => (local - land).sqrMagnitude < radius * radius,
                "柄ヘッドの自由塗りがブラシ範囲から外れました。");
            renderer.ClearPenCoatings();
            Paint(renderer, picker, new Vector2(-9f, row), new Vector2(9f, row), radius);
            Require(PaintedCount(renderer) > 20 && Pixel(renderer, pattern).a > 100 && Pixel(renderer, land).a > 200,
                "柄ヘッドの横断ストロークで吸着と自由塗りが切り替わりません。");
            float reach = radius * (1f + WaxFreehandPenLayer.SnapRadiusMultiplier);
            RequirePaintOnly(renderer, local => Mathf.Abs(local.x) <= 9f + reach && Mathf.Abs(local.y - row) <= reach,
                "柄ヘッドの塗りがドラッグ範囲から外れました。");
        }

        private static void Paint(WaxDensityFieldRenderer renderer, WaxFreehandSurfacePicker picker,
            Vector2 start, Vector2 end, float radius, WaxPenColor color = WaxPenColor.Blue)
            => renderer.PaintFreehandPen(Origin, Origin + start, Origin + end, radius, color, picker);

        private static Color32[] Pixels(WaxDensityFieldRenderer renderer)
            => renderer.FreehandPen.Texture.GetRawTextureData<Color32>().ToArray();

        private static int PaintedCount(WaxDensityFieldRenderer renderer)
            => renderer.FreehandPen.Texture == null ? 0 : Array.FindAll(Pixels(renderer), pixel => pixel.a > 0).Length;

        private static Color32 Pixel(WaxDensityFieldRenderer renderer, Vector2 local)
        {
            Vector2 texel = (local + Vector2.one * WaxFreehandPenLayer.HalfExtent) / WaxFreehandPenLayer.TexelSize;
            return renderer.FreehandPen.Texture.GetRawTextureData<Color32>()[
                Mathf.FloorToInt(texel.y) * WaxFreehandPenLayer.Resolution + Mathf.FloorToInt(texel.x)];
        }

        private static Vector2 LocalTexel(int index)
        {
            const int resolution = WaxFreehandPenLayer.Resolution;
            return new Vector2(index % resolution + 0.5f, index / resolution + 0.5f) * WaxFreehandPenLayer.TexelSize
                - Vector2.one * WaxFreehandPenLayer.HalfExtent;
        }

        private static bool SamePixels(Color32[] a, Color32[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!a[i].Equals(b[i])) return false;
            return true;
        }

        private static void RequirePaintOnly(WaxDensityFieldRenderer renderer, Func<Vector2, bool> allowed, string message)
        {
            Color32[] pixels = Pixels(renderer);
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i].a > 0) Require(allowed(LocalTexel(i)), message);
        }

        private static void CheckRenderedStroke((Vector4[] Color, Vector2[] Depth) before,
            (Vector4[] Color, Vector2[] Depth) after, Func<Vector2, bool> allowed)
        {
            const float pixelSize = 2f * HalfSize / Size;
            int painted = 0;
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                int index = z * Size + x;
                float depth = before.Depth[index].x;
                Require(Mathf.Abs(depth - after.Depth[index].x) < 0.001f, "ペンで蝋の表面深度が変わりました。");
                if (!ColorChanged(before.Color[index], after.Color[index])) continue;
                var local = new Vector2((x + 0.5f) * pixelSize - HalfSize, (z + 0.5f) * pixelSize - HalfSize);
                Require(depth > 0f && allowed(local), "塗りレイヤーの合成が柄や筆跡の範囲外へはみ出しました。");
                if (after.Color[index].z > after.Color[index].x + 0.15f) painted++;
            }
            Require(painted > 50, $"青いペンの描画が不足しています。青のピクセル数 {painted}");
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

        private static void LoadImprint(WaxFluidSimulation fluid)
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
                var chipOffset = new Vector2(localX, absZ - ThroughChipZ);
                if (chipOffset.sqrMagnitude < 1.8f * 1.8f) continue;
                bool crest = Mathf.Abs(localX) < 1.5f && absZ >= 1.5f;
                int layers = crest || Mathf.Abs(localX) >= 4.5f ? RaisedLayers : RaisedLayers - 3;
                chipOffset.y = absZ - ShallowChipZ;
                if (crest && chipOffset.sqrMagnitude < 1.4f * 1.4f) layers -= 2;
                for (int y = 0; y < layers; y++)
                    positions.Add(new Vector4(StampOffset + localX, Bottom + y * spacing + slope * localX, worldZ, 1f));
            }
            var colors = new Vector3Int[positions.Count];
            Array.Fill(colors, WaxParticleColor.RedUnits);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions.ToArray(), positions.Count, colors, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), "溝と欠けのある検証用の蝋を生成できません。");
            fluid.Reset();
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
            Require(fluid.TryAppendParticles(positions.ToArray(), positions.Count, colors, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), "柄ヘッド検証用の蝋を生成できません。");
            fluid.Reset();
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
    }

    public sealed partial class WaxFluidDemo
    {
        internal static void CheckPenCoatingGate(WaxFluidSimulation simulation, WaxDensityFieldRenderer renderer,
            float imprintHeight, float imprintOffset, float tilt)
        {
            var host = new GameObject("203 ペンゲート検証") { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            var demo = host.AddComponent<WaxFluidDemo>();
            try
            {
                demo.fluid = simulation;
                demo.densityRenderer = renderer;
                demo.cutImprintOffset = imprintOffset;
                demo.cutImprintHeight = imprintHeight;
                demo.cutImprintTilt = tilt * Mathf.Rad2Deg;
                demo.fullPressAt = 0f;
                demo.stampHeight = RaisedStampHeight;
                var origin = new Vector2(imprintOffset, 0f);
                var point = origin + new Vector2(0f, 3.75f);
                demo.freehandSurfacePicker.Build(simulation, origin, imprintHeight, VisualRadius, null, tilt);
                Require(demo.ConfirmSurfaceCoatingReady(), "固化・離型後のゲートが開きません。");
                demo.PaintPenStroke(point, point);
                Require(renderer.FreehandPen.HasStrokes, "通常のペン入口で色が付きません。");

                renderer.ClearPenCoatings();
                demo.meltingMode = true;
                RequireBlocked("溶解中");
                demo.meltingMode = false;
                demo.pressed = true;
                RequireBlocked("押印中");
                demo.pressed = false;
                demo.releasing = true;
                RequireBlocked("離型中");
                demo.releasing = false;
                demo.fullPressAt = -1f;
                RequireBlocked("押し切り前");
                demo.fullPressAt = 0f;
                demo.stampHeight = RaisedStampHeight - 1f;
                RequireBlocked("ヘッド下降中");
                demo.stampHeight = RaisedStampHeight;
                simulation.SetReheating(1);
                RequireBlocked("再加熱中");
                simulation.SetReheating(0);
                simulation.SetAllParticleTemperaturesForDebug(WaxThermalModel.InitialWaxTemperature);
                simulation.ReadThermalSummary();
                RequireBlocked("未固化");
                simulation.SetAllParticleTemperaturesForDebug(WaxThermalModel.AmbientTemperature);
                simulation.ReadThermalSummary();
                demo.cutResult = simulation.CutPattern(WaxCutPattern.Circle, imprintOffset, simulation.GrooveWidth,
                    Array.Empty<Vector3>());
                Require(demo.cutResult != null, "切り出しゲートの検証データがありません。");
                demo.cutView = CutView.Part;
                RequireBlocked("切り出し表示中");
                demo.cutView = CutView.Original;
                demo.PaintPenStroke(point, point);
                Require(renderer.FreehandPen.HasStrokes, "ゲート復帰後にペンで塗れません。");
                renderer.ClearSurfaceCoatings();

                void RequireBlocked(string phase)
                {
                    Require(!demo.CanApplySurfaceCoating, $"{phase}にコーティングのゲートが開きました。");
                    demo.PaintPenStroke(point, point);
                    Require(!renderer.FreehandPen.HasStrokes, $"{phase}にペンの色が付きました。");
                }
            }
            finally
            {
                // The enclosing check owns the shared renderer and simulation.
                demo.densityRenderer = null;
                demo.fluid = null;
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
#endif
