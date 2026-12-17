Shader "Retry/Desert surface"
{
    Properties
    {
        _Grain("Noise",2D)="gray"{}
        [HideInInspector]_Cull("Cull",Float)=0
    }
    SubShader
    {
        Tags{"RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry"}
        Pass
        {
            Tags{"LightMode"="UniversalForward"}
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_Grain);SAMPLER(sampler_Grain);
            CBUFFER_START(UnityPerMaterial)
                float4 _DesertSun;
            CBUFFER_END
            struct V {float4 pos:SV_POSITION;float3 world:TEXCOORD0;half3 normal:TEXCOORD1;half3 color:COLOR;float2 type:TEXCOORD2;};
            V vert(float3 pos:POSITION,float3 normal:NORMAL,half4 color:COLOR,float2 uv:TEXCOORD0)
            {
                V o;
                o.world=TransformObjectToWorld(pos);
                o.pos=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(normal);
                o.color=color.rgb;o.type=uv;
                return o;
            }
            float4 noiseAt(float2 uv){return SAMPLE_TEXTURE2D(_Grain,sampler_Grain,uv);}
            float hash(float2 cell){return frac(52.982*frac(dot(cell,float2(.06711056,.00583715))));}

            half4 frag(V i):SV_Target
            {
                float3 p=i.world, eye=_WorldSpaceCameraPos-p;
                float depth=length(eye);
                float3 n=normalize(i.normal);
                if(dot(n,eye)<0)n=-n;
                float mode=i.type.x, exposure=i.type.y;
                float2 coord=p.xz+float2(.47,.83)*p.y;
                if(mode>.5 && abs(mode-3)>.45)coord=abs(n.y)>.64?p.xz:float2(p.x*.91-p.z*.88,p.y*1.08);
                float4 macro=noiseAt(coord*.035);
                float4 grain=noiseAt(coord*.35);
                float4 grit=noiseAt(coord*1.03);
                float variation=dot(grain-.5,float4(.066,.12,.047,.04))+.043*(grit.a-.5);
                float3 base=i.color;
                float occlusion=1;
                if(mode<.5 || abs(mode-3)<.45){
                    float phase=dot(p.xz,float2(9.6,21.4))+6*macro.r+2.8*macro.b+.61*grain.g;
                    float ripples=sin(phase)*.029+sin(phase*2)*.011;
                    ripples*=saturate(1-depth*.041)*(.55+macro.g);
                    float3 sand=float3(1,.74,.441)+float3(.081,.17,.16)*(macro.g-.42)+ripples+variation*.48;
                    if(mode<.5){
                        // Sand hides the paving at the perimeter and in long windswept patches.
                        float mask=smoothstep(.49,.683,.405*exposure+.36*macro.g+.15*macro.r+.119*grain.g+.029*grain.r);
                        float2 uv=(p.xz+float2(.05,-.038)*grain.r+.039*macro.b+.009*grain.b)*float2(.56,.84);
                        uv.x+=floor(uv.y)*.43;
                        float key=hash(floor(uv));
                        float2 g=abs(frac(uv)-.5);
                        float bevel=min(.5-max(g.x,g.y),.91-g.x-g.y);
                        float aa=clamp(depth*.0005,.001,.052);
                        float groove=1-smoothstep(.004-aa,.015+aa,bevel);
                        float rim=smoothstep(.01-aa,.02+aa,bevel)-smoothstep(.023,.041+aa,bevel);
                        float3 paving=float3(.94,.735,.56)+variation+float3(.126,.152,.158)*(key-.5)
                            -.393*groove*(1-saturate(depth/55))+.098*rim;
                        base=lerp(sand,paving,mask);
                        occlusion=.70+.30*saturate(sqrt(exposure)*1.6);
                    }else base=lerp(sand,float3(.81,.42,.26)+variation,exposure*.72);
                }else if(abs(mode-2)<.45){
                    float bands=sin(p.y*6+2*macro.r+1.4*macro.g+grain.r*.38);
                    float stripe=smoothstep(.76,1,bands)*.069;
                    base=lerp(float3(.989,.685,.399),float3(.753,.344,.195),exposure);
                    base+=variation+bands*.044-stripe+.091*(macro.g-.5);
                    occlusion=lerp(.71,1,saturate((p.y-1)*.92));
                }else{
                    float marks=step(grain.b,.15)*step(grit.b,.39)*.052;
                    float fade=(variation+.074*(macro.g-.5)-marks);
                    if(mode>3.5)base+=fade*.82;
                    else base+=fade+.013*sin(p.y*31+macro.g*5+grain.r*1.75)+.027*(grain.a-.5);
                    occlusion=lerp(.68,1,saturate((p.y-.94)*.8))*exposure;
                }
                float3 l=normalize(_DesertSun.xyz);
                half shadow=MainLightRealtimeShadow(TransformWorldToShadowCoord(p));
                shadow=lerp(1,shadow,1-smoothstep(34,49,depth));
                float direct=saturate(dot(n,l)*1.62+.13)*shadow;
                float3 shade=float3(.598,.581,.655)+.064*n.y+.135*dot(n,normalize(float3(.82,.06,-1)));
                float3 lit=base*lerp(shade,float3(1.117,1.074,1.011),direct)*occlusion;
                lit+=float3(.041,.056,.095)*(1-direct);
                lit+=float3(.076,.056,.018)*saturate(dot(n,float3(-.42,.1,-.28)))*(1-direct);
                // Thin lit edges where the sun grazes worn stone, blue fill in deep shade.
                float rimLight=pow(1-saturate(dot(n,eye/depth)),3)*saturate(dot(n,l)+.35);
                lit+=rimLight*float3(.31,.18,.054);
                if(mode<.5)lit+=float3(-.059,-.021,.079)*(1-direct);
                else if(mode>3.5)lit=lerp(lit,base,.19);
                lit+=float3(.067,.02,.006)*saturate(-n.y+.27);
                float haze=1-exp(-max(depth-8,0)*.0083);
                float3 sky=lerp(float3(1,.774,.598),float3(.947,.825,.746),saturate(p.y*.043));
                return half4(SRGBToLinear(max(0,lerp(lit,sky,haze))),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
