using System;
using System.IO;
using System.IO.Compression;
using Newtonsoft.Json;
using CompressionLevel = System.IO.Compression.CompressionLevel;

namespace Sealingwax.Prototype
{
    // 完成品が所有する塗りデータ。ワールド座標を一切持たず、完成品ローカル50mm枠の512×512テクスチャ・
    // 塗布可否/溝ラベルマスク・ローカル高さマップだけを圧縮保持する。
    [JsonObject(MemberSerialization.Fields)]
    internal sealed class WaxPiecePaintData
    {
        private const int LayerPixelByteLength = WaxFreehandPenLayer.Resolution * WaxFreehandPenLayer.Resolution * 4;
        private const int PaintMaskByteLength = WaxFreehandPenLayer.Resolution * WaxFreehandPenLayer.Resolution * 4;
        private const int LocalHeightsByteLength = WaxFreehandSurfacePicker.GridSize * WaxFreehandSurfacePicker.GridSize * 4;

        [JsonProperty(Required = Required.Default)] internal string LayerPixelsDeflateBase64;
        [JsonProperty(Required = Required.Default)] internal string PaintMaskDeflateBase64;
        [JsonProperty(Required = Required.Default)] internal string LocalHeightsDeflateBase64;
        [JsonProperty(Required = Required.Default)] internal float FallbackHeightMm;
        [JsonProperty(Required = Required.Default)] internal bool HasStrokes;

        internal bool HasPaintSurface =>
            !string.IsNullOrEmpty(PaintMaskDeflateBase64) && !string.IsNullOrEmpty(LocalHeightsDeflateBase64);

        internal static WaxPiecePaintData CreateUnpainted(WaxFreehandSurfacePicker picker)
        {
            if (picker == null || !picker.IsValid) return null;
            float[] heights = picker.CopyHeights();
            int[] mask = picker.CopyPaintMask();
            if (heights == null || mask == null) return null;
            return new WaxPiecePaintData
            {
                LayerPixelsDeflateBase64 = null,
                PaintMaskDeflateBase64 = CompressIntArray(mask),
                LocalHeightsDeflateBase64 = CompressFloatArray(heights),
                FallbackHeightMm = picker.FallbackHeight,
                HasStrokes = false,
            };
        }

        internal void ApplyPenLayer(WaxFreehandPenLayer penLayer)
        {
            if (penLayer == null || !penLayer.HasStrokes)
            {
                ClearPaint();
                return;
            }
            byte[] raw = penLayer.CopyRawPixels();
            if (raw == null || raw.Length == 0)
            {
                ClearPaint();
                return;
            }
            LayerPixelsDeflateBase64 = CompressBytes(raw);
            HasStrokes = true;
        }

        internal void ClearPaint()
        {
            LayerPixelsDeflateBase64 = null;
            HasStrokes = false;
        }

        internal void RestorePenLayer(WaxFreehandPenLayer target)
        {
            if (target == null) return;
            target.SetOrigin(UnityEngine.Vector2.zero);
            if (!HasStrokes || string.IsNullOrEmpty(LayerPixelsDeflateBase64))
            {
                target.Clear();
                return;
            }
            byte[] raw = RestoreLayerPixels();
            target.LoadRawPixels(raw);
        }

        internal bool TryRestoreSurfacePicker(WaxFreehandSurfacePicker target)
        {
            if (target == null || !HasPaintSurface) return false;
            float[] heights = RestoreLocalHeights();
            int[] mask = RestorePaintMask();
            target.LoadLocalData(heights, mask, FallbackHeightMm);
            return true;
        }

        internal byte[] RestoreLayerPixels()
        {
            if (!HasStrokes || string.IsNullOrEmpty(LayerPixelsDeflateBase64)) return null;
            return DecompressBytes(LayerPixelsDeflateBase64, LayerPixelByteLength);
        }

        internal float[] RestoreLocalHeights()
        {
            if (string.IsNullOrEmpty(LocalHeightsDeflateBase64)) return null;
            byte[] bytes = DecompressBytes(LocalHeightsDeflateBase64, LocalHeightsByteLength);
            var heights = new float[WaxFreehandSurfacePicker.GridSize * WaxFreehandSurfacePicker.GridSize];
            for (int i = 0; i < heights.Length; i++)
            {
                int offset = i * 4;
                int bits = bytes[offset]
                    | (bytes[offset + 1] << 8)
                    | (bytes[offset + 2] << 16)
                    | (bytes[offset + 3] << 24);
                heights[i] = BitConverter.Int32BitsToSingle(bits);
            }
            return heights;
        }

        internal int[] RestorePaintMask()
        {
            if (string.IsNullOrEmpty(PaintMaskDeflateBase64)) return null;
            byte[] bytes = DecompressBytes(PaintMaskDeflateBase64, PaintMaskByteLength);
            var mask = new int[WaxFreehandPenLayer.Resolution * WaxFreehandPenLayer.Resolution];
            for (int i = 0; i < mask.Length; i++)
            {
                int offset = i * 4;
                mask[i] = bytes[offset]
                    | (bytes[offset + 1] << 8)
                    | (bytes[offset + 2] << 16)
                    | (bytes[offset + 3] << 24);
            }
            return mask;
        }

        private static string CompressIntArray(int[] values)
        {
            var bytes = new byte[values.Length * 4];
            for (int i = 0; i < values.Length; i++)
            {
                int v = values[i];
                int offset = i * 4;
                bytes[offset] = (byte)v;
                bytes[offset + 1] = (byte)(v >> 8);
                bytes[offset + 2] = (byte)(v >> 16);
                bytes[offset + 3] = (byte)(v >> 24);
            }
            return CompressBytes(bytes);
        }

        private static string CompressFloatArray(float[] values)
        {
            var bytes = new byte[values.Length * 4];
            for (int i = 0; i < values.Length; i++)
            {
                int bits = BitConverter.SingleToInt32Bits(values[i]);
                int offset = i * 4;
                bytes[offset] = (byte)bits;
                bytes[offset + 1] = (byte)(bits >> 8);
                bytes[offset + 2] = (byte)(bits >> 16);
                bytes[offset + 3] = (byte)(bits >> 24);
            }
            return CompressBytes(bytes);
        }

        private static string CompressBytes(byte[] raw)
        {
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
            {
                deflate.Write(raw, 0, raw.Length);
            }
            return Convert.ToBase64String(output.ToArray());
        }

        private static byte[] DecompressBytes(string base64, int expectedLength)
        {
            byte[] compressed = Convert.FromBase64String(base64);
            var output = new byte[expectedLength];
            using var input = new MemoryStream(compressed);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            int totalRead = 0;
            while (totalRead < expectedLength)
            {
                int read = deflate.Read(output, totalRead, expectedLength - totalRead);
                if (read <= 0)
                    throw new FormatException($"圧縮データの展開長が不足しています: {totalRead} (expected {expectedLength})");
                totalRead += read;
            }
            if (deflate.ReadByte() != -1)
                throw new FormatException($"圧縮データの展開長が超過しています (expected {expectedLength})");
            return output;
        }
    }
}
