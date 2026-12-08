using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Sealingwax.Prototype
{
    // Runtime injection keeps the trial scene and renderer assets unchanged.
    internal sealed class WaxFluidSurfaceRenderer : IDisposable
    {
        private readonly Camera camera;
        private readonly Material material;
        private readonly SurfacePass pass;

        internal bool Enabled { get; set; }
        internal int ParticleCount { get; set; }
        // 仮: 近接確認で調整する初期値。描画パスにだけ渡す。
        internal float Gloss { get; set; } = 0.85f;
        internal float Rim { get; set; } = 0.8f;
        internal float Relief { get; set; } = 1f;
        internal string Error { get; }

        internal WaxFluidSurfaceRenderer(Camera camera, ComputeBuffer positions, ComputeBuffer redUnits)
        {
            this.camera = camera;
            var settings = GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>();
            Shader shader = Resources.Load<Shader>("WaxFluidSurface");
            if (settings == null || settings.enableRenderCompatibilityMode)
            {
                Error = "表面表示には URP Render Graph（Compatibility Mode オフ）が必要です。";
                return;
            }
            if (shader == null || !shader.isSupported
                || !SystemInfo.IsFormatSupported(GraphicsFormat.R32G32_SFloat, GraphicsFormatUsage.Render))
            {
                Error = "表面表示には WaxFluidSurface シェーダーと２成分の浮動小数点レンダーターゲットが必要です。";
                return;
            }

            material = new Material(shader) { enableInstancing = true };
            material.SetColor("_WaxRed", WaxParticleColor.Red);
            material.SetColor("_WaxGold", WaxParticleColor.Gold);
            material.SetFloat("_WaxColorUnitInverse", 1f / WaxParticleColor.Units);
            pass = new SurfacePass(material, positions, redUnits);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        internal void SetParticleBuffers(ComputeBuffer positions, ComputeBuffer redUnits)
            => pass?.SetParticleBuffers(positions, redUnits);

        private void BeginCamera(ScriptableRenderContext context, Camera renderingCamera)
        {
            if (Enabled && renderingCamera == camera && ParticleCount > 0)
            {
                pass.ParticleCount = ParticleCount;
                pass.SetFinish(Gloss, Rim, Relief);
                renderingCamera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            }
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            CoreUtils.Destroy(material);
        }

        private sealed class SurfacePass : ScriptableRenderPass
        {
            private static readonly int DepthTexture = Shader.PropertyToID("_WaxDepthTexture");
            private static readonly int TexelSize = Shader.PropertyToID("_WaxTexelSize");
            private static readonly int BlurStep = Shader.PropertyToID("_WaxBlurStep");
            private static readonly int BlurSigma = Shader.PropertyToID("_WaxBlurSigma");
            private static readonly int ColorBlurStep = Shader.PropertyToID("_WaxColorBlurStep");
            private static readonly int ColorBlurSigma = Shader.PropertyToID("_WaxColorBlurSigma");
            private static readonly int GlossStrength = Shader.PropertyToID("_WaxGloss");
            private static readonly int RimStrength = Shader.PropertyToID("_WaxRim");
            private static readonly int ReliefStrength = Shader.PropertyToID("_WaxRelief");
            private readonly Material material;
            private readonly MaterialPropertyBlock depthProperties = new();
            private readonly MaterialPropertyBlock horizontalProperties = new();
            private readonly MaterialPropertyBlock verticalProperties = new();
            private readonly MaterialPropertyBlock compositeProperties = new();

            internal int ParticleCount { get; set; }

            internal SurfacePass(Material material, ComputeBuffer positions, ComputeBuffer redUnits)
            {
                this.material = material;
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                // All passes share the camera's offscreen projection/UV orientation, even without post FX.
                requiresIntermediateTexture = true;
                SetParticleBuffers(positions, redUnits);
                depthProperties.SetFloat("_VisualRadius", WaxFluidDemo.VisualRadius);
            }

            internal void SetParticleBuffers(ComputeBuffer positions, ComputeBuffer redUnits)
            {
                depthProperties.SetBuffer("_WaxPositions", positions);
                depthProperties.SetBuffer("_WaxRedUnits", redUnits);
            }

            internal void SetFinish(float gloss, float rim, float relief)
            {
                horizontalProperties.SetFloat(RimStrength, rim);
                verticalProperties.SetFloat(RimStrength, rim);
                compositeProperties.SetFloat(GlossStrength, gloss);
                compositeProperties.SetFloat(ReliefStrength, relief);
            }

            private sealed class DepthData
            {
                internal Material Material;
                internal MaterialPropertyBlock Properties;
                internal int Count;
            }

            private sealed class ScreenData
            {
                internal Material Material;
                internal MaterialPropertyBlock Properties;
                internal TextureHandle Source;
                internal int ShaderPass;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var cameraData = frameData.Get<UniversalCameraData>();
                // Full camera resolution, no downsampling: small grooves are the subject of this test.
                var descriptor = new TextureDesc(cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height)
                {
                    name = "Wax raw eye depth",
                    // R = eye depth, G = red fraction; each has its own smoothing footprint.
                    colorFormat = GraphicsFormat.R32G32_SFloat,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    clearBuffer = true,
                    clearColor = Color.clear,
                    msaaSamples = MSAASamples.None
                };
                TextureHandle raw = graph.CreateTexture(descriptor);
                // The two full-screen blur passes write every pixel, including zero for empty pixels.
                descriptor.clearBuffer = false;
                descriptor.name = "Wax horizontal eye depth";
                TextureHandle horizontal = graph.CreateTexture(descriptor);
                descriptor.name = "Wax smoothed eye depth";
                TextureHandle smoothed = graph.CreateTexture(descriptor);
                descriptor.name = "Wax particle Z";
                descriptor.colorFormat = GraphicsFormat.None;
                descriptor.depthBufferBits = DepthBits.Depth32;
                descriptor.clearBuffer = true;
                TextureHandle particleZ = graph.CreateTexture(descriptor);

                using (var builder = graph.AddRasterRenderPass<DepthData>("Wax surface: particle depth", out var data))
                {
                    data.Material = material;
                    data.Properties = depthProperties;
                    data.Count = ParticleCount;
                    builder.SetRenderAttachment(raw, 0, AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(particleZ, AccessFlags.Write);
                    builder.SetRenderFunc(static (DepthData draw, RasterGraphContext context) =>
                    {
                        // Analytic sphere billboards; no CPU readback or per-particle GameObjects.
                        context.cmd.DrawProcedural(Matrix4x4.identity, draw.Material, 0,
                            MeshTopology.Triangles, 6, draw.Count, draw.Properties);
                    });
                }

                Vector4 texels = new(1f / descriptor.width, 1f / descriptor.height, descriptor.width, descriptor.height);
                // 仮置き: 9 taps per axis, support of one visual radius, range sigma of half a spacing.
                // This renderer is for visual inspection, not an assertion that the solver resolves that detail.
                float radiusPixels = Mathf.Clamp(WaxFluidDemo.VisualRadius * Mathf.Abs(cameraData.camera.projectionMatrix.m11)
                    * descriptor.height * 0.5f, 1f, 24f);
                ConfigureBlur(horizontalProperties, texels, new Vector4(texels.x * radiusPixels / 4f, 0f, 0f, 0f));
                ConfigureBlur(verticalProperties, texels, new Vector4(0f, texels.y * radiusPixels / 4f, 0f, 0f));
                AddScreenPass(graph, "Wax surface: bilateral horizontal", raw, horizontal, horizontalProperties, 1);
                AddScreenPass(graph, "Wax surface: bilateral vertical", horizontal, smoothed, verticalProperties, 1);

                compositeProperties.SetVector(TexelSize, texels);
                using (var builder = graph.AddRasterRenderPass<ScreenData>("Wax surface: normals and shade", out var data))
                {
                    data.Material = material;
                    data.Properties = compositeProperties;
                    data.Source = smoothed;
                    data.ShaderPass = 2;
                    builder.UseTexture(smoothed, AccessFlags.Read);
                    // Preserve the scene outside the fluid silhouette and test/write real surface depth.
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                    builder.SetRenderFunc(static (ScreenData draw, RasterGraphContext context) => DrawScreen(draw, context));
                }
            }

            private static void ConfigureBlur(MaterialPropertyBlock properties, Vector4 texels, Vector4 step)
            {
                properties.SetVector(TexelSize, texels);
                properties.SetVector(BlurStep, step);
                properties.SetFloat(BlurSigma, WaxFluidSimulation.Spacing * 0.5f);
                // 仮: 色の範囲は形状の1/4。赤成分の差0.12を境界の目安にして細い筋を残す。
                properties.SetVector(ColorBlurStep, step * 0.25f);
                properties.SetFloat(ColorBlurSigma, 0.12f);
            }

            private void AddScreenPass(RenderGraph graph, string name, TextureHandle source, TextureHandle destination,
                MaterialPropertyBlock properties, int shaderPass)
            {
                using var builder = graph.AddRasterRenderPass<ScreenData>(name, out var data);
                data.Material = material;
                data.Properties = properties;
                data.Source = source;
                data.ShaderPass = shaderPass;
                builder.UseTexture(source, AccessFlags.Read);
                builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                builder.SetRenderFunc(static (ScreenData draw, RasterGraphContext context) => DrawScreen(draw, context));
            }

            private static void DrawScreen(ScreenData data, RasterGraphContext context)
            {
                // Resolve the graph texture only during execution, not while recording the graph.
                data.Properties.SetTexture(DepthTexture, (Texture)data.Source);
                context.cmd.DrawProcedural(Matrix4x4.identity, data.Material, data.ShaderPass,
                    MeshTopology.Triangles, 3, 1, data.Properties);
            }
        }
    }
}
