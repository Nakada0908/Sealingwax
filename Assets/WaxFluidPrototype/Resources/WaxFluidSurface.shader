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
        float4 _WaxFlowTexelSize;
        float4 _WaxFlowStep; // xy: full-size UV step for projection, zw: flow-texture UV step for reads.
        float _WaxDepthDiscontinuity;
        float4 _WaxBlurStep;
        float _WaxBlurSigma;
        float4 _WaxColorBlurStep;
        float _WaxColorBlurSigma;
        float _WaxColorDepthSigma;
        float _WaxColorUnitInverse;
        float _WaxGloss;
        float _WaxRim;
        float _WaxRelief;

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

        // Raw eye-depth texels are point-sampled R32G32B32A32 floats. For glue,
        // pack 16-bit blue and 8-bit opacity into the negative range of raw.a.
        // The two blur targets retain their normal depth + RGB representation.
        float PackSurfaceBlue(float blue, float opacity)
        {
            if (opacity >= 1.0) return blue;
            uint b = (uint)round(saturate(blue) * 65535.0);
            uint a = (uint)round(saturate(opacity) * 255.0);
            return -1.0 - (float)(b | (a << 16));
        }

        float2 UnpackSurfaceBlue(float packed)
        {
            if (packed >= 0.0) return float2(packed, 1.0);
            uint bits = (uint)(-1.0 - packed);
            return float2((bits & 65535u) / 65535.0, (bits >> 16) / 255.0);
        }

        float4 ReadSurfaceColor(float2 uv)
        {
            float4 field = SAMPLE_TEXTURE2D_LOD(_WaxDepthTexture, sampler_WaxDepthTexture, uv, 0);
            field.a = UnpackSurfaceBlue(field.a).x;
            return field;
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

            #include "../WaxParticleState.hlsl"
            #include "../WaxGlueColor.hlsl"
            StructuredBuffer<float4> _WaxPositions;
            StructuredBuffer<int4> _WaxColorUnits;
            struct SurfaceSplat
            {
                float4 axisX;
                float4 axisY;
                float4 axisZ;
            };
            StructuredBuffer<SurfaceSplat> _WaxSurfaceAnisotropy;
            float _WaxAnisotropyStrength;
            float _VisualRadius;
            float _WaxDepthRadius;

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 disk : TEXCOORD0;
                nointerpolation float4 centerDepthAndColor : TEXCOORD1;
                nointerpolation float4 cap : TEXCOORD2; // xy: depth slope, z: half chord, w: depth bias.
            };

            DepthVaryings DepthVertex(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                const float2 corners[6] = {
                    float2(-1, -1), float2(-1, 1), float2(1, 1),
                    float2(-1, -1), float2(1, 1), float2(1, -1)
                };
                DepthVaryings output;
                float4 particle = _WaxPositions[instanceID];
                if (particle.w >= WaxDiscarded)
                {
                    output = (DepthVaryings)0;
                    output.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                    return output;
                }
                output.disk = corners[vertexID];
                float2 offset = output.disk * _WaxDepthRadius;
                output.cap = float4(0.0, 0.0, _WaxDepthRadius, _WaxDepthRadius - _VisualRadius);
                [branch]
                if (_WaxAnisotropyStrength > 0.0)
                {
                    SurfaceSplat splat = _WaxSurfaceAnisotropy[instanceID];
                    float3 radiusDelta = float3(splat.axisX.w, splat.axisY.w, splat.axisZ.w);
                    [branch]
                    if (any(radiusDelta != 0.0))
                    {
                        float3 radii = _WaxDepthRadius * (1.0 + _WaxAnisotropyStrength * radiusDelta);
                        float3 axisX = mul((float3x3)UNITY_MATRIX_V, splat.axisX.xyz) * radii.x;
                        float3 axisY = mul((float3x3)UNITY_MATRIX_V, splat.axisY.xyz) * radii.y;
                        float3 axisZ = mul((float3x3)UNITY_MATRIX_V, splat.axisZ.xyz) * radii.z;
                        float3 viewX = float3(axisX.x, axisY.x, axisZ.x);
                        float3 viewY = float3(axisX.y, axisY.y, axisZ.y);
                        float3 viewZ = float3(axisX.z, axisY.z, axisZ.z);

                        // Factor the projected ellipse in view XY and complete the square
                        // along the orthographic ray. The quad corners enclose its unit disk.
                        float width = length(viewX);
                        float3 diskX = viewX / width;
                        float skew = dot(viewY, diskX);
                        float3 diskY = viewY - skew * diskX;
                        float height = length(diskY);
                        diskY /= height;
                        offset = float2(width * output.disk.x, dot(float2(skew, height), output.disk));
                        float2 slope = float2(dot(viewZ, diskX), dot(viewZ, diskY));
                        float depthRadius = length(viewZ);
                        float halfChord = sqrt(max(0.0, dot(viewZ, viewZ) - dot(slope, slope)));
                        output.cap = float4(slope, halfChord, depthRadius - _VisualRadius);
                    }
                }
                float3 centerVS = TransformWorldToView(particle.xyz);
                output.positionCS = mul(UNITY_MATRIX_P, float4(centerVS + float3(offset, 0.0), 1.0));
                int4 color = _WaxColorUnits[instanceID];
                float4 visibleColor = WaxApplyGlueOptics(saturate(color.xyz * _WaxColorUnitInverse), WaxGlueOptics(color.w));
                output.centerDepthAndColor = float4(-centerVS.z, visibleColor.rg, PackSurfaceBlue(visibleColor.b, visibleColor.a));
                return output;
            }

            struct DepthOutput
            {
                float4 depthAndColor : SV_Target;
                float depth : SV_Depth;
            };

            DepthOutput DepthFragment(DepthVaryings input)
            {
                float remaining = 1.0 - dot(input.disk, input.disk);
                clip(remaining);
                // Take the front root and keep the peak at the visual radius for head occlusion.
                float cap = dot(input.cap.xy, input.disk) + input.cap.z * sqrt(max(0.0, remaining)) - input.cap.w;
                float eyeDepth = input.centerDepthAndColor.x - cap;
                DepthOutput output;
                output.depthAndColor = float4(eyeDepth, input.centerDepthAndColor.yzw);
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

            float4 BlurFragment(ScreenVaryings input) : SV_Target
            {
                float4 center = ReadSurfaceColor(input.uv);
                // Zero is empty. Keep the particle silhouette; never blur the background into the wax.
                [branch]
                if (center.r <= 0.0)
                    return 0.0;
                // At tap zero both filters already have the center value and unit weight.
                float4 sum = center;
                float depthWeightSum = 1.0;
                float colorWeightSum = 1.0;
                float rimWeight = 0.0;
                [unroll]
                for (int tap = -4; tap <= 4; tap++)
                {
                    if (tap == 0) continue;
                    float4 sampleValue = ReadSurfaceColor(input.uv + tap * _WaxBlurStep.xy);
                    float spatialWeight = exp(-0.125 * tap * tap);
                    if (sampleValue.r <= 0.0)
                    {
                        rimWeight += spatialWeight;
                    }
                    else if (abs(sampleValue.r - center.r) <= _WaxDepthDiscontinuity)
                    {
                        float difference = (sampleValue.r - center.r) / _WaxBlurSigma;
                        float weight = spatialWeight * exp(-0.5 * difference * difference);
                        sum.r += weight * sampleValue.r;
                        depthWeightSum += weight;
                    }

                    // Reconstruct color locally, independently of the wider shape filter.
                    // Color edges stop the filter crossing thin color streaks.
                    float4 colorSample = ReadSurfaceColor(input.uv + tap * _WaxColorBlurStep.xy);
                    if (colorSample.r > 0.0)
                    {
                        float depthDifference = (colorSample.r - center.r) / _WaxColorDepthSigma;
                        float colorDifference = length(colorSample.gba - center.gba) / _WaxColorBlurSigma;
                        float colorWeight = spatialWeight
                            * exp(-0.5 * (depthDifference * depthDifference + colorDifference * colorDifference));
                        sum.gba += colorWeight * colorSample.gba;
                        colorWeightSum += colorWeight;
                    }
                }
                // Retain the splat depth near the silhouette so the filter does not flatten the lip.
                rimWeight *= _WaxRim;
                sum.r += rimWeight * center.r;
                depthWeightSum += rimWeight;
                return float4(sum.r / max(depthWeightSum, 0.00001), sum.gba / max(colorWeightSum, 0.00001));
            }
            ENDHLSL
        }

        Pass
        {
            Name "SurfaceNormalsAndShade"
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ScreenVertex
            #pragma fragment SurfaceFragment
            #include "WaxSurfaceDetails.hlsl"

            TEXTURE2D(_WaxNormalDepthTexture);
            TEXTURE2D(_WaxRawDepthTexture);
            float _WaxNormalStep;

            struct SurfaceOutput
            {
                half4 color : SV_Target;
                float depth : SV_Depth;
            };

            float NormalDepth(float2 uv, float detailDepth)
            {
                if (_WaxFlowTexelSize.x == 0.0 || detailDepth <= 0.0)
                    return detailDepth;

                // Match the 2x2 downsample grid, including a partial block at an odd target edge.
                float2 flowUV = uv * (0.5 * _WaxTexelSize.zw * _WaxFlowTexelSize.xy);
                float2 filtered = SAMPLE_TEXTURE2D_LOD(_WaxNormalDepthTexture, sampler_LinearClamp, flowUV, 0).rg;
                // Invalid cells contribute the full-resolution depth. Reject unrelated depth layers.
                float delta = filtered.r - filtered.g * detailDepth;
                return abs(delta) <= _WaxDepthDiscontinuity * filtered.g ? detailDepth + delta : detailDepth;
            }

            float3 SurfaceDerivative(float2 uv, float2 stepUV, float normalDepth, float3 center,
                out float recess)
            {
                float ahead = NormalDepth(uv + stepUV, ReadEyeDepth(uv + stepUV));
                float behind = NormalDepth(uv - stepUV, ReadEyeDepth(uv - stepUV));
                float aheadDelta = abs(ahead - normalDepth);
                float behindDelta = abs(behind - normalDepth);
                // Shade valleys in the reconstructed surface, including the stamp relief.
                recess = 0.0;
                if (ahead > 0.0 && behind > 0.0 && max(aheadDelta, behindDelta) <= _WaxDepthDiscontinuity)
                {
                    recess = saturate((normalDepth - max(ahead, behind)) * 8.0);
                    return WorldPosition(uv + stepUV, ahead) - WorldPosition(uv - stepUV, behind);
                }
                // Use the closer side at a silhouette or a depth discontinuity.
                if (ahead > 0.0 && (behind <= 0.0 || aheadDelta <= behindDelta))
                    return WorldPosition(uv + stepUV, ahead) - center;
                if (behind > 0.0)
                    return center - WorldPosition(uv - stepUV, behind);
                return WorldPosition(uv + stepUV, normalDepth) - center;
            }

            SurfaceOutput SurfaceFragment(ScreenVaryings input)
            {
                float4 depthAndColor = SAMPLE_TEXTURE2D_LOD(_WaxDepthTexture, sampler_WaxDepthTexture, input.uv, 0).rgba;
                float eyeDepth = depthAndColor.r;
                clip(eyeDepth - 0.00001);
                float normalDepth = NormalDepth(input.uv, eyeDepth);
                float3 positionWS = WorldPosition(input.uv, normalDepth);
                float2 stepUV = _WaxNormalStep * _WaxTexelSize.xy;
                float recessX, recessY;
                float3 dx = SurfaceDerivative(input.uv, float2(stepUV.x, 0), normalDepth, positionWS, recessX);
                float3 dy = SurfaceDerivative(input.uv, float2(0, stepUV.y), normalDepth, positionWS, recessY);
                float3 normal = normalize(cross(dx, dy));
                float3 view = GetWorldSpaceNormalizeViewDir(positionWS);
                normal *= dot(normal, view) < 0.0 ? -1.0 : 1.0;
                normal = WaxLightingNormal(WorldPosition(input.uv, eyeDepth), normal, 0.375);
                // 仮: world-space raking light and two studio reflections. Fresnel lifts grazing edges.
                const float3 light = normalize(float3(-0.84, 0.44, -0.31));
                const float3 fill = normalize(float3(0.44, 0.82, 0.36));
                float diffuse = saturate(dot(normal, light));
                float3 reflected = reflect(-view, normal);
                float streak = pow(saturate(dot(reflected, light)), 12.0);
                float softReflection = pow(saturate(dot(reflected, fill)), 5.0);
                float grazing = 1.0 - saturate(dot(normal, view));
                float fresnel = grazing * grazing;
                float reliefLight = (0.43 + 0.57 * diffuse) * (1.0 - 0.22 * max(recessX, recessY));
                // Keep the stamp relief legible after smoothing its slopes.
                float relief = lerp(0.78, saturate(0.78 + 1.25 * (reliefLight - 0.78)), _WaxRelief);
                float3 reflection = float3(1.0, 0.91, 0.78) * (0.50 * streak)
                    + float3(0.60, 0.77, 1.0) * (0.22 * softReflection + 0.12 * fresnel);
                SurfaceOutput output;
                float3 color = depthAndColor.gba;
                float packedBlue = SAMPLE_TEXTURE2D_LOD(_WaxRawDepthTexture, sampler_WaxDepthTexture, input.uv, 0).a;
                float opacity = UnpackSurfaceBlue(packedBlue).y;
                output.color = half4(color * relief + _WaxGloss * reflection, opacity);
                // Scene/head occlusion uses this surface depth, rather than an always-on-top overlay.
                output.depth = DeviceDepth(eyeDepth);
                return output;
            }
            ENDHLSL
        }

        Pass
        {
            Name "CurvatureDownsample"
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ScreenVertex
            #pragma fragment DownsampleFragment

            float2 DownsampleFragment(ScreenVaryings input) : SV_Target
            {
                float2 block = floor(input.uv * _WaxFlowTexelSize.zw);
                float2 uv = (2.0 * block + 0.5) * _WaxTexelSize.xy;
                float2 texel = _WaxTexelSize.xy;
                float4 depths = float4(ReadEyeDepth(uv), ReadEyeDepth(uv + float2(texel.x, 0.0)),
                    ReadEyeDepth(uv + float2(0.0, texel.y)), ReadEyeDepth(uv + texel));
                float farthest = max(max(depths.x, depths.y), max(depths.z, depths.w));
                if (farthest < 0.00001)
                    return 0.0;
                // Keep partial blocks and average only the foremost continuous surface.
                float4 covered = step(0.00001, depths);
                float4 occupied = lerp(farthest, depths, covered);
                float nearest = min(min(occupied.x, occupied.y), min(occupied.z, occupied.w));
                float4 weights = covered * step(depths - nearest, _WaxDepthDiscontinuity);
                return float2(dot(depths, weights) / dot(weights, float4(1.0, 1.0, 1.0, 1.0)), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "CurvatureFlow"
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ScreenVertex
            #pragma fragment CurvatureFragment

            float NeighborDelta(float2 uv, float center)
            {
                float neighbor = ReadEyeDepth(uv);
                float delta = neighbor - center;
                return neighbor > 0.0 && abs(delta) <= _WaxDepthDiscontinuity ? delta : 0.0;
            }

            float2 CurvatureFragment(ScreenVaryings input) : SV_Target
            {
                float center = ReadEyeDepth(input.uv);
                [branch]
                if (center <= 0.0)
                    return 0.0;

                float2 stepX = float2(_WaxFlowStep.z, 0.0);
                float2 stepY = float2(0.0, _WaxFlowStep.w);
                float left = NeighborDelta(input.uv - stepX, center);
                float right = NeighborDelta(input.uv + stepX, center);
                float down = NeighborDelta(input.uv - stepY, center);
                float up = NeighborDelta(input.uv + stepY, center);
                float mixed = NeighborDelta(input.uv + stepX + stepY, center)
                    - NeighborDelta(input.uv + stepX - stepY, center)
                    - NeighborDelta(input.uv - stepX + stepY, center)
                    + NeighborDelta(input.uv - stepX - stepY, center);

                // Mean-curvature flow of the orthographic eye-depth graph (van der Laan et al., I3D 2009).
                // For perspective, use the local pixel size at the center depth.
                float2 focal = abs(float2(UNITY_MATRIX_P[0][0], UNITY_MATRIX_P[1][1]));
                float2 pixelSize = 2.0 * _WaxFlowStep.xy * lerp(center, 1.0, unity_OrthoParams.w) / focal;
                float2 spacingSquared = pixelSize * pixelSize;
                float2 slope = 0.5 * float2(right - left, up - down) / pixelSize;
                float2 second = float2(right + left, up + down) / spacingSquared;
                mixed *= 0.25 / (pixelSize.x * pixelSize.y);
                float curvature = (dot(1.0 + slope.yx * slope.yx, second) - 2.0 * slope.x * slope.y * mixed)
                    / (1.0 + dot(slope, slope));
                // Explicit Euler step under the 2D diffusion limit. Bound the mixed term's overshoot.
                float delta = 0.2 * min(spacingSquared.x, spacingSquared.y) * curvature;
                float low = min(0.0, min(min(left, right), min(down, up)));
                float high = max(0.0, max(max(left, right), max(down, up)));
                return float2(center + clamp(delta, low, high), 1.0);
            }
            ENDHLSL
        }
    }
}
