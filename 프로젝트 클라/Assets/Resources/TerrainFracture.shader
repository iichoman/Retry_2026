Shader "Retry/Terrain fracture"
{
    Properties
    {
        _Tint("Mineral",Color)=(.2,.85,1,1)
        _Damage("Damage",Float)=0
        _Impact("Impact time",Float)=-100
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+6" }
        Pass
        {
            Cull Off
            Offset -1,-1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            half4 _Tint;
            float _Damage, _Impact;
            float4 _Scars[3];
            float4 _Burst, _Origin;
            float _FxAge;
            CBUFFER_END
            struct Input {float4 positionOS:POSITION; float4 data:TEXCOORD0; float4 motion:TEXCOORD1;};
            struct Output {float4 positionCS:SV_POSITION; half3 tint:TEXCOORD0; half edge:TEXCOORD1; float3 scarPos:TEXCOORD2;};
            Output Vert(Input v)
            {
                Output o;
                float3 p=v.positionOS.xyz;
                o.scarPos=p;
                float t=max(0,_Time.y-_Impact);
                if(v.data.w<0)
                {
                    // One draw of ballistic, spinning fragments. No Rigidbody or collision pairs.
                    t=max(0,_FxAge-v.motion.w*.072);
                    float endTime=.61+v.motion.w*.47+_Burst.w*.29;
                    float a=t*(6+v.motion.w*10);
                    float s,c; sincos(a,s,c);
                    float3 q=p-v.data.xyz;
                    q.xz=mul(float2x2(c,-s,s,c),q.xz);
                    q.xy=mul(float2x2(c,s,-s,c),q.xy);
                    float3 center=lerp(_Origin.xyz+(v.data.xyz-float3(0,1.55,0))*.083,v.data.xyz,_Burst.w*.66);
                    float3 vel=v.motion.xyz*lerp(.73,1.34,_Burst.w)+_Burst.xyz*(.58+v.motion.w);
                    center+=vel*t;
                    center.y=max(.035,center.y-8.2*t*t);
                    p=center+q*saturate((endTime-t)*5)*(.21+_Burst.w*.55);
                    o.tint=lerp(_Tint.rgb*.22,_Tint.rgb*1.21,v.motion.w);
                    o.edge=2;
                }
                else
                {
                    float pulse=saturate(1-t*4);
                    float bright=step(v.data.y,_Damage);
                    o.tint=lerp(_Tint.rgb*.055,_Tint.rgb*(1.16+_Damage*1.9+pulse*3),bright);
                    o.edge=v.data.x;
                }
                o.positionCS=TransformObjectToHClip(p);
                return o;
            }
            half4 Frag(Output i):SV_Target
            {
                if(i.edge>1.5h)return half4(i.tint,1);
                float dist=64;
                [unroll]for(int j=0;j<3;j++)
                    if(_Scars[j].w>.01)dist=min(dist,distance(i.scarPos,_Scars[j].xyz)-_Scars[j].w);
                clip(dist+.015);
                half core=1-smoothstep(.12h,.66h+_Damage*.24h,abs(i.edge));
                half heat=saturate(1-dist*.87h)*saturate(_Damage*1.6h);
                half3 fissure=lerp(i.tint,half3(2.15,1.15,.41),heat*.75h);
                return half4(lerp(_Tint.rgb*.032h,fissure,core),1);
            }
            ENDHLSL
        }
    }
}
