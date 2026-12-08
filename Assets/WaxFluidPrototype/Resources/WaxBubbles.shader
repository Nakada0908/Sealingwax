Shader "Sealingwax/Prototype Bubble Inspection"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Overlay" }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // WaxFluidSimulation.Bubbles.cs と同じ48バイト。
            struct WaxBubble { float4 positionRadius; float4 offsetHost; float4 state; };
            StructuredBuffer<WaxBubble> _Bubbles;
            int _SelectedBubble;
            int _FrozenBubblesOnly;
            int _WaxCloseView;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float4 color : TEXCOORD1;
            };

            Varyings Vertex(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                static const float2 corners[6] = {
                    float2(-1,-1), float2(-1,1), float2(1,1),
                    float2(-1,-1), float2(1,1), float2(1,-1)
                };
                WaxBubble bubble = _Bubbles[instanceID];
                bool visible = bubble.state.x == 1.0 || bubble.state.x == 2.0;
                if (_FrozenBubblesOnly && (bubble.state.x != 2.0 || bubble.state.y < 0.5)) visible = false;
                bool selected = (int)instanceID == _SelectedBubble;
                // 仮: 全体表示では小さい泡の識別用に最小半径2画素。近接では記録した球の投影径を使う。
                float radius = bubble.positionRadius.w;
                if (!_WaxCloseView)
                    radius = max(radius, 4.0 * unity_OrthoParams.y / _ScreenParams.y);
                float2 uv = corners[vertexID];
                float3 world = bubble.positionRadius.xyz
                    + (UNITY_MATRIX_V[0].xyz * uv.x + UNITY_MATRIX_V[1].xyz * uv.y) * radius;
                Varyings output;
                output.positionCS = TransformWorldToHClip(world);
                output.uv = uv;
                output.color = bubble.state.x == 2.0 ? float4(1.0, 0.55, 0.1, 0.95) : float4(0.2, 0.85, 1.0, 0.85);
                if (selected) output.color = float4(1.0, 1.0, 0.75, 1.0);
                if (!visible) output.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                float radial = length(input.uv);
                // 外周と薄い内側で内部気泡を透視する。表面の穴や空気圧を作る表示ではない。
                float alpha = lerp(0.15, 1.0, smoothstep(0.65, 0.85, radial));
                if (_WaxCloseView)
                    alpha *= 1.0 - smoothstep(1.0 - min(fwidth(radial), 0.2), 1.0, radial);
                clip(1.0 - radial);
                return half4(input.color.rgb, input.color.a * alpha);
            }
            ENDHLSL
        }
    }
}
