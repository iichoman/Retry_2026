Shader "Retry/Sandstorm"
{
    Properties {
        _Detail("Wind",2D)="gray"{}
        _Depth("Depth test",Float)=4
        _Amount("Opacity",Float)=1
        _Screen("Veil",Float)=0
    }
    SubShader {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent"}
        Pass {
            Cull Off ZWrite Off ZTest [_Depth]
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Detail); SAMPLER(sampler_Detail);
            CBUFFER_START(UnityPerMaterial)
            float _Amount,_Screen;
            CBUFFER_END
            struct V {float4 pos:SV_POSITION;float2 uv:TEXCOORD0;};
            V vert(float4 p:POSITION,float2 uv:TEXCOORD0) {
                V o;
                o.pos=_Screen>.5?float4(p.xy*2-1,.5,1):TransformObjectToHClip(p.xyz);
                o.uv=_Screen>.5?p.xy:uv;
                return o;
            }
            half4 frag(V i):SV_Target {
                float t=_Time.y;
                float2 uv=i.uv;
                half n=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,uv+float2(.19,-.12)*t).r;
                half billow=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,uv*float2(2,2.5)+.23*n+float2(.29,-.23)*t).r;
                half grain=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,uv*float2(4,13)+.05*billow+float2(1.44,-.12)*t).g;
                half height=uv.y+.36*(billow-.5)+.21*(n-.5);
                half density=saturate(.54*n+.46*billow+.34*(grain-.5));
                half3 sand=lerp(half3(.31,.118,.037),half3(1.12,.73,.34),density);
                half alpha=(1-smoothstep(.12,.85,height))*saturate(.12+.64*density);
                if(_Screen>.5) {
                    half edge=saturate(length(uv-.5)*1.6);
                    alpha=saturate(.24+.48*density+.34*edge);
                    sand*=1.06-.46*edge*edge;
                }
                return half4(sand,alpha*_Amount);
            }
            ENDHLSL
        }
    }
}
