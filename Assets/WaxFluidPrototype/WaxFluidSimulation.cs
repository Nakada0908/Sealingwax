using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxFluidSimulation : IDisposable
    {
        internal const float StepSeconds = 1f / 120f;
        internal const float Spacing = 1.12f;
        internal const float ParticleRadius = 0.53f;
        internal const float StampRadius = 12.5f;
        internal const float DefaultGrooveWidth = 3f; // 仮置き: 02-3 の試験用寸法。
        internal const float GrooveDepth = 2f; // 仮置き: 計画書に深さの指定がないため 2.0 mm。
        private const float Support = Spacing * 2f;
        private const int ThreadsPerGroup = 64;
        internal const int Iterations = 3;

        private static readonly Vector3 DomainMin = new(-31f, 0f, -31f);
        private static readonly Vector3 DomainMax = new(31f, 42f, 31f);

        private ComputeShader solver;
        private ComputeBuffer predicted;
        private ComputeBuffer velocities;
        private ComputeBuffer scratch;
        private ComputeBuffer lambdas;
        private ComputeBuffer cellHeads;
        private ComputeBuffer next;
        private Vector4[] initialPositions;
        private Vector4[] initialVelocities;
        private int particleGroups;
        private int gridGroups;
        private int predict;
        private int clearGrid;
        private int fillGrid;
        private int calculateLambda;
        private int calculateCorrection;
        private int applyCorrection;
        private int calculateVelocity;
        private int applyViscosity;

        internal ComputeBuffer Positions { get; private set; }
        internal int Count => initialPositions.Length;
        internal float GrooveWidth { get; private set; } = DefaultGrooveWidth;

        internal void SetGrooveWidth(float width)
        {
            GrooveWidth = width;
            solver.SetFloat("_GrooveWidth", GrooveWidth);
        }

        internal void Initialize(ComputeShader source)
        {
            solver = UnityEngine.Object.Instantiate(source);
            CreateInitialState();

            Vector3 gridExtent = (DomainMax - DomainMin) / Support;
            Vector3Int gridSize = Vector3Int.CeilToInt(gridExtent);
            int cellCount = gridSize.x * gridSize.y * gridSize.z;
            gridGroups = (cellCount + ThreadsPerGroup - 1) / ThreadsPerGroup;

            // Allocate for the sufficient-amount preset; the low preset uses only its active prefix.
            Positions = new ComputeBuffer(Count, sizeof(float) * 4);
            predicted = new ComputeBuffer(Count, sizeof(float) * 4);
            velocities = new ComputeBuffer(Count, sizeof(float) * 4);
            scratch = new ComputeBuffer(Count, sizeof(float) * 4);
            lambdas = new ComputeBuffer(Count, sizeof(float));
            cellHeads = new ComputeBuffer(cellCount, sizeof(int));
            next = new ComputeBuffer(Count, sizeof(int));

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
            solver.SetFloat("_Viscosity", 0.42f);
            solver.SetFloat("_StampRadius", StampRadius);
            solver.SetFloat("_GrooveWidth", GrooveWidth);
            solver.SetFloat("_GrooveDepth", GrooveDepth);
            predict = Bind("Predict", ("_Positions", Positions), ("_Predicted", predicted), ("_Velocities", velocities));
            clearGrid = Bind("ClearGrid", ("_CellHeads", cellHeads));
            fillGrid = Bind("FillGrid", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next));
            calculateLambda = Bind("CalculateLambda", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next), ("_Lambdas", lambdas));
            calculateCorrection = Bind("CalculateCorrection", ("_Predicted", predicted), ("_CellHeads", cellHeads), ("_Next", next), ("_Lambdas", lambdas), ("_Scratch", scratch));
            applyCorrection = Bind("ApplyCorrection", ("_Predicted", predicted), ("_Scratch", scratch));
            calculateVelocity = Bind("CalculateVelocity", ("_Positions", Positions), ("_Predicted", predicted), ("_Scratch", scratch));
            applyViscosity = Bind("ApplyViscosity", ("_Positions", Positions), ("_Predicted", predicted), ("_Velocities", velocities), ("_Scratch", scratch), ("_CellHeads", cellHeads), ("_Next", next));
            Reset();
        }

        internal void Reset(bool lowAmount = false)
        {
            CreateInitialState(lowAmount);
            particleGroups = (Count + ThreadsPerGroup - 1) / ThreadsPerGroup;
            solver.SetInt("_ParticleCount", Count);
            Positions.SetData(initialPositions);
            velocities.SetData(initialVelocities);
        }

        internal void Step(bool stampActive, float stampHeight, float stampTiltRadians)
        {
            solver.SetInt("_StampActive", stampActive ? 1 : 0);
            solver.SetFloat("_StampHeight", stampHeight);
            solver.SetFloat("_StampTilt", stampTiltRadians);
            solver.Dispatch(predict, particleGroups, 1, 1);

            for (int i = 0; i < Iterations; i++)
            {
                RebuildGrid();
                solver.Dispatch(calculateLambda, particleGroups, 1, 1);
                solver.Dispatch(calculateCorrection, particleGroups, 1, 1);
                solver.Dispatch(applyCorrection, particleGroups, 1, 1);
            }

            RebuildGrid();
            solver.Dispatch(calculateVelocity, particleGroups, 1, 1);
            solver.Dispatch(applyViscosity, particleGroups, 1, 1);
        }

        public void Dispose()
        {
            Positions?.Release();
            predicted?.Release();
            velocities?.Release();
            scratch?.Release();
            lambdas?.Release();
            cellHeads?.Release();
            next?.Release();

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

        private void RebuildGrid()
        {
            solver.Dispatch(clearGrid, gridGroups, 1, 1);
            solver.Dispatch(fillGrid, particleGroups, 1, 1);
        }

        private void CreateInitialState(bool lowAmount = false)
        {
            var positions = new System.Collections.Generic.List<Vector4>();
            var random = new System.Random(165);
            // 仮置きの蝋量: 粒子間隔・物性は共通にし、初期液滴の横幅で量を変える。
            int horizontalRadius = lowAmount ? 4 : 7;
            for (int y = -8; y <= 8; y++)
            {
                for (int z = -horizontalRadius; z <= horizontalRadius; z++)
                {
                    for (int x = -horizontalRadius; x <= horizontalRadius; x++)
                    {
                        if ((x * x + z * z) / (float)(horizontalRadius * horizontalRadius) + y * y / 64f > 1f)
                        {
                            continue;
                        }

                        float dx = ((float)random.NextDouble() - 0.5f) * 0.14f;
                        float dz = ((float)random.NextDouble() - 0.5f) * 0.14f;
                        positions.Add(new Vector4(x * Spacing + dx, 15f + y * Spacing, z * Spacing + dz, 0f));
                    }
                }
            }

            initialPositions = positions.ToArray();
            initialVelocities = new Vector4[Count];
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
