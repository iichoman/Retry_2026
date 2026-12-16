Shader "Retry/Dungeon air"
{
    Properties { _Style("Contact, dust, snow, sand", Float) = 0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Style;
            CBUFFER_END
            struct Input { float3 p:POSITION; float2 uv:TEXCOORD0; half4 color:COLOR; };
            struct Output { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; half4 color:COLOR; };
            Output vert(Input a)
            {
                Output o;
                o.uv = a.uv;
                if (_Style < 0)
                {
                    o.pos = TransformWorldToHClip(a.p);
                    o.color = a.color;
                    return o;
                }

                float3 eye = GetCameraPositionWS();
                float t = _Time.y, seed = frac(a.p.z * 193.73 + a.p.y * 153.1);
                float drift = sin(t * .63 + a.p.y * 55 + a.p.z * 29);
                float2 origin = a.p.xz * 26;
                float height = frac(a.p.y + t * (.013 + seed*.009));
                float2 size = .009 + seed * .012;
                o.color = half4(1.4,.88,.39,.52);
                if (_Style < .5)
                {
                    origin += float2(t*.08+drift*.25,drift*.26);
                }
                else if (_Style < 1.5)
                {
                    height = frac(a.p.y - t*(.064+seed*.067));
                    origin += float2(.31*t + drift*.57, drift*.24 + .09*t);
                    size *= 1.18;
                    o.color = half4(.67,1.2,1.6,.76);
                }
                else if (_Style < 2.5)
                {
                    height = a.p.y*a.p.y * (.45 + .05*drift) + .022 + .014*drift;
                    origin += float2(t*(1.5+seed*2.7), .44*t + drift*.45);
                    size *= float2(3.25,.53);
                    o.color = half4(1.27,.76,.30,.46);
                }
                else if(_Style<3.5)
                {
                    height = frac(a.p.y + t*(.09+seed*.125));
                    origin += float2(.21*t+.57*drift,.3*drift);
                    size *= float2(.8,1.95);
                    o.color = half4(3.8,.71,.11,.82*(1-height));
                }
                else
                {
                    origin += float2(t*.04+.3*drift,drift*.13);
                    size *= .94;
                    o.color = half4(1.42,1.58,1.91,.54);
                }
                // Wrap outside the visible radius. Panning the camera does not drag the particles.
                float2 relative = frac((origin-eye.xz)/26+.5)*26-13;
                float3 center = float3(relative.x+eye.x,1.04+height*5.6,relative.y+eye.z);
                float distanceToEye = distance(eye, center);
                float nearFade = smoothstep(1.15, 3.1, distanceToEye);
                o.color.a *= nearFade * (1-smoothstep(7,12.9,distanceToEye))
                          * saturate(min(height,1-height)*22) * (.76 + .24*drift);
                float3 right = (_Style > 1.5 && _Style<2.5) ? float3(.983,0,.184) : UNITY_MATRIX_I_V._m00_m10_m20;
                float3 up = UNITY_MATRIX_I_V._m01_m11_m21;
                o.pos = TransformWorldToHClip(center + right*a.uv.x*size.x + up*a.uv.y*size.y);
                return o;
            }
            half4 frag(Output i):SV_Target
            {
                half falloff = saturate(1 - dot(i.uv,i.uv));
                return half4(i.color.rgb, i.color.a * falloff * falloff);
            }
            ENDHLSL
        }
    }
}
