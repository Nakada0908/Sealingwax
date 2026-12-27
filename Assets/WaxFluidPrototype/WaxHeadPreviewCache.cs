using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal sealed class WaxHeadPreviewCache
    {
        private readonly Dictionary<string, Texture2D> previews = new();

        internal Texture2D Get(WaxHeadDefinition head)
        {
            if (previews.TryGetValue(head.HeadId, out var texture)) return texture;

            byte[] colours = BuildPreview(head);
            const int size = WaxHeadPreviewData.PreviewSize;
            const int stride = size * 3;
            var pixels = new byte[colours.Length];
            for (int row = 0; row < size; row++)
                Buffer.BlockCopy(colours, row * stride, pixels, (size - 1 - row) * stride, stride);

            texture = new Texture2D(size, size, TextureFormat.RGB24, mipChain: false, linear: false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.LoadRawTextureData(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            previews.Add(head.HeadId, texture);
            return texture;
        }

        internal void Clear()
        {
            foreach (var texture in previews.Values) CoreUtils.Destroy(texture);
            previews.Clear();
        }

        internal static byte[] BuildPreview(WaxHeadDefinition head)
        {
            if (!string.IsNullOrEmpty(head.PatternResource))
            {
                byte[] colours = WaxHeadPreviewData.BuildColours(LoadLuminance(head.PatternResource));
                if (colours != null) return colours;
            }
            return WaxHeadPreviewData.BuildSwatch(head.DiameterMm);
        }

        private static byte[] LoadLuminance(string resource)
        {
            Texture2D decoded = null;
            try
            {
                var asset = Resources.Load<TextAsset>("HeadPatterns/" + resource);
                if (asset == null) return null;
                byte[] bytes = asset.bytes;
                if (bytes == null || bytes.Length == 0) return null;

                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: true)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                const int size = WaxHeadPatternData.BakeSize;
                if (!ImageConversion.LoadImage(decoded, bytes) || decoded.width != size || decoded.height != size)
                    return null;

                // WaxHeadPatternLoader と同じく、赤成分をPNGの上から下の順に取り出す。
                Color32[] pixels = decoded.GetPixels32();
                var luminance = new byte[size * size];
                for (int row = 0; row < size; row++)
                {
                    int source = (size - 1 - row) * size;
                    for (int x = 0; x < size; x++)
                        luminance[row * size + x] = pixels[source + x].r;
                }
                return luminance;
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (decoded != null) CoreUtils.Destroy(decoded);
            }
        }
    }
}
