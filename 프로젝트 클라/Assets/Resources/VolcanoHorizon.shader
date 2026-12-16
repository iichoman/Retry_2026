Shader "Retry/Volcano horizon"
{
    Properties {
        _Noise("Ash",2D)="grey"{}
        _Phase("Wind offset", Float)=0
    }
    SubShader {
        // Draw after opaque SSAO. Keep depth so particles behind a wall stay occluded.
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-100" "RenderType"="Transparent" }
        Pass {
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Noise); SAMPLER(sampler_Noise);
            CBUFFER_START(UnityPerMaterial)
            float _Phase;
            CBUFFER_END
            struct V {float4 clip:SV_POSITION;float3 dir:TEXCOORD0;};
            V vert(float3 pos:POSITION){
                V o;float3 world=TransformObjectToWorld(pos);
                o.clip=TransformWorldToHClip(world);
                o.dir=world-_WorldSpaceCameraPos;
                return o;
            }
            half4 frag(V i):SV_Target{
                float3 ray=normalize(i.dir);
                // Continuous polar coordinates projected onto a dome. No UV seam at north.
                float2 q=ray.xz/(.84+max(0,ray.y))*.91+_Phase;
                float time=_Time.y*.0031;
                half3 ash=SAMPLE_TEXTURE2D(_Noise,sampler_Noise,q+float2(time,0)).rgb;
                half smoke=SAMPLE_TEXTURE2D(_Noise,sampler_Noise,(q+ash.rg*.059)*3.3+float2(time*2.2,time)).r;
                half cloud=saturate(ash.r+.46*smoke+.1*ash.g-.26);
                half3 sky=lerp(half3(.67,.155,.081),half3(.118,.173,.385),smoothstep(.095,.55,ray.y+cloud*.067));
                sky*=.66+cloud*.72;
                sky=lerp(sky,half3(.039,.037,.099),smoothstep(.43,.93,cloud+ray.y*.18)*.9);
                // Two distant stepped ridges above the nearby 3D colonnades.
                float2 bearing=ray.xz*rsqrt(max(.0001,dot(ray.xz,ray.xz)));
                half a=SAMPLE_TEXTURE2D(_Noise,sampler_Noise,bearing*.64+_Phase).r;
                half b=SAMPLE_TEXTURE2D(_Noise,sampler_Noise,bearing*1.24-_Phase).r;
                float theta=atan2(bearing.y,bearing.x);
                float stepA=floor(theta*53.16);
                half h=.054+.173*a+.070*b+.020*sin(stepA*81.3);
                half3 farRock=half3(.142,.095,.176)+ash.r*.071+.021*sin(stepA*87.5);
                farRock+=half3(.24,.058,.02)*saturate(1-ray.y*4.35);
                sky=lerp(lerp(farRock,sky,.34),sky,smoothstep(h-.004,h+.004,ray.y));
                float stepB=floor(theta*33.74);
                h=.012+.097*a+.11*b+.02*cos(stepB*35.2);
                sky=lerp(half3(.115,.082,.148)+.066*ash.r+.011*cos(stepB*16.7),sky,smoothstep(h-.002,h+.002,ray.y));
                return half4(sky,1);
            }
            ENDHLSL
        }
    }
}
