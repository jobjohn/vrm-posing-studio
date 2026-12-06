// ボーンの球やギズモを、モデルに隠れずに常に手前へ描くためのシェーダー
Shader "PosingStudio/Overlay"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _Shade ("Shade", Range(0, 1)) = 1
        _UseVertexColor ("Use Vertex Color", Float) = 0
        // 8 = Always（常に手前）。吸着の点のように体に隠れてほしいものは 4 = LEqual
        _ZTest ("ZTest", Float) = 8
        // 0 = Off（両面）。吸着の点は 2 = Back（面の裏側から見たら描かない。片面だけの髪の裏など）
        _Cull ("Cull", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Overlay" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Overlay"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Shade;
                half _UseVertexColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                half shade : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                half4 vc = lerp(half4(1, 1, 1, 1), input.color, _UseVertexColor);
                o.color = vc * _Color;
                float3 n = TransformObjectToWorldNormal(input.normalOS);
                float3 v = normalize(GetWorldSpaceViewDir(p.positionWS));
                o.shade = lerp(1.0, 0.45 + 0.55 * saturate(abs(dot(n, v))), _Shade);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                return half4(i.color.rgb * i.shade, i.color.a);
            }
            ENDHLSL
        }
    }
}
