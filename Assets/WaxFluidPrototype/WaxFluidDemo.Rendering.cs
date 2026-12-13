using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // Runtime stage, camera, particle rendering and resource cleanup.
    public sealed partial class WaxFluidDemo
    {
        private const float RimFadeStartGap = 3.5f;
        private const float RimFadeEndGap = 0.5f;

        private bool CanShowImprint => !meltingMode && !DoublePressActive && fluid.ReheatSide == 0;
        private bool HasFinishedImprint => fullPressAt >= 0f && CanShowImprint;
        private bool HasReleasedImprint => !pressed && !releasing && HasFinishedImprint;

        private void UpdateTrialPresentation()
        {
            bool stampVisible = !meltingMode && showHead;
            if (stamp.activeSelf != stampVisible) stamp.SetActive(stampVisible);
            meltingStage.Update(meltingMode, beadMelting);
            surfaceRenderer.Enabled = surfaceMode && !useDensityRaymarch && isActiveAndEnabled;
            densityRenderer.Enabled = surfaceMode && useDensityRaymarch && isActiveAndEnabled;
            UpdateImprintPresentation();
            if (densityRenderer.Enabled)
            {
                densityRenderer.UseMatteRim = matteRim;
                densityRenderer.SetFinish(surfaceRenderer.Gloss, surfaceRenderer.Rim, surfaceRenderer.Relief);
                float spoonStrength = 0f;
                if (meltingMode)
                {
                    float meltFraction = fluid.Count / (float)WaxBeadMelting.MaximumParticles;
                    // SplatParticle と NormalizeVoxel が同じ重みで粒子密度から水平な液面へ移行する。
                    float melted = Mathf.InverseLerp(0.50f, 0.80f, meltFraction);
                    float warm = Mathf.InverseLerp(fluid.MeltingTemperature,
                        fluid.MeltingTemperature + 5f, beadMelting.Temperature);
                    spoonStrength = Mathf.SmoothStep(0f, 1f, Mathf.Min(melted, warm)) * SpoonSurfaceTiltWeight(spoonTiltDegrees);
                }
                densityRenderer.SetSpoonSurfaceStrength(spoonStrength);
            }
        }

        internal static float SpoonSurfaceTiltWeight(float tiltDegrees)
        {
            // Full through 45°, easing to zero at 75° as wax flows over the lip.
            return Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(45f, MaxSpoonTiltDegrees, tiltDegrees));
        }

        private void UpdateImprintPresentation()
        {
            // The release transition records the contact plane before the head starts to rise.
            float? imprintHeight = pressed ? stampHeight : cutImprintHeight;
            float imprintOffset = pressed ? stampOffset : cutImprintOffset ?? stampOffset;
            float imprintTilt = (pressed ? stampTiltDegrees : cutImprintTilt) * Mathf.Deg2Rad;
            bool finished = HasFinishedImprint;
            float? polishedHeight = finished || (pressed && CanShowImprint) ? imprintHeight : null;
            var details = polishedHeight.HasValue
                ? new WaxSurfaceDetails(pressWrinkleStrength, imprintOffset, polishedHeight.Value, imprintTilt, fluid.GrooveWidth)
                : default;
            surfaceRenderer.Details = densityRenderer.Details = details.WithPit(escapePit.VisiblePit(fluid));

            if (!densityRenderer.Enabled) return;
            // Protect the contact disk even before full press or while polishing is disabled.
            densityRenderer.MatteStamp = (pressed || fullPressAt >= 0f) && imprintHeight.HasValue
                ? new Vector4(imprintOffset, imprintHeight.Value, Mathf.Tan(imprintTilt), WaxFluidSimulation.StampRadius)
                : Vector4.zero;

            float rimFade = 0f;
            if (finished) rimFade = 1f;
            else if (polishedHeight.HasValue)
            {
                // Measure clearance from the final contact plane, using the same tilt as the live head.
                float gap = stampHeight - MinimumStampHeight(imprintTilt);
                rimFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RimFadeStartGap, RimFadeEndGap, gap));
            }
            densityRenderer.SetPressedSurface(polishedHeight, imprintTilt, imprintOffset, fluid.GrooveWidth, rimFade);
        }

        private void CreateStage()
        {
            var cameraObject = new GameObject("Wax Camera", typeof(Camera));
            cameraObject.transform.SetParent(transform);
            demoCamera = cameraObject.GetComponent<Camera>();
            demoCamera.orthographic = true;
            demoCamera.nearClipPlane = 0.1f;
            demoCamera.farClipPlane = 200f;
            demoCamera.clearFlags = CameraClearFlags.SolidColor;
            demoCamera.backgroundColor = new Color(0.065f, 0.081f, 0.105f);
            PositionCamera();

            var lightObject = new GameObject("Wax Key Light", typeof(Light));
            lightObject.transform.SetParent(transform);
            lightObject.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
            Light key = lightObject.GetComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.35f;

            trayMaterial = MakeLitMaterial(new Color(0.19f, 0.27f, 0.33f), 0.24f, 0.05f);
            stampMaterial = MakeLitMaterial(new Color(0.81f, 0.54f, 0.22f), 0.53f, 0.4f);
            GameObject tray = CreateProp("Wax Tray", PrimitiveType.Cube, trayMaterial);
            tray.transform.localPosition = new Vector3(0f, -1f, 0f);
            tray.transform.localScale = new Vector3(62f, 2f, 62f);

            stamp = CreateProp("Grooved Stamp (25 mm; top guide)", PrimitiveType.Cylinder, stampMaterial);
            stamp.transform.localPosition = Vector3.up * (stampHeight + StampThickness * 0.5f);
            stamp.transform.localScale = new Vector3(2f * WaxFluidSimulation.StampRadius, StampThickness * 0.5f, 2f * WaxFluidSimulation.StampRadius);

            // Mark the groove on top so it is visible from both cameras; collision uses the recessed underside.
            grooveGuide = CreateProp("Groove position (z axis)", PrimitiveType.Cube, trayMaterial).transform;
            grooveGuide.localPosition = Vector3.up * (stampHeight + StampThickness + 0.03f);
            grooveGuide.SetParent(stamp.transform, true);
            UpdateGrooveGuide();
        }

        private void UpdateGrooveGuide()
        {
            float halfWidth = fluid.GrooveWidth * 0.5f;
            float guideLength = 2f * Mathf.Sqrt(WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius - halfWidth * halfWidth);
            Vector3 parentScale = stamp.transform.localScale;
            grooveGuide.localScale = new Vector3(fluid.GrooveWidth / parentScale.x, 0.06f / parentScale.y, guideLength / parentScale.z);
        }

        private Material MakeLitMaterial(Color color, float smoothness, float metallic)
        {
            var material = new Material(litShader);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", metallic);
            return material;
        }

        private GameObject CreateProp(string objectName, PrimitiveType primitive, Material material)
        {
            GameObject prop = GameObject.CreatePrimitive(primitive);
            prop.name = objectName;
            prop.transform.SetParent(transform);
            prop.GetComponent<Collider>().enabled = false;
            prop.GetComponent<MeshRenderer>().sharedMaterial = material;
            return prop;
        }

        private void PositionCamera()
        {
            demoCamera.orthographicSize = closeView ? CloseViewSize : 32f;
            Vector3 focus = closeView ? new Vector3(meltingMode ? pourOffset : stampOffset, 0f, 0f) : Vector3.zero;
            if (ShowingCutBuffers)
                focus = new Vector3(cutDrawBounds.center.x, 0f, cutDrawBounds.center.z);
            Transform view = demoCamera.transform;
            if (topView)
            {
                view.SetPositionAndRotation(focus + new Vector3(0f, 100f, 0f), Quaternion.Euler(90f, 0f, 0f));
            }
            else
            {
                view.position = focus + new Vector3(58f, 52f, -72f);
                view.LookAt(focus + new Vector3(0f, 5f, 0f));
            }
            if (ShowingCutBuffers && cutView == CutView.Together)
            {
                Vector3 halfSize = cutDrawBounds.extents + Vector3.one * 3f; // 仮の余白。
                Vector3 right = view.right;
                float halfWidth = Mathf.Abs(right.x) * halfSize.x + Mathf.Abs(right.y) * halfSize.y
                    + Mathf.Abs(right.z) * halfSize.z;
                demoCamera.orthographicSize = Mathf.Max(demoCamera.orthographicSize, halfWidth / demoCamera.aspect);
            }
        }

        private void CreateParticleGeometry()
        {
            // The individual spheres are small even in the close-up. Smooth normals
            // retain their shading with only 168 triangles per instance.
            const int segments = 12;
            const int latitudeSteps = 8;
            var vertices = new Vector3[2 + (latitudeSteps - 1) * segments];
            var indices = new int[6 * segments * (latitudeSteps - 1)];
            vertices[0] = Vector3.up;
            vertices[vertices.Length - 1] = Vector3.down;
            for (int ring = 1; ring < latitudeSteps; ring++)
            {
                float polar = ring * Mathf.PI / latitudeSteps;
                float radius = Mathf.Sin(polar);
                float y = Mathf.Cos(polar);
                for (int segment = 0; segment < segments; segment++)
                {
                    float angle = segment * 2f * Mathf.PI / segments;
                    vertices[1 + (ring - 1) * segments + segment] =
                        new Vector3(radius * Mathf.Cos(angle), y, radius * Mathf.Sin(angle));
                }
            }

            int index = 0;
            for (int segment = 0; segment < segments; segment++)
            {
                int next = (segment + 1) % segments;
                AddTriangle(0, 1 + next, 1 + segment);
                for (int ring = 0; ring < latitudeSteps - 2; ring++)
                {
                    int a = 1 + ring * segments + segment;
                    int b = 1 + ring * segments + next;
                    AddTriangle(a, b, a + segments);
                    AddTriangle(b, b + segments, a + segments);
                }
                int bottom = 1 + (latitudeSteps - 2) * segments;
                AddTriangle(bottom + segment, bottom + next, vertices.Length - 1);
            }

            void AddTriangle(int a, int b, int c)
            {
                indices[index++] = a;
                indices[index++] = b;
                indices[index++] = c;
            }

            indexCount = indices.Length;
            sphereVertices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, vertices.Length, sizeof(float) * 3);
            sphereVertices.SetData(vertices);
            sphereIndices = new GraphicsBuffer(GraphicsBuffer.Target.Index, indexCount, sizeof(int));
            sphereIndices.SetData(indices);

            waxMaterial = new Material(particleShader) { enableInstancing = true };
            particleProperties = new MaterialPropertyBlock();
            particleProperties.SetBuffer("_WaxPositions", fluid.Positions);
            particleProperties.SetBuffer("_WaxRedUnits", fluid.RedUnits);
            particleProperties.SetColor("_WaxRed", WaxParticleColor.Red);
            particleProperties.SetColor("_WaxGold", WaxParticleColor.Gold);
            particleProperties.SetFloat("_WaxColorUnitInverse", 1f / WaxParticleColor.Units);
            particleProperties.SetBuffer("_SphereVertices", sphereVertices);
            particleProperties.SetFloat("_VisualRadius", VisualRadius);
        }

        private void DrawParticles()
        {
            if (fluid.Count == 0)
            {
                return;
            }
            var parameters = new RenderParams(waxMaterial)
            {
                camera = demoCamera,
                worldBounds = ShowingCutBuffers ? cutDrawBounds : new Bounds(new Vector3(0f, 21f, 0f), new Vector3(64f, 44f, 64f)),
                matProps = particleProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderPrimitivesIndexed(parameters, MeshTopology.Triangles, sphereIndices, indexCount, 0, ShowingCutBuffers ? cutDrawCount : fluid.Count);
        }

        private void ReleaseResources()
        {
            meltingStage?.Dispose();
            meltingStage = null;
            surfaceRenderer?.Dispose();
            surfaceRenderer = null;
            densityRenderer?.Dispose();
            densityRenderer = null;
            cutPositions?.Release();
            cutColors?.Release();
            cutGlitter?.Release();
            cutBubbles?.Release();
            cutPositions = cutColors = cutGlitter = cutBubbles = null;
            fluid?.Dispose();
            fluid = null;
            sphereVertices?.Dispose();
            sphereVertices = null;
            sphereIndices?.Dispose();
            sphereIndices = null;
            Destroy(waxMaterial);
            Destroy(trayMaterial);
            Destroy(stampMaterial);
            Destroy(bubbleMaterial);
        }
    }
}
