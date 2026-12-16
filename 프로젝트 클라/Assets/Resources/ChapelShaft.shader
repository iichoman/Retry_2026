Shader "Retry/Chapel shaft"
{
    Properties { _Detail("Dust",2D)="gray"{} }
    SubShader{
        Tags{ "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass{
            Cull Off ZWrite Off Blend SrcAlpha One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Detail); SAMPLER(sampler_Detail);
            struct A{float4 p:POSITION;half4 c:COLOR;};
            struct V{float4 p:SV_POSITION;float3 w:TEXCOORD0;half x:TEXCOORD1;};
            V vert(A a){
                V o;o.w=TransformObjectToWorld(a.p.xyz);o.p=TransformWorldToHClip(o.w);o.x=a.c.g;return o;
            }
            half4 frag(V i):SV_Target{
                float d=distance(i.w,_WorldSpaceCameraPos);
                half dust=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,float2(i.x*.53,i.w.y*.018+_Time.y*.004)).r;
                half edge=smoothstep(0,.21,min(i.x,1-i.x));
                half w=edge*smoothstep(1,4,i.w.y)*smoothstep(1,5,d)*(1-smoothstep(15,46,d))*dust;
                return half4(.75,.86,1,.157*w);
            }
            ENDHLSL
        }
    }
}
