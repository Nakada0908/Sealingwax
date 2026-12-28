using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // Prefab origin is the center of the underside. Recesses extend into the head along +Y.
    [DisallowMultipleComponent]
    public sealed class WaxStampHead : MonoBehaviour
    {
        [SerializeField] private Texture2D heightfield;
        [SerializeField] private string displayName;
        [SerializeField] private int price;

        private (float volume, float maxDepth)? measurements;
        private uint measuredRevision;
        private WaxHeadOutline outline;
        public Texture2D Heightfield => heightfield;
        public string DisplayName => displayName;
        public int Price => price;
        internal WaxHeadOutline Outline => outline ?? WaxHeadOutline.DefaultCircle;
        public float RecessVolume => Measurements.volume;
        public float MaximumDepth => Measurements.maxDepth;

        private (float volume, float maxDepth) Measurements
        {
            get
            {
                if (heightfield == null) return (0f, 0f);
                uint revision = heightfield.updateCount;
                if (measurements.HasValue && measuredRevision == revision) return measurements.Value;
                if (!WaxStampHeightfield.IsCompatible(heightfield)) return (0f, 0f);
                var pixels = heightfield.GetPixelData<ushort>(0);
                long sum = 0;
                ushort maximum = 0;
                const int size = WaxStampHeightfield.Size;
                WaxHeadOutline activeOutline = Outline;
                for (int z = 0; z < size; z++)
                for (int x = 0; x < size; x++)
                {
                    Vector2 local = WaxStampHeightfield.TexelCenter(x, z);
                    float r = activeOutline.Sample(local);
                    if (local.sqrMagnitude >= r * r)
                        continue;
                    ushort depth = pixels[z * size + x];
                    sum += depth;
                    if (depth > maximum) maximum = depth;
                }

                float pitch = WaxStampHeightfield.Pitch;
                measuredRevision = revision;
                measurements = (sum * (WaxStampHeightfield.DepthUnit * pitch * pitch),
                    maximum * WaxStampHeightfield.DepthUnit);
                return measurements.Value;
            }
        }

        internal void Configure(Texture2D texture, string label, int temporaryPrice = 0, WaxHeadOutline headOutline = null)
        {
            heightfield = texture;
            displayName = label;
            price = temporaryPrice;
            outline = headOutline;
            measurements = null;
        }

        private void OnValidate() => measurements = null;

        internal static WaxStampHead LoadSnowflake(out WaxStampHead generated)
        {
            var prefab = Resources.Load<GameObject>("Stamps/SnowflakeHead");
            var baked = prefab == null ? null : prefab.GetComponent<WaxStampHead>();
            generated = null;
            if (baked != null && WaxStampHeightfield.IsCompatible(baked.Heightfield)) return baked;

            // Prototype wiring. On a Unity PC use シーリングワックス/ヘッド生成/雪の結晶（製品）を焼成
            // to generate the Resources assets. The VM uses the same branch rasterizer without baked files.
            var host = new GameObject("雪の結晶（生成）") { hideFlags = HideFlags.HideAndDontSave };
            generated = host.AddComponent<WaxStampHead>();
            var texture = WaxStampHeightfield.CreateTexture(WaxStampTestPattern.RasterizeHeightfield(includeBars: false),
                "SnowflakeHeightfield");
            texture.hideFlags = HideFlags.HideAndDontSave;
            generated.Configure(texture, "雪の結晶");
            return generated;
        }

        internal static void DestroyGenerated(WaxStampHead generated)
        {
            if (generated == null) return;
            CoreUtils.Destroy(generated.Heightfield);
            CoreUtils.Destroy(generated.gameObject);
        }
    }
}
