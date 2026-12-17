Shader "OCLive/Hair" {
    Properties {
        _MainTex ("Hair atlas", 2D) = "white" {}
        _Ink ("Contour", Color) = (.4,.4,.537,1)
        _Width ("Contour width", Float) = .00056
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            Stencil { Ref 1 WriteMask 1 Comp Always Pass Replace }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct Varyings { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float3 normal:TEXCOORD1; };
            Varyings vert(appdata_base v) {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }
            half4 frag(Varyings i):SV_Target {
                // A-Original's six-stop hair ramp and Snow screen blend.
                float d = dot(normalize(i.normal),float3(.3114,.54495,-.7785));
                half3 ramp = lerp(half3(.28315,.31855,.50289),half3(.41254,.45641,.61721),saturate(d/.17));
                ramp = lerp(ramp,half3(.7011,.71569,.8388),saturate((d-.17)/.034));
                ramp = lerp(ramp,half3(.77582,.7913,.89627),saturate((d-.204)/.286));
                ramp = lerp(ramp,half3(.93011,.93011,1),saturate((d-.49)/.03));
                ramp = lerp(ramp,half3(1,1,1),saturate((d-.52)/.36));
                half3 c = tex2D(_MainTex,i.uv).rgb;
                #ifdef UNITY_COLORSPACE_GAMMA
                    c = GammaToLinearSpace(c);
                #endif
                c *= .16 + .84*ramp;
                c += (1-c)*.16*half3(1,.93011,.90466);
                #ifdef UNITY_COLORSPACE_GAMMA
                    c = LinearToGammaSpace(c);
                #endif
                return half4(c,1);
            }
            ENDCG
        }
        Pass {
            Name "CONTOUR"
            Cull Front
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float _Width;
            float _SilhouetteOnly;
            float _ShoulderContour;
            float4x4 _WorldToPortrait;
            half4 _Ink;
            float4 vert(appdata_base v):SV_POSITION {
                float3 p = mul(unity_ObjectToWorld,v.vertex).xyz;
                float4 clipPos = UnityWorldToClipPos(p + UnityObjectToWorldNormal(v.normal)*_Width);
                // Draw the outer coat's expanded hull behind every opaque
                // surface, so overlapping sleeves and panels cannot double-line.
                // Only the shoulder material opts in. Keep the neck and all
                // other outlines at their original depth. Move the shoulder
                // hull behind the skin so it cannot bleed through at folds.
                bool shoulder = _ShoulderContour > .5 &&
                    mul(_WorldToPortrait,float4(p,1)).y < .313;
                if (_SilhouetteOnly > .5 || shoulder)
                {
                    #if defined(UNITY_REVERSED_Z)
                        clipPos.z = .0001 * clipPos.w;
                    #else
                        clipPos.z = .9999 * clipPos.w;
                    #endif
                }
                return clipPos;
            }
            half4 frag():SV_Target { return _Ink; }
            ENDCG
        }
    }
}
