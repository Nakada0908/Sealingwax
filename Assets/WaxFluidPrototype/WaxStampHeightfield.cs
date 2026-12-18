using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]

namespace Sealingwax.Prototype
{
    internal static class WaxStampHeightfield
    {
        // Mirrored by FormedDiameter/FormedDepthRange/FormedPitch in Resources/WaxFormedStamp.hlsl and the * 2.0 (= DepthRange) literal in StampRecess of WaxFluid.compute.
        internal const int Size = 512;
        internal const float Diameter = WaxFluidSimulation.StampRadius * 2f;
        internal const float Radius = Diameter * 0.5f;
        internal const float DepthRange = 2f;
        internal const float Pitch = Diameter / Size;
        internal const float DepthUnit = DepthRange / ushort.MaxValue;
        internal const float FormingRadius = Radius;

        internal static Vector2 TexelCenter(int x, int z)
            => new Vector2(x + 0.5f - Size * 0.5f, z + 0.5f - Size * 0.5f) * Pitch;

        internal static bool IsCompatible(Texture2D texture) => texture != null && texture.isReadable
            && texture.width == Size && texture.height == Size && texture.graphicsFormat == GraphicsFormat.R16_UNorm
            && texture.mipmapCount == 1 && texture.filterMode == FilterMode.Bilinear && texture.wrapMode == TextureWrapMode.Clamp;

        internal static Texture2D CreateTexture(ushort[] pixels, string name)
        {
            var texture = new Texture2D(Size, Size, GraphicsFormat.R16_UNorm, TextureCreationFlags.None)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            texture.SetPixelData(pixels, 0);
            texture.Apply(updateMipmaps: false); // CPU release-contact and volume reads use the same texels.
            return texture;
        }

        internal static float Sample(Texture2D texture, Vector2 local)
        {
            if (local.sqrMagnitude >= Radius * Radius) return 0f;
            Vector2 texel = (local / Diameter + Vector2.one * 0.5f) * Size - Vector2.one * 0.5f;
            int x = Mathf.FloorToInt(texel.x);
            int z = Mathf.FloorToInt(texel.y);
            var pixels = texture.GetPixelData<ushort>(0);
            float bottom = Mathf.Lerp(Read(x, z), Read(x + 1, z), texel.x - x);
            float top = Mathf.Lerp(Read(x, z + 1), Read(x + 1, z + 1), texel.x - x);
            return Mathf.Lerp(bottom, top, texel.y - z) * DepthUnit;

            ushort Read(int column, int row) => pixels[Mathf.Clamp(row, 0, Size - 1) * Size + Mathf.Clamp(column, 0, Size - 1)];
        }

        internal static float MaximumDepth(Texture2D texture)
        {
            if (!IsCompatible(texture)) return 0f;
            var pixels = texture.GetPixelData<ushort>(0);
            ushort maximum = 0;
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                if (TexelCenter(x, z).sqrMagnitude >= Radius * Radius) continue;
                ushort depth = pixels[z * Size + x];
                if (depth > maximum) maximum = depth;
            }
            return maximum * DepthUnit;
        }
    }
}
