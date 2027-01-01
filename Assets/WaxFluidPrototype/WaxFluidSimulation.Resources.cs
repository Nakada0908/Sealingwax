using UnityEngine;

namespace Sealingwax.Prototype
{
    // GPU resource lifetime, solver parameters and per-kernel buffer bindings.
    internal sealed partial class WaxFluidSimulation
    {
        internal void Initialize(ComputeShader source)
        {
            solver = UnityEngine.Object.Instantiate(source);
            // 最大8粒の仕込み全量と、二度押し用の注ぎ足しを同時に収容する（検証専用の容量指定がある場合はそれを使う）。
            int defaultCapacity = WaxBeadMelting.MaximumBeads * PortionsPerBead + ScaleParticleCount(BackgroundParticles);
            Capacity = capacityOverride ?? defaultCapacity;
            zeroVelocities = new Vector4[Capacity];
            colorReadback = new WaxColorState[Capacity];
            zeroGlitter = new Vector3Int[Capacity];
            thermalReadback = new Vector4[Capacity];
            thermalEmission = new Vector4[Capacity];
            particleKinds = new uint[Capacity];

            Vector3 gridExtent = (activeGridMax - activeGridMin) / NeighborSupport;
            GridSize = Vector3Int.CeilToInt(gridExtent);
            int cellCount = GridSize.x * GridSize.y * GridSize.z;
            previousGridCount = previousGridGroups = 0;

            // Preserve the sufficient-amount capacity; low-amount and melting modes use an active prefix.
            Positions = new ComputeBuffer(Capacity, sizeof(float) * 4);
            SurfaceAnisotropy = new ComputeBuffer(Capacity, sizeof(float) * 12); // Three float4 axes.
            predicted = new ComputeBuffer(Capacity, sizeof(float) * 4);
            velocities = new ComputeBuffer(Capacity, sizeof(float) * 4);
            scratch = new ComputeBuffer(Capacity, sizeof(float) * 4);
            lambdas = new ComputeBuffer(Capacity, sizeof(float));
            // Initial and subsequent chunk dispatches use separate buffers: the
            // GraphicsBuffer DispatchIndirect overload takes no args offset.
            solidSupportDispatch = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 3, sizeof(uint));
            solidSupportDispatchNext = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 3, sizeof(uint));
            groundedPoolFlag = new ComputeBuffer(1, sizeof(uint));
            // Each grid has a second list containing only solid particles in the same cell.
            AllocateCellHeads(cellCount);
            next = new ComputeBuffer(Capacity * 2, sizeof(int));
            // Reserve one GPU-only slot after the readback counters for SupportChangedIndex.
            pourCount = new ComputeBuffer(PourCountBufferLength + 1, sizeof(int));
            ColorUnits = new ComputeBuffer(Capacity, WaxParticleColor.BufferStride);
            const int exchangeDeltasPerParticle = 6; // Color R, G, B (+0..+2), glitter gold, silver, aurora (+3..+5), as in WaxFluid.compute.
            exchangeDeltas = new ComputeBuffer(Capacity * exchangeDeltasPerParticle, sizeof(int));
            colorWeights = new ComputeBuffer(Capacity, sizeof(float));
            GlitterUnits = new ComputeBuffer(Capacity, WaxGlitter.BufferStride);
            ThermalState = new ComputeBuffer(Capacity, sizeof(float) * 4);
            particleKindsBuffer = new ComputeBuffer(Capacity, sizeof(uint));
            viscosity = new ComputeBuffer(Capacity, sizeof(float));
            thermalNeighbors = new ComputeBuffer(Capacity, sizeof(float) * 2);
            temperatureDeltas = new ComputeBuffer(Capacity, sizeof(float));
            baseTemperatureRise = new ComputeBuffer(1, sizeof(float));
            baseHeat = new ComputeBuffer(1, sizeof(int));
            solidStampHeight = new ComputeBuffer(1, sizeof(float));
            solidStampHeight.SetData(solidStampReadback);
            int backgroundCapacity = capacityOverride.HasValue ? 1 : ScaleParticleCount(BackgroundParticles);
            backgroundPourXZ = new ComputeBuffer(backgroundCapacity, sizeof(float) * 2);

            solver.SetInt("_CellCount", cellCount);
            solver.SetInt("_ParticleCapacity", Capacity);
            solver.SetInts("_GridSize", GridSize.x, GridSize.y, GridSize.z);
            solver.SetVector("_GridMin", activeGridMin);
            solver.SetVector("_DomainMin", activeDomainMin);
            solver.SetVector("_DomainMax", activeDomainMax);
            solver.SetFloat(ShaderId.StampOffsetZ, workMatCenterXZ.y);
            solver.SetFloat("_DeskTopY", WaxWorkbenchStage.DeskTopY);
            solver.SetInt("_GridStartIndex", 0);
            solver.SetFloat("_Spacing", ParticleSpacing);
            solver.SetFloat("_Radius", CollisionRadius);
            solver.SetFloat("_Support", NeighborSupport);
            solver.SetFloat("_InverseSupport", 1f / NeighborSupport);
            solver.SetFloat("_InverseSupportSquared", 1f / (NeighborSupport * NeighborSupport));
            float restDensity = RestDensity();
            solver.SetFloat("_GradientNormalization", -45f * 64f / (315f * NeighborSupport * restDensity));
            solver.SetFloat("_InverseRestDensity", 1f / restDensity);
            solver.SetFloat("_Step", StepSeconds);
            solver.SetFloat("_Gravity", 180f);
            solver.SetFloat("_AmbientTemperature", WaxThermalModel.AmbientTemperature);
            solver.SetFloat("_CoolingTailTemperature", WaxThermalModel.CoolingTailTemperature);
            solver.SetFloat("_CoolingTailSpeed", WaxThermalModel.CoolingTailSpeed);
            // ヘッドは室温固定。台の入熱は粒子の熱容量を単位に集計する。
            solver.SetFloat("_HeadTemperature", WaxThermalModel.AmbientTemperature);
            solver.SetFloat("_BaseHeatScale", WaxThermalModel.BaseHeatScale);
            solver.SetInt("_BaseHeatLimit", int.MaxValue / Capacity);
            SetBaseThermal(BaseInitialTemperature, BaseCapacityRatio, BaseCooling);
            solver.SetFloat("_FreshSlowOffset", WaxThermalModel.FreshSlowOffset);
            solver.SetFloat("_FreshHotOffset", WaxThermalModel.FreshHotOffset);
            solver.SetFloat("_FreshAirFactor", WaxThermalModel.FreshAirFactor);
            solver.SetFloat("_FreshBaseFactor", WaxThermalModel.FreshBaseFactor);
            solver.SetFloat("_LegacyAirExchange", WaxThermalModel.LegacyAirExchange);
            solver.SetFloat("_SpoonExchange", WaxThermalModel.SpoonExchange);
            solver.SetFloat("_ReheatHeadExchange", WaxThermalModel.DefaultHeadExchange);
            // 05-1 の接触判定幅 (mm) は解像度変更前の物理距離を維持する。
            solver.SetFloat("_ThermalContactRange", PreviousSpacing);
            solver.SetVectorArray("_KindTable", WaxThermalModel.BuildKindTable());
            solver.SetFloat("_ViscosityReferenceTemperature", WaxThermalModel.ReferenceTemperature);
            solver.SetFloat("_MinimumViscosity", WaxThermalModel.MinimumViscosity);
            solver.SetFloat("_MaximumViscosity", WaxThermalModel.MaximumViscosity);
            solver.SetFloat("_ReheatExchange", WaxThermalModel.ReheatExchange);
            SetTemperatureLimit(TemperatureLimit);
            SetWaxKind(Kind);
            SetCoolingRates(AirCooling, BulkCooling, MarbleExchange, SiliconeMatExchange, HeadExchange);
            SetHeatTransfer(FreshPourCooling, HeatConduction);
            SetSpoonTemperature(WaxThermalModel.AmbientTemperature);
            solver.SetFloat("_StampRadius", StampRadius);
            solver.SetVectorArray("_StampOutline", WaxHeadOutline.DefaultCircle.Packed);
            solver.SetFloat("_ReferencePressGap", ReferencePressGap);
            solver.SetFloat("_RimPressGap", RimPressGap);
            solver.SetFloat("_GrooveWidth", GrooveWidth);
            solver.SetFloat("_GrooveDepth", GrooveDepth);
            solver.SetFloat("_SolidStampZoneDepth", SolidStampZoneDepth);
            solver.SetInt("_SolidStampMinSupport", SolidStampMinSupport);
            solver.SetFloat("_StampThickness", StampThickness);
            solver.SetFloat("_HeadAdhesionRange", ParticleSpacing);
            solver.SetFloat("_SpoonRadius", SpoonRadius);
            solver.SetFloat("_SpoonBaseHeight", SpoonBaseHeight);
            solver.SetFloat("_SpoonCurvature", SpoonCurvature);
            solver.SetFloat("_SpoonSpoutDepth", SpoonSpoutDepth);
            solver.SetFloat("_SpoonSpoutStartRadius", SpoonSpoutStartRadius);
            solver.SetFloat("_SpoonSpoutCosHalfAngle", Mathf.Cos(SpoonSpoutHalfAngleDegrees * Mathf.Deg2Rad));
            SetStirrerShape(StirrerShape);
            solver.SetFloat("_StirrerLength", StirrerLength);
            solver.SetInt("_StirrerGripFadeStartNeighbors", StirrerGripFadeStartNeighbors);
            solver.SetInt("_StirrerGripFadeEndNeighbors", StirrerGripFadeEndNeighbors);
            solver.SetFloat("_StirrerGripFadeFloor", StirrerGripFadeFloor);
            SetSpoonCorrectionDamping(SpoonCorrectionDamping);
            SetFreshFloorRetention(FreshFloorRetention);
            SetWettingSpread(WettingSpread);
            SetViscosityCorrectionReference(ViscosityCorrectionReference);
            SetViscosityCorrectionFloor(ViscosityCorrectionFloor);
            SetFluorineSpoon(FluorineSpoon);
            solver.SetFloat("_SpillMinRadialSpeed", SpillMinRadialSpeed);
            solver.SetFloat("_SpillRimHeightMargin", SpillRimHeightMargin);
            SetContainerWallEnabled(ContainerWallEnabled);
            SetColorExchange(ColorDiffusion, ColorStirringExchange);
            SetColorMixScales(StirMixScale, PourMixScale);
            SetGlitterExchange(glitterDiffusion, glitterStirringExchange);
            resetSolidSupportDispatch = solver.FindKernel("ResetSolidSupportDispatch");
            solver.SetBuffer(resetSolidSupportDispatch, "_SolidSupportDispatch", solidSupportDispatch);
            solver.SetBuffer(resetSolidSupportDispatch, "_PourCount", pourCount);
            solver.SetBuffer(resetSolidSupportDispatch, "_SolidSupportDispatchNext", solidSupportDispatchNext);
            initSolidSupport = Bind("InitSolidSupport", ("_Positions", Positions), ("_ThermalState", ThermalState),
                ("_Lambdas", lambdas));
            solver.SetBuffer(initSolidSupport, "_SolidSupportDispatch", solidSupportDispatch);
            propagateSolidSupport = Bind("PropagateSolidSupport", ("_Positions", Positions), ("_ThermalState", ThermalState),
                ("_Lambdas", lambdas), ("_Scratch", scratch), ("_PourCount", pourCount));
            solver.SetBuffer(propagateSolidSupport, "_PredictCellHeads", cellHeads);
            solver.SetBuffer(propagateSolidSupport, "_PredictNext", next);
            finishSolidSupportChunk = solver.FindKernel("FinishSolidSupportChunk");
            solver.SetBuffer(finishSolidSupportChunk, "_SolidSupportDispatch", solidSupportDispatch);
            solver.SetBuffer(finishSolidSupportChunk, "_SolidSupportDispatchNext", solidSupportDispatchNext);
            solver.SetBuffer(finishSolidSupportChunk, "_PourCount", pourCount);
            findGroundedPool = Bind("FindGroundedPool", ("_Positions", Positions), ("_GroundedPoolFlag", groundedPoolFlag));
            predict = Bind("Predict", ("_Positions", Positions), ("_Predicted", predicted), ("_Velocities", velocities),
                ("_ThermalState", ThermalState), ("_BackgroundPourXZ", backgroundPourXZ));
            // These aliases are read-only SRVs. Predict does not add a grid UAV.
            solver.SetBuffer(predict, "_PredictCellHeads", cellHeads);
            solver.SetBuffer(predict, "_PredictNext", next);
            solver.SetBuffer(predict, "_PredictSupport", lambdas);
            clearGrid = Bind("ClearGrid", ("_CellHeads", cellHeads), ("_Next", next));
            fillGrid = Bind("FillGrid", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next), ("_ThermalState", ThermalState));
            calculateLambda = Bind("CalculateLambda", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next), ("_Lambdas", lambdas), ("_ThermalState", ThermalState));
            calculateCorrection = Bind("CalculateCorrection", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next), ("_Lambdas", lambdas), ("_Scratch", scratch), ("_ThermalState", ThermalState));
            solver.SetBuffer(calculateCorrection, "_ParticleKinds", particleKindsBuffer);
            // Seven UAVs, including the two lists retired by ApplyCorrection.
            applyCorrection = Bind("ApplyCorrection", ("_Positions", Positions), ("_Predicted", predicted), ("_Scratch", scratch),
                ("_ThermalState", ThermalState), ("_BackgroundPourXZ", backgroundPourXZ),
                ("_CellHeads", cellHeads), ("_Next", next));
            calculateVelocity = Bind("CalculateVelocity", ("_Positions", Positions), ("_Predicted", predicted),
                ("_Scratch", scratch), ("_Velocities", velocities), ("_ThermalState", ThermalState),
                ("_PourCount", pourCount), ("_ExchangeDeltas", exchangeDeltas));
            sampleThermalNeighbors = Bind("SampleThermalNeighbors", ("_Positions", Positions), ("_CellHeads", cellHeads),
                ("_Next", next), ("_ThermalState", ThermalState), ("_ThermalNeighbors", thermalNeighbors));
            conductHeat = Bind("ConductHeat", ("_Positions", Positions), ("_CellHeads", cellHeads),
                ("_Next", next), ("_ThermalNeighbors", thermalNeighbors), ("_TemperatureDeltas", temperatureDeltas));
            findSolidStampHeight = Bind("FindSolidStampHeight", ("_Positions", Positions),
                ("_ThermalState", ThermalState), ("_SolidStampHeight", solidStampHeight));
            // Eight UAVs. Only this thermal pass needs the height from before the phase change.
            updateTemperature = Bind("UpdateTemperature", ("_Positions", Positions), ("_ThermalState", ThermalState),
                ("_Viscosity", viscosity), ("_Velocities", velocities), ("_TemperatureDeltas", temperatureDeltas),
                ("_BaseTemperatureRise", baseTemperatureRise), ("_BaseHeat", baseHeat), ("_SolidStampHeight", solidStampHeight));
            solver.SetBuffer(updateTemperature, "_ParticleKinds", particleKindsBuffer);
            updateBaseTemperature = Bind("UpdateBaseTemperature", ("_BaseTemperatureRise", baseTemperatureRise),
                ("_BaseHeat", baseHeat));
            applyViscosity = Bind("ApplyViscosity", ("_Predicted", predicted), ("_Velocities", velocities),
                ("_Scratch", scratch), ("_CellHeads", cellHeads), ("_Next", next),
                ("_Viscosity", viscosity), ("_ThermalState", ThermalState), ("_ColorWeights", colorWeights));
            solver.SetBuffer(applyViscosity, "_ParticleKinds", particleKindsBuffer);
            moveSpoon = Bind("MoveSpoon", ("_Positions", Positions), ("_Velocities", velocities));
            exchangeColors = Bind("ExchangeColors", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next),
                ("_ColorUnits", ColorUnits), ("_ExchangeDeltas", exchangeDeltas), ("_ColorWeights", colorWeights),
                ("_ThermalState", ThermalState), ("_GlitterUnits", GlitterUnits));
            commitParticles = Bind("CommitParticles", ("_ColorUnits", ColorUnits), ("_ExchangeDeltas", exchangeDeltas),
                ("_Positions", Positions), ("_Predicted", predicted), ("_GlitterUnits", GlitterUnits));
            solver.SetBuffer(commitParticles, "_CommitThermalState", ThermalState);
            calculateSurfaceAnisotropy = Bind("CalculateSurfaceAnisotropy", ("_Positions", Positions),
                ("_CellHeads", cellHeads), ("_Next", next), ("_SurfaceAnisotropy", SurfaceAnisotropy));
            InitializeBubbles();
            SetPatternStamp(false);
            UploadMouldCavity();
            UploadPressFrame();
            Reset();
        }

        private void AllocateCellHeads(int cellCount)
        {
            cellHeads?.Release();
            int solidFlagIndex = cellCount * 2;
            cellHeads = new ComputeBuffer(solidFlagIndex + 1, sizeof(int));
            var emptyHeads = new int[solidFlagIndex + 1];
            System.Array.Fill(emptyHeads, -1, 0, solidFlagIndex);
            cellHeads.SetData(emptyHeads);
        }

        private void UpdateGridAllocationAndUniforms()
        {
            Vector3Int nextGridSize = Vector3Int.CeilToInt((activeGridMax - activeGridMin) / NeighborSupport);
            int nextCellCount = nextGridSize.x * nextGridSize.y * nextGridSize.z;
            bool sizeChanged = nextGridSize != GridSize;
            GridSize = nextGridSize;
            solver.SetInt("_CellCount", nextCellCount);
            solver.SetInts("_GridSize", GridSize.x, GridSize.y, GridSize.z);
            solver.SetVector("_GridMin", activeGridMin);
            previousGridCount = previousGridGroups = 0;
            surfaceGridCurrent = surfaceAnisotropyCurrent = supportGridValid = gridAppendPending = false;
            if (!sizeChanged) return;

            AllocateCellHeads(nextCellCount);
            RebindCellHeads();
        }

        private void RebindCellHeads()
        {
            solver.SetBuffer(propagateSolidSupport, "_PredictCellHeads", cellHeads);
            solver.SetBuffer(predict, "_PredictCellHeads", cellHeads);
            solver.SetBuffer(clearGrid, "_CellHeads", cellHeads);
            solver.SetBuffer(fillGrid, "_CellHeads", cellHeads);
            solver.SetBuffer(calculateLambda, "_CellHeads", cellHeads);
            solver.SetBuffer(calculateCorrection, "_CellHeads", cellHeads);
            solver.SetBuffer(applyCorrection, "_CellHeads", cellHeads);
            solver.SetBuffer(sampleThermalNeighbors, "_CellHeads", cellHeads);
            solver.SetBuffer(conductHeat, "_CellHeads", cellHeads);
            solver.SetBuffer(applyViscosity, "_CellHeads", cellHeads);
            solver.SetBuffer(exchangeColors, "_CellHeads", cellHeads);
            solver.SetBuffer(calculateSurfaceAnisotropy, "_CellHeads", cellHeads);
            if (updateBubbles >= 0)
                solver.SetBuffer(updateBubbles, "_CellHeads", cellHeads);
        }

        public void Dispose()
        {
            if (formedStamp?.LocalFill != null) UnityEngine.Rendering.CoreUtils.Destroy(formedStamp.LocalFill);
            formedStamp = null;
            DisposeBubbles();
            if (groundedPoolReadbackPending)
            {
                if (!groundedPoolReadbackRequest.done) groundedPoolReadbackRequest.WaitForCompletion();
                groundedPoolReadbackPending = false;
            }
            if (solidStampHeightPending)
            {
                if (!solidStampHeightRequest.done) solidStampHeightRequest.WaitForCompletion();
                solidStampHeightPending = false;
            }
            if (airReadbackPending)
            {
                if (!airReadback.done) airReadback.WaitForCompletion();
                airReadbackPending = false;
            }
            if (thermalReadbackPending)
            {
                if (!baseReadbackRequest.done) baseReadbackRequest.WaitForCompletion();
                if (thermalReadbackCount > 0 && !thermalReadbackRequest.done) thermalReadbackRequest.WaitForCompletion();
                if ((headContactReadbackPose.HasValue || positionsReadbackRequested) && !headContactReadbackRequest.done)
                    headContactReadbackRequest.WaitForCompletion();
                thermalReadbackPending = false;
                positionsReadbackRequested = false;
            }
            if (colorReadbackPending)
            {
                if (!colorReadbackRequest.done)
                {
                    colorReadbackRequest.WaitForCompletion();
                }
                colorReadbackPending = false;
            }
            if (pourReadbackPending)
            {
                if (!pourReadback.done)
                {
                    pourReadback.WaitForCompletion();
                }
                pourReadbackPending = false;
            }
            Positions?.Release();
            SurfaceAnisotropy?.Release();
            predicted?.Release();
            velocities?.Release();
            scratch?.Release();
            lambdas?.Release();
            solidSupportDispatch?.Release();
            solidSupportDispatchNext?.Release();
            groundedPoolFlag?.Release();
            cellHeads?.Release();
            next?.Release();
            pourCount?.Release();
            ColorUnits?.Release();
            exchangeDeltas?.Release();
            colorWeights?.Release();
            GlitterUnits?.Release();
            ThermalState?.Release();
            viscosity?.Release();
            particleKindsBuffer?.Release();
            thermalNeighbors?.Release();
            temperatureDeltas?.Release();
            baseTemperatureRise?.Release();
            baseHeat?.Release();
            solidStampHeight?.Release();
            backgroundPourXZ?.Release();
            UnityEngine.Rendering.CoreUtils.Destroy(testStampHeightfield);
            UnityEngine.Rendering.CoreUtils.Destroy(solver);
        }

        private int Bind(string kernelName, params (string name, ComputeBuffer buffer)[] bindings)
        {
            int kernel = solver.FindKernel(kernelName);
            foreach ((string name, ComputeBuffer buffer) in bindings)
            {
                solver.SetBuffer(kernel, name, buffer);
            }
            return kernel;
        }

        private float RestDensity()
        {
            float density = 0f;
            for (int z = -2; z <= 2; z++)
            {
                for (int y = -2; y <= 2; y++)
                {
                    for (int x = -2; x <= 2; x++)
                    {
                        float weight = Mathf.Max(0f, 1f - (x * x + y * y + z * z) * ParticleSpacing * ParticleSpacing / (NeighborSupport * NeighborSupport));
                        density += weight * weight * weight;
                    }
                }
            }
            return density;
        }
    }
}
