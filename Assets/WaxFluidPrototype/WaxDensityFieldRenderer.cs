using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Sealingwax.Prototype
{
    internal enum WaxRaymarchDebugDisplayMode
    {
        Normal = 0,
        HitMask = 1,
        HitDepth = 2,
        GeometryNormal = 3,
        LightingNormal = 4,
    }

    internal sealed partial class WaxDensityFieldRenderer : IDisposable
    {
        internal const float MinThreshold = 0.2f;
        internal const float MaxThreshold = 0.8f;
        internal const int MinSteps = 32;
        internal const int MaxSteps = 128;
        internal const float MinBlurRadius = WaxFluidSimulation.Spacing * 0.5f;
        internal const float MaxBlurRadius = WaxFluidSimulation.Spacing * 2f;
        internal const float DefaultBlurRadius = MaxBlurRadius;
        internal const float DefaultSpoonBlurStrength = 0.85f; // 仮: スプーンのボウル内の追加ぼかし。
        internal const float RimProfileBlurRadius = WaxFluidSimulation.Spacing * 2f;
        internal const float LegacyRimProfileBlurRadius = WaxFluidSimulation.Spacing * 1.5f;
        internal const float DefaultBlurStrength = 1f;
        internal const float DefaultColorSmoothing = 1.00f;
        internal const float DefaultColorCutoff = 1.00f;
        internal const float ColorFilterOffset = WaxFluidSimulation.Spacing * 1.5f;
        // 暫定: レイマーチの色差ベース境界強調定数。強度 0 で完全にニュートラル（無強調）。
        internal const float DefaultColorEmphasisStrength = 0.85f;
        internal const float DefaultColorEmphasisThresholdLo = 0.03f;
        internal const float DefaultColorEmphasisThresholdHi = 0.14f;
        internal const float DefaultEdgePreservationStrength = 0.25f;
        internal const float MinRimWidth = WaxFluidSimulation.Spacing;
        internal const float MaxRimWidth = WaxFluidSimulation.Spacing * 4f;
        internal const float DefaultRimWidth = WaxFluidSimulation.Spacing * 2f;
        internal const float DefaultRimStrength = 1f;
        internal const float DefaultPressedSurfacePolish = 1f;
        internal const float DefaultOutlineSmoothingStrength = 1.00f; // 仮: 輪郭平滑化（モード3以上）の強さ。GUI スライダーの既定値。
        internal const float MaxOutlineSmoothingStrength = 1.5f;
        internal const float DefaultRimHeightSmoothingStrength = 1.00f; // Cancel the common height residual at full weight.
        internal const float MaxRimHeightSmoothingStrength = 1.5f;
        internal const float DefaultFormedEdgeSmoothingStrength = 1.00f;
        internal const float MaxFormedEdgeSmoothingStrength = 1.5f;
        // Matches WaxDensityRaymarch.shader's default key light (-0.84, 0.44, -0.31).
        internal const float DefaultDebugLightAzimuthDegrees = 200.3f;
        internal const float DefaultDebugLightElevationDegrees = 26.2f;

        private static readonly int WaxGlossId = Shader.PropertyToID("_WaxGloss");
        private static readonly int WaxRimId = Shader.PropertyToID("_WaxRim");
        private static readonly int WaxReliefId = Shader.PropertyToID("_WaxRelief");

        private const GraphicsFormat VolumeFormat = GraphicsFormat.R16G16B16A16_SFloat;
        private const string OutlineSmoothingStrengthKey = "WaxOutlineSmoothingStrength";
        private const string RimHeightSmoothingStrengthKey = "WaxRimHeightSmoothingStrength";
        private const string FormedEdgeSmoothingStrengthKey = "WaxFormedEdgeSmoothingStrength";
        private readonly Camera camera;
        private Camera cameraDataSource;
        private UniversalAdditionalCameraData cameraData;
        private readonly WaxFluidSimulation fluid;
        private readonly Material material;
        private readonly DensityPass pass;
        private int cutParticleCount;
        private ComputeBuffer cutGlitterUnits;
        private bool cutHasGlue;
        private Vector4 spoonFloor;
        private Vector4 pressedSurface;
        private float pressedSurfaceZ;
        private bool pressedSurfaceActive;
        // Preserve the unformed branches until the diagnostic can measure how much smoothing they tolerate.
        internal bool ProtectPatternSurface { get; set; } = true;
        private float pressedRimFade;
        private (float gloss, float rim, float relief)? finish;

        // S-4（項目49）前後比較用。通常プレイでは false（最適化有効）。
        internal bool DisableS4Optimizations { get; set; }
        internal bool Enabled { get; set; }
        internal bool CaptureRimDiagnostics { get; set; }
        internal WaxSurfaceDetails Details { get; set; }
        internal bool UseMatteRim { get; set; } = true;
        internal const float MatteWidth = 1f; // mm inward from the tray-side footprint
        internal Vector4 MatteStamp { get; set; }
        internal float MatteStampZ { get; set; }
        // Half the density of a regular interior lattice puts the iso-surface near the outer particle layer.
        internal float DensityThreshold { get; set; } = 0.5f;
        // 64 steps cover 12 mm at half-voxel spacing, including typical oblique views of the thin imprint.
        internal int RaymarchSteps { get; set; } = 64;
        internal float BlurRadius { get; set; } = DefaultBlurRadius;
        internal float BlurStrength { get; set; } = DefaultBlurStrength;
        internal float SpoonBlurStrength { get; set; } = DefaultSpoonBlurStrength;
        internal float ColorSmoothing { get; set; } = DefaultColorSmoothing;
        internal float ColorCutoff { get; set; } = DefaultColorCutoff;
        internal float ColorEmphasisStrength { get; set; } = DefaultColorEmphasisStrength;
        internal float ColorEmphasisThresholdLo { get; set; } = DefaultColorEmphasisThresholdLo;
        internal float ColorEmphasisThresholdHi { get; set; } = DefaultColorEmphasisThresholdHi;
        internal float GlitterBrightness { get; set; } = WaxGlitter.DefaultBrightness;
        internal float GlitterTransmissionDepth { get; set; } = WaxGlitter.DefaultTransmissionDepth;
        internal float GlitterAuroraShift { get; set; } = WaxGlitter.DefaultAuroraShift;
        internal WaxPowderCoating? Powder { get; set; }
        internal WaxThinSheetPlacement ThinSheet { get; set; }
        internal WaxSpoonFilmPlacement SpoonFilmSheet { get; set; }
        internal WaxPoolFilmPlacement PoolFilmSheet { get; set; }
        internal bool HasUnderlaySheet => ThinSheet != null || SpoonFilmSheet != null;
        internal bool HasPoolFilm => PoolFilmSheet != null;
        internal bool HasPlacedSheet => HasUnderlaySheet || HasPoolFilm;
        internal bool PlacedSheetReadyToPress => (ThinSheet == null || ThinSheet.ReadyToPress)
            && (SpoonFilmSheet == null || SpoonFilmSheet.ReadyToPress);
        internal bool UseEdgePreservingBlur { get; set; } = true;
        internal float EdgePreservationStrength { get; set; } = DefaultEdgePreservationStrength;
        internal bool UseRimRounding { get; set; } = true;
        internal float RimWidth { get; set; } = DefaultRimWidth;
        internal float RimStrength { get; set; } = DefaultRimStrength;
        internal bool UsePressedRimPolish { get; set; } = true;
        // Share the rim polish toggle and descent fade. The stage check can isolate the outline warp.
        internal float? OutlineSmoothingOverride { get; set; }
        // 検証メニューは自分のレンダラーを作るため PlayerPrefs 経由で共有する。未保存時は既定値 1.00（対象成分の完全相殺）。
        internal float OutlineSmoothingStrength { get; set; } = LoadOutlineSmoothingStrength();
        internal float? RimHeightSmoothingOverride { get; set; }
        internal float RimHeightSmoothingStrength { get; set; } = LoadRimHeightSmoothingStrength();
        internal float FormedEdgeSmoothingStrength { get; set; } = LoadFormedEdgeSmoothingStrength();
        internal WaxRaymarchDebugDisplayMode DebugDisplayMode { get; set; } = WaxRaymarchDebugDisplayMode.Normal;
        // Item 135+: A/B comparison toggle for physics-driven forming display.
        // When false, the formed stamp is not passed to display, showing only what particles hold.
        internal bool FormingOverlayEnabled { get; set; } = true;
        // Validation override to evaluate forming at completed blend (1.0) immediately after press.
        internal float? FormedStampBlendOverride { get; set; }
        internal bool DebugLightOverride { get; set; }
        internal float DebugLightAzimuthDegrees { get; set; } = DefaultDebugLightAzimuthDegrees;
        internal float DebugLightElevationDegrees { get; set; } = DefaultDebugLightElevationDegrees;
        internal bool PressedRimPolishActive => PressedRimPolishWeight > 0f;
        internal float PressedRimPolishWeight => UsePressedRimPolish && pressedSurfaceActive && cutParticleCount == 0
            && UseRimRounding && RimStrength > 0f && UseEdgePreservingBlur && EdgePreservationStrength > 0f
            && BlurStrength > 0f ? Mathf.Clamp01(RimStrength) * pressedRimFade : 0f;
        internal float PressedRimFadeValue => pressedRimFade;
        internal bool PressedSurfaceActiveValue => pressedSurfaceActive;
        internal (Vector2[] outline, Vector4[] heights)? ReadRimDiagnostics() => pass?.ReadRimDiagnostics();
        internal float PressedRimBlurRadius
        {
            get
            {
                float radius = EffectiveBlurRadius;
                return PressedRimPolishActive
                    ? Mathf.Lerp(radius, Mathf.Min(radius, RimProfileBlurRadius), pressedRimFade)
                    : radius;
            }
        }
        internal float PressedSurfacePolish { get; set; } = DefaultPressedSurfacePolish;
        internal bool PressedSurfacePolishActive => pressedSurfaceActive && cutParticleCount == 0
            && PressedSurfacePolish > 0f;
        internal string Error { get; }
        private float EffectiveBlurRadius => BlurStrength > 0f ? Mathf.Clamp(BlurRadius, MinBlurRadius, MaxBlurRadius) : 0f;

        private static float LoadClampedPref(string key, float defaultValue, float max) =>
            Mathf.Clamp(PlayerPrefs.GetFloat(key, defaultValue), 0f, max);

        private static void SaveClampedPref(string key, float value, float max)
        {
            PlayerPrefs.SetFloat(key, Mathf.Clamp(value, 0f, max));
            PlayerPrefs.Save();
        }

        internal static float LoadOutlineSmoothingStrength() =>
            LoadClampedPref(OutlineSmoothingStrengthKey, DefaultOutlineSmoothingStrength, MaxOutlineSmoothingStrength);

        internal static void SaveOutlineSmoothingStrength(float value) =>
            SaveClampedPref(OutlineSmoothingStrengthKey, value, MaxOutlineSmoothingStrength);

        private static float LoadRimHeightSmoothingStrength() =>
            LoadClampedPref(RimHeightSmoothingStrengthKey, DefaultRimHeightSmoothingStrength, MaxRimHeightSmoothingStrength);

        internal static void SaveRimHeightSmoothingStrength(float value) =>
            SaveClampedPref(RimHeightSmoothingStrengthKey, value, MaxRimHeightSmoothingStrength);

        private static float LoadFormedEdgeSmoothingStrength() =>
            LoadClampedPref(FormedEdgeSmoothingStrengthKey, DefaultFormedEdgeSmoothingStrength, MaxFormedEdgeSmoothingStrength);

        internal static void SaveFormedEdgeSmoothingStrength(float value) =>
            SaveClampedPref(FormedEdgeSmoothingStrengthKey, value, MaxFormedEdgeSmoothingStrength);

        internal WaxDensityFieldRenderer(Camera camera, WaxFluidSimulation fluid, bool linkSamplingToParticles = false)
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
            pass = new DensityPass(compute, material, fluid, linkSamplingToParticles);
            SetFinish(0.85f, 0.3f, 1f);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        internal void SetParticleBuffers(ComputeBuffer positions, ComputeBuffer colorUnits, int cutCount,
            ComputeBuffer glitterUnits, bool hasGlue)
        {
            cutParticleCount = cutCount;
            cutGlitterUnits = glitterUnits;
            cutHasGlue = hasGlue;
            pass?.SetParticleBuffers(positions, colorUnits);
        }

        internal void SetFinish(float gloss, float rim, float relief)
        {
            if (material == null || finish == (gloss, rim, relief)) return;
            finish = (gloss, rim, relief);
            material.SetFloat(WaxGlossId, gloss);
            material.SetFloat(WaxRimId, rim);
            material.SetFloat(WaxReliefId, relief);
        }

        internal void SetLevelSpoon(Vector3 floor, float strength)
        {
            spoonFloor = new Vector4(floor.x, floor.y, floor.z, Mathf.Clamp01(strength));
        }

        private const float PatternProtectionRadius = WaxStampHeightfield.Radius;

        internal (float residual, float formed, float shoulder, float connectionResidual, float maxShift,
            float connection, float redistribution)?
            ReadFormingVolumeBalance(bool includeComponents = false) =>
                pass?.ReadFormingVolumeBalance(fluid.FormedStamp, includeComponents);

        internal void SetPressedSurface(float? height, float tilt, float offset, float grooveWidth, float rimFade,
            float centerZ = 0f)
        {
            pressedSurfaceActive = height.HasValue;
            float protection = fluid.UsesPatternStamp ? -PatternProtectionRadius : 0.5f * grooveWidth;
            pressedSurface = height.HasValue
                ? new Vector4(offset, height.Value, Mathf.Tan(tilt), protection)
                : Vector4.zero;
            pressedSurfaceZ = height.HasValue ? centerZ : 0f;
            pressedRimFade = Mathf.Clamp01(rimFade);
        }

        internal void ClearSurfaceCoatings()
        {
            Powder = null;
        }

#if UNITY_EDITOR
        internal void EnableDepthCapture() => pass.CaptureDepth = true;
        internal void EnableGridCapture() => pass.CapturedGrid ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, 4, sizeof(float) * 4);
        internal void EnableDensityVolumeCapture() => pass.CaptureDensityVolume = true;
        internal void DisableDensityVolumeCapture() => pass.CaptureDensityVolume = false;
        internal RenderTexture CapturedDensityVolume => pass?.CapturedDensityVolume?.rt;
        internal void SetDensityStageCaptures(RTHandle[] captures) => pass.DensityStageCaptures = captures;
        internal Vector4[] CapturedGridData
        {
            get
            {
                var grid = new Vector4[4];
                pass.CapturedGrid.GetData(grid);
                return grid;
            }
        }
        internal float CapturedVoxelSize
        {
            get
            {
                var grid = new Vector4[1];
                pass.CapturedGrid.GetData(grid, 0, 0, 1);
                return grid[0].w;
            }
        }
        internal float BaseVoxelSize => pass.BaseVoxelSize;
        internal float SplatRadius => pass.SplatRadius;
        internal RenderTexture CapturedDepth => pass?.CapturedDepth?.rt;
        internal Vector4 PressedSurfacePlane => pressedSurface;
#endif

        internal static (Vector3 originWS, Vector3 directionWS) BuildRay(
            Vector2 clipXY,
            bool perspective,
            Vector3 cameraPositionWS,
            Matrix4x4 viewMatrix,
            Matrix4x4 projectionMatrix,
            Matrix4x4 inverseViewProjectionMatrix,
            float nearClipValue)
        {
            if (perspective)
            {
                var viewDirVS = new Vector3(
                    (clipXY.x + projectionMatrix.m02) / projectionMatrix.m00,
                    (clipXY.y + projectionMatrix.m12) / projectionMatrix.m11,
                    -1f);
                // Matches HLSL mul(viewDirVS, (float3x3)UNITY_MATRIX_V) (row-vector times upper-left 3x3).
                var worldDir = new Vector3(
                    viewDirVS.x * viewMatrix.m00 + viewDirVS.y * viewMatrix.m10 + viewDirVS.z * viewMatrix.m20,
                    viewDirVS.x * viewMatrix.m01 + viewDirVS.y * viewMatrix.m11 + viewDirVS.z * viewMatrix.m21,
                    viewDirVS.x * viewMatrix.m02 + viewDirVS.y * viewMatrix.m12 + viewDirVS.z * viewMatrix.m22);
                return (cameraPositionWS, worldDir.normalized);
            }

            Vector4 posH = inverseViewProjectionMatrix * new Vector4(clipXY.x, clipXY.y, nearClipValue, 1f);
            Vector3 originWS = new Vector3(posH.x, posH.y, posH.z) / posH.w;
            var directionWS = new Vector3(-viewMatrix.m20, -viewMatrix.m21, -viewMatrix.m22);
            return (originWS, directionWS);
        }

        internal static Vector2 ComputeRayInterval(Vector3 origin, Vector3 direction, Vector3 size, float farLimit)
        {
            // Mirrors HLSL RayInterval in Resources/WaxDensityRaymarch.shader.
            float sx = (direction.x >= 0f ? 1f : -1f) * Mathf.Max(Mathf.Abs(direction.x), 1e-6f);
            float sy = (direction.y >= 0f ? 1f : -1f) * Mathf.Max(Mathf.Abs(direction.y), 1e-6f);
            float sz = (direction.z >= 0f ? 1f : -1f) * Mathf.Max(Mathf.Abs(direction.z), 1e-6f);
            var inv = new Vector3(1f / sx, 1f / sy, 1f / sz);
            var low = new Vector3(-origin.x * inv.x, -origin.y * inv.y, -origin.z * inv.z);
            var high = new Vector3((size.x - origin.x) * inv.x, (size.y - origin.y) * inv.y, (size.z - origin.z) * inv.z);
            float enterX = Mathf.Min(low.x, high.x);
            float enterY = Mathf.Min(low.y, high.y);
            float enterZ = Mathf.Min(low.z, high.z);
            float leaveX = Mathf.Max(low.x, high.x);
            float leaveY = Mathf.Max(low.y, high.y);
            float leaveZ = Mathf.Max(low.z, high.z);
            return new Vector2(
                Mathf.Max(0f, Mathf.Max(enterX, Mathf.Max(enterY, enterZ))),
                Mathf.Min(farLimit, Mathf.Min(leaveX, Mathf.Min(leaveY, leaveZ))));
        }

        internal static Vector2 ComputePerspectiveRayInterval(
            Vector3 origin,
            Vector3 direction,
            Vector3 cameraForward,
            Vector3 size,
            float nearClip,
            float farClip,
            float voxelSize)
        {
            float cosAngle = Mathf.Max(1e-4f, Vector3.Dot(direction, cameraForward));
            float nearVoxel = (nearClip / cosAngle) / voxelSize;
            float farVoxel = (farClip / cosAngle) / voxelSize;
            Vector2 interval = ComputeRayInterval(origin, direction, size, farVoxel);
            interval.x = Mathf.Max(interval.x, nearVoxel);
            return interval;
        }

        private void BeginCamera(ScriptableRenderContext context, Camera renderingCamera)
        {
            if (renderingCamera != camera) return;
            if (!Enabled) return;
            bool showingCutParticles = cutParticleCount > 0;
            int count = showingCutParticles ? cutParticleCount : fluid.Count;
            if (count == 0) return;

            bool carveBubbles = !showingCutParticles && fluid.ReadOnlyBubbles != null
                && (fluid.MayHaveBubbles || DisableS4Optimizations);
            pass.DisableS4Optimizations = DisableS4Optimizations;
            pass.SetBubbles(carveBubbles ? fluid.ReadOnlyBubbles : null,
                carveBubbles ? WaxFluidSimulation.BubbleCapacity : 0);
            WaxFormedStamp formedStamp = showingCutParticles || !FormingOverlayEnabled ? null : fluid.FormedStamp;
            pass.FormedStamp = formedStamp;
            pass.ActiveOutline = formedStamp?.Outline ?? fluid.ActiveStampOutline;
            pass.ActiveTexDiameter = formedStamp?.FormingDiameter ?? WaxStampHeightfield.Diameter;
            pass.FormedStampBlend = formedStamp != null
                ? Mathf.Clamp01(FormedStampBlendOverride ?? fluid.FormedStampBlend)
                : 0f;
            pass.ParticleCount = count;
            WaxSurfaceDetails details = showingCutParticles ? default : Details;
            if (carveBubbles && details.Pit.w > 0f && HasCarvedPitBubble(fluid.BubbleSamples, details.Pit))
                details = details.WithoutPit();
            pass.SetDetails(details);
            bool matte = UseMatteRim && !showingCutParticles;
            if (matte) fluid.EnsureSurfaceGrid();
            Vector4 guard = MatteStamp;
            float guardZ = MatteStampZ;
            if (guard.w == 0f && pressedSurfaceActive)
            {
                guard = new Vector4(pressedSurface.x, pressedSurface.y, pressedSurface.z, WaxFluidSimulation.StampRadius);
                guardZ = pressedSurfaceZ;
            }
            pass.SetMatte(fluid, matte ? MatteWidth : 0f, guard, guardZ);
            pass.ColorSmoothing = Mathf.Clamp01(ColorSmoothing);
            pass.ColorCutoff = Mathf.Clamp01(ColorCutoff);
            pass.ColorEmphasisStrength = Mathf.Max(0f, ColorEmphasisStrength);
            pass.ColorEmphasisThresholdLo = Mathf.Max(0f, ColorEmphasisThresholdLo);
            pass.ColorEmphasisThresholdHi = Mathf.Max(pass.ColorEmphasisThresholdLo + 1e-4f, ColorEmphasisThresholdHi);
            pass.HasGlue = showingCutParticles ? cutHasGlue : fluid.HasGlue;
            ComputeBuffer liveGlitter = fluid.HasGlitter ? fluid.GlitterUnits : null;
            pass.SetGlitter(showingCutParticles ? cutGlitterUnits : liveGlitter, GlitterBrightness,
                GlitterTransmissionDepth, GlitterAuroraShift);
            pass.SetSurfaceCoatings(showingCutParticles ? null : Powder);
            WaxThinSheetShaderData sheetData = default;
            if (!showingCutParticles)
            {
                if (ThinSheet != null) sheetData = ThinSheet.ShaderData;
                else if (SpoonFilmSheet != null) sheetData = SpoonFilmSheet.ShaderData;
                else if (PoolFilmSheet != null) sheetData = PoolFilmSheet.ShaderData;
            }
            pass.SetThinSheet(sheetData);
            pass.SpoonFloor = spoonFloor;
            bool spoonActive = fluid.SpoonActive && !showingCutParticles;
            pass.SetSpoonContact(spoonActive, fluid.SpoonToWorld);
            pass.SpoonBlurStrength = spoonActive ? SpoonBlurWeight() : 0f;
            pass.PressedSurface = showingCutParticles ? Vector4.zero : pressedSurface;
            pass.PressedSurfaceZ = showingCutParticles ? 0f : pressedSurfaceZ;
            pass.PressedSurfaceActive = !showingCutParticles && pressedSurfaceActive;
            pass.ProtectPatternSurface = ProtectPatternSurface;
            pass.PressedSurfacePolish = PressedSurfacePolishActive ? Mathf.Clamp01(PressedSurfacePolish) : 0f;
            float effectiveBlurRadius = EffectiveBlurRadius;
            float pressedRimPolish = PressedRimPolishWeight;
            pass.PressedRimPolish = pressedRimPolish;
            pass.PressedRimBlurRadius = pressedRimPolish > 0f
                ? Mathf.Lerp(effectiveBlurRadius, Mathf.Min(effectiveBlurRadius, RimProfileBlurRadius), pressedRimFade)
                : effectiveBlurRadius;
            pass.OutlineSmoothing = Mathf.Clamp01(OutlineSmoothingOverride ?? pressedRimPolish);
            pass.OutlineSmoothingStrength = Mathf.Clamp(OutlineSmoothingStrength, 0f, MaxOutlineSmoothingStrength);
            pass.RimHeightSmoothing = showingCutParticles ? 0f : Mathf.Clamp01(RimHeightSmoothingOverride ?? pressedRimPolish)
                * Mathf.Clamp(RimHeightSmoothingStrength, 0f, MaxRimHeightSmoothingStrength);
            pass.SetFormedEdgeSmoothing(FormedEdgeSmoothingStrength);
            Vector4 debugLightDir = Vector4.zero;
            if (DebugLightOverride)
            {
                float azim = DebugLightAzimuthDegrees * Mathf.Deg2Rad;
                float elev = Mathf.Clamp(DebugLightElevationDegrees, 1f, 89f) * Mathf.Deg2Rad;
                float cosElev = Mathf.Cos(elev);
                debugLightDir = new Vector4(cosElev * Mathf.Cos(azim), Mathf.Sin(elev), cosElev * Mathf.Sin(azim), 1f);
            }
            pass.SetDebugDisplay((int)DebugDisplayMode, debugLightDir);
            // The 09-9 override runs without a pressed plane, but still has the fixture's groove.
            pass.RimHeightGrooveHalfWidth = pressedSurfaceActive ? pressedSurface.w
                : fluid.UsesPatternStamp ? -PatternProtectionRadius : 0.5f * fluid.GrooveWidth;
            pass.CaptureRimDiagnostics = CaptureRimDiagnostics;
            pass.SetRaymarchSettings(DensityThreshold, RaymarchSteps, effectiveBlurRadius, BlurStrength,
                UseEdgePreservingBlur, EdgePreservationStrength, RimWidth, UseRimRounding ? RimStrength : 0f);
            if (cameraData == null || cameraDataSource != renderingCamera)
            {
                cameraData = renderingCamera.GetUniversalAdditionalCameraData();
                cameraDataSource = renderingCamera;
            }
            pass.UsePerspectiveRay = !renderingCamera.orthographic;
            cameraData.scriptableRenderer.EnqueuePass(pass);
        }

        private static bool HasCarvedPitBubble(WaxBubble[] samples, Vector4 pit)
        {
            if (samples == null || pit.w <= 0f) return false;
            for (int i = 0; i < samples.Length; i++)
            {
                WaxBubble bubble = samples[i];
                if (!bubble.Poured || (bubble.Phase != 2 && bubble.Phase != 3)) continue;
                if ((bubble.PositionRadius - pit).sqrMagnitude <= 1e-6f) return true;
            }
            return false;
        }

        private float SpoonBlurWeight()
        {
            // 仮: 水平から全量を適用し、主流が始まる 64° までに追加ぼかしを切る。
            float tilt = Vector3.Angle(Vector3.up, fluid.SpoonToWorld.GetColumn(1));
            float fadeOut = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(60f, 64f, tilt));
            return Mathf.Clamp01(SpoonBlurStrength) * Mathf.Clamp01(BlurStrength) * fadeOut;
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
#if UNITY_EDITOR
            pass?.CapturedDepth?.Release();
            pass?.CapturedDensityVolume?.Release();
            pass?.CapturedGrid?.Dispose();
#endif
            pass?.ReleaseFormingResources();
            pass?.ReleaseRimDiagnostics();
            pass?.ReleaseSheetMarbleColors();
            CoreUtils.Destroy(material);
        }
    }
}
