using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // All melting props are created at runtime; no scene or prefab edits are required.
    internal sealed class WaxMeltingStage : IDisposable
    {
        // 仮置きのビーズの接地点と見た目の半径 (mm)。
        private const float BeadContactRingRadius = 11f;
        private const float BeadRadius = 4.8f;
        private readonly GameObject root;
        private readonly MeshRenderer[] beads = new MeshRenderer[WaxBeadMelting.BeadsPerBatch];
        private readonly int[] displayedRemaining = new int[WaxBeadMelting.BeadsPerBatch];
        private int displayedContained;
        private Matrix4x4? displayedSpoonPose;
        private Vector3? displayedStirrerTip;
        private readonly Vector3[] beadContacts = new Vector3[WaxBeadMelting.BeadsPerBatch];
        private readonly Vector3[] beadNormals = new Vector3[WaxBeadMelting.BeadsPerBatch];
        private readonly Vector3[] particleOffsets;
        private readonly Vector4[] emission;
        private readonly int[] emissionColors;
        private readonly Vector3Int[] emissionGlitter;
        private readonly WaxFluidSimulation fluid;
        private readonly Material spoonMaterial;
        private readonly Material beadMaterial;
        private readonly Material goldBeadMaterial;
        private readonly MaterialPropertyBlock mixedBeadProperties = new();
        private int? displayedMixedRedUnits;
        private readonly Mesh spoonMesh;
        private readonly Transform stirrer;
        // 仮: 棒の円運動半径 (mm)。液面の底付近を通す。
        private const float StirringOrbitRadius = 8f;
        private float stirringPhase;
        private Vector3 stirrerTip;
        private bool stirrerMovedManually;

        internal WaxMeltingStage(Transform parent, Shader litShader, WaxFluidSimulation fluid)
        {
            this.fluid = fluid;
            root = new GameObject("溶かす試験");
            root.transform.SetParent(parent, false);
            spoonMaterial = new Material(litShader);
            spoonMaterial.SetColor("_BaseColor", new Color(0.58f, 0.64f, 0.69f));
            spoonMaterial.SetFloat("_Metallic", 0.65f);
            spoonMaterial.SetFloat("_Smoothness", 0.6f);
            beadMaterial = new Material(litShader);
            beadMaterial.SetColor("_BaseColor", WaxParticleColor.Red);
            beadMaterial.SetFloat("_Smoothness", 0.3f);
            goldBeadMaterial = new Material(beadMaterial);
            goldBeadMaterial.SetColor("_BaseColor", WaxParticleColor.Gold);

            spoonMesh = CreateSpoonMesh();
            var bowl = new GameObject("スプーンの内面", typeof(MeshFilter), typeof(MeshRenderer));
            bowl.transform.SetParent(root.transform, false);
            bowl.GetComponent<MeshFilter>().sharedMesh = spoonMesh;
            bowl.GetComponent<MeshRenderer>().sharedMaterial = spoonMaterial;
            GameObject handle = CreateProp("スプーンの柄", PrimitiveType.Cube, spoonMaterial);
            handle.transform.localPosition = new Vector3(23f, Floor(WaxFluidSimulation.SpoonRadius), 0f);
            handle.transform.localScale = new Vector3(13f, 1f, 4f);
            stirrer = CreateProp("かき混ぜ棒", PrimitiveType.Cylinder, spoonMaterial).transform;
            // 仮: 棒の見た目の直径は 2.1 mm（1.4 mm の 1.5 倍）。影響範囲はソルバー側で設定する。
            stirrer.localScale = new Vector3(2.1f, WaxFluidSimulation.StirrerLength * 0.5f, 2.1f);
            ResetTools();

            for (int bead = 0; bead < beads.Length; bead++)
            {
                float angle = 2f * Mathf.PI * bead / beads.Length;
                float x = Mathf.Cos(angle) * BeadContactRingRadius;
                float z = Mathf.Sin(angle) * BeadContactRingRadius;
                beadContacts[bead] = new Vector3(x, Floor(BeadContactRingRadius), z);
                beadNormals[bead] = new Vector3(-2f * WaxFluidSimulation.SpoonCurvature * x, 1f,
                    -2f * WaxFluidSimulation.SpoonCurvature * z).normalized;
                beads[bead] = CreateProp($"ビーズ {bead + 1}", PrimitiveType.Sphere,
                    WaxParticleColor.BeadRedUnits(bead) > 0 ? beadMaterial : goldBeadMaterial).GetComponent<MeshRenderer>();
                beads[bead].gameObject.SetActive(false);
            }
            particleOffsets = CreateParticleOffsets();
            emission = new Vector4[particleOffsets.Length];
            emissionColors = new int[particleOffsets.Length];
            emissionGlitter = new Vector3Int[particleOffsets.Length];
            root.SetActive(false);
        }

        internal void Update(bool visible, WaxBeadMelting melting)
        {
            if (root.activeSelf != visible) root.SetActive(visible);
            if (!visible)
            {
                return;
            }
            Matrix4x4 pose = fluid.SpoonToWorld;
            if (!displayedSpoonPose.HasValue || !displayedSpoonPose.Value.Equals(pose))
            {
                displayedSpoonPose = pose;
                root.transform.SetLocalPositionAndRotation(pose.MultiplyPoint3x4(Vector3.zero), fluid.SpoonRotation);
            }
            if (!displayedStirrerTip.HasValue || !displayedStirrerTip.Value.Equals(stirrerTip))
            {
                displayedStirrerTip = stirrerTip;
                stirrer.localPosition = stirrerTip + Vector3.up * (WaxFluidSimulation.StirrerLength * 0.5f);
            }
            if (displayedMixedRedUnits != melting.MixedRedUnits)
            {
                displayedMixedRedUnits = melting.MixedRedUnits;
                if (displayedMixedRedUnits is int redUnits)
                    mixedBeadProperties.SetColor("_BaseColor", Color.Lerp(WaxParticleColor.Gold, WaxParticleColor.Red,
                        redUnits / (float)WaxParticleColor.Units));
                foreach (MeshRenderer bead in beads)
                    bead.SetPropertyBlock(displayedMixedRedUnits.HasValue ? mixedBeadProperties : null);
            }
            int contained = fluid.Count - fluid.PouredCount;
            float level = PoolSurfaceY(contained, fluid.ParticleSpacing);
            for (int bead = 0; bead < beads.Length; bead++)
            {
                int remaining = melting.RemainingParticles(bead);
                if (remaining == displayedRemaining[bead] && contained == displayedContained) continue;
                if ((remaining > 0) != (displayedRemaining[bead] > 0))
                    beads[bead].gameObject.SetActive(remaining > 0);
                displayedRemaining[bead] = remaining;
                if (remaining == 0) continue;
                // 横幅は残量の立方根で縮め、厚みは接地点の液深と半径の小さい方に近づける。
                float fraction = remaining / (float)fluid.PortionsPerBead;
                float radius = BeadRadius * Mathf.Pow(fraction, 1f / 3f);
                float depth = Mathf.Max(0f, level - beadContacts[bead].y);
                float halfHeight = Mathf.Lerp(0.5f * Mathf.Min(depth, radius), radius, fraction);
                Vector3 radii = new(radius, halfHeight, radius);
                // 楕円体の接点での法線を斜面に合わせる。扁平になるほど中心も下がる。
                Vector3 direction = Vector3.Scale(radii, beadNormals[bead]).normalized;
                Transform prop = beads[bead].transform;
                prop.localScale = 2f * radii;
                prop.localPosition = beadContacts[bead] + Vector3.Scale(radii, direction);
            }
            displayedContained = contained;
        }

        internal void ResetTools()
        {
            stirringPhase = 0f;
            stirrerTip = StirrerTip(0f);
            stirrerMovedManually = false;
            fluid.SetStirrer(false, stirrerTip, Vector3.zero);
        }

        internal bool TryProjectToStirrerPlane(Ray worldRay, out Vector2 localXZ)
        {
            Transform stage = root.transform;
            Vector3 origin = stage.InverseTransformPoint(worldRay.origin);
            Vector3 direction = stage.InverseTransformDirection(worldRay.direction);
            if (Mathf.Abs(direction.y) <= 1e-6f)
            {
                localXZ = default;
                return false;
            }
            float distance = (StirrerTipY(0f) - origin.y) / direction.y;
            if (distance < 0f)
            {
                localXZ = default;
                return false;
            }
            Vector3 hit = origin + direction * distance;
            localXZ = new Vector2(hit.x, hit.z);
            return true;
        }

        internal void StepManualStirrer(Vector2 localXZ, Vector3 localVelocity)
        {
            stirrerTip = new Vector3(localXZ.x, StirrerTipY(localXZ.magnitude), localXZ.y);
            stirrerMovedManually = true;
            fluid.SetStirrer(true, stirrerTip, new Vector3(localVelocity.x, 0f, localVelocity.z));
        }

        internal void StepStirrer(bool stirring, float speed)
        {
            Vector3 previous = stirrerTip;
            if (stirring)
            {
                stirringPhase = Mathf.Repeat(stirringPhase + speed * WaxFluidSimulation.StepSeconds, 2f * Mathf.PI);
                stirrerTip = StirrerTip(stirringPhase);
                if (stirrerMovedManually)
                {
                    // 手動操作から自動軌道へ戻る最初のステップは位置跳躍による速度スパイクを防ぐ。
                    previous = stirrerTip;
                    stirrerMovedManually = false;
                }
            }
            fluid.SetStirrer(stirring, stirrerTip, (stirrerTip - previous) / WaxFluidSimulation.StepSeconds);
        }

        private float StirrerTipY(float radius) => Floor(radius) + fluid.CollisionRadius;

        private Vector3 StirrerTip(float phase) => new(Mathf.Cos(phase) * StirringOrbitRadius,
            StirrerTipY(StirringOrbitRadius), Mathf.Sin(phase) * StirringOrbitRadius);

        // WaxDensityField.compute の FindBounds と同じ放物面の体積 V = πh² / (2k)。
        internal static float PoolSurfaceY(int contained, float spacing = WaxFluidSimulation.Spacing)
        {
            float volume = spacing * spacing * spacing;
            return WaxFluidSimulation.SpoonBaseHeight
                + Mathf.Sqrt(2f * WaxFluidSimulation.SpoonCurvature * volume * contained / Mathf.PI);
        }

        private Vector3 PlaceInPool(Vector3 local, int contained)
        {
            const float bottom = WaxFluidSimulation.SpoonBaseHeight;
            const float curvature = WaxFluidSimulation.SpoonCurvature;
            float radius = fluid.CollisionRadius;
            float spacing = fluid.ParticleSpacing;
            float depth = PoolSurfaceY(contained, spacing) - bottom;
            // 液深が1層に満たない間だけ、粒子の直径から格子間隔まで厚みを確保する。
            // 一括生成でも同じ一点に重ならず、プールができたら粒子の上端を液面に揃える。
            float firstLayer = Mathf.Lerp(2f * radius, spacing, depth / spacing);
            local.y = bottom + Mathf.Max(depth, firstLayer) - radius;

            // 斜面で底と液面の間に入らない粒子は内側へ寄せる。
            // SpoonFloor の √(1+x) ≤ 1+x/2 から、底を貫通しない半径の上限を求める。
            float maxRadiusSquared = (local.y - bottom - radius) / (curvature * (1f + 2f * curvature * radius));
            float radiusSquared = local.x * local.x + local.z * local.z;
            if (radiusSquared > maxRadiusSquared)
            {
                float scale = Mathf.Sqrt(maxRadiusSquared / radiusSquared);
                local.x *= scale;
                local.z *= scale;
            }
            return local;
        }

        internal bool Emit(int bead, int first, int count, float temperature, WaxBeadMelting batch = null)
        {
            Vector3 beadCenter = beadContacts[bead] + BeadRadius * beadNormals[bead];
            int contained = fluid.Count - fluid.PouredCount;
            bool levelSpoon = fluid.SpoonRotation == Quaternion.identity;
            for (int i = 0; i < count; i++)
            {
                Vector3 local = beadCenter + particleOffsets[first + i];
                if (levelSpoon)
                {
                    local = PlaceInPool(local, contained + i + 1);
                }
                else
                {
                    // 傾斜中は水平なプールの式が使えないため、従来どおりビーズ直下の内面から流す。
                    float radiusSquared = local.x * local.x + local.z * local.z;
                    const float curvature = WaxFluidSimulation.SpoonCurvature;
                    local.y = WaxFluidSimulation.SpoonBaseHeight + curvature * radiusSquared
                        + fluid.CollisionRadius * Mathf.Sqrt(1f + 4f * curvature * curvature * radiusSquared)
                        + (particleOffsets[first + i].y - particleOffsets[first].y);
                }
                Vector3 position = fluid.SpoonToWorld.MultiplyPoint3x4(local);
                emission[i] = new Vector4(position.x, position.y, position.z, 0f);
                emissionColors[i] = batch?.RedUnitsForBead(bead) ?? WaxParticleColor.BeadRedUnits(bead);
                if (batch != null) emissionGlitter[i] = batch.GlitterForPortion(bead, first + i);
            }
            return fluid.TryAppendParticles(emission, count, emissionColors, temperature,
                batch != null ? emissionGlitter : null);
        }

        public void Dispose()
        {
            UnityEngine.Rendering.CoreUtils.Destroy(root);
            UnityEngine.Rendering.CoreUtils.Destroy(spoonMesh);
            UnityEngine.Rendering.CoreUtils.Destroy(spoonMaterial);
            UnityEngine.Rendering.CoreUtils.Destroy(beadMaterial);
            UnityEngine.Rendering.CoreUtils.Destroy(goldBeadMaterial);
        }

        private GameObject CreateProp(string name, PrimitiveType primitive, Material material)
        {
            GameObject prop = GameObject.CreatePrimitive(primitive);
            prop.name = name;
            prop.transform.SetParent(root.transform, false);
            prop.GetComponent<Collider>().enabled = false;
            prop.GetComponent<MeshRenderer>().sharedMaterial = material;
            return prop;
        }

        private static float Floor(float radius) => WaxFluidSimulation.SpoonBaseHeight
            + WaxFluidSimulation.SpoonCurvature * radius * radius;

        private static float Smoothstep01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private static float Floor(float x, float z)
        {
            float r2 = x * x + z * z;
            float floor = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * r2;
            float r = Mathf.Sqrt(r2);
            if (r <= WaxFluidSimulation.SpoonSpoutStartRadius || WaxFluidSimulation.SpoonSpoutDepth <= 0f) return floor;
            float alignment = -x / r;
            float cosHalfAngle = Mathf.Cos(WaxFluidSimulation.SpoonSpoutHalfAngleDegrees * Mathf.Deg2Rad);
            if (alignment <= cosHalfAngle) return floor;
            float radialRamp = Smoothstep01((r - WaxFluidSimulation.SpoonSpoutStartRadius)
                / (WaxFluidSimulation.SpoonRadius - WaxFluidSimulation.SpoonSpoutStartRadius));
            float angularRamp = Smoothstep01((alignment - cosHalfAngle) / (1f - cosHalfAngle));
            return floor - WaxFluidSimulation.SpoonSpoutDepth * radialRamp * angularRamp;
        }

        private Vector3[] CreateParticleOffsets()
        {
            var candidates = new List<Vector3>();
            int radius = Mathf.CeilToInt(Mathf.Pow(fluid.PortionsPerBead * 3f / (4f * Mathf.PI), 1f / 3f));
            for (int y = -radius; y <= radius; y++)
            for (int z = -radius; z <= radius; z++)
            for (int x = -radius; x <= radius; x++)
            {
                candidates.Add(new Vector3(x, y, z) * fluid.ParticleSpacing);
            }
            candidates.Sort((a, b) =>
            {
                int distance = a.sqrMagnitude.CompareTo(b.sqrMagnitude);
                return distance != 0 ? distance : CompareLayers(a, b);
            });
            Vector3[] offsets = candidates.GetRange(0, fluid.PortionsPerBead).ToArray();
            // Start at the underside, then release higher layers as heating continues.
            Array.Sort(offsets, CompareLayers);
            return offsets;
        }

        private static int CompareLayers(Vector3 a, Vector3 b)
        {
            int y = a.y.CompareTo(b.y);
            int z = a.z.CompareTo(b.z);
            return y != 0 ? y : z != 0 ? z : a.x.CompareTo(b.x);
        }

        private static Mesh CreateSpoonMesh()
        {
            const int rings = 18;
            const int segments = 64;
            // Duplicate back faces give the open bowl a visible underside from either camera.
            var vertices = new List<Vector3> { new(0f, Floor(0f), 0f) };
            var triangles = new List<int>();
            for (int ring = 1; ring <= rings; ring++)
            {
                float radius = WaxFluidSimulation.SpoonRadius * ring / rings;
                for (int segment = 0; segment < segments; segment++)
                {
                    float angle = segment * 2f * Mathf.PI / segments;
                    float x = radius * Mathf.Cos(angle);
                    float z = radius * Mathf.Sin(angle);
                    vertices.Add(new Vector3(x, Floor(x, z), z));
                }
            }
            for (int segment = 0; segment < segments; segment++)
            {
                int next = (segment + 1) % segments;
                triangles.AddRange(new[] { 0, 1 + next, 1 + segment });
                for (int ring = 1; ring < rings; ring++)
                {
                    int a = 1 + (ring - 1) * segments + segment;
                    int b = 1 + (ring - 1) * segments + next;
                    int c = a + segments;
                    int d = b + segments;
                    triangles.AddRange(new[] { a, b, c, b, d, c });
                }
            }
            int frontCount = vertices.Count;
            int frontIndices = triangles.Count;
            vertices.AddRange(vertices.ToArray());
            for (int i = 0; i < frontIndices; i += 3)
            {
                triangles.Add(triangles[i] + frontCount);
                triangles.Add(triangles[i + 2] + frontCount);
                triangles.Add(triangles[i + 1] + frontCount);
            }
            var mesh = new Mesh { name = "浅いスプーン" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
