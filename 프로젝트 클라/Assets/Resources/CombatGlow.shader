Shader "Retry/Combat glow"
{
    Properties { _Mode("Brush",Float)=0 }
    SubShader {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+12" "RenderType"="Transparent" }
        Pass {
            Cull Off ZWrite Off Blend SrcAlpha One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _Mode;
            CBUFFER_END
            struct V { float4 p:SV_POSITION; float2 uv:TEXCOORD0; half4 color:COLOR; };
            V vert(float4 p:POSITION,half4 color:COLOR,float2 uv:TEXCOORD0){
                V o;o.p=TransformObjectToHClip(p.xyz);o.color=color;o.uv=uv;return o;
            }
            half4 frag(V i):SV_Target {
                float2 p=2*i.uv-1;
                float t=_Time.y;
                float r=length(p);
                float2 q=abs(p);
                half3 tint=i.color.rgb;
                half light=0;
                if(_Mode<.5) {
                    // A tapered slash with a fine cutting edge and a second hairline.
                    float u=i.uv.x;
                    float v=i.uv.y;
                    float edge=.966-.014*sin(5*u);
                    float hot=exp2(-65*abs(v-edge));
                    float thread=exp2(-128*abs(v-edge+.086+.11*(1-u)));
                    float fan=smoothstep(.12,1,v)*(1-smoothstep(.96,1,v));
                    light=(.81*fan+1.14*hot+.64*thread)*smoothstep(0,.27,u)*(1-smoothstep(.97,1,u));
                    tint=lerp(tint,half3(1,.98,.89),hot*.85);
                }else if(_Mode<1.5) {
                    // Blade corona. The line's UVs are stretched from guard to point.
                    float wave=.04*sin(20*i.uv.x-6*t)+.06*sin(9*i.uv.x+3*t);
                    float d=abs(p.y+wave);
                    float glint=exp2(-35*abs(i.uv.x-frac(t*.57)));
                    light=(.48*exp2(-d*4)+.63*exp2(-d*14)+glint*.4)*(1-smoothstep(.67,1,d));
                    light*=smoothstep(0,.15,i.uv.x)*(1-smoothstep(.9,1,i.uv.x));
                }else if(_Mode<2.5) {
                    float d=length(float2(p.x*(1.7+.68*p.y)+.18*sin(4*p.y+7*t),p.y));
                    light=pow(saturate(1-d),1.65)*1.84;
                }else if(_Mode<3.5) {
                    float d=q.x*1.7+q.y;
                    light=(1-smoothstep(.49,.66,d))*(.42+.74*step(.06,p.x))+.24*saturate(1-r);
                }else if(_Mode<4.5) {
                    light=pow(saturate(1-r),2)+.9*exp2(-19*min(q.x,q.y))*(1-smoothstep(.2,1,r));
                }else if(_Mode<5.5) {
                    light=.54*exp2(-18*abs(r-.68))+.29*saturate(1-r)+.71*exp2(-12*length(p-float2(-.24,.34)));
                }else if(_Mode<6.5) {
                    light=exp2(-18*abs(p.y+.22*p.x))*saturate(1-q.x)+
                        .57*exp2(-23*abs(p.x-.22*p.y))*saturate(1-q.y)+.88*exp2(-5*r);
                }else {
                    float flow=frac(i.uv.x*3-t*.84);
                    float mask=smoothstep(0,.085,i.uv.x)*(1-smoothstep(.92,1,i.uv.x));
                    light=(.23+.76*flow*flow)*mask*(exp2(-3*q.y)+.42*exp2(-9*q.y));
                }
                return half4(tint*1.72,i.color.a*light);
            }
            ENDHLSL
        }
    }
}
