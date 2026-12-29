using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal sealed class WaxHeadPreviewCache
    {
        private readonly Dictionary<string, Texture2D> previews = new();

        internal bool ContainsCached(string headId)
            => !string.IsNullOrEmpty(headId) && previews.TryGetValue(headId, out var tex) && tex != null;

        internal Texture2D Get(WaxHeadDefinition head)
        {
            string key = head?.HeadId ?? "__fallback__";
            if (previews.TryGetValue(key, out var cached) && cached != null) return cached;

            byte[] colours = BuildIconOrFallback(head, out _);
            const int size = WaxHeadPreviewData.PreviewSize;
            const int stride = size * 4;
            var rowBuffer = new byte[stride];
            for (int row = 0; row < size / 2; row++)
            {
                int topOffset = row * stride;
                int bottomOffset = (size - 1 - row) * stride;
                Buffer.BlockCopy(colours, topOffset, rowBuffer, 0, stride);
                Buffer.BlockCopy(colours, bottomOffset, colours, topOffset, stride);
                Buffer.BlockCopy(rowBuffer, 0, colours, bottomOffset, stride);
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
            };
            texture.LoadRawTextureData(colours);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            previews[key] = texture;
            return texture;
        }

        internal void Clear()
        {
            foreach (var texture in previews.Values) CoreUtils.Destroy(texture);
            previews.Clear();
        }

        internal static byte[] BuildIconRgba(WaxHeadDefinition head)
        {
            if (head == null) return null;
            byte[] luminance = null;
            if (!string.IsNullOrEmpty(head.PatternResource))
            {
                luminance = WaxHeadPatternLoader.LoadLuminance(head.PatternResource);
                if (luminance == null) return null;
            }
            return WaxHeadPreviewData.BuildIconRgba(head, luminance);
        }

        internal static byte[] BuildIconOrFallback(WaxHeadDefinition head, out bool usedFallback)
        {
            const int expected = WaxHeadPreviewData.PreviewSize * WaxHeadPreviewData.PreviewSize * 4;
            try
            {
                byte[] rgba = BuildIconRgba(head);
                if (rgba != null && rgba.Length == expected)
                {
                    usedFallback = false;
                    return rgba;
                }
            }
            catch (Exception)
            {
            }

            usedFallback = true;
            byte[] legacy = head != null ? BuildPreview(head) : WaxHeadPreviewData.BuildSwatch(25f);
            return WaxHeadPreviewData.ConvertRgbToRgba(legacy);
        }

        internal static byte[] BuildPreview(WaxHeadDefinition head)
        {
            if (!string.IsNullOrEmpty(head.PatternResource))
            {
                byte[] colours = WaxHeadPreviewData.BuildColours(WaxHeadPatternLoader.LoadLuminance(head.PatternResource));
                if (colours != null) return colours;
            }
            if (head.Outline != null && !head.Outline.IsCircle)
                return WaxHeadPreviewData.BuildOutlineSwatch(head.Outline);
            return WaxHeadPreviewData.BuildSwatch(head.DiameterMm);
        }
    }
}
