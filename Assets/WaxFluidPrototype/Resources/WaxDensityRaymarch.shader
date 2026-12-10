Shader "Sealingwax/Prototype Density Raymarch"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite On
        ZTest LEqual

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        StructuredBuffer<float4> _WaxGrid;
        TEXTURE3D(_WaxDensityVolume);
        SAMPLER(sampler_WaxDensityVolume);
        float3 _InverseVolumeSize;
        float _DensityThreshold;
        float _RaymarchSteps;
        float4 _WaxRed;
        float4 _WaxGold;
        float _WaxGloss;
        float _WaxRim;
        float _WaxRelief;

        struct RayVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 originWS : TEXCOORD0;
        };

        RayVaryings RayVertex(uint id : SV_VertexID)
        {
            RayVaryings output;
            output.positionCS = GetFullScreenTriangleVertexPosition(id);
            // Near-plane positions interpolate linearly for the demo's orthographic cameras.
            float4 nearCS = output.positionCS;
            nearCS.z = UNITY_NEAR_CLIP_VALUE;
            output.originWS = ComputeWorldSpacePosition(nearCS, UNITY_MATRIX_I_VP);
            return output;
        }

        float3 ReadField(float3 position, float3 size)
        {
            // Only the active part of the allocated texture is written this frame.
            float3 uvw = clamp(position, 0.5, size - 0.5) * _InverseVolumeSize;
            return SAMPLE_TEXTURE3D_LOD(_WaxDensityVolume, sampler_WaxDensityVolume, uvw, 0).rgb;
        }

        float2 RayInterval(float3 origin, float3 direction, float3 size, float farLimit)
        {
            // Safe reciprocals also handle the parallel axes of the top-down view.
            float3 signedMagnitude = lerp(-1.0, 1.0, step(0.0, direction)) * max(abs(direction), 1e-6);
            float3 inverseRay = rcp(signedMagnitude);
            float3 low = -origin * inverseRay;
            float3 high = (size - origin) * inverseRay;
            float3 enter = min(low, high);
            float3 leave = max(low, high);
            return float2(max(0.0, max(enter.x, max(enter.y, enter.z))),
                min(farLimit, min(leave.x, min(leave.y, leave.z))));
        }

        half4 Raymarch(RayVaryings input, out float eyeDepth, out float deviceDepth)
        {
            float4 grid = _WaxGrid[0];
            float3 size = _WaxGrid[1].xyz;
            float3 origin = (input.originWS - grid.xyz) / grid.w;
            float3 direction = -UNITY_MATRIX_V[2].xyz;
            float clipRange = _ProjectionParams.z - _ProjectionParams.y;
            float2 interval = RayInterval(origin, direction, size, clipRange / grid.w);
            if (interval.x > interval.y) discard;

            // Half-voxel spacing for short rays. For long rays, cover the entire box
            // within the allotted steps so a deeper surface is still reachable.
            int steps = (int)_RaymarchSteps;
            float stride = max(0.5, (interval.y - interval.x) / steps);
            float lower = interval.x;
            float upper = lower;
            float density = ReadField(origin + upper * direction, size).r;
            [loop]
            for (int i = 0; i < steps && density < _DensityThreshold && upper < interval.y; i++)
            {
                lower = upper;
                upper = min(interval.x + (i + 1) * stride, interval.y);
                density = ReadField(origin + upper * direction, size).r;
            }
            clip(density - _DensityThreshold);
            // Refine the first threshold crossing for a stable silhouette and scene depth.
            [unroll]
            for (int refinement = 0; refinement < 4; refinement++)
            {
                float middle = (lower + upper) * 0.5;
                if (ReadField(origin + middle * direction, size).r >= _DensityThreshold) upper = middle;
                else lower = middle;
            }
            float3 hit = origin + upper * direction;
            float3 axis = float3(1.0, 0.0, 0.0);
            float3 outward = float3(
                ReadField(hit - axis.xyy, size).r - ReadField(hit + axis.xyy, size).r,
                ReadField(hit - axis.yxy, size).r - ReadField(hit + axis.yxy, size).r,
                ReadField(hit - axis.yyx, size).r - ReadField(hit + axis.yyx, size).r);
            float3 view = -direction;
            float3 normal = dot(outward, outward) > 1e-8 ? normalize(outward) : view;

            // Match the existing composite's raking light and studio reflections.
            const float3 light = normalize(float3(-0.84, 0.44, -0.31));
            const float3 fill = normalize(float3(0.44, 0.82, 0.36));
            float diffuse = saturate(dot(normal, light));
            float3 reflected = reflect(-view, normal);
            float streak = pow(saturate(dot(reflected, light)), 12.0);
            float softReflection = pow(saturate(dot(reflected, fill)), 5.0);
            float grazing = 1.0 - saturate(dot(normal, view));
            float fresnel = grazing * grazing * (0.7 + _WaxRim);
            float reliefLight = 0.43 + 0.57 * diffuse;
            float relief = lerp(0.78, saturate(0.78 + 1.25 * (reliefLight - 0.78)), _WaxRelief);
            float3 reflection = float3(1.0, 0.91, 0.78) * (0.50 * streak)
                + float3(0.60, 0.77, 1.0) * (0.22 * softReflection + 0.12 * fresnel);
            float2 weights = ReadField(hit, size).gb;
            float red = saturate(weights.y / max(weights.x, 1e-6));
            float3 color = lerp(_WaxGold.rgb, _WaxRed.rgb, red);

            eyeDepth = _ProjectionParams.y + upper * grid.w;
            deviceDepth = saturate(upper * grid.w / clipRange);
            #if UNITY_REVERSED_Z
                deviceDepth = 1.0 - deviceDepth;
            #endif
            return half4(color * relief + _WaxGloss * reflection, 1.0);
        }
        ENDHLSL

        Pass
        {
            Name "Raymarch"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RayVertex
            #pragma fragment RayFragment

            half4 RayFragment(RayVaryings input, out float depth : SV_Depth) : SV_Target
            {
                float eyeDepth;
                return Raymarch(input, eyeDepth, depth);
            }
            ENDHLSL
        }

        Pass
        {
            Name "CaptureEyeDepth"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex RayVertex
            #pragma fragment CaptureFragment

            half4 CaptureFragment(RayVaryings input, out float depth : SV_Depth,
                out float2 captured : SV_Target1) : SV_Target0
            {
                float eyeDepth;
                half4 color = Raymarch(input, eyeDepth, depth);
                captured = float2(eyeDepth, 0.0);
                return color;
            }
            ENDHLSL
        }
    }
}
