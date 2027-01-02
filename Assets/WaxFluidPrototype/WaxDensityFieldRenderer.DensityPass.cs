using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Sealingwax.Prototype
{
    internal sealed partial class WaxDensityFieldRenderer
    {
        private sealed partial class DensityPass : ScriptableRenderPass
        {
            private const int VolumeWidth = 128;
            private const int VolumeHeight = 96;
            private const int VolumeDepth = 128;
            private const int OutlineSections = 256; // One measurement group for either warp; mirrors OutlineSections in Resources/WaxDensityField.compute.
            internal float BaseVoxelSize { get; }
            internal float SplatRadius { get; }
            private const float MinRangeSigma = 0.125f; // In normalized density units, at full edge strength.
            private const float SpoonMeniscusWidth = 0.65f; // mm
            private const string SpoonContactKeyword = "WAX_SPOON_CONTACT";
            private readonly Vector4 spoonShape;
            private readonly Vector4 spoonContact;
            private readonly float inverseRestDensity;
            private readonly float glitterParticleMassInverse;

            private static class Id
            {
                internal static readonly int BlurAxis = Shader.PropertyToID("_BlurAxis");
                internal static readonly int BlurInput = Shader.PropertyToID("_BlurInput");
                internal static readonly int ColorBlurInput = Shader.PropertyToID("_ColorBlurInput");
                internal static readonly int BlurRadius = Shader.PropertyToID("_BlurRadius");
                internal static readonly int BlurRangeScale = Shader.PropertyToID("_BlurRangeScale");
                internal static readonly int BlurStrength = Shader.PropertyToID("_BlurStrength");
                internal static readonly int Bubbles = Shader.PropertyToID("_Bubbles");
                internal static readonly int BubbleCapacity = Shader.PropertyToID("_BubbleCapacity");
                internal static readonly int BubbleActiveScan = Shader.PropertyToID("_BubbleActiveScan");
                internal static readonly int BubbleCarveMaxRadius = Shader.PropertyToID("_BubbleCarveMaxRadius");
                internal static readonly int ColorCutoff = Shader.PropertyToID("_ColorCutoff");
                internal static readonly int ColorEmphasisStrength = Shader.PropertyToID("_ColorEmphasisStrength");
                internal static readonly int ColorEmphasisThresholdLo = Shader.PropertyToID("_ColorEmphasisThresholdLo");
                internal static readonly int ColorEmphasisThresholdHi = Shader.PropertyToID("_ColorEmphasisThresholdHi");
                internal static readonly int ColorFilterOffset = Shader.PropertyToID("_ColorFilterOffset");
                internal static readonly int ColorSmoothing = Shader.PropertyToID("_ColorSmoothing");
                internal static readonly int ColorWeightInput = Shader.PropertyToID("_ColorWeightInput");
                internal static readonly int ColorWeightSum = Shader.PropertyToID("_ColorWeightSum");
                internal static readonly int DensityInput = Shader.PropertyToID("_DensityInput");
                internal static readonly int DensitySum = Shader.PropertyToID("_DensitySum");
                internal static readonly int DensityThreshold = Shader.PropertyToID("_DensityThreshold");
                internal static readonly int FootprintThreshold = Shader.PropertyToID("_FootprintThreshold");
                internal static readonly int GlitterSums = Shader.PropertyToID("_GlitterSums");
                internal static readonly int GlitterUnits = Shader.PropertyToID("_GlitterUnits");
                internal static readonly int GridOutput = Shader.PropertyToID("_GridOutput");
                internal static readonly int InverseRestDensity = Shader.PropertyToID("_InverseRestDensity");
                internal static readonly int MatteRim = Shader.PropertyToID("_MatteRim");
                internal static readonly int MatteStamp = Shader.PropertyToID("_MatteStamp");
                internal static readonly int MatteStampZ = Shader.PropertyToID("_MatteStampZ");
                internal static readonly int OutlinePatternRadius = Shader.PropertyToID("_OutlinePatternRadius");
                internal static readonly int OutlineCenterX = Shader.PropertyToID("_OutlineCenterX");
                internal static readonly int OutlineCenterZ = Shader.PropertyToID("_OutlineCenterZ");
                internal static readonly int OutlineSmoothing = Shader.PropertyToID("_OutlineSmoothing");
                internal static readonly int OutlineSmoothingStrength = Shader.PropertyToID("_OutlineSmoothingStrength");
                internal static readonly int WaxThermalState = Shader.PropertyToID("_WaxThermalState");
                internal static readonly int WaxCellHeads = Shader.PropertyToID("_WaxCellHeads");
                internal static readonly int WaxNext = Shader.PropertyToID("_WaxNext");
                internal static readonly int WaxCellGrid = Shader.PropertyToID("_WaxCellGrid");
                internal static readonly int WaxCellOrigin = Shader.PropertyToID("_WaxCellOrigin");
                internal static readonly int ParticleCount = Shader.PropertyToID("_ParticleCount");
                internal static readonly int FreehandPenTex = Shader.PropertyToID("_FreehandPenTex");
                internal static readonly int FreehandPenBounds = Shader.PropertyToID("_FreehandPenBounds");
                internal static readonly int PowderBrush = Shader.PropertyToID("_PowderBrush");
                internal static readonly int PowderTint = Shader.PropertyToID("_PowderTint");
                internal static readonly int RaymarchSteps = Shader.PropertyToID("_RaymarchSteps");
                internal static readonly int PressedRimPolish = Shader.PropertyToID("_PressedRimPolish");
                internal static readonly int PressedSurfaceActive = Shader.PropertyToID("_PressedSurfaceActive");
                internal static readonly int ProtectPatternSurface = Shader.PropertyToID("_ProtectPatternSurface");
                internal static readonly int PressedSurface = Shader.PropertyToID("_PressedSurface");
                internal static readonly int PressedSurfaceZ = Shader.PropertyToID("_PressedSurfaceZ");
                internal static readonly int PressedSurfacePolish = Shader.PropertyToID("_PressedSurfacePolish");
                internal static readonly int RedWeightInput = Shader.PropertyToID("_RedWeightInput");
                internal static readonly int RedWeightSum = Shader.PropertyToID("_RedWeightSum");
                internal static readonly int GreenWeightInput = Shader.PropertyToID("_GreenWeightInput");
                internal static readonly int GreenWeightSum = Shader.PropertyToID("_GreenWeightSum");
                internal static readonly int BlueWeightInput = Shader.PropertyToID("_BlueWeightInput");
                internal static readonly int BlueWeightSum = Shader.PropertyToID("_BlueWeightSum");
                internal static readonly int RimProfileRadius = Shader.PropertyToID("_RimProfileRadius");
                internal static readonly int RimHeightGrooveHalfWidth = Shader.PropertyToID("_RimHeightGrooveHalfWidth");
                internal static readonly int RimHeightSmoothing = Shader.PropertyToID("_RimHeightSmoothing");
                internal static readonly int RimStrength = Shader.PropertyToID("_RimStrength");
                internal static readonly int RimWidth = Shader.PropertyToID("_RimWidth");
                internal static readonly int SplatRadius = Shader.PropertyToID("_SplatRadius");
                internal static readonly int SpoonBlurStrength = Shader.PropertyToID("_SpoonBlurStrength");
                internal static readonly int SpoonContact = Shader.PropertyToID("_SpoonContact");
                internal static readonly int SpoonFloor = Shader.PropertyToID("_SpoonFloor");
                internal static readonly int SpoonShape = Shader.PropertyToID("_SpoonShape");
                internal static readonly int StampRadius = Shader.PropertyToID("_StampRadius");
                internal static readonly int ThinSheet = Shader.PropertyToID("_ThinSheet");
                internal static readonly int ThinSheetColor = Shader.PropertyToID("_ThinSheetColor");
                internal static readonly int ThinSheetContour = Shader.PropertyToID("_ThinSheetContour");
                internal static readonly int ThinSheetStyle = Shader.PropertyToID("_ThinSheetStyle");
                internal static readonly int ThinSheetMarbleA = Shader.PropertyToID("_ThinSheetMarbleA");
                internal static readonly int ThinSheetMarbleB = Shader.PropertyToID("_ThinSheetMarbleB");
                internal static readonly int ThinSheetMarbleC = Shader.PropertyToID("_ThinSheetMarbleC");
                internal static readonly int ThinSheetMarbleColors = Shader.PropertyToID("_ThinSheetMarbleColors");
                internal static readonly int ThinSheetMarbleColorCount = Shader.PropertyToID("_ThinSheetMarbleColorCount");
                internal static readonly int VolumeDispatch = Shader.PropertyToID("_VolumeDispatch");
                internal static readonly int VolumeSize = Shader.PropertyToID("_VolumeSize");
                internal static readonly int VoxelSize = Shader.PropertyToID("_VoxelSize");
                internal static readonly int WaxColorUnitInverse = Shader.PropertyToID("_WaxColorUnitInverse");
                internal static readonly int WaxColorVolume = Shader.PropertyToID("_WaxColorVolume");
                internal static readonly int WaxDensityVolume = Shader.PropertyToID("_WaxDensityVolume");
                internal static readonly int WaxEdgeDistances = Shader.PropertyToID("_WaxEdgeDistances");
                internal static readonly int WaxFootprint = Shader.PropertyToID("_WaxFootprint");
                internal static readonly int WaxGlitterParticleMassInverse = Shader.PropertyToID("_WaxGlitterParticleMassInverse");
                internal static readonly int WaxGlitterVolume = Shader.PropertyToID("_WaxGlitterVolume");
                internal static readonly int WaxGrid = Shader.PropertyToID("_WaxGrid");
                internal static readonly int WaxOutlineRadii = Shader.PropertyToID("_WaxOutlineRadii");
                internal static readonly int WaxPositions = Shader.PropertyToID("_WaxPositions");
                internal static readonly int WaxPressedPlane = Shader.PropertyToID("_WaxPressedPlane");
                internal static readonly int WaxColorUnits = Shader.PropertyToID("_WaxColorUnits");
                internal static readonly int WaxRimColumns = Shader.PropertyToID("_WaxRimColumns");
                internal static readonly int WaxRimHeights = Shader.PropertyToID("_WaxRimHeights");
                internal static readonly int WaxShoulders = Shader.PropertyToID("_WaxShoulders");
                internal static readonly int WorldToSpoon = Shader.PropertyToID("_WorldToSpoon");
                internal static readonly int DebugDisplayMode = Shader.PropertyToID("_DebugDisplayMode");
                internal static readonly int DebugLightDir = Shader.PropertyToID("_DebugLightDir");
                internal static readonly int GlitterBrightness = Shader.PropertyToID("_GlitterBrightness");
                internal static readonly int GlitterTransmissionDepth = Shader.PropertyToID("_GlitterTransmissionDepth");
                internal static readonly int GlitterAuroraShift = Shader.PropertyToID("_GlitterAuroraShift");
                internal static readonly int FormedEdgeSmoothing = Shader.PropertyToID("_FormedEdgeSmoothing");
                internal static readonly int InverseVolumeSize = Shader.PropertyToID("_InverseVolumeSize");
                internal static readonly int GlitterReferenceInverse = Shader.PropertyToID("_GlitterReferenceInverse");
                internal static readonly int SpoonCurvature = Shader.PropertyToID("_SpoonCurvature");
                internal static readonly int SpoonSpout = Shader.PropertyToID("_SpoonSpout");
                internal static readonly int UsePerspectiveRay = Shader.PropertyToID("_UsePerspectiveRay");
            }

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
            private readonly int clearGlueOpticsKernel;
            private readonly int splatGlueOpticsKernel;
            private readonly int storeGlueOpticsKernel;
            private readonly int footprintKernel;
            private readonly int rimMaskKernel;
            private readonly int blurKernel;
            private readonly int bilateralBlurKernel;
            private readonly int rimBlurKernel;
            private readonly int fullCutoffRimBlurKernel;
            private readonly int spoonBlurKernel;
            private readonly int projectShouldersKernel;
            private readonly int fitShouldersKernel;
            private readonly int polishSurfaceKernel;
            private readonly int projectPressedRimKernel;
            private readonly int polishPressedRimKernel;
            private readonly int measureOutlineKernel;
            private readonly int applyOutlineKernel;
            private readonly int measureRimHeightKernel;
            private readonly int applyRimHeightKernel;
            private readonly int carveBubblePitsKernel;
            private ComputeBuffer positions;
            private ComputeBuffer colorUnits;
            private ComputeBuffer glitterUnits;
            private readonly ComputeBuffer fallbackBubbles;
            private ComputeBuffer bubbles;
            private int bubbleCapacity;
            internal bool DisableS4Optimizations { get; set; }
            private int activeBlurKernel;
            private float blurRadius;
            private float blurStrength;
            private float blurRangeScale;
            private float footprintThreshold;
            private float rimWidth;
            private float rimStrength;
            private float densityThreshold;
            private WaxFluidSimulation matteFluid;
            private Vector4 matteRim; // Width (zero disables), solidification temperature, spoon active, particle radius.
            private bool? hasCoatings;
            private (float brightness, float depth, float shift)? glitterSettings;
            private (float threshold, int steps, float cutoff, float emphasisStrength, float emphasisLo, float emphasisHi)? raySettings;
            private float? formedEdgeSmoothing;
            private WaxThinSheetShaderData? sheetState;
            private GraphicsBuffer sheetMarbleColors;
            private Vector4? lastSpoonFloor;
            private bool? spoonContactActive;
            private Matrix4x4 lastSpoonPose;
            private Matrix4x4 worldToSpoon;
            private GraphicsBuffer diagnosticOutlineRadii;
            private GraphicsBuffer diagnosticRimHeights;
            private bool outlineDiagnosticReady, heightDiagnosticReady;

            internal int ParticleCount { get; set; }
            internal bool HasGlue { get; set; }
            internal float ColorSmoothing { get; set; }
            internal float ColorCutoff { get; set; }
            internal float ColorEmphasisStrength { get; set; } = DefaultColorEmphasisStrength;
            internal float ColorEmphasisThresholdLo { get; set; } = DefaultColorEmphasisThresholdLo;
            internal float ColorEmphasisThresholdHi { get; set; } = DefaultColorEmphasisThresholdHi;
            internal Vector4 SpoonFloor { get; set; }
            internal float SpoonBlurStrength { get; set; }
            internal Vector4 PressedSurface { get; set; }
            internal float PressedSurfaceZ { get; set; }
            internal float PressedSurfacePolish { get; set; }
            internal float PressedRimPolish { get; set; }
            internal float PressedRimBlurRadius { get; set; }
            internal float OutlineSmoothing { get; set; }
            internal float OutlineSmoothingStrength { get; set; } = DefaultOutlineSmoothingStrength;
            internal float RimHeightSmoothing { get; set; }
            internal bool PressedSurfaceActive { get; set; }
            internal bool ProtectPatternSurface { get; set; }
            internal bool UsePerspectiveRay { get; set; }
            internal float RimHeightGrooveHalfWidth { get; set; }
            internal bool CaptureRimDiagnostics { get; set; }
            internal (Vector2[] outline, Vector4[] heights)? ReadRimDiagnostics()
            {
                if (diagnosticOutlineRadii == null && diagnosticRimHeights == null) return null;
                Vector2[] outline = null;
                Vector4[] heights = null;
                if (outlineDiagnosticReady)
                {
                    outline = new Vector2[OutlineSections];
                    diagnosticOutlineRadii.GetData(outline);
                }
                if (heightDiagnosticReady)
                {
                    heights = new Vector4[OutlineSections];
                    diagnosticRimHeights.GetData(heights);
                }
                return (outline, heights);
            }

            internal void ReleaseRimDiagnostics()
            {
                diagnosticOutlineRadii?.Dispose();
                diagnosticRimHeights?.Dispose();
            }
#if UNITY_EDITOR
            internal bool CaptureDepth { get; set; }
            internal bool CaptureDensityVolume { get; set; }
            internal RTHandle CapturedDepth;
            internal RTHandle CapturedDensityVolume;
            internal GraphicsBuffer CapturedGrid;
            internal RTHandle[] DensityStageCaptures;
#endif

            internal DensityPass(ComputeShader compute, Material material, WaxFluidSimulation fluid, bool linkSamplingToParticles)
            {
                this.compute = compute;
                this.material = material;
                SetParticleBuffers(fluid.Positions, fluid.ColorUnits);
                float spacing = fluid.ParticleSpacing;
                // Keep display dimensions fixed while comparing particle resolutions.
                float samplingSpacing = linkSamplingToParticles ? spacing : WaxFluidSimulation.Spacing;
                BaseVoxelSize = samplingSpacing * 0.5f;
                SplatRadius = samplingSpacing * 1.8f;
                inverseRestDensity = 1f / CalculateRestDensity(spacing, SplatRadius);
                glitterParticleMassInverse = WaxGlitter.ParticleMassInverse * (float)(WaxBeadMelting.GramsPerParticle / fluid.ParticleGrams);
                spoonShape = new Vector4(WaxFluidSimulation.SpoonCurvature, spacing * spacing * spacing,
                    SpoonMeniscusWidth, 1f / fluid.BatchParticleCount);
                spoonContact = new Vector4(WaxFluidSimulation.SpoonRadius, fluid.CollisionRadius, SplatRadius, WaxFluidSimulation.SpoonBaseHeight);
                measureFormingKernel = compute.FindKernel("MeasureFormingColumns");
                balanceFormingKernel = compute.FindKernel("AllocateFormingShoulder");
                applyFormingKernel = compute.FindKernel("ApplyFormedStamp");
                boundsKernel = compute.FindKernel("FindBounds");
                clearKernel = compute.FindKernel("ClearVolume");
                splatKernel = compute.FindKernel("SplatParticles");
                normalizeKernel = compute.FindKernel("NormalizeVolume");
                clearGlitterKernel = compute.FindKernel("ClearGlitterVolume");
                splatGlitterKernel = compute.FindKernel("SplatGlitterParticles");
                normalizeGlitterKernel = compute.FindKernel("NormalizeGlitterVolume");
                clearGlueOpticsKernel = compute.FindKernel("ClearGlueOptics");
                splatGlueOpticsKernel = compute.FindKernel("SplatGlueOptics");
                storeGlueOpticsKernel = compute.FindKernel("StoreGlueOptics");
                footprintKernel = compute.FindKernel("ProjectFootprint");
                rimMaskKernel = compute.FindKernel("BuildRimMask");
                blurKernel = compute.FindKernel("BlurVolume");
                bilateralBlurKernel = compute.FindKernel("BlurVolumeBilateral");
                rimBlurKernel = compute.FindKernel("BlurVolumeBilateralRim");
                fullCutoffRimBlurKernel = compute.FindKernel("BlurVolumeBilateralRimFullCutoff");
                spoonBlurKernel = compute.FindKernel("BlurTiltedSpoonDensity");
                projectShouldersKernel = compute.FindKernel("ProjectPressedShoulders");
                fitShouldersKernel = compute.FindKernel("FitPressedShoulders");
                polishSurfaceKernel = compute.FindKernel("PolishPressedSurface");
                projectPressedRimKernel = compute.FindKernel("ProjectPressedRim");
                polishPressedRimKernel = compute.FindKernel("PolishPressedRim");
                measureOutlineKernel = compute.FindKernel("MeasureOutlineRadii");
                applyOutlineKernel = compute.FindKernel("ApplyOutlineWarp");
                measureRimHeightKernel = compute.FindKernel("MeasureRimHeights");
                applyRimHeightKernel = compute.FindKernel("ApplyRimHeightWarp");
                carveBubblePitsKernel = compute.FindKernel("CarveBubblePits");
                fallbackBubbles = fluid.ReadOnlyBubbles;
                SetBubbles(fluid.MayHaveBubbles ? fallbackBubbles : null,
                    fluid.MayHaveBubbles ? WaxFluidSimulation.BubbleCapacity : 0);
                properties.SetVector(Id.InverseVolumeSize, new Vector4(1f / VolumeWidth, 1f / VolumeHeight, 1f / VolumeDepth, 0f));
                properties.SetFloat(Id.GlitterReferenceInverse, 1f / WaxGlitter.ReferenceConcentration);
                properties.SetFloat(Id.SpoonCurvature, spoonShape.x);
                properties.SetVector(Id.SpoonSpout, new Vector4(
                    WaxFluidSimulation.SpoonSpoutDepth,
                    WaxFluidSimulation.SpoonSpoutStartRadius,
                    Mathf.Cos(WaxFluidSimulation.SpoonSpoutHalfAngleDegrees * Mathf.Deg2Rad),
                    0f));
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                requiresIntermediateTexture = true;
            }

            internal void SetParticleBuffers(ComputeBuffer particlePositions, ComputeBuffer particleColorUnits)
            {
                positions = particlePositions;
                colorUnits = particleColorUnits;
            }

            internal void SetBubbles(ComputeBuffer bubbleBuffer, int capacity)
            {
                bubbles = bubbleBuffer;
                bubbleCapacity = bubbleBuffer != null ? capacity : 0;
            }

            internal void SetGlitter(ComputeBuffer units, float strength, float transmissionDepth, float auroraShift)
            {
                strength = Mathf.Clamp01(strength);
                glitterUnits = strength > 0f ? units : null;
                float brightness = glitterUnits != null ? strength : 0f;
                if (glitterSettings == (brightness, transmissionDepth, auroraShift)) return;
                glitterSettings = (brightness, transmissionDepth, auroraShift);
                properties.SetFloat(Id.GlitterBrightness, brightness);
                properties.SetFloat(Id.GlitterTransmissionDepth, Mathf.Clamp(transmissionDepth, 0f, WaxGlitter.MaxTransmissionDepth));
                properties.SetFloat(Id.GlitterAuroraShift, Mathf.Clamp01(auroraShift));
            }

            internal void SetFormedEdgeSmoothing(float strength)
            {
                strength = Mathf.Clamp(strength, 0f, MaxFormedEdgeSmoothingStrength);
                if (formedEdgeSmoothing == strength) return;
                formedEdgeSmoothing = strength;
                properties.SetFloat(Id.FormedEdgeSmoothing, strength);
            }

            internal void SetDebugDisplay(int mode, Vector4 lightDir)
            {
                properties.SetFloat(Id.DebugDisplayMode, mode);
                properties.SetVector(Id.DebugLightDir, lightDir);
            }

            internal void SetSurfaceCoatings(WaxPowderCoating? powder)
            {
                bool applied = powder.HasValue;
                if (!applied && hasCoatings == false) return;
                hasCoatings = applied;
                (powder?.ShaderVectors ?? default).ApplyTo(properties, Id.PowderBrush, Id.PowderTint);
                properties.SetTexture(Id.FreehandPenTex, Texture2D.blackTexture);
                properties.SetVector(Id.FreehandPenBounds, Vector4.zero);
            }

            internal void SetDetails(WaxSurfaceDetails details) => details.ApplyTo(properties);

            internal void SetMatte(WaxFluidSimulation fluid, float width, Vector4 stamp, float stampZ = 0f)
            {
                matteFluid = fluid;
                matteRim = new Vector4(width, fluid.SolidificationTemperature, fluid.SpoonActive ? 1f : 0f,
                    fluid.CollisionRadius);
                properties.SetVector(Id.MatteRim, matteRim);
                properties.SetVector(Id.MatteStamp, width > 0f ? stamp : Vector4.zero);
                properties.SetFloat(Id.MatteStampZ, width > 0f ? stampZ : 0f);
            }

            internal void SetThinSheet(WaxThinSheetShaderData data)
            {
                if (sheetState.HasValue && sheetState.Value.Equals(data)) return;
                if (data.MarbleColorCount > 3 && !ReferenceEquals(sheetState?.MarbleColors, data.MarbleColors))
                {
                    // At most one distinct color per residue particle (27,000 particles in an
                    // eight-bead Fine batch). Size the read-only buffer to the actual histogram.
                    var colors = new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                        data.MarbleColorCount, sizeof(float) * 4);
                    colors.SetData(data.MarbleColors);
                    sheetMarbleColors?.Dispose();
                    sheetMarbleColors = colors;
                }
                sheetState = data;
                properties.SetVector(Id.ThinSheet, data.Shape);
                properties.SetVector(Id.ThinSheetColor, data.Color);
                properties.SetVector(Id.ThinSheetContour, data.Contour);
                properties.SetVector(Id.ThinSheetStyle, data.Style);
                properties.SetVector(Id.ThinSheetMarbleA, data.MarbleA);
                properties.SetVector(Id.ThinSheetMarbleB, data.MarbleB);
                properties.SetVector(Id.ThinSheetMarbleC, data.MarbleC);
                properties.SetInt(Id.ThinSheetMarbleColorCount, data.MarbleColorCount);
            }

            internal void ReleaseSheetMarbleColors() => sheetMarbleColors?.Dispose();

            internal void SetSpoonContact(bool active, Matrix4x4 spoonToWorld)
            {
                if (spoonContactActive != active)
                {
                    spoonContactActive = active;
                    if (active) material.EnableKeyword(SpoonContactKeyword);
                    else material.DisableKeyword(SpoonContactKeyword);
                    properties.SetVector(Id.SpoonContact, active ? spoonContact : Vector4.zero);
                }
                else if (!active || lastSpoonPose.Equals(spoonToWorld)) return;
                lastSpoonPose = spoonToWorld;
                if (active)
                {
                    worldToSpoon = spoonToWorld.inverse;
                    properties.SetMatrix(Id.WorldToSpoon, worldToSpoon);
                }
            }

            internal void SetRaymarchSettings(float threshold, int steps, float radius, float strength,
                bool useEdgePreservingBlur, float edgePreservationStrength, float width, float roundingStrength)
            {
                densityThreshold = Mathf.Clamp(threshold, MinThreshold, MaxThreshold);
                if (raySettings != (densityThreshold, steps, ColorCutoff, ColorEmphasisStrength, ColorEmphasisThresholdLo, ColorEmphasisThresholdHi))
                {
                    raySettings = (densityThreshold, steps, ColorCutoff, ColorEmphasisStrength, ColorEmphasisThresholdLo, ColorEmphasisThresholdHi);
                    properties.SetFloat(Id.DensityThreshold, densityThreshold);
                    properties.SetFloat(Id.RaymarchSteps, Mathf.Clamp(steps, MinSteps, MaxSteps));
                    properties.SetFloat(Id.ColorCutoff, ColorCutoff);
                    properties.SetFloat(Id.ColorEmphasisStrength, ColorEmphasisStrength);
                    properties.SetFloat(Id.ColorEmphasisThresholdLo, ColorEmphasisThresholdLo);
                    properties.SetFloat(Id.ColorEmphasisThresholdHi, ColorEmphasisThresholdHi);
                }
                if (!lastSpoonFloor.HasValue || !lastSpoonFloor.Value.Equals(SpoonFloor))
                {
                    lastSpoonFloor = SpoonFloor;
                    properties.SetVector(Id.SpoonFloor, SpoonFloor);
                }
                blurStrength = Mathf.Clamp01(strength);
                blurRadius = radius;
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

            private static readonly ProfilingSampler ClearSampler = new("Wax density: clear active volume");
            private static readonly ProfilingSampler SplatSampler = new("Wax density: splat particles");
            private static readonly ProfilingSampler NormalizeSampler = new("Wax density: normalize volume");
            private static readonly ProfilingSampler ProjectSampler = new("Wax density: project footprint");
            private static readonly ProfilingSampler DistanceSampler = new("Wax density: build edge distances");
            private static readonly ProfilingSampler BlurXSampler = new("Wax density: blur X");
            private static readonly ProfilingSampler BlurYSampler = new("Wax density: blur Y");
            private static readonly ProfilingSampler BlurZSampler = new("Wax density: blur Z");

            private static readonly ProfilingSampler ProjectShouldersSampler = new("Wax density: project pressed shoulders");
            private static readonly ProfilingSampler FitShouldersSampler = new("Wax density: fit pressed shoulders");
            private static readonly ProfilingSampler PolishSurfaceSampler = new("Wax density: polish pressed surface");
            private static readonly ProfilingSampler ProjectRimSampler = new("Wax density: project pressed rim");
            private static readonly ProfilingSampler PolishRimSampler = new("Wax density: polish pressed rim");

            private sealed class FieldData
            {
                internal Vector4 FormedPlane;
                internal float FormedCenterZ;
                internal ComputeShader Compute;
                internal int Kernel;
                internal int ClearKernel;
                internal int NormalizeKernel;
                internal int ClearGlueOpticsKernel;
                internal int SplatGlueOpticsKernel;
                internal int StoreGlueOpticsKernel;
                internal bool HasGlue;
                internal int Count;
                internal float BlurRadius;
                internal float ColorSmoothing;
                internal float ColorCutoff;
                internal float DensityThreshold;
                internal float BaseVoxelSize;
                internal float SplatRadius;
                internal float InverseRestDensity;
                internal float GlitterParticleMassInverse;
                internal Vector4 SpoonShape;
                internal Vector4 SpoonFloor;
                internal ComputeBuffer Positions;
                internal ComputeBuffer ColorUnits;
                internal ComputeBuffer GlitterUnits;
                internal ComputeBuffer Bubbles;
                internal int BubbleCapacity;
                internal bool UsePerspectiveRay;
                internal bool BubbleActiveScan;
                internal BufferHandle Grid;
                internal BufferHandle DispatchArgs;
                internal TextureHandle Density;
                internal TextureHandle ColorWeight;
                internal TextureHandle RedWeight;
                internal TextureHandle GreenWeight;
                internal TextureHandle BlueWeight;
                internal BufferHandle GlitterSums;
                internal TextureHandle GlitterVolume;
                internal TextureHandle Volume;
                internal TextureHandle ColorVolume;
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
                internal TextureHandle ColorSource;
                internal TextureHandle ColorDestination;
                internal float Radius;
                internal float Strength;
                internal float RangeScale;
                internal float RimWidth;
                internal float RimStrength;
                internal float RimProfileRadius;
                internal bool PressedSurfaceActive;
                internal bool ProtectPatternSurface;
                internal Vector4 PressedSurface;
                internal float PressedSurfaceZ;
                internal WaxHeadOutline Outline;
                internal float TexDiameter;
                internal float ColorCutoff;
            }

            private sealed class SpoonBlurData
            {
                internal ComputeShader Compute;
                internal int Kernel;
                internal BufferHandle Grid;
                internal BufferHandle DispatchArgs;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal Matrix4x4 WorldToSpoon;
                internal Vector4 SpoonContact;
                internal Vector4 SpoonShape;
                internal float Strength;
            }

            private sealed class RimData
            {
                internal ComputeShader Compute;
                internal int ProjectKernel;
                internal int DistanceKernel;
                internal Vector4 MatteRim;
                internal Vector4 CellGrid;
                internal Vector3 CellOrigin;
                internal ComputeBuffer Positions;
                internal ComputeBuffer ThermalState;
                internal ComputeBuffer CellHeads;
                internal ComputeBuffer Next;
                internal BufferHandle Grid;
                internal BufferHandle Footprint;
                internal BufferHandle EdgeDistances;
                internal TextureHandle Volume;
                internal float FootprintThreshold;
                internal float RimWidth;
                internal float PressedSurfacePolish;
                internal float PressedRimPolish;
                internal bool PressedSurfaceActive;
            }

            private sealed class PolishData
            {
                internal ComputeShader Compute;
                internal int ProjectKernel;
                internal int FitKernel;
                internal int PolishKernel;
                internal bool Rim;
                internal bool ProtectPatternSurface;
                internal BufferHandle Grid;
                internal BufferHandle EdgeDistances;
                internal BufferHandle Columns;
                internal BufferHandle Plane;
                internal BufferHandle DispatchArgs;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal Vector4 PressedSurface;
                internal float PressedSurfaceZ;
                internal WaxHeadOutline Outline;
                internal float TexDiameter;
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
                internal BufferHandle SheetMarbleColors;
                internal TextureHandle Volume;
                internal TextureHandle ColorVolume;
                internal TextureHandle GlitterVolume;
                internal int ShaderPass;
                internal WaxFormedStamp FormedStamp;
                internal WaxHeadOutline Outline;
                internal float TexDiameter;
                internal float FormedBlend;
                internal ComputeBuffer Bubbles;
                internal int BubbleCapacity;
                internal bool UsePerspectiveRay;
            }

            private sealed class OutlineData
            {
                internal ComputeShader Compute;
                internal int MeasureKernel;
                internal int ApplyKernel;
                internal BufferHandle Grid;
                internal BufferHandle DispatchArgs;
                internal BufferHandle Radii;
                internal float PatternRadius;
                internal WaxHeadOutline Outline;
                internal float TexDiameter;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal TextureHandle ColorSource;
                internal TextureHandle ColorDestination;
                internal float CenterX;
                internal float CenterZ;
                internal float Strength;
                internal float SmoothingStrength;
                internal float DensityThreshold;
            }

            private sealed class RimHeightData
            {
                internal ComputeShader Compute;
                internal int MeasureKernel;
                internal int ApplyKernel;
                internal BufferHandle Grid;
                internal BufferHandle DispatchArgs;
                internal BufferHandle Heights;
                internal WaxHeadOutline Outline;
                internal float TexDiameter;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal TextureHandle ColorSource;
                internal TextureHandle ColorDestination;
                internal float CenterX;
                internal float CenterZ;
                internal float GrooveHalfWidth;
                internal float Smoothing;
                internal float DensityThreshold;
            }

            private sealed class BubbleCarveData
            {
                internal ComputeShader Compute;
                internal int Kernel;
                internal ComputeBuffer Bubbles;
                internal int BubbleCapacity;
                internal bool UsePerspectiveRay;
                internal BufferHandle Grid;
                internal TextureHandle Source;
                internal TextureHandle Destination;
                internal float DensityThreshold;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                BufferHandle grid;
#if UNITY_EDITOR
                if (CapturedGrid != null) grid = graph.ImportBuffer(CapturedGrid);
                else
#endif
                    grid = graph.CreateBuffer(new BufferDesc(4, sizeof(float) * 4) { name = "Wax density grid" });
                bool hasExtendedMarble = sheetState.HasValue && sheetState.Value.MarbleColorCount > 3;
                BufferHandle marbleColors = hasExtendedMarble ? graph.ImportBuffer(sheetMarbleColors) : grid;
                BufferHandle dispatch = graph.CreateBuffer(new BufferDesc(3, sizeof(uint),
                    GraphicsBuffer.Target.IndirectArguments) { name = "Wax density volume dispatch" });
                bool hasGlitter = glitterUnits != null;
                TextureHandle glitterVolume = hasGlitter
                    ? graph.CreateTexture(VolumeDesc("Wax glitter concentration by kind", VolumeFormat, FilterMode.Bilinear, 2))
                    : default;
                TextureHandle volume = graph.CreateTexture(VolumeDesc("Wax density volume", VolumeFormat, FilterMode.Bilinear));
                TextureHandle colorVolume = graph.CreateTexture(VolumeDesc("Wax color volume", VolumeFormat, FilterMode.Bilinear));

                using (var builder = graph.AddComputePass<FieldData>("Wax density: particle bounds", out var data))
                {
                    data.Compute = compute;
                    data.Kernel = boundsKernel;
                    data.FormedPlane = FormedStamp?.Plane ?? Vector4.zero;
                    data.FormedCenterZ = FormedStamp?.CenterZ ?? 0f;
                    data.Count = ParticleCount;
                    data.BlurRadius = blurRadius;
                    data.BaseVoxelSize = BaseVoxelSize;
                    data.ColorCutoff = ColorCutoff;
                    data.SpoonFloor = SpoonFloor;
                    data.SplatRadius = SplatRadius;
                    data.SpoonShape = spoonShape;
                    data.Positions = positions;
                    data.ColorUnits = colorUnits;
                    data.Bubbles = bubbles ?? fallbackBubbles;
                    data.BubbleCapacity = bubbles != null ? bubbleCapacity : 0;
                    data.BubbleActiveScan = !DisableS4Optimizations;
                    data.Grid = grid;
                    data.DispatchArgs = dispatch;
                    builder.UseBuffer(grid, AccessFlags.WriteAll);
                    builder.UseBuffer(dispatch, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (FieldData field, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        cmd.SetComputeIntParam(field.Compute, Id.ParticleCount, field.Count);
                        cmd.SetComputeIntParam(field.Compute, Id.BubbleCapacity, field.BubbleCapacity);
                        cmd.SetComputeIntParam(field.Compute, Id.BubbleActiveScan, field.BubbleActiveScan ? 1 : 0);
                        cmd.SetComputeVectorParam(field.Compute, FormedPlaneId, field.FormedPlane);
                        cmd.SetComputeFloatParam(field.Compute, FormedCenterZId, field.FormedCenterZ);
                        cmd.SetComputeVectorParam(field.Compute, Id.VolumeSize, new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                        cmd.SetComputeFloatParam(field.Compute, Id.VoxelSize, field.BaseVoxelSize);
                        cmd.SetComputeFloatParam(field.Compute, Id.SplatRadius, field.SplatRadius);
                        cmd.SetComputeFloatParam(field.Compute, Id.BlurRadius, field.BlurRadius);
                        cmd.SetComputeFloatParam(field.Compute, Id.ColorCutoff, field.ColorCutoff);
                        cmd.SetComputeFloatParam(field.Compute, Id.ColorFilterOffset, ColorFilterOffset);
                        cmd.SetComputeFloatParam(field.Compute, Id.WaxColorUnitInverse, 1f / WaxParticleColor.Units);
                        cmd.SetComputeVectorParam(field.Compute, Id.SpoonFloor, field.SpoonFloor);
                        cmd.SetComputeVectorParam(field.Compute, Id.SpoonShape, field.SpoonShape);
                        // Solver buffers are written before camera rendering on the same GPU queue.
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, Id.WaxPositions, field.Positions);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, Id.WaxColorUnits, field.ColorUnits);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, Id.Bubbles, field.Bubbles);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, Id.GridOutput, (GraphicsBuffer)field.Grid);
                        cmd.SetComputeBufferParam(field.Compute, field.Kernel, Id.VolumeDispatch, (GraphicsBuffer)field.DispatchArgs);
                        cmd.DispatchCompute(field.Compute, field.Kernel, 1, 1, 1);
                    });
                }

                // The five sums live only between these ordered dispatches. Keep the indirect
                // args and grid as graph inputs, and export just the normalized textures.
                using (var builder = graph.AddComputePass<FieldData>("Wax density: build volume", out var data))
                {
                    data.Compute = compute;
                    data.ClearKernel = hasGlitter ? clearGlitterKernel : clearKernel;
                    data.Kernel = hasGlitter ? splatGlitterKernel : splatKernel;
                    data.NormalizeKernel = hasGlitter ? normalizeGlitterKernel : normalizeKernel;
                    data.HasGlue = HasGlue;
                    data.ClearGlueOpticsKernel = clearGlueOpticsKernel;
                    data.SplatGlueOpticsKernel = splatGlueOpticsKernel;
                    data.StoreGlueOpticsKernel = storeGlueOpticsKernel;
                    data.InverseRestDensity = inverseRestDensity;
                    data.GlitterParticleMassInverse = glitterParticleMassInverse;
                    data.Count = ParticleCount;
                    data.ColorSmoothing = ColorSmoothing;
                    data.Positions = positions;
                    data.ColorUnits = colorUnits;
                    data.Grid = grid;
                    data.DispatchArgs = dispatch;
                    data.Volume = volume;
                    data.ColorVolume = colorVolume;
                    data.GlitterUnits = glitterUnits;
                    data.GlitterVolume = glitterVolume;
                    data.DensityThreshold = densityThreshold;
                    data.SpoonFloor = SpoonFloor;
                    data.SplatRadius = SplatRadius;
                    data.SpoonShape = spoonShape;
                    data.Density = builder.CreateTransientTexture(VolumeDesc("Wax density sum", GraphicsFormat.R32_UInt, FilterMode.Point));
                    data.ColorWeight = builder.CreateTransientTexture(VolumeDesc("Wax color weight sum", GraphicsFormat.R32_UInt, FilterMode.Point));
                    data.RedWeight = builder.CreateTransientTexture(VolumeDesc("Wax red weight sum", GraphicsFormat.R32_UInt, FilterMode.Point));
                    data.GreenWeight = builder.CreateTransientTexture(VolumeDesc("Wax green weight sum", GraphicsFormat.R32_UInt, FilterMode.Point));
                    data.BlueWeight = builder.CreateTransientTexture(VolumeDesc("Wax blue weight sum", GraphicsFormat.R32_UInt, FilterMode.Point));
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(dispatch, AccessFlags.Read);
                    if (hasGlitter)
                    {
                        data.GlitterSums = builder.CreateTransientBuffer(new BufferDesc(
                            4 * (VolumeWidth / 2) * (VolumeHeight / 2) * (VolumeDepth / 2), sizeof(int))
                            { name = "Wax glitter weights by kind" });
                        builder.UseTexture(glitterVolume, AccessFlags.WriteAll);
                    }
                    builder.UseTexture(volume, AccessFlags.WriteAll);
                    builder.UseTexture(colorVolume, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (FieldData field, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        using (new ProfilingScope(cmd, ClearSampler))
                        {
                            BindSums(cmd, field, field.ClearKernel);
                            cmd.DispatchCompute(field.Compute, field.ClearKernel, (GraphicsBuffer)field.DispatchArgs, 0);
                        }
                        using (new ProfilingScope(cmd, SplatSampler))
                        {
                            BindSums(cmd, field, field.Kernel);
                            cmd.SetComputeIntParam(field.Compute, Id.ParticleCount, field.Count);
                            cmd.SetComputeFloatParam(field.Compute, Id.SplatRadius, field.SplatRadius);
                            cmd.SetComputeFloatParam(field.Compute, Id.WaxColorUnitInverse, 1f / WaxParticleColor.Units);
                            cmd.SetComputeFloatParam(field.Compute, Id.ColorSmoothing, field.ColorSmoothing);
                            cmd.SetComputeBufferParam(field.Compute, field.Kernel, Id.WaxPositions, field.Positions);
                            cmd.SetComputeBufferParam(field.Compute, field.Kernel, Id.WaxColorUnits, field.ColorUnits);
                            if (field.GlitterUnits != null)
                            {
                                cmd.SetComputeFloatParam(field.Compute, Id.WaxGlitterParticleMassInverse, field.GlitterParticleMassInverse);
                                cmd.SetComputeBufferParam(field.Compute, field.Kernel, Id.GlitterUnits, field.GlitterUnits);
                            }
                            cmd.DispatchCompute(field.Compute, field.Kernel, (field.Count + 127) / 128, 1, 1);
                        }
                        using (new ProfilingScope(cmd, NormalizeSampler))
                        {
                            int kernel = field.NormalizeKernel;
                            cmd.SetComputeFloatParam(field.Compute, Id.InverseRestDensity, field.InverseRestDensity);
                            cmd.SetComputeFloatParam(field.Compute, Id.DensityThreshold, field.DensityThreshold);
                            cmd.SetComputeVectorParam(field.Compute, Id.SpoonFloor, field.SpoonFloor);
                            cmd.SetComputeVectorParam(field.Compute, Id.SpoonShape, field.SpoonShape);
                            cmd.SetComputeBufferParam(field.Compute, kernel, Id.WaxGrid, (GraphicsBuffer)field.Grid);
                            cmd.SetComputeTextureParam(field.Compute, kernel, Id.DensityInput, field.Density);
                            cmd.SetComputeTextureParam(field.Compute, kernel, Id.ColorWeightInput, field.ColorWeight);
                            cmd.SetComputeTextureParam(field.Compute, kernel, Id.RedWeightInput, field.RedWeight);
                            cmd.SetComputeTextureParam(field.Compute, kernel, Id.GreenWeightInput, field.GreenWeight);
                            cmd.SetComputeTextureParam(field.Compute, kernel, Id.BlueWeightInput, field.BlueWeight);
                            if (field.GlitterUnits != null)
                            {
                                cmd.SetComputeBufferParam(field.Compute, kernel, Id.GlitterSums, (GraphicsBuffer)field.GlitterSums);
                                cmd.SetComputeTextureParam(field.Compute, kernel, Id.WaxGlitterVolume, field.GlitterVolume);
                            }
                            cmd.SetComputeTextureParam(field.Compute, kernel, Id.WaxDensityVolume, field.Volume);
                            cmd.SetComputeTextureParam(field.Compute, kernel, Id.WaxColorVolume, field.ColorVolume);
                            cmd.DispatchCompute(field.Compute, kernel, (GraphicsBuffer)field.DispatchArgs, 0);
                            if (field.HasGlue)
                            {
                                // RGB is now normalized. Reuse its two existing sum textures
                                // for glue fraction and cloudiness, then write density.g/b.
                                int clear = field.ClearGlueOpticsKernel;
                                int splat = field.SplatGlueOpticsKernel;
                                int store = field.StoreGlueOpticsKernel;
                                cmd.SetComputeBufferParam(field.Compute, clear, Id.WaxGrid, (GraphicsBuffer)field.Grid);
                                cmd.SetComputeTextureParam(field.Compute, clear, Id.RedWeightSum, field.RedWeight);
                                cmd.SetComputeTextureParam(field.Compute, clear, Id.GreenWeightSum, field.GreenWeight);
                                cmd.DispatchCompute(field.Compute, clear, (GraphicsBuffer)field.DispatchArgs, 0);
                                cmd.SetComputeBufferParam(field.Compute, splat, Id.WaxGrid, (GraphicsBuffer)field.Grid);
                                cmd.SetComputeBufferParam(field.Compute, splat, Id.WaxPositions, field.Positions);
                                cmd.SetComputeBufferParam(field.Compute, splat, Id.WaxColorUnits, field.ColorUnits);
                                cmd.SetComputeTextureParam(field.Compute, splat, Id.RedWeightSum, field.RedWeight);
                                cmd.SetComputeTextureParam(field.Compute, splat, Id.GreenWeightSum, field.GreenWeight);
                                cmd.DispatchCompute(field.Compute, splat, (field.Count + 127) / 128, 1, 1);
                                cmd.SetComputeBufferParam(field.Compute, store, Id.WaxGrid, (GraphicsBuffer)field.Grid);
                                cmd.SetComputeTextureParam(field.Compute, store, Id.DensityInput, field.Density);
                                cmd.SetComputeTextureParam(field.Compute, store, Id.RedWeightInput, field.RedWeight);
                                cmd.SetComputeTextureParam(field.Compute, store, Id.GreenWeightInput, field.GreenWeight);
                                cmd.SetComputeTextureParam(field.Compute, store, Id.WaxDensityVolume, field.Volume);
                                cmd.DispatchCompute(field.Compute, store, (GraphicsBuffer)field.DispatchArgs, 0);
                            }
                        }
                    });
                }

#if UNITY_EDITOR
                CaptureDensityStage(graph, volume, 0); // Normalized splat, before the silhouette pass.
#endif
                bool roundRim = activeBlurKernel == rimBlurKernel;
                bool polishSurface = PressedSurfacePolish > 0f;
                bool polishRim = PressedRimPolish > 0f;
                bool smoothOutline = OutlineSmoothing > 0f && (DisableS4Optimizations || OutlineSmoothingStrength > 0f);
                bool smoothRimHeight = RimHeightSmoothing > 0f;
                outlineDiagnosticReady = CaptureRimDiagnostics && smoothOutline;
                heightDiagnosticReady = CaptureRimDiagnostics && smoothRimHeight;
                bool shadeEdge = matteRim.x > 0f;
                BufferHandle edgeDistances = roundRim || shadeEdge || polishSurface || polishRim
                    ? AddEdgeDistancePass(graph, grid, volume, roundRim) : default;
                TextureHandle scratch = default;
                TextureHandle colorScratch = default;
                if (blurStrength > 0f || ColorCutoff > 0f)
                {
                    BufferHandle blurDistances = roundRim ? edgeDistances : default;
                    // Each axis reads a complete field and writes the other texture.
                    TextureHandle filtered = graph.CreateTexture(VolumeDesc("Wax smoothed density", VolumeFormat, FilterMode.Bilinear));
                    TextureHandle filteredColor = graph.CreateTexture(VolumeDesc("Wax smoothed color", VolumeFormat, FilterMode.Bilinear));
                    AddBlurPass(graph, grid, dispatch, blurDistances, volume, filtered, colorVolume, filteredColor);
                    scratch = volume;
                    volume = filtered;
                    colorScratch = colorVolume;
                    colorVolume = filteredColor;
                    if (SpoonBlurStrength > 0f)
                    {
                        AddSpoonBlurPass(graph, grid, dispatch, volume, scratch);
                        (volume, scratch) = (scratch, volume);
                    }
                }
#if UNITY_EDITOR
                CaptureDensityStage(graph, volume, 1);
#endif
                if (!scratch.IsValid() && (polishSurface || polishRim || smoothOutline || smoothRimHeight))
                    scratch = graph.CreateTexture(VolumeDesc("Wax density scratch", VolumeFormat, FilterMode.Bilinear));
                if (!colorScratch.IsValid() && (smoothOutline || smoothRimHeight))
                    colorScratch = graph.CreateTexture(VolumeDesc("Wax color scratch", VolumeFormat, FilterMode.Bilinear));
                if (polishSurface)
                {
                    AddPolishPass(graph, grid, dispatch, edgeDistances, volume, scratch, rim: false);
                    (volume, scratch) = (scratch, volume);
                }
                if (polishRim)
                {
                    AddPolishPass(graph, grid, dispatch, edgeDistances, volume, scratch, rim: true);
                    (volume, scratch) = (scratch, volume);
                }
#if UNITY_EDITOR
                CaptureDensityStage(graph, volume, 2);
#endif
                if (smoothOutline)
                {
                    AddOutlinePass(graph, grid, dispatch, volume, scratch, colorVolume, colorScratch);
                    (volume, scratch) = (scratch, volume);
                    (colorVolume, colorScratch) = (colorScratch, colorVolume);
                }
                if (smoothRimHeight)
                {
                    AddRimHeightPass(graph, grid, dispatch, volume, scratch, colorVolume, colorScratch);
                    (volume, scratch) = (scratch, volume);
                    (colorVolume, colorScratch) = (colorScratch, colorVolume);
                }
#if UNITY_EDITOR
                CaptureDensityStage(graph, volume, 3);
#endif

                if (FormedStamp != null)
                {
                    TextureHandle destination = !DisableS4Optimizations && scratch.IsValid()
                        ? scratch
                        : graph.CreateTexture(VolumeDesc("Wax product stamp density", VolumeFormat, FilterMode.Bilinear));
                    TextureHandle colorDestination = !DisableS4Optimizations && colorScratch.IsValid()
                        ? colorScratch
                        : graph.CreateTexture(VolumeDesc("Wax product stamp color", VolumeFormat, FilterMode.Bilinear));
                    AddFormedStampPass(graph, grid, volume, destination, colorVolume, colorDestination, FormedStamp);
                    scratch = volume;
                    volume = destination;
                    colorScratch = colorVolume;
                    colorVolume = colorDestination;
#if UNITY_EDITOR
                    CaptureDensityStage(graph, volume, 4);
#endif
                }
#if UNITY_EDITOR
                else CaptureDensityStage(graph, volume, 4); // No formed stamp: record the unchanged field.
#endif
#if UNITY_EDITOR
                CaptureDensityStage(graph, volume, 5);
#endif
                if (bubbles != null && bubbleCapacity > 0)
                {
                    TextureHandle carved = !DisableS4Optimizations && scratch.IsValid()
                        ? scratch
                        : graph.CreateTexture(VolumeDesc("Wax bubble carved density", VolumeFormat, FilterMode.Bilinear));
                    AddBubbleCarvePass(graph, grid, volume, carved);
                    scratch = volume;
                    volume = carved;
                }
#if UNITY_EDITOR
                CaptureDensityStage(graph, volume, 6);
#endif

                var resources = frameData.Get<UniversalResourceData>();
#if UNITY_EDITOR
                if (CaptureDensityVolume)
                {
                    // Copy the exact field supplied to the raymarcher. The diagnostic texture
                    // is imported only for an explicitly requested check frame.
                    var copyDesc = VolumeDesc("Wax density diagnostic copy", VolumeFormat, FilterMode.Point);
                    copyDesc.enableRandomWrite = false;
                    RenderingUtils.ReAllocateHandleIfNeeded(ref CapturedDensityVolume, copyDesc,
                        "Wax density diagnostic copy");
                    TextureHandle copy = graph.ImportTexture(CapturedDensityVolume);
                    using var builder = graph.AddUnsafePass<DensityCopyData>("Wax density: diagnostic copy", out var data);
                    data.Source = volume;
                    data.Destination = copy;
                    builder.UseTexture(volume, AccessFlags.Read);
                    builder.UseTexture(copy, AccessFlags.Write);
                    builder.SetRenderFunc(static (DensityCopyData capture, UnsafeGraphContext context) =>
                        CommandBufferHelpers.GetNativeCommandBuffer(context.cmd).CopyTexture(
                            (Texture)capture.Source, (Texture)capture.Destination));
                }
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
                    // The fallback is only safe when matte shading does not read the buffer.
                    data.EdgeDistances = shadeEdge ? edgeDistances : dispatch;
                    data.SheetMarbleColors = marbleColors;
                    data.Volume = volume;
                    data.ColorVolume = colorVolume;
                    // Supply a valid texture to the shader when its glitter branch is disabled.
                    data.GlitterVolume = hasGlitter ? glitterVolume : volume;
                    data.ShaderPass = 0;
                    data.FormedStamp = FormedStamp;
                    data.Outline = ActiveOutline ?? WaxHeadOutline.DefaultCircle;
                    data.TexDiameter = ActiveTexDiameter;
                    data.FormedBlend = FormedStamp != null ? FormedStampBlend : 0f;
                    data.Bubbles = bubbles;
                    data.BubbleCapacity = bubbleCapacity;
                    data.UsePerspectiveRay = UsePerspectiveRay;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseBuffer(data.EdgeDistances, AccessFlags.Read);
                    if (hasExtendedMarble) builder.UseBuffer(marbleColors, AccessFlags.Read);
                    builder.UseTexture(volume, AccessFlags.Read);
                    builder.UseTexture(colorVolume, AccessFlags.Read);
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
                    builder.SetRenderFunc(static (DrawData draw, RasterGraphContext context) => DrawRaymarch(draw, context));
                }
            }

            private static void DrawRaymarch(DrawData draw, RasterGraphContext context)
            {
                draw.Properties.SetVector(FormedPlaneId, draw.FormedStamp?.Plane ?? Vector4.zero);
                draw.Properties.SetFloat(FormedCenterZId, draw.FormedStamp?.CenterZ ?? 0f);
                draw.Properties.SetVectorArray(FormedOutlineId, draw.Outline.Packed);
                draw.Properties.SetFloat(FormedTexDiameterId, draw.TexDiameter);
                draw.Properties.SetFloat(FormedBlendId, draw.FormedBlend);
                draw.Properties.SetTexture(FormedHeightfieldId, draw.FormedStamp?.Heightfield ?? Texture2D.blackTexture);
                draw.Properties.SetTexture(FormedLocalFillId, draw.FormedStamp?.LocalFill ?? Texture2D.blackTexture);
                if (draw.Bubbles != null && draw.BubbleCapacity > 0)
                {
                    draw.Properties.SetBuffer(Id.Bubbles, draw.Bubbles);
                    draw.Properties.SetFloat(Id.BubbleCapacity, draw.BubbleCapacity);
                }
                else
                {
                    draw.Properties.SetBuffer(Id.Bubbles, (GraphicsBuffer)draw.Grid);
                    draw.Properties.SetFloat(Id.BubbleCapacity, 0f);
                }
                draw.Properties.SetFloat(Id.BubbleCarveMaxRadius, WaxFluidSimulation.BubbleCarveMaxRadius);
                draw.Properties.SetBuffer(Id.WaxGrid, (GraphicsBuffer)draw.Grid);
                draw.Properties.SetBuffer(Id.ThinSheetMarbleColors, (GraphicsBuffer)draw.SheetMarbleColors);
                draw.Properties.SetBuffer(Id.WaxEdgeDistances, (GraphicsBuffer)draw.EdgeDistances);
                draw.Properties.SetTexture(Id.WaxDensityVolume, (Texture)draw.Volume);
                draw.Properties.SetTexture(Id.WaxColorVolume, (Texture)draw.ColorVolume);
                draw.Properties.SetTexture(Id.WaxGlitterVolume, (Texture)draw.GlitterVolume);
                draw.Properties.SetFloat(Id.UsePerspectiveRay, draw.UsePerspectiveRay ? 1f : 0f);
                context.cmd.DrawProcedural(Matrix4x4.identity, draw.Material, draw.ShaderPass,
                    MeshTopology.Triangles, 6, 1, draw.Properties);
            }

#if UNITY_EDITOR
            private sealed class DensityCopyData
            {
                internal TextureHandle Source;
                internal TextureHandle Destination;
            }

            private void CaptureDensityStage(RenderGraph graph, TextureHandle source, int stage)
            {
                if (DensityStageCaptures == null || stage >= DensityStageCaptures.Length
                    || DensityStageCaptures[stage] == null) return;
                TextureHandle copy = graph.ImportTexture(DensityStageCaptures[stage]);
                using var builder = graph.AddUnsafePass<DensityCopyData>("Wax density: stage diagnostic copy", out var data);
                data.Source = source;
                data.Destination = copy;
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(copy, AccessFlags.Write);
                builder.SetRenderFunc(static (DensityCopyData capture, UnsafeGraphContext context) =>
                    CommandBufferHelpers.GetNativeCommandBuffer(context.cmd).CopyTexture(
                        (Texture)capture.Source, (Texture)capture.Destination));
            }
#endif

            private BufferHandle AddEdgeDistancePass(RenderGraph graph, BufferHandle grid, TextureHandle volume, bool roundRim)
            {
                // Keep plane 0 in full precision for ink and polishing. Planes 1/2 hold cold and tray Y/distance.
                BufferHandle edgeDistances = graph.CreateBuffer(new BufferDesc(3 * VolumeWidth * VolumeDepth, sizeof(float),
                    GraphicsBuffer.Target.Raw) { name = "Wax footprint edge distances and cooling" });

                using (var builder = graph.AddComputePass<RimData>("Wax density: silhouette", out var data))
                {
                    data.Compute = compute;
                    data.ProjectKernel = footprintKernel;
                    data.DistanceKernel = rimMaskKernel;
                    data.MatteRim = matteRim;
                    Vector3Int cells = matteFluid.GridSize;
                    data.CellGrid = new Vector4(cells.x, cells.y, cells.z, matteFluid.NeighborSupport);
                    data.CellOrigin = matteFluid.ActiveGridMin;
                    // Like the volume splat, these are external solver SRVs on the same GPU queue.
                    // Always bind the live set together. Cut copies disable all reads via width zero.
                    data.Positions = matteFluid.Positions;
                    data.ThermalState = matteFluid.ThermalState;
                    data.CellHeads = matteFluid.SurfaceCellHeads;
                    data.Next = matteFluid.SurfaceNext;
                    data.Grid = grid;
                    data.Footprint = builder.CreateTransientBuffer(new BufferDesc(VolumeWidth * VolumeDepth, sizeof(uint))
                        { name = "Wax horizontal squared edge distances" });
                    data.Volume = volume;
                    data.FootprintThreshold = footprintThreshold;
                    data.EdgeDistances = edgeDistances;
                    data.RimWidth = rimWidth;
                    data.PressedSurfacePolish = PressedSurfacePolish;
                    data.PressedRimPolish = PressedRimPolish;
                    data.PressedSurfaceActive = roundRim && PressedSurfaceActive;
                    builder.UseBuffer(grid, AccessFlags.Read);
                    builder.UseTexture(volume, AccessFlags.Read);
                    builder.UseBuffer(edgeDistances, AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (RimData rim, ComputeGraphContext context) =>
                    {
                        var cmd = context.cmd;
                        cmd.SetComputeFloatParam(rim.Compute, Id.RimWidth, rim.RimWidth);
                        cmd.SetComputeVectorParam(rim.Compute, Id.MatteRim, rim.MatteRim);
                        cmd.SetComputeFloatParam(rim.Compute, Id.PressedSurfacePolish, rim.PressedSurfacePolish);
                        cmd.SetComputeFloatParam(rim.Compute, Id.PressedRimPolish, rim.PressedRimPolish);
                        cmd.SetComputeIntParam(rim.Compute, Id.PressedSurfaceActive, rim.PressedSurfaceActive ? 1 : 0);
                        cmd.SetComputeVectorParam(rim.Compute, Id.VolumeSize, new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                        using (new ProfilingScope(cmd, ProjectSampler))
                        {
                            cmd.SetComputeFloatParam(rim.Compute, Id.FootprintThreshold, rim.FootprintThreshold);
                            cmd.SetComputeBufferParam(rim.Compute, rim.ProjectKernel, Id.WaxGrid, (GraphicsBuffer)rim.Grid);
                            cmd.SetComputeTextureParam(rim.Compute, rim.ProjectKernel, Id.BlurInput, rim.Volume);
                            cmd.SetComputeBufferParam(rim.Compute, rim.ProjectKernel, Id.WaxFootprint, (GraphicsBuffer)rim.Footprint);
                            // One group spans the entire X row, including inactive lanes.
                            cmd.DispatchCompute(rim.Compute, rim.ProjectKernel, 1, VolumeDepth, 1);
                        }
                        using (new ProfilingScope(cmd, DistanceSampler))
                        {
                            cmd.SetComputeBufferParam(rim.Compute, rim.DistanceKernel, Id.WaxGrid, (GraphicsBuffer)rim.Grid);
                            cmd.SetComputeTextureParam(rim.Compute, rim.DistanceKernel, Id.BlurInput, rim.Volume);
                            cmd.SetComputeVectorParam(rim.Compute, Id.WaxCellGrid, rim.CellGrid);
                            cmd.SetComputeVectorParam(rim.Compute, Id.WaxCellOrigin, rim.CellOrigin);
                            cmd.SetComputeBufferParam(rim.Compute, rim.DistanceKernel, Id.WaxPositions, rim.Positions);
                            cmd.SetComputeBufferParam(rim.Compute, rim.DistanceKernel, Id.WaxThermalState, rim.ThermalState);
                            cmd.SetComputeBufferParam(rim.Compute, rim.DistanceKernel, Id.WaxCellHeads, rim.CellHeads);
                            cmd.SetComputeBufferParam(rim.Compute, rim.DistanceKernel, Id.WaxNext, rim.Next);
                            cmd.SetComputeBufferParam(rim.Compute, rim.DistanceKernel, Id.WaxFootprint, (GraphicsBuffer)rim.Footprint);
                            cmd.SetComputeBufferParam(rim.Compute, rim.DistanceKernel, Id.WaxEdgeDistances, (GraphicsBuffer)rim.EdgeDistances);
                            cmd.DispatchCompute(rim.Compute, rim.DistanceKernel, (VolumeWidth + 7) / 8, (VolumeDepth + 7) / 8, 1);
                        }
                    });
                }
                return edgeDistances;
            }

            // Both treatments project a column map and then use it to polish the source.
            // Only the flat shoulders need a fitted plane between those dispatches.
            private void AddPolishPass(RenderGraph graph, BufferHandle grid, BufferHandle dispatch,
                BufferHandle edgeDistances, TextureHandle source, TextureHandle destination, bool rim)
            {
                string name = rim ? "Wax density: pressed rim" : "Wax density: pressed surface";
                using var builder = graph.AddComputePass<PolishData>(name, out var data);
                data.Compute = compute;
                data.Rim = rim;
                data.ProjectKernel = rim ? projectPressedRimKernel : projectShouldersKernel;
                data.FitKernel = fitShouldersKernel;
                data.PolishKernel = rim ? polishPressedRimKernel : polishSurfaceKernel;
                data.Grid = grid;
                data.EdgeDistances = edgeDistances;
                data.Columns = builder.CreateTransientBuffer(new BufferDesc(VolumeWidth * VolumeDepth, sizeof(float) * 4)
                    { name = rim ? "Wax pressed rim heights" : "Wax pressed shoulder heights" });
                data.Plane = rim ? default : builder.CreateTransientBuffer(new BufferDesc(1, sizeof(float))
                    { name = "Wax fitted shoulder height" });
                data.DispatchArgs = dispatch;
                data.Source = source;
                data.Destination = destination;
                data.PressedSurface = PressedSurface;
                data.PressedSurfaceZ = PressedSurfaceZ;
                data.Outline = ActiveOutline ?? WaxHeadOutline.DefaultCircle;
                data.TexDiameter = ActiveTexDiameter;
                data.ProtectPatternSurface = ProtectPatternSurface;
                data.Strength = rim ? PressedRimPolish : PressedSurfacePolish;
                data.DensityThreshold = densityThreshold;
                data.RimWidth = rimWidth;
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(edgeDistances, AccessFlags.Read);
                builder.UseBuffer(dispatch, AccessFlags.Read);
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(destination, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (PolishData polish, ComputeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    var shader = polish.Compute;
                    cmd.SetComputeVectorParam(shader, Id.VolumeSize, new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                    cmd.SetComputeVectorParam(shader, Id.PressedSurface, polish.PressedSurface);
                    cmd.SetComputeFloatParam(shader, Id.PressedSurfaceZ, polish.PressedSurfaceZ);
                    cmd.SetComputeVectorArrayParam(shader, FormedOutlineId, polish.Outline.Packed);
                    cmd.SetComputeFloatParam(shader, FormedTexDiameterId, polish.TexDiameter);
                    cmd.SetComputeIntParam(shader, Id.ProtectPatternSurface, polish.ProtectPatternSurface ? 1 : 0);
                    cmd.SetComputeFloatParam(shader, Id.DensityThreshold, polish.DensityThreshold);
                    cmd.SetComputeFloatParam(shader, Id.RimWidth, polish.RimWidth);
                    using (new ProfilingScope(cmd, polish.Rim ? ProjectRimSampler : ProjectShouldersSampler))
                    {
                        int kernel = polish.ProjectKernel;
                        BindPolishColumns(cmd, polish, kernel);
                        if (!polish.Rim) cmd.SetComputeFloatParam(shader, Id.StampRadius, polish.Outline.MaxRadius);
                        cmd.SetComputeBufferParam(shader, kernel, Id.WaxEdgeDistances, (GraphicsBuffer)polish.EdgeDistances);
                        cmd.SetComputeTextureParam(shader, kernel, Id.BlurInput, polish.Source);
                        cmd.DispatchCompute(shader, kernel, (VolumeWidth + 7) / 8, (VolumeDepth + 7) / 8, 1);
                    }
                    if (!polish.Rim)
                    {
                        using var scope = new ProfilingScope(cmd, FitShouldersSampler);
                        int kernel = polish.FitKernel;
                        BindPolishColumns(cmd, polish, kernel);
                        cmd.SetComputeBufferParam(shader, kernel, Id.WaxPressedPlane, (GraphicsBuffer)polish.Plane);
                        cmd.DispatchCompute(shader, kernel, 1, 1, 1);
                    }
                    using (new ProfilingScope(cmd, polish.Rim ? PolishRimSampler : PolishSurfaceSampler))
                    {
                        int kernel = polish.PolishKernel;
                        BindPolishColumns(cmd, polish, kernel);
                        cmd.SetComputeFloatParam(shader, polish.Rim ? Id.PressedRimPolish : Id.PressedSurfacePolish, polish.Strength);
                        if (!polish.Rim)
                            cmd.SetComputeBufferParam(shader, kernel, Id.WaxPressedPlane, (GraphicsBuffer)polish.Plane);
                        cmd.SetComputeTextureParam(shader, kernel, Id.BlurInput, polish.Source);
                        cmd.SetComputeTextureParam(shader, kernel, Id.WaxDensityVolume, polish.Destination);
                        cmd.DispatchCompute(shader, kernel, (GraphicsBuffer)polish.DispatchArgs, 0);
                    }
                });
            }

            private static void BindPolishColumns(ComputeCommandBuffer cmd, PolishData polish, int kernel)
            {
                cmd.SetComputeBufferParam(polish.Compute, kernel, Id.WaxGrid, (GraphicsBuffer)polish.Grid);
                cmd.SetComputeBufferParam(polish.Compute, kernel, polish.Rim ? Id.WaxRimColumns : Id.WaxShoulders,
                    (GraphicsBuffer)polish.Columns);
            }

            private void AddOutlinePass(RenderGraph graph, BufferHandle grid, BufferHandle dispatch,
                TextureHandle source, TextureHandle destination, TextureHandle colorSource, TextureHandle colorDestination)
            {
                using var builder = graph.AddComputePass<OutlineData>("Wax density: smooth outline", out var data);
                data.Compute = compute;
                data.MeasureKernel = measureOutlineKernel;
                data.ApplyKernel = applyOutlineKernel;
                data.Grid = grid;
                data.DispatchArgs = dispatch;
                if (CaptureRimDiagnostics)
                {
                    diagnosticOutlineRadii ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                        OutlineSections, sizeof(float) * 2);
                    data.Radii = graph.ImportBuffer(diagnosticOutlineRadii);
                }
                else data.Radii = builder.CreateTransientBuffer(new BufferDesc(OutlineSections, sizeof(float) * 2)
                    { name = "Wax outline current and target radii" });
                data.Source = source;
                data.Destination = destination;
                data.ColorSource = colorSource;
                data.ColorDestination = colorDestination;
                data.CenterX = PressedSurface.x; // Zero when there is no pressed surface.
                data.CenterZ = PressedSurfaceZ;
                data.PatternRadius = Mathf.Max(0f, -PressedSurface.w);
                data.Outline = ActiveOutline ?? WaxHeadOutline.DefaultCircle;
                data.TexDiameter = ActiveTexDiameter;
                data.Strength = OutlineSmoothing;
                data.SmoothingStrength = OutlineSmoothingStrength;
                data.DensityThreshold = densityThreshold;
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(dispatch, AccessFlags.Read);
                if (CaptureRimDiagnostics) builder.UseBuffer(data.Radii, AccessFlags.ReadWrite);
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(destination, AccessFlags.WriteAll);
                builder.UseTexture(colorSource, AccessFlags.Read);
                builder.UseTexture(colorDestination, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (OutlineData outline, ComputeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    var shader = outline.Compute;
                    cmd.SetComputeVectorParam(shader, Id.VolumeSize, new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                    cmd.SetComputeFloatParam(shader, Id.OutlineCenterX, outline.CenterX);
                    cmd.SetComputeFloatParam(shader, Id.OutlineCenterZ, outline.CenterZ);
                    cmd.SetComputeFloatParam(shader, Id.OutlinePatternRadius, outline.PatternRadius);
                    cmd.SetComputeFloatParam(shader, Id.StampRadius, outline.Outline.MaxRadius);
                    cmd.SetComputeVectorArrayParam(shader, FormedOutlineId, outline.Outline.Packed);
                    cmd.SetComputeFloatParam(shader, FormedTexDiameterId, outline.TexDiameter);
                    cmd.SetComputeFloatParam(shader, Id.OutlineSmoothing, outline.Strength);
                    cmd.SetComputeFloatParam(shader, Id.OutlineSmoothingStrength, outline.SmoothingStrength);
                    cmd.SetComputeFloatParam(shader, Id.DensityThreshold, outline.DensityThreshold);
                    cmd.SetComputeBufferParam(shader, outline.MeasureKernel, Id.WaxGrid, (GraphicsBuffer)outline.Grid);
                    cmd.SetComputeBufferParam(shader, outline.MeasureKernel, Id.WaxOutlineRadii, (GraphicsBuffer)outline.Radii);
                    cmd.SetComputeTextureParam(shader, outline.MeasureKernel, Id.BlurInput, outline.Source);
                    cmd.DispatchCompute(shader, outline.MeasureKernel, 1, 1, 1);

                    cmd.SetComputeBufferParam(shader, outline.ApplyKernel, Id.WaxGrid, (GraphicsBuffer)outline.Grid);
                    cmd.SetComputeBufferParam(shader, outline.ApplyKernel, Id.WaxOutlineRadii, (GraphicsBuffer)outline.Radii);
                    cmd.SetComputeTextureParam(shader, outline.ApplyKernel, Id.BlurInput, outline.Source);
                    cmd.SetComputeTextureParam(shader, outline.ApplyKernel, Id.ColorBlurInput, outline.ColorSource);
                    cmd.SetComputeTextureParam(shader, outline.ApplyKernel, Id.WaxDensityVolume, outline.Destination);
                    cmd.SetComputeTextureParam(shader, outline.ApplyKernel, Id.WaxColorVolume, outline.ColorDestination);
                    cmd.DispatchCompute(shader, outline.ApplyKernel, (GraphicsBuffer)outline.DispatchArgs, 0);
                });
            }

            private void AddRimHeightPass(RenderGraph graph, BufferHandle grid, BufferHandle dispatch,
                TextureHandle source, TextureHandle destination, TextureHandle colorSource, TextureHandle colorDestination)
            {
                using var builder = graph.AddComputePass<RimHeightData>("Wax density: smooth rim height", out var data);
                data.Compute = compute;
                data.MeasureKernel = measureRimHeightKernel;
                data.ApplyKernel = applyRimHeightKernel;
                data.Grid = grid;
                data.DispatchArgs = dispatch;
                if (CaptureRimDiagnostics)
                {
                    diagnosticRimHeights ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                        OutlineSections, sizeof(float) * 4);
                    data.Heights = graph.ImportBuffer(diagnosticRimHeights);
                }
                else data.Heights = builder.CreateTransientBuffer(new BufferDesc(OutlineSections, sizeof(float) * 4)
                    { name = "Wax rim radius, vertical shift and top height" });
                data.Source = source;
                data.Destination = destination;
                data.ColorSource = colorSource;
                data.ColorDestination = colorDestination;
                data.CenterX = PressedSurface.x;
                data.CenterZ = PressedSurfaceZ;
                data.GrooveHalfWidth = RimHeightGrooveHalfWidth;
                data.Outline = ActiveOutline ?? WaxHeadOutline.DefaultCircle;
                data.TexDiameter = ActiveTexDiameter;
                data.Smoothing = RimHeightSmoothing;
                data.DensityThreshold = densityThreshold;
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(dispatch, AccessFlags.Read);
                if (CaptureRimDiagnostics) builder.UseBuffer(data.Heights, AccessFlags.ReadWrite);
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(destination, AccessFlags.WriteAll);
                builder.UseTexture(colorSource, AccessFlags.Read);
                builder.UseTexture(colorDestination, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (RimHeightData rim, ComputeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    var shader = rim.Compute;
                    cmd.SetComputeVectorParam(shader, Id.VolumeSize, new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                    cmd.SetComputeFloatParam(shader, Id.OutlineCenterX, rim.CenterX);
                    cmd.SetComputeFloatParam(shader, Id.OutlineCenterZ, rim.CenterZ);
                    cmd.SetComputeFloatParam(shader, Id.RimHeightGrooveHalfWidth, rim.GrooveHalfWidth);
                    cmd.SetComputeVectorArrayParam(shader, FormedOutlineId, rim.Outline.Packed);
                    cmd.SetComputeFloatParam(shader, FormedTexDiameterId, rim.TexDiameter);
                    cmd.SetComputeFloatParam(shader, Id.RimHeightSmoothing, rim.Smoothing);
                    cmd.SetComputeFloatParam(shader, Id.DensityThreshold, rim.DensityThreshold);
                    cmd.SetComputeBufferParam(shader, rim.MeasureKernel, Id.WaxGrid, (GraphicsBuffer)rim.Grid);
                    cmd.SetComputeBufferParam(shader, rim.MeasureKernel, Id.WaxRimHeights, (GraphicsBuffer)rim.Heights);
                    cmd.SetComputeTextureParam(shader, rim.MeasureKernel, Id.BlurInput, rim.Source);
                    cmd.DispatchCompute(shader, rim.MeasureKernel, 1, 1, 1);

                    cmd.SetComputeBufferParam(shader, rim.ApplyKernel, Id.WaxGrid, (GraphicsBuffer)rim.Grid);
                    cmd.SetComputeBufferParam(shader, rim.ApplyKernel, Id.WaxRimHeights, (GraphicsBuffer)rim.Heights);
                    cmd.SetComputeTextureParam(shader, rim.ApplyKernel, Id.BlurInput, rim.Source);
                    cmd.SetComputeTextureParam(shader, rim.ApplyKernel, Id.ColorBlurInput, rim.ColorSource);
                    cmd.SetComputeTextureParam(shader, rim.ApplyKernel, Id.WaxDensityVolume, rim.Destination);
                    cmd.SetComputeTextureParam(shader, rim.ApplyKernel, Id.WaxColorVolume, rim.ColorDestination);
                    cmd.DispatchCompute(shader, rim.ApplyKernel, (GraphicsBuffer)rim.DispatchArgs, 0);
                });
            }

            private void AddBubbleCarvePass(RenderGraph graph, BufferHandle grid, TextureHandle source,
                TextureHandle destination)
            {
                using var builder = graph.AddComputePass<BubbleCarveData>("Wax density: carve bubble pits", out var data);
                data.Compute = compute;
                data.Kernel = carveBubblePitsKernel;
                data.Bubbles = bubbles;
                data.BubbleCapacity = bubbleCapacity;
                data.Grid = grid;
                data.Source = source;
                data.Destination = destination;
                data.DensityThreshold = densityThreshold;
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(destination, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (BubbleCarveData carve, ComputeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    var shader = carve.Compute;
                    int kernel = carve.Kernel;
                    cmd.SetComputeIntParam(shader, Id.BubbleCapacity, carve.BubbleCapacity);
                    cmd.SetComputeFloatParam(shader, Id.BubbleCarveMaxRadius, WaxFluidSimulation.BubbleCarveMaxRadius);
                    cmd.SetComputeFloatParam(shader, Id.DensityThreshold, carve.DensityThreshold);
                    cmd.SetComputeBufferParam(shader, kernel, Id.WaxGrid, (GraphicsBuffer)carve.Grid);
                    cmd.SetComputeBufferParam(shader, kernel, Id.Bubbles, carve.Bubbles);
                    cmd.SetComputeTextureParam(shader, kernel, Id.BlurInput, carve.Source);
                    cmd.SetComputeTextureParam(shader, kernel, Id.WaxDensityVolume, carve.Destination);
                    cmd.DispatchCompute(shader, kernel, VolumeWidth / 8, VolumeDepth / 8, 1);
                });
            }

            private void AddBlurPass(RenderGraph graph, BufferHandle grid, BufferHandle dispatch, BufferHandle edgeDistances,
                TextureHandle source, TextureHandle destination, TextureHandle colorSource, TextureHandle colorDestination)
            {
                using var builder = graph.AddComputePass<BlurData>("Wax density: separable blur", out var data);
                data.Compute = compute;
                data.Kernel = activeBlurKernel == rimBlurKernel && ColorCutoff == 1f
                    ? fullCutoffRimBlurKernel : activeBlurKernel;
                data.Grid = grid;
                data.DispatchArgs = dispatch;
                data.EdgeDistances = edgeDistances;
                data.Source = source;
                data.Destination = destination;
                data.ColorSource = colorSource;
                data.ColorDestination = colorDestination;
                data.Radius = blurRadius;
                data.Strength = blurStrength;
                data.RangeScale = blurRangeScale;
                data.RimWidth = rimWidth;
                data.RimStrength = rimStrength;
                data.RimProfileRadius = PressedRimBlurRadius;
                data.PressedSurfaceActive = PressedSurfaceActive;
                data.PressedSurface = PressedSurface;
                data.PressedSurfaceZ = PressedSurfaceZ;
                data.Outline = ActiveOutline ?? WaxHeadOutline.DefaultCircle;
                data.TexDiameter = ActiveTexDiameter;
                data.ProtectPatternSurface = ProtectPatternSurface;
                data.ColorCutoff = ColorCutoff;
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(dispatch, AccessFlags.Read);
                if (edgeDistances.IsValid()) builder.UseBuffer(edgeDistances, AccessFlags.Read);
                // Y overwrites the original volume. X and Z overwrite the filtered volume.
                builder.UseTexture(source, AccessFlags.ReadWrite);
                builder.UseTexture(destination, AccessFlags.WriteAll);
                builder.UseTexture(colorSource, AccessFlags.ReadWrite);
                builder.UseTexture(colorDestination, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (BlurData blur, ComputeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    cmd.SetComputeVectorParam(blur.Compute, Id.VolumeSize, new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                    cmd.SetComputeFloatParam(blur.Compute, Id.BlurRadius, blur.Radius);
                    cmd.SetComputeFloatParam(blur.Compute, Id.BlurStrength, blur.Strength);
                    cmd.SetComputeFloatParam(blur.Compute, Id.BlurRangeScale, blur.RangeScale);
                    cmd.SetComputeFloatParam(blur.Compute, Id.ColorCutoff, blur.ColorCutoff);
                    cmd.SetComputeFloatParam(blur.Compute, Id.ColorFilterOffset, ColorFilterOffset);
                    cmd.SetComputeVectorArrayParam(blur.Compute, FormedOutlineId, blur.Outline.Packed);
                    cmd.SetComputeFloatParam(blur.Compute, FormedTexDiameterId, blur.TexDiameter);
                    if (blur.EdgeDistances.IsValid())
                    {
                        cmd.SetComputeFloatParam(blur.Compute, Id.RimWidth, blur.RimWidth);
                        cmd.SetComputeFloatParam(blur.Compute, Id.RimStrength, blur.RimStrength);
                        cmd.SetComputeFloatParam(blur.Compute, Id.RimProfileRadius, blur.RimProfileRadius);
                        cmd.SetComputeVectorParam(blur.Compute, Id.PressedSurface, blur.PressedSurface);
                        cmd.SetComputeFloatParam(blur.Compute, Id.PressedSurfaceZ, blur.PressedSurfaceZ);
                        cmd.SetComputeIntParam(blur.Compute, Id.PressedSurfaceActive, blur.PressedSurfaceActive ? 1 : 0);
                        cmd.SetComputeIntParam(blur.Compute, Id.ProtectPatternSurface, blur.ProtectPatternSurface ? 1 : 0);
                        cmd.SetComputeFloatParam(blur.Compute, Id.StampRadius, blur.Outline.MaxRadius);
                        cmd.SetComputeBufferParam(blur.Compute, blur.Kernel, Id.WaxEdgeDistances, (GraphicsBuffer)blur.EdgeDistances);
                    }
                    cmd.SetComputeBufferParam(blur.Compute, blur.Kernel, Id.WaxGrid, (GraphicsBuffer)blur.Grid);
                    DispatchBlur(cmd, blur, BlurXSampler, Vector3.right, blur.Source, blur.Destination, blur.ColorSource, blur.ColorDestination);
                    DispatchBlur(cmd, blur, BlurYSampler, Vector3.up, blur.Destination, blur.Source, blur.ColorDestination, blur.ColorSource);
                    DispatchBlur(cmd, blur, BlurZSampler, Vector3.forward, blur.Source, blur.Destination, blur.ColorSource, blur.ColorDestination);
                });
            }

            private static void DispatchBlur(ComputeCommandBuffer cmd, BlurData blur, ProfilingSampler sampler,
                Vector4 axis, TextureHandle source, TextureHandle destination, TextureHandle colorSource, TextureHandle colorDestination)
            {
                using var scope = new ProfilingScope(cmd, sampler);
                cmd.SetComputeVectorParam(blur.Compute, Id.BlurAxis, axis);
                cmd.SetComputeTextureParam(blur.Compute, blur.Kernel, Id.BlurInput, source);
                cmd.SetComputeTextureParam(blur.Compute, blur.Kernel, Id.ColorBlurInput, colorSource);
                cmd.SetComputeTextureParam(blur.Compute, blur.Kernel, Id.WaxDensityVolume, destination);
                cmd.SetComputeTextureParam(blur.Compute, blur.Kernel, Id.WaxColorVolume, colorDestination);
                cmd.DispatchCompute(blur.Compute, blur.Kernel, (GraphicsBuffer)blur.DispatchArgs, 0);
            }

            private void AddSpoonBlurPass(RenderGraph graph, BufferHandle grid, BufferHandle dispatch,
                TextureHandle source, TextureHandle destination)
            {
                using var builder = graph.AddComputePass<SpoonBlurData>("Wax density: tilted spoon blur", out var data);
                data.Compute = compute;
                data.Kernel = spoonBlurKernel;
                data.Grid = grid;
                data.DispatchArgs = dispatch;
                data.Source = source;
                data.Destination = destination;
                data.WorldToSpoon = worldToSpoon;
                data.Strength = SpoonBlurStrength;
                data.SpoonContact = spoonContact;
                data.SpoonShape = spoonShape;
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(dispatch, AccessFlags.Read);
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(destination, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (SpoonBlurData blur, ComputeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    cmd.SetComputeVectorParam(blur.Compute, Id.VolumeSize, new Vector4(VolumeWidth, VolumeHeight, VolumeDepth, 0f));
                    cmd.SetComputeMatrixParam(blur.Compute, Id.WorldToSpoon, blur.WorldToSpoon);
                    cmd.SetComputeVectorParam(blur.Compute, Id.SpoonContact, blur.SpoonContact);
                    cmd.SetComputeVectorParam(blur.Compute, Id.SpoonShape, blur.SpoonShape);
                    cmd.SetComputeFloatParam(blur.Compute, Id.SpoonBlurStrength, blur.Strength);
                    cmd.SetComputeBufferParam(blur.Compute, blur.Kernel, Id.WaxGrid, (GraphicsBuffer)blur.Grid);
                    cmd.SetComputeTextureParam(blur.Compute, blur.Kernel, Id.BlurInput, blur.Source);
                    cmd.SetComputeTextureParam(blur.Compute, blur.Kernel, Id.WaxDensityVolume, blur.Destination);
                    cmd.DispatchCompute(blur.Compute, blur.Kernel, (GraphicsBuffer)blur.DispatchArgs, 0);
                });
            }

            private static TextureDesc VolumeDesc(string name, GraphicsFormat format, FilterMode filter,
                int downsample = 1)
            {
                return new TextureDesc(VolumeWidth / downsample, VolumeHeight / downsample)
                {
                    name = name,
                    slices = VolumeDepth / downsample,
                    dimension = TextureDimension.Tex3D,
                    colorFormat = format,
                    enableRandomWrite = true,
                    filterMode = filter,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            private static void BindSums(ComputeCommandBuffer cmd, FieldData field, int kernel)
            {
                cmd.SetComputeBufferParam(field.Compute, kernel, Id.WaxGrid, (GraphicsBuffer)field.Grid);
                cmd.SetComputeTextureParam(field.Compute, kernel, Id.DensitySum, field.Density);
                cmd.SetComputeTextureParam(field.Compute, kernel, Id.ColorWeightSum, field.ColorWeight);
                cmd.SetComputeTextureParam(field.Compute, kernel, Id.RedWeightSum, field.RedWeight);
                cmd.SetComputeTextureParam(field.Compute, kernel, Id.GreenWeightSum, field.GreenWeight);
                cmd.SetComputeTextureParam(field.Compute, kernel, Id.BlueWeightSum, field.BlueWeight);
                if (field.GlitterUnits != null)
                    cmd.SetComputeBufferParam(field.Compute, kernel, Id.GlitterSums, (GraphicsBuffer)field.GlitterSums);
            }

            private static float CalculateRestDensity(float spacing, float splatRadius)
            {
                int radiusInParticles = Mathf.CeilToInt(splatRadius / spacing);
                float ratio = spacing / splatRadius;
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
