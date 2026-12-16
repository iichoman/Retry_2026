Shader "Retry/High chapel"
{
    Properties {
        _Detail("Stone veins",2D)="gray"{}
        _Irradiance("Window shadows",2D)="black"{}
        _LightUV("World to light",Vector)=(0,0,0,0)
        _SkyCenter("Cloud sea center",Vector)=(0,0,0,0)
    }
    SubShader {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry"}
        Pass {
            Tags {"LightMode"="UniversalForward"}
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Detail); SAMPLER(sampler_Detail);
            TEXTURE2D(_Irradiance); SAMPLER(sampler_Irradiance);
            CBUFFER_START(UnityPerMaterial)
            float4 _LightUV,_SkyCenter;
            CBUFFER_END
            struct A{float4 p:POSITION;half4 color:COLOR;float3 n:NORMAL;};
            struct V{float4 p:SV_POSITION;float3 w:TEXCOORD0;half3 normal:TEXCOORD1;half4 c:COLOR;};
            V vert(A a){
                V o;o.w=TransformObjectToWorld(a.p.xyz);o.normal=TransformObjectToWorldNormal(a.n);
                o.c=a.color;
                if(a.color.r>.4 && a.color.r<.5){
                    o.w=_WorldSpaceCameraPos+(o.w-_SkyCenter.xyz)*.05;
                    o.p=TransformWorldToHClip(o.w);
                    o.p.z=UNITY_RAW_FAR_CLIP_VALUE*o.p.w;
                }else o.p=TransformWorldToHClip(o.w);
                return o;
            }
            half3 sky(float3 ray){
                float t=_Time.y*.003;
                // Clouds at the horizon and three moving banks below it. The horizon
                // remains well above the sill even when the player is far from the glass.
                float2 dir=normalize(ray.xz+float2(.0001,0));
                float2 q=dir*.91+float2(t,-.45*t);
                half3 air=lerp(half3(.57,.735,.956),half3(.135,.284,.585),smoothstep(.015,.66,ray.y));
                half wisps=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,q*.41+ray.y*float2(.47,2.45)).r;
                air+=.108*smoothstep(.54,.85,wisps);
                [unroll] for(int k=0;k<3;k++){
                    float2 p=float2(atan2(dir.x,dir.y)*.63662 + t*(k+1),ray.y*1.35+k*.29);
                    half broad=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,p).r;
                    half bumps=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,p*float2(3.0,2.4)).r;
                    float billow=sqrt(saturate(1-pow(abs(frac(p.x*(10+3*k))-.5)*2,2)));
                    float h=.036-k*.051-ray.y+.032*billow+.052*(broad-.45)+.019*(bumps-.5);
                    float cover=smoothstep(-.009,.008,h);
                    half3 bank=lerp(half3(.46,.578,.809),half3(1.12,1.15,1.25),saturate(1-h*13+.68*(bumps-.44)));
                    air=lerp(air,bank,cover);
                }
                return air;
            }
            half4 frag(V i):SV_Target{
                half mode=i.c.r;
                half3 n=normalize(i.normal);
                float3 eye=_WorldSpaceCameraPos-i.w;
                float depth=length(eye);
                float3 v=eye/max(depth,.0001);
                n=dot(n,v)<0?-n:n;
                half haze=1-exp(-max(0,depth-8)*.011);
                half3 air=half3(.207,.249,.35);
                if(mode>.4 && mode<.6){
                    half3 day=sky(-v);
                    if(mode<.5)return half4(day,1);
                    if(mode>.5){
                        float2 glassUV=float2(i.w.x+i.w.z,i.w.y);
                        half cloud=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,glassUV*.31).r;
                        float2 panes=abs(frac(float2(glassUV.x+glassUV.y,glassUV.y-glassUV.x)*.94)-.5);
                        day=day*half3(.15,.235,.331)*(.35+cloud*.98)+half3(.048,.061,.086);
                        day*=1-.28*smoothstep(.458,.5,max(panes.x,panes.y));
                    }
                    return half4(lerp(day,air,haze*.65),1);
                }
                if(mode>.8 && mode<.9)return half4(lerp(half3(5.5,2.1,.54),air,haze),1);
                float2 uv=abs(n.y)>.64?i.w.xz:float2(abs(n.x)>.64?i.w.z:i.w.x,i.w.y);
                half3 a=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,uv*.157).rgb;
                half3 b=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,uv*.73).rgb;
                float2 tile=mode<.1?uv*.67:uv*float2(.88,1.68);
                if(mode>.1)tile.x+=.5*floor(tile.y);
                float2 f=frac(tile);float2 bevel=min(f,1-f);
                float seam=min(bevel.x,bevel.y);
                float pixel=max(max(fwidth(uv.x),fwidth(uv.y)),.001);
                float2 cell=floor(tile);
                half shade=frac(sin(dot(cell,float2(34.72,57.21)))*482.13);
                half fill=smoothstep(.001,.011+min(.07,pixel*.48),seam+.004*(a.g-.5));
                half glint=(1-smoothstep(.01,.031,seam))*(f.x+f.y>1?.18:-.03);
                half slab=.78+.14*shade+.21*(a.r-.4)+.11*b.g-.066*b.b;
                slab*=lerp(.57+fill*.43+glint,1,smoothstep(.05,.16,pixel));
                half3 projection=SAMPLE_TEXTURE2D(_Irradiance,sampler_Irradiance,(i.w.xz+_LightUV.xy)*_LightUV.z).rgb;
                half sun=projection.r;
                half beam=saturate(dot(n,normalize(half3(.57,.72,-.4))));
                half facing=pow(1-saturate(dot(v,n)),3);
                half3 tint=half3(.34,.343,.377);
                half brightness=.41+.75*beam;
                half3 shine=0;
                if(mode<.10){
                    tint=half3(.153,.166,.205);
                    half stripe=smoothstep(.38,.88,sun);
                    brightness=.53+.85*sun;
                    brightness*=1-.76*projection.g;
                    float3 spec=reflect(-v,n);
                    half window=pow(saturate(.96-abs(spec.y-.32)*1.66),3);
                    half ripple=.65+.26*b.g+.22*a.r;
                    shine=half3(.74,.81,.95)*(.037+.25*stripe)*(.52+window+facing)*(.47+.53*fill)*ripple*(1-projection.g);
                }else if(mode<.2){
                    brightness*=.51+.47*smoothstep(1,4.7,i.w.y)+.27*sun;
                    brightness*=1-.55*smoothstep(9,14,i.w.y);
                }else if(mode<.4||mode>.9){
                    tint=mode<.30?half3(.076,.092,.14):half3(.52,.546,.61);
                    slab=.89+.18*b.g;
                    half reflection=pow(saturate(dot(reflect(-v,n),normalize(half3(.52,.74,.41)))),14);
                    shine=(.13*facing+reflection*.45+sun*.13)*half3(.84,.91,1);
                }else if(mode<.7){
                    tint=half3(.054,.07,.113);brightness=.79;
                }else{
                    tint=half3(.93,.605,.314);brightness=1.4;
                }
                half3 color=tint*slab*brightness*i.c.g+shine;
                color+=half3(.37,.145,.027)*projection.b*smoothstep(.65,1,i.w.y)*(1-smoothstep(1.52,3.23,i.w.y))*(.91+.09*sin(_Time.y*5+i.w.z));
                if(mode>.9)color=lerp(color,half3(.58,.584,.572),.17+.12*a.g);
                half distant=smoothstep(16,140,depth);
                half bank=1-smoothstep(-10,1,i.w.y);
                color=lerp(color,lerp(air,half3(.61,.735,.945),distant),haze);
                return half4(lerp(color,half3(.77,.843,.96),bank),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
