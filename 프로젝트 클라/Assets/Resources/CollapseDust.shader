Shader "Retry/Collapse Dust"
{
    Properties { _Tint("Dust color",Color)=(.85,.9,1,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            half4 _Tint;
            float4 _Burst,_Origin,_FaceNormal;
            float _FxAge;
            CBUFFER_END
            struct InVertex {float4 p:POSITION; float4 seed:TEXCOORD0;};
            struct Varying {float4 positionCS:SV_POSITION; float2 coord:TEXCOORD0; half3 fog:TEXCOORD1;};
            Varying Vertex(InVertex v)
            {
                Varying o;
                float k=v.seed.z, angle=v.seed.x, s=v.seed.y;
                // A brief puff leaves the struck face immediately, before the low dust rises.
                float jet=(1-step(.21,k))*_Burst.w;
                float floorPuff=step(.42,k)*_Burst.w;
                float age=max(0,_FxAge+.081*jet-(k*.155+floorPuff*(.12+.48*s)));
                float t=saturate(age/(lerp(.66+_Burst.w*1.18,.54,jet)*(.73+v.seed.w*.48)));
                float radius=lerp(.38,1.22,_Burst.w)*(.73+.75*s)*(.26+1.15*sqrt(t));
                radius*=1-.42*jet;
                float3 pos=lerp(_Origin.xyz,float3(0,.17,0),floorPuff);
                float3 radial=float3(sin(angle),0,cos(angle));
                pos+=radial*(1-exp(-4*t))*(.48+.52*k+1.35*floorPuff-.26*jet);
                pos+=_FaceNormal.xyz*jet*(.13+.89*t);
                pos+=_Burst.xyz*(1-jet)*(1-exp(-2*t))*(.18+.22*k);
                pos.y=max(.08,pos.y+age*(.32+.5*s)-t*t*.28);
                float3 center=TransformObjectToWorld(pos);
                float3 right=UNITY_MATRIX_V[0].xyz;
                float3 up=UNITY_MATRIX_V[1].xyz;
                float3 ws=center+radius*(v.p.x*right+v.p.y*up*lerp(.8,.54,floorPuff));
                o.positionCS=TransformWorldToHClip(ws);
                o.coord=v.p.xy;
                float fade=saturate(t*12)*(1-smoothstep(.2,1,t))*saturate((distance(ws,_WorldSpaceCameraPos)-.6)*1.8);
                o.fog=half3(_Tint.a*fade*(.19+.18*_Burst.w+.29*jet),k*32+angle,age);
                return o;
            }
            float Rand(float2 p)
            {
                float3 p3=frac(p.xyx*.1031);
                p3+=dot(p3,p3.yzx+33.33);
                return frac((p3.x+p3.y)*p3.z);
            }
            float Noise(float2 p)
            {
                float2 i=floor(p),f=frac(p);f=f*f*(3-2*f);
                return lerp(lerp(Rand(i),Rand(i+float2(1,0)),f.x),
                    lerp(Rand(i+float2(0,1)),Rand(i+1),f.x),f.y);
            }
            half4 Fragment(Varying i):SV_Target
            {
                float r=dot(i.coord,i.coord);
                clip(min(.99-r,i.fog.x-.001));
                float2 p=i.coord*2.87+i.fog.y+float2(0,-i.fog.z*.65);
                float n=Noise(p)*.68+Noise(p*2.31+i.fog.z*.43)*.32;
                float a=saturate(1-r)*smoothstep(.05,.92,n+.17-r*.18);
                return half4(_Tint.rgb*(.75+n*.46+i.coord.y*.11),i.fog.x*a);
            }
            ENDHLSL
        }
    }
}
