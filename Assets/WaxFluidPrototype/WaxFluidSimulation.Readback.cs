using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // Asynchronous display samples and synchronous verification reads; preserve snapshot/version handling.
    internal sealed partial class WaxFluidSimulation
    {
        private static readonly ProfilerMarker ThermalReadbackWait = new("Wax fluid: sync readback (temperature)");
        private static readonly ProfilerMarker PourReadbackWait = new("Wax fluid: sync readback (poured count)");
        private static readonly ProfilerMarker ColorReadbackWait = new("Wax fluid: sync readback (color totals)");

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
            if (Count > 0)
            {
                using (ThermalReadbackWait.Auto()) ThermalState.GetData(thermalReadback, 0, 0, Count);
            }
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
            using (PourReadbackWait.Auto()) pourCount.GetData(countReadback);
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
                colorReadbackRequest = AsyncGPUReadback.Request(RedUnits, colorReadbackCount * sizeof(int), 0);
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
                using (ColorReadbackWait.Auto()) RedUnits.GetData(colorReadback, 0, 0, Count);
                for (int i = 0; i < Count; i++)
                {
                    sum += colorReadback[i];
                }
            }
            ColorErrorUnits = sum - ExpectedRedUnits;
            return sum;
        }
    }
}
