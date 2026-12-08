Shader "Sealingwax/Prototype Surface"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_WaxDepthTexture);
        SAMPLER(sampler_WaxDepthTexture);
        float4 _WaxTexelSize;
        float4 _WaxBlurStep;
        float _WaxBlurSigma;
        float4 _WaxColorBlurStep;
        float _WaxColorBlurSigma;
        float4 _WaxRed;
        float4 _WaxGold;
        float _WaxColorUnitInverse;

        struct ScreenVaryings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        ScreenVaryings ScreenVertex(uint id : SV_VertexID)
        {
            ScreenVaryings output;
            output.positionCS = GetFullScreenTriangleVertexPosition(id);
            output.uv = GetFullScreenTriangleTexCoord(id);
            return output;
        }

        float ReadEyeDepth(float2 uv)
        {
            return SAMPLE_TEXTURE2D_LOD(_WaxDepthTexture, sampler_WaxDepthTexture, uv, 0).r;
        }

        float DeviceDepth(float eyeDepth)
        {
            if (unity_OrthoParams.w > 0.5)
            {
                float depth = (eyeDepth - _ProjectionParams.y) / (_ProjectionParams.z - _ProjectionParams.y);
                #if UNITY_REVERSED_Z
                    depth = 1.0 - depth;
                #endif
                return depth;
            }
            return (rcp(eyeDepth) - _ZBufferParams.w) / _ZBufferParams.z;
        }

        float3 WorldPosition(float2 uv, float eyeDepth)
        {
            float depth = DeviceDepth(eyeDepth);
            #if !UNITY_REVERSED_Z
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
            #endif
            return ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
        }
        ENDHLSL

        Pass
        {
            Name "ParticleEyeDepth"
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment

            StructuredBuffer<float4> _WaxPositions;
            StructuredBuffer<int> _WaxRedUnits;
            float _VisualRadius;

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 offset : TEXCOORD0;
                float3 centerVS : TEXCOORD1;
                nointerpolation float red : TEXCOORD2;
            };

            DepthVaryings DepthVertex(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                const float2 corners[6] = {
                    float2(-1, -1), float2(-1, 1), float2(1, 1),
                    float2(-1, -1), float2(1, 1), float2(1, -1)
                };
                DepthVaryings output;
                output.offset = corners[vertexID] * _VisualRadius;
                output.centerVS = TransformWorldToView(_WaxPositions[instanceID].xyz);
                output.positionCS = mul(UNITY_MATRIX_P, float4(output.centerVS + float3(output.offset, 0), 1));
                output.red = _WaxRedUnits[instanceID] * _WaxColorUnitInverse;
                return output;
            }

            struct DepthOutput
            {
                float2 depthAndColor : SV_Target;
                float depth : SV_Depth;
            };

            DepthOutput DepthFragment(DepthVaryings input)
            {
                float sphereZ2 = _VisualRadius * _VisualRadius - dot(input.offset, input.offset);
                clip(sphereZ2);
                float eyeDepth = -(input.centerVS.z + sqrt(max(0.0, sphereZ2)));
                DepthOutput output;
                output.depthAndColor = float2(eyeDepth, input.red);
                output.depth = DeviceDepth(eyeDepth);
                return output;
            }
            ENDHLSL
        }

        Pass
        {
            Name "BilateralEyeDepth"
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ScreenVertex
            #pragma fragment BlurFragment

            float2 BlurFragment(ScreenVaryings input) : SV_Target
            {
                float2 center = SAMPLE_TEXTURE2D_LOD(_WaxDepthTexture, sampler_WaxDepthTexture, input.uv, 0).rg;
                // Zero is empty. Keep the particle silhouette; never blur the background into the wax.
                if (center.r <= 0.0)
                    return 0.0;
                float2 sum = 0.0;
                float2 weights = 0.0;
                [unroll]
                for (int tap = -4; tap <= 4; tap++)
                {
                    float2 sampleValue = SAMPLE_TEXTURE2D_LOD(_WaxDepthTexture, sampler_WaxDepthTexture,
                        input.uv + tap * _WaxBlurStep.xy, 0).rg;
                    if (sampleValue.r > 0.0)
                    {
                        float difference = (sampleValue.r - center.r) / _WaxBlurSigma;
                        float weight = exp(-0.125 * tap * tap - 0.5 * difference * difference);
                        sum.r += weight * sampleValue.r;
                        weights.r += weight;
                    }

                    // Reconstruct color locally, independently of the wider shape filter.
                    // Color edges stop the filter crossing a thin red/gold streak. The guide is
                    // the advected particle fraction, so uniformly mixed wax stays uniform.
                    float2 colorSample = SAMPLE_TEXTURE2D_LOD(_WaxDepthTexture, sampler_WaxDepthTexture,
                        input.uv + tap * _WaxColorBlurStep.xy, 0).rg;
                    if (colorSample.r > 0.0)
                    {
                        float depthDifference = (colorSample.r - center.r) / _WaxBlurSigma;
                        float colorDifference = (colorSample.g - center.g) / _WaxColorBlurSigma;
                        float colorWeight = exp(-0.125 * tap * tap
                            - 0.5 * (depthDifference * depthDifference + colorDifference * colorDifference));
                        sum.g += colorWeight * colorSample.g;
                        weights.g += colorWeight;
                    }
                }
                return sum / max(weights, 0.00001);
            }
            ENDHLSL
        }

        Pass
        {
            Name "SurfaceNormalsAndShade"
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ScreenVertex
            #pragma fragment SurfaceFragment

            struct SurfaceOutput
            {
                half4 color : SV_Target;
                float depth : SV_Depth;
            };

            float3 SurfaceDerivative(float2 uv, float2 stepUV, float centerDepth, float3 center)
            {
                float ahead = ReadEyeDepth(uv + stepUV);
                float behind = ReadEyeDepth(uv - stepUV);
                // One-sided differences avoid a normal reaching across a silhouette or a deep groove.
                if (ahead > 0.0 && (behind <= 0.0 || abs(ahead - centerDepth) <= abs(behind - centerDepth)))
                    return WorldPosition(uv + stepUV, ahead) - center;
                if (behind > 0.0)
                    return center - WorldPosition(uv - stepUV, behind);
                return WorldPosition(uv + stepUV, centerDepth) - center;
            }

            SurfaceOutput SurfaceFragment(ScreenVaryings input)
            {
                float eyeDepth = ReadEyeDepth(input.uv);
                clip(eyeDepth - 0.00001);
                float3 positionWS = WorldPosition(input.uv, eyeDepth);
                float3 dx = SurfaceDerivative(input.uv, float2(_WaxTexelSize.x, 0), eyeDepth, positionWS);
                float3 dy = SurfaceDerivative(input.uv, float2(0, _WaxTexelSize.y), eyeDepth, positionWS);
                float3 normal = normalize(cross(dx, dy));
                float3 view = GetWorldSpaceNormalizeViewDir(positionWS);
                normal *= dot(normal, view) < 0.0 ? -1.0 : 1.0;
                float3 light = normalize(float3(-0.5, 0.8, -0.35));
                float diffuse = saturate(dot(normal, light));
                float specular = pow(saturate(dot(normal, normalize(light + view))), 32);
                SurfaceOutput output;
                float red = SAMPLE_TEXTURE2D_LOD(_WaxDepthTexture, sampler_WaxDepthTexture, input.uv, 0).g;
                float3 color = lerp(_WaxGold.rgb, _WaxRed.rgb, red);
                output.color = half4(color * (0.32 + 0.68 * diffuse) + 0.27 * specular, 1);
                // Scene/head occlusion uses this surface depth, rather than an always-on-top overlay.
                output.depth = DeviceDepth(eyeDepth);
                return output;
            }
            ENDHLSL
        }
    }
}
