// 新しい型は WaxShopCatalog にモールドを登録し、Outlines に同じ MouldId の輪郭点列を1件追加すれば完了。
// それ以外のコード変更は不要。輪郭は XZ 平面で最大半径0.5（直径1の円内）を基準に、反時計回りに始点を重複させずに並べる。
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed class WaxBeadShapeMeshes : IDisposable
    {
        // sphere は球プリミティブを使うため、輪郭を登録しない。
        internal static readonly IReadOnlyDictionary<string, Vector2[]> Outlines = new Dictionary<string, Vector2[]>
        {
            ["octagon"] = new Vector2[]
            {
                new(0f, 0.5f), new(-0.3535534f, 0.3535534f), new(-0.5f, 0f),
                new(-0.3535534f, -0.3535534f), new(0f, -0.5f), new(0.3535534f, -0.3535534f),
                new(0.5f, 0f), new(0.3535534f, 0.3535534f),
            },
            ["heart"] = new Vector2[]
            {
                new(0f, 0.2070213f), new(-0.0004134f, 0.2123915f), new(-0.0032598f, 0.2278957f),
                new(-0.0107388f, 0.251785f), new(-0.0246038f, 0.2813675f), new(-0.0459879f, 0.3133128f),
                new(-0.0752837f, 0.3440223f), new(-0.1120881f, 0.3700172f), new(-0.1552169f, 0.3882981f),
                new(-0.202787f, 0.3966308f), new(-0.2523615f, 0.3937284f), new(-0.3011435f, 0.3793108f),
                new(-0.3462024f, 0.3540429f), new(-0.3847145f, 0.3193661f), new(-0.414196f, 0.2772537f),
                new(-0.4327082f, 0.2299282f), new(-0.4390197f, 0.1795826f), new(-0.4327082f, 0.128142f),
                new(-0.414196f, 0.0770983f), new(-0.3847145f, 0.0274333f), new(-0.3462024f, -0.0203665f),
                new(-0.3011435f, -0.0662134f), new(-0.2523615f, -0.1102653f), new(-0.202787f, -0.1527451f),
                new(-0.1552169f, -0.1937653f), new(-0.1120881f, -0.233192f), new(-0.0752837f, -0.2705662f),
                new(-0.0459879f, -0.3050982f), new(-0.0246038f, -0.3357333f), new(-0.0107388f, -0.3612751f),
                new(-0.0032598f, -0.3805454f), new(-0.0004134f, -0.3925514f), new(0f, -0.3966308f),
                new(0.0004134f, -0.3925514f), new(0.0032598f, -0.3805454f), new(0.0107388f, -0.3612751f),
                new(0.0246038f, -0.3357333f), new(0.0459879f, -0.3050982f), new(0.0752837f, -0.2705662f),
                new(0.1120881f, -0.233192f), new(0.1552169f, -0.1937653f), new(0.202787f, -0.1527451f),
                new(0.2523615f, -0.1102653f), new(0.3011435f, -0.0662134f), new(0.3462024f, -0.0203665f),
                new(0.3847145f, 0.0274333f), new(0.414196f, 0.0770983f), new(0.4327082f, 0.128142f),
                new(0.4390197f, 0.1795826f), new(0.4327082f, 0.2299282f), new(0.414196f, 0.2772537f),
                new(0.3847145f, 0.3193661f), new(0.3462024f, 0.3540429f), new(0.3011435f, 0.3793108f),
                new(0.2523615f, 0.3937284f), new(0.202787f, 0.3966308f), new(0.1552169f, 0.3882981f),
                new(0.1120881f, 0.3700172f), new(0.0752837f, 0.3440223f), new(0.0459879f, 0.3133128f),
                new(0.0246038f, 0.2813675f), new(0.0107388f, 0.251785f), new(0.0032598f, 0.2278957f),
                new(0.0004134f, 0.2123915f),
            },
            ["star"] = new Vector2[]
            {
                new(0f, 0.5f), new(-0.1351906f, 0.1860739f), new(-0.4755283f, 0.1545085f),
                new(-0.218743f, -0.0710739f), new(-0.2938926f, -0.4045085f), new(0f, -0.23f),
                new(0.2938926f, -0.4045085f), new(0.218743f, -0.0710739f), new(0.4755283f, 0.1545085f),
                new(0.1351906f, 0.1860739f),
            },
            ["sunflower"] = new Vector2[]
            {
                new(0f, 0.5f), new(-0.0317438f, 0.4843162f), new(-0.0587368f, 0.4461502f),
                new(-0.0808932f, 0.4066774f), new(-0.1035276f, 0.3863703f), new(-0.1332832f, 0.3926395f),
                new(-0.1722075f, 0.4157458f), new(-0.2146672f, 0.435302f), new(-0.25f, 0.4330127f),
                new(-0.269649f, 0.4035582f), new(-0.2739426f, 0.357009f), new(-0.2733942f, 0.3117464f),
                new(-0.2828427f, 0.2828427f), new(-0.3117464f, 0.2733942f), new(-0.357009f, 0.2739426f),
                new(-0.4035582f, 0.269649f), new(-0.4330127f, 0.25f), new(-0.435302f, 0.2146672f),
                new(-0.4157458f, 0.1722075f), new(-0.3926395f, 0.1332832f), new(-0.3863703f, 0.1035276f),
                new(-0.4066774f, 0.0808932f), new(-0.4461502f, 0.0587368f), new(-0.4843162f, 0.0317438f),
                new(-0.5f, 0f), new(-0.4843162f, -0.0317438f), new(-0.4461502f, -0.0587368f),
                new(-0.4066774f, -0.0808932f), new(-0.3863703f, -0.1035276f), new(-0.3926395f, -0.1332832f),
                new(-0.4157458f, -0.1722075f), new(-0.435302f, -0.2146672f), new(-0.4330127f, -0.25f),
                new(-0.4035582f, -0.269649f), new(-0.357009f, -0.2739426f), new(-0.3117464f, -0.2733942f),
                new(-0.2828427f, -0.2828427f), new(-0.2733942f, -0.3117464f), new(-0.2739426f, -0.357009f),
                new(-0.269649f, -0.4035582f), new(-0.25f, -0.4330127f), new(-0.2146672f, -0.435302f),
                new(-0.1722075f, -0.4157458f), new(-0.1332832f, -0.3926395f), new(-0.1035276f, -0.3863703f),
                new(-0.0808932f, -0.4066774f), new(-0.0587368f, -0.4461502f), new(-0.0317438f, -0.4843162f),
                new(0f, -0.5f), new(0.0317438f, -0.4843162f), new(0.0587368f, -0.4461502f),
                new(0.0808932f, -0.4066774f), new(0.1035276f, -0.3863703f), new(0.1332832f, -0.3926395f),
                new(0.1722075f, -0.4157458f), new(0.2146672f, -0.435302f), new(0.25f, -0.4330127f),
                new(0.269649f, -0.4035582f), new(0.2739426f, -0.357009f), new(0.2733942f, -0.3117464f),
                new(0.2828427f, -0.2828427f), new(0.3117464f, -0.2733942f), new(0.357009f, -0.2739426f),
                new(0.4035582f, -0.269649f), new(0.4330127f, -0.25f), new(0.435302f, -0.2146672f),
                new(0.4157458f, -0.1722075f), new(0.3926395f, -0.1332832f), new(0.3863703f, -0.1035276f),
                new(0.4066774f, -0.0808932f), new(0.4461502f, -0.0587368f), new(0.4843162f, -0.0317438f),
                new(0.5f, 0f), new(0.4843162f, 0.0317438f), new(0.4461502f, 0.0587368f),
                new(0.4066774f, 0.0808932f), new(0.3863703f, 0.1035276f), new(0.3926395f, 0.1332832f),
                new(0.4157458f, 0.1722075f), new(0.435302f, 0.2146672f), new(0.4330127f, 0.25f),
                new(0.4035582f, 0.269649f), new(0.357009f, 0.2739426f), new(0.3117464f, 0.2733942f),
                new(0.2828427f, 0.2828427f), new(0.2733942f, 0.3117464f), new(0.2739426f, 0.357009f),
                new(0.269649f, 0.4035582f), new(0.25f, 0.4330127f), new(0.2146672f, 0.435302f),
                new(0.1722075f, 0.4157458f), new(0.1332832f, 0.3926395f), new(0.1035276f, 0.3863703f),
                new(0.0808932f, 0.4066774f), new(0.0587368f, 0.4461502f), new(0.0317438f, 0.4843162f),
            },
            ["duck"] = new Vector2[]
            {
                new(0.4704437f, 0.1317242f), new(0.4328082f, 0.1881775f), new(0.3293106f, 0.2069952f),
                new(0.2916751f, 0.2916751f), new(0.2164041f, 0.3481283f), new(0.1129065f, 0.3575372f),
                new(0.0188177f, 0.3199017f), new(-0.0376355f, 0.2446307f), new(-0.0470444f, 0.150542f),
                new(0f, 0.0658621f), new(-0.1411331f, 0.0376355f), new(-0.301084f, 0.0658621f),
                new(-0.4704437f, 0.1693597f), new(-0.4233993f, -0.0282266f), new(-0.3387195f, -0.1599509f),
                new(-0.1975864f, -0.2352219f), new(0f, -0.2634485f), new(0.1787686f, -0.225813f),
                new(0.301084f, -0.1411331f), new(0.3481283f, -0.0376355f), new(0.3199017f, 0.0564532f),
                new(0.2728573f, 0.0846799f), new(0.4045816f, 0.0846799f),
            },
            ["paw"] = new Vector2[]
            {
                new(0.0f, 0.0993041f), new(-0.0285545f, 0.1491258f), new(-0.0395396f, 0.2063397f),
                new(-0.0333754f, 0.265083f), new(-0.0447529f, 0.322953f), new(-0.0744487f, 0.3738109f),
                new(-0.1223133f, 0.4076029f), new(-0.1804127f, 0.4089692f), new(-0.2279019f, 0.3750292f),
                new(-0.2538089f, 0.322243f), new(-0.2592206f, 0.2635346f), new(-0.2460523f, 0.2060524f),
                new(-0.2145356f, 0.156325f), new(-0.1834125f, 0.1069857f), new(-0.1737723f, 0.048664f),
                new(-0.1891387f, -0.0022766f), new(-0.2464003f, 0.006771f), new(-0.2748133f, 0.0569952f),
                new(-0.3083771f, 0.1051511f), new(-0.3604738f, 0.1318691f), new(-0.4188341f, 0.1281707f),
                new(-0.4674422f, 0.0954676f), new(-0.4957408f, 0.0440134f), new(-0.5f, 0.0f),
                new(-0.4797873f, -0.0697822f), new(-0.4374195f, -0.1103251f), new(-0.3807976f, -0.1257728f),
                new(-0.330293f, -0.152808f), new(-0.3318658f, -0.2089752f), new(-0.3365695f, -0.2676222f),
                new(-0.3182371f, -0.3235235f), new(-0.2802262f, -0.368494f), new(-0.2289568f, -0.3975785f),
                new(-0.1710813f, -0.4089692f), new(-0.1124283f, -0.4025794f), new(-0.0568135f, -0.3823654f),
                new(0.0f, -0.368143f), new(0.0568135f, -0.3823654f), new(0.1124283f, -0.4025794f),
                new(0.1710813f, -0.4089692f), new(0.2289568f, -0.3975785f), new(0.2802262f, -0.368494f),
                new(0.3182371f, -0.3235235f), new(0.3365695f, -0.2676222f), new(0.3318658f, -0.2089752f),
                new(0.330293f, -0.152808f), new(0.3807976f, -0.1257728f), new(0.4374195f, -0.1103251f),
                new(0.4797873f, -0.0697822f), new(0.5f, 0.0f), new(0.4957408f, 0.0440134f),
                new(0.4674422f, 0.0954676f), new(0.4188341f, 0.1281707f), new(0.3604738f, 0.1318691f),
                new(0.3083771f, 0.1051511f), new(0.2748133f, 0.0569952f), new(0.2464003f, 0.006771f),
                new(0.1891387f, -0.0022766f), new(0.1737723f, 0.048664f), new(0.1834125f, 0.1069857f),
                new(0.2145356f, 0.156325f), new(0.2460523f, 0.2060524f), new(0.2592206f, 0.2635346f),
                new(0.2538089f, 0.322243f), new(0.2279019f, 0.3750292f), new(0.1804127f, 0.4089692f),
                new(0.1223133f, 0.4076029f), new(0.0744487f, 0.3738109f), new(0.0447529f, 0.322953f),
                new(0.0333754f, 0.265083f), new(0.0395396f, 0.2063397f), new(0.0285545f, 0.1491258f),
            }
        };

        // ビーズ見た目の全形状共通スケール（単位メッシュ 1×1×1 を 2*BeadRadius=9.6mm で描く基準に対する倍率）。
        // 幅は一回り小さく（約 8.16mm）、厚みは従来の 1/3（約 3.20mm）に揃える。
        internal const float VisualWidthScale = 0.85f;
        internal const float VisualThicknessScale = 1f / 3f;
        internal static readonly Vector3 VisualScale = new(VisualWidthScale, VisualThicknessScale, VisualWidthScale);

        internal static Vector3 ApplyVisualScale(Vector3 baseScale) => Vector3.Scale(baseScale, VisualScale);

        private readonly Mesh sphere;
        private readonly Dictionary<string, Mesh> meshes = new();

        internal WaxBeadShapeMeshes(Mesh sphere)
        {
            this.sphere = sphere;
        }

        internal Mesh Get(string shapeId)
        {
            if (shapeId == "sphere") return sphere;
            if (WaxShopCatalog.FindMould(shapeId) == null || !Outlines.ContainsKey(shapeId))
                shapeId = WaxShopCatalog.ShapeId;
            if (meshes.TryGetValue(shapeId, out Mesh mesh)) return mesh;

            mesh = Extrude(shapeId, Outlines[shapeId]);
            meshes.Add(shapeId, mesh);
            return mesh;
        }

        public void Dispose()
        {
            foreach (Mesh mesh in meshes.Values)
                UnityEngine.Rendering.CoreUtils.Destroy(mesh);
            meshes.Clear();
        }

        internal static Mesh Extrude(string shapeId, Vector2[] outline)
        {
            int count = outline.Length;
            Vector2 min = outline[0], max = outline[0];
            foreach (Vector2 point in outline)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            Vector2 center = (min + max) * 0.5f;
            float diameter = Mathf.Max(max.x - min.x, max.y - min.y);

            // 上下面と側面で頂点を分け、柱の稜線を平らな面のまま保つ。
            var vertices = new Vector3[6 * count];
            var triangles = new List<int>();
            for (int i = 0; i < count; i++)
            {
                Vector2 point = (outline[i] - center) / diameter;
                vertices[i] = new Vector3(point.x, -0.5f, point.y);
                vertices[count + i] = new Vector3(point.x, 0.5f, point.y);
            }
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                int side = 2 * count + 4 * i;
                vertices[side] = vertices[i];
                vertices[side + 1] = vertices[count + i];
                vertices[side + 2] = vertices[count + next];
                vertices[side + 3] = vertices[next];
                triangles.Add(side);
                triangles.Add(side + 1);
                triangles.Add(side + 2);
                triangles.Add(side);
                triangles.Add(side + 2);
                triangles.Add(side + 3);
            }
            AddCaps(outline, triangles);
            var mesh = new Mesh { name = shapeId, vertices = vertices, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // 凹部を横切らない三角形を輪郭から順に切り出す。
        private static void AddCaps(Vector2[] outline, List<int> triangles)
        {
            int count = outline.Length;
            var remaining = new List<int>(count);
            for (int i = 0; i < count; i++) remaining.Add(i);
            int index = 0;
            while (remaining.Count >= 3)
            {
                int a = remaining[(index + remaining.Count - 1) % remaining.Count];
                int b = remaining[index];
                int c = remaining[(index + 1) % remaining.Count];
                if (!IsEar(outline, remaining, a, b, c))
                {
                    index++;
                    if (index == remaining.Count)
                        throw new InvalidOperationException("ビーズの輪郭を三角形に分割できません。");
                    continue;
                }
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
                triangles.Add(count + c);
                triangles.Add(count + b);
                triangles.Add(count + a);
                remaining.RemoveAt(index);
                index = 0;
            }
        }

        private static bool IsEar(Vector2[] outline, List<int> remaining, int a, int b, int c)
        {
            if (Cross(outline[a], outline[b], outline[c]) <= 0f) return false;
            foreach (int p in remaining)
            {
                if (p == a || p == b || p == c) continue;
                if (Cross(outline[a], outline[b], outline[p]) >= 0f &&
                    Cross(outline[b], outline[c], outline[p]) >= 0f &&
                    Cross(outline[c], outline[a], outline[p]) >= 0f) return false;
            }
            return true;
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 c)
        {
            Vector2 ab = b - a;
            Vector2 ac = c - a;
            return ab.x * ac.y - ab.y * ac.x;
        }
    }
}
