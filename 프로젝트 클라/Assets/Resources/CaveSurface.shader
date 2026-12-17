Shader "Retry/Cave surface"
{
    Properties
    {
        _GroundTex("Ground", 2D)="white"{}
        _RockTex("Rock", 2D)="white"{}
        _CrystalTex("Crystal", 2D)="white"{}
        _Detail("Relief", 2D)="gray"{}
        _Irradiance("Rock lighting", 2D)="black"{}
        _LightUV("Map offset",Vector)=(0,0,1,0)
        _Ground("Ground tint",Color)=(.72,.85,.95,1)
        _Rock("Rock tint",Color)=(.25,.39,.54,1)
        _Crystal("Crystal tint",Color)=(.34,.86,1,1)
        _Haze("Distance haze",Color)=(.22,.41,.58,1)
        _Scale("Tiling",Float)=.25
        _Glow("Emission",Float)=.72
        _Dust("Deposits",Float)=.85
        _Volcanic("Basalt",Float)=0
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry"}
        Pass
        {
            Tags {"LightMode"="UniversalForward"}
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_GroundTex); SAMPLER(sampler_GroundTex);
            TEXTURE2D(_RockTex); SAMPLER(sampler_RockTex);
            TEXTURE2D(_CrystalTex); SAMPLER(sampler_CrystalTex);
            TEXTURE2D(_Detail); SAMPLER(sampler_Detail);
            TEXTURE2D(_Irradiance); SAMPLER(sampler_Irradiance);
            CBUFFER_START(UnityPerMaterial)
            half4 _Ground,_Rock,_Crystal,_Haze;
            float _Scale,_Glow,_Dust,_Volcanic;
            float4 _LightUV;
            CBUFFER_END
            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; half4 tint:COLOR; };
            struct V { float4 pos:SV_POSITION; float3 world:TEXCOORD0; half3 normal:TEXCOORD1; half4 tint:COLOR; };
            V vert(A a)
            {
                V o;
                o.world=TransformObjectToWorld(a.positionOS.xyz);
                o.pos=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(a.normalOS);
                o.tint=a.tint;
                return o;
            }
            half3 localLight(Light l,half3 n)
            {
                return l.color*(.12h+.88h*saturate(dot(n,l.direction)))*l.distanceAttenuation;
            }
            half4 frag(V i):SV_Target
            {
                half3 n=normalize(i.normal);
                if(i.tint.r>.6h && i.tint.r<.8h)
                {
                    half3 metal=half3(.06h,.04h,.021h)*(.5h+.5h*n.y);
                    half3 flame=half3(3.8h,1.34h,.32h)*(.73h+.27h*n.z);
                    half visibility=saturate(1.25h-length(_WorldSpaceCameraPos.xyz-i.world)*.033h);
                    return half4(lerp(_Haze.rgb,i.tint.r>.7h?flame:metal,visibility),1);
                }
                float2 lightUV=(i.world.xz+_LightUV.xy)*_LightUV.z;
                half3 pools=SAMPLE_TEXTURE2D(_Irradiance,sampler_Irradiance,lightUV).rgb;
                float3 p=i.world*_Scale;
                half3 w=n*n; w*=w; w/=max(.001h,w.x+w.y+w.z);
                float2 a=p.zy+float2(0,p.z*.21),b=p.xz,c=p.xy+float2(0,p.x*.13);
                half3 grain=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,a).rgb*w.x
                    +SAMPLE_TEXTURE2D(_Detail,sampler_Detail,b).rgb*w.y
                    +SAMPLE_TEXTURE2D(_Detail,sampler_Detail,c).rgb*w.z;
                half3 macro=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,b*.31+p.y*.16).rgb;
                half fine=SAMPLE_TEXTURE2D(_Detail,sampler_Detail,(b+p.y)*3.77).g;
                half3 v=GetWorldSpaceNormalizeViewDir(i.world);
                half crystal=step(.8h,i.tint.r);
                half ground=1-step(.22h,i.tint.r);
                if(_Volcanic>.5)crystal=0;
                half frost=saturate((n.y-.51h)*1.96h+(grain.r-.5h)*1.35h)*_Dust;
                half strata=.5h+.5h*sin(p.y*18+5*grain.r+macro.g*3+p.x*.96+p.z*2.6);
                half vein=grain.b*saturate(.16h+.65h*macro.r);
                half3 albedo;
                if(ground>.5h)
                {
                    half ice=smoothstep(.34h,.75h,macro.r*.74h+grain.r*.34h);
                    albedo=SAMPLE_TEXTURE2D(_GroundTex,sampler_GroundTex,b).rgb*_Ground.rgb;
                    albedo*=lerp(.24h+.36h*_Crystal.rgb,half3(1,1,1),ice);
                    albedo*=.52h+.46h*grain.r+.25h*fine+.19h*grain.g-.22h*vein;
                }
                else if(crystal>.5h)
                {
                    albedo=_Crystal.rgb*SAMPLE_TEXTURE2D(_CrystalTex,sampler_CrystalTex,p.xy+p.z*.15).rgb;
                }
                else
                {
                    half3 rock=SAMPLE_TEXTURE2D(_RockTex,sampler_RockTex,a).rgb*w.x
                       +SAMPLE_TEXTURE2D(_RockTex,sampler_RockTex,b).rgb*w.y
                       +SAMPLE_TEXTURE2D(_RockTex,sampler_RockTex,c).rgb*w.z;
                    albedo=lerp(_Rock.rgb*rock,_Ground.rgb,frost);
                    albedo*=.21h+.58h*grain.r+.36h*grain.g+.19h*strata+.29h*fine-.25h*vein;
                }
                // Cotangent-space relief from the same triplanar field as the albedo.
                float relief=.047*grain.r+.012*grain.g-.013*grain.b+.003*fine;
                float3 du=ddx(i.world),dv=ddy(i.world),t1=cross(dv,n),t2=cross(n,du);
                float jac=dot(du,t1);
                float3 slope=(ddx(relief)*t1+ddy(relief)*t2)*sign(jac)/max(1e-6,abs(jac));
                half3 normal=normalize(n-slope*(1-.68h*ground));
                half fresnel=pow(saturate(1-abs(dot(normal,v))),3);
                // Ambient fill stays local to the cave. Do not alter lobby or other scene lighting.
                half facing=saturate(dot(normal,half3(-.53,.63,.56)));
                half3 lit=.039h+_Crystal.rgb*(.061h+.21h*macro.r)+.48h*facing*facing;
                lit+=min(SampleSH(normal),.21h)*.15h;
                half warm=pools.r/(1+.63h*pools.r*(i.world.y-2.65h)*(i.world.y-2.65h));
                half cold=pools.g/(1+.46h*pools.g*(i.world.y-1.4h)*(i.world.y-1.4h));
                half3 lamp=half3(1,.26h,.042h);
                if(_Volcanic>.5){
                    // Ground-level thermal bounce falls off with height. Glancing edges
                    // catch more of the light, while the vault stays a cool blue-grey.
                    warm=pools.r*(.77h+.075h*sin(_Time.y*2.4h+macro.r*9))
                        /(1+.27h*(i.world.y-.76h)*(i.world.y-.76h));
                    warm*=lerp(1.12h,.53h,ground);
                    lamp=half3(1.12h,.187h,.018h);
                    lit+=half3(.044h,.102h,.255h)*(.61h+.36h*normal.y);
                    lit+=pools.b*half3(.093,.143,.245)*(.63h+.37h*normal.y);
                    warm*=1-pools.b*.26h;
                    albedo*=half3(.79,.85,.99);
                    albedo*=.82h+.34h*macro.r+.17h*strata;
                    albedo*=1-.47h*smoothstep(.2h,.83h,grain.b);
                }
                lit+=_Crystal.rgb*cold*1.25h;
                lit+=lamp*warm*(2.35h+.86h*normal.y);
                #ifdef _ADDITIONAL_LIGHTS
                InputData inputData=(InputData)0;
                inputData.positionWS=i.world;
                inputData.normalizedScreenSpaceUV=GetNormalizedScreenSpaceUV(i.pos);
                uint count=GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(count)
                    lit+=min(localLight(GetAdditionalLight(lightIndex,i.world),normal),2.6h);
                LIGHT_LOOP_END
                #endif
                half field=saturate(i.tint.b);
                half3 color=albedo*lit*i.tint.g;
                color+=lamp*warm*(.27h+.38h*fresnel)*i.tint.g;
                if(_Volcanic>.5){
                    color+=lamp*pools.r*(1-smoothstep(.76,1.18,i.world.y))*(.43+.32*grain.r);
                    color+=half3(.062,.084,.14)*fresnel*i.tint.g;
                    color+=pools.b*half3(.035,.046,.092)*saturate(normal.y+.18)*i.tint.g;
                }
                color+=_Crystal.rgb*_Glow*(crystal*(.026h+.45h*field+.36h*fresnel)
                    +(1-crystal)*(.031h*vein+.026h*fresnel+.075h*cold));
                half glint=pow(saturate(dot(reflect(-v,normal),normalize(half3(.2h,.73h,-.53h)))),18);
                color+=glint*(.08h+.39h*crystal)*_Crystal.rgb;
                float depth=length(_WorldSpaceCameraPos.xyz-i.world);
                half mist=saturate(1-exp(-max(0,depth-4)*.028h));
                return half4(lerp(color,_Haze.rgb,mist),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
