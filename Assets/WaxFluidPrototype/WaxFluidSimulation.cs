using System;
using UnityEngine;
using UnityEngine.Rendering;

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
        // 仮: 離型時の液体の付着層は1粒子間隔、引きずる行程は溝の深さまで (1.12 / 2 mm)。
        internal const float HeadAdhesionRange = Spacing;
        internal const float HeadAdhesionTravel = GrooveDepth;
        // 仮置き: 03-1 の浅いスプーン。内面 y = 底 + 曲率 * (x² + z²)、単位 mm。
        internal const float SpoonRadius = 18f;
        internal const float SpoonBaseHeight = 3f;
        internal const float SpoonCurvature = 0.025f;
        // 仮: 棒の影響半径・長さ (mm)、液体を引きずる強さ (/秒)、計測更新間隔 (秒)。
        internal const float StirrerRadius = 3.5f;
        internal const float StirrerLength = 12f;
        private const float StirrerDrag = 80f;
        private const float PourReadbackInterval = 0.2f;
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
        private ComputeBuffer pourCount;
        private ComputeBuffer colorDelta;
        private ComputeBuffer colorWeights;
        // Separate thermal buffers never participate in particle counts or integer color exchange.
        private ComputeBuffer viscosity;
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
        private int[] colorReadback;
        private AsyncGPUReadbackRequest colorReadbackRequest;
        private bool colorReadbackPending;
        private int colorReadbackVersion;
        private int colorReadbackCount;
        private long colorReadbackExpected;
        private float nextColorReadbackTime;
        private readonly int[] countReadback = new int[1];
        private Vector4[] zeroVelocities;
        private Vector4[] pouredInitialPositions;
        private Vector4[] pouredInitialVelocities;
        private int[] pouredInitialColors;
        private AsyncGPUReadbackRequest pourReadback;
        private bool pourReadbackPending;
        private int stateVersion;
        private int pourReadbackVersion;
        private float nextPourReadbackTime;
        private Vector4[] initialPositions;
        private Vector4[] initialVelocities;
        private bool spoonActive;
        private bool previousStampActive;
        private bool wasReleasing;
        private float previousStampHeight;
        private float headReleaseTravel;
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
        private int moveSpoon;
        private int prepareColorExchange;
        private int exchangeColors;
        private int applyColorExchange;

        internal ComputeBuffer Positions { get; private set; }
        internal ComputeBuffer RedUnits { get; private set; }
        // x = 温度 (℃)、y = 注いだ印、z = 固化 (0/1)、w = 予約。表示は同一バッファを非同期計測。
        internal ComputeBuffer ThermalState { get; private set; }
        internal ComputeBuffer Viscosities => viscosity;
        internal WaxKind Kind { get; private set; } = WaxKind.Runny;
        internal WaxBaseKind BaseKind { get; private set; } = WaxBaseKind.Marble;
        internal float Temperature { get; private set; } = WaxThermalModel.InitialWaxTemperature;
        internal float AverageViscosity { get; private set; }
        internal float PouredTemperature { get; private set; }
        internal int ThermalPouredCount { get; private set; }
        internal int SolidCount { get; private set; }
        internal float SolidFraction => Count > 0 ? SolidCount / (float)Count : 0f;
        // 仮の保守的な離型目安は固化100%。05-2 の固定位置・色をそのまま保持できる。
        internal bool CanReleaseHead => Count > 0 && SolidCount == Count;
        internal int ReheatSide { get; private set; }
        internal bool IsSolidificationTrial { get; private set; }
        internal long ExpectedRedUnits { get; private set; }
        // Difference between the sampled GPU sum and the input sum at the same instant.
        internal long ColorErrorUnits { get; private set; }
        // Only the active prefix is simulated and rendered. Capacity never changes after Initialize.
        internal int Count { get; private set; }
        internal int Capacity { get; private set; }
        internal float GrooveWidth { get; private set; } = DefaultGrooveWidth;
        internal int PouredCount { get; private set; }
        internal bool HasPouredInitialState => pouredInitialPositions != null;
        internal Matrix4x4 SpoonToWorld { get; private set; } = Matrix4x4.identity;
        internal Quaternion SpoonRotation { get; private set; } = Quaternion.identity;

        internal void SetGrooveWidth(float width)
        {
            GrooveWidth = width;
            solver.SetFloat("_GrooveWidth", GrooveWidth);
        }

        internal void Initialize(ComputeShader source)
        {
            solver = UnityEngine.Object.Instantiate(source);
            CreateInitialState();
            Capacity = initialPositions.Length;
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
            Reset();
        }

        internal void Reset(bool lowAmount = false, bool usePresetAmount = false)
        {
            SetReheating(0);
            if (usePresetAmount)
            {
                IsSolidificationTrial = false;
                pouredInitialPositions = null;
                pouredInitialVelocities = null;
                pouredInitialColors = null;
                pouredInitialThermalState = null;
            }
            spoonActive = false;
            solver.SetInt("_SpoonActive", 0);
            solver.SetInt("_StirrerActive", 0);
            ResetPourCount();
            if (HasPouredInitialState)
            {
                SetActiveCount(pouredInitialPositions.Length);
                Positions.SetData(pouredInitialPositions);
                velocities.SetData(pouredInitialVelocities);
                SetInitialColors(pouredInitialColors);
                ThermalState.SetData(pouredInitialThermalState);
                Array.Copy(pouredInitialThermalState, thermalReadback, Count);
            }
            else
            {
                CreateInitialState(lowAmount);
                SetActiveCount(initialPositions.Length);
                Positions.SetData(initialPositions);
                velocities.SetData(initialVelocities);
                var colors = new int[Count];
                for (int i = 0; i < Count; i++)
                {
                    colors[i] = initialPositions[i].x < 0f ? WaxParticleColor.Units : 0;
                }
                SetInitialColors(colors);
                SetInitialTemperature(WaxThermalModel.InitialWaxTemperature);
            }
            SummarizeThermalState(Count);
            nextThermalReadbackTime = 0f;
        }

        internal void ResetMelting()
        {
            if (WaxBeadMelting.MaximumParticles > Capacity)
            {
                throw new InvalidOperationException("The melting batch exceeds the fixed fluid capacity.");
            }
            SetReheating(0);
            IsSolidificationTrial = false;
            spoonActive = true;
            solver.SetInt("_SpoonActive", 1);
            solver.SetInt("_StirrerActive", 0);
            pouredInitialPositions = null;
            pouredInitialVelocities = null;
            pouredInitialColors = null;
            pouredInitialThermalState = null;
            SetActiveCount(0);
            ExpectedRedUnits = 0;
            ColorErrorUnits = 0;
            nextColorReadbackTime = 0f;
            ResetPourCount();
            SetSpoonPose(0f, 0f);
            SetSpoonTemperature(WaxThermalModel.AmbientTemperature);
            SummarizeThermalState(0);
            nextThermalReadbackTime = 0f;
        }

        internal void SetWaxKind(WaxKind kind)
        {
            Kind = kind;
            solver.SetFloat("_ReferenceViscosity", WaxThermalModel.ReferenceViscosity(kind));
            // Recompute from the last sample as well when switching while paused.
            SummarizeThermalState(thermalSummaryCount);
        }

        internal void SetBaseKind(WaxBaseKind kind)
        {
            BaseKind = kind;
            solver.SetFloat("_BaseExchange", WaxThermalModel.BaseExchange(kind));
        }

        internal void SetSpoonTemperature(float temperature) => solver.SetFloat("_SpoonTemperature", temperature);

        internal void SetReheating(int side)
        {
            ReheatSide = Math.Sign(side);
            solver.SetInt("_ReheatSide", ReheatSide);
        }

        // 05-2 の単色試験。仮の4層円盤、1.5g。初期状態として保存し R で同じ配置に戻す。
        internal void ResetSolidificationTrial()
        {
            const int layers = 4;
            int perLayer = WaxBeadMelting.MaximumParticles / layers;
            var candidates = new System.Collections.Generic.List<Vector3>();
            for (int z = -12; z <= 12; z++)
            for (int x = -12; x <= 12; x++) candidates.Add(new Vector3(x, 0f, z));
            candidates.Sort((a, b) =>
            {
                int radius = a.sqrMagnitude.CompareTo(b.sqrMagnitude);
                int z = a.z.CompareTo(b.z);
                return radius != 0 ? radius : z != 0 ? z : a.x.CompareTo(b.x);
            });
            int count = WaxBeadMelting.MaximumParticles;
            pouredInitialPositions = new Vector4[count];
            pouredInitialVelocities = new Vector4[count];
            pouredInitialColors = new int[count];
            pouredInitialThermalState = new Vector4[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 point = candidates[i % perLayer] * Spacing;
                pouredInitialPositions[i] = new Vector4(point.x, ParticleRadius + i / perLayer * Spacing, point.z, 1f);
                pouredInitialColors[i] = WaxParticleColor.Units;
                pouredInitialThermalState[i] = new Vector4(WaxThermalModel.AmbientTemperature, 1f, 1f, 0f);
            }
            IsSolidificationTrial = true;
            Reset();
        }

        private void SetInitialTemperature(float temperature)
        {
            for (int i = 0; i < Count; i++)
            {
                thermalReadback[i] = new Vector4(temperature, 1f, temperature <= WaxThermalModel.SolidificationTemperature ? 1f : 0f, 0f);
            }
            ThermalState.SetData(thermalReadback, 0, 0, Count);
        }

        // Like color totals, sample the active prefix without synchronizing the running GPU each frame.
        internal void UpdateThermalSummary()
        {
            if (thermalReadbackPending)
            {
                if (!thermalReadbackRequest.done) return;
                if (thermalReadbackVersion == stateVersion)
                {
                    if (thermalReadbackRequest.hasError)
                    {
                        ReadThermalSummary();
                    }
                    else
                    {
                        thermalReadbackRequest.GetData<Vector4>().CopyTo(thermalReadback);
                        SummarizeThermalState(thermalReadbackCount);
                    }
                }
                thermalReadbackPending = false;
            }
            // 仮の表示更新間隔 (秒)。リセット前の要求は stateVersion で破棄する。
            if (Count == 0 || Time.unscaledTime < nextThermalReadbackTime) return;
            nextThermalReadbackTime = Time.unscaledTime + 0.2f;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                thermalReadbackCount = Count;
                thermalReadbackVersion = stateVersion;
                thermalReadbackRequest = AsyncGPUReadback.Request(ThermalState);
                thermalReadbackPending = true;
            }
            else
            {
                ReadThermalSummary();
            }
        }

        internal void ReadThermalSummary()
        {
            if (Count > 0) ThermalState.GetData(thermalReadback, 0, 0, Count);
            SummarizeThermalState(Count);
        }

        private void SummarizeThermalState(int count)
        {
            thermalSummaryCount = count;
            double temperature = 0;
            double coefficient = 0;
            double poured = 0;
            ThermalPouredCount = 0;
            SolidCount = 0;
            for (int i = 0; i < count; i++)
            {
                temperature += thermalReadback[i].x;
                coefficient += WaxThermalModel.ViscosityAt(thermalReadback[i].x, Kind);
                if (thermalReadback[i].z > 0.5f) SolidCount++;
                if (thermalReadback[i].y >= 0.5f)
                {
                    poured += thermalReadback[i].x;
                    ThermalPouredCount++;
                }
            }
            Temperature = count > 0 ? (float)(temperature / count) : WaxThermalModel.AmbientTemperature;
            AverageViscosity = count > 0 ? (float)(coefficient / count) : 0f;
            PouredTemperature = ThermalPouredCount > 0 ? (float)(poured / ThermalPouredCount) : WaxThermalModel.AmbientTemperature;
        }

        internal void SetSpoonPose(float tiltDegrees, float offset)
        {
            Matrix4x4 previous = SpoonToWorld;
            SpoonRotation = Quaternion.Euler(0f, 0f, tiltDegrees);
            // 仮: 傾けると持ち上げて横へ寄せ、低い縁を床より上・スタンプ付近に保つ。
            float lift = SpoonRadius * Mathf.Sin(tiltDegrees * Mathf.Deg2Rad);
            Vector3 pivot = new(offset + lift, SpoonBaseHeight + lift, 0f);
            SpoonToWorld = Matrix4x4.TRS(pivot, SpoonRotation, Vector3.one)
                * Matrix4x4.Translate(Vector3.down * SpoonBaseHeight);
            solver.SetMatrix("_SpoonToWorld", SpoonToWorld);
            solver.SetMatrix("_WorldToSpoon", SpoonToWorld.inverse);
            solver.SetInt("_PourEnabled", tiltDegrees > 0f ? 1 : 0);
            if (spoonActive && Count > 0)
            {
                // 固化部も含め、スプーン内の蝋だけを剛体移動。注いだ蝋は世界座標に残す。
                solver.SetMatrix("_SpoonMotion", SpoonToWorld * previous.inverse);
                solver.Dispatch(moveSpoon, particleGroups, 1, 1);
            }
            solver.SetInt("_StirrerActive", 0); // Refreshed with the rod's new pose before the next step.
        }

        internal void SetStirrer(bool active, Vector3 localPosition, Vector3 localVelocity)
        {
            solver.SetInt("_StirrerActive", active && spoonActive ? 1 : 0);
            solver.SetVector("_StirrerPosition", SpoonToWorld.MultiplyPoint3x4(localPosition));
            solver.SetVector("_StirrerVelocity", SpoonToWorld.MultiplyVector(localVelocity));
            solver.SetVector("_StirrerAxis", SpoonRotation * Vector3.up);
        }

        // Poll a single GPU counter without stalling the running trial. The displayed split can lag briefly;
        // both portions always use the same count, so their sum remains exactly the active liquid mass.
        internal void UpdatePouredCount()
        {
            if (pourReadbackPending)
            {
                if (!pourReadback.done)
                {
                    return;
                }
                if (pourReadbackVersion == stateVersion)
                {
                    if (pourReadback.hasError)
                    {
                        ReadPouredCount();
                    }
                    else
                    {
                        PouredCount = Mathf.Clamp(Mathf.Max(PouredCount, pourReadback.GetData<int>()[0]), 0, Count);
                    }
                }
                pourReadbackPending = false;
            }
            if (!spoonActive || Time.unscaledTime < nextPourReadbackTime)
            {
                return;
            }
            nextPourReadbackTime = Time.unscaledTime + PourReadbackInterval;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                pourReadback = AsyncGPUReadback.Request(pourCount);
                pourReadbackVersion = stateVersion;
                pourReadbackPending = true;
            }
            else
            {
                ReadPouredCount();
            }
        }

        internal int ReadPouredCount()
        {
            pourCount.GetData(countReadback);
            PouredCount = countReadback[0];
            return PouredCount;
        }

        internal void UpdateColorTotals()
        {
            if (colorReadbackPending)
            {
                if (!colorReadbackRequest.done)
                {
                    return;
                }
                if (colorReadbackVersion == stateVersion)
                {
                    if (colorReadbackRequest.hasError)
                    {
                        ReadColorTotals();
                    }
                    else
                    {
                        var colors = colorReadbackRequest.GetData<int>();
                        long sum = 0;
                        for (int i = 0; i < colorReadbackCount; i++)
                        {
                            sum += colors[i];
                        }
                        ColorErrorUnits = sum - colorReadbackExpected;
                    }
                }
                colorReadbackPending = false;
            }
            if (Count == 0 || Time.unscaledTime < nextColorReadbackTime)
            {
                return;
            }
            // 仮: 色の総量の計測間隔 (秒)。非同期の結果と同時点の投入量を比較する。
            nextColorReadbackTime = Time.unscaledTime + 0.2f;
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                colorReadbackCount = Count;
                colorReadbackExpected = ExpectedRedUnits;
                colorReadbackVersion = stateVersion;
                colorReadbackRequest = AsyncGPUReadback.Request(RedUnits);
                colorReadbackPending = true;
            }
            else
            {
                ReadColorTotals();
            }
        }

        internal long ReadColorTotals()
        {
            long sum = 0;
            if (Count > 0)
            {
                RedUnits.GetData(colorReadback, 0, 0, Count);
                for (int i = 0; i < Count; i++)
                {
                    sum += colorReadback[i];
                }
            }
            ColorErrorUnits = sum - ExpectedRedUnits;
            return sum;
        }

        private void SetInitialColors(int[] colors)
        {
            RedUnits.SetData(colors);
            ExpectedRedUnits = 0;
            foreach (int color in colors)
            {
                ExpectedRedUnits += color;
            }
            ColorErrorUnits = 0;
            nextColorReadbackTime = 0f;
        }

        internal bool CapturePouredWax()
        {
            if (!spoonActive || Count == 0)
            {
                return false;
            }
            // A one-time readback on mode change preserves the actual pool, including falling droplets.
            var positions = new Vector4[Count];
            var speeds = new Vector4[Count];
            var colors = new int[Count];
            var thermal = new Vector4[Count];
            Positions.GetData(positions, 0, 0, Count);
            velocities.GetData(speeds, 0, 0, Count);
            RedUnits.GetData(colors, 0, 0, Count);
            ThermalState.GetData(thermal, 0, 0, Count);
            int poured = 0;
            for (int i = 0; i < Count; i++)
            {
                if (positions[i].w < 0.5f)
                {
                    continue;
                }
                positions[poured] = positions[i];
                speeds[poured] = speeds[i];
                colors[poured] = colors[i];
                thermal[poured++] = thermal[i];
            }
            if (poured == 0)
            {
                return false;
            }
            Array.Resize(ref positions, poured);
            Array.Resize(ref speeds, poured);
            Array.Resize(ref colors, poured);
            Array.Resize(ref thermal, poured);
            pouredInitialPositions = positions;
            pouredInitialVelocities = speeds;
            pouredInitialColors = colors;
            pouredInitialThermalState = thermal;
            IsSolidificationTrial = false;
            return true;
        }

        private void ResetPourCount()
        {
            stateVersion++;
            previousStampActive = false;
            wasReleasing = false;
            headReleaseTravel = 0f;
            PouredCount = 0;
            countReadback[0] = 0;
            pourCount.SetData(countReadback);
            nextPourReadbackTime = 0f;
        }

        internal bool TryAppendParticles(Vector4[] positions, int count, int[] colors = null,
            float temperature = WaxThermalModel.InitialWaxTemperature)
        {
            if (!spoonActive || count <= 0 || count > positions.Length || Count + count > Capacity
                || count > zeroVelocities.Length || float.IsNaN(temperature) || float.IsInfinity(temperature))
            {
                return false;
            }
            if (colors != null && count > colors.Length)
            {
                return false;
            }
            for (int i = 0; i < count; i++)
            {
                int color = colors != null ? colors[i] : (positions[i].x < 0f ? WaxParticleColor.Units : 0);
                if (color < 0 || color > WaxParticleColor.Units)
                {
                    return false;
                }
                colorReadback[i] = color;
                thermalEmission[i] = new Vector4(temperature, positions[i].w,
                    temperature <= WaxThermalModel.SolidificationTemperature ? 1f : 0f, 0f);
            }

            // Write only the new tail: moving liquid is never read back or overwritten.
            Positions.SetData(positions, 0, Count, count);
            velocities.SetData(zeroVelocities, 0, Count, count);
            RedUnits.SetData(colorReadback, 0, Count, count);
            ThermalState.SetData(thermalEmission, 0, Count, count);
            for (int i = 0; i < count; i++)
            {
                ExpectedRedUnits += colorReadback[i];
            }
            SetActiveCount(Count + count);
            return true;
        }

        private void SetActiveCount(int count)
        {
            Count = count;
            particleGroups = (count + ThreadsPerGroup - 1) / ThreadsPerGroup;
            solver.SetInt("_ParticleCount", count);
        }

        internal void Step(bool stampActive, float stampHeight, float stampTiltRadians, float stampOffset = 0f,
            bool releasing = false)
        {
            bool active = stampActive && !spoonActive;
            float lift = active && previousStampActive && releasing
                ? Mathf.Max(0f, stampHeight - previousStampHeight) : 0f;
            if (!releasing || !wasReleasing) headReleaseTravel = 0f;
            float adhesionLift = Mathf.Min(lift, Mathf.Max(0f, HeadAdhesionTravel - headReleaseTravel));
            headReleaseTravel += lift;
            previousStampHeight = stampHeight;
            previousStampActive = active;
            wasReleasing = releasing;
            if (Count == 0)
            {
                return; // A zero-group dispatch is invalid on some graphics APIs.
            }
            solver.SetInt("_StampActive", active ? 1 : 0);
            solver.SetFloat("_StampHeight", stampHeight);
            solver.SetFloat("_StampTilt", stampTiltRadians);
            solver.SetFloat("_StampOffset", stampOffset);
            solver.SetFloat("_HeadLift", lift);
            solver.SetFloat("_HeadAdhesionLift", adhesionLift);
            solver.Dispatch(updateTemperature, particleGroups, 1, 1);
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
            solver.Dispatch(prepareColorExchange, particleGroups, 1, 1);
            solver.Dispatch(exchangeColors, particleGroups, 1, 1);
            solver.Dispatch(applyColorExchange, particleGroups, 1, 1);
        }

        public void Dispose()
        {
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
            initialVelocities = new Vector4[initialPositions.Length];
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
