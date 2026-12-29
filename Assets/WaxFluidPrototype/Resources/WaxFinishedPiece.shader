Shader "Sealingwax/Prototype Finished Piece"
{
    Properties
    {
        _Smoothness ("Smoothness", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Smoothness;
            CBUFFER_END

            Texture2D<float4> _FreehandPenTex;
            SamplerState sampler_FreehandPenTex;
            float _FreehandPenResolution;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float3 color : COLOR;
            };

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.color = input.color.rgb;
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                float3 normal = normalize(input.normalWS);
                float3 albedo = input.color;

                // 完成品ローカル50mm枠のUVで塗りレイヤーを合成する（ワールド位置非依存）。
                [branch]
                if (_FreehandPenResolution > 0.5 && all(input.uv >= 0.0) && all(input.uv < 1.0))
                {
                    int2 texel = int2(input.uv * _FreehandPenResolution);
                    if (_FreehandPenTex.Load(int3(texel, 0)).a > 0.0)
                    {
                        float4 freehand = _FreehandPenTex.SampleLevel(sampler_FreehandPenTex, input.uv, 0);
                        float freehandFacing = smoothstep(-0.25, 0.0, normal.y);
                        float freehandAlpha = saturate(freehand.a) * freehandFacing;
                        albedo = albedo * (1.0 - freehandAlpha) + freehand.rgb * freehandFacing;
                    }
                }

                // ワールド座標に依存しない固定ディレクショナル照明（キー＋フィル）。
                float3 keyDir = normalize(float3(0.45, 0.78, -0.43));
                float3 fillDir = normalize(float3(-0.55, 0.50, 0.67));
                float keyDiff = saturate(dot(normal, keyDir));
                float fillDiff = saturate(dot(normal, fillDir));
                float3 view = normalize(_WorldSpaceCameraPos.xyz - input.positionWS);
                float3 halfway = normalize(keyDir + view);
                float spec = pow(saturate(dot(normal, halfway)), lerp(8.0, 64.0, _Smoothness));
                float3 lit = albedo * (0.28 + 0.72 * keyDiff + 0.22 * fillDiff) + spec * 0.14;
                return half4(lit, 1.0h);
            }
            ENDHLSL
        }
    }
}
