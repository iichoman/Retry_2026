Shader "Hidden/Retry/Caldera study"
{
    Properties {
        _Noise("Cave relief",2D)="grey"{}
        _Stone("Basalt",2D)="white"{}
    }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass {
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Noise);SAMPLER(sampler_Noise);
            TEXTURE2D(_Stone);SAMPLER(sampler_Stone);
            struct A { float3 p:POSITION;float3 n:NORMAL;half4 color:COLOR; };
            struct V { float4 pos:SV_POSITION;float3 local:TEXCOORD0;float3 n:TEXCOORD1;half4 color:COLOR; };
            V vert(A a){
                V v;v.pos=TransformObjectToHClip(a.p);v.local=a.p;v.n=a.n;v.color=a.color;return v;
            }
            half4 frag(V i):SV_Target{
                float3 p=i.local;
                float3 ray=p-TransformWorldToObject(_WorldSpaceCameraPos);
                float d=length(ray);ray/=max(d,.001);
                float2 uv=ray.xy*float2(.88,1.07)+float2(.7,.54);
                half3 ash=SAMPLE_TEXTURE2D(_Noise,sampler_Noise,uv*1.11).rgb;
                float2 drift=uv+ash.rg*.046;
                half smoke=SAMPLE_TEXTURE2D(_Noise,sampler_Noise,drift*3.3).r;
                half cloud=saturate(ash.r+.46*smoke+.1*ash.g-.26);
                half3 sky=lerp(half3(.57,.135,.074),half3(.108,.186,.391),smoothstep(.09,.43,ray.y+cloud*.077));
                sky*=.66+cloud*.72;
                sky=lerp(sky,half3(.041,.04,.106),smoothstep(.43,.93,cloud+ray.y*.18)*.94);
                if(i.color.b>.5)return half4(sky,1);

                half3 n=normalize(i.n);
                if(dot(n,ray)>0)n=-n;
                float3 w=n*n;w*=w;w/=max(.001,w.x+w.y+w.z);
                float3 q=p*.21;
                #define TRI(tex,pos) (SAMPLE_TEXTURE2D(tex,sampler##tex,(pos).zy).rgb*w.x+SAMPLE_TEXTURE2D(tex,sampler##tex,(pos).xz).rgb*w.y+SAMPLE_TEXTURE2D(tex,sampler##tex,(pos).xy).rgb*w.z)
                half3 rock=TRI(_Stone,q);
                half3 relief=TRI(_Noise,q*.75);
                half3 grain=TRI(_Noise,q*2.6);
                half3 face=lerp(half3(.009,.009,.02),half3(.086,.108,.2),saturate(dot(n,half3(-.66,.53,-.38))*.68+.4));
                face*=rock*(.12+.81*relief.r+.57*relief.g-.41*relief.b+.53*grain.g)*i.color.r;
                half heat=.47/(1+11*(p.y-.7)*(p.y-.7))+.09/(1+.63*(p.y-.7)*(p.y-.7));
                heat*=.88-.86*saturate(n.y);
                heat+=.56/(1+.2*abs(p.y-1)+.8*pow(abs(13-abs(p.x)),2)+.8*pow(abs(p.z-12),2));
                heat+=.12*saturate(-n.y)*saturate(1-d*.045);
                face+=half3(.95,.125,.012)*heat*(.22+.75*relief.r+.56*relief.g);
                half fade=1-exp(-max(0,d-14)*.012);
                half3 haze=lerp(half3(.47,.077,.034),half3(.126,.127,.305),smoothstep(-.07,.21,ray.y+.078*cloud));
                return half4(lerp(face,haze,fade),1);
            }
            ENDHLSL
        }
    }
}
