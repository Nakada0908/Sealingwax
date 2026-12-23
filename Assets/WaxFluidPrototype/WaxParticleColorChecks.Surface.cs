#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 04-2 stamp alignment and surface-filter checks, sharing the 04-1 conservation regression.
    public static partial class WaxParticleColorChecks
    {
        [MenuItem("シーリングワックス/検証/過去の検証/03〜05/04-2 マーブル表面")]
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

        private static void CheckStampOffset(WaxFluidSimulation fluid)
        {
            // 離れた4粒で、左右の外縁と中心の溝がヘッドと一緒に動くことを確認。
            var initial = new[]
            {
                new Vector4(-15f, 8f, 0f, 1f), new Vector4(-6f, 8f, 0f, 1f),
                new Vector4(6f, 8f, 0f, 1f), new Vector4(15f, 8f, 0f, 1f)
            };
            var colors = new[] { WaxParticleColor.RedUnits, WaxParticleColor.GoldUnits, WaxParticleColor.RedUnits, WaxParticleColor.GoldUnits };
            WaxColorTotals expectedColors = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 2) + WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, 2);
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
                CheckTotals(fluid, expectedColors, "押す位置と傾きを変えた後");
            }
        }

        private static void CheckSurfaceFilter()
        {
            Shader shader = Resources.Load<Shader>("WaxFluidSurface");
            Require(shader != null && shader.isSupported && !ShaderUtil.ShaderHasError(shader),
                "表面シェーダーを利用できません。");
            const int size = 64;
            var source = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var horizontal = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var smoothed = new RenderTexture(horizontal.descriptor)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var readback = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            var material = new Material(shader);
            RenderTexture previous = RenderTexture.active;
            try
            {
                Require(horizontal.Create() && smoothed.Create(), "表面検証用の浮動小数点画像を生成できません。");
                Color stripeA = WaxParticleColor.Red;
                Color stripeB = WaxParticleColor.Gold;
                Color uniformMix = Color.Lerp(stripeB, stripeA, 0.4f);
                var pixels = new Vector4[size * size];
                for (int y = 4; y < size - 4; y++)
                for (int x = 4; x < size - 4; x++)
                {
                    // 2画素幅の筋、均一に混ぜた領域、小さな深度の突起。
                    Color c = x >= 44 && x < 56 ? uniformMix : (x / 2 % 2 == 0 ? stripeA : stripeB);
                    float depth = x >= 31 && x <= 32 && y >= 31 && y <= 32 ? 10.2f : 10f;
                    pixels[y * size + x] = new Vector4(depth, c.r, c.g, c.b);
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
                Color pixelA = readback.GetPixel(32, 32);
                Color pixelB = readback.GetPixel(34, 32);
                Vector3 rgbA = new(pixelA.g, pixelA.b, pixelA.a);
                Vector3 rgbB = new(pixelB.g, pixelB.b, pixelB.a);
                Require(Vector3.Distance(rgbA, new Vector3(stripeA.r, stripeA.g, stripeA.b)) < 0.08f
                    && Vector3.Distance(rgbB, new Vector3(stripeB.r, stripeB.g, stripeB.b)) < 0.08f,
                    "表面のぼかしで細い赤・金の筋が消えています。");
                Require(pixelA.r > 10f && pixelA.r < 10.2f, "筋を残す設定で形状の平滑化が失われています。");
                Color mixPixel = readback.GetPixel(48, 32);
                Require(Mathf.Abs(mixPixel.g - uniformMix.r) < 0.0001f
                    && Mathf.Abs(mixPixel.b - uniformMix.g) < 0.0001f
                    && Mathf.Abs(mixPixel.a - uniformMix.b) < 0.0001f,
                    "均一に混ざった色が表面表示で変わっています。");
                Color emptyPixel = readback.GetPixel(0, 32);
                Require(emptyPixel.r == 0f && emptyPixel.g == 0f && emptyPixel.b == 0f && emptyPixel.a == 0f,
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
            properties.SetFloat("_WaxDepthDiscontinuity", WaxFluidSimulation.Spacing * 1.25f);
            properties.SetFloat("_WaxColorDepthSigma", WaxFluidSimulation.Spacing * 0.5f);
            // 表面描画と同じ仮設定で、形状と色のフィルター範囲を分ける。
            properties.SetVector("_WaxColorBlurStep", step * 0.25f);
            properties.SetFloat("_WaxColorBlurSigma", 0.12f);
            commands.SetRenderTarget(destination);
            commands.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3, 1, properties);
        }
    }
}
#endif
