using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // All melting props are created at runtime; no scene or prefab edits are required.
    internal sealed class WaxMeltingStage : IDisposable
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");

        // ビーズの見た目用物理。単位は mm、秒。摩擦と反発は手触りに合わせて調整できる。
        private const float BeadContactRingRadius = 11f;
        private const float BeadRadius = 4.8f;
        internal const float BeadBaseDiameterMm = 2f * BeadRadius;
        internal const float MaxDropRadius = WaxFluidSimulation.SpoonRadius - BeadRadius;
        private const float DropJitterRadius = 1.5f;
        private const float DropMarkerHeightOffset = 0.35f;
        private const float BeadGravity = 140f;
        private const float BeadFloorFriction = 0.65f;
        private const float BeadRestitution = 0.12f;
        private const float BeadPairRestitution = 0.08f;
        private const float BeadRestSpeed = 0.4f;
        private const float BeadFloorSlopeSample = 0.25f;
        private const float BeadDropDuration = 3f;
        private readonly GameObject root;
        private readonly MeshRenderer[] beads = new MeshRenderer[WaxBeadMelting.MaximumBeads];
        private readonly MeshFilter[] beadFilters = new MeshFilter[WaxBeadMelting.MaximumBeads];
        private readonly WaxBeadShapeMeshes beadShapes;
        private readonly int[] displayedRemaining = new int[WaxBeadMelting.MaximumBeads];
        private int displayedContained;
        private Matrix4x4? displayedSpoonPose;
        private Vector3? displayedStirrerTip;
        private WaxStirrerShape? displayedStirrerShape;
        private readonly Vector3[] beadContacts = new Vector3[WaxBeadMelting.MaximumBeads];
        private readonly Vector3[] beadNormals = new Vector3[WaxBeadMelting.MaximumBeads];
        private readonly Vector3[] beadCenters = new Vector3[WaxBeadMelting.MaximumBeads];
        private readonly Vector3[] beadVelocities = new Vector3[WaxBeadMelting.MaximumBeads];
        private readonly bool[] beadPlacementLocked = new bool[WaxBeadMelting.MaximumBeads];
        private bool beadDropActive;
        private float beadDropElapsed;
        private bool beadPositionsDirty;
        private readonly Vector3[] particleOffsets;
        private readonly Vector4[] emission;
        private readonly Vector3Int[] emissionColors;
        private readonly Vector3Int[] emissionGlitter;
        private readonly uint[] emissionKinds;
        private readonly WaxFluidSimulation fluid;
        private readonly Material spoonMaterial;
        private readonly Material spoonFerruleMaterial;
        private readonly Material spoonWoodMaterial;
        private readonly Material beadMaterial;
        private readonly Material dropMarkerMaterial;
        private readonly GameObject dropMarker;
        private readonly MaterialPropertyBlock[] beadProperties = new MaterialPropertyBlock[WaxBeadMelting.MaximumBeads];
        private readonly Vector3Int[] displayedBeadColors = new Vector3Int[WaxBeadMelting.MaximumBeads];
        private readonly bool[] displayedBeadColorSet = new bool[WaxBeadMelting.MaximumBeads];
        private readonly Mesh spoonMesh;
        private readonly GameObject standardBowl;
        private WaxSpoonSurface bowlSurface;
        private WaxBeadSeating beadSeating;
        private float beadFitScale = 1f;
        private bool useBowlSeating;
        private readonly Vector3[] beadDisplayPositions = new Vector3[WaxBeadMelting.MaximumBeads];
        private readonly Vector3[] beadDisplayScales = new Vector3[WaxBeadMelting.MaximumBeads];
        private readonly GameObject standardHandle;
        private GameObject spoonModel;
        private readonly MeshFilter filmFilter;
        private readonly MeshRenderer filmRenderer;
        private Mesh filmMesh;
        private Material filmMaterial;
        private WaxSpoonFilm displayedFilm;
        private readonly Transform stirrer;
        private readonly GameObject stirrerRod;
        private readonly GameObject stirrerSpatula;
        private GameObject spatulaModel;
        private Transform playSpatula;
        private bool playSpatulaInserted;
        private Vector2 spatulaScreenTip;
        private Vector2 spatulaScreenGrip;
        private float spatulaHitRadius;
        // 仮: 棒の円運動半径 (mm)。液面の底付近を通す。
        private const float StirringOrbitRadius = 8f;
        private float stirringPhase;
        private Vector3 stirrerTip;
        private bool stirrerMovedManually;

        internal Mesh SpoonMesh => spoonMesh;
        internal WaxSpoonSurface BowlSurface => bowlSurface ??= WaxSpoonSurface.Measure(root.transform, spoonModel ?? standardBowl);
        internal string DisplayedSpoonId { get; private set; } = WaxSpoonModelCatalog.DefaultId;
        private WaxBeadSeating BeadSeating => beadSeating ??= new WaxBeadSeating(
            root.transform, spoonModel ?? standardBowl, spoonModel == null ? null : BowlSurface);
        internal bool UseBowlSeating
        {
            get => useBowlSeating;
            set
            {
                if (useBowlSeating == value) return;
                useBowlSeating = value;
                beadPositionsDirty = true;
            }
        }
        internal bool StirrerVisible => stirrer.gameObject.activeSelf || (PlaySpatulaVisible && playSpatulaInserted);
        internal bool PlaySpatulaVisible => playSpatula != null && playSpatula.gameObject.activeInHierarchy;
        internal Vector2 PlaySpatulaScreenCenter => (spatulaScreenTip + spatulaScreenGrip) * 0.5f;
        internal Vector3 StirrerTipLocal => stirrerTip;
        internal float StirrerPlaneLocalY => StirrerTipY(0f);
        internal Transform BeadTransform(int bead) => beads[bead].transform;
        internal Vector3 SpoonLabelWorldPosition => fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(29f, 18.5f, 0f));
        internal Mesh BeadMesh(int bead) => beadFilters[bead].sharedMesh;
        internal Vector3 BeadDisplayPosition(int bead) => beadDisplayPositions[bead];
        internal Vector3 BeadDisplayScale(int bead) => beadDisplayScales[bead];
        internal WaxBeadModels BeadModels { get; }
        internal void ApplyBeadProperties(int bead, MeshRenderer renderer) => renderer.SetPropertyBlock(beadProperties[bead]);
        internal bool BeadActive(int bead) => beads[bead].gameObject.activeSelf;

        internal WaxMeltingStage(Transform parent, Shader litShader, WaxFluidSimulation fluid, WaxBeadModels beadModels = null)
        {
            this.fluid = fluid;
            BeadModels = beadModels ?? new WaxBeadModels();
            root = new GameObject("溶かす試験");
            root.transform.SetParent(parent, false);
            spoonMaterial = new Material(litShader);
            spoonMaterial.SetColor(BaseColorId, new Color(0.64f, 0.68f, 0.72f));
            spoonMaterial.SetFloat(MetallicId, 0.68f);
            spoonMaterial.SetFloat(SmoothnessId, 0.62f);
            spoonFerruleMaterial = new Material(litShader);
            spoonFerruleMaterial.SetColor(BaseColorId, new Color(0.80f, 0.58f, 0.26f));
            spoonFerruleMaterial.SetFloat(MetallicId, 0.55f);
            spoonFerruleMaterial.SetFloat(SmoothnessId, 0.55f);
            spoonWoodMaterial = new Material(litShader);
            spoonWoodMaterial.SetColor(BaseColorId, new Color(0.46f, 0.26f, 0.14f));
            spoonWoodMaterial.SetFloat(MetallicId, 0.0f);
            spoonWoodMaterial.SetFloat(SmoothnessId, 0.35f);
            beadMaterial = new Material(litShader);
            beadMaterial.SetColor(BaseColorId, Color.white);
            beadMaterial.SetFloat(SmoothnessId, 0.3f);
            dropMarkerMaterial = new Material(litShader);
            dropMarkerMaterial.SetColor(BaseColorId, new Color(0.55f, 0.78f, 0.82f));
            dropMarkerMaterial.SetFloat(SmoothnessId, 0.4f);

            spoonMesh = CreateSpoonMesh();
            (standardBowl, standardHandle) = CreateStandardSpoonVisual(
                root.transform, spoonMesh, spoonMaterial, spoonFerruleMaterial, spoonWoodMaterial);
            var coating = new GameObject("スプーン内面の薄膜", typeof(MeshFilter), typeof(MeshRenderer));
            coating.transform.SetParent(root.transform, false);
            filmFilter = coating.GetComponent<MeshFilter>();
            filmRenderer = coating.GetComponent<MeshRenderer>();
            coating.SetActive(false);

            dropMarker = CreateProp("投入位置マーカー", PrimitiveType.Cylinder, dropMarkerMaterial);
            dropMarker.transform.localScale = new Vector3(1.2f, 0.15f, 1.2f);
            dropMarker.transform.localPosition = new Vector3(0f, Floor(0f, 0f) + DropMarkerHeightOffset, 0f);
            stirrer = new GameObject("混ぜ道具").transform;
            stirrer.SetParent(root.transform, false);
            stirrerRod = CreateProp("かき混ぜ棒", PrimitiveType.Cylinder, spoonMaterial);
            stirrerRod.transform.SetParent(stirrer, false);
            // 仮: 棒の見た目の直径は 2.1 mm（1.4 mm の 1.5 倍）。影響範囲はソルバー側で設定する。
            stirrerRod.transform.localScale = new Vector3(2.1f, WaxFluidSimulation.StirrerLength * 0.5f, 2.1f);
            // へら: 薄い箱（Cube）で厚み 1.6 mm（X）× 長さ 12 mm（Y）× 幅 11 mm（Z）。Z がカーネルの幅方向と一致。
            stirrerSpatula = CreateProp("へら", PrimitiveType.Cube, spoonMaterial);
            stirrerSpatula.transform.SetParent(stirrer, false);
            stirrerSpatula.transform.localScale = new Vector3(
                WaxFluidSimulation.SpatulaFlatRadius * 2f,
                WaxFluidSimulation.StirrerLength,
                WaxFluidSimulation.SpatulaSideRadius * 2f);
            UpdateStirrerVisual();
            ResetTools();

            for (int bead = 0; bead < beads.Length; bead++)
            {
                float angle = 2f * Mathf.PI * bead / beads.Length;
                float x = Mathf.Cos(angle) * BeadContactRingRadius;
                float z = Mathf.Sin(angle) * BeadContactRingRadius;
                beadContacts[bead] = new Vector3(x, Floor(BeadContactRingRadius), z);
                beadNormals[bead] = new Vector3(-2f * WaxFluidSimulation.SpoonCurvature * x, 1f,
                    -2f * WaxFluidSimulation.SpoonCurvature * z).normalized;
                beadCenters[bead] = beadContacts[bead] + BeadRadius * beadNormals[bead];
                beads[bead] = CreateProp($"ビーズ {bead + 1}", PrimitiveType.Sphere, beadMaterial).GetComponent<MeshRenderer>();
                beadFilters[bead] = beads[bead].GetComponent<MeshFilter>();
                beadProperties[bead] = new MaterialPropertyBlock();
                beads[bead].gameObject.SetActive(false);
            }
            beadShapes = new WaxBeadShapeMeshes(beadFilters[0].sharedMesh);
            Mesh defaultOctagonMesh = beadShapes.Get(WaxShopCatalog.ShapeId);
            for (int bead = 0; bead < beads.Length; bead++)
                beadFilters[bead].sharedMesh = defaultOctagonMesh;
            particleOffsets = CreateParticleOffsets();
            emission = new Vector4[particleOffsets.Length];
            emissionColors = new Vector3Int[particleOffsets.Length];
            emissionGlitter = new Vector3Int[particleOffsets.Length];
            emissionKinds = new uint[particleOffsets.Length];
            root.SetActive(false);
        }

        internal void ApplySpoonModel(WaxSpoonModelDefinition model)
        {
            bowlSurface = null;
            beadSeating = null;
            beadPositionsDirty = true;
            if (spoonModel != null)
            {
                spoonModel.SetActive(false);
                UnityEngine.Rendering.CoreUtils.Destroy(spoonModel);
            }

            // 薄膜・ビーズ・攪拌道具は従来どおり root のローカル座標で描く。
            spoonModel = model == null || model == WaxSpoonModelCatalog.Default
                ? null : TryInstantiateModel(model, root.transform);
            beadFitScale = spoonModel == null ? 1f : WaxBeadSeating.FitScale(model.Id);
            DisplayedSpoonId = spoonModel == null ? WaxSpoonModelCatalog.DefaultId : model.Id;
            standardBowl.SetActive(spoonModel == null);
            standardHandle.SetActive(spoonModel == null);
        }

        internal static (GameObject bowl, GameObject handle) CreateStandardSpoonVisual(
            Transform parent,
            Mesh bowlMesh,
            Material metalMaterial,
            Material ferruleMaterial,
            Material woodMaterial)
        {
            var bowl = new GameObject("スプーンの内面", typeof(MeshFilter), typeof(MeshRenderer));
            bowl.transform.SetParent(parent, false);
            bowl.GetComponent<MeshFilter>().sharedMesh = bowlMesh;
            bowl.GetComponent<MeshRenderer>().sharedMaterial = metalMaterial;

            var handle = new GameObject("スプーンの柄");
            Transform spoonHandle = handle.transform;
            spoonHandle.SetParent(parent, false);
            spoonHandle.localPosition = new Vector3(WaxFluidSimulation.SpoonRadius, Floor(WaxFluidSimulation.SpoonRadius) - 0.3f, 0f);
            spoonHandle.localRotation = Quaternion.Euler(0f, 0f, 14f);

            GameObject neck = CreatePropOn(spoonHandle, "スプーンの首", PrimitiveType.Cube, metalMaterial);
            neck.transform.localPosition = new Vector3(3.4f, 0f, 0f);
            neck.transform.localScale = new Vector3(7.2f, 1.1f, 3.0f);

            GameObject ferrule = CreatePropOn(spoonHandle, "スプーンの口金", PrimitiveType.Cylinder, ferruleMaterial);
            ferrule.transform.localPosition = new Vector3(8.0f, 0f, 0f);
            ferrule.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            ferrule.transform.localScale = new Vector3(4.2f, 1.3f, 4.2f);

            GameObject grip = CreatePropOn(spoonHandle, "スプーンの木柄", PrimitiveType.Cylinder, woodMaterial);
            grip.transform.localPosition = new Vector3(15.1f, 0f, 0f);
            grip.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            grip.transform.localScale = new Vector3(5.4f, 6.0f, 5.4f);

            GameObject pommel = CreatePropOn(spoonHandle, "スプーンの柄頭", PrimitiveType.Sphere, woodMaterial);
            pommel.transform.localPosition = new Vector3(21.1f, 0f, 0f);
            pommel.transform.localScale = new Vector3(5.4f, 5.4f, 5.4f);

            return (bowl, handle);
        }

        internal static GameObject TryInstantiateModel(WaxSpoonModelDefinition model, Transform parent)
        {
            GameObject instance = null;
            try
            {
                var prefab = Resources.Load<GameObject>(model.ResourcePath);
                if (prefab == null || prefab.GetComponentInChildren<MeshRenderer>() == null ||
                    prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh == null)
                {
                    Debug.LogWarning($"[道具モデル] {model.ResourcePath} を読み込めないため標準形状を表示します。");
                    return null;
                }

                instance = UnityEngine.Object.Instantiate(prefab, parent, false);
                instance.transform.SetLocalPositionAndRotation(model.OffsetMm, model.Rotation);
                instance.transform.localScale = Vector3.one * 1000f;
                foreach (var collider in instance.GetComponentsInChildren<Collider>(true))
                    collider.enabled = false;
                return instance;
            }
            catch (Exception error)
            {
                if (instance != null)
                {
                    instance.SetActive(false);
                    UnityEngine.Rendering.CoreUtils.Destroy(instance);
                }
                Debug.LogWarning($"[道具モデル] {model.ResourcePath} の読み込みに失敗したため標準形状を表示します。{error.Message}");
                return null;
            }
        }

        internal void SetFilm(WaxSpoonFilm film)
        {
            if (ReferenceEquals(displayedFilm, film)) return;
            displayedFilm = film;
            // Destroy is deferred until the end of the frame; detach the old resources first.
            filmFilter.sharedMesh = null;
            filmRenderer.sharedMaterial = null;
            if (filmMesh != null) UnityEngine.Object.Destroy(filmMesh);
            if (filmMaterial != null) UnityEngine.Object.Destroy(filmMaterial);
            filmMesh = null;
            filmMaterial = null;
            filmRenderer.gameObject.SetActive(false);
            if (film == null) return;

            const int rings = 18;
            const int segments = 64;
            var vertices = new List<Vector3> { new(0f, Floor(0f) + 0.12f, 0f) };
            float[] marbleSamples = film.Colors.Length > 1 ? WaxSpoonFilm.BuildMarbleSamples(film.MarbleSeed) : null;
            var colors = new List<Color> { WaxSpoonFilm.SampleMarbleLinearColor(film, 0f, 0f, marbleSamples) };
            for (int ring = 1; ring <= rings; ring++)
            for (int segment = 0; segment < segments; segment++)
            {
                float angle = segment * 2f * Mathf.PI / segments;
                float x = WaxFluidSimulation.SpoonRadius * ring / rings * Mathf.Cos(angle);
                float z = WaxFluidSimulation.SpoonRadius * ring / rings * Mathf.Sin(angle);
                vertices.Add(new Vector3(x, Floor(x, z) + 0.12f, z));
                colors.Add(WaxSpoonFilm.SampleMarbleLinearColor(film, x / WaxFluidSimulation.SpoonRadius,
                    z / WaxFluidSimulation.SpoonRadius, marbleSamples));
            }
            var triangles = new List<int>();
            for (int segment = 0; segment < segments; segment++)
                AddFilmTriangle(triangles, 0, 1 + (segment + 1) % segments, 1 + segment);
            for (int ring = 1; ring < rings; ring++)
            for (int segment = 0; segment < segments; segment++)
            {
                int a = 1 + (ring - 1) * segments + segment;
                int b = 1 + (ring - 1) * segments + (segment + 1) % segments;
                int c = a + segments;
                int d = b + segments;
                AddFilmTriangle(triangles, a, b, c);
                AddFilmTriangle(triangles, b, d, c);
            }
            filmMesh = new Mesh { name = "スプーン内面の蝋膜" };
            filmMesh.SetVertices(vertices);
            filmMesh.SetColors(colors);
            filmMesh.SetTriangles(triangles, 0);
            filmMesh.RecalculateNormals();
            filmMesh.RecalculateBounds();
            filmMaterial = new Material(Resources.Load<Shader>("WaxSpoonFilm"));
            filmMaterial.SetFloat(SmoothnessId, 0.3f);
            filmFilter.sharedMesh = filmMesh;
            filmRenderer.sharedMaterial = filmMaterial;
            filmRenderer.gameObject.SetActive(true);
        }

        private static void AddFilmTriangle(List<int> triangles, int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }

        internal static bool IsWithinSpoonBowl(Vector2 localXZ)
            => float.IsFinite(localXZ.x) && float.IsFinite(localXZ.y)
                && localXZ.magnitude <= WaxFluidSimulation.SpoonRadius;

        internal static Vector2 ClampDropPoint(Vector2 localXZ)
            => Vector2.ClampMagnitude(localXZ, MaxDropRadius);

        internal Mesh ResolveBeadMeshForShape(string shapeId, out float smoothness)
        {
            shapeId = WaxShopCatalog.NormalizeShapeId(shapeId);
            var master = BeadModels.Get(shapeId);
            smoothness = master.Mesh != null ? master.Smoothness : 0.3f;
            return master.Mesh != null ? master.Mesh : beadShapes.Get(shapeId);
        }

        internal bool PlaceBeadAt(WaxBeadMelting melting, int bead, Vector2 localXZ)
        {
            if (melting == null || !melting.HasBatch || bead < 0 || bead >= melting.ActiveBeadCount)
                return false;
            if (!IsWithinSpoonBowl(localXZ)) return false;

            Vector2 clamped = ClampDropPoint(localXZ);
            Vector3 normal = FloorNormal(clamped.x, clamped.y);
            float y = Floor(clamped.x, clamped.y) + BeadRadius / normal.y;
            float minDistSq = (2f * BeadRadius) * (2f * BeadRadius);
            int count = melting.ActiveBeadCount;
            for (int other = 0; other < count; other++)
            {
                if (other == bead) continue;
                if (melting.HasTrayBeads && melting.RemainingParticles(other) == 0) continue;
                Vector3 otherCenter = beadCenters[other];
                float dx = clamped.x - otherCenter.x;
                float dz = clamped.y - otherCenter.z;
                float horizSq = dx * dx + dz * dz;
                if (horizSq < minDistSq)
                    y = Mathf.Max(y, otherCenter.y + Mathf.Sqrt(minDistSq - horizSq));
            }
            beadCenters[bead] = new Vector3(clamped.x, y, clamped.y);
            beadVelocities[bead] = Vector3.zero;
            beadPlacementLocked[bead] = true;
            UpdateBeadContact(bead);
            beadPositionsDirty = true;
            return true;
        }

        internal static Vector2 ApplyDropJitter(Vector2 dropPointXZ, int sequence)
        {
            const float goldenAngle = 2.3999632f;
            float angle = sequence * goldenAngle;
            float radius = DropJitterRadius * (0.4f + 0.6f * ((sequence % 3) / 2f));
            Vector2 jitter = new(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);
            return ClampDropPoint(dropPointXZ + jitter);
        }

        internal void Update(bool visible, WaxBeadMelting melting, Vector2? dropPointXZ = null,
            bool dropPositionSelecting = false, bool showStirrer = true)
        {
            if (root.activeSelf != visible) root.SetActive(visible);
            if (!visible)
            {
                return;
            }
            if (stirrer.gameObject.activeSelf != showStirrer) stirrer.gameObject.SetActive(showStirrer);
            bool showDropMarker = !melting.HasBatch && dropPositionSelecting;
            if (dropMarker.activeSelf != showDropMarker) dropMarker.SetActive(showDropMarker);
            if (showDropMarker)
            {
                Vector2 markerXZ = dropPointXZ.HasValue ? ClampDropPoint(dropPointXZ.Value) : Vector2.zero;
                dropMarker.transform.localPosition = new Vector3(
                    markerXZ.x, Floor(markerXZ.x, markerXZ.y) + DropMarkerHeightOffset, markerXZ.y);
            }
            SyncSpoonTransform();
            if (!displayedStirrerTip.HasValue || !displayedStirrerTip.Value.Equals(stirrerTip))
            {
                displayedStirrerTip = stirrerTip;
                stirrer.localPosition = stirrerTip + Vector3.up * (WaxFluidSimulation.StirrerLength * 0.5f);
            }
            UpdateStirrerVisual();
            for (int bead = 0; bead < melting.LoadedBeadCount; bead++)
            {
                string shapeId = melting.ShapeIdForBead(bead);
                var master = BeadModels.Get(shapeId);
                Mesh mesh = master.Mesh != null ? master.Mesh : beadShapes.Get(shapeId);
                Vector3Int beadColorUnits = melting.ColorUnitsForBead(bead);
                bool meshChanged = beadFilters[bead].sharedMesh != mesh;
                if (meshChanged || !displayedBeadColorSet[bead]
                    || displayedBeadColors[bead] != beadColorUnits)
                {
                    if (meshChanged) beadPositionsDirty = true;
                    beadFilters[bead].sharedMesh = mesh;
                    displayedBeadColorSet[bead] = true;
                    displayedBeadColors[bead] = beadColorUnits;
                    beadProperties[bead].SetColor(BaseColorId, WaxParticleColor.ToColor(beadColorUnits));
                    beadProperties[bead].SetFloat(SmoothnessId, master.Mesh != null ? master.Smoothness : 0.3f);
                    ApplyBeadProperties(bead, beads[bead]);
                }
            }
            int contained = fluid.SpoonParticleCount;
            float level = PoolSurfaceY(contained, fluid.ParticleSpacing);
            WaxBalanceConfig balance = WaxBalance.Current;
            for (int bead = 0; bead < beads.Length; bead++)
            {
                int remaining = melting.RemainingParticles(bead);
                if (remaining == 0)
                {
                    if (remaining == displayedRemaining[bead] && contained == displayedContained && !beadPositionsDirty)
                        continue;
                    if (displayedRemaining[bead] > 0)
                        beads[bead].gameObject.SetActive(false);
                    displayedRemaining[bead] = 0;
                    continue;
                }
                // 横幅は残量の立方根で縮め、厚みは接地点の液深と半径の小さい方に近づける。
                string shapeId = melting.ShapeIdForBead(bead);
                float fraction = remaining / (float)fluid.PortionsPerBead;
                float radius = BeadRadius * Mathf.Pow(fraction, 1f / 3f);
                float depth = Mathf.Max(0f, level - beadContacts[bead].y);
                float halfHeight = Mathf.Lerp(0.5f * Mathf.Min(depth, radius), radius, fraction);
                Vector3 visualScale = balance.ResolveBeadVisualScale(
                    new Vector3(2f * radius, 2f * halfHeight, 2f * radius), shapeId);
                Transform prop = beads[bead].transform;
                if (remaining == displayedRemaining[bead] && contained == displayedContained && !beadPositionsDirty
                    && beadDisplayScales[bead].Equals(visualScale))
                    continue;
                if (displayedRemaining[bead] == 0)
                    beads[bead].gameObject.SetActive(true);
                displayedRemaining[bead] = remaining;
                float visualHalfHeight = visualScale.y * 0.5f;
                float visualHalfWidth = Mathf.Max(visualScale.x, visualScale.z) * 0.5f;
                float maxDisplayRadius = Mathf.Max(0f, WaxFluidSimulation.SpoonRadius - visualHalfWidth - 0.5f);
                Vector2 displayXZ = Vector2.ClampMagnitude(
                    new Vector2(beadCenters[bead].x, beadCenters[bead].z), maxDisplayRadius);
                float sourceFloor = Floor(beadCenters[bead].x, beadCenters[bead].z);
                float stackThicknessScale = balance.ResolveBeadStackThicknessScale(shapeId);
                // 斜面では物理球の中心が半径より高い。接地位置からの浮きだけを落下・積み重なりとして表示する。
                float restHeight = sourceFloor + BeadRadius / beadNormals[bead].y;
                float stack = Mathf.Max(0f, beadCenters[bead].y - restHeight) * stackThicknessScale * fraction;
                beadDisplayPositions[bead] = new Vector3(displayXZ.x, stack, displayXZ.y);
                beadDisplayScales[bead] = visualScale;
                if (useBowlSeating)
                {
                    prop.localScale = visualScale * beadFitScale;
                    prop.localPosition = BeadSeating.Place(BeadMesh(bead), beadDisplayPositions[bead],
                        visualScale, prop.localRotation, beadFitScale);
                }
                else
                {
                    float trialStack = Mathf.Max(0f, beadCenters[bead].y - sourceFloor - BeadRadius)
                        * stackThicknessScale * fraction;
                    prop.localScale = visualScale;
                    prop.localPosition = new Vector3(displayXZ.x,
                        Floor(displayXZ.x, displayXZ.y) + visualHalfHeight + trialStack, displayXZ.y);
                }
            }
            displayedContained = contained;
            beadPositionsDirty = false;
        }

        internal void BeginBeadDrop(WaxBeadMelting melting, int firstBead = 0)
        {
            beadDropActive = true;
            beadDropElapsed = 0f;
            beadPositionsDirty = true;
            for (int bead = firstBead; bead < melting.ActiveBeadCount; bead++)
            {
                beadPlacementLocked[bead] = false;
                float x;
                float z;
                if (melting.BeadEmissionOrigin(bead) is Vector2 origin)
                {
                    x = origin.x;
                    z = origin.y;
                }
                else
                {
                    int slots = melting.HasTrayBeads ? WaxBeadMelting.MaximumBeads : melting.ActiveBeadCount;
                    float angle = 2f * Mathf.PI * bead / slots;
                    x = Mathf.Cos(angle) * BeadContactRingRadius;
                    z = Mathf.Sin(angle) * BeadContactRingRadius;
                }
                beadCenters[bead] = new Vector3(x, Floor(x, z) + BeadRadius + 8f + bead * 1.7f, z);
                beadVelocities[bead] = Vector3.zero;
                UpdateBeadContact(bead);
            }
        }

        internal void StepBeadDrop(WaxBeadMelting melting, float seconds)
        {
            if (!melting.HasBatch)
            {
                beadDropActive = false;
                Array.Clear(beadPlacementLocked, 0, beadPlacementLocked.Length);
                return;
            }
            if (!beadDropActive) return;
            beadDropElapsed += seconds;
            int count = melting.ActiveBeadCount;
            bool moving = false;
            float limit = WaxFluidSimulation.SpoonRadius - BeadRadius;
            for (int bead = 0; bead < count; bead++)
            {
                if (beadPlacementLocked[bead]) continue;
                if (melting.HasTrayBeads && melting.RemainingParticles(bead) == 0) continue;
                Vector3 velocity = beadVelocities[bead] + Vector3.down * (BeadGravity * seconds);
                Vector3 center = beadCenters[bead] + velocity * seconds;
                Vector2 radial = new(center.x, center.z);
                if (radial.magnitude > limit)
                {
                    radial = radial.normalized * limit;
                    center.x = radial.x;
                    center.z = radial.y;
                    velocity.x *= BeadRestitution;
                    velocity.z *= BeadRestitution;
                }
                Vector3 normal = FloorNormal(center.x, center.z);
                float floorCenterY = Floor(center.x, center.z) + BeadRadius / normal.y;
                if (center.y < floorCenterY)
                {
                    center.y = floorCenterY;
                    float inward = Vector3.Dot(velocity, normal);
                    if (inward < 0f) velocity -= (1f + BeadRestitution) * inward * normal;
                    float rebound = Mathf.Max(0f, Vector3.Dot(velocity, normal));
                    Vector3 tangent = velocity - Vector3.Dot(velocity, normal) * normal;
                    float speed = tangent.magnitude;
                    velocity = normal * rebound + (speed > 0f
                        ? tangent * (Mathf.Max(0f, speed - BeadFloorFriction * BeadGravity * seconds) / speed)
                        : Vector3.zero);
                    if (velocity.sqrMagnitude < BeadRestSpeed * BeadRestSpeed) velocity = Vector3.zero;
                }
                beadCenters[bead] = center;
                beadVelocities[bead] = velocity;
            }
            // Eight spheres at most: a short pair pass is enough for visible stacking.
            for (int a = 0; a < count; a++)
            for (int b = a + 1; b < count; b++)
            {
                if (melting.HasTrayBeads && (melting.RemainingParticles(a) == 0 || melting.RemainingParticles(b) == 0)) continue;
                bool lockA = beadPlacementLocked[a];
                bool lockB = beadPlacementLocked[b];
                if (lockA && lockB) continue;
                Vector3 delta = beadCenters[b] - beadCenters[a];
                float distance = delta.magnitude;
                if (distance >= 2f * BeadRadius) continue;
                Vector3 normal = distance > 1e-4f ? delta / distance : Vector3.right;
                float overlap = 2f * BeadRadius - distance;
                if (lockA)
                {
                    beadCenters[b] += normal * overlap;
                    float approach = Vector3.Dot(beadVelocities[b], normal);
                    if (approach < 0f) beadVelocities[b] -= (1f + BeadPairRestitution) * approach * normal;
                }
                else if (lockB)
                {
                    beadCenters[a] -= normal * overlap;
                    float approach = Vector3.Dot(-beadVelocities[a], normal);
                    if (approach < 0f) beadVelocities[a] += (1f + BeadPairRestitution) * approach * normal;
                }
                else
                {
                    Vector3 correction = normal * (overlap * 0.5f);
                    beadCenters[a] -= correction;
                    beadCenters[b] += correction;
                    float approach = Vector3.Dot(beadVelocities[b] - beadVelocities[a], normal);
                    if (approach < 0f)
                    {
                        Vector3 impulse = normal * ((1f + BeadPairRestitution) * approach * 0.5f);
                        beadVelocities[a] += impulse;
                        beadVelocities[b] -= impulse;
                    }
                }
            }
            for (int bead = 0; bead < count; bead++)
            {
                if (beadPlacementLocked[bead]) continue;
                if (melting.HasTrayBeads && melting.RemainingParticles(bead) == 0) continue;
                Vector3 center = beadCenters[bead];
                Vector2 radial = new(center.x, center.z);
                if (radial.magnitude > limit)
                {
                    radial = radial.normalized * limit;
                    center.x = radial.x;
                    center.z = radial.y;
                }
                Vector3 normal = FloorNormal(center.x, center.z);
                center.y = Mathf.Max(center.y, Floor(center.x, center.z) + BeadRadius / normal.y);
                beadCenters[bead] = center;
                UpdateBeadContact(bead);
                moving |= beadVelocities[bead].sqrMagnitude >= BeadRestSpeed * BeadRestSpeed
                    || center.y > Floor(center.x, center.z) + BeadRadius / normal.y + 0.1f;
            }
            beadDropActive = moving && beadDropElapsed < BeadDropDuration;
            beadPositionsDirty = true;
        }

        private void UpdateBeadContact(int bead)
        {
            Vector3 center = beadCenters[bead];
            beadNormals[bead] = FloorNormal(center.x, center.z);
            beadContacts[bead] = center - BeadRadius * beadNormals[bead];
        }

        private static Vector3 FloorNormal(float x, float z)
        {
            float step = BeadFloorSlopeSample;
            float dx = (Floor(x + step, z) - Floor(x - step, z)) / (2f * step);
            float dz = (Floor(x, z + step) - Floor(x, z - step)) / (2f * step);
            return new Vector3(-dx, 1f, -dz).normalized;
        }

        internal void SyncPlaySpatula(Camera camera, bool visible, bool inserted, Vector2 targetXZ)
        {
            if (!visible || camera == null)
            {
                if (playSpatula != null) playSpatula.gameObject.SetActive(false);
                return;
            }

            // 012 の刃先から柄の端までの長さ。モデルの原点を刃先に合わせる。
            const float modelLengthMm = 118f;
            if (playSpatula == null)
            {
                playSpatula = new GameObject("実プレイのヘラ").transform;
                playSpatula.SetParent(root.transform, false);
                var model = TryInstantiateModel(WaxSpoonModelCatalog.Spatula, playSpatula);
                if (model != null)
                    model.transform.localPosition += Vector3.up * (WaxFluidSimulation.StirrerLength * 0.5f);
                else
                {
                    var fallback = CreateProp("ヘラ", PrimitiveType.Cube, spoonMaterial);
                    fallback.transform.SetParent(playSpatula, false);
                    fallback.transform.localPosition = Vector3.up * (modelLengthMm * 0.5f);
                    fallback.transform.localScale = new Vector3(4f, modelLengthMm, 12f);
                }
            }

            stirrer.gameObject.SetActive(false);
            playSpatula.gameObject.SetActive(true);
            playSpatulaInserted = inserted;
            // 幅広の面をカメラに向け、柄を右上に傾ける。
            Quaternion rotation = camera.transform.rotation * Quaternion.Euler(0f, 90f, 0f);
            rotation = Quaternion.AngleAxis(-20f, camera.transform.forward) * rotation;
            Vector3 axis = rotation * Vector3.up;
            float length;
            Vector3 tip;
            if (inserted)
            {
                SyncSpoonTransform();
                var localTip = new Vector3(targetXZ.x, StirrerTipY(targetXZ.magnitude), targetXZ.y);
                tip = root.transform.TransformPoint(localTip);
                length = 30f;
            }
            else
            {
                float depth = camera.nearClipPlane + 10f;
                Vector3 center = camera.ViewportToWorldPoint(new Vector3(0.86f, 0.5f, depth));
                length = Vector3.Distance(center, camera.ViewportToWorldPoint(new Vector3(0.86f, 0.86f, depth)));
                tip = center - axis * (length * 0.5f);
            }
            playSpatula.SetPositionAndRotation(tip, rotation);
            playSpatula.localScale = Vector3.one * (length / modelLengthMm);
            spatulaScreenTip = camera.WorldToScreenPoint(tip);
            spatulaScreenGrip = camera.WorldToScreenPoint(tip + axis * length);
            spatulaHitRadius = Mathf.Max(12f, Vector2.Distance(spatulaScreenTip, spatulaScreenGrip) * 0.08f);
        }

        internal bool HitsPlaySpatula(Vector2 screenPosition)
        {
            if (!PlaySpatulaVisible) return false;
            Vector2 axis = spatulaScreenGrip - spatulaScreenTip;
            if (axis.sqrMagnitude <= 0f) return false;
            float fraction = Mathf.Clamp01(Vector2.Dot(screenPosition - spatulaScreenTip, axis) / axis.sqrMagnitude);
            return Vector2.Distance(screenPosition, spatulaScreenTip + fraction * axis) <= spatulaHitRadius;
        }

        private void UpdateStirrerVisual()
        {
            WaxStirrerShape shape = fluid.StirrerShape;
            if (displayedStirrerShape.HasValue && displayedStirrerShape.Value == shape) return;
            displayedStirrerShape = shape;
            bool spatula = shape == WaxStirrerShape.Spatula;
            stirrerRod.SetActive(!spatula);
            if (spatula && spatulaModel == null)
                spatulaModel = TryInstantiateModel(WaxSpoonModelCatalog.Spatula, stirrer);
            if (spatulaModel != null) spatulaModel.SetActive(spatula);
            stirrerSpatula.SetActive(spatula && spatulaModel == null);
        }

        internal void ResetTools()
        {
            Array.Clear(beadPlacementLocked, 0, beadPlacementLocked.Length);
            stirringPhase = 0f;
            stirrerTip = StirrerTip(0f);
            stirrerMovedManually = false;
            fluid.SetStirrer(false, stirrerTip, Vector3.zero);
        }

        internal void SyncSpoonTransform()
        {
            Matrix4x4 pose = fluid.SpoonToWorld;
            if (!displayedSpoonPose.HasValue || !displayedSpoonPose.Value.Equals(pose))
            {
                displayedSpoonPose = pose;
                root.transform.SetLocalPositionAndRotation(pose.MultiplyPoint3x4(Vector3.zero), fluid.SpoonRotation);
            }
        }

        internal bool TryProjectLocalPointToScreen(Camera camera, Vector3 spoonLocalPosition, out Vector2 screenPosition)
        {
            if (camera == null)
            {
                screenPosition = default;
                return false;
            }
            SyncSpoonTransform();
            Vector3 worldPos = root.transform.TransformPoint(spoonLocalPosition);
            Vector3 screen = camera.WorldToScreenPoint(worldPos);
            if (screen.z <= 0f)
            {
                screenPosition = default;
                return false;
            }
            screenPosition = new Vector2(screen.x, screen.y);
            return true;
        }

        internal bool TryProjectToStirrerPlane(Ray worldRay, out Vector2 localXZ)
        {
            SyncSpoonTransform();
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
            Vector3 beadCenter;
            if (batch?.BeadEmissionOrigin(bead) is Vector2 origin)
            {
                Vector3 normal = FloorNormal(origin.x, origin.y);
                Vector3 contact = new(origin.x, Floor(origin.x, origin.y), origin.y);
                beadCenter = contact + BeadRadius * normal;
            }
            else
            {
                beadCenter = beadContacts[bead] + BeadRadius * beadNormals[bead];
            }
            int contained = fluid.SpoonParticleCount;
            int emitted = batch == null ? 0 : batch.PortionsPerBead - batch.RemainingParticles(bead);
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
                emissionColors[i] = batch?.ColorUnitsForBead(bead) ?? WaxParticleColor.BeadColorUnits(bead);
                if (batch != null)
                {
                    emissionGlitter[i] = batch.GlitterForPortion(bead, first + i, emitted + i);
                    emissionKinds[i] = (uint)batch.KindForPortion(bead, first + i, fluid.Kind);
                }
            }
            // 混合時はスプーンが先に融点に達するため、放出した種類の融点を下限とする。
            if (batch != null && batch.IsMixed)
                temperature = Mathf.Max(temperature, WaxThermalModel.MeltingTemperature((WaxKind)emissionKinds[0]));
            return fluid.TryAppendParticles(emission, count, emissionColors, temperature,
                batch != null ? emissionGlitter : null, kinds: batch != null ? emissionKinds : null);
        }

        internal bool EmitSolidBead(int bead, int first, int count, WaxBeadMelting batch)
        {
            // The remaining upper layers of the original bead lattice form a
            // compact volume. Translate the entire volume onto the bowl surface.
            Vector3 center = beadCenters[bead];
            float extent = 0f;
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = particleOffsets[first + i];
                extent = Mathf.Max(extent, new Vector2(offset.x, offset.z).magnitude);
            }
            Vector2 xz = Vector2.ClampMagnitude(new Vector2(center.x, center.z),
                Mathf.Max(0f, WaxFluidSimulation.SpoonRadius - fluid.CollisionRadius - extent));
            float centerY = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = particleOffsets[first + i];
                Vector2 point = xz + new Vector2(offset.x, offset.z);
                float slope = 2f * WaxFluidSimulation.SpoonCurvature * point.magnitude;
                float floor = Floor(point.x, point.y) + fluid.CollisionRadius * Mathf.Sqrt(1f + slope * slope);
                centerY = Mathf.Max(centerY, floor - offset.y);
            }
            center = new Vector3(xz.x, centerY, xz.y);
            int emitted = batch.PortionsPerBead - batch.RemainingParticles(bead);
            for (int i = 0; i < count; i++)
            {
                Vector3 position = fluid.SpoonToWorld.MultiplyPoint3x4(center + particleOffsets[first + i]);
                emission[i] = new Vector4(position.x, position.y, position.z, 0f);
                emissionColors[i] = batch.ColorUnitsForBead(bead);
                emissionGlitter[i] = batch.GlitterForPortion(bead, first + i, emitted + i);
                emissionKinds[i] = (uint)batch.KindForPortion(bead, first + i, fluid.Kind);
            }
            // Preserve the solid phase through the hysteresis band even when the
            // partially melted bead is still warm at the instant of tipping.
            float remelting = WaxThermalModel.RemeltingTemperature((WaxKind)emissionKinds[0]);
            float temperature = Mathf.Min(batch.Temperature, remelting - 0.01f);
            return fluid.TryAppendParticles(emission, count, emissionColors, temperature, emissionGlitter,
                looseSolidBead: true, kinds: emissionKinds);
        }

        public void Dispose()
        {
            if (filmMesh != null) UnityEngine.Rendering.CoreUtils.Destroy(filmMesh);
            if (filmMaterial != null) UnityEngine.Rendering.CoreUtils.Destroy(filmMaterial);
            UnityEngine.Rendering.CoreUtils.Destroy(root);
            BeadModels.Dispose();
            beadShapes.Dispose();
            UnityEngine.Rendering.CoreUtils.Destroy(spoonMesh);
            UnityEngine.Rendering.CoreUtils.Destroy(spoonMaterial);
            UnityEngine.Rendering.CoreUtils.Destroy(spoonFerruleMaterial);
            UnityEngine.Rendering.CoreUtils.Destroy(spoonWoodMaterial);
            UnityEngine.Rendering.CoreUtils.Destroy(beadMaterial);
            UnityEngine.Rendering.CoreUtils.Destroy(dropMarkerMaterial);
        }

        private GameObject CreateProp(string name, PrimitiveType primitive, Material material)
            => CreatePropOn(root.transform, name, primitive, material);

        private static GameObject CreatePropOn(Transform parent, string name, PrimitiveType primitive, Material material)
        {
            GameObject prop = GameObject.CreatePrimitive(primitive);
            prop.name = name;
            prop.transform.SetParent(parent, false);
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

        internal static float Floor(float x, float z)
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
            const float wallThickness = 0.8f;
            float outerRadius = WaxFluidSimulation.SpoonRadius + wallThickness;

            // Inner surface matches the simulation bowl exactly (radius 18 mm, height Floor(x, z)).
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

            // Outer underside shifted strictly outward and downward so the bowl has visible wall thickness.
            int outerCenter = vertices.Count;
            vertices.Add(new Vector3(0f, Floor(0f) - wallThickness, 0f));
            for (int ring = 1; ring <= rings; ring++)
            {
                float innerR = WaxFluidSimulation.SpoonRadius * ring / rings;
                float outerR = outerRadius * ring / rings;
                for (int segment = 0; segment < segments; segment++)
                {
                    float angle = segment * 2f * Mathf.PI / segments;
                    float cos = Mathf.Cos(angle);
                    float sin = Mathf.Sin(angle);
                    float y = Floor(innerR * cos, innerR * sin) - wallThickness;
                    vertices.Add(new Vector3(outerR * cos, y, outerR * sin));
                }
            }
            for (int segment = 0; segment < segments; segment++)
            {
                int next = (segment + 1) % segments;
                triangles.AddRange(new[] { outerCenter, outerCenter + 1 + segment, outerCenter + 1 + next });
                for (int ring = 1; ring < rings; ring++)
                {
                    int a = outerCenter + 1 + (ring - 1) * segments + segment;
                    int b = outerCenter + 1 + (ring - 1) * segments + next;
                    int c = a + segments;
                    int d = b + segments;
                    triangles.AddRange(new[] { a, c, b, b, c, d });
                }
            }

            // Top rim lip and outer rim wall connecting inner rim to outer underside.
            int outerRimStart = vertices.Count;
            for (int segment = 0; segment < segments; segment++)
            {
                float angle = segment * 2f * Mathf.PI / segments;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                float y = Floor(WaxFluidSimulation.SpoonRadius * cos, WaxFluidSimulation.SpoonRadius * sin);
                vertices.Add(new Vector3(outerRadius * cos, y, outerRadius * sin));
            }
            int innerRimStart = 1 + (rings - 1) * segments;
            int outerBottomRimStart = outerCenter + 1 + (rings - 1) * segments;
            for (int segment = 0; segment < segments; segment++)
            {
                int next = (segment + 1) % segments;
                int irA = innerRimStart + segment;
                int irB = innerRimStart + next;
                int orA = outerRimStart + segment;
                int orB = outerRimStart + next;
                int obA = outerBottomRimStart + segment;
                int obB = outerBottomRimStart + next;
                triangles.AddRange(new[] { irA, irB, orA, irB, orB, orA });
                triangles.AddRange(new[] { orA, orB, obA, orB, obB, obA });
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
