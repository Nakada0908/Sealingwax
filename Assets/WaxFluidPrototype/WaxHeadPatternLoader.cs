using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPatternLoader
    {
        internal static byte[] LoadLuminance(string patternResource)
        {
            if (string.IsNullOrEmpty(patternResource)) return null;

            Texture2D decoded = null;
            try
            {
                var asset = Resources.Load<TextAsset>("HeadPatterns/" + patternResource);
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

                Color32[] pixels = decoded.GetPixels32();
                if (pixels == null || pixels.Length != size * size) return null;

                // Texture2D.GetPixels32 は下から上（y=0 が PNG 下端）の順で返すため、PNG 上端が高さフィールドの +Z 側（行 Size - 1）になるよう上から下の順に並べ替える。
                var luminance = new byte[size * size];
                for (int pngRow = 0; pngRow < size; pngRow++)
                {
                    int srcRow = (size - 1 - pngRow) * size;
                    int dstRow = pngRow * size;
                    for (int x = 0; x < size; x++)
                        luminance[dstRow + x] = pixels[srcRow + x].r;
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

        internal static WaxStampHead LoadPatternHead(WaxHeadDefinition definition, out WaxStampHead generated)
        {
            generated = null;
            if (definition == null || string.IsNullOrEmpty(definition.PatternResource))
                return null;

            Texture2D heightfield = null;
            GameObject host = null;
            try
            {
                byte[] luminance = LoadLuminance(definition.PatternResource);
                if (luminance == null) return null;

                ushort[] converted = WaxHeadPatternData.ConvertBakeLuminance(luminance);
                if (converted == null) return null;

                string label = string.IsNullOrEmpty(definition.DisplayName) ? definition.HeadId : definition.DisplayName;
                heightfield = WaxStampHeightfield.CreateTexture(converted, definition.PatternResource + "Heightfield");
                heightfield.hideFlags = HideFlags.HideAndDontSave;

                // 287: 柄ヘッドは既定で円輪郭（r(θ)=ヘッド半径一定）。明示的な Outline を持つシルエット型定義のみ非円形になる。
                WaxHeadOutline outline = definition.Outline ?? WaxHeadOutline.Circle(definition.RadiusMm);
                host = new GameObject($"{label}（生成）") { hideFlags = HideFlags.HideAndDontSave };
                generated = host.AddComponent<WaxStampHead>();
                generated.Configure(heightfield, label, headOutline: outline);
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
        }

        internal static WaxStampHead LoadBlankShapeHead(WaxHeadDefinition definition, out WaxStampHead generated)
        {
            generated = null;
            if (definition == null) return null;

            Texture2D heightfield = null;
            GameObject host = null;
            try
            {
                const int size = WaxStampHeightfield.Size;
                var blank = new ushort[size * size];
                string label = string.IsNullOrEmpty(definition.DisplayName) ? definition.HeadId : definition.DisplayName;
                heightfield = WaxStampHeightfield.CreateTexture(blank, definition.HeadId + "BlankHeightfield");
                heightfield.hideFlags = HideFlags.HideAndDontSave;

                WaxHeadOutline outline = definition.Outline ?? WaxHeadOutline.Circle(definition.RadiusMm);
                host = new GameObject($"{label}（無地）") { hideFlags = HideFlags.HideAndDontSave };
                generated = host.AddComponent<WaxStampHead>();
                generated.Configure(heightfield, label, headOutline: outline);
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
        }

        internal static WaxStampHead LoadHead(WaxHeadDefinition definition, out WaxStampHead generated)
        {
            generated = null;
            if (definition == null) return null;
            if (!string.IsNullOrEmpty(definition.PatternResource))
                return LoadPatternHead(definition, out generated);
            if (definition.Outline != null)
                return LoadBlankShapeHead(definition, out generated);
            return null;
        }
    }
}
