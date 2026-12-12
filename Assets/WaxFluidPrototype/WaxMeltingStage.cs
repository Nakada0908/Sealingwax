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
        private Matrix4x4? displayedSpoonPose;
        private Vector3? displayedStirrerTip;
        private readonly Vector3[] beadContacts = new Vector3[WaxBeadMelting.BeadsPerBatch];
        private readonly Vector3[] beadNormals = new Vector3[WaxBeadMelting.BeadsPerBatch];
        private readonly Vector3[] particleOffsets;
        private readonly Vector4[] emission = new Vector4[WaxBeadMelting.ParticlesPerBead];
        private readonly int[] emissionColors = new int[WaxBeadMelting.ParticlesPerBead];
        private readonly Vector3Int[] emissionGlitter = new Vector3Int[WaxBeadMelting.ParticlesPerBead];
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
            // 仮: 棒の見た目の直径は 1.4 mm。影響範囲はソルバー側で設定する。
            stirrer.localScale = new Vector3(1.4f, WaxFluidSimulation.StirrerLength * 0.5f, 1.4f);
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
            for (int bead = 0; bead < beads.Length; bead++)
            {
                int remaining = melting.RemainingParticles(bead);
                if (remaining == displayedRemaining[bead]) continue;
                if ((remaining > 0) != (displayedRemaining[bead] > 0))
                    beads[bead].gameObject.SetActive(remaining > 0);
                displayedRemaining[bead] = remaining;
                if (remaining == 0) continue;
                // 仮の見た目: 残った固形分に体積を比例させ、消えた分だけ球を縮める。
                float fraction = remaining / (float)WaxBeadMelting.ParticlesPerBead;
                float radius = BeadRadius * Mathf.Pow(fraction, 1f / 3f);
                beads[bead].transform.localScale = Vector3.one * (2f * radius);
                // Keep the sphere tangent to the tilted bowl surface as its radius shrinks.
                beads[bead].transform.localPosition = beadContacts[bead] + radius * beadNormals[bead];
            }
        }

        internal void ResetTools()
        {
            stirringPhase = 0f;
            stirrerTip = StirrerTip(0f);
            fluid.SetStirrer(false, stirrerTip, Vector3.zero);
        }

        internal void StepStirrer(bool stirring, float speed)
        {
            Vector3 previous = stirrerTip;
            if (stirring)
            {
                stirringPhase = Mathf.Repeat(stirringPhase + speed * WaxFluidSimulation.StepSeconds, 2f * Mathf.PI);
                stirrerTip = StirrerTip(stirringPhase);
            }
            fluid.SetStirrer(stirring, stirrerTip, (stirrerTip - previous) / WaxFluidSimulation.StepSeconds);
        }

        private static Vector3 StirrerTip(float phase) => new(Mathf.Cos(phase) * StirringOrbitRadius,
            Floor(StirringOrbitRadius) + WaxFluidSimulation.ParticleRadius, Mathf.Sin(phase) * StirringOrbitRadius);

        internal bool Emit(int bead, int first, int count, float temperature, WaxBeadMelting batch = null)
        {
            Vector3 beadCenter = beadContacts[bead] + BeadRadius * beadNormals[bead];
            float firstLayer = particleOffsets[first].y;
            for (int i = 0; i < count; i++)
            {
                Vector3 local = beadCenter + particleOffsets[first + i];
                float radiusSquared = local.x * local.x + local.z * local.z;
                const float curvature = WaxFluidSimulation.SpoonCurvature;
                // Release each layer at the spoon floor, offset by the collision radius like SpoonFloor.
                local.y = WaxFluidSimulation.SpoonBaseHeight + curvature * radiusSquared
                    + WaxFluidSimulation.ParticleRadius * Mathf.Sqrt(1f + 4f * curvature * curvature * radiusSquared)
                    + (particleOffsets[first + i].y - firstLayer);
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

        private static Vector3[] CreateParticleOffsets()
        {
            var candidates = new List<Vector3>();
            int radius = Mathf.CeilToInt(Mathf.Pow(WaxBeadMelting.ParticlesPerBead * 3f / (4f * Mathf.PI), 1f / 3f));
            for (int y = -radius; y <= radius; y++)
            for (int z = -radius; z <= radius; z++)
            for (int x = -radius; x <= radius; x++)
            {
                candidates.Add(new Vector3(x, y, z) * WaxFluidSimulation.Spacing);
            }
            candidates.Sort((a, b) =>
            {
                int distance = a.sqrMagnitude.CompareTo(b.sqrMagnitude);
                return distance != 0 ? distance : CompareLayers(a, b);
            });
            Vector3[] offsets = candidates.GetRange(0, WaxBeadMelting.ParticlesPerBead).ToArray();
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
                    vertices.Add(new Vector3(radius * Mathf.Cos(angle), Floor(radius), radius * Mathf.Sin(angle)));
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
