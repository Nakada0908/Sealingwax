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
        #include "../WaxGlueColor.hlsl"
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
        float4 _PenBakeBounds; // Seal center XZ and coating span for the planar trace capture.
        Texture2D<float> _PenHeightfield;
        SamplerState sampler_PenHeightfield;
        float _PenPatternMode; // 0 = groove strip, 1 = heightfield.
        float _PenRimWidth; // mm inside the footprint edge.
        Texture2D<float4> _FreehandPenTex;
        SamplerState sampler_FreehandPenTex;
        float4 _FreehandPenBounds; // Seal-local origin XZ (mm), inverse extent (1/mm), active flag (>0.5).
        float4 _ThinSheet; // Center X, thickness in mm (zero disables unless z > 0.5), full-top mode flag (>0.5), bonded/pressed flag.
        float4 _ThinSheetColor; // Linear RGB of the thin sheet color; alpha is coverage in full-top mode.
        float4 _ThinSheetContour; // Center XZ (mm), nominal radius (mm; <=0 uses full-top fallback), normalized seed.
        float4 _ThinSheetStyle;   // Coverage scale, grade thinness (0=Normal, 1=Thin), unused, unused.
        float4 _ThinSheetMarbleA; // Optional multi-color marble slot 0 (linear RGB, cumulative fraction; <=0 disables).
        float4 _ThinSheetMarbleB; // Optional multi-color marble slot 1 (linear RGB, cumulative fraction).
        float4 _ThinSheetMarbleC; // Optional multi-color marble slot 2 (linear RGB, cumulative fraction).
        StructuredBuffer<float4> _ThinSheetMarbleColors; // Same packing, all colors of sheets with >3 colors.
        int _ThinSheetMarbleColorCount;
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

        RayVaryings PenBakeVertex(uint id : SV_VertexID)
        {
            uint corner = id < 3u ? id : 6u - id;
            float2 signs = 2.0 * float2(corner & 1u, corner >> 1u) - 1.0;
            RayVaryings output;
            output.positionCS = float4(signs, UNITY_NEAR_CLIP_VALUE, 1.0);
            output.originWS = float3(_PenBakeBounds.x + signs.x * _PenBakeBounds.z * 0.5,
                _WaxGrid[0].y + _WaxGrid[1].y * _WaxGrid[0].w + 1.0,
                _PenBakeBounds.y + signs.y * _PenBakeBounds.z * 0.5);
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

        float SheetHash21(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }

        float SheetValueNoise(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            float a = SheetHash21(i);
            float b = SheetHash21(i + float2(1.0, 0.0));
            float c = SheetHash21(i + float2(0.0, 1.0));
            float d = SheetHash21(i + float2(1.0, 1.0));
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y) * 2.0 - 1.0;
        }

        float SheetFbm(float2 p)
        {
            const float2x2 rot = float2x2(0.8, 0.6, -0.6, 0.8);
            float value = 0.0;
            float amp = 0.55;
            value += amp * SheetValueNoise(p);
            p = mul(rot, p * 2.03) + float2(13.7, 9.2);
            amp *= 0.5;
            value += amp * SheetValueNoise(p);
            p = mul(rot, p * 2.07) + float2(5.1, 23.4);
            amp *= 0.5;
            value += amp * SheetValueNoise(p);
            return value;
        }

        float EvaluateOrganicSheetMask(float2 worldXZ, float4 contour,
            float thinness, out float mottle)
        {
            float2 local = worldXZ - contour.xy;
            float radius = contour.z;
            float seed = contour.w;

            // Slight seed-driven ovality and rotation so each peeled film reads as hand-formed.
            float aspect = 1.0 + (frac(seed * 0.3719) - 0.5) * 0.14;
            float rotAngle = frac(seed * 0.6180339) * 6.2831853;
            float sr = sin(rotAngle);
            float cr = cos(rotAngle);
            float2 ovalLocal = float2(cr * local.x + sr * local.y, (-sr * local.x + cr * local.y) * aspect);

            float dist = length(ovalLocal);
            float2 dir = ovalLocal / max(dist, 1e-4);
            // Chebyshev trig expansion for 2nd/3rd/4th angular lobes without an atan2 seam.
            float c1 = dir.x;
            float s1 = dir.y;
            float c2 = c1 * c1 - s1 * s1;
            float s2 = 2.0 * c1 * s1;
            float c3 = c2 * c1 - s2 * s1;
            float s3 = s2 * c1 + c2 * s1;
            float c4 = c2 * c2 - s2 * s2;
            float s4 = 2.0 * c2 * s2;
            float angWobble = (0.045 * (c2 * cos(seed * 1.7) + s2 * sin(seed * 1.7))
                + 0.035 * (c3 * cos(seed * 2.9) + s3 * sin(seed * 2.9))
                + 0.020 * (c4 * cos(seed * 4.3) + s4 * sin(seed * 4.3)))
                * smoothstep(0.0, 0.25 * radius, dist);

            float2 seedOffset = float2(seed * 1.13, seed * 0.71);
            float nMed = SheetFbm(local * 0.22 + seedOffset);
            float nFine = SheetFbm(local * 0.65 + seedOffset * 1.9 + float2(7.3, 19.1));

            float wobble = clamp(angWobble + 0.10 * nMed + 0.045 * nFine, -0.28, 0.28);
            float effRadius = radius * (1.0 + wobble);
            float distInside = effRadius - dist;

            float feather = lerp(max(2.2, 0.22 * radius), max(2.8, 0.28 * radius), thinness);
            float radialT = saturate((distInside + 0.35 * feather * nFine + 0.25 * feather) / (1.25 * feather));
            float radialMask = radialT * radialT * (3.0 - 2.0 * radialT);

            float shapeMask = radialMask;
            mottle = saturate(1.0 + lerp(0.10, 0.22, thinness) * (0.65 * nMed + 0.35 * nFine));
            return shapeMask;
        }

        float3 EvaluateExtendedSheetMarble(float t)
        {
            // Find the color band in logarithmic time even when diffusion has made
            // every residue particle a distinct color. This is a read-only GPU buffer.
            uint lo = 0;
            uint hi = (uint)_ThinSheetMarbleColorCount - 1;
            [loop]
            while (lo < hi)
            {
                uint mid = lo + (hi - lo) / 2;
                if (t <= _ThinSheetMarbleColors[mid].a) hi = mid;
                else lo = mid + 1;
            }

            float4 current = _ThinSheetMarbleColors[lo];
            float start = 0.0;
            // Keep smoothstep seams, but limit their width for small bands so no
            // recorded color is hidden by overlapping transitions. At least the
            // central 10% of each band retains the original color.
            const float halfWidth = 0.08;
            const float bandBlendShare = 0.45;
            [branch]
            if (lo > 0)
            {
                float4 previous = _ThinSheetMarbleColors[lo - 1];
                start = previous.a;
                float previousStart = 0.0;
                [branch]
                if (lo > 1) previousStart = _ThinSheetMarbleColors[lo - 2].a;
                float width = min(halfWidth, bandBlendShare * min(start - previousStart, current.a - start));
                if (t < start + width)
                    return lerp(previous.rgb, current.rgb, smoothstep(start - width, start + width, t));
            }
            [branch]
            if (lo + 1 < (uint)_ThinSheetMarbleColorCount)
            {
                float4 next = _ThinSheetMarbleColors[lo + 1];
                float width = min(halfWidth, bandBlendShare * min(current.a - start, next.a - current.a));
                if (t > current.a - width)
                    return lerp(current.rgb, next.rgb, smoothstep(current.a - width, current.a + width, t));
            }
            return current.rgb;
        }

        float3 EvaluateSheetColor(float2 worldXZ, float4 contour)
        {
            if (_ThinSheetMarbleA.a <= 0.0) return _ThinSheetColor.rgb;
            float2 uv = (worldXZ - contour.xy) / max(contour.z, 1.0);
            float seed = contour.w;
            float warpX = 0.38 * SheetFbm(uv * 2.1 + float2(seed * 0.9, seed * 1.4));
            float warpY = 0.38 * SheetFbm(uv * 2.3 + float2(seed * 1.7 + 11.3, seed * 0.5 + 4.7));
            float field = 0.5 + 0.5 * sin(3.6 * (uv.x + warpX) + 1.8 * (uv.y + warpY) + seed * 3.1);
            float t = saturate(field + 0.16 * SheetFbm(uv * 3.4 - float2(seed * 0.6, seed * 1.2)));

            [branch]
            if (_ThinSheetMarbleColorCount > 3) return EvaluateExtendedSheetMarble(t);

            const float halfWidth = 0.08;
            float b0 = _ThinSheetMarbleA.a;
            float3 col = lerp(_ThinSheetMarbleA.rgb, _ThinSheetMarbleB.rgb,
                smoothstep(b0 - halfWidth, b0 + halfWidth, t));
            if (_ThinSheetMarbleC.a > 0.0)
            {
                float b1 = _ThinSheetMarbleB.a;
                col = lerp(col, _ThinSheetMarbleC.rgb,
                    smoothstep(b1 - halfWidth, b1 + halfWidth, t));
            }
            return col;
        }

        float SampleShoulderDensity(float3 position, float3 size, float4 grid, float particleContact,
            BubbleCarveList formedBubbles, bool useRawField)
        {
            return useRawField
                ? ReadField(position, size).r
                : ReadSurfaceField(position, size, grid, particleContact, formedBubbles).r;
        }

        bool FindIsoSurfaceOffset(float3 basePos, float3 normal, float3 size, float4 grid, float particleContact,
            BubbleCarveList formedBubbles, bool useRawField, out float offset)
        {
            const float SearchStep = 0.8;
            float v0 = SampleShoulderDensity(basePos, size, grid, particleContact, formedBubbles, useRawField);
            float sgn = v0 >= _DensityThreshold ? 1.0 : -1.0;
            float sPrev = 0.0;
            float vPrev = v0;
            bool found = false;
            float sCur = 0.0;
            float vCur = v0;
            [loop]
            for (int m = 1; m <= 3; m++)
            {
                sCur = sgn * (float)m * SearchStep;
                vCur = SampleShoulderDensity(basePos + sCur * normal, size, grid, particleContact, formedBubbles, useRawField);
                if ((vCur - _DensityThreshold) * (vPrev - _DensityThreshold) <= 0.0)
                {
                    found = true;
                    break;
                }
                sPrev = sCur;
                vPrev = vCur;
            }
            if (!found)
            {
                offset = 0.0;
                return false;
            }
            float denom = vCur - vPrev;
            float t = abs(denom) > 1e-8 ? saturate((_DensityThreshold - vPrev) / denom) : 0.5;
            float sMid = lerp(sPrev, sCur, t);
            float vMid = SampleShoulderDensity(basePos + sMid * normal, size, grid, particleContact, formedBubbles, useRawField);
            if ((vMid - _DensityThreshold) * (vPrev - _DensityThreshold) <= 0.0)
            {
                float d2 = vMid - vPrev;
                float t2 = abs(d2) > 1e-8 ? saturate((_DensityThreshold - vPrev) / d2) : 0.5;
                offset = lerp(sPrev, sMid, t2);
            }
            else
            {
                float d2 = vCur - vMid;
                float t2 = abs(d2) > 1e-8 ? saturate((_DensityThreshold - vMid) / d2) : 0.5;
                offset = lerp(sMid, sCur, t2);
            }
            return true;
        }

        void AccumulateIsoPair(float3 hit, float3 normal, float3 dir, float2 uv, float tapStep, float invSpan,
            float3 size, float4 grid, float particleContact, BubbleCarveList formedBubbles, bool useRawField,
            inout float m00, inout float m01, inout float m11, inout float b0, inout float b1)
        {
            const float MaxOffset = 2.4;
            float sPos, sNeg;
            if (FindIsoSurfaceOffset(hit + tapStep * dir, normal, size, grid, particleContact, formedBubbles, useRawField, sPos)
                && FindIsoSurfaceOffset(hit - tapStep * dir, normal, size, grid, particleContact, formedBubbles, useRawField, sNeg))
            {
                float wp = (1.0 - smoothstep(0.65 * MaxOffset, MaxOffset, abs(sPos)))
                    * (1.0 - smoothstep(0.65 * MaxOffset, MaxOffset, abs(sNeg)));
                if (wp > 0.0)
                {
                    float g = (sPos - sNeg) * invSpan;
                    m00 += wp * uv.x * uv.x;
                    m01 += wp * uv.x * uv.y;
                    m11 += wp * uv.y * uv.y;
                    b0 += wp * g * uv.x;
                    b1 += wp * g * uv.y;
                }
            }
        }

        void ComputeIsoDepthNormal(float3 hit, float3 normal, float tapStep,
            float3 size, float4 grid, float particleContact, BubbleCarveList formedBubbles, bool useRawField,
            out float3 depthNormal, out float confidence)
        {
            float inv = rcp(1.0 + max(0.0, normal.y));
            float3 t1 = float3(1.0 - normal.x * normal.x * inv, -normal.x, -normal.x * normal.z * inv);
            float3 t2 = float3(-normal.x * normal.z * inv, -normal.z, 1.0 - normal.z * normal.z * inv);
            float invSpan = rcp(2.0 * max(tapStep, 1e-4));
            const float InvSqrt2 = 0.70710678118;

            float m00 = 0.0;
            float m01 = 0.0;
            float m11 = 0.0;
            float b0 = 0.0;
            float b1 = 0.0;

            AccumulateIsoPair(hit, normal, t1, float2(1.0, 0.0), tapStep, invSpan,
                size, grid, particleContact, formedBubbles, useRawField, m00, m01, m11, b0, b1);
            AccumulateIsoPair(hit, normal, t2, float2(0.0, 1.0), tapStep, invSpan,
                size, grid, particleContact, formedBubbles, useRawField, m00, m01, m11, b0, b1);
            AccumulateIsoPair(hit, normal, (t1 + t2) * InvSqrt2, float2(InvSqrt2, InvSqrt2), tapStep, invSpan,
                size, grid, particleContact, formedBubbles, useRawField, m00, m01, m11, b0, b1);
            AccumulateIsoPair(hit, normal, (-t1 + t2) * InvSqrt2, float2(-InvSqrt2, InvSqrt2), tapStep, invSpan,
                size, grid, particleContact, formedBubbles, useRawField, m00, m01, m11, b0, b1);

            float det = m00 * m11 - m01 * m01;
            if (det <= 1e-4)
            {
                depthNormal = normal;
                confidence = 0.0;
                return;
            }
            float invDet = rcp(det);
            float gu = (m11 * b0 - m01 * b1) * invDet;
            float gv = (-m01 * b0 + m00 * b1) * invDet;
            float3 candidate = normal - gu * t1 - gv * t2;
            if (dot(candidate, candidate) <= 1e-8)
            {
                depthNormal = normal;
                confidence = 0.0;
                return;
            }
            depthNormal = normalize(candidate);
            confidence = smoothstep(0.05, 0.6, det) * smoothstep(0.5, 0.85, dot(depthNormal, normal));
        }

        half4 Raymarch(RayVaryings input, out float eyeDepth, out float deviceDepth, bool allowDebug, bool bakePen)
        {
            float4 grid = _WaxGrid[0];
            float4 composition = _WaxGrid[2]; // meanRGB, contrast.
            float4 spoonState = _WaxGrid[3]; // level, spoonBlend, active bubble end, packed glue optics.
            #if defined(WAX_SPOON_CONTACT)
            // A nonzero analytic height also signals that the bowl still contains particles.
            float particleContact = _SpoonContact.x > 0.0 && spoonState.x > 0.0 ? 1.0 - spoonState.y : 0.0;
            #else
            // Compile out spoon contact at every march, refinement and normal tap for stamps.
            const float particleContact = 0.0;
            #endif
            float3 size = _WaxGrid[1].xyz;
            float3 origin = (input.originWS - grid.xyz) / grid.w;
            float3 direction = bakePen ? float3(0.0, -1.0, 0.0) : -UNITY_MATRIX_V[2].xyz;
            float clipRange = bakePen ? size.y * grid.w + 2.0 : _ProjectionParams.z - _ProjectionParams.y;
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
            float3 worldHit = grid.xyz + hit * grid.w;
            // Keep the original normal for thin-sheet depth and color sampling.
            float3 shadingNormal = normal;
            float rimStabilizeWeight = 0.0;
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
                else if (_ShoulderNormalSmoothing > 0.0)
                {
                    float2 local = FormedLocal(worldHit.xz);
                    float localRadius = length(local);
                    float radialMargin = smoothstep(_FormedPlane.w - 1.5, _FormedPlane.w - 0.3, localRadius);
                    float planeY = _FormedPlane.y + _FormedPlane.z * local.x;
                    float flatMargin = 1.0 - smoothstep(0.01, 0.05, abs(worldHit.y - planeY));
                    float sideBand = smoothstep(_ShoulderNormalBand.x,
                        max(_ShoulderNormalBand.x + 1e-4, _ShoulderNormalBand.y), normal.y);
                    float marginWeight = saturate(_ShoulderNormalSmoothing) * _FormedBlend * radialMargin * flatMargin * sideBand;
                    [branch]
                    if (marginWeight > 0.0)
                    {
                        float tapStep = min(max(1.0, _ShoulderNormalStep), max(1.0, 0.90 / max(grid.w, 1e-4)));
                        float3 depthNormal;
                        float confidence;
                        ComputeIsoDepthNormal(hit, normal, tapStep, size, grid, particleContact, formedBubbles, true,
                            depthNormal, confidence);
                        float blend = marginWeight * confidence;
                        if (blend > 0.0)
                        {
                            float3 blended = lerp(shadingNormal, depthNormal, blend);
                            shadingNormal = dot(blended, blended) > 1e-8 ? normalize(blended) : shadingNormal;
                            rimStabilizeWeight = blend;
                        }
                    }
                }
            }
            else if (_ShoulderNormalSmoothing > 0.0)
            {
                float sideBand = smoothstep(_ShoulderNormalBand.x,
                    max(_ShoulderNormalBand.x + 1e-4, _ShoulderNormalBand.y), normal.y);
                float upperBand = 1.0 - smoothstep(_ShoulderNormalBand.z,
                    max(_ShoulderNormalBand.z + 1e-4, _ShoulderNormalBand.w), normal.y);
                float formedRimMask = formedActive
                    ? _FormedBlend * smoothstep(_FormedPlane.w - 1.5, _FormedPlane.w - 0.3, length(FormedLocal(worldHit.xz)))
                    : 0.0;
                float shoulderBand = sideBand * max(upperBand, formedRimMask);
                float shoulderWeight = saturate(_ShoulderNormalSmoothing) * shoulderBand;
                [branch]
                if (shoulderWeight > 0.0)
                {
                    float tapStep = min(max(1.0, _ShoulderNormalStep), max(1.0, 0.90 / max(grid.w, 1e-4)));
                    bool useRawField = _FormedPlane.w > 0.0 || particleContact <= 0.0;
                    float3 depthNormal;
                    float confidence;
                    ComputeIsoDepthNormal(hit, normal, tapStep, size, grid, particleContact, formedBubbles, useRawField,
                        depthNormal, confidence);
                    if (confidence > 0.0)
                    {
                        float3 blended = lerp(normal, depthNormal, shoulderWeight * confidence);
                        shadingNormal = dot(blended, blended) > 1e-8 ? normalize(blended) : normal;
                        rimStabilizeWeight = formedRimMask * sideBand * saturate(_ShoulderNormalSmoothing) * confidence;
                    }
                }
            }
            float sheetDepth = 0.0;
            float sheetAlpha = 0.0;
            float3 sheetNormal = shadingNormal;
            bool organicSheet = _ThinSheetContour.z > 0.0;
            bool fullTopSheet = _ThinSheet.z > 0.5;
            [branch]
            if (organicSheet)
            {
                float baseCoverage = _ThinSheetColor.a * _ThinSheetStyle.x;
                if (baseCoverage > 0.0 && (fullTopSheet || _ThinSheet.y > 0.0) && normal.y > 0.18)
                {
                    float topMask = smoothstep(0.18, 0.55, normal.y);
                    float thinness = saturate(_ThinSheetStyle.y);
                    float mottle;
                    float shapeMask = EvaluateOrganicSheetMask(worldHit.xz, _ThinSheetContour, thinness, mottle);
                    if (shapeMask > 0.0)
                    {
                        sheetAlpha = saturate(baseCoverage * topMask * shapeMask * mottle);
                        if (_ThinSheet.y > 0.0)
                        {
                            float localThickness = _ThinSheet.y * topMask * shapeMask * mottle;
                            sheetDepth = min(2.0 * localThickness,
                                localThickness * normal.y / max(0.01, dot(normal, view)));
                            if (localThickness > 0.002)
                            {
                                const float eps = 0.45;
                                float dummyMottle;
                                float mx = EvaluateOrganicSheetMask(worldHit.xz + float2(eps, 0.0),
                                    _ThinSheetContour, thinness, dummyMottle);
                                float mz = EvaluateOrganicSheetMask(worldHit.xz + float2(0.0, eps),
                                    _ThinSheetContour, thinness, dummyMottle);
                                float slopeScale = _ThinSheet.y * topMask * 2.2;
                                float3 edgeTilt = float3((shapeMask - mx) * slopeScale, 0.0,
                                    (shapeMask - mz) * slopeScale);
                                sheetNormal = normalize(shadingNormal + edgeTilt);
                            }
                        }
                    }
                }
            }
            else if (fullTopSheet)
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
                }
            }
            float3 baseLightingNormal = WaxLightingNormal(worldHit, shadingNormal, grid.w);
            float3 lightingNormal = organicSheet
                ? normalize(lerp(baseLightingNormal, sheetNormal, sheetAlpha))
                : (sheetDepth > 0.0 ? shadingNormal : baseLightingNormal);

            // Match the existing composite's raking light and studio reflections.
            const float3 defaultLight = normalize(float3(-0.84, 0.44, -0.31));
            float3 light = allowDebug && _DebugLightDir.w > 0.5 ? normalize(_DebugLightDir.xyz) : defaultLight;
            const float3 fill = normalize(float3(0.44, 0.82, 0.36));
            float diffuse = saturate(dot(lightingNormal, light));
            float3 reflected = reflect(-view, lightingNormal);
            float streakExponent = lerp(12.0, 8.0, rimStabilizeWeight);
            float streak = pow(saturate(dot(reflected, light)), streakExponent) * lerp(1.0, 0.85, rimStabilizeWeight);
            float softReflection = pow(saturate(dot(reflected, fill)), 5.0);
            [branch]
            if (_MatteRim.x > 0.0 && (organicSheet ? sheetAlpha < 0.99 : sheetDepth <= 0.0) && normal.y > 0.0)
            {
                float matte = MatteWeight(hit.xz, size.xz, worldHit, grid.w) * smoothstep(0.0, 0.35, normal.y);
                if (organicSheet) matte *= 1.0 - sheetAlpha;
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
            // The two density-volume channels are color-weighted, just like RGB.
            float2 glueOptics = colorField.w > 1e-5
                ? ReadField(colorPosition, size).gb / colorField.w
                : WaxUnpackGlueOptics(spoonState.w);
            float4 glueColor = WaxApplyGlueOptics(color, glueOptics);
            color = glueColor.rgb;
            float opacity = glueColor.a;

            if (organicSheet)
            {
                if (sheetAlpha > 0.0)
                {
                    float3 sheetColor = EvaluateSheetColor(worldHit.xz, _ThinSheetContour);
                    color = lerp(color, sheetColor, sheetAlpha);
                    reflection *= lerp(1.0, lerp(0.80, 1.06, _ThinSheet.w), sheetAlpha);
                }
            }
            else if (fullTopSheet)
            {
                if (sheetAlpha > 0.0)
                {
                    color = lerp(color, _ThinSheetColor.rgb, sheetAlpha);
                    reflection *= lerp(1.0, lerp(0.80, 1.05, _ThinSheet.w), sheetAlpha);
                }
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
            if (_GlitterBrightness > 0.0 && ((organicSheet || fullTopSheet) ? sheetAlpha < 0.99 : sheetDepth <= 0.0))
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
                if ((organicSheet || fullTopSheet) && sheetAlpha > 0.0) glitter *= 1.0 - sheetAlpha;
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
            float penInk = 0.0;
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
                penInk = ink;
            }
            if (bakePen) return half4(_PenTint.rgb * penInk, penInk);
            [branch]
            if (_FreehandPenBounds.w > 0.5)
            {
                float2 freehandUV = (worldHit.xz - _FreehandPenBounds.xy) * _FreehandPenBounds.z + 0.5;
                if (all(freehandUV > 0.0) && all(freehandUV < 1.0))
                {
                    float4 freehand = _FreehandPenTex.SampleLevel(sampler_FreehandPenTex, freehandUV, 0);
                    float freehandFacing = smoothstep(-0.25, 0.0, normal.y);
                    float freehandAlpha = saturate(freehand.a) * freehandFacing;
                    if (freehandAlpha > 0.0)
                    {
                        color = color * (1.0 - freehandAlpha) + freehand.rgb * freehandFacing;
                        glitter *= 1.0 - freehandAlpha;
                    }
                }
            }
            // A coating covers the translucent wax in the same proportion as its own color.
            opacity = lerp(opacity, 1.0, sheetAlpha);
            return half4(color * relief + _WaxGloss * reflection + glitter, opacity);
        }
        ENDHLSL

        Pass
        {
            Name "Raymarch"
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_local_fragment _ WAX_SPOON_CONTACT
            #pragma vertex RayVertex
            #pragma fragment RayFragment

            half4 RayFragment(RayVaryings input, out float depth : SV_Depth) : SV_Target
            {
                float eyeDepth;
                return Raymarch(input, eyeDepth, depth, true, false);
            }
            ENDHLSL
        }

        Pass
        {
            Name "CaptureEyeDepth"
            Blend 0 SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_local_fragment _ WAX_SPOON_CONTACT
            #pragma vertex RayVertex
            #pragma fragment CaptureFragment

            half4 CaptureFragment(RayVaryings input, out float depth : SV_Depth,
                out float2 captured : SV_Target1) : SV_Target0
            {
                float eyeDepth;
                half4 color = Raymarch(input, eyeDepth, depth, false, false);
                captured = float2(eyeDepth, _WaxGrid[3].y);
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "BakePenTrace"
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_local_fragment _ WAX_SPOON_CONTACT
            #pragma vertex PenBakeVertex
            #pragma fragment PenBakeFragment

            half4 PenBakeFragment(RayVaryings input) : SV_Target
            {
                float eyeDepth;
                float depth;
                return Raymarch(input, eyeDepth, depth, false, true);
            }
            ENDHLSL
        }
    }
}
