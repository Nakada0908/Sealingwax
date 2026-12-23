#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static partial class WaxParticleColorChecks
    {
        private const int CloseupFixtureWidth = 11;

        [MenuItem("シーリングワックス/検証/過去の検証/06〜08/08-1 近接表示を仕上げる")]
        public static void RunCloseup()
        {
            RunMarbleSurface(); // 既存の質量・赤と金の総量・細い筋・押印位置の検証も実行する。
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            fluid.ResetMelting();

            const int width = CloseupFixtureWidth;
            const int rows = 9;
            var particles = new Vector4[width * rows];
            var colors = new Vector3Int[particles.Length];
            WaxColorTotals expectedColor = WaxColorTotals.Zero;
            const float pitch = WaxFluidSimulation.Spacing * (0.85f / WaxFluidSimulation.PreviousSpacing);
            for (int z = 0; z < rows; z++)
            for (int x = 0; x < width; x++)
            {
                int index = z * width + x;
                // 仮の制御配置。中央に高い一列を置き、左右を赤と金に分ける。
                particles[index] = new Vector4((x - 5) * pitch, z == 4 ? 3.55f : 3f, (z - 4) * pitch, 0f);
                colors[index] = x < 5 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;
                expectedColor += colors[index];
            }
            Require(fluid.TryAppendParticles(particles, particles.Length, colors), "近接描画の検証粒子を生成できません。");

            int host = 2 * width + 3;
            Vector3 bubbleCenter = (Vector3)particles[host] + Vector3.right * 0.22f;
            const float radius = 0.32f; // 仮の検証用気泡。
            fluid.Bubbles.SetData(new[] { new WaxBubble
            {
                PositionRadius = new Vector4(bubbleCenter.x, bubbleCenter.y, bubbleCenter.z, radius),
                OffsetHost = new Vector4(0.22f, 0f, 0f, host),
                State = new Vector4(2f, 1f, 0f, 1f)
            } }, 0, 0, 1);

            CheckCloseupViews(fluid, particles, bubbleCenter, radius);

            Require(fluid.Count == particles.Length, "近接描画で質量が変わりました。");
            CheckTotals(fluid, expectedColor, "近接描画の後");
            SameAll(particles, Positions(fluid), "近接描画で粒子位置が変わりました。");
            Vector3Int[] renderedColors = ReadColors(fluid);
            for (int i = 0; i < colors.Length; i++)
                Require(colors[i] == renderedColors[i], "近接描画で粒子ごとの色が変わりました。");
            fluid.ReadBubbles();
            Same(new Vector4(bubbleCenter.x, bubbleCenter.y, bubbleCenter.z, radius),
                fluid.BubbleSamples[0].PositionRadius, "近接描画で気泡の位置または半径が変わりました。");
            Debug.Log("08-1 近接表示の検証に合格しました。真上と斜めで二色の描画位置、段差の陰影、気泡の描画中心と半径、質量と色の保存を確認しました。艶と縁の見え方は試験画面で確認してください。");
        }

        private static void CheckCloseupViews(WaxFluidSimulation fluid, Vector4[] particles,
            Vector3 bubbleCenter, float radius)
        {
            const int size = 256;
            var cameraObject = new GameObject("08-1 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(size, size, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            Material bubbleMaterial = null;
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 6f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 50f;
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.allowHDR = false;
                camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.GetUniversalAdditionalCameraData();

                using var surface = new WaxFluidSurfaceRenderer(camera, fluid) { Enabled = true, Gloss = 0f };
                Require(surface.Error == null, surface.Error);
                Shader bubbleShader = Resources.Load<Shader>("WaxBubbles");
                Require(bubbleShader != null && bubbleShader.isSupported && !ShaderUtil.ShaderHasError(bubbleShader),
                    "気泡の透視シェーダーを利用できません。");
                bubbleMaterial = new Material(bubbleShader);
                var bubbleProperties = new MaterialPropertyBlock();
                bubbleProperties.SetBuffer("_Bubbles", fluid.Bubbles);
                bubbleProperties.SetInt("_SelectedBubble", -1);
                bubbleProperties.SetInt("_WaxCloseView", 1);

                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "URP の検証用カメラを描画できません。");
                int previousBubbleX = -1;
                foreach (bool oblique in new[] { false, true })
                {
                    Quaternion rotation = Quaternion.Euler(oblique ? 62f : 90f, oblique ? -22f : 0f, 0f);
                    Vector3 focus = bubbleCenter + rotation * Vector3.right * (oblique ? 0.8f : -0.8f);
                    camera.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * 20f, rotation);

                    const int width = CloseupFixtureWidth;
                    Vector2Int red = CloseupPixel(camera, particles[2 * width + 2], size);
                    Vector2Int gold = CloseupPixel(camera, particles[2 * width + 8], size);
                    Vector3 shoulder = Vector3.Lerp(particles[4 * width + 3], particles[5 * width + 3], 0.45f);
                    Vector2Int relief = CloseupPixel(camera, shoulder + Vector3.up * 0.5f, size);

                    surface.Relief = 0f;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    ReadCloseupImage(target, pixels);
                    Color redPixel = pixels.GetPixel(red.x, red.y);
                    Color goldPixel = pixels.GetPixel(gold.x, gold.y);
                    Require(redPixel.r > 0.2f && redPixel.g < redPixel.r * 0.5f
                        && goldPixel.g > goldPixel.r * 0.55f && goldPixel.r > 0.2f,
                        "カメラを動かすと赤と金の表示が粒子の投影位置からずれます。");
                    Color[] flat = pixels.GetPixels();

                    surface.Relief = 1f;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    ReadCloseupImage(target, pixels);
                    float minDifference = 0f;
                    float maxDifference = 0f;
                    for (int y = relief.y - 4; y <= relief.y + 4; y++)
                    for (int x = relief.x - 4; x <= relief.x + 4; x++)
                    {
                        float before = flat[y * size + x].r;
                        if (before > 0.2f)
                        {
                            float difference = pixels.GetPixel(x, y).r - before;
                            minDifference = Mathf.Min(minDifference, difference);
                            maxDifference = Mathf.Max(maxDifference, difference);
                        }
                    }
                    Require(maxDifference - minDifference > 0.06f, "粒子の段差の投影位置で陰影を検出できません。");

                    // 同じカメラ姿勢で実際の透視シェーダーを単独描画し、気泡の輪郭を測る。
                    using (var commands = new CommandBuffer())
                    {
                        commands.SetRenderTarget(target);
                        commands.SetViewport(new Rect(0, 0, size, size));
                        commands.ClearRenderTarget(true, true, Color.black);
                        commands.SetViewProjectionMatrices(camera.worldToCameraMatrix,
                            GL.GetGPUProjectionMatrix(camera.projectionMatrix, true));
                        commands.DrawProcedural(Matrix4x4.identity, bubbleMaterial, 0, MeshTopology.Triangles,
                            6, 1, bubbleProperties);
                        Graphics.ExecuteCommandBuffer(commands);
                    }
                    ReadCloseupImage(target, pixels);
                    int left = size, right = -1, bottom = size, top = -1;
                    for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        if (pixels.GetPixel(x, y).r < 0.4f) continue;
                        left = Mathf.Min(left, x);
                        right = Mathf.Max(right, x);
                        bottom = Mathf.Min(bottom, y);
                        top = Mathf.Max(top, y);
                    }
                    Vector2Int expected = CloseupPixel(camera, bubbleCenter, size);
                    float diameter = radius * size / camera.orthographicSize;
                    Require(left <= right && bottom <= top
                        && Mathf.Abs((left + right) * 0.5f - expected.x) <= 2f
                        && Mathf.Abs((bottom + top) * 0.5f - expected.y) <= 2f
                        && Mathf.Abs(right - left + 1 - diameter) <= 3f
                        && Mathf.Abs(top - bottom + 1 - diameter) <= 3f,
                        "気泡の透視描画が記録した位置または半径と一致しません。");
                    Require(previousBubbleX != left + right, "カメラを動かしても気泡の描画位置が変わりません。");
                    previousBubbleX = left + right;
                }
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(bubbleMaterial);
            }
        }

        private static Vector2Int CloseupPixel(Camera camera, Vector3 world, int size)
        {
            Vector3 viewport = camera.WorldToViewportPoint(world);
            return new Vector2Int(Mathf.FloorToInt(viewport.x * size), Mathf.FloorToInt(viewport.y * size));
        }

        private static void ReadCloseupImage(RenderTexture target, Texture2D pixels)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            RenderTexture.active = previous;
        }
    }
}
#endif
