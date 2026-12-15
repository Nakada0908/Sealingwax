using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace Sealingwax.Prototype
{
    internal sealed partial class WaxDensityFieldRenderer
    {
        private sealed partial class DensityPass
        {
            private static readonly int FormedPlaneId = Shader.PropertyToID("_FormedPlane");
            private static readonly int FormedHeightfieldId = Shader.PropertyToID("_FormedHeightfield");
            private static readonly int FormingBalanceId = Shader.PropertyToID("_FormingBalance");
            private static readonly int FormingBalanceOutputId = Shader.PropertyToID("_FormingBalanceOutput");
            private readonly int measureFormingKernel;
            private readonly int balanceFormingKernel;
            private readonly int applyFormingKernel;
            private GraphicsBuffer formingBalance;
            private RTHandle formingHeightfield;
            private WaxFormedStamp measuredStamp;
            internal WaxFormedStamp FormedStamp { get; set; }

            private sealed class FormingData
            {
                internal DensityPass Pass;
                internal WaxFormedStamp Stamp;
                internal BufferHandle Grid, Balance;
                internal TextureHandle Source, Destination, ColorSource, ColorDestination, Heightfield;
                internal bool CaptureShoulder;
                internal float Threshold;
            }

            private void AddFormedStampPass(RenderGraph graph, BufferHandle grid, TextureHandle source,
                TextureHandle destination, TextureHandle colorSource, TextureHandle colorDestination, WaxFormedStamp stamp)
            {
                // Leading 3 elements correspond to FormingColumnOffset in Resources/WaxDensityField.compute.
                formingBalance ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                    3 + VolumeWidth * VolumeDepth, sizeof(float) * 4);
                if (formingHeightfield?.externalTexture != stamp.Heightfield)
                {
                    formingHeightfield?.Release();
                    formingHeightfield = RTHandles.Alloc(stamp.Heightfield);
                }
                var heightfield = graph.ImportTexture(formingHeightfield);
                using var builder = graph.AddComputePass<FormingData>("Wax density: form product stamp", out var data);
                data.Pass = this;
                data.Stamp = stamp;
                data.Grid = grid;
                data.Balance = graph.ImportBuffer(formingBalance);
                data.Source = source;
                data.Heightfield = heightfield;
                data.Destination = destination;
                data.ColorSource = colorSource;
                data.ColorDestination = colorDestination;
                data.Threshold = densityThreshold;
                data.CaptureShoulder = !ReferenceEquals(measuredStamp, stamp);
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(data.Balance, data.CaptureShoulder ? AccessFlags.ReadWrite : AccessFlags.Read);
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(colorSource, AccessFlags.Read);
                builder.UseTexture(heightfield, AccessFlags.Read);
                builder.UseTexture(destination, AccessFlags.WriteAll);
                builder.UseTexture(colorDestination, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (FormingData forming, ComputeGraphContext context) =>
                {
                    var pass = forming.Pass;
                    var cmd = context.cmd;
                    var shader = pass.compute;
                    var gridBuffer = (GraphicsBuffer)forming.Grid;
                    var balance = (GraphicsBuffer)forming.Balance;
                    cmd.SetComputeVectorParam(shader, FormedPlaneId, forming.Stamp.Plane);
                    cmd.SetComputeFloatParam(shader, Id.DensityThreshold, forming.Threshold);

                    if (forming.CaptureShoulder)
                    {
                        int measure = pass.measureFormingKernel;
                        cmd.SetComputeBufferParam(shader, measure, Id.WaxGrid, gridBuffer);
                        cmd.SetComputeBufferParam(shader, measure, FormingBalanceOutputId, balance);
                        cmd.SetComputeTextureParam(shader, measure, Id.BlurInput, forming.Source);
                        cmd.SetComputeTextureParam(shader, measure, FormedHeightfieldId, forming.Heightfield);
                        cmd.DispatchCompute(shader, measure, VolumeWidth / 8, VolumeDepth / 8, 1);

                        int allocate = pass.balanceFormingKernel;
                        cmd.SetComputeBufferParam(shader, allocate, Id.WaxGrid, gridBuffer);
                        cmd.SetComputeBufferParam(shader, allocate, FormingBalanceOutputId, balance);
                        cmd.DispatchCompute(shader, allocate, 1, 1, 1);
                        pass.measuredStamp = forming.Stamp;
                    }

                    int apply = pass.applyFormingKernel;
                    cmd.SetComputeBufferParam(shader, apply, Id.WaxGrid, gridBuffer);
                    cmd.SetComputeBufferParam(shader, apply, FormingBalanceId, balance);
                    cmd.SetComputeTextureParam(shader, apply, Id.BlurInput, forming.Source);
                    cmd.SetComputeTextureParam(shader, apply, Id.ColorBlurInput, forming.ColorSource);
                    cmd.SetComputeTextureParam(shader, apply, FormedHeightfieldId, forming.Heightfield);
                    cmd.SetComputeTextureParam(shader, apply, Id.WaxDensityVolume, forming.Destination);
                    cmd.SetComputeTextureParam(shader, apply, Id.WaxColorVolume, forming.ColorDestination);
                    cmd.DispatchCompute(shader, apply, VolumeWidth / 8, VolumeDepth / 8, 1);
                });
            }

            // Read the saved volume balance (mm³) and connection/shift diagnostics (mm) only on demand.
            internal (float residual, float formed, float shoulder, float connectionResidual, float maxShift)?
                ReadFormingVolumeBalance(WaxFormedStamp stamp)
            {
                if (stamp == null || !ReferenceEquals(measuredStamp, stamp)) return null;
                var values = new Vector4[2];
                formingBalance.GetData(values, 0, 1, values.Length);
                return (values[0].x, values[0].y, values[0].z, values[1].x, values[1].y);
            }

            internal void ReleaseFormingResources()
            {
                formingBalance?.Dispose();
                formingHeightfield?.Release();
            }
        }
    }
}
