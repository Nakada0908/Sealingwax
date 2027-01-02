using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    // Runtime stage, camera, particle rendering and resource cleanup.
    public sealed partial class WaxFluidDemo
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int WaxPositionsId = Shader.PropertyToID("_WaxPositions");
        private static readonly int WaxColorUnitsId = Shader.PropertyToID("_WaxColorUnits");
        private static readonly int WaxColorUnitInverseId = Shader.PropertyToID("_WaxColorUnitInverse");
        private static readonly int SphereVerticesId = Shader.PropertyToID("_SphereVertices");
        private static readonly int VisualRadiusId = Shader.PropertyToID("_VisualRadius");
        private static readonly int ParticleTransformId = Shader.PropertyToID("_ParticleTransform");
        private static readonly int UseParticleTransformId = Shader.PropertyToID("_UseParticleTransform");

        private static readonly Bounds DefaultDrawBounds = new(new Vector3(-21f, 26f, 12f), new Vector3(106f, 56f, 88f));

        private Bounds ActiveDrawBounds
        {
            get
            {
                if (fluid == null || !activeLayout.HasAnyFunctionalMarker) return DefaultDrawBounds;
                Bounds bounds = DefaultDrawBounds;
                Vector3 pad = Vector3.one * 20f;
                bounds.Encapsulate(fluid.ActiveGridMin - pad);
                bounds.Encapsulate(fluid.ActiveGridMax + pad);
                return bounds;
            }
        }

        private const float RimFadeStartGap = 3.5f;
        private const float RimFadeEndGap = 0.5f;
        private int rimTrialId = 1;
        private int rimPressId;
        private int rimCurrentPressId;
        private int rimObservationMask;
        private (string name, int bit)? rimPendingPoint;
        private float rimLiftAt = -1f;
        private readonly List<WaxInteractTargetVolume> firstPersonTargetVolumes = new(6);

        internal static float PressedRimFade(float gap)
            => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RimFadeStartGap, RimFadeEndGap, gap));

        internal static bool ShouldUseDensityRaymarch(bool useDensityRaymarch, Camera camera)
            => useDensityRaymarch && camera != null;

        internal static (bool surfaceEnabled, bool densityEnabled) ResolveSurfaceRenderers(
            bool surfaceMode, bool useDensityRaymarch, Camera camera, bool isActiveAndEnabled)
        {
            bool canUseDensityRaymarch = ShouldUseDensityRaymarch(useDensityRaymarch, camera);
            bool surfaceEnabled = surfaceMode && !canUseDensityRaymarch && isActiveAndEnabled;
            bool densityEnabled = surfaceMode && canUseDensityRaymarch && isActiveAndEnabled;
            return (surfaceEnabled, densityEnabled);
        }

        private bool CanShowImprint => !meltingMode && !DoublePressActive && fluid.ReheatSide == 0;
        private bool HasFinishedImprint => fullPressAt >= 0f && CanShowImprint;
        private bool HasReleasedImprint => !pressed && !releasing && HasFinishedImprint;

        private bool ShouldShowWorldStirrer =>
            !IsAtelierRealPlayUiTarget || !SpoonOverFurnace || stirring || manualStirring;

        private bool framingMould;
        private bool ShouldFrameMould => meltingMode && !closeView && !focusFinishedTray && !ShowingCutBuffers
            && (spoonStationMotion.Station == WaxSpoonStation.Mould || productState?.CastSession != null);

        private void UpdateTrialPresentation()
        {
            if (IsEncyclopediaPreviewActive)
                return;
            bool stampVisible = !meltingMode && showHead;
            if (stamp.activeSelf != stampVisible) stamp.SetActive(stampVisible);
            workbenchStage?.Update(fluid.BaseKind, fluid.Furnace,
                meltingMode && beadMelting.Heating);
            UpdateMouldPlate();
            bool blendingOpen = IsBlendingScreenOpen;
            workbenchStage?.UpdatePlayerAvatar(playerPosition);
            workbenchStage?.SetPlayerAvatarVisible(!IsFirstPersonMode && !blendingOpen);
            workbenchStage?.SetZonesVisible(WaxEnvironmentLayout.ShouldShowZones(playMode.Current));
            // 実プレイの炉上では、使用中だけ攪拌道具をボウルに表示する。
            meltingStage.Update(meltingMode, beadMelting, dropPointXZ, selectingDropPosition, ShouldShowWorldStirrer);
            SyncSpoonLoadingOverlay();
            if (blendingOpen != cameraConfiguredForBlending)
            {
                if (playMode.IsSeatedFirstPerson)
                {
                    if (blendingOpen) EnterSeatedBlendingCamera();
                    else ExitSeatedBlendingCamera();
                }
                cameraConfiguredForBlending = blendingOpen;
                PositionCamera();
            }
            if (playMode.IsSeatedFirstPerson)
            {
                AdvanceSeatedStepCamera(Time.unscaledDeltaTime);
                if (blendingOpen) PositionCamera();
                else UpdateFirstPersonCameraAndTarget();
            }
            else if (!blendingOpen)
            {
                if (IsFirstPersonMode) UpdateFirstPersonCameraAndTarget();
                else if ((closeView && meltingMode) || framingMould != ShouldFrameMould) PositionCamera();
            }
            // 密度レイマーチは平行投影・透視投影の双方に対応する。無効時のみ表面描画へフォールバックする。
            var (surfaceEnabled, densityEnabled) = ResolveSurfaceRenderers(
                surfaceMode, useDensityRaymarch, demoCamera, isActiveAndEnabled);
            surfaceRenderer.Enabled = surfaceEnabled;
            densityRenderer.Enabled = densityEnabled;
            densityRenderer.CaptureRimDiagnostics = logRimDiagnostics && rimCurrentPressId > 0
                && (rimObservationMask & 16) == 0;
            UpdateImprintPresentation();
            SyncFinishedPieceWorkspace();
            if (densityRenderer.Enabled)
            {
                densityRenderer.UseMatteRim = matteRim;
                densityRenderer.SetFinish(surfaceRenderer.Gloss, surfaceRenderer.Rim, surfaceRenderer.Relief);
            }
        }

        private void QueueRimObservation(string point, int bit)
        {
            if (!logRimDiagnostics || rimCurrentPressId == 0 || (rimObservationMask & bit) != 0) return;
            rimPendingPoint = (point, bit);
        }

        private void FlushRimObservation()
        {
            if (rimPendingPoint is not { } point) return;
            rimPendingPoint = null;
            LogRimObservation(point.name, point.bit);
        }

        private void LogRimObservation(string point, int bit)
        {
            if (!logRimDiagnostics || rimCurrentPressId == 0 || (rimObservationMask & bit) != 0) return;
            rimObservationMask |= bit;
            var gpu = densityRenderer.Enabled && densityRenderer.CaptureRimDiagnostics
                ? densityRenderer.ReadRimDiagnostics() : null;
            Vector2[] outline = gpu?.outline;
            Vector4[] heights = gpu?.heights;
            int outlineMissing = -1, heightMissing = -1;
            string outlineAngles = "n/a", outlineFit = "n/a", heightAngles = "n/a", heightFit = "n/a";
            float outlineMax = float.NaN, heightWeight = float.NaN, heightMax = float.NaN;
            if (outline != null)
            {
                outlineMissing = 0;
                outlineMax = 0f;
                var angles = new System.Collections.Generic.List<string>();
                for (int i = 0; i < outline.Length; i++)
                {
                    if (outline[i].x <= 0f)
                    {
                        outlineMissing++;
                        angles.Add(FormattableString.Invariant($"{i * 360f / outline.Length:F2}"));
                    }
                    outlineMax = Mathf.Max(outlineMax, Mathf.Abs(outline[i].y - outline[i].x));
                }
                outlineAngles = $"[{string.Join(",", angles)}]";
                outlineFit = outlineMissing == 0 ? "true" : "false";
            }
            if (heights != null)
            {
                heightMissing = 0;
                heightWeight = heightMax = 0f;
                heightFit = heights[0].w >= 0f ? "true" : "false";
                var angles = new System.Collections.Generic.List<string>();
                for (int i = 0; i < heights.Length; i++)
                {
                    if (heights[i].x <= 0f)
                    {
                        heightMissing++;
                        angles.Add(FormattableString.Invariant($"{i * 360f / heights.Length:F2}"));
                    }
                    heightWeight += heights[i].w >= 0f ? heights[i].w : -1f - heights[i].w;
                    heightMax = Mathf.Max(heightMax, Mathf.Abs(heights[i].y));
                }
                heightAngles = $"[{string.Join(",", angles)}]";
            }
            float outlineGate = Mathf.Clamp01(densityRenderer.OutlineSmoothingOverride
                ?? densityRenderer.PressedRimPolishWeight);
            float outlineEffective = outlineGate * Mathf.Clamp(densityRenderer.OutlineSmoothingStrength,
                0f, WaxDensityFieldRenderer.MaxOutlineSmoothingStrength);
            float heightGate = Mathf.Clamp01(densityRenderer.RimHeightSmoothingOverride
                ?? densityRenderer.PressedRimPolishWeight) * Mathf.Clamp(densityRenderer.RimHeightSmoothingStrength,
                0f, WaxDensityFieldRenderer.MaxRimHeightSmoothingStrength);
            if (ShowingCutBuffers && cutDrawCount > 0) heightGate = 0f;
            Debug.Log(
                FormattableString.Invariant($"[ふち観測] trial={rimTrialId} press={rimCurrentPressId} point={point} time_s={simulatedTime:F3} ")
                + FormattableString.Invariant($"pressed={pressed} releasing={releasing} head_y_mm={stampHeight:F3} full_press={fullPressAt >= 0f} ")
                + FormattableString.Invariant($"density_display={densityRenderer.Enabled} cut_particles={ShowingCutBuffers && cutDrawCount > 0} pressed_surface={densityRenderer.PressedSurfaceActiveValue} ")
                + FormattableString.Invariant($"rim_fade={densityRenderer.PressedRimFadeValue:F3} rim_enabled={densityRenderer.UseRimRounding} rim_strength={densityRenderer.RimStrength:F3} ")
                + FormattableString.Invariant($"edge_blur_enabled={densityRenderer.UseEdgePreservingBlur} edge_strength={densityRenderer.EdgePreservationStrength:F3} ")
                + FormattableString.Invariant($"blur_strength={densityRenderer.BlurStrength:F3} polish_enabled={densityRenderer.UsePressedRimPolish} ")
                + FormattableString.Invariant($"polish_gate={densityRenderer.PressedRimPolishWeight:F3} outline_gate={outlineGate:F3} outline_effective={outlineEffective:F3} height_effective={heightGate:F3} ")
                + FormattableString.Invariant($"outline_missing={outlineMissing}/256 outline_missing_deg={outlineAngles} outline_fit={outlineFit} outline_max_mm={outlineMax:F3} ")
                + FormattableString.Invariant($"height_missing={heightMissing}/256 height_missing_deg={heightAngles} height_weight_sum={heightWeight:F2} ")
                + FormattableString.Invariant($"height_fit={heightFit} height_max_mm={heightMax:F3}"), this);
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
            float stampWorldX = activeLayout.WorkMatCenter.x + imprintOffset;
            float stampWorldZ = activeLayout.WorkMatCenter.z;
            densityRenderer.MatteStamp = (pressed || fullPressAt >= 0f) && imprintHeight.HasValue
                ? new Vector4(stampWorldX, imprintHeight.Value, Mathf.Tan(imprintTilt), WaxFluidSimulation.StampRadius)
                : Vector4.zero;
            densityRenderer.MatteStampZ = stampWorldZ;

            float rimFade = 0f;
            if (finished) rimFade = 1f;
            else if (polishedHeight.HasValue)
            {
                // Measure clearance from the final contact plane, using the same tilt as the live head.
                float gap = stampHeight - MinimumStampHeight(imprintTilt);
                rimFade = PressedRimFade(gap);
            }
            densityRenderer.SetPressedSurface(polishedHeight, imprintTilt, stampWorldX, fluid.GrooveWidth, rimFade, stampWorldZ);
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
            workbenchStage = new WaxWorkbenchStage(transform, litShader, activeLayout, hideMarkerRenderers: Application.isPlaying);
            workbenchStage.UpdatePressFrame(fluid.PressFrame);
            workbenchStage.UpdatePlayerAvatar(playerPosition);

            stamp = CreateProp("Grooved Stamp (25 mm; top guide)", PrimitiveType.Cylinder, stampMaterial);
            stamp.transform.localPosition = new Vector3(
                activeLayout.WorkMatCenter.x + stampOffset,
                stampHeight + StampThickness * 0.5f,
                activeLayout.WorkMatCenter.z);
            stamp.transform.localScale = new Vector3(2f * WaxFluidSimulation.StampRadius, StampThickness * 0.5f, 2f * WaxFluidSimulation.StampRadius);
            workbenchStage.AttachStampHandle(stamp.transform, stampMaterial);

            // Mark the groove on top so it is visible from both cameras; collision uses the recessed underside.
            grooveGuide = CreateProp("Groove position (z axis)", PrimitiveType.Cube, trayMaterial).transform;
            grooveGuide.localPosition = Vector3.up * (stampHeight + StampThickness + 0.03f);
            grooveGuide.SetParent(stamp.transform, true);
            UpdateGrooveGuide();
        }

        private void UpdateGrooveGuide()
        {
            grooveGuide.gameObject.SetActive(!fluid.UsesPatternStamp);
            float halfWidth = fluid.GrooveWidth * 0.5f;
            float guideLength = 2f * Mathf.Sqrt(WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius - halfWidth * halfWidth);
            Vector3 parentScale = stamp.transform.localScale;
            grooveGuide.localScale = new Vector3(fluid.GrooveWidth / parentScale.x, 0.06f / parentScale.y, guideLength / parentScale.z);
        }

        private Material MakeLitMaterial(Color color, float smoothness, float metallic)
        {
            var material = new Material(litShader);
            material.SetColor(BaseColorId, color);
            material.SetFloat(SmoothnessId, smoothness);
            material.SetFloat(MetallicId, metallic);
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
            if (IsBlendingScreenOpen && !playMode.IsSeatedFirstPerson)
            {
                // 背景として作業場（調合台ゾーン周辺）を見やすい固定の平行投影視点で表示する。
                demoCamera.orthographic = true;
                demoCamera.orthographicSize = 46f;
                demoCamera.nearClipPlane = 0.1f;
                demoCamera.farClipPlane = 200f;
                Vector3 blendFocus = new(-42f, 0f, 36f);
                demoCamera.transform.position = blendFocus + new Vector3(52f, 48f, -64f);
                demoCamera.transform.LookAt(blendFocus + new Vector3(0f, 4f, 0f));
                return;
            }
            if (IsFirstPersonMode && !IsViewingFinishedTrayInRealPlay)
            {
                demoCamera.orthographic = false;
                demoCamera.fieldOfView = WaxFirstPersonInteractions.FirstPersonFovDegrees;
                demoCamera.nearClipPlane = WaxFirstPersonInteractions.FirstPersonNearClipMm;
                demoCamera.farClipPlane = WaxFirstPersonInteractions.FirstPersonFarClipMm;
                Vector3 eyePosition = playMode.IsSeatedFirstPerson
                    ? transform.TransformPoint(stepCameraInitialized
                        ? stepCamera.CurrentPose.Position
                        : WaxFirstPersonInteractions.SeatedEyeWorldPosition(activeLayout))
                    : WaxFirstPersonInteractions.EyeWorldPosition(firstPersonPosition);
                demoCamera.transform.SetPositionAndRotation(
                    eyePosition,
                    Quaternion.Euler(firstPersonPitch, firstPersonYaw, 0f));
                return;
            }
            demoCamera.orthographic = true;
            demoCamera.nearClipPlane = 0.1f;
            demoCamera.farClipPlane = 200f;
            framingMould = ShouldFrameMould;
            demoCamera.orthographicSize = focusFinishedTray ? 24f : closeView ? CloseViewSize : meltingMode ? 49f : 32f;
            Vector3 matCenter = activeLayout.WorkMatCenter;
            Vector3 focus = focusFinishedTray
                ? FinishedTrayPieceWorldPosition
                : closeView
                ? meltingMode ? fluid.SpoonToWorld.MultiplyPoint3x4(Vector3.zero) : new Vector3(matCenter.x + stampOffset, 0f, matCenter.z)
                : meltingMode ? new Vector3(matCenter.x - 18f, 0f, matCenter.z + 12f) : new Vector3(matCenter.x, 0f, matCenter.z);
            if (framingMould)
            {
                // 型の手前に広がるプレートと注ぎ口を同じ画面に収める。
                float offset = WaxMouldPlateDisplay.FrontOffsetMm * 0.5f;
                focus = activeLayout.MouldPosition + Vector3.back * offset;
                demoCamera.orthographicSize = (offset + 65f) / Mathf.Min(1f, demoCamera.aspect);
                demoCamera.farClipPlane = 300f;
            }
            if (!focusFinishedTray && ShowingCutBuffers)
                focus = new Vector3(cutDrawBounds.center.x, 0f, cutDrawBounds.center.z);
            Transform view = demoCamera.transform;
            if (topView)
            {
                view.SetPositionAndRotation(focus + new Vector3(0f, 100f, 0f), Quaternion.Euler(90f, 0f, 0f));
            }
            else
            {
                // 斜め視点では手前の角がカメラの背後に回らない距離を取る。
                view.position = focus + new Vector3(58f, 52f, -72f) * (framingMould ? 1.5f : 1f);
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

        private void UpdateFirstPersonCameraAndTarget()
        {
            PositionCamera();
            UpdateFirstPersonTargetPrompt();
        }

        private void UpdateFirstPersonTargetPrompt()
        {
            if (!IsFirstPersonMode || IsViewingFinishedTrayInRealPlay
                || demoCamera == null || workbenchStage == null || fluid == null)
            {
                firstPersonTargetPrompt = default;
                return;
            }

            firstPersonTargetVolumes.Clear();
            firstPersonTargetVolumes.Add(new WaxInteractTargetVolume(
                WaxInteractTarget.TrayOrSpoon, workbenchStage.TrayWorldBounds));
            if (meltingMode && meltingStage != null)
            {
                Vector3 spoonCenter = fluid.SpoonToWorld.MultiplyPoint3x4(
                    new Vector3(0f, WaxFluidSimulation.SpoonBaseHeight + 4f, 0f));
                Vector3 spoonSize = new(
                    WaxFluidSimulation.SpoonRadius * 2f + 4f, 12f, WaxFluidSimulation.SpoonRadius * 2f + 4f);
                firstPersonTargetVolumes.Add(new WaxInteractTargetVolume(
                    WaxInteractTarget.TrayOrSpoon, new Bounds(spoonCenter, spoonSize)));
            }
            if (!meltingMode && showHead && stamp != null)
            {
                Vector3 headCenter = transform.TransformPoint(new Vector3(
                    activeLayout.WorkMatCenter.x + stampOffset,
                    stampHeight + 17f,
                    activeLayout.WorkMatCenter.z));
                Vector3 headSize = new(
                    WaxFluidSimulation.StampRadius * 2f + 2f, 36f, WaxFluidSimulation.StampRadius * 2f + 2f);
                firstPersonTargetVolumes.Add(new WaxInteractTargetVolume(
                    WaxInteractTarget.StampHead, new Bounds(headCenter, headSize)));
            }
            firstPersonTargetVolumes.Add(new WaxInteractTargetVolume(
                WaxInteractTarget.WorkMat, workbenchStage.ActiveWorkMatWorldBounds));
            firstPersonTargetVolumes.Add(new WaxInteractTargetVolume(
                WaxInteractTarget.ResetStation, workbenchStage.ResetStationWorldBounds));
            firstPersonTargetVolumes.Add(new WaxInteractTargetVolume(
                WaxInteractTarget.Furnace, workbenchStage.FurnaceWorldBounds));

            Ray aimRay = demoCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            WaxInteractTarget hit = WaxFirstPersonInteractions.RaycastTarget(aimRay, firstPersonTargetVolumes);
            firstPersonTargetPrompt = WaxFirstPersonInteractions.ResolvePrompt(hit, CaptureFirstPersonInteractContext());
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
            particleProperties.SetBuffer(WaxPositionsId, fluid.Positions);
            particleProperties.SetBuffer(WaxColorUnitsId, fluid.ColorUnits);
            particleProperties.SetFloat(WaxColorUnitInverseId, 1f / WaxParticleColor.Units);
            particleProperties.SetBuffer(SphereVerticesId, sphereVertices);
            particleProperties.SetFloat(VisualRadiusId, VisualRadius * fluid.ParticleSpacing / WaxFluidSimulation.Spacing);
            particleProperties.SetFloat(UseParticleTransformId, 0f);
            overlayParticleProperties = new MaterialPropertyBlock();
            overlayParticleProperties.SetBuffer(WaxPositionsId, fluid.Positions);
            overlayParticleProperties.SetBuffer(WaxColorUnitsId, fluid.ColorUnits);
            overlayParticleProperties.SetFloat(WaxColorUnitInverseId, 1f / WaxParticleColor.Units);
            overlayParticleProperties.SetBuffer(SphereVerticesId, sphereVertices);
            overlayParticleProperties.SetFloat(VisualRadiusId, VisualRadius * fluid.ParticleSpacing / WaxFluidSimulation.Spacing);
            overlayParticleProperties.SetFloat(UseParticleTransformId, 1f);
        }

        private void DrawParticles()
        {
            if (fluid.Count == 0)
            {
                return;
            }
            bool hasGlue = ShowingCutBuffers
                ? cutResult.HasGlue : fluid.HasGlue;
            waxMaterial.renderQueue = hasGlue ? (int)UnityEngine.Rendering.RenderQueue.Transparent : -1;
            var parameters = new RenderParams(waxMaterial)
            {
                camera = demoCamera,
                worldBounds = ShowingCutBuffers ? cutDrawBounds : ActiveDrawBounds,
                matProps = particleProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderPrimitivesIndexed(parameters, MeshTopology.Triangles, sphereIndices, indexCount, 0, ShowingCutBuffers ? cutDrawCount : fluid.Count);
        }

        private void DrawOverlayWaxParticles()
        {
            if (!IsMeltEnlargedViewActive
                || spoonLoadingOverlay == null
                || !spoonLoadingOverlay.IsVisible
                || fluid == null
                || fluid.Count == 0
                || waxMaterial == null
                || overlayParticleProperties == null)
            {
                return;
            }
            Camera overlayCamera = spoonLoadingOverlay.OverlayCamera;
            if (overlayCamera == null || spoonLoadingOverlay.SpoonStageRoot == null || spoonLoadingOverlay.RigRoot == null)
                return;

            Matrix4x4 particleToOverlay = spoonLoadingOverlay.SpoonStageLocalToWorld * fluid.SpoonToWorld.inverse;
            overlayParticleProperties.SetMatrix(ParticleTransformId, particleToOverlay);
            overlayParticleProperties.SetFloat(UseParticleTransformId, 1f);
            waxMaterial.renderQueue = fluid.HasGlue ? (int)UnityEngine.Rendering.RenderQueue.Transparent : -1;
            var parameters = new RenderParams(waxMaterial)
            {
                camera = overlayCamera,
                layer = WaxPreviewOverlay.PreviewLayer,
                worldBounds = new Bounds(spoonLoadingOverlay.RigRoot.position, Vector3.one * 2000f),
                matProps = overlayParticleProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderPrimitivesIndexed(parameters, MeshTopology.Triangles, sphereIndices, indexCount, 0, fluid.Count);
        }

        private void ReleaseResources()
        {
            spoonLoadingOverlay?.Dispose();
            spoonLoadingOverlay = null;
            playCanvasUi?.Dispose();
            playCanvasUi = null;
            workbenchStage?.Dispose();
            workbenchStage = null;
            meltingStage?.Dispose();
            meltingStage = null;
            surfaceRenderer?.Dispose();
            surfaceRenderer = null;
            densityRenderer?.Dispose();
            densityRenderer = null;
            finishedPieceWorkspace?.Dispose();
            finishedPieceWorkspace = null;
            cutPositions?.Release();
            cutColors?.Release();
            cutGlitter?.Release();
            cutBubbles?.Release();
            cutPositions = cutColors = cutGlitter = cutBubbles = null;
            fluid?.Dispose();
            fluid = null;
            WaxStampHead.DestroyGenerated(generatedSnowflakeHead);
            generatedSnowflakeHead = snowflakeHead = null;
            WaxStampHead.DestroyGenerated(generatedPatternHead);
            generatedPatternHead = patternHead = null;
            loadedPatternHeadId = null;
            sphereVertices?.Dispose();
            sphereVertices = null;
            sphereIndices?.Dispose();
            sphereIndices = null;
            overlayParticleProperties = null;
            CoreUtils.Destroy(waxMaterial);
            waxMaterial = null;
            CoreUtils.Destroy(trayMaterial);
            trayMaterial = null;
            CoreUtils.Destroy(stampMaterial);
            stampMaterial = null;
            CoreUtils.Destroy(bubbleMaterial);
            bubbleMaterial = null;
            ReleaseEncyclopediaPreviewResources();
            ReleaseInventoryResources();
        }
    }
}
