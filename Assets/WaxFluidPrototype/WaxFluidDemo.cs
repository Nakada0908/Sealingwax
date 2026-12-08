using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    public sealed class WaxFluidDemo : MonoBehaviour
    {
        private const float RaisedStampHeight = 28f;
        private const float LoweredStampHeight = 2.3f;
        private const float StampThickness = 3f;
        private const float MaxStampTiltDegrees = 10f; // 仮置き: 傾きの範囲は ±10°。
        private const float StampTiltStepDegrees = 1f; // 仮置き: 1回の操作で 1°。
        private const int MaxStepsPerFrame = 8;

        // 仮置き: 遅い・普通・速いの押す速さ (mm/s)。初期値は普通。
        private static readonly float[] PressSpeeds = { 5f, 22f, 50f };

        [SerializeField] private ComputeShader fluidShader = null;
        [SerializeField] private Shader particleShader = null;
        [SerializeField] private Shader litShader = null;

        private WaxFluidSimulation fluid;
        private Material waxMaterial;
        private Material trayMaterial;
        private Material stampMaterial;
        private GraphicsBuffer sphereVertices;
        private GraphicsBuffer sphereIndices;
        private MaterialPropertyBlock particleProperties;
        private Camera demoCamera;
        private GameObject stamp;
        private int indexCount;
        private float accumulator;
        private float stampHeight = RaisedStampHeight;
        private float stampTiltDegrees;
        private int pressSpeedIndex = 1;
        private float simulatedTime;
        private bool pressed;
        private bool paused;
        private bool showHead = true;
        private bool topView;
        private bool lowAmount;
        private string startupError;
        private GUIStyle statusStyle;

        private void Start()
        {
            try
            {
                if (!SystemInfo.supportsComputeShaders || !SystemInfo.supportsInstancing)
                {
                    throw new InvalidOperationException("This prototype requires compute shaders and GPU instancing.");
                }
                if (fluidShader == null || particleShader == null || litShader == null || !particleShader.isSupported)
                {
                    throw new InvalidOperationException("The prototype scene needs its shaders.");
                }

                fluid = new WaxFluidSimulation();
                fluid.Initialize(fluidShader);
                CreateStage();
                CreateParticleGeometry();
            }
            catch (Exception error)
            {
                startupError = error.Message;
                Debug.LogException(error, this);
                ReleaseResources();
            }
        }

        private void Update()
        {
            if (fluid == null)
            {
                return;
            }

            HandleKeyboard();
            if (!paused)
            {
                accumulator = Mathf.Min(accumulator + Time.unscaledDeltaTime, MaxStepsPerFrame * WaxFluidSimulation.StepSeconds);
                while (accumulator >= WaxFluidSimulation.StepSeconds)
                {
                    Advance();
                    accumulator -= WaxFluidSimulation.StepSeconds;
                }
            }

            Quaternion stampRotation = Quaternion.Euler(0f, 0f, stampTiltDegrees);
            stamp.transform.localRotation = stampRotation;
            // Rotate around the centre of the underside to match the shader's plane.
            stamp.transform.localPosition = Vector3.up * stampHeight + stampRotation * (Vector3.up * (StampThickness * 0.5f));
            stamp.SetActive(showHead);
            DrawParticles();
        }

        private void OnDestroy()
        {
            ReleaseResources();
        }

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(16, 16, 420, 260), GUI.skin.box);
            if (startupError != null)
            {
                GUILayout.Label(startupError);
            }
            else if (fluid != null)
            {
                statusStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 16 };
                GUILayout.Label("Wax fluid prototype", statusStyle);
                GUILayout.Label($"Wax: {(lowAmount ? "Low" : "Sufficient")}   |   Groove {WaxFluidSimulation.GrooveWidth:F1} x {WaxFluidSimulation.GrooveDepth:F1} mm (top guide)");
                GUILayout.Label($"{fluid.Count:N0} particles   |   {simulatedTime:F1} s   |   center gap {stampHeight:F1} mm");
                GUILayout.Label($"Tilt {stampTiltDegrees:F0} deg   |   Press speed {PressSpeeds[pressSpeedIndex]:F0} mm/s");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("1  Sufficient wax"))
                {
                    SelectAmount(false);
                }
                if (GUILayout.Button("2  Low wax"))
                {
                    SelectAmount(true);
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(pressed ? "Space  Raise" : "Space  Press"))
                {
                    pressed = !pressed;
                }
                if (GUILayout.Button("R  Reset"))
                {
                    ResetTrial();
                }
                if (GUILayout.Button(paused ? "P  Resume" : "P  Pause"))
                {
                    paused = !paused;
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(topView ? "V  Angled view" : "V  Top view"))
                {
                    ToggleCamera();
                }
                if (GUILayout.Button(showHead ? "H  Hide head" : "H  Show head"))
                {
                    showHead = !showHead;
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Q  Tilt -"))
                {
                    AdjustStampTilt(-StampTiltStepDegrees);
                }
                if (GUILayout.Button("E  Tilt +"))
                {
                    AdjustStampTilt(StampTiltStepDegrees);
                }
                if (GUILayout.Button("S  Speed"))
                {
                    CyclePressSpeed();
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndArea();
        }

        private void Advance()
        {
            float stampTiltRadians = stampTiltDegrees * Mathf.Deg2Rad;
            // Keep the low edge's gap at the existing press limit, including the collision radius.
            float minimumStampHeight = LoweredStampHeight + Mathf.Abs(Mathf.Tan(stampTiltRadians))
                * (WaxFluidSimulation.StampRadius + WaxFluidSimulation.ParticleRadius);
            float destination = pressed ? minimumStampHeight : RaisedStampHeight;
            stampHeight = Mathf.MoveTowards(stampHeight, destination, PressSpeeds[pressSpeedIndex] * WaxFluidSimulation.StepSeconds);
            // A tilt change while pressed must not push the underside through the floor.
            stampHeight = Mathf.Max(stampHeight, minimumStampHeight);
            fluid.Step(stampHeight < RaisedStampHeight, stampHeight, stampTiltRadians);
            simulatedTime += WaxFluidSimulation.StepSeconds;
        }

        private void HandleKeyboard()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.spaceKey.wasPressedThisFrame)
            {
                pressed = !pressed;
            }
            if (keyboard.rKey.wasPressedThisFrame)
            {
                ResetTrial();
            }
            if (keyboard.pKey.wasPressedThisFrame)
            {
                paused = !paused;
            }
            if (keyboard.vKey.wasPressedThisFrame)
            {
                ToggleCamera();
            }
            if (keyboard.hKey.wasPressedThisFrame)
            {
                showHead = !showHead;
            }
            if (keyboard.digit1Key.wasPressedThisFrame)
            {
                SelectAmount(false);
            }
            if (keyboard.digit2Key.wasPressedThisFrame)
            {
                SelectAmount(true);
            }
            if (keyboard.qKey.wasPressedThisFrame)
            {
                AdjustStampTilt(-StampTiltStepDegrees);
            }
            if (keyboard.eKey.wasPressedThisFrame)
            {
                AdjustStampTilt(StampTiltStepDegrees);
            }
            if (keyboard.sKey.wasPressedThisFrame)
            {
                CyclePressSpeed();
            }
        }

        private void AdjustStampTilt(float changeDegrees)
        {
            stampTiltDegrees = Mathf.Clamp(stampTiltDegrees + changeDegrees, -MaxStampTiltDegrees, MaxStampTiltDegrees);
        }

        private void CyclePressSpeed()
        {
            pressSpeedIndex = (pressSpeedIndex + 1) % PressSpeeds.Length;
        }

        private void SelectAmount(bool useLowAmount)
        {
            lowAmount = useLowAmount;
            ResetTrial();
        }

        private void ResetTrial()
        {
            // Preserve tilt and speed so the same initial state can be replayed with selected settings.
            fluid.Reset(lowAmount);
            accumulator = 0f;
            simulatedTime = 0f;
            stampHeight = RaisedStampHeight;
            pressed = false;
            paused = false;
        }

        private void CreateStage()
        {
            var cameraObject = new GameObject("Wax Camera", typeof(Camera));
            cameraObject.transform.SetParent(transform);
            demoCamera = cameraObject.GetComponent<Camera>();
            demoCamera.orthographic = true;
            demoCamera.orthographicSize = 32f;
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
            float halfWidth = WaxFluidSimulation.GrooveWidth * 0.5f;
            float guideLength = 2f * Mathf.Sqrt(WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius - halfWidth * halfWidth);
            GameObject grooveGuide = CreateProp("Groove position (z axis)", PrimitiveType.Cube, trayMaterial);
            grooveGuide.transform.localPosition = Vector3.up * (stampHeight + StampThickness + 0.03f);
            grooveGuide.transform.localScale = new Vector3(WaxFluidSimulation.GrooveWidth, 0.06f, guideLength);
            grooveGuide.transform.SetParent(stamp.transform, true);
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

        private void ToggleCamera()
        {
            topView = !topView;
            PositionCamera();
        }

        private void PositionCamera()
        {
            Transform view = demoCamera.transform;
            if (topView)
            {
                view.SetPositionAndRotation(new Vector3(0f, 100f, 0f), Quaternion.Euler(90f, 0f, 0f));
            }
            else
            {
                view.position = new Vector3(58f, 52f, -72f);
                view.LookAt(new Vector3(0f, 5f, 0f));
            }
        }

        private void CreateParticleGeometry()
        {
            GameObject source = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            source.SetActive(false);
            Mesh sphere = source.GetComponent<MeshFilter>().sharedMesh;
            Destroy(source);
            Vector3[] vertices = sphere.vertices;
            int[] indices = sphere.GetIndices(0);
            indexCount = indices.Length;
            sphereVertices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, vertices.Length, sizeof(float) * 3);
            sphereVertices.SetData(vertices);
            sphereIndices = new GraphicsBuffer(GraphicsBuffer.Target.Index, indexCount, sizeof(int));
            sphereIndices.SetData(indices);

            waxMaterial = new Material(particleShader) { enableInstancing = true };
            particleProperties = new MaterialPropertyBlock();
            particleProperties.SetBuffer("_WaxPositions", fluid.Positions);
            particleProperties.SetBuffer("_SphereVertices", sphereVertices);
            particleProperties.SetFloat("_VisualRadius", 0.66f);
        }

        private void DrawParticles()
        {
            var parameters = new RenderParams(waxMaterial)
            {
                camera = demoCamera,
                worldBounds = new Bounds(new Vector3(0f, 21f, 0f), new Vector3(64f, 44f, 64f)),
                matProps = particleProperties,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false
            };
            Graphics.RenderPrimitivesIndexed(parameters, MeshTopology.Triangles, sphereIndices, indexCount, 0, fluid.Count);
        }

        private void ReleaseResources()
        {
            fluid?.Dispose();
            fluid = null;
            sphereVertices?.Dispose();
            sphereVertices = null;
            sphereIndices?.Dispose();
            sphereIndices = null;
            Destroy(waxMaterial);
            Destroy(trayMaterial);
            Destroy(stampMaterial);
        }
    }
}
