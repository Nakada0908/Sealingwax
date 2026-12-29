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
        private const float HalfSize = 18f;
        private const float CameraY = 32f;
        private const float StampOffset = 2.25f;
        private const float Tilt = 8f * Mathf.Deg2Rad;
        private const float Bottom = 1f;
        private const int RaisedLayers = 7;
        private const float Top = Bottom + (RaisedLayers - 1) * WaxFluidSimulation.Spacing;
        private const float ThroughChipZ = 6.75f;
        private const float ShallowChipZ = 9.75f;
        private const int IsolatedRenderLayer = 31;
        private const string Menu = "シーリングワックス/検証/個別チェック/203 ペンの溝吸着とふち塗り";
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
            using var pen = new WaxFreehandPenLayer();
            using var presenter = new WaxFinishedPiecePresenter(null);
            presenter.PieceObject.layer = IsolatedRenderLayer;
            try
            {
                var camera = ConfigureCheckCamera(cameraObject, target);
                using var renderer = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(renderer.Error == null, renderer.Error);
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "URP の検証カメラを描画できません。");

                float stampHeight = Top + fluid.CollisionRadius - WaxFluidSimulation.GrooveDepth;
                var picker = new WaxFreehandSurfacePicker();
                picker.Build(fluid, Origin, stampHeight, WaxFluidDemo.VisualRadius, null, Tilt);
                if (reportProgress?.Invoke("直線溝の吸着とふち塗りを検証中", 0f) == true) yield break;
                CheckStraightStrokes(pen, picker, fluid.GrooveWidth);
                CheckNearestGroove(fluid, pen, stampHeight);
                CheckRimStrokes(pen, picker);
                onJudgmentLine?.Invoke("PASS 203 溝上・溝近傍・横断・欠け・最寄りの溝の吸着判定（完成品ローカル座標）");
                onJudgmentLine?.Invoke("PASS 203 ふちの自由塗り・陸と円盤外の無着色");
                yield return null;

                CheckColorsAndRadius(pen, picker);
                WaxFluidDemo.CheckPenCoatingGate(fluid, renderer, stampHeight, StampOffset, Tilt);
                onJudgmentLine?.Invoke("PASS 203 色の重ね順・半径の範囲・完成台ペンゲート（マット上不可）・全面消去");
                yield return null;

                if (reportProgress?.Invoke("完成品ペン合成と柄ヘッドを検証中", 0.5f) == true) yield break;
                renderer.ClearSurfaceCoatings();
                renderer.Powder = new WaxPowderCoating(WaxPowderColor.Ivory, Origin, 11f);
                var piece = new WaxFinishedPiece
                {
                    PieceId = 203,
                    SizeMm = WaxFluidSimulation.StampRadius * 2f,
                    ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 100),
                    ParticleCount = 100,
                    Location = WaxPieceLocation.Hand,
                };
                pen.Clear();
                presenter.SetWorldPosition(new Vector3(Origin.x, 0f, Origin.y));
                presenter.RebuildMesh(piece, picker);
                presenter.SyncPaintTexture(pen);
                presenter.SetVisible(true);

                Vector4[] bare = Capture();
                float nearEdge = fluid.GrooveWidth * 0.5f + 0.25f;
                Paint(pen, picker, new Vector2(-nearEdge, 3.75f), new Vector2(nearEdge, 3.75f), 0.8f);
                presenter.SyncPaintTexture(pen);
                Vector4[] snapped = Capture();
                CheckRenderedStroke(bare, snapped, picker, local => Mathf.Abs(local.x) < fluid.GrooveWidth * 0.5f + 0.15f
                    && Mathf.Abs(local.y - 3.75f) < 0.95f);

                Paint(pen, picker, new Vector2(5f, 3f), new Vector2(5f, 4.5f), 0.8f);
                presenter.SyncPaintTexture(pen);
                Vector4[] afterLand = Capture();
                for (int i = 0; i < afterLand.Length; i++)
                    Require(!ColorChanged(snapped[i], afterLand[i]), "203 陸へのストロークで完成品の描画が変わりました。");

                Paint(pen, picker, new Vector2(-1f, 15.6f), new Vector2(1f, 15.6f), 0.8f);
                presenter.SyncPaintTexture(pen);
                CheckRenderedStroke(snapped, Capture(), picker, local => local.magnitude > WaxFluidSimulation.StampRadius
                    && Mathf.Abs(local.x) < 1.95f && Mathf.Abs(local.y - 15.6f) < 0.95f);

                pen.Clear();
                presenter.SyncPaintTexture(pen);
                Vector4[] erased = Capture();
                for (int i = 0; i < erased.Length; i++)
                    Require(!ColorChanged(bare[i], erased[i]), "全面消去後にペンの色が残りました。");
                Require(renderer.Powder.HasValue, "完成品ペンの全面消去で成形側の検証用パウダーも消えました。");
                renderer.ClearSurfaceCoatings();
                onJudgmentLine?.Invoke("PASS 203 完成品ペンレイヤーの描画合成・成形側パウダーとの分離と全面消去");
                yield return null;

                var head = WaxStampHead.LoadSnowflake(out generated);
                fluid.SetStampMode(WaxStampMode.Product, head);
                float productStampHeight = LoadProductImprint(fluid, head);
                picker.Build(fluid, Origin, productStampHeight, WaxFluidDemo.VisualRadius, head.Heightfield, 0f);
                CheckProductStrokes(pen, picker, head.Heightfield);
                onJudgmentLine?.Invoke("PASS 203 柄ヘッドの経路に沿う吸着・陸の無着色");

                Vector4[] Capture()
                {
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    return ReadPixels<Vector4>(target);
                }
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void CheckStraightStrokes(WaxFreehandPenLayer pen, WaxFreehandSurfacePicker picker, float width)
        {
            const float radius = 0.6f;
            var a = new Vector2(0f, 3f);
            var b = new Vector2(0f, 4.5f);
            Paint(pen, picker, a, b, radius);
            Require(pen.HasStrokes && Pixel(pen, a).a == 255 && Pixel(pen, b).a == 255
                && Pixel(pen, (a + b) * 0.5f).a == 255, "溝上のドラッグに途切れがあります。");
            pen.Clear();

            // The point is outside the design strip but within the snap distance of its nearest edge.
            var near = new Vector2(width * 0.5f + 0.25f, 3.75f);
            float snapDistance = radius * WaxFreehandPenLayer.SnapRadiusMultiplier;
            Require(picker.TrySnapToGrooveLocal(near, snapDistance, out Vector2Int snapped),
                "溝から少し外れた位置が吸着しませんでした。");
            Require(!picker.TrySnapToGrooveLocal(near,
                WaxFreehandPenLayer.MinRadius * WaxFreehandPenLayer.SnapRadiusMultiplier, out _),
                "ブラシ半径に合わせて吸着範囲が狭まりません。");
            Vector2 snapPoint = LocalTexel(snapped.y * WaxFreehandPenLayer.Resolution + snapped.x);
            Require(snapPoint.x > 0.6f && snapPoint.x < width * 0.5f
                && (snapPoint - near).magnitude <= snapDistance, "ペンが最寄りの溝へ吸着しませんでした。");
            Paint(pen, picker, near, near, radius);
            Require(Pixel(pen, snapPoint).a == 255 && Pixel(pen, near).a == 0,
                "吸着先が塗れないか、溝の外側が塗れました。");

            pen.Clear();
            Paint(pen, picker, new Vector2(-5f, 3.75f), new Vector2(5f, 3.75f), radius);
            Require(Pixel(pen, new Vector2(0f, 3.75f)).a == 255 && PaintedCount(pen) > 50,
                "溝を横切る1ストロークで吸着範囲を通過しても色が付きません。");
            Require(Pixel(pen, new Vector2(-5f, 3.75f)).a == 0
                && Pixel(pen, new Vector2(5f, 3.75f)).a == 0 && Pixel(pen, near).a == 0,
                "横断ストロークで陸に色が付きました。");
            RequirePaintOnly(pen, local => Mathf.Abs(local.x) < width * 0.5f
                && Mathf.Abs(local.y - 3.75f) <= radius + WaxFreehandPenLayer.TexelSize,
                "横断ストロークがドラッグから離れた位置を塗りました。");

            pen.Clear();
            Paint(pen, picker, new Vector2(0f, -12f), new Vector2(0f, 12f), radius);
            Require(Pixel(pen, new Vector2(0f, -3.75f)).a == 255
                && Pixel(pen, new Vector2(0f, 3.75f)).a == 255, "途切れの両側の柄を塗れません。");
            Require(Pixel(pen, Vector2.zero).a == 0
                && Pixel(pen, new Vector2(0f, ShallowChipZ)).a == 0,
                "溝が途切れた箇所や浅い欠けの陸に色が付きました。");
            Require(Pixel(pen, new Vector2(0f, ThroughChipZ)).a == 0,
                "蝋のない欠けにも色が付きました。");
            RequirePaintOnly(pen, local => Mathf.Abs(local.x) < width * 0.5f
                && local.magnitude < WaxFluidSimulation.StampRadius, "長いストロークが塗布範囲の外へはみ出しました。");
        }

        private static void CheckRimStrokes(WaxFreehandPenLayer pen, WaxFreehandSurfacePicker picker)
        {
            pen.Clear();
            var land = new Vector2(5f, 3f);
            var flatEdge = new Vector2(3f, 12f);
            var outside = new Vector2(0f, 18f);
            Require(picker.SampleHeightLocal(land.x, land.y) > 0f && !picker.CanPaintAtLocal(land)
                && !picker.CanPaintAtLocal(flatEdge), "陸が塗布可能と判定されました。");
            Require(picker.SampleHeightLocal(0f, outside.y) <= 0f && !picker.CanPaintAtLocal(outside),
                "円盤外が塗布可能と判定されました。");
            Paint(pen, picker, land, land + Vector2.up, 0.8f);
            Paint(pen, picker, flatEdge, flatEdge, 0.8f);
            Paint(pen, picker, outside, outside + Vector2.up, 0.8f);
            Paint(pen, picker, new Vector2(10f, 0f), new Vector2(10f, 1f), 0.8f);
            Require(!pen.HasStrokes && PaintedCount(pen) == 0,
                "陸または円盤外のドラッグで色が付きました。");

            var shoulder = new Vector2(5f, 11.25f);
            Paint(pen, picker, shoulder, shoulder, 0.8f);
            Require(Pixel(pen, shoulder).a == 255, "スタンプ内側の盛り上がった肩に色が付きません。");

            pen.Clear();
            // The fixture's raised stripe runs to the edge along +Z. The outer band
            // rises along the first ray, and the stripe drops away along the second.
            const float cellSize = WaxFreehandPenLayer.Extent / 128;
            const float pitch = WaxFreehandPenLayer.TexelSize;
            const int resolution = WaxFreehandPenLayer.Resolution;
            const float halfExtent = WaxFreehandPenLayer.HalfExtent;
            float slope = Mathf.Tan(Tilt);
            float landHeight = Top - WaxFluidSimulation.GrooveDepth + WaxFluidDemo.VisualRadius;
            const float risingRay = 73.5f;
            const float fallingRay = 85.5f;
            Vector2 innerSlope = default;
            Vector2 skirt = default;
            Vector2 start = default;
            foreach (float degrees in new[] { risingRay, fallingRay, 90f })
            {
                float angle = degrees * Mathf.Deg2Rad;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float peakRelief = 0f;
                float peakRadius = 0f;
                for (float r = WaxFluidSimulation.StampRadius; r <= halfExtent; r += cellSize)
                {
                    Vector2 local = dir * r;
                    float surface = picker.SampleHeightLocal(local.x, local.y);
                    float relief = surface - (landHeight + slope * local.x);
                    if (surface <= 0f || relief <= peakRelief) continue;
                    peakRelief = relief;
                    peakRadius = r;
                }
                Require(peakRelief > 0.05f, "検証用のふちのピークが見つかりません。");

                // Compare at texel centers in this bin, where the mask samples the surface.
                for (int z = resolution / 2; z < resolution; z++)
                {
                    float localZ = (z + 0.5f) * pitch - halfExtent;
                    int x = Mathf.FloorToInt((halfExtent + localZ * dir.x / dir.y) / pitch);
                    Vector2 local = LocalTexel(z * resolution + x);
                    if (local.magnitude < WaxFluidSimulation.StampRadius
                        || Mathf.Abs(Mathf.Atan2(local.y, local.x) * Mathf.Rad2Deg - degrees) >= 0.25f)
                        continue;
                    float surface = picker.SampleHeightLocal(local.x, local.y);
                    if (surface <= 0f) continue;
                    float relief = surface - (landHeight + slope * local.x);
                    bool expected = relief > 0.5f * peakRelief;
                    Require(picker.CanPaintAtLocal(local) == expected,
                        "ふちの塗布判定が方位ごとのピーク比と一致しません。");
                    if (expected && degrees == 90f && start == default) start = local;
                    if (relief <= 0f || expected) continue;
                    if (degrees == risingRay && local.magnitude < peakRadius && innerSlope == default)
                        innerSlope = local;
                    if (degrees == fallingRay && local.magnitude > peakRadius)
                        skirt = local;
                }
            }

            Require(innerSlope != default && skirt != default, "ピークの半分以下の内側斜面または裾が見つかりません。");
            Paint(pen, picker, innerSlope, innerSlope, 0.8f);
            Paint(pen, picker, skirt, skirt, 0.8f);
            Require(!pen.HasStrokes && PaintedCount(pen) == 0,
                "ピークの半分以下の内側斜面または裾に色が付きました。");

            var peak = new Vector2(0f, 15.6f);
            Require(start != default && picker.CanPaintAtLocal(peak), "ふちのピークが塗布可能と判定されません。");
            Require(!picker.TrySnapToGrooveLocal(start, 1.2f, out _)
                && !picker.TrySnapToGrooveLocal(peak, 1.2f, out _), "ふちで溝に吸着しました。");
            Paint(pen, picker, start, peak, 0.8f);
            Require(Pixel(pen, start).a == 255 && Pixel(pen, peak).a == 255
                && Pixel(pen, new Vector2(0f, 12.25f)).a == 0, "ふちの自由塗りが途切れたか溝に広がりました。");
            Paint(pen, picker, peak, peak, 3f);
            Require(Pixel(pen, outside).a == 0, "ふちのブラシが円盤外へはみ出しました。");
            RequirePaintOnly(pen, local => local.magnitude >= WaxFluidSimulation.StampRadius
                && picker.SampleHeightLocal(local.x, local.y) > 0f, "ふちの塗りが蝋の範囲を越えました。");
        }

        private static void CheckNearestGroove(WaxFluidSimulation fluid, WaxFreehandPenLayer pen, float stampHeight)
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
                pen.Clear();
                var point = new Vector2(-0.1f, 3.75f);
                const float radius = 0.9f;
                Require(picker.TrySnapToGrooveLocal(point, radius * WaxFreehandPenLayer.SnapRadiusMultiplier,
                    out Vector2Int snapped), "近接する二本の溝に吸着しません。");
                Vector2 nearest = LocalTexel(snapped.y * WaxFreehandPenLayer.Resolution + snapped.x);
                Require(nearest.x < 0f && Mathf.Abs(nearest.x + 0.25f) < WaxFreehandPenLayer.TexelSize,
                    "二本のうち近い溝の端に吸着しません。");
                Paint(pen, picker, point, point, radius);
                Require(Pixel(pen, new Vector2(-0.4f, 3.75f)).a > 200
                    && Pixel(pen, new Vector2(0.4f, 3.75f)).a == 0, "隣の別の溝にも色が付きました。");
                RequirePaintOnly(pen, local => local.x < 0f
                    && WaxStampHeightfield.Sample(heightfield, local) >= 0.05f, "吸着した溝以外も塗りました。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(heightfield);
            }
        }

        private static void CheckColorsAndRadius(WaxFreehandPenLayer pen, WaxFreehandSurfacePicker picker)
        {
            var point = new Vector2(0f, 3.75f);
            var other = new Vector2(0f, -3.75f);
            pen.Clear();
            Paint(pen, picker, point, point, 0.8f, WaxPenColor.Blue);
            Color32 blue = Pixel(pen, point);
            Require(blue.Equals(new Color32(36, 117, 235, 255)), "青のペン色が変わりました。");
            Paint(pen, picker, other, other, 0.8f, WaxPenColor.Ivory);
            Color32 ivory = Pixel(pen, other);
            Require(ivory.Equals(new Color32(240, 227, 194, 255)) && Pixel(pen, point).Equals(blue),
                "色変更で以前の線が変わりました。");
            Paint(pen, picker, point, point, 0.8f, WaxPenColor.Gold);
            Require(Pixel(pen, point).Equals(new Color32(250, 173, 61, 255)) && Pixel(pen, other).Equals(ivory),
                "後から描いた金色が上に重ならないか、別の線が変わりました。");

            pen.Clear();
            Paint(pen, picker, point, point, WaxFreehandPenLayer.MinRadius);
            Color32[] small = Pixels(pen);
            int smallCount = PaintedCount(pen);
            Require(WaxFreehandPenLayer.MinRadius == 0.15f && smallCount > 0, "最小半径 0.15mm で塗れません。");
            pen.Clear();
            Paint(pen, picker, point, point, 0.01f);
            Require(SamePixels(small, Pixels(pen)), "ペン半径の下限が効きません。");
            pen.Clear();
            Paint(pen, picker, point, point, WaxFreehandPenLayer.MaxRadius);
            Color32[] large = Pixels(pen);
            Require(WaxFreehandPenLayer.MaxRadius == 5f && PaintedCount(pen) > smallCount * 10,
                "最大半径 5.0mm の塗布範囲が最小半径より広がりません。");
            pen.Clear();
            Paint(pen, picker, point, point, 10f);
            Require(SamePixels(large, Pixels(pen)), "ペン半径の上限が効きません。");
            pen.Clear();
            Require(!pen.HasStrokes && PaintedCount(pen) == 0, "全面消去で色が残りました。");
        }

        private static void CheckProductStrokes(WaxFreehandPenLayer pen, WaxFreehandSurfacePicker picker,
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
            pen.Clear();
            Paint(pen, picker, pattern, pattern, radius);
            Require(Pixel(pen, pattern).a > 100, "柄ヘッドの柄に沿って色が付きません。");
            RequirePaintOnly(pen, local => WaxStampHeightfield.Sample(heightfield, local) >= 0.05f
                && (local - pattern).magnitude <= radius * (1f + WaxFreehandPenLayer.SnapRadiusMultiplier),
                "柄への吸着で高さテクスチャの経路またはブラシ範囲から外れました。");
            pen.Clear();
            Paint(pen, picker, land, land, radius);
            Require(!pen.HasStrokes && PaintedCount(pen) == 0, "柄ヘッドの陸に色が付きました。");
            Paint(pen, picker, new Vector2(-9f, row), new Vector2(9f, row), radius);
            Require(PaintedCount(pen) > 20 && Pixel(pen, pattern).a > 100 && Pixel(pen, land).a == 0,
                "柄ヘッドの横断ストロークで柄だけを塗れません。");
            float reach = radius * (1f + WaxFreehandPenLayer.SnapRadiusMultiplier);
            RequirePaintOnly(pen, local => WaxStampHeightfield.Sample(heightfield, local) >= 0.05f
                && Mathf.Abs(local.x) <= 9f + reach && Mathf.Abs(local.y - row) <= reach,
                "柄ヘッドの塗りが柄またはドラッグ範囲から外れました。");
        }

        private static void Paint(WaxFreehandPenLayer pen, WaxFreehandSurfacePicker picker,
            Vector2 startLocal, Vector2 endLocal, float radius, WaxPenColor color = WaxPenColor.Blue)
            => pen.PaintLocalSegment(startLocal, endLocal, radius, color, picker);

        private static Color32[] Pixels(WaxFreehandPenLayer pen)
            => pen.Texture.GetRawTextureData<Color32>().ToArray();

        private static int PaintedCount(WaxFreehandPenLayer pen)
            => pen.Texture == null ? 0 : Array.FindAll(Pixels(pen), pixel => pixel.a > 0).Length;

        private static Color32 Pixel(WaxFreehandPenLayer pen, Vector2 local)
            => pen.SampleLocalPixel(local);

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

        private static void RequirePaintOnly(WaxFreehandPenLayer pen, Func<Vector2, bool> allowed, string message)
        {
            Color32[] pixels = Pixels(pen);
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i].a > 0) Require(allowed(LocalTexel(i)), message);
        }

        private static void CheckRenderedStroke(Vector4[] before, Vector4[] after,
            WaxFreehandSurfacePicker picker, Func<Vector2, bool> allowed)
        {
            const float pixelSize = 2f * HalfSize / Size;
            int painted = 0;
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                int index = z * Size + x;
                if (!ColorChanged(before[index], after[index])) continue;
                var local = new Vector2((x + 0.5f) * pixelSize - HalfSize, (z + 0.5f) * pixelSize - HalfSize);
                Require(picker.SampleHeightLocal(local.x, local.y) > 0f && allowed(local),
                    "完成品塗りレイヤーの合成が柄や筆跡の範囲外へはみ出しました。");
                if (after[index].z > after[index].x + 0.15f) painted++;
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
            camera.cullingMask = 1 << IsolatedRenderLayer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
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
            for (int z = -22; z <= 22; z++)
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
                demo.productState = new WaxProductState();
                demo.cutImprintOffset = imprintOffset;
                demo.cutImprintHeight = imprintHeight;
                demo.cutImprintTilt = tilt * Mathf.Rad2Deg;
                demo.fullPressAt = 0f;
                demo.stampHeight = RaisedStampHeight;

                var origin = new Vector2(imprintOffset, 0f);
                var picker = new WaxFreehandSurfacePicker();
                picker.Build(simulation, origin, imprintHeight, VisualRadius, null, tilt);
                var matRay = new Ray(new Vector3(imprintOffset, 40f, 3.75f), Vector3.down);

                // 仕様変更(311): マット上のペンゲートは廃止。固化・離型後（完成品確定前）でもマットには塗れない。
                RequireBlockedOnMat("固化・離型後（確定前）");
                demo.meltingMode = true;
                RequireBlockedOnMat("溶解中");
                demo.meltingMode = false;
                demo.pressed = true;
                RequireBlockedOnMat("押印中");
                demo.pressed = false;
                demo.releasing = true;
                RequireBlockedOnMat("離型中");
                demo.releasing = false;
                demo.fullPressAt = -1f;
                RequireBlockedOnMat("押し切り前");
                demo.fullPressAt = 0f;
                demo.stampHeight = RaisedStampHeight - 1f;
                RequireBlockedOnMat("ヘッド下降中");
                demo.stampHeight = RaisedStampHeight;
                simulation.SetReheating(1);
                RequireBlockedOnMat("再加熱中");
                simulation.SetReheating(0);
                simulation.SetAllParticleTemperaturesForDebug(WaxThermalModel.InitialWaxTemperature);
                simulation.ReadThermalSummary();
                RequireBlockedOnMat("未固化");
                simulation.SetAllParticleTemperaturesForDebug(WaxThermalModel.AmbientTemperature);
                simulation.ReadThermalSummary();
                demo.cutResult = simulation.CutPattern(WaxCutPattern.Circle, imprintOffset, simulation.GrooveWidth,
                    Array.Empty<Vector3>());
                Require(demo.cutResult != null, "切り出しゲートの検証データがありません。");
                demo.cutView = CutView.Part;
                RequireBlockedOnMat("切り出し表示中");
                demo.cutView = CutView.Original;

                // 完成品（Hand + PaintData）が完成台に置かれているときのみペン塗布が可能。
                var piece = new WaxFinishedPiece
                {
                    PieceId = demo.productState.NextPieceId++,
                    SizeMm = WaxFluidSimulation.StampRadius * 2f,
                    ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 100),
                    ParticleCount = 100,
                    PaintData = WaxPiecePaintData.CreateUnpainted(picker),
                    Location = WaxPieceLocation.Hand,
                };
                demo.productState.FinishedPieces.Add(piece);
                demo.SyncFinishedPieceWorkspace(piece.PieceId);
                Require(demo.CanPaintFinishedPieceOnTray && demo.ActiveFinishedTrayPiece == piece,
                    "203 完成台の完成品に対するペンゲートが開きません。");
                var trayPos = demo.FinishedTrayPieceWorldPosition;
                var trayRay = new Ray(trayPos + new Vector3(0f, 40f, 3.75f), Vector3.down);
                Require(demo.TryPaintFinishedPieceWorldRay(trayRay, trayRay, WaxFreehandPenLayer.DefaultRadius,
                    WaxPenColor.Blue, saveState: false), "203 完成台の完成品にワールドレイで塗れません。");
                Require(piece.HasPaintStrokes, "203 塗布後に完成品が塗りデータを保持していません。");

                // 展示（Displayed）へ移した完成品は完成台で塗れない。
                piece.Location = WaxPieceLocation.Displayed;
                demo.SyncFinishedPieceWorkspace();
                Require(!demo.CanPaintFinishedPieceOnTray, "203 展示中の完成品でペンゲートが開いています。");
                Require(!demo.TryPaintFinishedPieceWorldRay(trayRay, trayRay, WaxFreehandPenLayer.DefaultRadius,
                    WaxPenColor.Gold, saveState: false), "203 展示中の完成品に塗れました。");

                void RequireBlockedOnMat(string phase)
                {
                    Require(!demo.CanPaintFinishedPieceOnTray, $"{phase}に完成台ペンゲートが開きました。");
                    Require(!demo.TryPaintFinishedPieceWorldRay(matRay, matRay, WaxFreehandPenLayer.DefaultRadius,
                        WaxPenColor.Blue, saveState: false), $"{phase}にマット上へペンの色が付きました。");
                }
            }
            finally
            {
                demo.finishedPieceWorkspace?.Dispose();
                demo.finishedPieceWorkspace = null;
                // The enclosing check owns the shared renderer and simulation.
                demo.densityRenderer = null;
                demo.fluid = null;
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
#endif
