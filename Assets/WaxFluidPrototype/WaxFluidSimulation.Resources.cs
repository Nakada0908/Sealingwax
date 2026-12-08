using UnityEngine;

namespace Sealingwax.Prototype
{
    // GPU resource lifetime, solver parameters and per-kernel buffer bindings.
    internal sealed partial class WaxFluidSimulation
    {
        internal void Initialize(ComputeShader source)
        {
            solver = UnityEngine.Object.Instantiate(source);
            CreateInitialState();
            // 仮: 従来の仕込み全量と、二度押し用の注ぎ足しを同時に収容する。
            int backgroundCapacity = BackgroundLayers * (2 * BackgroundGridRadius + 1) * (2 * BackgroundGridRadius + 1);
            Capacity = initialPositions.Length + backgroundCapacity;
            zeroVelocities = new Vector4[Capacity];
            colorReadback = new int[Capacity];
            thermalReadback = new Vector4[Capacity];
            thermalEmission = new Vector4[Capacity];

            Vector3 gridExtent = (DomainMax - DomainMin) / Support;
            Vector3Int gridSize = Vector3Int.CeilToInt(gridExtent);
            int cellCount = gridSize.x * gridSize.y * gridSize.z;
            gridGroups = (cellCount + ThreadsPerGroup - 1) / ThreadsPerGroup;

            // Preserve the sufficient-amount capacity; low-amount and melting modes use an active prefix.
            Positions = new ComputeBuffer(Capacity, sizeof(float) * 4);
            predicted = new ComputeBuffer(Capacity, sizeof(float) * 4);
            velocities = new ComputeBuffer(Capacity, sizeof(float) * 4);
            scratch = new ComputeBuffer(Capacity, sizeof(float) * 4);
            lambdas = new ComputeBuffer(Capacity, sizeof(float));
            cellHeads = new ComputeBuffer(cellCount, sizeof(int));
            next = new ComputeBuffer(Capacity, sizeof(int));
            pourCount = new ComputeBuffer(1, sizeof(int));
            RedUnits = new ComputeBuffer(Capacity, sizeof(int));
            colorDelta = new ComputeBuffer(Capacity, sizeof(int));
            colorWeights = new ComputeBuffer(Capacity, sizeof(float));
            ThermalState = new ComputeBuffer(Capacity, sizeof(float) * 4);
            viscosity = new ComputeBuffer(Capacity, sizeof(float));

            solver.SetInt("_CellCount", cellCount);
            solver.SetInts("_GridSize", gridSize.x, gridSize.y, gridSize.z);
            solver.SetVector("_DomainMin", DomainMin);
            solver.SetVector("_DomainMax", DomainMax);
            solver.SetFloat("_Spacing", Spacing);
            solver.SetFloat("_Radius", ParticleRadius);
            solver.SetFloat("_Support", Support);
            solver.SetFloat("_InverseRestDensity", 1f / RestDensity());
            solver.SetFloat("_Step", StepSeconds);
            solver.SetFloat("_Gravity", 180f);
            solver.SetFloat("_AmbientTemperature", WaxThermalModel.AmbientTemperature);
            // 仮: ヘッドと土台は大きな熱容量を持つ室温の熱浴として近似する。
            solver.SetFloat("_HeadTemperature", WaxThermalModel.AmbientTemperature);
            solver.SetFloat("_BaseTemperature", WaxThermalModel.AmbientTemperature);
            solver.SetFloat("_AirExchange", WaxThermalModel.AirExchange);
            solver.SetFloat("_SpoonExchange", WaxThermalModel.SpoonExchange);
            solver.SetFloat("_HeadExchange", WaxThermalModel.HeadExchange);
            // 仮の接触判定幅 (mm)。粒子の表面から1粒子間隔以内を接触層として扱う。
            solver.SetFloat("_ThermalContactRange", Spacing);
            solver.SetFloat("_ViscosityReferenceTemperature", WaxThermalModel.ReferenceTemperature);
            solver.SetFloat("_ViscosityTemperatureScale", WaxThermalModel.ViscosityTemperatureScale);
            solver.SetFloat("_MinimumViscosity", WaxThermalModel.MinimumViscosity);
            solver.SetFloat("_MaximumViscosity", WaxThermalModel.MaximumViscosity);
            solver.SetFloat("_SolidificationTemperature", WaxThermalModel.SolidificationTemperature);
            solver.SetFloat("_RemeltingTemperature", WaxThermalModel.RemeltingTemperature);
            solver.SetFloat("_ReheatTemperature", WaxThermalModel.ReheatTemperature);
            solver.SetFloat("_ReheatExchange", WaxThermalModel.ReheatExchange);
            SetWaxKind(Kind);
            SetBaseKind(BaseKind);
            SetSpoonTemperature(WaxThermalModel.AmbientTemperature);
            solver.SetFloat("_StampRadius", StampRadius);
            solver.SetFloat("_GrooveWidth", GrooveWidth);
            solver.SetFloat("_GrooveDepth", GrooveDepth);
            solver.SetFloat("_HeadAdhesionRange", HeadAdhesionRange);
            solver.SetFloat("_SpoonRadius", SpoonRadius);
            solver.SetFloat("_SpoonBaseHeight", SpoonBaseHeight);
            solver.SetFloat("_SpoonCurvature", SpoonCurvature);
            solver.SetFloat("_StirrerRadius", StirrerRadius);
            solver.SetFloat("_StirrerLength", StirrerLength);
            solver.SetFloat("_StirrerDrag", StirrerDrag);
            // 仮: 静止時は筋を残す弱い拡散 (/秒)、動く棒の近くでの追加交換速度 (/秒)。
            solver.SetFloat("_ColorDiffusion", 0.02f);
            solver.SetFloat("_ColorStirring", 12f);
            predict = Bind("Predict", ("_Positions", Positions), ("_Predicted", predicted), ("_Velocities", velocities), ("_ThermalState", ThermalState));
            clearGrid = Bind("ClearGrid", ("_CellHeads", cellHeads));
            fillGrid = Bind("FillGrid", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next));
            calculateLambda = Bind("CalculateLambda", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next), ("_Lambdas", lambdas), ("_ThermalState", ThermalState));
            calculateCorrection = Bind("CalculateCorrection", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next), ("_Lambdas", lambdas), ("_Scratch", scratch), ("_ThermalState", ThermalState));
            applyCorrection = Bind("ApplyCorrection", ("_Predicted", predicted), ("_Scratch", scratch), ("_ThermalState", ThermalState));
            calculateVelocity = Bind("CalculateVelocity", ("_Positions", Positions), ("_Predicted", predicted), ("_Scratch", scratch), ("_ThermalState", ThermalState), ("_PourCount", pourCount));
            updateTemperature = Bind("UpdateTemperature", ("_Positions", Positions), ("_ThermalState", ThermalState), ("_Viscosity", viscosity));
            applyViscosity = Bind("ApplyViscosity", ("_Positions", Positions), ("_Predicted", predicted), ("_Velocities", velocities), ("_Scratch", scratch), ("_CellHeads", cellHeads), ("_Next", next), ("_Viscosity", viscosity), ("_ThermalState", ThermalState));
            moveSpoon = Bind("MoveSpoon", ("_Positions", Positions), ("_Velocities", velocities));
            prepareColorExchange = Bind("PrepareColorExchange", ("_Predicted", predicted), ("_CellHeads", cellHeads),
                ("_Next", next), ("_ColorDelta", colorDelta), ("_ColorWeights", colorWeights));
            exchangeColors = Bind("ExchangeColors", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next),
                ("_RedUnits", RedUnits), ("_ColorDelta", colorDelta), ("_ColorWeights", colorWeights), ("_ThermalState", ThermalState));
            applyColorExchange = Bind("ApplyColorExchange", ("_RedUnits", RedUnits), ("_ColorDelta", colorDelta));
            InitializeBubbles();
            Reset();
        }

        public void Dispose()
        {
            DisposeBubbles();
            if (thermalReadbackPending)
            {
                if (!thermalReadbackRequest.done) thermalReadbackRequest.WaitForCompletion();
                thermalReadbackPending = false;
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
            predicted?.Release();
            velocities?.Release();
            scratch?.Release();
            lambdas?.Release();
            cellHeads?.Release();
            next?.Release();
            pourCount?.Release();
            RedUnits?.Release();
            colorDelta?.Release();
            colorWeights?.Release();
            ThermalState?.Release();
            viscosity?.Release();

            if (solver != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(solver);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(solver);
                }
            }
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

        private static float RestDensity()
        {
            float coefficient = 315f / (64f * Mathf.PI * Support * Support * Support);
            float density = 0f;
            for (int z = -2; z <= 2; z++)
            {
                for (int y = -2; y <= 2; y++)
                {
                    for (int x = -2; x <= 2; x++)
                    {
                        float weight = Mathf.Max(0f, 1f - (x * x + y * y + z * z) * Spacing * Spacing / (Support * Support));
                        density += coefficient * weight * weight * weight;
                    }
                }
            }
            return density;
        }
    }
}
