// ビューポートだけに出す床の格子（撮影には写らない）。モデルに隠れるように奥行きを見て描き、遠くは薄くする
Shader "PosingStudio/GridGuide"
{
    Properties
    {
        _GridColor ("Grid Color", Color) = (1, 1, 1, 0.22)
        _AxisXColor ("Axis X Color", Color) = (0.95, 0.3, 0.35, 0.7)
        _AxisYColor ("Axis Y Color", Color) = (0.45, 0.85, 0.3, 0.7)
        _FadeRadius ("Fade Radius", Float) = 12
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-90" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "GridGuide"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _GridColor;
                half4 _AxisXColor;
                half4 _AxisYColor;
                float _FadeRadius;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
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

            // 線の太さを画面の 1px 前後に保つ
            half Lines(float2 c)
            {
                float2 g = abs(frac(c - 0.5) - 0.5) / max(fwidth(c), 1e-5);
                return 1.0 - saturate(min(g.x, g.y));
            }

            half AxisLine(float v)
            {
                return 1.0 - saturate(abs(v) / max(fwidth(v), 1e-5) * 0.7);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 xz = i.positionWS.xz;
                float fade = saturate(1.0 - length(xz - _WorldSpaceCameraPos.xz) / _FadeRadius);
                fade *= fade;
                // 1m ごとの線と 25cm ごとの細い線
                half grid = max(Lines(xz), Lines(xz * 4.0) * 0.35);
                half4 c = half4(_GridColor.rgb, _GridColor.a * grid);
                // 原点を通る軸（Blender と同じく X は赤、奥行き（Blender の Y）は緑）
                half ax = AxisLine(xz.y);
                half az = AxisLine(xz.x);
                c = lerp(c, _AxisXColor, ax * _AxisXColor.a);
                c = lerp(c, _AxisYColor, az * _AxisYColor.a);
                c.a *= fade;
                return c;
            }
            ENDHLSL
        }
    }
}
