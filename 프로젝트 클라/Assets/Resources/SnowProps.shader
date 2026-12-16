Shader "Retry/SnowProps"
{
    Properties
    {
        _Age("Break time", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+10" }
        Pass
        {
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Age;
            CBUFFER_END
            struct Attributes {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tint : COLOR;
                float4 pivot : TEXCOORD0;
                float4 velocity : TEXCOORD1;
            };
            struct Varyings {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 world : TEXCOORD1;
                half4 tint : COLOR;
            };
            float3 spin(float3 v,float s,float c)
            {
                float3 axis=normalize(float3(.69,.29,.96));
                return v*c+cross(axis,v)*s+axis*dot(axis,v)*(1-c);
            }
            Varyings vert(Attributes a)
            {
                Varyings o;
                float3 p=a.positionOS.xyz, n=a.normalOS;
                // Each fragment has a shared pivot and velocity. Ballistic motion and a small
                // bounce are visual only, without creating a Rigidbody for each snow clump.
                if(a.pivot.w>0)
                {
                    float t=_Age;
                    float3 center=a.pivot.xyz;
                    float3 velocity=a.velocity.xyz;
                    float s,c;
                    sincos(a.velocity.w*t,s,c);
                    float radius=a.pivot.w;
                    float land=(velocity.y+sqrt(velocity.y*velocity.y+28*max(0,center.y-radius)))/14;
                    float after=max(t-land,0);
                    float scale=1-smoothstep(.72,1.32,t);
                    float3 offset=spin(p-center,s,c)*scale;
                    center.xz+=velocity.xz*(min(t,land)+.27*min(after,.3));
                    center.y=t<land?center.y+velocity.y*t-7*t*t:radius*scale+max(0,after*(1.52-7*after));
                    p=center+offset;
                    n=spin(n,s,c);
                }
                o.world=TransformObjectToWorld(p);
                o.pos=TransformWorldToHClip(o.world);
                o.normal=TransformObjectToWorldNormal(n);
                o.tint=a.tint;
                return o;
            }
            half4 frag(Varyings i):SV_Target
            {
                half3 n=normalize(i.normal);
                half3 eye=GetWorldSpaceNormalizeViewDir(i.world);
                half rim=pow(saturate(1-abs(dot(n,eye))),3);
                half light=saturate(dot(n,half3(-.45,.76,.465)));
                half3 color=i.tint.rgb;
                half alpha=1;
                if(i.tint.a<.10h) alpha=.45h;
                else if(i.tint.a<.8h) {
                    half sparkle=pow(saturate(dot(reflect(-eye,n),half3(-.69,.56,.44))),12);
                    color=color*(.64h+light*.77h)+half3(.36,.8,1)*(rim*.86h+sparkle);
                } else {
                    half freckle=frac(52.982h*frac(dot(i.pos.xy,float2(.06711056,.00583715))));
                    color*=half3(.37,.53,.74)+half3(.78,.67,.56)*light;
                    color*=.965h+.07h*freckle;
                    color+=half3(.12,.25,.32)*rim;
                }
                half mist=saturate((distance(_WorldSpaceCameraPos,i.world)-10)*.028h);
                return half4(lerp(color,half3(.074,.175,.29),mist),alpha);
            }
            ENDHLSL
        }
    }
}
