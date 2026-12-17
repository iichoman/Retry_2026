Shader "Retry/Desert sky"
{
    Properties { _Grain("Noise",2D)="gray"{} }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "Queue"="Geometry+480" "RenderType"="Opaque"}
        Pass
        {
            Cull Off ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            TEXTURE2D(_Grain); SAMPLER(sampler_Grain);
            CBUFFER_START(UnityPerMaterial)
                float4 _DesertSun;
            CBUFFER_END
            struct V {float4 pos:SV_POSITION;float3 dir:TEXCOORD0;};
            V vert(float3 pos:POSITION)
            {
                V o;
                o.dir=pos;
                o.pos=TransformWorldToHClip(_WorldSpaceCameraPos+pos*8);
                #if UNITY_REVERSED_Z
                  o.pos.z=o.pos.w*.000001;
                #else
                  o.pos.z=o.pos.w*.999999;
                #endif
                return o;
            }
            float4 noiseAt(float2 uv){return SAMPLE_TEXTURE2D(_Grain,sampler_Grain,uv);}
            half4 frag(V v):SV_Target
            {
                float3 d=normalize(v.dir);
                float2 compass=d.xz/max(.001,length(d.xz));
                float y=d.y;
                float sun=length(d-_DesertSun.xyz);
                float3 sky=lerp(float3(.99,.859,.757),float3(.19,.68,.77),smoothstep(.006,.42,y));
                sky=lerp(sky,float3(.045,.38,.60),smoothstep(.39,1,y)*.76);
                float4 cloud=noiseAt(compass*.29+float2(y*1.38,y*2.1));
                sky+=float3(.078,.052,.027)*(cloud.g+.2*cloud.r-.54);
                sky=lerp(sky,float3(1,.81,.673),.88*exp(-sun*3.3));
                sky+=float3(.46,.26,.117)*exp(-sun*10)+float3(.32,.22,.176)*exp(-sun*28);
                sky=lerp(sky,float3(1.24,1.2,.945),1-smoothstep(.033,.035,sun));
                // Stepped mesas behind wind-carved nearer sand ridges.
                float4 a=noiseAt(compass*.53);
                float4 b=noiseAt(compass*.76+.32);
                float4 c=noiseAt(compass*.17+.63);
                float4 crag=noiseAt(compass*2.87+float2(y*.17,-y*.07));
                float farLine=.034+.069*smoothstep(.29,.58,a.g)+.039*smoothstep(.4,.56,a.r)+.014*a.b+.007*crag.r;
                float nearLine=.017+.052*smoothstep(.27,.58,b.g)+.023*smoothstep(.51,.76,b.r)+.009*b.b+.011*crag.g;
                float3 haze=float3(.956,.735,.665);
                float3 farRock=lerp(haze,float3(.65,.54,.595),smoothstep(.036,.148,y)*(.58+.63*a.r));
                farRock+=.013*sin(y*416+a.g*3+crag.g)+.073*crag.r+.076*step(farLine-.005,y);
                sky=lerp(sky,farRock,1-smoothstep(farLine,farLine+.002,y));
                float3 mesa=lerp(float3(.951,.647,.48),float3(.69,.412,.424),saturate(b.r*.62+y*3));
                mesa+=.015*sin(y*472+b.g*4+crag.g)+.083*b.b+.044*crag.r+.05*step(nearLine-.004,y);
                sky=lerp(sky,mesa,1-smoothstep(nearLine,nearLine+.001,y));
                float crest=.015+.038*c.g+.024*c.r;
                if(y<crest)sky=lerp(float3(1,.777,.531),float3(.97,.553,.27),saturate(14*(crest-y)+.35*a.g));
                if(y<-.02)sky=float3(.95,.633,.36);
                return half4(SRGBToLinear(max(0,sky)),1);
            }
            ENDHLSL
        }
    }
}
