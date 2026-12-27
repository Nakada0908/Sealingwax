using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPatternLoader
    {
        internal static WaxStampHead LoadPatternHead(WaxHeadDefinition definition, out WaxStampHead generated)
        {
            generated = null;
            if (definition == null || string.IsNullOrEmpty(definition.PatternResource))
                return null;

            Texture2D decoded = null;
            Texture2D heightfield = null;
            GameObject host = null;
            try
            {
                var asset = Resources.Load<TextAsset>("HeadPatterns/" + definition.PatternResource);
                if (asset == null) return null;
                byte[] bytes = asset.bytes;
                if (bytes == null || bytes.Length == 0) return null;

                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: true)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (!ImageConversion.LoadImage(decoded, bytes)) return null;
                if (decoded.width != WaxHeadPatternData.BakeSize || decoded.height != WaxHeadPatternData.BakeSize)
                    return null;

                Color32[] pixels = decoded.GetPixels32();
                const int size = WaxHeadPatternData.BakeSize;
                if (pixels == null || pixels.Length != size * size) return null;

                // Texture2D.GetPixels32 returns rows bottom-to-top (y=0 is PNG bottom).
                // Convert to top-down PNG row order expected by ConvertBakeLuminance so
                // the PNG top row lands at heightfield row Size - 1 (+Y side of the head).
                var luminance = new byte[size * size];
                for (int pngRow = 0; pngRow < size; pngRow++)
                {
                    int srcRow = (size - 1 - pngRow) * size;
                    int dstRow = pngRow * size;
                    for (int x = 0; x < size; x++)
                        luminance[dstRow + x] = pixels[srcRow + x].r;
                }

                ushort[] converted = WaxHeadPatternData.ConvertBakeLuminance(luminance);
                if (converted == null) return null;

                string label = string.IsNullOrEmpty(definition.DisplayName) ? definition.HeadId : definition.DisplayName;
                heightfield = WaxStampHeightfield.CreateTexture(converted, definition.PatternResource + "Heightfield");
                heightfield.hideFlags = HideFlags.HideAndDontSave;

                host = new GameObject($"{label}（生成）") { hideFlags = HideFlags.HideAndDontSave };
                generated = host.AddComponent<WaxStampHead>();
                generated.Configure(heightfield, label);
                return generated;
            }
            catch (Exception)
            {
                if (generated != null)
                {
                    WaxStampHead.DestroyGenerated(generated);
                    generated = null;
                }
                else
                {
                    if (heightfield != null) CoreUtils.Destroy(heightfield);
                    if (host != null) CoreUtils.Destroy(host);
                }
                return null;
            }
            finally
            {
                if (decoded != null) CoreUtils.Destroy(decoded);
            }
        }
    }
}
