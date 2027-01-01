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
            private static readonly int FormedCenterZId = Shader.PropertyToID("_FormedCenterZ");
            private static readonly int FormedFrameWallId = Shader.PropertyToID("_FormedFrameWall");
            private static readonly int FormedOutlineId = Shader.PropertyToID("_FormedOutline");
            private static readonly int FormedTexDiameterId = Shader.PropertyToID("_FormedTexDiameter");
            private static readonly int FormedBlendId = Shader.PropertyToID("_FormedBlend");
            private static readonly int FormedHeightfieldId = Shader.PropertyToID("_FormedHeightfield");
            private static readonly int FormedLocalFillId = Shader.PropertyToID("_FormedLocalFill");
            private static readonly int FormingBalanceId = Shader.PropertyToID("_FormingBalance");
            private static readonly int FormingBalanceOutputId = Shader.PropertyToID("_FormingBalanceOutput");
            private readonly int measureFormingKernel;
            private readonly int balanceFormingKernel;
            private readonly int applyFormingKernel;
            private GraphicsBuffer formingBalance;
            private RTHandle formingHeightfield;
            private RTHandle formingLocalFill;
            private WaxFormedStamp measuredStamp;
            internal WaxFormedStamp FormedStamp { get; set; }
            internal WaxHeadOutline ActiveOutline { get; set; } = WaxHeadOutline.DefaultCircle;
            internal float ActiveTexDiameter { get; set; } = WaxStampHeightfield.Diameter;
            internal float FormedStampBlend { get; set; }

            private sealed class FormingData
            {
                internal DensityPass Pass;
                internal WaxFormedStamp Stamp;
                internal BufferHandle Grid, Balance;
                internal TextureHandle Source, Destination, ColorSource, ColorDestination, Heightfield, LocalFill;
                internal bool CaptureShoulder;
                internal float Threshold;
                internal float Blend;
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
                if (formingLocalFill?.externalTexture != stamp.LocalFill)
                {
                    formingLocalFill?.Release();
                    formingLocalFill = RTHandles.Alloc(stamp.LocalFill);
                }
                var heightfield = graph.ImportTexture(formingHeightfield);
                var localFill = graph.ImportTexture(formingLocalFill);
                using var builder = graph.AddComputePass<FormingData>("Wax density: form product stamp", out var data);
                data.Pass = this;
                data.Stamp = stamp;
                data.Grid = grid;
                data.Balance = graph.ImportBuffer(formingBalance);
                data.Source = source;
                data.Heightfield = heightfield;
                data.LocalFill = localFill;
                data.Destination = destination;
                data.ColorSource = colorSource;
                data.ColorDestination = colorDestination;
                data.Threshold = densityThreshold;
                data.Blend = FormedStampBlend;
                data.CaptureShoulder = !ReferenceEquals(measuredStamp, stamp);
                builder.UseBuffer(grid, AccessFlags.Read);
                builder.UseBuffer(data.Balance, data.CaptureShoulder ? AccessFlags.ReadWrite : AccessFlags.Read);
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(colorSource, AccessFlags.Read);
                builder.UseTexture(heightfield, AccessFlags.Read);
                builder.UseTexture(localFill, AccessFlags.Read);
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
                    cmd.SetComputeFloatParam(shader, FormedCenterZId, forming.Stamp.CenterZ);
                    cmd.SetComputeVectorParam(shader, FormedFrameWallId, forming.Stamp.FrameWall);
                    cmd.SetComputeVectorArrayParam(shader, FormedOutlineId, forming.Stamp.Outline.Packed);
                    cmd.SetComputeFloatParam(shader, FormedTexDiameterId, forming.Stamp.FormingDiameter);
                    cmd.SetComputeFloatParam(shader, Id.DensityThreshold, forming.Threshold);

                    if (forming.CaptureShoulder)
                    {
                        // Measure and allocate the shoulder at full blend (1.0) once per stamp so
                        // volume balance readouts and shoulder capacities are independent of fade-in.
                        cmd.SetComputeFloatParam(shader, FormedBlendId, 1f);
                        int measure = pass.measureFormingKernel;
                        cmd.SetComputeBufferParam(shader, measure, Id.WaxGrid, gridBuffer);
                        cmd.SetComputeBufferParam(shader, measure, FormingBalanceOutputId, balance);
                        cmd.SetComputeTextureParam(shader, measure, Id.BlurInput, forming.Source);
                        cmd.SetComputeTextureParam(shader, measure, FormedHeightfieldId, forming.Heightfield);
                        cmd.SetComputeTextureParam(shader, measure, FormedLocalFillId, forming.LocalFill);
                        cmd.DispatchCompute(shader, measure, VolumeWidth / 8, VolumeDepth / 8, 1);

                        int allocate = pass.balanceFormingKernel;
                        cmd.SetComputeBufferParam(shader, allocate, Id.WaxGrid, gridBuffer);
                        cmd.SetComputeBufferParam(shader, allocate, FormingBalanceOutputId, balance);
                        cmd.DispatchCompute(shader, allocate, 1, 1, 1);
                        pass.measuredStamp = forming.Stamp;
                    }

                    cmd.SetComputeFloatParam(shader, FormedBlendId, forming.Blend);
                    int apply = pass.applyFormingKernel;
                    cmd.SetComputeBufferParam(shader, apply, Id.WaxGrid, gridBuffer);
                    cmd.SetComputeBufferParam(shader, apply, FormingBalanceId, balance);
                    cmd.SetComputeTextureParam(shader, apply, Id.BlurInput, forming.Source);
                    cmd.SetComputeTextureParam(shader, apply, Id.ColorBlurInput, forming.ColorSource);
                    cmd.SetComputeTextureParam(shader, apply, FormedHeightfieldId, forming.Heightfield);
                    cmd.SetComputeTextureParam(shader, apply, FormedLocalFillId, forming.LocalFill);
                    cmd.SetComputeTextureParam(shader, apply, Id.WaxDensityVolume, forming.Destination);
                    cmd.SetComputeTextureParam(shader, apply, Id.WaxColorVolume, forming.ColorDestination);
                    cmd.DispatchCompute(shader, apply, VolumeWidth / 8, VolumeDepth / 8, 1);
                });
            }

            // Read the saved volume balance (mm³) and connection/shift diagnostics (mm) only on demand.
            internal (float residual, float formed, float shoulder, float connectionResidual, float maxShift,
                float connection, float redistribution)?
                ReadFormingVolumeBalance(WaxFormedStamp stamp, bool includeComponents)
            {
                if (stamp == null || !ReferenceEquals(measuredStamp, stamp)) return null;
                var values = new Vector4[3];
                formingBalance.GetData(values, 0, 0, values.Length);
                if (!includeComponents)
                    return (values[1].x, values[1].y, values[1].z, values[2].x, values[2].y, 0f, 0f);
                int columns = Mathf.RoundToInt(values[0].w) * Mathf.RoundToInt(values[1].w);
                var shifts = new Vector4[columns];
                formingBalance.GetData(shifts, 0, 3, columns);
                double connection = 0d, redistribution = 0d;
                foreach (Vector4 shift in shifts)
                {
                    connection += shift.y;
                    redistribution += shift.x - shift.y;
                }
                double area = values[0].z * values[0].z;
                return (values[1].x, values[1].y, values[1].z, values[2].x, values[2].y,
                    (float)(connection * area), (float)(redistribution * area));
            }

            internal void ReleaseFormingResources()
            {
                formingBalance?.Dispose();
                formingHeightfield?.Release();
                formingLocalFill?.Release();
            }
        }
    }
}
