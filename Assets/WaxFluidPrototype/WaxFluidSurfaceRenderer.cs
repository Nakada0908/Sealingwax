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
        internal const int MaxCurvatureIterations = 32;
        internal const float MaxDepthRadiusScale = 2.25f;
        internal const int MaxNormalStepPixels = 6;
        internal const float DefaultAnisotropyStrength = 1f;

        private static readonly int WaxColorUnitInverseId = Shader.PropertyToID("_WaxColorUnitInverse");
        private static readonly int WaxDepthDiscontinuityId = Shader.PropertyToID("_WaxDepthDiscontinuity");
        private static readonly int WaxColorDepthSigmaId = Shader.PropertyToID("_WaxColorDepthSigma");

        private readonly Camera camera;
        private readonly WaxFluidSimulation fluid;
        private readonly Material material;
        private readonly SurfacePass pass;
        private int cutParticleCount;

        internal bool Enabled { get; set; }
        internal WaxSurfaceDetails Details { get; set; }
        // 仮: 近接確認で調整する初期値。描画パスにだけ渡す。
        internal float Gloss { get; set; } = 0.85f;
        internal float Rim { get; set; } = 0.3f;
        internal float Relief { get; set; } = 1f;
        internal int CurvatureIterations { get; set; } = 24;
        internal float DepthRadiusScale { get; set; } = 2f;
        internal int NormalStepPixels { get; set; } = 1;
        internal float AnisotropyStrength { get; set; } = DefaultAnisotropyStrength;
        internal string Error { get; }

        internal WaxFluidSurfaceRenderer(Camera camera, WaxFluidSimulation fluid)
        {
            this.camera = camera;
            this.fluid = fluid;
            var settings = GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>();
            Shader shader = Resources.Load<Shader>("WaxFluidSurface");
            if (settings == null || settings.enableRenderCompatibilityMode)
            {
                Error = "表面表示には URP Render Graph（Compatibility Mode オフ）が必要です。";
                return;
            }
            if (shader == null || !shader.isSupported
                || !SystemInfo.IsFormatSupported(GraphicsFormat.R32G32B32A32_SFloat, GraphicsFormatUsage.Render))
            {
                Error = "表面表示には WaxFluidSurface シェーダーと4成分の浮動小数点レンダーターゲットが必要です。";
                return;
            }

            material = new Material(shader) { enableInstancing = true };
            material.SetFloat(WaxColorUnitInverseId, 1f / WaxParticleColor.Units);
            material.SetFloat(WaxDepthDiscontinuityId, fluid.ParticleSpacing * 1.25f);
            material.SetFloat(WaxColorDepthSigmaId, fluid.ParticleSpacing * 0.5f);
            pass = new SurfacePass(material, fluid);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        internal void SetParticleBuffers(ComputeBuffer positions, ComputeBuffer colorUnits, int cutCount)
        {
            cutParticleCount = cutCount;
            pass?.SetParticleBuffers(positions, colorUnits);
        }

#if UNITY_EDITOR
        internal void EnableDepthCapture() => pass.CaptureDepth = true;
        internal RenderTexture CapturedDepth => pass.CapturedDepth?.rt;
#endif

        private void BeginCamera(ScriptableRenderContext context, Camera renderingCamera)
        {
            int count = cutParticleCount > 0 ? cutParticleCount : fluid.Count;
            if (Enabled && renderingCamera == camera && count > 0)
            {
                // Cut display copies have their own indexing. The demo's live views are orthographic.
                float anisotropy = cutParticleCount == 0 && renderingCamera.orthographic
                    ? Mathf.Clamp01(AnisotropyStrength) : 0f;
                if (anisotropy > 0f) fluid.UpdateSurfaceAnisotropy();
                pass.ParticleCount = count;
                pass.SetDetails(cutParticleCount > 0 ? default : Details);
                pass.SetFinish(Gloss, Rim, Relief);
                pass.SetSmoothing(CurvatureIterations, DepthRadiusScale, NormalStepPixels, anisotropy);
                renderingCamera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            }
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
#if UNITY_EDITOR
            pass?.CapturedDepth?.Release();
#endif
            CoreUtils.Destroy(material);
        }

        private sealed class SurfacePass : ScriptableRenderPass
        {
            private const int ParticleDepthPass = 0;
            private const int BilateralPass = 1;
            private const int CompositePass = 2;
            private const int DownsamplePass = 3;
            private const int CurvaturePass = 4;

            private static readonly int DepthTexture = Shader.PropertyToID("_WaxDepthTexture");
            private static readonly int RawDepthTexture = Shader.PropertyToID("_WaxRawDepthTexture");
            private static readonly int NormalDepthTexture = Shader.PropertyToID("_WaxNormalDepthTexture");
            private static readonly int TexelSize = Shader.PropertyToID("_WaxTexelSize");
            private static readonly int FlowTexelSize = Shader.PropertyToID("_WaxFlowTexelSize");
            private static readonly int FlowStep = Shader.PropertyToID("_WaxFlowStep");
            private static readonly int DepthRadius = Shader.PropertyToID("_WaxDepthRadius");
            private static readonly int Anisotropy = Shader.PropertyToID("_WaxAnisotropyStrength");
            private static readonly int NormalStencilStep = Shader.PropertyToID("_WaxNormalStep");
            private static readonly int BlurStep = Shader.PropertyToID("_WaxBlurStep");
            private static readonly int BlurSigma = Shader.PropertyToID("_WaxBlurSigma");
            private static readonly int ColorBlurStep = Shader.PropertyToID("_WaxColorBlurStep");
            private static readonly int ColorBlurSigma = Shader.PropertyToID("_WaxColorBlurSigma");
            private static readonly int GlossStrength = Shader.PropertyToID("_WaxGloss");
            private static readonly int RimStrength = Shader.PropertyToID("_WaxRim");
            private static readonly int WaxSurfaceAnisotropyId = Shader.PropertyToID("_WaxSurfaceAnisotropy");
            private static readonly int VisualRadiusId = Shader.PropertyToID("_VisualRadius");
            private static readonly int WaxPositionsId = Shader.PropertyToID("_WaxPositions");
            private static readonly int WaxColorUnitsId = Shader.PropertyToID("_WaxColorUnits");
            private static readonly int ReliefStrength = Shader.PropertyToID("_WaxRelief");
            private readonly Material material;
            private readonly MaterialPropertyBlock depthProperties = new();
            private readonly MaterialPropertyBlock horizontalProperties = new();
            private readonly MaterialPropertyBlock verticalProperties = new();
            private readonly MaterialPropertyBlock flowProperties = new();
            private readonly MaterialPropertyBlock wideFlowProperties = new();
            private readonly MaterialPropertyBlock compositeProperties = new();
            private int curvatureIterations;

            internal int ParticleCount { get; set; }
#if UNITY_EDITOR
            internal bool CaptureDepth { get; set; }
            internal RTHandle CapturedDepth;
#endif

            private readonly float particleSpacing;
            private readonly float visualRadius;

            internal SurfacePass(Material material, WaxFluidSimulation fluid)
            {
                this.material = material;
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                // All passes share the camera's offscreen projection/UV orientation, even without post FX.
                requiresIntermediateTexture = true;
                SetParticleBuffers(fluid.Positions, fluid.ColorUnits);
                depthProperties.SetBuffer(WaxSurfaceAnisotropyId, fluid.SurfaceAnisotropy);
                particleSpacing = fluid.ParticleSpacing;
                visualRadius = WaxFluidDemo.VisualRadius * particleSpacing / WaxFluidSimulation.Spacing;
                depthProperties.SetFloat(VisualRadiusId, visualRadius);
            }

            internal void SetParticleBuffers(ComputeBuffer positions, ComputeBuffer colorUnits)
            {
                depthProperties.SetBuffer(WaxPositionsId, positions);
                depthProperties.SetBuffer(WaxColorUnitsId, colorUnits);
            }

            internal void SetDetails(WaxSurfaceDetails details) => details.ApplyTo(compositeProperties);

            internal void SetFinish(float gloss, float rim, float relief)
            {
                horizontalProperties.SetFloat(RimStrength, rim);
                verticalProperties.SetFloat(RimStrength, rim);
                compositeProperties.SetFloat(GlossStrength, gloss);
                compositeProperties.SetFloat(ReliefStrength, relief);
            }

            internal void SetSmoothing(int iterations, float depthRadiusScale, int normalStep, float anisotropy)
            {
                curvatureIterations = Mathf.Clamp(iterations, 0, MaxCurvatureIterations);
                float radius = visualRadius * Mathf.Clamp(depthRadiusScale, 1f, MaxDepthRadiusScale);
                depthProperties.SetFloat(DepthRadius, radius);
                depthProperties.SetFloat(Anisotropy, anisotropy);
                compositeProperties.SetFloat(NormalStencilStep, Mathf.Clamp(normalStep, 1, MaxNormalStepPixels));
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
                internal TextureHandle NormalSource;
                internal TextureHandle RawSource;
                internal int ShaderPass;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var cameraData = frameData.Get<UniversalCameraData>();
                // Keep coverage, scene depth and wax color at the camera resolution.
                var descriptor = new TextureDesc(cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height)
                {
                    name = "Wax raw eye depth",
                    // R = eye depth, GBA = linear RGB color; each has its own smoothing footprint.
                    colorFormat = GraphicsFormat.R32G32B32A32_SFloat,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    clearBuffer = true,
                    clearColor = Color.clear,
                    msaaSamples = MSAASamples.None
                };
                TextureHandle raw = graph.CreateTexture(descriptor);
                // The full-screen passes write every pixel, including zero for empty pixels.
                descriptor.clearBuffer = false;
                descriptor.name = "Wax horizontal eye depth";
                TextureHandle horizontal = graph.CreateTexture(descriptor);
                descriptor.name = "Wax smoothed eye depth";
                TextureHandle smoothed;
#if UNITY_EDITOR
                if (CaptureDepth)
                {
                    RenderingUtils.ReAllocateHandleIfNeeded(ref CapturedDepth, descriptor, "Wax imprint eye depth");
                    smoothed = graph.ImportTexture(CapturedDepth);
                }
                else
#endif
                {
                    smoothed = graph.CreateTexture(descriptor);
                }
                TextureDesc flowDescriptor = descriptor;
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
                        // Analytic particle billboards; no CPU readback or per-particle GameObjects.
                        context.cmd.DrawProcedural(Matrix4x4.identity, draw.Material, ParticleDepthPass,
                            MeshTopology.Triangles, 6, draw.Count, draw.Properties);
                    });
                }

                Vector4 texels = new(1f / descriptor.width, 1f / descriptor.height, descriptor.width, descriptor.height);
                float pixelsPerUnit = Mathf.Abs(cameraData.camera.projectionMatrix.m11) * descriptor.height * 0.5f;
                // Span neighboring caps with the shape filter and keep the local color footprint.
                float shapeSupport = Mathf.Max(1f, 1.5f * particleSpacing * pixelsPerUnit);
                float colorSupport = Mathf.Clamp(visualRadius * pixelsPerUnit, 1f, 24f) * 0.25f;
                ConfigureBlur(horizontalProperties, new Vector4(texels.x, 0f, 0f, 0f), shapeSupport, colorSupport);
                ConfigureBlur(verticalProperties, new Vector4(0f, texels.y, 0f, 0f), shapeSupport, colorSupport);
                AddScreenPass(graph, "Wax surface: bilateral horizontal", raw, horizontal, horizontalProperties, BilateralPass);
                AddScreenPass(graph, "Wax surface: bilateral vertical", horizontal, smoothed, verticalProperties, BilateralPass);

                compositeProperties.SetVector(TexelSize, texels);
                TextureHandle normalDepth = smoothed;
                if (curvatureIterations > 0)
                {
                    normalDepth = AddCurvatureFlow(graph, flowDescriptor, smoothed, texels, pixelsPerUnit);
                }
                else
                {
                    compositeProperties.SetVector(FlowTexelSize, Vector4.zero);
                }
                using (var builder = graph.AddRasterRenderPass<ScreenData>("Wax surface: normals and shade", out var data))
                {
                    data.Material = material;
                    data.Properties = compositeProperties;
                    data.Source = smoothed;
                    data.NormalSource = normalDepth;
                    data.RawSource = raw;
                    data.ShaderPass = CompositePass;
                    builder.UseTexture(smoothed, AccessFlags.Read);
                    builder.UseTexture(raw, AccessFlags.Read);
                    if (curvatureIterations > 0)
                        builder.UseTexture(normalDepth, AccessFlags.Read);
                    // Preserve the scene outside the fluid silhouette and test/write real surface depth.
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
                    builder.SetRenderFunc(static (ScreenData draw, RasterGraphContext context) => DrawScreen(draw, context));
                }
            }

            private TextureHandle AddCurvatureFlow(RenderGraph graph, TextureDesc descriptor, TextureHandle smoothed,
                Vector4 fullTexels, float pixelsPerUnit)
            {
                // Two half-resolution targets, each storing eye depth and a valid-depth mask.
                descriptor.width = (descriptor.width + 1) / 2;
                descriptor.height = (descriptor.height + 1) / 2;
                descriptor.name = "Wax curvature depth A";
                TextureHandle current = graph.CreateTexture(descriptor);
                descriptor.name = "Wax curvature depth B";
                TextureHandle next = graph.CreateTexture(descriptor);
                Vector4 flowTexels = new(1f / descriptor.width, 1f / descriptor.height, descriptor.width, descriptor.height);
                flowProperties.SetVector(TexelSize, fullTexels);
                flowProperties.SetVector(FlowTexelSize, flowTexels);
                // Use a wider stencil close up, then connect the half-resolution pixel grids
                // with adjacent taps in the final iterations.
                Vector4 adjacentStep = new(2f * fullTexels.x, 2f * fullTexels.y, flowTexels.x, flowTexels.y);
                flowProperties.SetVector(FlowStep, adjacentStep);
                int stride = Mathf.Clamp(Mathf.RoundToInt(0.15f * pixelsPerUnit / 2f), 1, 2);
                wideFlowProperties.SetVector(FlowStep, stride * adjacentStep);
                compositeProperties.SetVector(FlowTexelSize, flowTexels);

                AddScreenPass(graph, "Wax surface: curvature downsample", smoothed, current, flowProperties, DownsamplePass);
                for (int iteration = 0; iteration < curvatureIterations; iteration++)
                {
                    var properties = iteration < curvatureIterations - 2 ? wideFlowProperties : flowProperties;
                    AddScreenPass(graph, "Wax surface: curvature flow", current, next, properties, CurvaturePass);
                    (current, next) = (next, current);
                }
                return current;
            }

            private void ConfigureBlur(MaterialPropertyBlock properties, Vector4 axis, float shapeSupport,
                float colorSupport)
            {
                properties.SetVector(BlurStep, axis * (shapeSupport / 4f));
                properties.SetFloat(BlurSigma, particleSpacing * 0.8f);
                // 赤成分の差0.12を境界の目安にして細い筋を残す。
                properties.SetVector(ColorBlurStep, axis * (colorSupport / 4f));
                properties.SetFloat(ColorBlurSigma, 0.12f);
            }

            private void AddScreenPass(RenderGraph graph, string name, TextureHandle source, TextureHandle destination,
                MaterialPropertyBlock properties, int shaderPass)
            {
                using var builder = graph.AddRasterRenderPass<ScreenData>(name, out var data);
                data.Material = material;
                data.Properties = properties;
                data.Source = source;
                data.NormalSource = default;
                data.ShaderPass = shaderPass;
                builder.UseTexture(source, AccessFlags.Read);
                builder.SetRenderAttachment(destination, 0, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (ScreenData draw, RasterGraphContext context) => DrawScreen(draw, context));
            }

            private static void DrawScreen(ScreenData data, RasterGraphContext context)
            {
                // Resolve the graph texture only during execution, not while recording the graph.
                data.Properties.SetTexture(DepthTexture, (Texture)data.Source);
                if (data.RawSource.IsValid())
                    data.Properties.SetTexture(RawDepthTexture, (Texture)data.RawSource);
                if (data.NormalSource.IsValid())
                    data.Properties.SetTexture(NormalDepthTexture, (Texture)data.NormalSource);
                context.cmd.DrawProcedural(Matrix4x4.identity, data.Material, data.ShaderPass,
                    MeshTopology.Triangles, 3, 1, data.Properties);
            }
        }
    }
}
