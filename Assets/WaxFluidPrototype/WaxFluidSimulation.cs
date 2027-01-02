using System;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal enum WaxParticleResolution
    {
        [InspectorName("0.75 mm")] Standard,
        [InspectorName("0.50 mm（デモ既定・実験用・暫定）")] Fine
    }

    internal enum WaxStampMode { Groove, SnowflakeTest, Product }
    internal enum WaxStirrerShape { Rod, Spatula }

    // Shared state and fixed-step dispatch. Resources, trial state and readbacks live in the matching partial files.
    internal sealed partial class WaxFluidSimulation : IDisposable
    {
        internal const float StepSeconds = 1f / 120f;
        internal const float PreviousSpacing = 1.12f;
        internal const float Spacing = 0.75f;
        internal const float ParticleRadius = Spacing * (0.53f / PreviousSpacing);
        internal const float StampRadius = 12.5f;
        internal const float ReferencePressGap = 2.3f;
        internal const float RimPressGap = 1.8f;
        internal const float DefaultGrooveWidth = 3f; // 仮置き: 02-3 の試験用寸法。
        internal const float GrooveDepth = 2f; // 仮置き: 計画書に深さの指定がないため 2.0 mm。
        // 固化した縁へのめり込みを抑えるため、押し面または溝天井からの停止ゾーンを 2 mm から 1 mm に浅くした。ヘッド上面が上限。
        internal const float SolidStampZoneDepth = 1f;
        // 項目137: ヘッド停止の面支持しきい値（約 Ø5mm の固化面パッチ面積 20 mm² 相当の粒子数）。
        internal const double SolidStampSupportPatchArea = 20.0;
        internal const float StampThickness = 3f; // 描画側の WaxFluidDemo.cs の StampThickness はこの定数を参照する（一元化済み）。
        // 仮: 離型時の液体の付着層は1粒子間隔、引きずる行程は溝の深さまで。
        internal const float HeadAdhesionRange = Spacing;
        internal const float HeadAdhesionTravel = GrooveDepth;
        // 仮置き: 03-1 の浅いスプーン。内面 y = 底 + 曲率 * (x² + z²)、単位 mm。
        internal const float SpoonRadius = 18f;
        internal const float SpoonBaseHeight = 4f;
        // 暫定: 静止時のスプーン底面をトレイ面から持ち上げる量 (mm)。注いだ蝋の山を平行戻しで貫通しないための余裕。
        internal const float SpoonRestHeight = 3f;
        internal const float SpoonCurvature = 0.025f;
        // 暫定: 注ぎ口（ローカル -X 側）の深さ (mm)、開始半径 (mm)、半角 (度)。
        internal const float SpoonSpoutDepth = 2.0f;
        internal const float SpoonSpoutStartRadius = 11.0f;
        internal const float SpoonSpoutHalfAngleDegrees = 10.0f;
        internal const float PourRimTargetX = 3f;
        // 項目149（A1 暫定値）／項目160（トグル化・既定 OFF）: 注ぎ中の小円走査。落下点の中心集中を抑えるため注ぎ口を水平に周回させる（Unity 実測で調整可）。
        internal const bool DefaultPourScanEnabled = false;
        internal const float PourScanRadiusMm = 5.0f;
        // 既定の注ぎ時間（4秒）に対して約1.6周（主流出区間 3.2秒で約1.28周、周期 2.5秒、線速度 約12.6mm/s）。
        internal const float PourScanAngularSpeedRadPerSec = 2f * Mathf.PI / 2.5f;
        // 主流出が始まる 64° に向けて半径を 0→PourScanRadiusMm へ滑らかに立ち上げる。
        internal const float PourScanTiltRampDegrees = 64f;
        // 仮: 棒の影響半径・長さ (mm)、液体を引きずる強さ (/秒)、計測更新間隔 (秒)。
        // 暫定・調整可 (2026-12-15 ユーザー要望): 混ぜる道具を幅広くするため StirrerRadius を 3.5 mm から 1.5 倍 (5.25 mm) に拡大。
        internal const float StirrerRadius = 5.25f;
        // へら（B-7）: 幅 11 mm（半幅 5.5 mm）× 厚み 1.6 mm（半厚 0.8 mm）の平たい刃（見た目・可動域クランプ基準）。
        internal const float SpatulaSideRadius = 5.5f;
        internal const float SpatulaFlatRadius = 0.8f;
        // へらの物理影響範囲・引きずり係数（暫定値、Unity 実測で調整可）。
        // 棒と同様に見た目より広い境界層を与え、最大手動速度 240 mm/s（2.0 mm/step）でも面方向でトンネリングしない厚み（全幅 7.0 mm）を確保する。
        internal const float SpatulaInfluenceSideRadius = 7.0f;
        internal const float SpatulaInfluenceFlatRadius = 3.5f;
        internal const float SpatulaStirrerDrag = 160f;
        internal const float StirrerLength = 12f;
        // 項目173／177／179／208: 攪拌道具から粒子が1ステップで受け取る変位の道具別上限（粒子間隔倍率、既定値・調整範囲）。
        // 既定は棒 1.0 倍（Fine 0.50mm で 0.50mm = 60mm/s）、へらは 1.5 倍（Fine 0.50mm で 0.75mm = 90mm/s = 0.75×NeighborSupport）。
        internal const float StirrerMaxStepDisplacementSpacing = 1.0f;
        internal const float SpatulaMaxStepDisplacementSpacing = 1.5f;
        internal const float MinStirrerGripScale = 0f;
        internal const float MaxStirrerGripScale = 3f;
        internal const float StirrerGripScaleStep = 0.05f;
        // 項目181: 掴みの密度フェード（局所近傍数が多いほど掴み上限を滑らかに下げ、壁の圧縮暴走を防ぐ）。
        // 健全条件の近傍ピーク実績（最大約114）より十分上に開始閾値（150）を置き、
        // 161c 暴走基準（近傍200）到達前に十分減衰して下限（0.25）で止める。
        internal const int StirrerGripFadeStartNeighbors = 150;
        internal const int StirrerGripFadeEndNeighbors = 230;
        internal const float StirrerGripFadeFloor = 0.25f;
        private const float DefaultSpoonCorrectionDamping = 0.45f;
        internal const float DefaultFreshFloorRetention = 0.98f;
        internal const float DefaultWettingSpread = 0.06f;
        // 項目167: 注ぎ完了後（!spoonActive）から押印窓が開く前までの濡れ広がり（既定本採用）。
        internal const float PrePressWettingSpread = 0.18f;
        // 項目174: 注ぎ完了後から押印完了までの間、池の粒子の冷却・熱交換 ΔT に掛ける倍率。
        internal const float PressWindowCoolingScale = 0.25f;
        // 項目153: B-5b C1。μ_ref を約 0.30 へ戻す（80℃ Runny の μ80=0.18 × 5/3 = 0.30）。
        internal static readonly float DefaultViscosityCorrectionReference =
            WaxThermalModel.ViscosityAt(WaxThermalModel.ReferenceTemperature, WaxKind.Runny) * (5f / 3f);
        internal const float DefaultViscosityCorrectionFloor = 0.25f;
        // 項目81(B-2): スプーン壁面付着の材質係数（無次元）。
        // 普通スプーンの残存目標 0.3g（1000粒子 / 5000粒子バッチ）は実測裏付けのない創作値（実物の公表データなし）。
        internal const float NormalSpoonWallAdhesion = 22f;
        internal const float FluorineSpoonWallAdhesion = 0f;
        private const float StirrerDrag = 80f;
        // 暫定値（項目147）: スプーンこぼれゲートの閾値。具体値は Unity 実測で後から調整する。
        internal const float SpillMinRadialSpeed = 40f; // mm/s（暫定）
        internal const float SpillRimHeightMargin = 0.25f; // mm（暫定：縁高からの余裕）
        // The first three counters are tray outflow. Outside releases and desk
        // contact are separate monotonic counters, sampled in the same readback.
        private const int PourCountBufferLength = 5;
        internal const float OutsideTrayParticle = 3f;
        internal const float DiscardedParticle = 4f;
        private const float PourReadbackInterval = 0.2f;
        private const float SummaryReadbackInterval = 0.2f;
        private static readonly int[] ZeroInt = { 0 };
        private readonly float particleMassRatio;
        private readonly int? capacityOverride;
        internal const float Support = Spacing * 2f;
        internal bool FineParticles => ParticleSpacing < Spacing;
        internal float ParticleSpacing { get; }
        internal float CollisionRadius => ParticleSpacing * (0.53f / PreviousSpacing);
        internal float NeighborSupport => ParticleSpacing * 2f;
        internal int SolidStampMinSupport => SolidStampMinSupportForSpacing(ParticleSpacing);
        internal int PortionsPerBead { get; }
        internal int BatchParticleCount => PortionsPerBead * WaxBeadMelting.BeadsPerBatch;
        internal decimal ParticleGrams => WaxBeadMelting.GramsPerBead / PortionsPerBead;
        private int ScaleParticleCount(int standardCount)
            => Mathf.RoundToInt(standardCount * (PortionsPerBead / (float)WaxBeadMelting.ParticlesPerBead));

        internal static int PortionsPerBeadForSpacing(float spacing)
        {
            if (!float.IsFinite(spacing) || spacing <= 0f)
                throw new ArgumentOutOfRangeException(nameof(spacing), "粒子間隔は正の有限値である必要があります。");
            double ratio = (double)Spacing / spacing;
            return Mathf.Max(1, (int)Math.Round(
                WaxBeadMelting.ParticlesPerBead * ratio * ratio * ratio, MidpointRounding.AwayFromZero));
        }

        internal static int SolidStampMinSupportForSpacing(float spacing)
        {
            if (!float.IsFinite(spacing) || spacing <= 0f)
                throw new ArgumentOutOfRangeException(nameof(spacing), "粒子間隔は正の有限値である必要があります。");
            return Mathf.Max(1, (int)Math.Ceiling(SolidStampSupportPatchArea / ((double)spacing * spacing)));
        }

        internal WaxFluidSimulation(WaxParticleResolution resolution = WaxParticleResolution.Standard)
            : this(resolution == WaxParticleResolution.Fine ? 0.50f : Spacing, null)
        {
        }

        // 項目134 検証専用：デモの Inspector 選択肢・既定値を変えずに実験解像度（0.375mm／0.25mm 等）を構築する。
        internal static WaxFluidSimulation CreateForExperimentalSpacing(float particleSpacing, int? capacityOverride = null)
            => new(particleSpacing, capacityOverride);

        private WaxFluidSimulation(float particleSpacing, int? capacityOverride)
        {
            if (!float.IsFinite(particleSpacing) || particleSpacing <= 0f)
                throw new ArgumentOutOfRangeException(nameof(particleSpacing), "粒子間隔は正の有限値である必要があります。");
            if (capacityOverride.HasValue && capacityOverride.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacityOverride), "容量の上書きは1以上である必要があります。");
            ParticleSpacing = particleSpacing;
            PortionsPerBead = PortionsPerBeadForSpacing(particleSpacing);
            this.capacityOverride = capacityOverride;
            particleMassRatio = (float)(ParticleGrams / WaxBeadMelting.GramsPerParticle);
            TrappedAir = new WaxTrappedAir(ParticleSpacing);
        }

        private static class ShaderId
        {
            internal static readonly int StampActive = Shader.PropertyToID("_StampActive");
            internal static readonly int StampRadius = Shader.PropertyToID("_StampRadius");
            internal static readonly int StampOutline = Shader.PropertyToID("_StampOutline");
            internal static readonly int MouldActive = Shader.PropertyToID("_MouldActive");
            internal static readonly int FrameWall = Shader.PropertyToID("_FrameWall");
            internal static readonly int FrameHeight = Shader.PropertyToID("_FrameHeight");
            internal static readonly int MouldVertexCount = Shader.PropertyToID("_MouldVertexCount");
            internal static readonly int MouldParams = Shader.PropertyToID("_MouldParams");
            internal static readonly int MouldInterior = Shader.PropertyToID("_MouldInterior");
            internal static readonly int MouldOutline = Shader.PropertyToID("_MouldOutline");
            internal static readonly int StampHeight = Shader.PropertyToID("_StampHeight");
            internal static readonly int StampSlope = Shader.PropertyToID("_StampSlope");
            internal static readonly int StampOffset = Shader.PropertyToID("_StampOffset");
            internal static readonly int StampOffsetZ = Shader.PropertyToID("_StampOffsetZ");
            internal static readonly int MountedPartCount = Shader.PropertyToID("_MountedPartCount");
            internal static readonly int CheckSolidStampHeight = Shader.PropertyToID("_CheckSolidStampHeight");
            internal static readonly int HeadLift = Shader.PropertyToID("_HeadLift");
            internal static readonly int NearSolidWait = Shader.PropertyToID("_NearSolidWait");
            internal static readonly int HeadAdhesionLift = Shader.PropertyToID("_HeadAdhesionLift");
            internal static readonly int MountedPartShift = Shader.PropertyToID("_MountedPartShift");
            internal static readonly int StampStickShift = Shader.PropertyToID("_StampStickShift");
            internal static readonly int SupportGridValid = Shader.PropertyToID("_SupportGridValid");
            internal static readonly int SupportPass = Shader.PropertyToID("_SupportPass");
            internal static readonly int ExchangeEnabled = Shader.PropertyToID("_ExchangeEnabled");
            internal static readonly int ColorExchangeEnabled = Shader.PropertyToID("_ColorExchangeEnabled");
            internal static readonly int GlitterExchangeEnabled = Shader.PropertyToID("_GlitterExchangeEnabled");
            internal static readonly int StirMixScale = Shader.PropertyToID("_StirMixScale");
            internal static readonly int PourMixScale = Shader.PropertyToID("_PourMixScale");
            internal static readonly int GridStartIndex = Shader.PropertyToID("_GridStartIndex");
            internal static readonly int PreviousGridCount = Shader.PropertyToID("_PreviousGridCount");
            internal static readonly int Predicted = Shader.PropertyToID("_Predicted");
            internal static readonly int SpoonTemperature = Shader.PropertyToID("_SpoonTemperature");
            internal static readonly int SpoonToWorld = Shader.PropertyToID("_SpoonToWorld");
            internal static readonly int WorldToSpoon = Shader.PropertyToID("_WorldToSpoon");
            internal static readonly int PourEnabled = Shader.PropertyToID("_PourEnabled");
            internal static readonly int SpillEnabled = Shader.PropertyToID("_SpillEnabled");
            internal static readonly int ContainerWallEnabled = Shader.PropertyToID("_ContainerWallEnabled");
            internal static readonly int SpoonMotion = Shader.PropertyToID("_SpoonMotion");
            internal static readonly int StirrerActive = Shader.PropertyToID("_StirrerActive");
            internal static readonly int StirrerPosition = Shader.PropertyToID("_StirrerPosition");
            internal static readonly int StirrerVelocity = Shader.PropertyToID("_StirrerVelocity");
            internal static readonly int StirrerAxis = Shader.PropertyToID("_StirrerAxis");
            internal static readonly int StirrerSideRadius = Shader.PropertyToID("_StirrerSideRadius");
            internal static readonly int StirrerFlatRadius = Shader.PropertyToID("_StirrerFlatRadius");
            internal static readonly int StirrerDrag = Shader.PropertyToID("_StirrerDrag");
            internal static readonly int StirrerMaxStepDisplacement = Shader.PropertyToID("_StirrerMaxStepDisplacement");
            internal static readonly int StampHeightfield = Shader.PropertyToID("_StampHeightfield");
            internal static readonly int RimHeaterParams = Shader.PropertyToID("_RimHeaterParams");
            internal static readonly int ViscosityCorrectionFloor = Shader.PropertyToID("_ViscosityCorrectionFloor");
            internal static readonly int WettingSpread = Shader.PropertyToID("_WettingSpread");
            internal static readonly int CoolingScale = Shader.PropertyToID("_CoolingScale");
            internal static readonly int CoolingTailSpeed = Shader.PropertyToID("_CoolingTailSpeed");
            internal static readonly int BubbleStep = Shader.PropertyToID("_BubbleStep");
            internal static readonly int TrappedAirStrength = Shader.PropertyToID("_TrappedAirStrength");
            internal static readonly int TrappedAirSections = Shader.PropertyToID("_TrappedAirSections");
            internal static readonly int TrappedAirPressureStart = Shader.PropertyToID("_TrappedAirPressureStart");
        }

        private const int ThreadsPerGroup = 64;
        private static readonly ProfilerMarker StepMarker = new("Wax fluid: fixed step");
        private static readonly ProfilerMarker StampHeightWait = new("Wax fluid: sync readback (solid stamp height)");
        private static readonly ProfilerMarker DensityMarker = new("Wax fluid: density and boundaries");
        private static readonly ProfilerMarker FinishMarker = new("Wax fluid: velocity, bubbles and color");
        private static readonly ProfilerMarker SurfaceAnisotropyMarker = new("Wax surface: WPCA");
        // 既定の PBF 反復回数（Tools/check_viscosity_curve.py が参照する基準定数）。
        internal const int Iterations = 3;
        // Guarantee the shortest solid path from any direct anchor up to 64 edges.
        // At nominal lattice spacing this covers 32 mm in Fine and 48 mm in Standard.
        // A winding path may be longer; do not infer graph distance from the end-to-end distance.
        internal const int SolidSupportPropagationPasses = 64;
        private const int SolidSupportChunkPasses = 8;
        // 項目150（B1 暫定値）: 押印ウィンドウ限定ブースト（隙間 ≤ 6mm の降下中のみ反復回数と粘度補正下限を引き上げる）。
        internal const bool DefaultPressWindowBoostEnabled = true;
        internal const float PressWindowGapThresholdMm = 6.0f;
        internal const int PressWindowBoostIterations = 5;
        internal const float PressWindowViscosityCorrectionFloor = 0.50f;

        internal static readonly Vector3 DomainMin = new(-31f, 0f, -31f);
        internal static readonly Vector3 DomainMax = new(31f, 42f, 31f);
        // 近傍探索は炉上および型上のスプーンも支持半径の余白込みで収める。
        internal static readonly Vector3 GridMin = new(-66f, 0f, -52f);
        internal static readonly Vector3 GridMax = new(31f, 42f, 48f);
        private const long MaxGridCellCount = 16_000_000L;

        private Vector2 workMatCenterXZ;
        private Vector2 activeMouldCenterXZ = new(WaxWorkbenchStage.MouldCenter.x, WaxWorkbenchStage.MouldCenter.z);
        private Vector3 activeDomainMin = DomainMin;
        private Vector3 activeDomainMax = DomainMax;
        private Vector3 activeGridMin = GridMin;
        private Vector3 activeGridMax = GridMax;

        internal Vector2 WorkMatCenterXZ => workMatCenterXZ;
        internal FrameDescriptor? PressFrame { get; private set; }

        internal void SetPressFrame(bool placed)
        {
            PressFrame = placed ? new FrameDescriptor(workMatCenterXZ) : null;
            UploadPressFrame();
        }

        private void UploadPressFrame()
        {
            if (solver == null) return;
            solver.SetVector(ShaderId.FrameWall, PressFrame?.Wall ?? Vector4.zero);
            solver.SetFloat(ShaderId.FrameHeight, PressFrame.HasValue ? FrameDescriptor.HeightMm : 0f);
        }
        internal Vector2 ActiveMouldCenterXZ => activeMouldCenterXZ;
        internal Vector3 ActiveDomainMin => activeDomainMin;
        internal Vector3 ActiveDomainMax => activeDomainMax;
        internal Vector3 ActiveGridMin => activeGridMin;
        internal Vector3 ActiveGridMax => activeGridMax;
        internal Vector2 ActiveStampWorldXZ(float stampOffsetX) => new(workMatCenterXZ.x + stampOffsetX, workMatCenterXZ.y);

        internal void ApplyLayout(WaxLayoutSnapshot layout, float furnaceFitScale = 1f)
        {
            WaxLayoutSnapshot resolved = layout ?? WaxLayoutSnapshot.Default;
            Vector2 nextWorkXZ = resolved.WorkMat.HasMarker ? resolved.WorkMatCenterXZ : Vector2.zero;
            Vector3 nextMouldPos = resolved.MouldPosition;
            Vector2 nextMouldXZ = new(nextMouldPos.x, nextMouldPos.z);
            Vector3 nextDomainMin = DomainMin + new Vector3(nextWorkXZ.x, 0f, nextWorkXZ.y);
            Vector3 nextDomainMax = DomainMax + new Vector3(nextWorkXZ.x, 0f, nextWorkXZ.y);
            Vector3 nextGridMin = GridMin;
            Vector3 nextGridMax = GridMax;

            if (resolved.HasAnyFunctionalMarker)
            {
                float validFurnaceScale = furnaceFitScale > 0f && float.IsFinite(furnaceFitScale) ? furnaceFitScale : 1f;
                Vector3 furnacePos = resolved.FurnacePosition;
                float furnaceTopY = furnacePos.y
                    + WaxFurnaceModelCatalog.EffectiveSupportHeightMm(WaxFurnaceModelCatalog.Default) * validFurnaceScale
                    + SpoonBaseHeight + SpoonRadius + NeighborSupport;
                float spoonPad = SpoonRadius + NeighborSupport + 2f;

                Vector3 min = nextDomainMin;
                Vector3 max = nextDomainMax;
                void EncapsulateXZ(Vector2 xz, float padX, float padZ)
                {
                    min.x = Mathf.Min(min.x, xz.x - padX);
                    max.x = Mathf.Max(max.x, xz.x + padX);
                    min.z = Mathf.Min(min.z, xz.y - padZ);
                    max.z = Mathf.Max(max.z, xz.y + padZ);
                }
                EncapsulateXZ(nextWorkXZ, spoonPad, spoonPad);
                EncapsulateXZ(new Vector2(furnacePos.x, furnacePos.z), spoonPad, spoonPad);
                EncapsulateXZ(nextMouldXZ, Mathf.Max(spoonPad, WaxWorkbenchStage.MouldSize.x * 0.5f + 4f), spoonPad);
                min.y = Mathf.Min(min.y, 0f);
                max.y = Mathf.Max(max.y, furnaceTopY);

                Vector3Int candidateSize = Vector3Int.CeilToInt((max - min) / NeighborSupport);
                long cellCount = (long)candidateSize.x * candidateSize.y * candidateSize.z;
                if (candidateSize.x > 0 && candidateSize.y > 0 && candidateSize.z > 0 && cellCount <= MaxGridCellCount)
                {
                    nextGridMin = min;
                    nextGridMax = max;
                }
                else
                {
                    Debug.LogWarning($"[レイアウトマーカー] 粒子探索グリッドが上限 ({MaxGridCellCount}) を超えるため作業マット基準の標準グリッド幅へフォールバックします (要求セル数={cellCount})。");
                    nextGridMin = GridMin + new Vector3(nextWorkXZ.x, 0f, nextWorkXZ.y);
                    nextGridMax = GridMax + new Vector3(nextWorkXZ.x, 0f, nextWorkXZ.y);
                }
            }

            bool domainChanged = workMatCenterXZ != nextWorkXZ
                || activeDomainMin != nextDomainMin
                || activeDomainMax != nextDomainMax;
            bool mouldChanged = activeMouldCenterXZ != nextMouldXZ;
            bool gridChanged = activeGridMin != nextGridMin || activeGridMax != nextGridMax;

            workMatCenterXZ = nextWorkXZ;
            if (domainChanged && PressFrame.HasValue) SetPressFrame(true);
            activeMouldCenterXZ = nextMouldXZ;
            activeDomainMin = nextDomainMin;
            activeDomainMax = nextDomainMax;
            activeGridMin = nextGridMin;
            activeGridMax = nextGridMax;

            if (solver == null) return;
            if (domainChanged)
            {
                solver.SetVector("_DomainMin", activeDomainMin);
                solver.SetVector("_DomainMax", activeDomainMax);
                solver.SetFloat(ShaderId.StampOffsetZ, workMatCenterXZ.y);
            }
            if (gridChanged)
            {
                UpdateGridAllocationAndUniforms();
            }
            if (mouldChanged && ActiveMouldCavity != null)
            {
                ActiveMouldCavity = WaxMouldCavity.Create(ActiveMouldCavity.ShapeId, activeMouldCenterXZ);
                UploadMouldCavity();
            }
        }

        private ComputeShader solver;
        private Texture2D testStampHeightfield;
        private uint stampHeightfieldRevision;
        internal Texture2D ActiveStampHeightfield { get; private set; }
        internal WaxStampHead ActiveStampHead { get; private set; }
        internal WaxHeadOutline ActiveStampOutline { get; private set; } = WaxHeadOutline.DefaultCircle;
        internal WaxStampMode StampMode { get; private set; }
        internal bool UsesPatternStamp => StampMode != WaxStampMode.Groove;
        internal string StampModeCode => StampMode switch
        {
            WaxStampMode.SnowflakeTest => "snowflake",
            WaxStampMode.Product => "product",
            _ => "groove"
        };

        internal void SetPatternStamp(bool enabled)
            => SetStampMode(enabled ? WaxStampMode.SnowflakeTest : WaxStampMode.Groove);

        internal void SetStampMode(WaxStampMode mode, WaxStampHead head = null)
        {
            Texture2D texture = mode switch
            {
                WaxStampMode.Groove => null,
                WaxStampMode.SnowflakeTest => testStampHeightfield ??= WaxStampTestPattern.Create(),
                WaxStampMode.Product when head != null && WaxStampHeightfield.IsCompatible(head.Heightfield) => head.Heightfield,
                _ => throw new ArgumentException("製品ヘッドには読み取り可能な 512×512 R16_UNorm 高さマップが必要です。", nameof(head))
            };
            if (mode != WaxStampMode.Product) head = null;
            solver.SetInt("_UseStampHeightfield", texture != null ? 1 : 0);
            Texture2D boundHeightfield = texture != null ? texture : Texture2D.blackTexture;
            solver.SetTexture(predict, ShaderId.StampHeightfield, boundHeightfield);
            solver.SetTexture(initSolidSupport, ShaderId.StampHeightfield, boundHeightfield);
            solver.SetTexture(findSolidStampHeight, ShaderId.StampHeightfield, boundHeightfield);
            solver.SetTexture(calculateCorrection, ShaderId.StampHeightfield, boundHeightfield);
            solver.SetTexture(applyCorrection, ShaderId.StampHeightfield, boundHeightfield);
            solver.SetTexture(updateTemperature, ShaderId.StampHeightfield, boundHeightfield);
            solver.SetTexture(applyViscosity, ShaderId.StampHeightfield, boundHeightfield);
            solver.SetTexture(updateBubbles, ShaderId.StampHeightfield, boundHeightfield);

            uint revision = texture != null ? texture.updateCount : 0;
            WaxHeadOutline outline = mode == WaxStampMode.Product && head != null ? head.Outline : WaxHeadOutline.DefaultCircle;
            solver.SetFloat(ShaderId.StampRadius, outline.MaxRadius);
            solver.SetVectorArray(ShaderId.StampOutline, outline.Packed);
            bool switched = StampMode != mode || ActiveStampHead != head || ActiveStampHeightfield != texture
                || ActiveStampOutline != outline;
            if (!switched && stampHeightfieldRevision == revision) return;
            stampHeightfieldRevision = revision;
            StampMode = mode;
            ActiveStampHead = head;
            ActiveStampHeightfield = texture;
            ActiveStampOutline = outline;
            if (switched) ResetPatternForming();
            else InvalidateFormedStamp("ヘッド更新");
            fixedPoolSurface = null;
            previousStampActive = false;
            headContactPose = null;
            thermalReadbackVersion = -1;
            SetClosedGrooveEnds(false);
        }

        private void RefreshProductHeightfield()
        {
            if (StampMode != WaxStampMode.Product || ActiveStampHead == null) return;
            Texture2D texture = ActiveStampHead.Heightfield;
            if (texture != null && (texture != ActiveStampHeightfield || stampHeightfieldRevision != texture.updateCount)
                && WaxStampHeightfield.IsCompatible(texture))
                SetStampMode(StampMode, ActiveStampHead);
        }

        private ComputeBuffer predicted;
        private ComputeBuffer velocities;
        private ComputeBuffer scratch;
        private ComputeBuffer lambdas;
        private ComputeBuffer cellHeads;
        private ComputeBuffer next;
        private ComputeBuffer pourCount;
        private ComputeBuffer exchangeDeltas;
        private ComputeBuffer colorWeights;
        private Vector3Int[] zeroGlitter;
        private Vector3Int[] pouredInitialGlitter;
        private uint[] particleKinds;
        private uint[] pouredInitialKinds;
        private ComputeBuffer particleKindsBuffer;
        // Separate thermal buffers never participate in particle counts or integer color exchange.
        private ComputeBuffer viscosity;
        private ComputeBuffer thermalNeighbors;
        private ComputeBuffer temperatureDeltas;
        private ComputeBuffer baseTemperatureRise;
        private ComputeBuffer baseHeat;
        private int updateBaseTemperature;
        private readonly float[] baseRiseReadback = new float[1];
        private AsyncGPUReadbackRequest baseReadbackRequest;
        private float? pouredBaseRise;
        private int sampleThermalNeighbors;
        private int conductHeat;
        private Vector4[] thermalReadback;
        private Vector4[] thermalEmission;
        private int thermalSummaryCount;
        private Vector4[] pouredInitialThermalState;
        private AsyncGPUReadbackRequest thermalReadbackRequest;
        private bool thermalReadbackPending;
        private int thermalReadbackVersion;
        private int thermalReadbackCount;
        private float nextThermalReadbackTime;
        private int updateTemperature;
        private int findSolidStampHeight;
        private ComputeBuffer solidStampHeight;
        private readonly float[] solidStampReadback = new float[1];
        private (float slope, float offset, float width, float height)? fixedPoolSurface;
        internal bool LastStepUsedFixedPoolSurface { get; private set; }
        internal float LastSolidStampHeight => solidStampReadback[0];
        internal bool LastStepCheckedSolidStampHeight { get; private set; }
        private WaxColorState[] colorReadback;
        private AsyncGPUReadbackRequest colorReadbackRequest;
        private bool colorReadbackPending;
        private int colorReadbackVersion;
        private int colorReadbackCount;
        private WaxColorTotals colorReadbackExpected;
        private float nextColorReadbackTime;
        private readonly int[] countReadback = new int[PourCountBufferLength];
        private Vector4[] zeroVelocities;
        private Vector4[] pouredInitialPositions;
        private Vector4[] pouredInitialVelocities;
        private WaxColorState[] pouredInitialColors;
        private bool colorIsUniform = true;
        private Vector3Int? uniformColor;
        private bool colorUnitsDirty;
        private bool stirrerActive;
        private float stirrerSpeedSq;
        internal bool IsStirrerActive => stirrerActive;
        internal float StirrerSpeedSquared => stirrerSpeedSq;
        // S-4（項目49）前後比較用。通常プレイでは false（最適化有効）。
        internal bool DisableS4Optimizations { get; set; }
#if UNITY_EDITOR
        // 項目143 検証メニュー専用（既定 OFF・ビルド除外）。本番の計算・ディスパッチには影響しない。
        internal readonly struct StepPassTiming
        {
            internal readonly double TemperatureMs;
            internal readonly double PredictMs;
            internal readonly double DensityPbfMs;
            internal readonly double VelocityGridBubbleMs;
            internal readonly double ViscosityMs;
            internal readonly double ColorExchangeMs;
            internal readonly double CommitMs;
            internal readonly bool ColorExchangeExecuted;

            internal double OtherPhysicsMs => PredictMs + VelocityGridBubbleMs + CommitMs;
            internal double SumMs => TemperatureMs + PredictMs + DensityPbfMs + VelocityGridBubbleMs
                + ViscosityMs + ColorExchangeMs + CommitMs;

            internal StepPassTiming(
                double temperatureMs,
                double predictMs,
                double densityPbfMs,
                double velocityGridBubbleMs,
                double viscosityMs,
                double colorExchangeMs,
                double commitMs,
                bool colorExchangeExecuted)
            {
                TemperatureMs = temperatureMs;
                PredictMs = predictMs;
                DensityPbfMs = densityPbfMs;
                VelocityGridBubbleMs = velocityGridBubbleMs;
                ViscosityMs = viscosityMs;
                ColorExchangeMs = colorExchangeMs;
                CommitMs = commitMs;
                ColorExchangeExecuted = colorExchangeExecuted;
            }
        }

        internal bool ProfileStepPasses { get; set; }
        internal StepPassTiming LastStepPassTiming { get; private set; }

        // 項目172 検証メニュー専用（既定 OFF・ビルド除外）。注ぎ完了後の冷却・熱交換のみを凍結する。
        private bool freezeThermalForMeasurement;

        internal void SetThermalFrozenForMeasurement(bool frozen)
        {
            freezeThermalForMeasurement = frozen;
            if (frozen && Count > 0)
            {
                // Reset() は ThermalState のみを復元し viscosity バッファを更新しないため事前同期する。
                ReadThermalSummary(false);
                var frozenViscosity = new float[Count];
                for (int i = 0; i < Count; i++)
                {
                    frozenViscosity[i] = WaxThermalModel.ViscosityAt(thermalReadback[i].x, Kind);
                }
                viscosity.SetData(frozenViscosity, 0, 0, Count);
            }
        }

        private static void SyncPassBuffer(ComputeBuffer buffer)
        {
            AsyncGPUReadbackRequest req = AsyncGPUReadback.Request(buffer, 16, 0);
            req.WaitForCompletion();
        }
#endif
        private AsyncGPUReadbackRequest pourReadback;
        private bool pourReadbackPending;
        private int stateVersion;
        private int pourReadbackVersion;
        private float nextPourReadbackTime;
        private Vector4[] initialPositions;
        private Vector4[] initialVelocities;
        private bool spoonActive;
        private bool spoonLevel = true;
        private bool previousStampActive;
        private bool wasReleasing;
        private float previousStampHeight;
        private float previousStampSlope;
        private float previousStampOffset;
        private float previousGrooveWidth;
        private float headReleaseTravel;
        private int particleGroups;
        private int previousGridCount;
        private int previousGridGroups;
        private bool surfaceGridCurrent;
        private bool gridAppendPending;
        private bool supportGridValid;
        private bool surfaceAnisotropyCurrent;
        private int predict;
        private int resetSolidSupportDispatch;
        private int initSolidSupport;
        private int propagateSolidSupport;
        private int finishSolidSupportChunk;
        private GraphicsBuffer solidSupportDispatch;
        private GraphicsBuffer solidSupportDispatchNext;
        private int clearGrid;
        private int fillGrid;
        private int calculateLambda;
        private int calculateCorrection;
        private int applyCorrection;
        private int calculateVelocity;
        private int applyViscosity;
        private int moveSpoon;
        private int exchangeColors;
        private int commitParticles;
        private int calculateSurfaceAnisotropy;

        internal ComputeBuffer Positions { get; private set; }
        internal ComputeBuffer SurfaceCellHeads => cellHeads;
        internal ComputeBuffer SurfaceNext => next;
        internal Vector3Int GridSize { get; private set; }
        internal ComputeBuffer ColorUnits { get; private set; }
        internal bool HasGlue { get; private set; }
        internal ComputeBuffer GlitterUnits { get; private set; }
        internal bool HasGlitter { get; private set; }
        internal ComputeBuffer SurfaceAnisotropy { get; private set; }
        // x = 温度 (℃)、y = 注いだ印、z = 固化 (0/1)、w = 外気への露出 (0～1)。表示は同一バッファを非同期計測。
        internal ComputeBuffer ThermalState { get; private set; }
        internal ComputeBuffer Viscosities => viscosity;
        internal ComputeBuffer Velocities => velocities;
        internal WaxKind Kind { get; private set; } = WaxKind.Tenacious;
        internal float MeltingTemperature => WaxThermalModel.MeltingTemperature(Kind);
        internal float SolidificationTemperature => WaxThermalModel.SolidificationTemperature(Kind);
        internal float RemeltingTemperature => WaxThermalModel.RemeltingTemperature(Kind);
        internal WaxBaseKind BaseKind { get; private set; } = WaxBaseKind.Marble;
        internal float TemperatureLimit { get; private set; } = WaxThermalModel.DefaultTemperatureLimit;
        internal float AirCooling { get; private set; } = WaxThermalModel.DefaultAirCooling;
        internal float BulkCooling { get; private set; } = WaxThermalModel.DefaultBulkCooling;
        internal float MarbleExchange { get; private set; } = WaxThermalModel.DefaultMarbleExchange;
        internal float SiliconeMatExchange { get; private set; } = WaxThermalModel.DefaultSiliconeMatExchange;
        internal float BaseInitialTemperature { get; private set; } = WaxThermalModel.DefaultBaseTemperature;
        internal float BaseCapacityRatio { get; private set; } = WaxThermalModel.DefaultBaseCapacityRatio;
        internal float BaseCooling { get; private set; } = WaxThermalModel.DefaultBaseCooling;
        internal float BaseTemperature => WaxThermalModel.AmbientTemperature + baseRiseReadback[0];
        internal float HeadExchange { get; private set; } = WaxThermalModel.DefaultHeadExchange;
        internal bool FreshPourCooling { get; private set; } = true;
        internal float HeatConduction { get; private set; } // 既定は注いだ後の冷却緩和だけ。伝導は独立に比較する。
        internal float SpoonCorrectionDamping { get; private set; } = DefaultSpoonCorrectionDamping;
        internal float FreshFloorRetention { get; private set; } = DefaultFreshFloorRetention;
        internal float WettingSpread { get; private set; } = DefaultWettingSpread;
        private float lastShaderWettingSpread = float.NaN;
        private bool pressWindowOpened;
        internal float LastStepWettingSpread { get; private set; } = DefaultWettingSpread;
        private float lastShaderCoolingScale = float.NaN;
        private bool pouredPoolCaptured;
        private bool pressCoolingHoldStartedPress;
        private bool pressCoolingHoldCompleted;
        private bool embossHeatingActive;
        internal float LastStepCoolingScale { get; private set; } = 1f;
        private float lastShaderCoolingTailSpeed = float.NaN;
        internal float LastStepCoolingTailSpeed { get; private set; } = WaxThermalModel.CoolingTailSpeed;
        internal float ViscosityCorrectionReference { get; private set; } = DefaultViscosityCorrectionReference;
        internal float ViscosityCorrectionFloor { get; private set; } = DefaultViscosityCorrectionFloor;
        private float lastShaderViscosityCorrectionFloor = float.NaN;
        internal bool PressWindowBoostEnabled { get; private set; } = DefaultPressWindowBoostEnabled;
        internal bool PressWindowBoostActive { get; private set; }
        internal int LastStepIterations { get; private set; } = Iterations;
        internal float LastStepViscosityCorrectionFloor { get; private set; } = DefaultViscosityCorrectionFloor;
        internal bool FluorineSpoon { get; private set; }
        internal WaxStirrerShape StirrerShape { get; private set; } = WaxStirrerShape.Rod;
        internal float StirrerSideRadius => StirrerShape == WaxStirrerShape.Spatula ? SpatulaInfluenceSideRadius : StirrerRadius;
        internal float StirrerFlatRadius => StirrerShape == WaxStirrerShape.Spatula ? SpatulaInfluenceFlatRadius : StirrerRadius;
        internal float ActiveStirrerDrag => StirrerShape == WaxStirrerShape.Spatula ? SpatulaStirrerDrag : StirrerDrag;
        internal float RodGripScale { get; private set; } = StirrerMaxStepDisplacementSpacing;
        internal float SpatulaGripScale { get; private set; } = SpatulaMaxStepDisplacementSpacing;
        internal float ActiveStirrerMaxStepDisplacementSpacing => StirrerShape == WaxStirrerShape.Spatula
            ? SpatulaGripScale : RodGripScale;
        internal float ActiveStirrerMaxStepDisplacement => ActiveStirrerMaxStepDisplacementSpacing * ParticleSpacing;
        // 手動攪拌の到達半径クランプは物理的な見た目最大半径（棒 5.25 mm、へら半幅 5.5 mm）を維持する。
        internal float ActiveStirrerMaxRadius => StirrerShape == WaxStirrerShape.Spatula
            ? Mathf.Max(SpatulaSideRadius, SpatulaFlatRadius) : StirrerRadius;
        internal bool SpoonWallAdhesionEnabled { get; private set; } = false;
        internal bool SpoonSpillEnabled { get; private set; } = false;
        internal bool ContainerWallEnabled { get; private set; } = false;
        internal bool PourScanEnabled { get; private set; } = DefaultPourScanEnabled;
        internal float SpoonWallAdhesion => SpoonWallAdhesionEnabled && !FluorineSpoon
            ? NormalSpoonWallAdhesion : FluorineSpoonWallAdhesion;
        internal float ColorDiffusion { get; private set; } = WaxParticleColor.DefaultDiffusion;
        internal float ColorStirringExchange { get; private set; } = WaxParticleColor.DefaultStirringExchange;
        internal float StirMixScale { get; private set; } = WaxParticleColor.DefaultStirMixScale;
        internal float PourMixScale { get; private set; } = WaxParticleColor.DefaultPourMixScale;
        private float glitterDiffusion = WaxGlitter.DefaultDiffusion;
        private float glitterStirringExchange = WaxGlitter.DefaultStirringExchange;
        internal float Temperature { get; private set; } = WaxThermalModel.InitialWaxTemperature;
        internal float AverageViscosity { get; private set; }
        internal float PouredTemperature { get; private set; }
        internal int ThermalPouredCount { get; private set; }
        internal int SolidCount { get; private set; }
        internal float SolidFraction => ActiveCount > 0 ? Mathf.Clamp01(SolidCount / (float)ActiveCount) : 0f;
        // In the 1.5 g sweep, 97% with solid contact lost a relief section for Runny on silicone.
        // 98% kept all five sections in both waxes on both substrates and saved 0.20–0.75 s.
        internal const float DefaultHeadReleaseSolidFraction = 0.98f;
        internal const float HeadReleaseTemperatureCeiling = 40f;
        internal float HeadReleaseSolidFraction { get; private set; } = DefaultHeadReleaseSolidFraction;
        private bool releasedHeadContactSolid;
        internal bool CanReleaseHead => Count > 0 && (SolidCount == Count
            || (HeadReleaseSolidFraction < 1f && DoublePressSource == null
                && (HeadContactSolidFraction == 1f || (!previousStampActive && releasedHeadContactSolid))
                && (SolidFraction >= HeadReleaseSolidFraction
                    || (ThermalPouredCount > 0 && PouredTemperature <= HeadReleaseTemperatureCeiling))));

        internal void SetHeadReleaseSolidFraction(float fraction) => HeadReleaseSolidFraction = Mathf.Clamp01(fraction);
        internal int ReheatSide { get; private set; }
        internal bool IsSolidificationTrial { get; private set; }
        internal WaxColorTotals ExpectedColorUnits { get; private set; }
        // Difference between the sampled GPU sum and the input sum at the same instant, per RGB channel.
        internal WaxColorTotals ColorErrorUnits { get; private set; }
        // Count is the occupied buffer prefix. Discarded slots retain their IDs
        // until reset/capture; active mass and spoon mass exclude them.
        internal int Count { get; private set; }
        internal int ActiveCount => Count - DiscardedCount;
        internal int SpoonParticleCount => Count - PouredCount - OutsideTrayCount;
        internal int Capacity { get; private set; }
        internal float GrooveWidth { get; private set; } = DefaultGrooveWidth;
        internal int PouredCount { get; private set; }
        internal int NormalPouredCount { get; private set; }
        internal int SpilledCount { get; private set; }
        internal int OutsideTrayCount { get; private set; }
        internal int DiscardedCount { get; private set; }
        internal bool HasPouredInitialState => pouredInitialPositions != null;
        internal bool SpoonActive => spoonActive;
        internal Matrix4x4 SpoonToWorld { get; private set; } = Matrix4x4.identity;
        internal Quaternion SpoonRotation { get; private set; } = Quaternion.identity;

        internal void SetGrooveWidth(float width)
        {
            GrooveWidth = width;
            solver.SetFloat("_GrooveWidth", GrooveWidth);
            TrappedAir.Reset();
        }

        internal void SetWaxKind(WaxKind kind)
        {
            bool phaseThresholdsChanged = MeltingTemperature != WaxThermalModel.MeltingTemperature(kind);
            if (Kind != kind)
            {
                // 明示的な種類変更は、再実行用の状態も含めて仕込み全体に適用する。
                Kind = kind;
                if (Count > 0) SetParticleKinds(0, Count);
                if (pouredInitialKinds != null) Array.Fill(pouredInitialKinds, (uint)kind);
            }
            // 一時停止中の切り替えでも、現在温度を変えずに相と表示を更新する。
            if (phaseThresholdsChanged && Count > 0)
                RefreshParticlePhases();
            else
                SummarizeThermalState(thermalSummaryCount);
        }

        internal void SetBaseKind(WaxBaseKind kind)
        {
            if (BaseKind != kind)
            {
                pouredBaseRise = null;
                ResetBaseTemperature();
            }
            BaseKind = kind;
            solver.SetFloat("_BaseExchange", kind == WaxBaseKind.Marble ? MarbleExchange : SiliconeMatExchange);
            solver.SetFloat("_ReheatBaseExchange", kind == WaxBaseKind.Marble
                ? WaxThermalModel.ReheatMarbleExchange : WaxThermalModel.DefaultSiliconeMatExchange);
        }

        internal void SetBaseThermal(float initial, float capacityRatio, float cooling)
        {
            BaseCapacityRatio = Mathf.Clamp(capacityRatio, 0.5f, 4f);
            BaseCooling = Mathf.Clamp(cooling, 0f, 0.1f);
            solver.SetFloat("_BaseHeatCapacity", BaseCapacityRatio * BatchParticleCount);
            solver.SetFloat("_BaseCooling", BaseCooling);
            initial = Mathf.Clamp(initial, WaxThermalModel.AmbientTemperature, WaxThermalModel.InitialWaxTemperature);
            if (initial == BaseInitialTemperature) return;
            BaseInitialTemperature = initial;
            pouredBaseRise = null;
            ResetBaseTemperature();
        }

        private void ResetBaseTemperature(float? rise = null)
        {
            fixedPoolSurface = null;
            InvalidateFormedStamp("台温度リセット");
            thermalReadbackVersion = -1;
            baseRiseReadback[0] = rise ?? (BaseInitialTemperature - WaxThermalModel.AmbientTemperature);
            baseTemperatureRise.SetData(baseRiseReadback);
            baseHeat.SetData(ZeroInt);
        }

        internal void SetCoolingRates(float air, float bulk, float marble, float siliconeMat, float head)
        {
            const float maximum = WaxThermalModel.MaximumCoolingRate;
            AirCooling = Mathf.Clamp(air, WaxThermalModel.MinimumCoolingRate, maximum);
            BulkCooling = Mathf.Clamp(bulk, WaxThermalModel.MinimumCoolingRate, AirCooling);
            MarbleExchange = Mathf.Clamp(marble, 0f, maximum);
            SiliconeMatExchange = Mathf.Clamp(siliconeMat, 0f, maximum);
            HeadExchange = Mathf.Clamp(head, 0f, maximum);
            solver.SetFloat("_AirCooling", AirCooling);
            solver.SetFloat("_FreshAirCooling", Mathf.Max(BulkCooling,
                AirCooling * (WaxThermalModel.FreshAirCooling / WaxThermalModel.DefaultAirCooling)));
            solver.SetFloat("_BulkCooling", BulkCooling);
            solver.SetFloat("_HeadExchange", HeadExchange);
            SetBaseKind(BaseKind);
        }

        internal void SetHeatTransfer(bool freshPourCooling, float conduction)
        {
            FreshPourCooling = freshPourCooling;
            HeatConduction = Mathf.Clamp01(conduction); // 比較範囲 0～1 /秒。λΔt は最大1/120。
            solver.SetInt("_FreshPourCooling", freshPourCooling ? 1 : 0);
            solver.SetFloat("_HeatConduction", HeatConduction);
        }

        internal void SetTemperatureLimit(float limit)
        {
            TemperatureLimit = Mathf.Clamp(limit, WaxThermalModel.InitialWaxTemperature, WaxThermalModel.MaximumTemperatureLimit);
            solver.SetFloat("_TemperatureLimit", TemperatureLimit);
            solver.SetInt("_DebugHotParticleCount", 0);
        }

        private float? lastSpoonTemperature;

        internal void SetSpoonTemperature(float temperature)
        {
            if (lastSpoonTemperature == temperature) return;
            lastSpoonTemperature = temperature;
            solver.SetFloat(ShaderId.SpoonTemperature, temperature);
        }

        internal void SetSpoonCorrectionDamping(float damping)
        {
            SpoonCorrectionDamping = Mathf.Clamp01(damping);
            solver.SetFloat("_SpoonCorrectionDamping", SpoonCorrectionDamping);
        }

        internal void SetFreshFloorRetention(float retention)
        {
            FreshFloorRetention = Mathf.Clamp01(retention);
            solver.SetFloat("_FreshFloorRetention", FreshFloorRetention);
        }

        internal void SetViscosityCorrectionReference(float reference)
        {
            ViscosityCorrectionReference = Mathf.Max(0f, reference);
            solver.SetFloat("_ViscosityCorrectionReference", ViscosityCorrectionReference);
        }

        private void ApplyEffectiveViscosityCorrectionFloor(float effectiveFloor)
        {
            if (solver == null || lastShaderViscosityCorrectionFloor == effectiveFloor) return;
            lastShaderViscosityCorrectionFloor = effectiveFloor;
            solver.SetFloat(ShaderId.ViscosityCorrectionFloor, effectiveFloor);
        }

        private void ApplyEffectiveWettingSpread(float effectiveSpread)
        {
            if (solver == null || lastShaderWettingSpread == effectiveSpread) return;
            lastShaderWettingSpread = effectiveSpread;
            solver.SetFloat(ShaderId.WettingSpread, effectiveSpread);
        }

        private void ResetPressWindowBoostState()
        {
            PressWindowBoostActive = false;
            LastStepIterations = Iterations;
            LastStepViscosityCorrectionFloor = ViscosityCorrectionFloor;
            ApplyEffectiveViscosityCorrectionFloor(ViscosityCorrectionFloor);
        }

        private void ResetWettingPhaseState()
        {
            pressWindowOpened = false;
            LastStepWettingSpread = WettingSpread;
            ApplyEffectiveWettingSpread(WettingSpread);
        }

        private void ApplyEffectiveCoolingScale(float effectiveScale)
        {
            if (solver == null || lastShaderCoolingScale == effectiveScale) return;
            lastShaderCoolingScale = effectiveScale;
            solver.SetFloat(ShaderId.CoolingScale, effectiveScale);
        }

        private void ApplyEffectiveCoolingTailSpeed(float effectiveSpeed)
        {
            if (solver == null || lastShaderCoolingTailSpeed == effectiveSpeed) return;
            lastShaderCoolingTailSpeed = effectiveSpeed;
            solver.SetFloat(ShaderId.CoolingTailSpeed, effectiveSpeed);
        }

        private void ResetCoolingHoldState()
        {
            pressCoolingHoldStartedPress = false;
            pressCoolingHoldCompleted = false;
            LastStepCoolingScale = 1f;
            LastStepCoolingTailSpeed = WaxThermalModel.CoolingTailSpeed;
            ApplyEffectiveCoolingScale(1f);
            ApplyEffectiveCoolingTailSpeed(WaxThermalModel.CoolingTailSpeed);
        }

        internal void SetPressWindowBoostEnabled(bool enabled)
        {
            PressWindowBoostEnabled = enabled;
            if (!enabled) ResetPressWindowBoostState();
        }

        internal void SetViscosityCorrectionFloor(float floor)
        {
            ViscosityCorrectionFloor = Mathf.Clamp01(floor);
            if (!PressWindowBoostActive) LastStepViscosityCorrectionFloor = ViscosityCorrectionFloor;
            ApplyEffectiveViscosityCorrectionFloor(ViscosityCorrectionFloor);
        }

        private bool IsPressWindowActive(
            bool active, bool releasing, bool hadPreviousStamp,
            float stampHeight, float previousHeight, float slope,
            bool requireBoostEnabled = true)
        {
            if ((requireBoostEnabled && !PressWindowBoostEnabled)
                || !active || releasing || MountedPartCount != 0 || LastStepUsedFixedPoolSurface)
                return false;
            if (!hadPreviousStamp || !(stampHeight < previousHeight))
                return false;
            float lowEdgeGap = stampHeight - Mathf.Abs(slope) * (StampRadius + CollisionRadius) - DomainMin.y;
            return lowEdgeGap <= PressWindowGapThresholdMm;
        }

        internal void SetWettingSpread(float spread)
        {
            WettingSpread = Mathf.Max(0f, spread);
            if (spoonActive || MountedPartCount != 0 || pressWindowOpened)
                LastStepWettingSpread = WettingSpread;
            ApplyEffectiveWettingSpread(WettingSpread);
        }

        internal void SetFluorineSpoon(bool fluorine)
        {
            FluorineSpoon = fluorine;
            solver.SetFloat("_SpoonWallAdhesion", SpoonWallAdhesion);
        }

        internal void SetStirrerShape(WaxStirrerShape shape)
        {
            StirrerShape = shape;
            solver.SetFloat(ShaderId.StirrerSideRadius, StirrerSideRadius);
            solver.SetFloat(ShaderId.StirrerFlatRadius, StirrerFlatRadius);
            solver.SetFloat(ShaderId.StirrerDrag, ActiveStirrerDrag);
            solver.SetFloat(ShaderId.StirrerMaxStepDisplacement, ActiveStirrerMaxStepDisplacement);
        }

        internal void SetStirrerGripScales(float rodGripScale, float spatulaGripScale)
        {
            RodGripScale = Mathf.Clamp(rodGripScale, MinStirrerGripScale, MaxStirrerGripScale);
            SpatulaGripScale = Mathf.Clamp(spatulaGripScale, MinStirrerGripScale, MaxStirrerGripScale);
            solver.SetFloat(ShaderId.StirrerMaxStepDisplacement, ActiveStirrerMaxStepDisplacement);
        }

#if UNITY_EDITOR
        // 項目207 の計測条件用。へらの握り倍率と密度フェードをこの solver だけ上書きする。
        internal void SetSpatulaGripForMeasurement(float gripScale, int fadeStartNeighbors, float fadeFloor)
        {
            SetStirrerGripScales(RodGripScale, gripScale);
            solver.SetInt("_StirrerGripFadeStartNeighbors", fadeStartNeighbors);
            solver.SetFloat("_StirrerGripFadeFloor", fadeFloor);
        }
#endif

        internal void SetSpoonWallAdhesionEnabled(bool enabled)
        {
            SpoonWallAdhesionEnabled = enabled;
            solver.SetFloat("_SpoonWallAdhesion", SpoonWallAdhesion);
        }

        private bool IsSpillGateActive =>
            ContainerWallEnabled && SpoonSpillEnabled && spoonActive && spoonLevel && stirrerActive && stirrerSpeedSq > 1e-6f;

        private void UpdateSpillEnabledUniform()
            => solver.SetInt(ShaderId.SpillEnabled, IsSpillGateActive ? 1 : 0);

        internal void SetSpoonSpillEnabled(bool enabled)
        {
            SpoonSpillEnabled = enabled;
            UpdateSpillEnabledUniform();
        }

        internal void SetContainerWallEnabled(bool enabled)
        {
            ContainerWallEnabled = enabled;
            SpoonSpillEnabled = enabled;
            solver.SetInt(ShaderId.ContainerWallEnabled, enabled ? 1 : 0);
            UpdateSpillEnabledUniform();
        }

        internal void SetPourScanEnabled(bool enabled)
        {
            PourScanEnabled = enabled;
        }

        internal void SetColorExchange(float diffusion, float stirring)
        {
            ColorDiffusion = Mathf.Max(0f, diffusion);
            ColorStirringExchange = Mathf.Max(0f, stirring);
            solver.SetFloat("_ColorDiffusion", ColorDiffusion);
            solver.SetFloat("_ColorStirring", ColorStirringExchange);
        }

        internal void SetColorMixScales(float stirMixScale, float pourMixScale)
        {
            StirMixScale = Mathf.Clamp(stirMixScale, WaxParticleColor.MinMixScale, WaxParticleColor.MaxMixScale);
            PourMixScale = Mathf.Clamp(pourMixScale, WaxParticleColor.MinMixScale, WaxParticleColor.MaxMixScale);
            solver.SetFloat(ShaderId.StirMixScale, StirMixScale);
            solver.SetFloat(ShaderId.PourMixScale, PourMixScale);
        }

        internal void SetGlitterExchange(float diffusion, float stirring)
        {
            glitterDiffusion = Mathf.Max(0f, diffusion);
            glitterStirringExchange = Mathf.Max(0f, stirring);
            solver.SetFloat("_GlitterDiffusion", glitterDiffusion);
            solver.SetFloat("_GlitterStirring", glitterStirringExchange);
        }

        internal void SetReheating(int side)
        {
            if (side != 0)
            {
                releasedHeadContactSolid = false;
                fixedPoolSurface = null;
                InvalidateFormedStamp("再加熱");
            }
            ReheatSide = Math.Sign(side);
            solver.SetInt("_ReheatSide", ReheatSide);
        }

        internal void SetEmbossHeating(bool active)
        {
            if (active)
            {
                fixedPoolSurface = null;
                InvalidateFormedStamp("エンボス加熱");
                if (!EmbossHeaterUsed) SetEmbossHeaterUsedForGate(true);
            }
            embossHeatingActive = active;
            solver.SetVector("_EmbossHeat", new Vector4(active ? 1f : 0f, 0f, 0f, 0f));
        }

        internal static Vector2 ComputePourScanOffset(float tiltDegrees, float pourElapsedSeconds,
            bool enabled = DefaultPourScanEnabled)
        {
            if (!enabled || !float.IsFinite(tiltDegrees) || !float.IsFinite(pourElapsedSeconds)
                || tiltDegrees <= 0f || pourElapsedSeconds <= 0f || PourScanRadiusMm <= 0f)
                return Vector2.zero;
            float ramp = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(tiltDegrees / PourScanTiltRampDegrees));
            float radius = PourScanRadiusMm * ramp;
            float theta = PourScanAngularSpeedRadPerSec * pourElapsedSeconds;
            return new Vector2(radius * Mathf.Cos(theta), radius * Mathf.Sin(theta));
        }

        internal void SetSpoonPose(float tiltDegrees, float offset, float offsetZ = 0f,
            Vector3 stationOffset = default)
        {
            Matrix4x4 previous = SpoonToWorld;
            SpoonRotation = Quaternion.Euler(0f, 0f, tiltDegrees);
            float radians = tiltDegrees * Mathf.Deg2Rad;
            float lift = SpoonRadius * Mathf.Sin(radians);
            // The main stream starts near 64° in 11-1. Ease into a fixed lip X at high
            // tilt, leaving room for the stream to travel left on its way to the tray.
            // Particle center at the low rim (spout lip at (-rimRadius, 0)), using the same contact surface as ProjectToContainer.
            float rimRadius = SpoonRadius - CollisionRadius;
            float spoutT = Mathf.Clamp01((rimRadius - SpoonSpoutStartRadius) / (SpoonRadius - SpoonSpoutStartRadius));
            float spoutNotch = SpoonSpoutDepth * spoutT * spoutT * (3f - 2f * spoutT);
            float rimHeight = SpoonCurvature * rimRadius * rimRadius
                + CollisionRadius * Mathf.Sqrt(1f + 4f * SpoonCurvature * SpoonCurvature * rimRadius * rimRadius)
                - spoutNotch;
            float rimX = (SpoonRadius - rimHeight) * Mathf.Sin(radians) - rimRadius * Mathf.Cos(radians);
            // Smooth positive part of (rimX - target), with matching slope at both ends.
            float approach = Mathf.Max(0f, rimX - PourRimTargetX + NeighborSupport);
            float correction = approach < 2f * NeighborSupport ? approach * approach / (4f * NeighborSupport) : rimX - PourRimTargetX;
            Vector3 pivot = new(offset + lift - correction, SpoonBaseHeight + SpoonRestHeight + lift, offsetZ);
            pivot += stationOffset;
            SpoonToWorld = Matrix4x4.TRS(pivot, SpoonRotation, Vector3.one)
                * Matrix4x4.Translate(Vector3.down * SpoonBaseHeight);
            solver.SetMatrix(ShaderId.SpoonToWorld, SpoonToWorld);
            solver.SetMatrix(ShaderId.WorldToSpoon, SpoonToWorld.inverse);
            solver.SetInt(ShaderId.PourEnabled, tiltDegrees > 0f ? 1 : 0);
            spoonLevel = tiltDegrees == 0f;
            if (spoonActive && Count > 0)
            {
                // 固化部も含め、スプーン内の蝋だけを剛体移動。注いだ蝋は世界座標に残す。
                solver.SetMatrix(ShaderId.SpoonMotion, SpoonToWorld * previous.inverse);
                solver.Dispatch(moveSpoon, particleGroups, 1, 1);
                if (MayHaveBubbles || DisableS4Optimizations)
                    solver.Dispatch(moveSpoonBubbles, BubbleCapacity / ThreadsPerGroup, 1, 1);
                surfaceGridCurrent = surfaceAnisotropyCurrent = false;
                gridAppendPending = false;
            }
            stirrerActive = false;
            stirrerSpeedSq = 0f;
            solver.SetInt(ShaderId.StirrerActive, 0); // Refreshed with the rod's new pose before the next step.
            UpdateSpillEnabledUniform();
        }

        internal void SetStirrer(bool active, Vector3 localPosition, Vector3 localVelocity)
        {
            stirrerActive = active && spoonActive;
            Vector3 worldVelocity = SpoonToWorld.MultiplyVector(localVelocity);
            stirrerSpeedSq = stirrerActive ? worldVelocity.sqrMagnitude : 0f;
            solver.SetInt(ShaderId.StirrerActive, stirrerActive ? 1 : 0);
            solver.SetVector(ShaderId.StirrerPosition, SpoonToWorld.MultiplyPoint3x4(localPosition));
            solver.SetVector(ShaderId.StirrerVelocity, worldVelocity);
            solver.SetVector(ShaderId.StirrerAxis, SpoonRotation * Vector3.up);
            UpdateSpillEnabledUniform();
        }

        private void SetStampFootprint(float slope, float offset)
        {
            solver.SetFloat(ShaderId.StampSlope, slope);
            solver.SetFloat(ShaderId.StampOffset, workMatCenterXZ.x + offset);
            solver.SetFloat(ShaderId.StampOffsetZ, workMatCenterXZ.y);
            solver.SetInt(ShaderId.MountedPartCount, MountedPartCount);
        }

        // Called after the thin-sheet heater has finished. Only cache an entirely fixed pool
        // when neither the tray nor any particle can heat it back through the melting point.
        internal void ReadPressStart(float tiltRadians, float offset)
        {
            releasedHeadContactSolid = false;
            InvalidateSolidStampSample();
            ResetPatternForming();
            ReadThermalSummary();
            fixedPoolSurface = null;
            if (Count == 0 || SolidCount != Count || MountedPartCount > 0 || ReheatSide != 0) return;
            for (int i = 0; i < Count; i++)
            {
                float solidification = WaxThermalModel.SolidificationTemperature((WaxKind)particleKinds[i]);
                if (BaseTemperature > solidification || thermalReadback[i].x > solidification) return;
            }
            float height = PreviewStampHeight(0f, tiltRadians, offset);
            fixedPoolSurface = (Mathf.Tan(tiltRadians), offset, GrooveWidth, height);
        }

        // Tilt and offset can change on a paused frame, without a thermal or motion step.
        internal float PreviewStampHeight(float candidate, float tiltRadians, float offset)
        {
            if (spoonActive || Count == 0) return candidate;
            RefreshProductHeightfield();
            SetStampFootprint(Mathf.Tan(tiltRadians), offset);
            solver.Dispatch(findSolidStampHeight, 1, 1, 1);
            return Mathf.Max(candidate, ReadSolidStampHeight());
        }

        internal float Step(bool stampActive, float stampHeight, float stampTiltRadians, float stampOffset = 0f,
            bool releasing = false, float postPressCoolingScale = 1f)
        {
            using var stepScope = StepMarker.Auto();
            RefreshProductHeightfield();
            bool active = stampActive && !spoonActive;
            // 05-3 samples the contact layer just before lifting. Once the head is raised,
            // coating rechecks the current thermal summary without a head pose.
            if (releasing && !wasReleasing) releasedHeadContactSolid = HeadContactSolidFraction == 1f;
            else if (active && !releasing) releasedHeadContactSolid = false;
            float slope = Mathf.Tan(stampTiltRadians);
            InvalidateFormedPose(slope, stampOffset);
            simulationClockSeconds += StepSeconds;
            LastStepUsedFixedPoolSurface = false;
            LastStepCheckedSolidStampHeight = false;
            if (fixedPoolSurface is { } surface && active)
            {
                if (surface.slope == slope && surface.offset == stampOffset && surface.width == GrooveWidth)
                {
                    stampHeight = Mathf.Max(stampHeight, surface.height);
                    LastStepUsedFixedPoolSurface = true;
                }
                else
                    fixedPoolSurface = null;
            }
            bool sameFootprint = previousStampActive && slope == previousStampSlope
                && stampOffset == previousStampOffset && GrooveWidth == previousGrooveWidth;
            // The tray's XZ clamp runs after head projection. Keep the footprint inside
            // the walls so that clamp cannot move an unprojected particle under the head.
            float footprintRadius = ActiveStampOutline.MaxRadius + CollisionRadius;
            float stampWorldX = workMatCenterXZ.x + stampOffset;
            bool footprintInsideTray = stampWorldX - footprintRadius > activeDomainMin.x + CollisionRadius
                && stampWorldX + footprintRadius < activeDomainMax.x - CollisionRadius;
            UpdateSolidStampReadbackState(active && sameFootprint && !releasing && !wasReleasing
                && !fixedPoolSurface.HasValue && footprintInsideTray && stampHeight <= previousStampHeight);
            // With an unchanged footprint, a stationary or rising head keeps existing solids
            // at or below the stop zone. Newly frozen particles were below the face while liquid.
            bool checkHeight = active && !fixedPoolSurface.HasValue && (!sameFootprint || stampHeight < previousStampHeight);
#if UNITY_EDITOR
            bool profilePasses = ProfileStepPasses;
            System.Diagnostics.Stopwatch passWatch = null;
            double tempMs = 0.0, predictMs = 0.0, densityMs = 0.0, velGridBubbleMs = 0.0;
            double viscosityMs = 0.0, colorMs = 0.0, commitMs = 0.0;
            if (profilePasses && Count > 0)
            {
                SyncPassBuffer(Positions);
                passWatch = System.Diagnostics.Stopwatch.StartNew();
            }
#endif
            if (Count > 0)
            {
                solver.SetInt(ShaderId.StampActive, active ? 1 : 0);
                solver.SetFloat(ShaderId.StampHeight, stampHeight);
                SetStampFootprint(slope, stampOffset);
                solver.SetInt(ShaderId.CheckSolidStampHeight, checkHeight ? 1 : 0);
                // 項目174: 注ぎ完了〜押印完了の冷却ホールド。項目167 の pressWindowOpened とは独立に管理する。
                if (releasing
                    || LastStepUsedFixedPoolSurface
                    || (active && previousStampActive && !(stampHeight < previousStampHeight))
                    || (pressCoolingHoldStartedPress && !active))
                {
                    pressCoolingHoldCompleted = true;
                }
                bool coolingHoldActive = !spoonActive
                    && MountedPartCount == 0
                    && (!HasPouredInitialState || pouredPoolCaptured)
                    && !pressCoolingHoldCompleted
                    && ReheatSide == 0
                    && !embossHeatingActive
                    && !RimEmbossHeaterActive;
                // 項目395: 実プレイで押印完了後（冷やす工程）の冷却速度だけ専用倍率で加速する。
                bool postPressCoolingActive = !coolingHoldActive
                    && !spoonActive
                    && MountedPartCount == 0
                    && pressCoolingHoldCompleted
                    && active
                    && !releasing
                    && ReheatSide == 0
                    && !embossHeatingActive
                    && !RimEmbossHeaterActive
                    && float.IsFinite(postPressCoolingScale)
                    && postPressCoolingScale > 1f;
                float effectiveCoolingScale = coolingHoldActive
                    ? PressWindowCoolingScale
                    : (postPressCoolingActive ? postPressCoolingScale : 1f);
                float effectiveCoolingTailSpeed = postPressCoolingActive
                    ? WaxThermalModel.CoolingTailSpeed * postPressCoolingScale
                    : WaxThermalModel.CoolingTailSpeed;
                LastStepCoolingScale = effectiveCoolingScale;
                LastStepCoolingTailSpeed = effectiveCoolingTailSpeed;
                ApplyEffectiveCoolingScale(effectiveCoolingScale);
                ApplyEffectiveCoolingTailSpeed(effectiveCoolingTailSpeed);
#if UNITY_EDITOR
                if (!freezeThermalForMeasurement)
#endif
                {
                    if (checkHeight) solver.Dispatch(findSolidStampHeight, 1, 1, 1);
                    if (HeatConduction > 0f)
                    {
                        // 前ステップ末の全粒子リストを再利用。追加・リセット・器の移動後だけ再構築。
                        EnsureSurfaceGrid();
                        solver.Dispatch(sampleThermalNeighbors, particleGroups, 1, 1);
                        solver.Dispatch(conductHeat, particleGroups, 1, 1);
                    }
                    solver.Dispatch(updateTemperature, particleGroups, 1, 1);
                }
            }
#if UNITY_EDITOR
            if (!freezeThermalForMeasurement)
#endif
            {
                // A preheated empty base still loses heat between pours.
                solver.Dispatch(updateBaseTemperature, 1, 1, 1);
            }
#if UNITY_EDITOR
            if (profilePasses && Count > 0)
            {
                SyncPassBuffer(ThermalState);
                tempMs = passWatch.Elapsed.TotalMilliseconds;
                passWatch.Restart();
            }
#endif
            if (checkHeight && Count > 0)
            {
                // Sample after cooling so the stop includes newly frozen particles, before any motion.
                LastStepCheckedSolidStampHeight = true;
                stampHeight = ResolveSolidStampHeight(stampHeight, slope);
                solver.SetFloat(ShaderId.StampHeight, stampHeight);
            }
            if (Count > 0 && active && !releasing)
            {
                if (previousStampActive && !(stampHeight < previousStampHeight))
                    pressCoolingHoldCompleted = true;
                else
                    pressCoolingHoldStartedPress = true;
            }
            float lift = active && previousStampActive && releasing
                ? Mathf.Max(0f, stampHeight - previousStampHeight) : 0f;
            if (!releasing || !wasReleasing) headReleaseTravel = 0f;
            float adhesionLift = Mathf.Min(lift, Mathf.Max(0f, HeadAdhesionTravel - headReleaseTravel));
            headReleaseTravel += lift;
            // The first active step establishes contact at its initial offset.
            float stickShift = previousStampActive ? stampOffset - previousStampOffset : 0f;
            bool nearSolidWait = active && previousStampActive && !releasing && !(stampHeight < previousStampHeight);
            bool inPressWindow = IsPressWindowActive(
                active, releasing, previousStampActive, stampHeight, previousStampHeight, slope,
                requireBoostEnabled: false);
            bool pressWindowActive = PressWindowBoostEnabled && inPressWindow;
            if (inPressWindow) pressWindowOpened = true;
            previousStampHeight = stampHeight;
            previousStampSlope = slope;
            previousStampOffset = stampOffset;
            previousGrooveWidth = GrooveWidth;
            previousStampActive = active;
            wasReleasing = releasing;
            if (Count == 0)
            {
                ResetPressWindowBoostState();
                ResetWettingPhaseState();
                ResetCoolingHoldState();
#if UNITY_EDITOR
                if (profilePasses) LastStepPassTiming = default;
#endif
                return stampHeight; // A zero-group dispatch is invalid on some graphics APIs.
            }
            SetTrappedAirPressureForStep(active && !releasing);
            solver.SetFloat(ShaderId.HeadLift, lift);
            solver.SetInt(ShaderId.NearSolidWait, nearSolidWait ? 1 : 0);
            solver.SetFloat(ShaderId.HeadAdhesionLift, adhesionLift);
            solver.SetFloat(ShaderId.MountedPartShift, MountedPartCount > 0 ? stampHeight - mountedHeight : 0f);
            solver.SetFloat(ShaderId.StampStickShift, stickShift);
            mountedHeight = stampHeight;
            UpdateSpillEnabledUniform();
#if UNITY_EDITOR
            if (profilePasses) passWatch.Restart();
#endif
            // Emission invalidates support, even if the committed grid only needs
            // its new tail. Restore it before both support propagation and grip fade.
            if (spoonActive && !supportGridValid)
            {
                EnsureSurfaceGrid();
                supportGridValid = true;
            }
            solver.SetInt(ShaderId.SupportGridValid, supportGridValid ? 1 : 0);
            if (supportGridValid)
            {
                if (!surfaceGridCurrent) EnsureSurfaceGrid();
                solver.Dispatch(resetSolidSupportDispatch, 1, 1, 1);
                solver.Dispatch(initSolidSupport, particleGroups, 1, 1);
                // A graph with Count vertices needs at most Count - 1 edges. Round
                // up to an even pass count so Predict always reads the final _Lambdas.
                int supportPasses = Mathf.Min(SolidSupportPropagationPasses, 2 * (Count / 2));
                // Even chunks leave the current support in _Lambdas at every boundary.
                for (int chunk = 0; chunk < supportPasses; chunk += SolidSupportChunkPasses)
                {
                    int end = Mathf.Min(chunk + SolidSupportChunkPasses, supportPasses);
                    GraphicsBuffer chunkArgs = chunk == 0 ? solidSupportDispatch : solidSupportDispatchNext;
                    for (int pass = chunk; pass < end; pass++)
                    {
                        solver.SetInt(ShaderId.SupportPass, pass & 1);
                        solver.DispatchIndirect(propagateSolidSupport, chunkArgs);
                    }
                    if (end < supportPasses)
                        solver.Dispatch(finishSolidSupportChunk, 1, 1, 1);
                }
            }
            solver.Dispatch(predict, particleGroups, 1, 1);
#if UNITY_EDITOR
            if (profilePasses)
            {
                SyncPassBuffer(predicted);
                predictMs = passWatch.Elapsed.TotalMilliseconds;
                passWatch.Restart();
            }
#endif

            int stepIterations = pressWindowActive ? PressWindowBoostIterations : Iterations;
            float effectiveViscosityFloor = pressWindowActive
                ? Mathf.Max(ViscosityCorrectionFloor, PressWindowViscosityCorrectionFloor)
                : ViscosityCorrectionFloor;
            bool prePressWettingActive = !spoonActive && MountedPartCount == 0 && !pressWindowOpened;
            float effectiveWettingSpread = prePressWettingActive
                ? Mathf.Max(WettingSpread, PrePressWettingSpread)
                : WettingSpread;
            PressWindowBoostActive = pressWindowActive;
            LastStepIterations = stepIterations;
            LastStepViscosityCorrectionFloor = effectiveViscosityFloor;
            LastStepWettingSpread = effectiveWettingSpread;
            ApplyEffectiveViscosityCorrectionFloor(effectiveViscosityFloor);
            ApplyEffectiveWettingSpread(effectiveWettingSpread);

            try
            {
                using (DensityMarker.Auto())
                {
                    for (int i = 0; i < stepIterations; i++)
                    {
                        // The first build can follow a reset or emission with a different count.
                        // Each subsequent build follows an ApplyCorrection that cleared this grid.
                        RebuildGrid(alreadyCleared: i > 0);
                        solver.Dispatch(calculateLambda, particleGroups, 1, 1);
                        solver.Dispatch(calculateCorrection, particleGroups, 1, 1);
                        solver.Dispatch(applyCorrection, particleGroups, 1, 1);
                    }
                }
            }
            finally
            {
                if (pressWindowActive)
                    ApplyEffectiveViscosityCorrectionFloor(ViscosityCorrectionFloor);
                if (prePressWettingActive)
                    ApplyEffectiveWettingSpread(WettingSpread);
            }
#if UNITY_EDITOR
            if (profilePasses)
            {
                SyncPassBuffer(predicted);
                densityMs = passWatch.Elapsed.TotalMilliseconds;
                passWatch.Restart();
            }
#endif

            using var finishScope = FinishMarker.Auto();
            // Skip color/glitter exchange when uniform or when both diffusion and stirring are inactive.
            bool stirringExchangeActive = DisableS4Optimizations || (spoonActive && stirrerActive && stirrerSpeedSq > 0f);
            bool mixScaleActive = spoonActive ? (StirMixScale > 0f || PourMixScale > 0f) : PourMixScale > 0f;
            bool colorExchangeEnabled = (ColorDiffusion > 0f || (ColorStirringExchange > 0f && stirringExchangeActive))
                && (DisableS4Optimizations || mixScaleActive) && !colorIsUniform;
            bool glitterExchangeEnabled = HasGlitter
                && (glitterDiffusion > 0f || (glitterStirringExchange > 0f && stirringExchangeActive));
            bool exchangeEnabled = colorExchangeEnabled || glitterExchangeEnabled;
            solver.SetInt(ShaderId.ExchangeEnabled, exchangeEnabled ? 1 : 0);
            solver.SetInt(ShaderId.ColorExchangeEnabled, colorExchangeEnabled ? 1 : 0);
            solver.SetInt(ShaderId.GlitterExchangeEnabled, glitterExchangeEnabled ? 1 : 0);
            RebuildGrid(alreadyCleared: true);
            solver.Dispatch(calculateVelocity, particleGroups, 1, 1);
            StepBubbles(); // 最終近傍と移動前後の位置を読み、蝋の確定前に独立した泡だけを進める。
#if UNITY_EDITOR
            if (profilePasses)
            {
                SyncPassBuffer(MayHaveBubbles || DisableS4Optimizations ? bubblesBuffer : scratch);
                velGridBubbleMs = passWatch.Elapsed.TotalMilliseconds;
                passWatch.Restart();
            }
#endif
            solver.Dispatch(applyViscosity, particleGroups, 1, 1);
#if UNITY_EDITOR
            if (profilePasses)
            {
                SyncPassBuffer(velocities);
                viscosityMs = passWatch.Elapsed.TotalMilliseconds;
                passWatch.Restart();
            }
#endif
            if (exchangeEnabled)
            {
                solver.Dispatch(exchangeColors, particleGroups, 1, 1);
                if (colorExchangeEnabled) colorUnitsDirty = true;
            }
#if UNITY_EDITOR
            if (profilePasses)
            {
                if (exchangeEnabled)
                {
                    SyncPassBuffer(exchangeDeltas);
                    colorMs = passWatch.Elapsed.TotalMilliseconds;
                }
                passWatch.Restart();
            }
#endif
            solver.Dispatch(commitParticles, particleGroups, 1, 1);
#if UNITY_EDITOR
            if (profilePasses)
            {
                SyncPassBuffer(Positions);
                commitMs = passWatch.Elapsed.TotalMilliseconds;
                LastStepPassTiming = new StepPassTiming(
                    tempMs, predictMs, densityMs, velGridBubbleMs,
                    viscosityMs, colorMs, commitMs, exchangeEnabled);
            }
#endif
            surfaceGridCurrent = true; // Commit copied the positions already indexed by the final grid.
            supportGridValid = true;
            surfaceAnisotropyCurrent = false;
            return stampHeight;
        }

        internal void UpdateSurfaceAnisotropy()
        {
            if (Count == 0 || surfaceAnisotropyCurrent) return;

            using var scope = SurfaceAnisotropyMarker.Auto();
            EnsureSurfaceGrid();
            solver.Dispatch(calculateSurfaceAnisotropy, particleGroups, 1, 1);
            surfaceAnisotropyCurrent = true;
        }

        // Reset, emission and spoon motion can change positions even with the solver paused.
        internal void EnsureSurfaceGrid()
        {
            if (surfaceGridCurrent || Count == 0) return;
            solver.SetBuffer(fillGrid, ShaderId.Predicted, Positions);
            try
            {
                if (gridAppendPending)
                {
                    int appendedCount = Count - previousGridCount;
                    solver.SetInt(ShaderId.GridStartIndex, previousGridCount);
                    try
                    {
                        solver.Dispatch(fillGrid, (appendedCount + ThreadsPerGroup - 1) / ThreadsPerGroup, 1, 1);
                    }
                    finally
                    {
                        solver.SetInt(ShaderId.GridStartIndex, 0);
                    }
                    previousGridCount = Count;
                    previousGridGroups = particleGroups;
                    gridAppendPending = false;
                }
                else RebuildGrid();
            }
            finally
            {
                solver.SetBuffer(fillGrid, ShaderId.Predicted, predicted);
            }
            surfaceGridCurrent = true;
        }

        private void RebuildGrid(bool alreadyCleared = false)
        {
            if (!alreadyCleared && previousGridCount > 0)
            {
                solver.SetInt(ShaderId.PreviousGridCount, previousGridCount);
                solver.Dispatch(clearGrid, previousGridGroups, 1, 1);
            }
            solver.Dispatch(fillGrid, particleGroups, 1, 1);
            previousGridCount = Count;
            previousGridGroups = particleGroups;
            gridAppendPending = false;
        }
    }
}
