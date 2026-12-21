Shader "Sealingwax/Prototype Density Raymarch"
{
    Properties
    {
        _ShoulderNormalSmoothing ("Shoulder Normal Smoothing", Range(0, 1)) = 1.0
        _ShoulderNormalStep ("Shoulder Normal Tap Step (voxels)", Range(1, 4)) = 2.5
        _ShoulderNormalBand ("Shoulder Normal Y Band", Vector) = (0.05, 0.25, 0.82, 0.95)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite On
        ZTest LEqual

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "WaxSurfaceDetails.hlsl"
        #include "WaxFormedStampRay.hlsl"

        StructuredBuffer<float4> _WaxGrid;
        ByteAddressBuffer _WaxEdgeDistances;
        float4 _MatteRim; // Width in mm (zero disables), Ts, spoon active, particle radius.
        float4 _MatteStamp; // X offset, plane height, slope, protected radius.
        TEXTURE3D(_WaxDensityVolume);
        TEXTURE3D(_WaxColorVolume);
        TEXTURE3D(_WaxGlitterVolume);
        SAMPLER(sampler_WaxDensityVolume);
        float3 _InverseVolumeSize;
        float _DensityThreshold;
        float _RaymarchSteps;
        float _ColorCutoff;
        float _ColorEmphasisStrength;
        float _ColorEmphasisThresholdLo;
        float _ColorEmphasisThresholdHi;
        float4 _SpoonFloor;
        float _SpoonCurvature;
        float4 _SpoonContact; // Rim radius, particle radius, splat radius, local base height (mm).
        float4 _SpoonSpout; // Depth (mm), start radius (mm), cos(halfAngle), unused.
        float4x4 _WorldToSpoon;
        float _WaxGloss;
        float _WaxRim;
        float _WaxRelief;
        float _FormedEdgeSmoothing;
        float _ShoulderNormalSmoothing;
        float _ShoulderNormalStep;
        float4 _ShoulderNormalBand; // normal.y band: (sideLo, sideHi, topLo, topHi).
        float _GlitterBrightness;
        float _GlitterReferenceInverse;
        float _GlitterTransmissionDepth;
        float _GlitterAuroraShift;
        float4 _PowderBrush; // World XZ center (mm), inner and outer radii squared (mm^2).
        float4 _PowderTint;
        float4 _PenTrace; // Stamp offset, slope, minimum height and half groove width (zero width disables the pattern).
        float4 _PenTint; // Ink RGB and squared stamp radius (negative enables the rim, zero disables all ink).
        Texture2D<float> _PenHeightfield;
        SamplerState sampler_PenHeightfield;
        float _PenPatternMode; // 0 = groove strip, 1 = heightfield.
        float _PenRimWidth; // mm inside the footprint edge.
        float4 _ThinSheet; // Left edge X, thickness in mm (zero disables unless z > 0.5), full-top mode flag (>0.5), bonded/pressed flag.
        float4 _ThinSheetColor; // Linear RGB of the thin sheet color; alpha is coverage in full-top mode.
        float _DebugDisplayMode; // 0=normal, 1=hit mask, 2=hit depth, 3=geometry normal, 4=lighting normal.
        float4 _DebugLightDir; // xyz=normalized override light direction, w>0.5 enables override.

        struct RayVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 originWS : TEXCOORD0;
        };

        RayVaryings RayVertex(uint id : SV_VertexID)
        {
            // Orthographic projection is affine. Project the active box once per vertex,
            // expanding by a pixel for rasterization roundoff. RayInterval still clips
            // to the exact box, including for oblique views and the depth capture pass.
            float4 grid = _WaxGrid[0];
            float3 extent = 0.5 * _WaxGrid[1].xyz * grid.w;
            float2 centerCS = TransformWorldToHClip(grid.xyz + extent).xy;
            float2 extentCS = mul(abs((float3x3)UNITY_MATRIX_VP), extent).xy + 2.0 / _ScaledScreenParams.xy;
            // Two triangles with corners (0,1,2) and (3,2,1).
            uint corner = id < 3u ? id : 6u - id;
            float2 signs = 2.0 * float2(corner & 1u, corner >> 1u) - 1.0;
            RayVaryings output;
            output.positionCS = float4(clamp(centerCS + signs * extentCS, -1.0, 1.0), UNITY_NEAR_CLIP_VALUE, 1.0);
            output.originWS = ComputeWorldSpacePosition(output.positionCS, UNITY_MATRIX_I_VP);
            return output;
        }

        float4 ReadField(float3 position, float3 size)
        {
            // Only the active part of the allocated texture is written this frame.
            float3 uvw = clamp(position, 0.5, size - 0.5) * _InverseVolumeSize;
            return SAMPLE_TEXTURE3D_LOD(_WaxDensityVolume, sampler_WaxDensityVolume, uvw, 0);
        }

        float4 ReadColorField(float3 position, float3 size)
        {
            float3 uvw = clamp(position, 0.5, size - 0.5) * _InverseVolumeSize;
            return SAMPLE_TEXTURE3D_LOD(_WaxColorVolume, sampler_WaxDensityVolume, uvw, 0);
        }

        float SpoonSpoutNotch(float2 xz)
        {
            float r = length(xz);
            if (r <= _SpoonSpout.y || _SpoonSpout.x <= 0.0) return 0.0;
            float alignment = -xz.x / r;
            if (alignment <= _SpoonSpout.z) return 0.0;
            float radialRamp = smoothstep(_SpoonSpout.y, _SpoonContact.x, r);
            float angularRamp = smoothstep(_SpoonSpout.z, 1.0, alignment);
            return _SpoonSpout.x * radialRamp * angularRamp;
        }

        float2 SpoonSpoutNotchGradient(float2 xz)
        {
            float r = length(xz);
            if (r <= _SpoonSpout.y || _SpoonSpout.x <= 0.0) return 0.0;
            float2 dir = xz / r;
            float alignment = -dir.x;
            if (alignment <= _SpoonSpout.z) return 0.0;
            float invRadialSpan = 1.0 / (_SpoonContact.x - _SpoonSpout.y);
            float u = saturate((r - _SpoonSpout.y) * invRadialSpan);
            float radialRamp = u * u * (3.0 - 2.0 * u);
            float2 dRadialRamp = (6.0 * u * (1.0 - u) * invRadialSpan) * dir;
            float invAngularSpan = 1.0 / (1.0 - _SpoonSpout.z);
            float v = saturate((alignment - _SpoonSpout.z) * invAngularSpan);
            float angularRamp = v * v * (3.0 - 2.0 * v);
            float2 dAlignment = (float2(-1.0, 0.0) - alignment * dir) / r;
            float2 dAngularRamp = (6.0 * v * (1.0 - v) * invAngularSpan) * dAlignment;
            return _SpoonSpout.x * (angularRamp * dRadialRamp + radialRamp * dAngularRamp);
        }

        float4 ReadSurfaceField(float3 position, float3 size, float4 grid, float particleContact,
            BubbleCarveList formedBubbles)
        {
            float4 field = ReadField(position, size);
            [branch]
            if (_FormedPlane.w > 0.0 && _FormedBlend > 0.0)
            {
                float3 world = grid.xyz + position * grid.w;
                float2 local = FormedLocal(world.xz);
                if (dot(local, local) < _FormedPlane.w * _FormedPlane.w)
                {
                    float fillWeight = FormedFillWeight(local);
                    if (fillWeight > 0.0)
                    {
                        float gap = min(FormedCarvedTop(local, grid.w, formedBubbles) - world.y, world.y - FormedFloor);
                        float analytic = 2.0 * _DensityThreshold * saturate(0.5 + gap / (2.0 * grid.w));
                        field.r = lerp(field.r, analytic, _FormedBlend * fillWeight);
                        return field;
                    }
                }
            }
            [branch]
            if (particleContact > 0.0)
            {
                float3 world = grid.xyz + position * grid.w;
                float3 local = mul(_WorldToSpoon, float4(world, 1.0)).xyz;
                float r2 = dot(local.xz, local.xz);
                if (r2 < _SpoonContact.x * _SpoonContact.x)
                {
                    float2 slope = 2.0 * _SpoonCurvature * local.xz - SpoonSpoutNotchGradient(local.xz);
                    float3 normal = normalize(float3(-slope.x, 1.0, -slope.y));
                    float bowlY = _SpoonContact.w + _SpoonCurvature * r2 - SpoonSpoutNotch(local.xz);
                    float gap = (local.y - bowlY) * normal.y;
                    // Remove kernel/blur spill through the metal. A finite band leaves the pool
                    // on the tray below the spoon visible and the open rim free to pour.
                    if (gap < 0.0 && gap >= -_SpoonContact.z)
                    {
                        field.r *= 1.0 - particleContact;
                    }
                    else if (gap >= 0.0 && gap < _SpoonContact.y)
                    {
                        // Continue the particle density to the wall across the collision offset.
                        // Fade near the lip and retain the level reconstruction's rounded edge.
                        float rimWeight = smoothstep(0.0, _SpoonContact.y, _SpoonContact.x - sqrt(r2));
                        float inset = (_SpoonContact.y - gap) * rimWeight * particleContact;
                        float3 worldNormal = mul(normal, (float3x3)_WorldToSpoon);
                        field.r = max(field.r, ReadField(position + worldNormal * (inset / grid.w), size).r);
                    }
                }
            }
            return field;
        }

        float ReadEdgeDistance(float2 position, float2 size)
        {
            // Distances live at XZ column centers. Interpolate them before feathering the ink.
            float2 texel = clamp(position - 0.5, 0.0, size - 1.0);
            uint2 lo = (uint2)texel;
            uint2 hi = min(lo + 1u, (uint2)size - 1u);
            float2 blend = frac(texel);
            uint stride = (uint)round(rcp(_InverseVolumeSize.x));
            uint rowLo = lo.y * stride;
            uint rowHi = hi.y * stride;
            float front = lerp(asfloat(_WaxEdgeDistances.Load(4u * (rowLo + lo.x))),
                asfloat(_WaxEdgeDistances.Load(4u * (rowLo + hi.x))), blend.x);
            float back = lerp(asfloat(_WaxEdgeDistances.Load(4u * (rowHi + lo.x))),
                asfloat(_WaxEdgeDistances.Load(4u * (rowHi + hi.x))), blend.x);
            return lerp(front, back, blend.y);
        }

        float2 ReadTrayColumn(uint index, uint area, float worldY, float voxel)
        {
            uint packed = _WaxEdgeDistances.Load(4u * (index + 2u * area));
            float top = f16tof32(packed & 65535u);
            float distance = f16tof32(packed >> 16u);
            float cold = asfloat(_WaxEdgeDistances.Load(4u * (index + area)));
            // Gate each sample before filtering so a gap between layers cannot make a false surface.
            float sameLayer = 1.0 - smoothstep(voxel, voxel + 0.55, abs(worldY - top));
            return float2(distance, cold * sameLayer);
        }

        float MatteWeight(float2 position, float2 size, float3 world, float voxel)
        {
            float2 local = world.xz - float2(_MatteStamp.x, 0.0);
            if (_MatteStamp.w > 0.0 && dot(local, local) <= _MatteStamp.w * _MatteStamp.w
                && world.y >= _MatteStamp.y + _MatteStamp.z * local.x - 0.70) return 0.0;
            #if defined(WAX_SPOON_CONTACT)
            float3 bowl = mul(_WorldToSpoon, float4(world, 1.0)).xyz;
            float r2 = dot(bowl.xz, bowl.xz);
            if (r2 < _SpoonContact.x * _SpoonContact.x
                && bowl.y >= _SpoonContact.w + _SpoonCurvature * r2 - SpoonSpoutNotch(bowl.xz) - _SpoonContact.y) return 0.0;
            #endif
            float2 texel = clamp(position - 0.5, float2(0.0, 0.0), size - 1.0);
            uint2 lo = (uint2)texel;
            uint2 hi = min(lo + 1u, (uint2)size - 1u);
            float2 blend = frac(texel);
            uint2 extent = (uint2)round(rcp(_InverseVolumeSize.xz));
            uint area = extent.x * extent.y;
            uint rowLo = lo.y * extent.x;
            uint rowHi = hi.y * extent.x;
            float2 front = lerp(ReadTrayColumn(rowLo + lo.x, area, world.y, voxel),
                ReadTrayColumn(rowLo + hi.x, area, world.y, voxel), blend.x);
            float2 back = lerp(ReadTrayColumn(rowHi + lo.x, area, world.y, voxel),
                ReadTrayColumn(rowHi + hi.x, area, world.y, voxel), blend.x);
            float2 tray = lerp(front, back, blend.y);
            return tray.x >= 0.0 ? tray.y * (1.0 - smoothstep(0.7 * _MatteRim.x, _MatteRim.x, tray.x)) : 0.0;
        }

        float3 ReadGlitter(float3 position, float3 size)
        {
            // The glitter grid shares the origin and spans two density voxels per texel.
            float3 uvw = clamp(position, 1.0, 2.0 * ceil(0.5 * size) - 1.0) * _InverseVolumeSize;
            return SAMPLE_TEXTURE3D_LOD(_WaxGlitterVolume, sampler_WaxDensityVolume, uvw, 0).rgb;
        }

        float3 FlakeRandom(float3 cell)
        {
            float3 hash = frac(cell * float3(0.1031, 0.1030, 0.0973));
            hash += dot(hash, hash.yxz + 33.33);
            return frac((hash.xxy + hash.yxx) * hash.zyx);
        }

        struct GlitterLighting
        {
            float3 view;
            float3 normal;
            float3 keyHalf;
            float3 fillHalf;
            float3 aurora;
            float pixelRadius;
        };

        float3 FlakeReflection(float3 world, float3 fieldPosition, float3 size, float reach, GlitterLighting lighting)
        {
            const float CellSize = 0.65; // mm
            const float FlakeRadius = 0.095; // mm
            float3 lattice = world / CellSize;
            float3 random = FlakeRandom(floor(lattice));
            float3 offset = (frac(lattice) - lerp(0.23, 0.77, random)) * CellSize;
            float alongRay = dot(offset, lighting.view);
            float distanceToRay = length(offset - alongRay * lighting.view);
            float coverage = saturate((FlakeRadius + lighting.pixelRadius - distanceToRay) / (2.0 * lighting.pixelRadius));
            [branch]
            if (coverage <= 0.0 || abs(alongRay) >= reach) return 0.0;

            float3 amounts = ReadGlitter(fieldPosition, size);
            float total = amounts.x + amounts.y + amounts.z;
            // Each flake reflects one kind. Its odds follow the local mix, even when the kinds share a voxel.
            float choice = total * frac(dot(random, float3(13.37, 7.17, 3.51)));
            float3 tint = choice < amounts.x ? float3(1.0, 0.55, 0.12)
                : choice < amounts.x + amounts.y ? float3(0.73, 0.88, 1.0) : lighting.aurora;

            float3 flakeNormal = normalize(lighting.normal + 1.6 * (2.0 * random.zxy - 1.0));
            float lobe = saturate(max(dot(flakeNormal, lighting.keyHalf), dot(flakeNormal, lighting.fillHalf) - 0.04));
            lobe *= lobe;
            lobe *= lobe;
            lobe *= lobe;
            return tint * (coverage * lobe * lobe * saturate(total * _GlitterReferenceInverse));
        }

        float3 GlitterReflection(float4 grid, float3 size, float3 hit, float3 colorPosition, float availableDepth,
            GlitterLighting lighting)
        {
            const float SurfaceReach = 0.32; // mm on either side of the density crossing
            float3 worldHit = grid.xyz + hit * grid.w;
            float3 reflection = FlakeReflection(worldHit, colorPosition, size, SurfaceReach, lighting);

            // Stop at the first sampled exit, so flakes across an air gap don't shine through the front layer.
            // Five taps total including the surface. Interior light fades with its path through the wax.
            const int InteriorTaps = 4;
            float stride = (_GlitterTransmissionDepth - SurfaceReach) / InteriorTaps;
            [branch]
            if (stride > 0.0)
            {
                float transmission = 0.68;
                float depth = SurfaceReach + 0.5 * stride;
                [loop]
                for (int tap = 0; tap < InteriorTaps; tap++)
                {
                    if (depth >= availableDepth) break;
                    float3 interior = hit - lighting.view * (depth / grid.w);
                    if (ReadField(interior, size).r < _DensityThreshold) break;
                    float3 world = worldHit - lighting.view * depth;
                    reflection += transmission * FlakeReflection(world, interior, size, 0.5 * stride, lighting);
                    depth += stride;
                    transmission *= 0.68;
                }
            }
            return 4.0 * _GlitterBrightness * reflection;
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

        half4 Raymarch(RayVaryings input, out float eyeDepth, out float deviceDepth, bool allowDebug)
        {
            float4 grid = _WaxGrid[0];
            float4 composition = _WaxGrid[2]; // meanRGB, contrast.
            float4 spoonState = _WaxGrid[3]; // level, spoonBlend, 0, 0.
            #if defined(WAX_SPOON_CONTACT)
            // A nonzero analytic height also signals that the bowl still contains particles.
            float particleContact = _SpoonContact.x > 0.0 && spoonState.x > 0.0 ? 1.0 - spoonState.y : 0.0;
            #else
            // Compile out spoon contact at every march, refinement and normal tap for stamps.
            const float particleContact = 0.0;
            #endif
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
            BubbleCarveList formedBubbles = (BubbleCarveList)0;
            float formedHit = 1e20;
            bool formedActive = _FormedPlane.w > 0.0 && _FormedBlend > 0.0;
            float formedWeight = 0.0;
            bool fullFormed = false;
            [branch]
            if (formedActive)
            {
                formedBubbles = GatherFormedRayBubbles(input.originWS, direction,
                    interval.x * grid.w, interval.y * grid.w, grid.w, (uint)spoonState.z);
                formedHit = FirstFormedHit(input.originWS, direction,
                    interval.x * grid.w, interval.y * grid.w, grid.w, formedBubbles) / grid.w;
                if (formedHit < 1e19)
                {
                    float3 formedHitWorld = grid.xyz + (origin + formedHit * direction) * grid.w;
                    formedWeight = _FormedBlend * FormedFillWeight(FormedLocal(formedHitWorld.xz));
                    fullFormed = formedWeight >= 1.0;
                }
                // Still march the foreground shoulder. The analytic crossing caps this ray's search.
                if (fullFormed) interval.y = min(interval.y, formedHit);
            }
            float lower = interval.x;
            float upper = lower;
            float4 upperField = ReadSurfaceField(origin + upper * direction, size, grid, particleContact, formedBubbles);
            float lowerDensity = upperField.r;
            [loop]
            for (int i = 0; i < steps && upperField.r < _DensityThreshold && upper < interval.y; i++)
            {
                lower = upper;
                lowerDensity = upperField.r;
                upper = min(interval.x + (i + 1) * stride, interval.y);
                upperField = ReadSurfaceField(origin + upper * direction, size, grid, particleContact, formedBubbles);
            }
            bool exactFormedHit = fullFormed && upper >= formedHit;
            if (!exactFormedHit) clip(upperField.r - _DensityThreshold);
            // Refine the first threshold crossing for a stable silhouette and scene depth.
            if (!exactFormedHit)
            {
                [unroll]
                for (int refinement = 0; refinement < 4; refinement++)
                {
                    float middle = (lower + upper) * 0.5;
                    float4 middleField = ReadSurfaceField(origin + middle * direction, size, grid, particleContact, formedBubbles);
                    if (middleField.r >= _DensityThreshold)
                    {
                        upper = middle;
                        upperField = middleField;
                    }
                    else
                    {
                        lower = middle;
                        lowerDensity = middleField.r;
                    }
                }
            }
            // Linearly resolve the final bracket between refinement steps to avoid
            // bisection staircases across unpolished shoulder slopes as well.
            if (!exactFormedHit && upper > lower && upperField.r > lowerDensity)
                upper = lerp(lower, upper, saturate((_DensityThreshold - lowerDensity) / (upperField.r - lowerDensity)));
            float densityHit = upper;
            bool formedTransitionHit = false;
            [branch]
            if (formedActive && !fullFormed && formedHit < 1e19 && formedWeight > 0.0)
            {
                if (formedHit <= densityHit)
                {
                    formedTransitionHit = true;
                }
                else
                {
                    float3 densityWorld = grid.xyz + (origin + densityHit * direction) * grid.w;
                    float2 densityLocal = FormedLocal(densityWorld.xz);
                    if (dot(densityLocal, densityLocal) < _FormedPlane.w * _FormedPlane.w
                        && FormedFill(densityLocal) > 0.0)
                    {
                        formedTransitionHit = true;
                    }
                }
                if (formedTransitionHit)
                {
                    upper = lerp(densityHit, formedHit, formedWeight);
                    exactFormedHit = true;
                }
            }
            float3 hit = origin + upper * direction;
            float3 formedHitPos = formedTransitionHit ? (origin + formedHit * direction) : hit;
            float normalStep = exactFormedHit ? 0.5 * FormedPitch / grid.w : 1.0;
            float3 axis = float3(normalStep, 0.0, 0.0);
            float3 outward;
            [branch]
            if (!exactFormedHit && formedActive)
            {
                outward = float3(
                    ReadField(hit - axis.xyy, size).r - ReadField(hit + axis.xyy, size).r,
                    ReadField(hit - axis.yxy, size).r - ReadField(hit + axis.yxy, size).r,
                    ReadField(hit - axis.yyx, size).r - ReadField(hit + axis.yyx, size).r);
            }
            else
            {
                float3 samplePos = exactFormedHit ? formedHitPos : hit;
                outward = float3(
                    ReadSurfaceField(samplePos - axis.xyy, size, grid, particleContact, formedBubbles).r
                        - ReadSurfaceField(samplePos + axis.xyy, size, grid, particleContact, formedBubbles).r,
                    ReadSurfaceField(samplePos - axis.yxy, size, grid, particleContact, formedBubbles).r
                        - ReadSurfaceField(samplePos + axis.yxy, size, grid, particleContact, formedBubbles).r,
                    ReadSurfaceField(samplePos - axis.yyx, size, grid, particleContact, formedBubbles).r
                        - ReadSurfaceField(samplePos + axis.yyx, size, grid, particleContact, formedBubbles).r);
            }
            bool smoothFormedEdge = exactFormedHit && _FormedEdgeSmoothing > 0.0;
            float3 smoothedOutward = outward;
            [branch]
            if (exactFormedHit)
            {
                float3 world = grid.xyz + formedHitPos * grid.w;
                float2 local = FormedLocal(world.xz);
                const float Tap = 0.5 * FormedPitch;
                if (world.y > FormedFloor + Tap)
                {
                    float dx = FormedCarvedTop(local - float2(Tap, 0.0), grid.w, formedBubbles)
                        - FormedCarvedTop(local + float2(Tap, 0.0), grid.w, formedBubbles);
                    float dz = FormedCarvedTop(local - float2(0.0, Tap), grid.w, formedBubbles)
                        - FormedCarvedTop(local + float2(0.0, Tap), grid.w, formedBubbles);
                    outward = float3(dx, FormedPitch, dz);
                }
                smoothedOutward = outward;
                [branch]
                if (smoothFormedEdge)
                {
                    float tap = FormedPitch * clamp(_FormedEdgeSmoothing, 0.5, 1.5);
                    float smoothInterior = _FormedPlane.w - tap;
                    if (dot(local, local) < smoothInterior * smoothInterior && world.y > FormedFloor + tap)
                    {
                        float dx = FormedCarvedTop(local - float2(tap, 0.0), grid.w, formedBubbles)
                            - FormedCarvedTop(local + float2(tap, 0.0), grid.w, formedBubbles);
                        float dz = FormedCarvedTop(local - float2(0.0, tap), grid.w, formedBubbles)
                            - FormedCarvedTop(local + float2(0.0, tap), grid.w, formedBubbles);
                        smoothedOutward = float3(dx, 2.0 * tap, dz);
                    }
                }
            }
            float3 view = -direction;
            float3 normal = dot(outward, outward) > 1e-8 ? normalize(outward) : view;
            // Keep the original normal for thin-sheet depth and color sampling.
            float3 shadingNormal = normal;
            if (exactFormedHit)
            {
                if (smoothFormedEdge)
                    shadingNormal = dot(smoothedOutward, smoothedOutward) > 1e-8 ? normalize(smoothedOutward) : view;
                [branch]
                if (formedTransitionHit)
                {
                    float3 densityHitPos = origin + densityHit * direction;
                    float3 densityAxis = float3(1.0, 0.0, 0.0);
                    float3 densityOutward = float3(
                        ReadField(densityHitPos - densityAxis.xyy, size).r - ReadField(densityHitPos + densityAxis.xyy, size).r,
                        ReadField(densityHitPos - densityAxis.yxy, size).r - ReadField(densityHitPos + densityAxis.yxy, size).r,
                        ReadField(densityHitPos - densityAxis.yyx, size).r - ReadField(densityHitPos + densityAxis.yyx, size).r);
                    float3 densityNormal = dot(densityOutward, densityOutward) > 1e-8 ? normalize(densityOutward) : view;
                    float3 blendedNormal = lerp(densityNormal, normal, formedWeight);
                    normal = dot(blendedNormal, blendedNormal) > 1e-8 ? normalize(blendedNormal) : normal;
                    float3 blendedShading = lerp(densityNormal, shadingNormal, formedWeight);
                    shadingNormal = dot(blendedShading, blendedShading) > 1e-8 ? normalize(blendedShading) : normal;
                }
            }
            else if (_ShoulderNormalSmoothing > 0.0)
            {
                float shoulderBand = smoothstep(_ShoulderNormalBand.x,
                        max(_ShoulderNormalBand.x + 1e-4, _ShoulderNormalBand.y), normal.y)
                    * (1.0 - smoothstep(_ShoulderNormalBand.z,
                        max(_ShoulderNormalBand.z + 1e-4, _ShoulderNormalBand.w), normal.y));
                float shoulderWeight = saturate(_ShoulderNormalSmoothing) * shoulderBand;
                [branch]
                if (shoulderWeight > 0.0)
                {
                    float3 wideAxis = float3(max(1.0, _ShoulderNormalStep), 0.0, 0.0);
                    float3 shadingOutward;
                    [branch]
                    if (_FormedPlane.w > 0.0)
                    {
                        shadingOutward = float3(
                            ReadField(hit - wideAxis.xyy, size).r - ReadField(hit + wideAxis.xyy, size).r,
                            ReadField(hit - wideAxis.yxy, size).r - ReadField(hit + wideAxis.yxy, size).r,
                            ReadField(hit - wideAxis.yyx, size).r - ReadField(hit + wideAxis.yyx, size).r);
                    }
                    else
                    {
                        shadingOutward = float3(
                            ReadSurfaceField(hit - wideAxis.xyy, size, grid, particleContact, formedBubbles).r
                                - ReadSurfaceField(hit + wideAxis.xyy, size, grid, particleContact, formedBubbles).r,
                            ReadSurfaceField(hit - wideAxis.yxy, size, grid, particleContact, formedBubbles).r
                                - ReadSurfaceField(hit + wideAxis.yxy, size, grid, particleContact, formedBubbles).r,
                            ReadSurfaceField(hit - wideAxis.yyx, size, grid, particleContact, formedBubbles).r
                                - ReadSurfaceField(hit + wideAxis.yyx, size, grid, particleContact, formedBubbles).r);
                    }
                    if (dot(shadingOutward, shadingOutward) > 1e-8)
                    {
                        float3 wideNormal = normalize(shadingOutward);
                        float align = smoothstep(0.0, 0.25, dot(wideNormal, normal));
                        float3 blended = lerp(normal, wideNormal, shoulderWeight * align);
                        shadingNormal = dot(blended, blended) > 1e-8 ? normalize(blended) : normal;
                    }
                }
            }
            float sheetDepth = 0.0;
            float sheetAlpha = 0.0;
            bool fullTopSheet = _ThinSheet.z > 0.5;
            bool cap = false;
            [branch]
            if (fullTopSheet)
            {
                if (_ThinSheetColor.a > 0.0 && normal.y > 0.18)
                {
                    float topMask = smoothstep(0.18, 0.55, normal.y);
                    sheetAlpha = _ThinSheetColor.a * topMask;
                    if (_ThinSheet.y > 0.0)
                    {
                        float thickness = _ThinSheet.y * topMask;
                        sheetDepth = min(2.0 * thickness, thickness * normal.y / max(0.01, dot(normal, view)));
                    }
                    cap = true;
                }
            }
            else if (_ThinSheet.y > 0.0 && normal.y > 0.18)
            {
                // Extrude the local surface plane upward. Fade its thickness at the curved rim
                // so the base remains visible on the side. Resolve the cap or its cut edge
                // against the same plane, with no extra density taps or base-particle recoloring.
                float thickness = _ThinSheet.y * smoothstep(0.18, 0.55, normal.y);
                float capDepth = min(2.0 * thickness, thickness * normal.y / max(0.01, dot(normal, view)));
                float fromEdge = grid.x + hit.x * grid.w - _ThinSheet.x;
                cap = fromEdge + capDepth * view.x >= 0.0;
                if (cap) sheetDepth = capDepth;
                else if (fromEdge > 0.0) sheetDepth = -fromEdge / view.x;
            }
            float3 worldHit = grid.xyz + hit * grid.w;
            float3 lightingNormal = sheetDepth > 0.0 ? shadingNormal : WaxLightingNormal(worldHit, shadingNormal, grid.w);

            // Match the existing composite's raking light and studio reflections.
            const float3 defaultLight = normalize(float3(-0.84, 0.44, -0.31));
            float3 light = allowDebug && _DebugLightDir.w > 0.5 ? normalize(_DebugLightDir.xyz) : defaultLight;
            const float3 fill = normalize(float3(0.44, 0.82, 0.36));
            float diffuse = saturate(dot(lightingNormal, light));
            float3 reflected = reflect(-view, lightingNormal);
            float streak = pow(saturate(dot(reflected, light)), 12.0);
            float softReflection = pow(saturate(dot(reflected, fill)), 5.0);
            [branch]
            if (_MatteRim.x > 0.0 && sheetDepth <= 0.0 && normal.y > 0.0)
            {
                float matte = MatteWeight(hit.xz, size.xz, worldHit, grid.w) * smoothstep(0.0, 0.35, normal.y);
                streak *= 1.0 - 0.78 * matte;
                softReflection *= 1.0 - 0.28 * matte;
            }
            float grazing = 1.0 - saturate(dot(shadingNormal, view));
            float fresnel = grazing * grazing * (0.7 + _WaxRim);
            float reliefLight = 0.43 + 0.57 * diffuse;
            float relief = lerp(0.78, saturate(0.78 + 1.25 * (reliefLight - 0.78)), _WaxRelief);
            float3 reflection = float3(1.0, 0.91, 0.78) * (0.50 * streak)
                + float3(0.60, 0.77, 1.0) * (0.22 * softReflection + 0.12 * fresnel);
            float3 colorPosition = hit - normal * (0.375 * _ColorCutoff / grid.w);
            [branch]
            if (spoonState.y > 0.0)
            {
                float3 local = hit * grid.w + (grid.xyz - _SpoonFloor.xyz);
                float bowlHeight = _SpoonCurvature * dot(local.xz, local.xz);
                float spoonSurface = spoonState.y * smoothstep(-0.40, 0.15, local.y - bowlHeight);
                // Sample the advected color just below the reconstructed free surface.
                float colorDepth = clamp(local.y - bowlHeight - 0.5, 0.0, 0.75);
                colorPosition.y -= spoonSurface * (colorDepth / grid.w);
                // A nearby light gives even the flat part of the pool a visible highlight.
                float3 softbox = normalize(float3(-11.0, 26.0, 17.0) - local);
                float highlight = saturate(dot(reflected, softbox));
                float3 liquidReflection = float3(1.0, 0.93, 0.82) * (0.56 * pow(highlight, 16.0)
                    + 0.18 * pow(highlight, 4.0)) + float3(0.69, 0.82, 1.0) * (0.16 * fresnel);
                relief = lerp(relief, 0.90 + 0.10 * diffuse, spoonSurface);
                reflection = lerp(reflection, liquidReflection, spoonSurface);
            }
            float4 colorField = ReadColorField(colorPosition, size);
            float3 rawColor = colorField.w > 1e-5 ? saturate(colorField.rgb / colorField.w) : composition.xyz;
            // Color-difference boundary emphasis: push local color away from batch mean.
            // Strength 0 is strictly neutral (emphasizedColor == rawColor).
            float3 colorDelta = rawColor - composition.xyz;
            float colorDistance = length(colorDelta);
            float emphasisRamp = smoothstep(_ColorEmphasisThresholdLo, _ColorEmphasisThresholdHi, colorDistance);
            float colorContrast = max(composition.w, emphasisRamp);
            float3 emphasizedColor = saturate(composition.xyz + colorDelta * (1.0 + _ColorEmphasisStrength * emphasisRamp));
            float3 color = lerp(rawColor, emphasizedColor, _ColorCutoff * colorContrast);

            if (fullTopSheet)
            {
                if (sheetAlpha > 0.0)
                {
                    color = lerp(color, _ThinSheetColor.rgb, sheetAlpha);
                    reflection *= lerp(1.0, lerp(0.80, 1.05, _ThinSheet.w), sheetAlpha);
                }
            }
            else if (sheetDepth > 0.0)
            {
                color = _ThinSheetColor.rgb;
                // The opaque film shares the pressed relief and exposes its darker cut edge.
                relief *= cap ? 1.0 : 0.66;
                reflection *= cap ? lerp(0.75, 1.15, _ThinSheet.w) : 0.25;
            }

            float surfaceDistance = upper * grid.w - sheetDepth;
            eyeDepth = _ProjectionParams.y + surfaceDistance;
            deviceDepth = saturate(surfaceDistance / clipRange);
            #if UNITY_REVERSED_Z
                deviceDepth = 1.0 - deviceDepth;
            #endif
            [branch]
            if (allowDebug && _DebugDisplayMode > 0.5)
            {
                if (_DebugDisplayMode < 1.5)
                    return half4(1.0, 1.0, 1.0, 1.0);
                if (_DebugDisplayMode < 2.5)
                {
                    float3 boxExtent = 0.5 * size * grid.w;
                    float3 boxCenter = grid.xyz + boxExtent;
                    float centerDist = dot(boxCenter - input.originWS, direction);
                    float halfSpan = dot(abs(direction), boxExtent);
                    float depthNorm = saturate((surfaceDistance - (centerDist - halfSpan)) / max(1e-4, 2.0 * halfSpan));
                    float depthGray = 1.0 - depthNorm;
                    return half4(depthGray, depthGray, depthGray, 1.0);
                }
                if (_DebugDisplayMode < 3.5)
                    return half4(saturate(normal * 0.5 + 0.5), 1.0);
                return half4(saturate(lightingNormal * 0.5 + 0.5), 1.0);
            }
            float3 glitter = 0.0;
            [branch]
            if (_GlitterBrightness > 0.0 && (fullTopSheet ? sheetAlpha < 0.99 : sheetDepth <= 0.0))
            {
                GlitterLighting lighting;
                lighting.view = view;
                lighting.normal = shadingNormal;
                lighting.keyHalf = normalize(view + light);
                lighting.fillHalf = normalize(view + fill);
                float hue = saturate(2.0 * grazing) * _GlitterAuroraShift;
                float3 violet = float3(0.53, 0.25, 1.0);
                lighting.aurora = hue < 0.5 ? lerp(float3(0.16, 1.0, 0.78), violet, 2.0 * hue)
                    : lerp(violet, float3(1.0, 0.28, 0.42), 2.0 * hue - 1.0);
                lighting.pixelRadius = max(0.001, rcp(abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y));
                glitter = GlitterReflection(grid, size, hit, colorPosition, (interval.y - upper) * grid.w, lighting);
                if (fullTopSheet && sheetAlpha > 0.0) glitter *= 1.0 - sheetAlpha;
            }

            [branch]
            if (_PowderBrush.w > 0.0)
            {
                // Evaluate the brush only at the resolved wax hit. Upward-facing surfaces
                // catch powder from above, including the groove floor and sloping walls.
                float2 brushOffset = worldHit.xz - _PowderBrush.xy;
                float radiusSquared = dot(brushOffset, brushOffset);
                float powder = (1.0 - smoothstep(_PowderBrush.z, _PowderBrush.w, radiusSquared))
                    * smoothstep(0.0, 0.45, normal.y);
                [branch]
                if (powder > 0.0)
                {
                    const float GrainSize = 0.30; // mm
                    float pixelDiameter = 2.0 * rcp(abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y);
                    float grainWidth = GrainSize * max(0.25, saturate(dot(normal, view)));
                    float grainVisibility = saturate(1.0 - pixelDiameter / grainWidth);
                    float grain = FlakeRandom(floor(worldHit / GrainSize)).x - 0.5;
                    float3 powderColor = _PowderTint.rgb * (1.0 + 0.32 * grain * grainVisibility);
                    color = lerp(color, powderColor, 0.92 * powder);
                    float sheen = 1.0 - 0.88 * powder;
                    reflection *= sheen;
                    glitter *= sheen;
                }
            }
            [branch]
            if (_PenTint.w != 0.0)
            {
                // The recess in the head leaves a raised stripe. Use the first wax hit so a
                // missing section has no ink and any deeper wax exposed by a chip stays bare.
                float2 localXZ = worldHit.xz - float2(_PenTrace.x, 0.0);
                float distanceSquared = dot(localXZ, localXZ);
                float stampRadiusSquared = abs(_PenTint.w);
                float height = worldHit.y - _PenTrace.y * localXZ.x;
                float ink = 0.0;
                [branch]
                if (_PenPatternMode < 0.5)
                {
                    if (abs(localXZ.x) < _PenTrace.w && distanceSquared < stampRadiusSquared && height >= _PenTrace.z)
                    {
                        // The pen touches the crest, with reduced contact on sloping edges.
                        float facing = (normal.y - _PenTrace.y * normal.x) * rsqrt(1.0 + _PenTrace.y * _PenTrace.y);
                        ink = smoothstep(0.8, 0.95, facing);
                    }
                }
                else if (_PenTrace.w > 0.0 && distanceSquared < stampRadiusSquared && height >= _PenTrace.z)
                {
                    const float PenPatternDepthThreshold = 0.05; // mm
                    float penPatternDepth = _PenHeightfield.SampleLevel(sampler_PenHeightfield,
                        localXZ / FormedDiameter + 0.5, 0) * FormedDepthRange;
                    if (penPatternDepth >= PenPatternDepthThreshold)
                    {
                        float penFacing = (normal.y - _PenTrace.y * normal.x) * rsqrt(1.0 + _PenTrace.y * _PenTrace.y);
                        ink = smoothstep(0.8, 0.95, penFacing);
                    }
                }
                [branch]
                if (ink <= 0.0 && _PenTint.w < 0.0 && normal.y > 0.0)
                {
                    // Trace inward from the projected wax edge at the resolved surface hit.
                    const float RimFeather = 0.375; // mm
                    float centerDistance = ReadEdgeDistance(hit.xz, size.xz);
                    float rimDistance = centerDistance * grid.w;
                    // Damp the binary-EDT staircase on the inner transition with a 5-tap voxel average;
                    // keep the outer edge exact so paint never extends past the band beyond the previous tolerance.
                    float rimDistanceSmooth = 0.2 * (centerDistance
                        + ReadEdgeDistance(hit.xz + float2(-0.5, -0.5), size.xz)
                        + ReadEdgeDistance(hit.xz + float2(0.5, -0.5), size.xz)
                        + ReadEdgeDistance(hit.xz + float2(-0.5, 0.5), size.xz)
                        + ReadEdgeDistance(hit.xz + float2(0.5, 0.5), size.xz)) * grid.w;
                    float innerFeather = max(RimFeather, 0.30 * _PenRimWidth);
                    ink = smoothstep(0.0, RimFeather, rimDistance)
                        * (1.0 - smoothstep(_PenRimWidth - innerFeather, _PenRimWidth, rimDistanceSmooth))
                        * smoothstep(0.0, 0.45, normal.y);
                }
                if (ink > 0.0)
                {
                    color = lerp(color, _PenTint.rgb, ink);
                    glitter *= 1.0 - ink;
                }
            }
            return half4(color * relief + _WaxGloss * reflection + glitter, 1.0);
        }
        ENDHLSL

        Pass
        {
            Name "Raymarch"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_local_fragment _ WAX_SPOON_CONTACT
            #pragma vertex RayVertex
            #pragma fragment RayFragment

            half4 RayFragment(RayVaryings input, out float depth : SV_Depth) : SV_Target
            {
                float eyeDepth;
                return Raymarch(input, eyeDepth, depth, true);
            }
            ENDHLSL
        }

        Pass
        {
            Name "CaptureEyeDepth"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_local_fragment _ WAX_SPOON_CONTACT
            #pragma vertex RayVertex
            #pragma fragment CaptureFragment

            half4 CaptureFragment(RayVaryings input, out float depth : SV_Depth,
                out float2 captured : SV_Target1) : SV_Target0
            {
                float eyeDepth;
                half4 color = Raymarch(input, eyeDepth, depth, false);
                captured = float2(eyeDepth, _WaxGrid[3].y);
                return color;
            }
            ENDHLSL
        }
    }
}
