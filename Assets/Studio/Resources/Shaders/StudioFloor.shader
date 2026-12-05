// 床。影だけを受ける透明な面として描き、必要ならグリッドと地の色を重ねる
Shader "PosingStudio/Floor"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.5, 0.5, 0.5, 0)
        _GridColor ("Grid Color", Color) = (1, 1, 1, 0.25)
        _GridAlpha ("Grid Alpha", Range(0, 1)) = 0
        _ShadowStrength ("Shadow Strength", Range(0, 1)) = 0.6
        _FadeRadius ("Fade Radius", Float) = 8
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-100" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Floor"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _GridColor;
                half _GridAlpha;
                half _ShadowStrength;
                float _FadeRadius;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                return o;
            }

            half GridLine(float2 coord, float scale)
            {
                float2 c = coord * scale;
                float2 g = abs(frac(c - 0.5) - 0.5) / max(fwidth(c), 1e-5);
                return 1.0 - saturate(min(g.x, g.y));
            }

            half4 frag(Varyings i) : SV_Target
            {
                float fade = saturate(1.0 - length(i.positionWS.xz) / _FadeRadius);

                half3 c = _BaseColor.rgb;
                half a = _BaseColor.a * fade;

                half grid = max(GridLine(i.positionWS.xz, 1.0), GridLine(i.positionWS.xz, 4.0) * 0.4) * _GridAlpha * _GridColor.a * fade;
                c = lerp(c, _GridColor.rgb, saturate(grid / max(a + grid, 1e-4)));
                a = a + grid * (1 - a);

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = (1.0 - mainLight.shadowAttenuation) * _ShadowStrength;
                c = c * (1 - shadow);
                a = a + shadow * (1 - a);

                return half4(c, a);
            }
            ENDHLSL
        }
    }
}
