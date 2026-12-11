using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Sealingwax.Prototype
{
    internal sealed partial class WaxDensityFieldRenderer
    {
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
            private const float PenRimWidth = 2f; // mm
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
            private readonly int projectShouldersKernel;
            private readonly int fitShouldersKernel;
            private readonly int polishSurfaceKernel;
            private readonly int projectPressedRimKernel;
            private readonly int polishPressedRimKernel;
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
            private bool traceRim;

            internal int ParticleCount { get; set; }
            internal float ColorSmoothing { get; set; }
            internal float ColorCutoff { get; set; }
            internal Vector4 SpoonFloor { get; set; }
            internal Vector4 PressedSurface { get; set; }
            internal float PressedSurfacePolish { get; set; }
            internal float PressedRimPolish { get; set; }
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
                projectShouldersKernel = compute.FindKernel("ProjectPressedShoulders");
                fitShouldersKernel = compute.FindKernel("FitPressedShoulders");
                polishSurfaceKernel = compute.FindKernel("PolishPressedSurface");
                projectPressedRimKernel = compute.FindKernel("ProjectPressedRim");
                polishPressedRimKernel = compute.FindKernel("PolishPressedRim");
                properties.SetVector("_InverseVolumeSize", new Vector4(1f / VolumeWidth, 1f / VolumeHeight, 1f / VolumeDepth, 0f));
                properties.SetFloat("_GlitterReferenceInverse", 1f / WaxGlitter.ReferenceConcentration);
                properties.SetFloat("_PenRimWidth", PenRimWidth);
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

            internal void SetSurfaceCoatings(WaxPowderCoating? powder, WaxPenCoating? pen)
            {
                (powder?.ShaderVectors ?? default).ApplyTo(properties, "_PowderBrush", "_PowderTint");
                (pen?.ShaderVectors ?? default).ApplyTo(properties, "_PenTrace", "_PenTint");
                traceRim = pen?.Target is WaxPenTarget.Rim or WaxPenTarget.Both;
            }

            internal void SetThinSheet(WaxThinSheetPlacement sheet)
            {
                properties.SetVector("_ThinSheet", sheet?.ShaderShape ?? Vector4.zero);
            }

            internal void SetSpoonContact(bool active, Matrix4x4 spoonToWorld)
            {
                properties.SetVector("_SpoonContact", active
                    ? new Vector4(WaxFluidSimulation.SpoonRadius, WaxFluidSimulation.ParticleRadius,
                        SplatRadius, WaxFluidSimulation.SpoonBaseHeight)
                    : Vector4.zero);
                if (active) properties.SetMatrix("_WorldToSpoon", spoonToWorld.inverse);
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
                internal BufferHandle EdgeDistances;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal Vector4 Axis;
                internal float Radius;
                internal float Strength;
                internal float RangeScale;
                internal float RimWidth;
                internal float RimStrength;
                internal float RimProfileRadius;
                internal Vector4 PressedSurface;
                internal float ColorCutoff;
            }

            private sealed class RimData
            {
                internal ComputeShader Compute;
                internal int Kernel;
                internal BufferHandle Grid;
                internal BufferHandle Footprint;
                internal BufferHandle EdgeDistances;
                internal TextureHandle Volume;
                internal float FootprintThreshold;
                internal float RimWidth;
                internal float PenRimWidth;
                internal float PressedSurfacePolish;
                internal float PressedRimPolish;
                internal float RimProfileRadius;
            }

            private sealed class PolishData
            {
                internal ComputeShader Compute;
                internal int Kernel;
                internal BufferHandle Grid;
                internal BufferHandle EdgeDistances;
                internal BufferHandle Shoulders;
                internal BufferHandle Plane;
                internal BufferHandle DispatchArgs;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal Vector4 PressedSurface;
                internal float Strength;
                internal float DensityThreshold;
                internal float RimWidth;
            }

            private sealed class DrawData
            {
                internal Material Material;
                internal MaterialPropertyBlock Properties;
                internal BufferHandle Grid;
                internal BufferHandle EdgeDistances;
                internal TextureHandle Volume;
                internal TextureHandle GlitterVolume;
                internal int ShaderPass;
            }

            private sealed class PressedRimData
            {
                internal ComputeShader Compute;
                internal int Kernel;
                internal BufferHandle Grid;
                internal BufferHandle EdgeDistances;
                internal BufferHandle RimColumns;
                internal BufferHandle DispatchArgs;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal Vector4 PressedSurface;
                internal float Strength;
                internal float DensityThreshold;
                internal float RimWidth;
            }

            private float ProtectedRimBlurRadius => PressedRimPolish > 0f && blurRadius > RimProfileBlurRadius
                ? RimProfileBlurRadius : 0f;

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

                bool roundRim = activeBlurKernel == rimBlurKernel;
                bool polishSurface = PressedSurfacePolish > 0f;
                bool polishRim = PressedRimPolish > 0f;
                BufferHandle edgeDistances = roundRim || traceRim || polishSurface
                    ? AddEdgeDistancePasses(graph, grid, volume) : default;
                TextureHandle scratch = default;
                if (blurStrength > 0f || ColorCutoff > 0f)
                {
                    BufferHandle blurDistances = roundRim ? edgeDistances : default;
                    // Each axis reads a complete field and writes the other texture.
                    TextureHandle filtered = CreateVolume(graph, "Wax smoothed density and color", VolumeFormat, FilterMode.Bilinear);
                    AddBlurPass(graph, "Wax density: blur X", grid, dispatch, blurDistances, volume, filtered, Vector3.right);
                    AddBlurPass(graph, "Wax density: blur Y", grid, dispatch, blurDistances, filtered, volume, Vector3.up);
                    AddBlurPass(graph, "Wax density: blur Z", grid, dispatch, blurDistances, volume, filtered, Vector3.forward);
                    scratch = volume;
                    volume = filtered;
                }
                if (polishSurface)
                {
                    if (!scratch.IsValid())
                        scratch = CreateVolume(graph, "Wax polished density", VolumeFormat, FilterMode.Bilinear);
                    AddPressedSurfacePasses(graph, grid, dispatch, edgeDistances, volume, scratch);
                    (volume, scratch) = (scratch, volume);
                }
                if (polishRim)
                {
                    AddPressedRimPasses(graph, grid, dispatch, edgeDistances, volume, scratch);
                    volume = scratch;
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
                    // Keep a valid raw buffer bound even when the ink branch is disabled.
                    data.EdgeDistances = traceRim ? edgeDistances : dispatch;
                    data.Volume = volume;
                    // Supply a valid texture to the shader when its glitter branch is disabled.
                    data.GlitterVolume = hasGlitter ? glitterVolume : volume;
                    data.ShaderPass = 0;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(data.EdgeDistances, AccessFlags.Read);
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
                        draw.Properties.SetBuffer("_WaxEdgeDistances", (GraphicsBuffer)draw.EdgeDistances);
                        draw.Properties.SetTexture("_WaxDensityVolume", (Texture)draw.Volume);
                        draw.Properties.SetTexture("_WaxGlitterVolume", (Texture)draw.GlitterVolume);
                        context.cmd.DrawProcedural(Matrix4x4.identity, draw.Material, draw.ShaderPass,
                            MeshTopology.Triangles, 3, 1, draw.Properties);
                    });
                }
            }

            private BufferHandle AddEdgeDistancePasses(RenderGraph graph, BufferHandle grid, TextureHandle volume)
            {
                BufferHandle footprint = graph.CreateBuffer(new BufferDesc(VolumeWidth * VolumeDepth, sizeof(float))
                    { name = "Wax projected footprint" });
                BufferHandle edgeDistances = graph.CreateBuffer(new BufferDesc(VolumeWidth * VolumeDepth, sizeof(float), GraphicsBuffer.Target.Raw)
                    { name = "Wax footprint edge distances" });

                using (var builder = graph.AddComputePass<RimData>("Wax density: project footprint", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = footprintKernel;
                    data.Grid = grid;
                    data.Footprint = footprint;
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
                        cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_WaxFootprint", (GraphicsBuffer)rim.Footprint);
                        DispatchColumns(cmd, rim);
                    });
                }

                using (var builder = graph.AddComputePass<RimData>("Wax density: build edge distances", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = rimMaskKernel;
                    data.Grid = grid;
                    data.Footprint = footprint;
                    data.EdgeDistances = edgeDistances;
                    data.RimWidth = rimWidth;
                    data.PenRimWidth = traceRim ? PenRimWidth : 0f;
                    data.PressedSurfacePolish = PressedSurfacePolish;
                    data.PressedRimPolish = PressedRimPolish;
                    data.RimProfileRadius = ProtectedRimBlurRadius;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(footprint, AccessFlags.Read);
                    builder.UseBuffer(edgeDistances, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (RimData rim, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        cmd.SetComputeFloatParam(rim.Compute, "_RimWidth", rim.RimWidth);
                        cmd.SetComputeFloatParam(rim.Compute, "_PenRimWidth", rim.PenRimWidth);
                        cmd.SetComputeFloatParam(rim.Compute, "_PressedSurfacePolish", rim.PressedSurfacePolish);
                        cmd.SetComputeFloatParam(rim.Compute, "_PressedRimPolish", rim.PressedRimPolish);
                        cmd.SetComputeFloatParam(rim.Compute, "_RimProfileRadius", rim.RimProfileRadius);
                        cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_WaxFootprint", (GraphicsBuffer)rim.Footprint);
                        cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_WaxEdgeDistances", (GraphicsBuffer)rim.EdgeDistances);
                        DispatchColumns(cmd, rim);
                    });
                }
                return edgeDistances;
            }

            private void AddPressedSurfacePasses(RenderGraph graph, BufferHandle grid, BufferHandle dispatch,
                BufferHandle edgeDistances, TextureHandle source, TextureHandle destination)
            {
                var shoulders = graph.CreateBuffer(new BufferDesc(VolumeWidth * VolumeDepth, sizeof(float) * 4)
                    { name = "Wax pressed shoulder heights" });
                var plane = graph.CreateBuffer(new BufferDesc(1, sizeof(float)) { name = "Wax fitted shoulder height" });

                using (var builder = graph.AddComputePass<PolishData>("Wax density: project pressed shoulders", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = projectShouldersKernel;
                    data.Grid = grid;
                    data.EdgeDistances = edgeDistances;
                    data.Shoulders = shoulders;
                    data.Source = source;
                    data.PressedSurface = PressedSurface;
                    data.DensityThreshold = densityThreshold;
                    data.RimWidth = rimWidth;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(edgeDistances, AccessFlags.Read);
                    builder.UseBuffer(shoulders, AccessFlags.WriteAll);
                    builder.UseTexture(source, AccessFlags.Read);
                    builder.SetRenderFunc(static (PolishData polish, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        BindShoulders(cmd, polish);
                        cmd.SetComputeFloatParam(polish.Compute, "_RimWidth", polish.RimWidth);
                        cmd.SetComputeFloatParam(polish.Compute, "_StampRadius", WaxFluidSimulation.StampRadius);
                        cmd.SetComputeVectorParam(polish.Compute, "_PressedSurface", polish.PressedSurface);
                        cmd.SetComputeFloatParam(polish.Compute, "_DensityThreshold", polish.DensityThreshold);
                        cmd.SetComputeBufferParam(polish.Compute, polish.Kernel, "_WaxEdgeDistances", (GraphicsBuffer)polish.EdgeDistances);
                        cmd.SetComputeTextureParam(polish.Compute, polish.Kernel, "_BlurInput", polish.Source);
                        cmd.DispatchCompute(polish.Compute, polish.Kernel, (VolumeWidth + 7) / 8, (VolumeDepth + 7) / 8, 1);
                    });
                }

                using (var builder = graph.AddComputePass<PolishData>("Wax density: fit pressed shoulders", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = fitShouldersKernel;
                    data.Grid = grid;
                    data.Shoulders = shoulders;
                    data.Plane = plane;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(shoulders, AccessFlags.Read);
                    builder.UseBuffer(plane, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (PolishData polish, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        BindShoulders(cmd, polish);
                        cmd.SetComputeBufferParam(polish.Compute, polish.Kernel, "_WaxPressedPlane", (GraphicsBuffer)polish.Plane);
                        cmd.DispatchCompute(polish.Compute, polish.Kernel, 1, 1, 1);
                    });
                }

                using (var builder = graph.AddComputePass<PolishData>("Wax density: polish pressed surface", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = polishSurfaceKernel;
                    data.Grid = grid;
                    data.Shoulders = shoulders;
                    data.Plane = plane;
                    data.DispatchArgs = dispatch;
                    data.Source = source;
                    data.Destination = destination;
                    data.PressedSurface = PressedSurface;
                    data.Strength = PressedSurfacePolish;
                    data.DensityThreshold = densityThreshold;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(shoulders, AccessFlags.Read);
                    builder.UseBuffer(plane, AccessFlags.Read);
                    builder.UseBuffer(dispatch, AccessFlags.Read);
                    builder.UseTexture(source, AccessFlags.Read);
                    builder.UseTexture(destination, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (PolishData polish, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        BindShoulders(cmd, polish);
                        cmd.SetComputeVectorParam(polish.Compute, "_PressedSurface", polish.PressedSurface);
                        cmd.SetComputeFloatParam(polish.Compute, "_PressedSurfacePolish", polish.Strength);
                        cmd.SetComputeFloatParam(polish.Compute, "_DensityThreshold", polish.DensityThreshold);
                        cmd.SetComputeBufferParam(polish.Compute, polish.Kernel, "_WaxPressedPlane", (GraphicsBuffer)polish.Plane);
                        cmd.SetComputeTextureParam(polish.Compute, polish.Kernel, "_BlurInput", polish.Source);
                        cmd.SetComputeTextureParam(polish.Compute, polish.Kernel, "_WaxDensityVolume", polish.Destination);
                        cmd.DispatchCompute(polish.Compute, polish.Kernel, (GraphicsBuffer)polish.DispatchArgs, 0);
                    });
                }
            }

            private static void BindShoulders(ComputeCommandBuffer cmd, PolishData polish)
            {
                cmd.SetComputeVectorParam(polish.Compute, "_VolumeSize", new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                cmd.SetComputeBufferParam(polish.Compute, polish.Kernel, "_WaxGrid", (GraphicsBuffer)polish.Grid);
                cmd.SetComputeBufferParam(polish.Compute, polish.Kernel, "_WaxShoulders", (GraphicsBuffer)polish.Shoulders);
            }

            private void AddPressedRimPasses(RenderGraph graph, BufferHandle grid, BufferHandle dispatch,
                BufferHandle edgeDistances, TextureHandle source, TextureHandle destination)
            {
                var columns = graph.CreateBuffer(new BufferDesc(VolumeWidth * VolumeDepth, sizeof(float) * 4)
                    { name = "Wax pressed rim heights" });
                using (var builder = graph.AddComputePass<PressedRimData>("Wax density: project pressed rim", out var data))
                {
                    SetRimData(data, projectPressedRimKernel);
                    data.EdgeDistances = edgeDistances;
                    data.RimWidth = rimWidth;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(edgeDistances, AccessFlags.Read);
                    builder.UseBuffer(columns, AccessFlags.WriteAll);
                    builder.UseTexture(source, AccessFlags.Read);
                    builder.SetRenderFunc(static (PressedRimData rim, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        BindPressedRim(cmd, rim);
                        cmd.SetComputeFloatParam(rim.Compute, "_RimWidth", rim.RimWidth);
                        cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_WaxEdgeDistances", (GraphicsBuffer)rim.EdgeDistances);
                        cmd.DispatchCompute(rim.Compute, rim.Kernel, (VolumeWidth + 7) / 8, (VolumeDepth + 7) / 8, 1);
                    });
                }

                using (var builder = graph.AddComputePass<PressedRimData>("Wax density: polish pressed rim", out var data))
                {
                    SetRimData(data, polishPressedRimKernel);
                    data.DispatchArgs = dispatch;
                    data.Destination = destination;
                    data.Strength = PressedRimPolish;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(columns, AccessFlags.Read);
                    builder.UseBuffer(dispatch, AccessFlags.Read);
                    builder.UseTexture(source, AccessFlags.Read);
                    builder.UseTexture(destination, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (PressedRimData rim, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        BindPressedRim(cmd, rim);
                        cmd.SetComputeFloatParam(rim.Compute, "_PressedRimPolish", rim.Strength);
                        cmd.SetComputeTextureParam(rim.Compute, rim.Kernel, "_WaxDensityVolume", rim.Destination);
                        cmd.DispatchCompute(rim.Compute, rim.Kernel, (GraphicsBuffer)rim.DispatchArgs, 0);
                    });
                }

                void SetRimData(PressedRimData data, int kernel)
                {
                    data.Compute = compute;
                    data.Kernel = kernel;
                    data.Grid = grid;
                    data.RimColumns = columns;
                    data.Source = source;
                    data.PressedSurface = PressedSurface;
                    data.DensityThreshold = densityThreshold;
                }
            }

            private static void BindPressedRim(ComputeCommandBuffer cmd, PressedRimData rim)
            {
                cmd.SetComputeVectorParam(rim.Compute, "_VolumeSize", new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                cmd.SetComputeVectorParam(rim.Compute, "_PressedSurface", rim.PressedSurface);
                cmd.SetComputeFloatParam(rim.Compute, "_DensityThreshold", rim.DensityThreshold);
                cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_WaxGrid", (GraphicsBuffer)rim.Grid);
                cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_WaxRimColumns", (GraphicsBuffer)rim.RimColumns);
                cmd.SetComputeTextureParam(rim.Compute, rim.Kernel, "_BlurInput", rim.Source);
            }

            private static void DispatchColumns(ComputeCommandBuffer cmd, RimData rim)
            {
                cmd.SetComputeVectorParam(rim.Compute, "_VolumeSize", new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                cmd.SetComputeBufferParam(rim.Compute, rim.Kernel, "_WaxGrid", (GraphicsBuffer)rim.Grid);
                cmd.DispatchCompute(rim.Compute, rim.Kernel, (VolumeWidth + 7) / 8, (VolumeDepth + 7) / 8, 1);
            }

            private void AddBlurPass(RenderGraph graph, string name, BufferHandle grid, BufferHandle dispatch, BufferHandle edgeDistances,
                TextureHandle source, TextureHandle destination, Vector4 axis)
            {
                using var builder = graph.AddComputePass<BlurData>(name, out var data);
                data.Compute = compute;
                data.Kernel = activeBlurKernel;
                data.Grid = grid;
                data.DispatchArgs = dispatch;
                data.EdgeDistances = edgeDistances;
                data.Source = source;
                data.Destination = destination;
                data.Axis = axis;
                data.Radius = blurRadius;
                data.Strength = blurStrength;
                data.RangeScale = blurRangeScale;
                data.RimWidth = rimWidth;
                data.RimStrength = rimStrength;
                data.RimProfileRadius = ProtectedRimBlurRadius;
                data.PressedSurface = PressedSurface;
                data.ColorCutoff = ColorCutoff;
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(dispatch, AccessFlags.Read);
                if (edgeDistances.IsValid()) builder.UseBuffer(edgeDistances, AccessFlags.Read);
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
                    if (blur.EdgeDistances.IsValid())
                    {
                        cmd.SetComputeFloatParam(blur.Compute, "_RimWidth", blur.RimWidth);
                        cmd.SetComputeFloatParam(blur.Compute, "_RimStrength", blur.RimStrength);
                        cmd.SetComputeFloatParam(blur.Compute, "_RimProfileRadius", blur.RimProfileRadius);
                        cmd.SetComputeVectorParam(blur.Compute, "_PressedSurface", blur.PressedSurface);
                        cmd.SetComputeBufferParam(blur.Compute, blur.Kernel, "_WaxEdgeDistances", (GraphicsBuffer)blur.EdgeDistances);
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
