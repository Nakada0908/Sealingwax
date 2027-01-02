Shader "Sealingwax/Prototype Particles"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }

        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "WaxParticleState.hlsl"
            #include "WaxGlueColor.hlsl"

            StructuredBuffer<float4> _WaxPositions;
            StructuredBuffer<int4> _WaxColorUnits;
            StructuredBuffer<float3> _SphereVertices;
            float _VisualRadius;
            float _WaxColorUnitInverse;
            float4x4 _ParticleTransform;
            float _UseParticleTransform;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                float3 normal : TEXCOORD1;
                nointerpolation float4 color : TEXCOORD2;
            };

            Varyings Vertex(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                Varyings output;
                float4 particle = _WaxPositions[instanceID];
                bool useTransform = _UseParticleTransform > 0.5;
                if (particle.w >= WaxDiscarded || (useTransform && particle.w >= 0.5))
                {
                    output = (Varyings)0;
                    output.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                    return output;
                }
                float3 normal = normalize(_SphereVertices[vertexID]);
                if (useTransform)
                {
                    float3 localPoint = particle.xyz + normal * _VisualRadius;
                    output.worldPosition = mul(_ParticleTransform, float4(localPoint, 1.0)).xyz;
                    output.normal = normalize(mul((float3x3)_ParticleTransform, normal));
                }
                else
                {
                    output.worldPosition = particle.xyz + normal * _VisualRadius;
                    output.normal = normal;
                }
                output.positionCS = TransformWorldToHClip(output.worldPosition);
                int4 color = _WaxColorUnits[instanceID];
                output.color = WaxApplyGlueOptics(saturate(color.xyz * _WaxColorUnitInverse), WaxGlueOptics(color.w));
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                float3 normal = normalize(input.normal);
                float3 light = normalize(float3(-0.5, 0.8, -0.35));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - input.worldPosition);
                float diffuse = saturate(dot(normal, light));
                float specular = pow(saturate(dot(normal, normalize(light + view))), 32);
                float3 color = input.color.rgb;
                return half4(color * (0.32 + 0.68 * diffuse) + 0.27 * specular, input.color.a);
            }
            ENDHLSL
        }
    }
}
