Shader "Retry/TrapOutline"
{
    Properties
    {
        _Color("Warning", Color) = (.69, .155, .15, 1)
        _Stroke("Line width in metres", Float) = .072
        [PerRendererData] _Footprint("Width, length, circular, progress", Vector) = (1, 1, 0, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-20" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Stroke;
                float4 _Footprint;
            CBUFFER_END

            struct Varyings { float4 positionCS : SV_POSITION; float2 metres : TEXCOORD0; };

            Varyings vert(float3 positionOS : POSITION)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(positionOS);
                o.metres = positionOS.xy * _Footprint.xy;
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 toEdge = _Footprint.xy * .5 - abs(input.metres);
                float d = _Footprint.z > .5 ? _Footprint.x * .5 - length(input.metres)
                                             : min(toEdge.x, toEdge.y);
                float pixel = max(fwidth(d), .0001);
                // Fill the entire footprint from the first warning frame. Only
                // the intensity changes with time, never the indicated hit area.
                half coverage = saturate(d / pixel + .5);
                half rim = 1 - saturate((d - _Stroke) / pixel + .5);
                // Keep the red stable as the trap arms. Increase opacity only.
                half opacity = lerp(.72h, .84h, _Footprint.w);
                half3 red = _Color.rgb * lerp(1.h, 1.18h, rim);
                return half4(red, _Color.a * coverage * lerp(opacity, .94h, rim));
            }
            ENDHLSL
        }
    }
}
