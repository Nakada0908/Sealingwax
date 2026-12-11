using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Sealingwax.Prototype
{
    internal enum WaxPowderColor { Ivory, Gold, Blue }

    internal readonly struct WaxPowderCoating
    {
        internal const float MinRadius = 2f;
        internal const float MaxRadius = 20f;
        internal const float DefaultRadius = 8f;
        private const float EdgeWidth = 0.65f; // mm, feathered inside the selected radius.

        internal readonly WaxPowderColor Color;
        internal readonly Vector2 Center;
        internal readonly float Radius;

        internal WaxPowderCoating(WaxPowderColor color, Vector2 center, float radius)
        {
            Color = color;
            Center = center;
            Radius = Mathf.Clamp(radius, MinRadius, MaxRadius);
        }

        internal Vector4 Brush
        {
            get
            {
                float inner = Radius - EdgeWidth;
                return new Vector4(Center.x, Center.y, inner * inner, Radius * Radius);
            }
        }

        internal Vector4 Tint => Color switch
        {
            WaxPowderColor.Gold => new Vector4(0.87f, 0.58f, 0.20f, 0f),
            WaxPowderColor.Blue => new Vector4(0.21f, 0.52f, 0.84f, 0f),
            _ => new Vector4(0.87f, 0.81f, 0.68f, 0f)
        };
    }

    internal enum WaxPenColor { Gold, Ivory, Blue }
    internal enum WaxPenPattern { StraightGroove }

    internal readonly struct WaxPenCoating
    {
        internal const float MinHeightTolerance = 0.10f; // mm below the raised top
        internal const float MaxHeightTolerance = 0.50f;
        internal const float DefaultHeightTolerance = 0.40f;

        internal readonly WaxPenColor Color;
        internal readonly WaxPenPattern Pattern;
        internal readonly float Offset;
        internal readonly float Tilt;
        internal readonly float Width;
        internal readonly float MinimumHeight;

        private WaxPenCoating(WaxPenColor color, WaxPenPattern pattern, float offset, float tilt, float width, float minimumHeight)
        {
            Color = color;
            Pattern = pattern;
            Offset = offset;
            Tilt = tilt;
            Width = width;
            MinimumHeight = minimumHeight;
        }

        internal static WaxPenCoating ReadImprint(WaxFluidSimulation fluid, WaxPenColor color, WaxPenPattern pattern,
            float offset, float tilt, float stampHeight, float heightTolerance)
        {
            var profile = WaxImprintProfile.Read(fluid, offset, tilt);
            // The default density crossing is near the outer particle centers. If the ridge
            // is too incomplete to measure, keep the pen at the designed top of the imprint.
            float top = profile.RaisedTop ?? (stampHeight + WaxFluidSimulation.GrooveDepth - WaxFluidSimulation.ParticleRadius);
            float minimumHeight = top - Mathf.Clamp(heightTolerance, MinHeightTolerance, MaxHeightTolerance);
            return new WaxPenCoating(color, pattern, offset, tilt, fluid.GrooveWidth, minimumHeight);
        }

        internal Vector4 Trace => new(Offset, Mathf.Tan(Tilt), MinimumHeight, Width * 0.5f);

        internal Vector4 Tint
        {
            get
            {
                if (Pattern != WaxPenPattern.StraightGroove) return Vector4.zero;
                const float radiusSquared = WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius;
                return Color switch
                {
                    WaxPenColor.Ivory => new Vector4(0.94f, 0.89f, 0.76f, radiusSquared),
                    WaxPenColor.Blue => new Vector4(0.14f, 0.46f, 0.92f, radiusSquared),
                    _ => new Vector4(0.98f, 0.68f, 0.24f, radiusSquared)
                };
            }
        }
    }

    internal sealed class WaxDensityFieldRenderer : IDisposable
    {
        internal const float MinThreshold = 0.2f;
        internal const float MaxThreshold = 0.8f;
        internal const int MinSteps = 32;
        internal const int MaxSteps = 128;
        internal const float MinBlurRadius = WaxFluidSimulation.Spacing * 0.5f;
        internal const float MaxBlurRadius = WaxFluidSimulation.Spacing * 2f;
        internal const float DefaultBlurRadius = WaxFluidSimulation.Spacing * 1.5f;
        internal const float DefaultBlurStrength = 1f;
        internal const float DefaultColorSmoothing = 1f;
        internal const float DefaultColorCutoff = 1f;
        internal const float ColorFilterOffset = WaxFluidSimulation.Spacing * 1.5f;
        internal const float DefaultEdgePreservationStrength = 0.25f;
        internal const float MinRimWidth = WaxFluidSimulation.Spacing;
        internal const float MaxRimWidth = WaxFluidSimulation.Spacing * 4f;
        internal const float DefaultRimWidth = WaxFluidSimulation.Spacing * 2f;
        internal const float DefaultRimStrength = 1f;

        private const GraphicsFormat VolumeFormat = GraphicsFormat.R16G16B16A16_SFloat;
        private readonly Camera camera;
        private readonly WaxFluidSimulation fluid;
        private readonly Material material;
        private readonly DensityPass pass;
        private int cutParticleCount;
        private ComputeBuffer cutGlitterUnits;
        private Vector4 spoonFloor;

        internal bool Enabled { get; set; }
        // Half the density of a regular interior lattice puts the iso-surface near the outer particle layer.
        internal float DensityThreshold { get; set; } = 0.5f;
        // 64 steps cover 12 mm at half-voxel spacing, including typical oblique views of the thin imprint.
        internal int RaymarchSteps { get; set; } = 64;
        internal float BlurRadius { get; set; } = DefaultBlurRadius;
        internal float BlurStrength { get; set; } = DefaultBlurStrength;
        internal float ColorSmoothing { get; set; } = DefaultColorSmoothing;
        internal float ColorCutoff { get; set; } = DefaultColorCutoff;
        internal float GlitterBrightness { get; set; } = WaxGlitter.DefaultBrightness;
        internal float GlitterTransmissionDepth { get; set; } = WaxGlitter.DefaultTransmissionDepth;
        internal float GlitterAuroraShift { get; set; } = WaxGlitter.DefaultAuroraShift;
        internal WaxPowderCoating? Powder { get; set; }
        internal WaxPenCoating? Pen { get; set; }
        internal bool UseEdgePreservingBlur { get; set; } = true;
        internal float EdgePreservationStrength { get; set; } = DefaultEdgePreservationStrength;
        internal bool UseRimRounding { get; set; } = true;
        internal float RimWidth { get; set; } = DefaultRimWidth;
        internal float RimStrength { get; set; } = DefaultRimStrength;
        internal string Error { get; }

        internal WaxDensityFieldRenderer(Camera camera, WaxFluidSimulation fluid)
        {
            this.camera = camera;
            this.fluid = fluid;
            var settings = GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>();
            if (settings == null || settings.enableRenderCompatibilityMode)
            {
                Error = "レイマーチ表示には URP Render Graph（Compatibility Mode オフ）が必要です。";
                return;
            }

            var compute = Resources.Load<ComputeShader>("WaxDensityField");
            var shader = Resources.Load<Shader>("WaxDensityRaymarch");
            if (compute == null || shader == null || !shader.isSupported || !SystemInfo.supportsComputeShaders
                || !SystemInfo.supports3DRenderTextures
                || !SystemInfo.IsFormatSupported(GraphicsFormat.R32_UInt, GraphicsFormatUsage.LoadStore)
                || !SystemInfo.IsFormatSupported(VolumeFormat, GraphicsFormatUsage.LoadStore)
                || !SystemInfo.IsFormatSupported(VolumeFormat, GraphicsFormatUsage.Linear))
            {
                Error = "レイマーチ表示には密度場シェーダーと 3D テクスチャの Compute Shader 書き込みが必要です。";
                return;
            }

            material = new Material(shader);
            material.SetColor("_WaxRed", WaxParticleColor.Red);
            material.SetColor("_WaxGold", WaxParticleColor.Gold);
            pass = new DensityPass(compute, material, fluid.Positions, fluid.RedUnits);
            SetFinish(0.85f, 0.3f, 1f);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        internal void SetParticleBuffers(ComputeBuffer positions, ComputeBuffer redUnits, int cutCount,
            ComputeBuffer glitterUnits = null)
        {
            cutParticleCount = cutCount;
            cutGlitterUnits = glitterUnits;
            pass?.SetParticleBuffers(positions, redUnits);
        }

        internal void SetFinish(float gloss, float rim, float relief)
        {
            if (material == null) return;
            material.SetFloat("_WaxGloss", gloss);
            material.SetFloat("_WaxRim", rim);
            material.SetFloat("_WaxRelief", relief);
        }

        internal void SetLevelSpoon(Vector3 floor, float strength)
        {
            spoonFloor = new Vector4(floor.x, floor.y, floor.z, Mathf.Clamp01(strength));
        }

#if UNITY_EDITOR
        internal void EnableDepthCapture() => pass.CaptureDepth = true;
        internal RenderTexture CapturedDepth => pass?.CapturedDepth?.rt;
#endif

        private void BeginCamera(ScriptableRenderContext context, Camera renderingCamera)
        {
            if (!Enabled || renderingCamera != camera || !renderingCamera.orthographic) return;
            int count = cutParticleCount > 0 ? cutParticleCount : fluid.Count;
            if (count == 0) return;

            pass.ParticleCount = count;
            pass.ColorSmoothing = Mathf.Clamp01(ColorSmoothing);
            pass.ColorCutoff = Mathf.Clamp01(ColorCutoff);
            ComputeBuffer liveGlitter = fluid.HasGlitter ? fluid.GlitterUnits : null;
            pass.SetGlitter(cutParticleCount > 0 ? cutGlitterUnits : liveGlitter, GlitterBrightness,
                GlitterTransmissionDepth, GlitterAuroraShift);
            pass.SetPowder(cutParticleCount > 0 ? null : Powder);
            pass.SetPen(cutParticleCount > 0 ? null : Pen);
            pass.SpoonFloor = spoonFloor;
            pass.SetRaymarchSettings(DensityThreshold, RaymarchSteps, BlurRadius, BlurStrength,
                UseEdgePreservingBlur, EdgePreservationStrength, RimWidth, UseRimRounding ? RimStrength : 0f);
            renderingCamera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
#if UNITY_EDITOR
            pass?.CapturedDepth?.Release();
#endif
            CoreUtils.Destroy(material);
        }

        private sealed class DensityPass : ScriptableRenderPass
        {
            private const int VolumeWidth = 128;
            private const int VolumeHeight = 96;
            private const int VolumeDepth = 128;
            private const float VoxelSize = WaxFluidSimulation.Spacing * 0.5f;
            // Keep the 2.7 mm splat support diameter below the 3 mm groove width.
            private const float SplatRadius = WaxFluidSimulation.Spacing * 1.8f;
            private const float MinRangeSigma = 0.125f; // In normalized density units, at full edge strength.
            private const float SpoonMeniscusWidth = 0.65f; // mm
            private static readonly Vector4 SpoonShape = new(WaxFluidSimulation.SpoonCurvature,
                WaxFluidSimulation.Spacing * WaxFluidSimulation.Spacing * WaxFluidSimulation.Spacing,
                SpoonMeniscusWidth, 1f / WaxBeadMelting.MaximumParticles);
            private static readonly float InverseRestDensity = 1f / CalculateRestDensity();

            private readonly ComputeShader compute;
            private readonly Material material;
            private readonly MaterialPropertyBlock properties = new();
            private readonly int boundsKernel;
            private readonly int clearKernel;
            private readonly int splatKernel;
            private readonly int normalizeKernel;
            private readonly int clearGlitterKernel;
            private readonly int splatGlitterKernel;
            private readonly int normalizeGlitterKernel;
            private readonly int footprintKernel;
            private readonly int rimMaskKernel;
            private readonly int blurKernel;
            private readonly int bilateralBlurKernel;
            private readonly int rimBlurKernel;
            private ComputeBuffer positions;
            private ComputeBuffer redUnits;
            private ComputeBuffer glitterUnits;
            private int activeBlurKernel;
            private float blurRadius;
            private float blurStrength;
            private float blurRangeScale;
            private float footprintThreshold;
            private float rimWidth;
            private float rimStrength;
            private float densityThreshold;

            internal int ParticleCount { get; set; }
            internal float ColorSmoothing { get; set; }
            internal float ColorCutoff { get; set; }
            internal Vector4 SpoonFloor { get; set; }
#if UNITY_EDITOR
            internal bool CaptureDepth { get; set; }
            internal RTHandle CapturedDepth;
#endif

            internal DensityPass(ComputeShader compute, Material material, ComputeBuffer positions, ComputeBuffer redUnits)
            {
                this.compute = compute;
                this.material = material;
                SetParticleBuffers(positions, redUnits);
                boundsKernel = compute.FindKernel("FindBounds");
                clearKernel = compute.FindKernel("ClearVolume");
                splatKernel = compute.FindKernel("SplatParticles");
                normalizeKernel = compute.FindKernel("NormalizeVolume");
                clearGlitterKernel = compute.FindKernel("ClearGlitterVolume");
                splatGlitterKernel = compute.FindKernel("SplatGlitterParticles");
                normalizeGlitterKernel = compute.FindKernel("NormalizeGlitterVolume");
                footprintKernel = compute.FindKernel("ProjectFootprint");
                rimMaskKernel = compute.FindKernel("BuildRimMask");
                blurKernel = compute.FindKernel("BlurVolume");
                bilateralBlurKernel = compute.FindKernel("BlurVolumeBilateral");
                rimBlurKernel = compute.FindKernel("BlurVolumeBilateralRim");
                properties.SetVector("_InverseVolumeSize", new Vector4(1f / VolumeWidth, 1f / VolumeHeight, 1f / VolumeDepth, 0f));
                properties.SetFloat("_GlitterReferenceInverse", 1f / WaxGlitter.ReferenceConcentration);
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                requiresIntermediateTexture = true;
            }

            internal void SetParticleBuffers(ComputeBuffer particlePositions, ComputeBuffer particleRedUnits)
            {
                positions = particlePositions;
                redUnits = particleRedUnits;
            }

            internal void SetGlitter(ComputeBuffer units, float strength, float transmissionDepth, float auroraShift)
            {
                strength = Mathf.Clamp01(strength);
                glitterUnits = strength > 0f ? units : null;
                properties.SetFloat("_GlitterBrightness", glitterUnits != null ? strength : 0f);
                properties.SetFloat("_GlitterTransmissionDepth", Mathf.Clamp(transmissionDepth, 0f, WaxGlitter.MaxTransmissionDepth));
                properties.SetFloat("_GlitterAuroraShift", Mathf.Clamp01(auroraShift));
            }

            internal void SetPowder(WaxPowderCoating? powder)
            {
                properties.SetVector("_PowderBrush", powder?.Brush ?? Vector4.zero);
                properties.SetVector("_PowderTint", powder?.Tint ?? Vector4.zero);
            }

            internal void SetPen(WaxPenCoating? pen)
            {
                properties.SetVector("_PenTrace", pen?.Trace ?? Vector4.zero);
                properties.SetVector("_PenTint", pen?.Tint ?? Vector4.zero);
            }

            internal void SetRaymarchSettings(float threshold, int steps, float radius, float strength,
                bool useEdgePreservingBlur, float edgePreservationStrength, float width, float roundingStrength)
            {
                densityThreshold = Mathf.Clamp(threshold, MinThreshold, MaxThreshold);
                properties.SetFloat("_DensityThreshold", densityThreshold);
                properties.SetFloat("_RaymarchSteps", Mathf.Clamp(steps, MinSteps, MaxSteps));
                properties.SetFloat("_ColorCutoff", ColorCutoff);
                properties.SetVector("_SpoonFloor", SpoonFloor);
                properties.SetFloat("_SpoonCurvature", SpoonShape.x);
                blurStrength = Mathf.Clamp01(strength);
                blurRadius = blurStrength > 0f ? Mathf.Clamp(radius, MinBlurRadius, MaxBlurRadius) : 0f;
                activeBlurKernel = useEdgePreservingBlur && blurStrength > 0f ? bilateralBlurKernel : blurKernel;
                // Scale the Gaussian exponent. Zero gives unit range weights at every tap.
                blurRangeScale = Mathf.Clamp01(edgePreservationStrength) * (0.5f / (MinRangeSigma * MinRangeSigma));
                rimStrength = Mathf.Clamp01(roundingStrength);
                if (useEdgePreservingBlur && blurStrength > 0f && blurRangeScale > 0f && rimStrength > 0f)
                    activeBlurKernel = rimBlurKernel;
                // Include thin wax below the rendered iso-surface when projecting the footprint.
                footprintThreshold = densityThreshold * 0.75f;
                rimWidth = Mathf.Clamp(width, MinRimWidth, MaxRimWidth);
            }

            private sealed class FieldData
            {
                internal ComputeShader Compute;
                internal int Kernel;
                internal int Count;
                internal float BlurRadius;
                internal float ColorSmoothing;
                internal float ColorCutoff;
                internal float DensityThreshold;
                internal Vector4 SpoonFloor;
                internal ComputeBuffer Positions;
                internal ComputeBuffer RedUnits;
                internal ComputeBuffer GlitterUnits;
                internal BufferHandle Grid;
                internal BufferHandle DispatchArgs;
                internal TextureHandle Density;
                internal TextureHandle ColorWeight;
                internal TextureHandle RedWeight;
                internal BufferHandle GlitterSums;
                internal TextureHandle GlitterVolume;
                internal TextureHandle Volume;
            }

            private sealed class BlurData
            {
                internal ComputeShader Compute;
                internal int Kernel;
                internal BufferHandle Grid;
                internal BufferHandle DispatchArgs;
                internal BufferHandle RimMask;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal Vector4 Axis;
                internal float Radius;
                internal float Strength;
                internal float RangeScale;
                internal float RimStrength;
                internal float ColorCutoff;
            }

            private sealed class RimData
            {
                internal ComputeShader Compute;
                internal int Kernel;
                internal BufferHandle Grid;
                internal BufferHandle Input;
                internal BufferHandle Output;
                internal TextureHandle Volume;
                internal float FootprintThreshold;
                internal float Width;
            }

            private sealed class DrawData
            {
                internal Material Material;
                internal MaterialPropertyBlock Properties;
                internal BufferHandle Grid;
                internal TextureHandle Volume;
                internal TextureHandle GlitterVolume;
                internal int ShaderPass;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                BufferHandle grid = graph.CreateBuffer(new BufferDesc(3, sizeof(float) * 4) { name = "Wax density grid" });
                BufferHandle dispatch = graph.CreateBuffer(new BufferDesc(3, sizeof(uint),
                    GraphicsBuffer.Target.Raw | GraphicsBuffer.Target.IndirectArguments) { name = "Wax density volume dispatch" });
                TextureHandle density = CreateVolume(graph, "Wax density sum", GraphicsFormat.R32_UInt, FilterMode.Point);
                TextureHandle colorWeight = CreateVolume(graph, "Wax color weight sum", GraphicsFormat.R32_UInt, FilterMode.Point);
                TextureHandle redWeight = CreateVolume(graph, "Wax red weight sum", GraphicsFormat.R32_UInt, FilterMode.Point);
                bool hasGlitter = glitterUnits != null;
                BufferHandle glitterSums = default;
                TextureHandle glitterVolume = default;
                if (hasGlitter)
                {
                    glitterSums = graph.CreateBuffer(new BufferDesc(4 * (VolumeWidth / 2) * (VolumeHeight / 2) * (VolumeDepth / 2),
                        sizeof(int)) { name = "Wax glitter weights by kind" });
                    glitterVolume = CreateVolume(graph, "Wax glitter concentration by kind", VolumeFormat, FilterMode.Bilinear, 2);
                }
                TextureHandle volume = CreateVolume(graph, "Wax density and color", VolumeFormat, FilterMode.Bilinear);

                using (var builder = graph.AddComputePass<FieldData>("Wax density: particle bounds", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = boundsKernel;
                    data.Count = ParticleCount;
                    data.BlurRadius = blurRadius;
                    data.ColorCutoff = ColorCutoff;
                    data.SpoonFloor = SpoonFloor;
                    data.Positions = positions;
                    data.RedUnits = redUnits;
                    data.Grid = grid;
                    data.DispatchArgs = dispatch;
                    builder.UseBuffer(grid, AccessFlags.WriteAll);
                    builder.UseBuffer(dispatch, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (FieldData field, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        cmd.SetComputeIntParam(field.Compute, "_ParticleCount", field.Count);
                        cmd.SetComputeVectorParam(field.Compute, "_VolumeSize", new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                        cmd.SetComputeFloatParam(field.Compute, "_VoxelSize", VoxelSize);
                        cmd.SetComputeFloatParam(field.Compute, "_SplatRadius", SplatRadius);
                        cmd.SetComputeFloatParam(field.Compute, "_BlurRadius", field.BlurRadius);
                        cmd.SetComputeFloatParam(field.Compute, "_ColorCutoff", field.ColorCutoff);
                        cmd.SetComputeFloatParam(field.Compute, "_ColorFilterOffset", ColorFilterOffset);
                        cmd.SetComputeFloatParam(field.Compute, "_WaxColorUnitInverse", 1f / WaxParticleColor.Units);
                        cmd.SetComputeVectorParam(field.Compute, "_SpoonFloor", field.SpoonFloor);
                        cmd.SetComputeVectorParam(field.Compute, "_SpoonShape", SpoonShape);
                        // Solver buffers are written before camera rendering on the same GPU queue.
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_WaxPositions", field.Positions);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_WaxRedUnits", field.RedUnits);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_GridOutput", (GraphicsBuffer)field.Grid);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_VolumeDispatch", (GraphicsBuffer)field.DispatchArgs);
                        cmd.DispatchCompute(field.Compute, field.Kernel, 1, 1, 1);
                    });
                }

                using (var builder = graph.AddComputePass<FieldData>("Wax density: clear active volume", out var data))
                {
                    SetVolumeData(data, hasGlitter ? clearGlitterKernel : clearKernel,
                        grid, density, colorWeight, redWeight, glitterSums);
                    data.DispatchArgs = dispatch;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(dispatch, AccessFlags.Read);
                    builder.UseTexture(density, AccessFlags.WriteAll);
                    builder.UseTexture(colorWeight, AccessFlags.WriteAll);
                    builder.UseTexture(redWeight, AccessFlags.WriteAll);
                    if (hasGlitter) builder.UseBuffer(glitterSums, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (FieldData field, ComputeGraphContext context) =>
                    {
                        BindSums(context.cmd, field);
                        context.cmd.DispatchCompute(field.Compute, field.Kernel, (GraphicsBuffer)field.DispatchArgs, 0);
                    });
                }

                using (var builder = graph.AddComputePass<FieldData>("Wax density: splat particles", out var data))
                {
                    SetVolumeData(data, hasGlitter ? splatGlitterKernel : splatKernel,
                        grid, density, colorWeight, redWeight, glitterSums);
                    data.Count = ParticleCount;
                    data.ColorSmoothing = ColorSmoothing;
                    data.Positions = positions;
                    data.RedUnits = redUnits;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseTexture(density, AccessFlags.ReadWrite);
                    builder.UseTexture(colorWeight, AccessFlags.ReadWrite);
                    builder.UseTexture(redWeight, AccessFlags.ReadWrite);
                    if (hasGlitter) builder.UseBuffer(glitterSums, AccessFlags.ReadWrite);
                    builder.SetRenderFunc(static (FieldData field, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        BindSums(cmd, field);
                        cmd.SetComputeIntParam(field.Compute, "_ParticleCount", field.Count);
                        cmd.SetComputeFloatParam(field.Compute, "_SplatRadius", SplatRadius);
                        cmd.SetComputeFloatParam(field.Compute, "_WaxColorUnitInverse", 1f / WaxParticleColor.Units);
                        cmd.SetComputeFloatParam(field.Compute, "_ColorSmoothing", field.ColorSmoothing);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_WaxPositions", field.Positions);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_WaxRedUnits", field.RedUnits);
                        if (field.GlitterUnits != null)
                        {
                            cmd.SetComputeFloatParam(field.Compute, "_WaxGlitterParticleMassInverse", WaxGlitter.ParticleMassInverse);
                            cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_GlitterUnits", field.GlitterUnits);
                        }
                        cmd.DispatchCompute(field.Compute, field.Kernel, (field.Count + 127) / 128, 1, 1);
                    });
                }

                using (var builder = graph.AddComputePass<FieldData>("Wax density: normalize volume", out var data))
                {
                    SetVolumeData(data, hasGlitter ? normalizeGlitterKernel : normalizeKernel,
                        grid, density, colorWeight, redWeight, glitterSums);
                    data.DispatchArgs = dispatch;
                    data.Volume = volume;
                    data.GlitterVolume = glitterVolume;
                    data.DensityThreshold = densityThreshold;
                    data.SpoonFloor = SpoonFloor;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(dispatch, AccessFlags.Read);
                    builder.UseTexture(density, AccessFlags.Read);
                    builder.UseTexture(colorWeight, AccessFlags.Read);
                    builder.UseTexture(redWeight, AccessFlags.Read);
                    if (hasGlitter)
                    {
                        builder.UseBuffer(glitterSums, AccessFlags.Read);
                        builder.UseTexture(glitterVolume, AccessFlags.WriteAll);
                    }
                    builder.UseTexture(volume, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (FieldData field, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        cmd.SetComputeFloatParam(field.Compute, "_InverseRestDensity", InverseRestDensity);
                        cmd.SetComputeFloatParam(field.Compute, "_DensityThreshold", field.DensityThreshold);
                        cmd.SetComputeVectorParam(field.Compute, "_SpoonFloor", field.SpoonFloor);
                        cmd.SetComputeVectorParam(field.Compute, "_SpoonShape", SpoonShape);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_WaxGrid", (GraphicsBuffer)field.Grid);
                        cmd.SetComputeTextureParam(field.Compute, field.Kernel, "_DensityInput", field.Density);
                        cmd.SetComputeTextureParam(field.Compute, field.Kernel, "_ColorWeightInput", field.ColorWeight);
                        cmd.SetComputeTextureParam(field.Compute, field.Kernel, "_RedWeightInput", field.RedWeight);
                        if (field.GlitterUnits != null)
                        {
                            cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_GlitterSums", (GraphicsBuffer)field.GlitterSums);
                            cmd.SetComputeTextureParam(field.Compute, field.Kernel, "_WaxGlitterVolume", field.GlitterVolume);
                        }
                        cmd.SetComputeTextureParam(field.Compute, field.Kernel, "_WaxDensityVolume", field.Volume);
                        cmd.DispatchCompute(field.Compute, field.Kernel, (GraphicsBuffer)field.DispatchArgs, 0);
                    });
                }

                if (blurStrength > 0f || ColorCutoff > 0f)
                {
                    BufferHandle rimMask = activeBlurKernel == rimBlurKernel ? AddRimMaskPasses(graph, grid, volume) : default;
                    // Each axis reads a complete field and writes the other texture.
                    TextureHandle filtered = CreateVolume(graph, "Wax smoothed density and color", VolumeFormat, FilterMode.Bilinear);
                    AddBlurPass(graph, "Wax density: blur X", grid, dispatch, rimMask, volume, filtered, Vector3.right);
                    AddBlurPass(graph, "Wax density: blur Y", grid, dispatch, rimMask, filtered, volume, Vector3.up);
                    AddBlurPass(graph, "Wax density: blur Z", grid, dispatch, rimMask, volume, filtered, Vector3.forward);
                    volume = filtered;
                }

                var resources = frameData.Get<UniversalResourceData>();
#if UNITY_EDITOR
                TextureHandle capture = default;
                if (CaptureDepth)
                {
                    // The validation camera uses a non-MSAA target at full resolution.
                    var color = graph.GetTextureDesc(resources.activeColorTexture);
                    var descriptor = new TextureDesc(color.width, color.height)
                    {
                        colorFormat = GraphicsFormat.R32G32_SFloat,
                        filterMode = FilterMode.Point,
                        msaaSamples = MSAASamples.None
                    };
                    RenderingUtils.ReAllocateHandleIfNeeded(ref CapturedDepth, descriptor, "Wax raymarched imprint eye depth");
                    capture = graph.ImportTexture(CapturedDepth,
                        new ImportResourceParams { clearOnFirstUse = true, clearColor = Color.clear });
                }
#endif
                using (var builder = graph.AddRasterRenderPass<DrawData>("Wax density: raymarch and shade", out var data))
                {
                    data.Material = material;
                    data.Properties = properties;
                    data.Grid = grid;
                    data.Volume = volume;
                    // Supply a valid texture to the shader when its glitter branch is disabled.
                    data.GlitterVolume = hasGlitter ? glitterVolume : volume;
                    data.ShaderPass = 0;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseTexture(volume, AccessFlags.Read);
                    if (hasGlitter) builder.UseTexture(glitterVolume, AccessFlags.Read);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
#if UNITY_EDITOR
                    if (CaptureDepth)
                    {
                        builder.SetRenderAttachment(capture, 1, AccessFlags.Write);
                        data.ShaderPass = 1;
                    }
#endif
                    builder.SetRenderFunc(static (DrawData draw, RasterGraphContext context) =>
                    {
                        draw.Properties.SetBuffer("_WaxGrid", (GraphicsBuffer)draw.Grid);
                        draw.Properties.SetTexture("_WaxDensityVolume", (Texture)draw.Volume);
                        draw.Properties.SetTexture("_WaxGlitterVolume", (Texture)draw.GlitterVolume);
                        context.cmd.DrawProcedural(Matrix4x4.identity, draw.Material, draw.ShaderPass,
                            MeshTopology.Triangles, 3, 1, draw.Properties);
                    });
                }
            }

            private BufferHandle AddRimMaskPasses(RenderGraph graph, BufferHandle grid, TextureHandle volume)
            {
                BufferHandle footprint = graph.CreateBuffer(new BufferDesc(VolumeWidth * VolumeDepth, sizeof(float))
                    { name = "Wax projected footprint" });
                BufferHandle rimMask = graph.CreateBuffer(new BufferDesc(VolumeWidth * VolumeDepth, sizeof(float))
                    { name = "Wax rim blend mask" });

                using (var builder = graph.AddComputePass<RimData>("Wax density: project footprint", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = footprintKernel;
                    data.Grid = grid;
                    data.Output = footprint;
                    data.Volume = volume;
                    data.FootprintThreshold = footprintThreshold;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(footprint, AccessFlags.WriteAll);
                    builder.UseTexture(volume, AccessFlags.Read);
                    builder.SetRenderFunc(static (RimData rim, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        cmd.SetComputeFloatParam(rim.Compute, "_FootprintThreshold", rim.FootprintThreshold);
                        cmd.SetComputeTextureParam(rim.Compute, rim.Kernel, "_BlurInput", rim.Volume);
                        DispatchColumns(cmd, rim);
                    });
                }

                using (var builder = graph.AddComputePass<RimData>("Wax density: build rim mask", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = rimMaskKernel;
                    data.Grid = grid;
                    data.Input = footprint;
                    data.Output = rimMask;
                    data.Width = rimWidth;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(footprint, AccessFlags.Read);
                    builder.UseBuffer(rimMask, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (RimData rim, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        cmd.SetComputeFloatParam(rim.Compute, "_RimWidth", rim.Width);
                        cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_ColumnInput", (GraphicsBuffer)rim.Input);
                        DispatchColumns(cmd, rim);
                    });
                }
                return rimMask;
            }

            private static void DispatchColumns(ComputeCommandBuffer cmd, RimData rim)
            {
                cmd.SetComputeVectorParam(rim.Compute, "_VolumeSize", new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_WaxGrid", (GraphicsBuffer)rim.Grid);
                cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_ColumnOutput", (GraphicsBuffer)rim.Output);
                cmd.DispatchCompute(rim.Compute, rim.Kernel, (VolumeWidth + 7) / 8, (VolumeDepth + 7) / 8, 1);
            }

            private void AddBlurPass(RenderGraph graph, string name, BufferHandle grid, BufferHandle dispatch, BufferHandle rimMask,
                TextureHandle source, TextureHandle destination, Vector4 axis)
            {
                using var builder = graph.AddComputePass<BlurData>(name, out var data);
                data.Compute = compute;
                data.Kernel = activeBlurKernel;
                data.Grid = grid;
                data.DispatchArgs = dispatch;
                data.RimMask = rimMask;
                data.Source = source;
                data.Destination = destination;
                data.Axis = axis;
                data.Radius = blurRadius;
                data.Strength = blurStrength;
                data.RangeScale = blurRangeScale;
                data.RimStrength = rimStrength;
                data.ColorCutoff = ColorCutoff;
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(dispatch, AccessFlags.Read);
                if (rimMask.IsValid()) builder.UseBuffer(rimMask, AccessFlags.Read);
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(destination, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (BlurData blur, ComputeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    cmd.SetComputeVectorParam(blur.Compute, "_VolumeSize", new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                    cmd.SetComputeVectorParam(blur.Compute, "_BlurAxis", blur.Axis);
                    cmd.SetComputeFloatParam(blur.Compute, "_BlurRadius", blur.Radius);
                    cmd.SetComputeFloatParam(blur.Compute, "_BlurStrength", blur.Strength);
                    cmd.SetComputeFloatParam(blur.Compute, "_BlurRangeScale", blur.RangeScale);
                    cmd.SetComputeFloatParam(blur.Compute, "_ColorCutoff", blur.ColorCutoff);
                    cmd.SetComputeFloatParam(blur.Compute, "_ColorFilterOffset", ColorFilterOffset);
                    if (blur.RimMask.IsValid())
                    {
                        cmd.SetComputeFloatParam(blur.Compute, "_RimStrength", blur.RimStrength);
                        cmd.SetComputeBufferParam(blur.Compute, blur.Kernel, "_ColumnInput", (GraphicsBuffer)blur.RimMask);
                    }
                    cmd.SetComputeBufferParam(blur.Compute, blur.Kernel, "_WaxGrid", (GraphicsBuffer)blur.Grid);
                    cmd.SetComputeTextureParam(blur.Compute, blur.Kernel, "_BlurInput", blur.Source);
                    cmd.SetComputeTextureParam(blur.Compute, blur.Kernel, "_WaxDensityVolume", blur.Destination);
                    cmd.DispatchCompute(blur.Compute, blur.Kernel, (GraphicsBuffer)blur.DispatchArgs, 0);
                });
            }

            private static TextureHandle CreateVolume(RenderGraph graph, string name, GraphicsFormat format, FilterMode filter,
                int downsample = 1)
            {
                return graph.CreateTexture(new TextureDesc(VolumeWidth / downsample, VolumeHeight / downsample)
                {
                    name = name,
                    slices = VolumeDepth / downsample,
                    dimension = TextureDimension.Tex3D,
                    colorFormat = format,
                    enableRandomWrite = true,
                    filterMode = filter,
                    wrapMode = TextureWrapMode.Clamp
                });
            }

            private void SetVolumeData(FieldData data, int kernel, BufferHandle grid, TextureHandle density,
                TextureHandle colorWeight, TextureHandle redWeight, BufferHandle glitterSums)
            {
                data.Compute = compute;
                data.Kernel = kernel;
                data.Grid = grid;
                data.Density = density;
                data.ColorWeight = colorWeight;
                data.RedWeight = redWeight;
                data.GlitterUnits = glitterUnits;
                data.GlitterSums = glitterSums;
            }

            private static void BindSums(ComputeCommandBuffer cmd, FieldData field)
            {
                cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_WaxGrid", (GraphicsBuffer)field.Grid);
                cmd.SetComputeTextureParam(field.Compute, field.Kernel, "_DensitySum", field.Density);
                cmd.SetComputeTextureParam(field.Compute, field.Kernel, "_ColorWeightSum", field.ColorWeight);
                cmd.SetComputeTextureParam(field.Compute, field.Kernel, "_RedWeightSum", field.RedWeight);
                if (field.GlitterUnits != null)
                    cmd.SetComputeBufferParam(field.Compute, field.Kernel, "_GlitterSums", (GraphicsBuffer)field.GlitterSums);
            }

            private static float CalculateRestDensity()
            {
                int radiusInParticles = Mathf.CeilToInt(SplatRadius / WaxFluidSimulation.Spacing);
                float ratio = WaxFluidSimulation.Spacing / SplatRadius;
                float density = 0f;
                for (int z = -radiusInParticles; z <= radiusInParticles; z++)
                for (int y = -radiusInParticles; y <= radiusInParticles; y++)
                for (int x = -radiusInParticles; x <= radiusInParticles; x++)
                {
                    float weight = Mathf.Max(0f, 1f - (x * x + y * y + z * z) * ratio * ratio);
                    density += weight * weight * weight;
                }
                return density;
            }
        }
    }
}
