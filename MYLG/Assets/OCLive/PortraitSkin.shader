Shader "OCLive/PortraitSkin" {
    Properties {
        [HideInInspector] _Ramp0 ("0", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp1 ("1", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp2 ("2", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp3 ("3", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp4 ("4", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp5 ("5", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp6 ("6", Vector) = (1,1,1,1)
        _Ink ("Contour", Color) = (.42,.216,.216,1)
        _Width ("Contour width", Float) = .00048
        [HideInInspector] _ShoulderContour ("Shoulder silhouette", Float) = 1
        _Tint ("Lit skin", Color) = (.975,.918,.893,1)
        _Shade ("Chin shadow", Color) = (.867,.693,.671,1)
        _Bounce ("Hair reflection", Color) = (.855,.852,.936,1)
        _ShadowWeight ("Moving shadow", Range(0,1)) = .88
        _Softness ("Shadow softness", Range(.004,.035)) = .014
        _ToneWeight ("Baked details", Range(0,1)) = .8
        _ChestShadow ("Chest shadow strength", Range(0,1)) = .60
        _ChestExtent ("Chest shadow size", Range(.4,1.5)) = .75
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "PortraitRamp.cginc"
            half4 _Tint, _Shade, _Bounce;
            half _ShadowWeight, _ToneWeight;
            float _ChestShadow, _ChestExtent;
            float _Softness;
            float4 _Chin, _JawSides;
            float4x4 _WorldToPortrait;
            struct Varyings {
                float4 position : SV_POSITION;
                float3 p : TEXCOORD0;
                half3 n : TEXCOORD1;
                half3 tone : TEXCOORD2;
                half3 garment : TEXCOORD3;
            };
            Varyings vert(appdata_full v) {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.p = mul(_WorldToPortrait,mul(unity_ObjectToWorld,v.vertex)).xyz;
                o.n = UnityObjectToWorldNormal(v.normal);
                o.tone = v.color.rgb;
                o.garment = half3(v.texcoord.xy,v.texcoord1.x);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                float3 p=i.p;
                half3 n=normalize(i.n);
                half ndl=dot(n,half3(-.34,.56,-.75));
                half edge=1-smoothstep(-.23,.63,ndl);
                half neck=smoothstep(.246,.303,p.y);
                // Fade the original static chin mask out above the clavicles.
                half details=saturate((1-i.tone.g)*2.65)*_ToneWeight*lerp(.77,.085,neck);
                half baseShade=saturate(.30*edge + .11*neck + details);
                half3 skin=lerp(_Tint.rgb,_Shade.rgb,baseShade);
                // Feather only the central baked shadow, in moving chest space.
                float2 q=float2(p.x,max(0,p.y-.183))/(float2(.021,.043)*_ChestExtent);
                float center=1-smoothstep(0,1,dot(q,q));
                float local=(1-smoothstep(.022,.048,abs(p.x)))*(1-smoothstep(.233,.247,p.y));
                half3 garment=lerp(1,i.garment,lerp(1,_ChestShadow*center,local));
                half3 original=DisplayColor(PortraitRamp(n)*i.tone*garment);
                skin=lerp(original,skin,smoothstep(.243,.299,p.y));

                // Front-view lower jaw, projected from three bone-space points.
                // The rounded vertex removes the sharp V under the chin.
                float dx=p.x-_Chin.x;
                float left=(_JawSides.y-_Chin.y)/max(.012,_Chin.x-_JawSides.x);
                float right=(_JawSides.w-_Chin.y)/max(.012,_JawSides.z-_Chin.x);
                float curve=(sqrt(dx*dx+.000036)-.006)*.5*(left+right)+dx*.5*(right-left);
                float depth=_Chin.y+curve-p.y;
                float lift=_Chin.z;
                float reach=lerp(.049,.020,lift);
                float feather=_Softness*(1+.38*lift);
                half penumbra=1-smoothstep(reach-feather,reach+feather,depth);
                half contact=1-smoothstep(.001,.021,depth);
                half sideFade=1-.62*smoothstep(.015,.055,abs(dx));
                half footprint=saturate(.68*penumbra+.32*contact)*sideFade;
                half shadow=footprint*_ShadowWeight*(1-.41*lift)*smoothstep(.245,.285,p.y);
                skin=lerp(skin,_Shade.rgb,shadow);
                half bounce=neck*smoothstep(.012,.040,abs(p.x))*(.11+.22*abs(n.x));
                skin=lerp(skin,_Bounce.rgb,bounce*(1-.55*shadow));
                return half4(skin,1);
            }
            ENDCG
        }
        UsePass "OCLive/Hair/CONTOUR"
    }
}
