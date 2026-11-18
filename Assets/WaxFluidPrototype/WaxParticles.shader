Shader "Sealingwax/Prototype Particles"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }

        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            StructuredBuffer<float4> _WaxPositions;
            StructuredBuffer<float3> _SphereVertices;
            float _VisualRadius;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                float3 normal : TEXCOORD1;
            };

            Varyings Vertex(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                Varyings output;
                float3 normal = normalize(_SphereVertices[vertexID]);
                output.worldPosition = _WaxPositions[instanceID].xyz + normal * _VisualRadius;
                output.positionCS = TransformWorldToHClip(output.worldPosition);
                output.normal = normal;
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                float3 normal = normalize(input.normal);
                float3 light = normalize(float3(-0.5, 0.8, -0.35));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - input.worldPosition);
                float diffuse = saturate(dot(normal, light));
                float specular = pow(saturate(dot(normal, normalize(light + view))), 32);
                return half4(half3(0.55, 0.024, 0.085) * (0.32 + 0.68 * diffuse) + 0.27 * specular, 1);
            }
            ENDHLSL
        }
    }
}
