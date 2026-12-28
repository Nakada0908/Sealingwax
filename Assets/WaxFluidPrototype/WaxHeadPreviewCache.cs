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
            var rowBuffer = new byte[stride];
            for (int row = 0; row < size / 2; row++)
            {
                int topOffset = row * stride;
                int bottomOffset = (size - 1 - row) * stride;
                Buffer.BlockCopy(colours, topOffset, rowBuffer, 0, stride);
                Buffer.BlockCopy(colours, bottomOffset, colours, topOffset, stride);
                Buffer.BlockCopy(rowBuffer, 0, colours, bottomOffset, stride);
            }

            texture = new Texture2D(size, size, TextureFormat.RGB24, mipChain: false, linear: false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.LoadRawTextureData(colours);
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
                byte[] colours = WaxHeadPreviewData.BuildColours(WaxHeadPatternLoader.LoadLuminance(head.PatternResource));
                if (colours != null) return colours;
            }
            if (head.Outline != null && !head.Outline.IsCircle)
                return WaxHeadPreviewData.BuildOutlineSwatch(head.Outline);
            return WaxHeadPreviewData.BuildSwatch(head.DiameterMm);
        }
    }
}
