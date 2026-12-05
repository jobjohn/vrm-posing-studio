// カメラの奥に置く背景板。単色・上下グラデーション・画像（cover 表示）を描く
Shader "PosingStudio/Background"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _TopColor ("Top Color", Color) = (0.3, 0.3, 0.35, 1)
        _BottomColor ("Bottom Color", Color) = (0.15, 0.15, 0.18, 1)
        _UseTex ("Use Texture", Float) = 0
        _TexAspect ("Texture Aspect", Float) = 1
        _QuadAspect ("Quad Aspect", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Background" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Background"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _TopColor;
                half4 _BottomColor;
                half _UseTex;
                float _TexAspect;
                float _QuadAspect;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 grad = lerp(_BottomColor, _TopColor, saturate(i.uv.y));
                float2 uv = i.uv - 0.5;
                if (_QuadAspect > _TexAspect)
                {
                    uv.y *= _TexAspect / _QuadAspect;
                }
                else
                {
                    uv.x *= _QuadAspect / _TexAspect;
                }
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv + 0.5);
                half4 c = lerp(grad, tex, _UseTex);
                return half4(c.rgb, 1);
            }
            ENDHLSL
        }
    }
}
