Shader "Retry/Molten river"
{
    Properties {
        _Flow("Thermal noise",2D)="gray"{}
        _Crust("Rift field",2D)="white"{}
    }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+2" }
        Pass {
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Flow); SAMPLER(sampler_Flow);
            TEXTURE2D(_Crust); SAMPLER(sampler_Crust);
            struct Attributes{float4 p:POSITION;half4 color:COLOR;};
            struct V{float4 p:SV_POSITION; float3 world:TEXCOORD0; half fall:TEXCOORD1;};
            V vert(Attributes a){
                V o;o.world=TransformObjectToWorld(a.p.xyz);
                o.p=TransformWorldToHClip(o.world);o.fall=a.color.r;return o;
            }
            half4 frag(V i):SV_Target{
                float t=_Time.y;
                float2 q=lerp(i.world.xz*.22,float2((i.world.x+i.world.z)*.51,i.world.y*.092),i.fall);
                float2 velocity=lerp(float2(.014,-.021),float2(.004,.36),i.fall);
                half3 flow=SAMPLE_TEXTURE2D(_Flow,sampler_Flow,q*.59+t*velocity).rgb;
                float2 uv=q+(flow.rg-.5)*.21;
                half3 wave=SAMPLE_TEXTURE2D(_Flow,sampler_Flow,uv*1.24+t*velocity*.66).rgb;
                half plate=SAMPLE_TEXTURE2D(_Crust,sampler_Crust,uv*.64+t*velocity*.27).a;
                half crust=smoothstep(.38,.82,plate*.51+flow.r*.44+wave.r*.25)*(1-i.fall*.89);
                half heat=saturate(.19+.5*wave.r+.24*flow.g+.24*i.fall);
                half3 hot=lerp(half3(.84,.021,.002),half3(3.83,.93,.041),heat*heat);
                hot+=half3(2.6,.69,.06)*(wave.b*.4+pow(1-plate,4)*.64);
                half3 col=lerp(hot,half3(.105,.018,.017)+flow.g*.035,crust);
                half ribbons=smoothstep(.29,.73,flow.r*.7+wave.g*.46);
                col=lerp(col,lerp(half3(.86,.039,.003),half3(3.14,.69,.058),ribbons)+half3(1.02,.48,.02)*wave.b,i.fall*.93);
                half fog=1-exp(-max(0,distance(i.world,_WorldSpaceCameraPos)-6)*.023);
                return half4(lerp(col,half3(.08,.062,.094),fog),1);
            }
            ENDHLSL
        }
    }
}
