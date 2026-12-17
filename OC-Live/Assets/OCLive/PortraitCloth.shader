Shader "OCLive/PortraitCloth" {
    Properties {
        [HideInInspector] _Ramp0 ("0", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp1 ("1", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp2 ("2", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp3 ("3", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp4 ("4", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp5 ("5", Vector) = (1,1,1,1)
        [HideInInspector] _Ramp6 ("6", Vector) = (1,1,1,1)
        _Ink ("Contour", Color) = (.44,.36,.4,1)
        _Width ("Contour width", Float) = .00064
        [Toggle] _SilhouetteOnly ("Outer edge only", Float) = 0
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local __ OC_COTTON OC_WOOL OC_COLLAR OC_SILVER OC_LEATHER
            #include "UnityCG.cginc"
            #include "PortraitRamp.cginc"
            struct Varyings {
                float4 pos : SV_POSITION;
                half3 normal : TEXCOORD0;
                half3 tone : TEXCOORD1;
                float4 layers : TEXCOORD2;
            };
            Varyings vert(appdata_full v) {
                Varyings o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.tone = v.color.rgb;
                o.layers = float4(v.texcoord.xy,v.texcoord1.xy);
                return o;
            }
            half4 frag(Varyings i) : SV_Target {
                half3 c = PortraitRamp(normalize(i.normal))*i.tone;
                #if defined(OC_COTTON)
                    c += (1-c)*i.layers.w*half3(1,.941,.926);
                    c *= i.layers.rgb;
                #elif defined(OC_COLLAR)
                    float seam = min(i.layers.x,1-i.layers.x);
                    float coverage = 1-smoothstep(.02,.15+.4*fwidth(seam),seam);
                    c = lerp(c,half3(.255,.156,.165),.77*coverage);
                #elif defined(OC_WOOL)
                    // The same V-knit pattern as the Wool UV in Blender.
                    float2 phase = i.layers.xy*6.283185;
                    half across = cos(phase.x);
                    half weave = .46*cos(phase.y+1.87*across)+.16*across;
                    half visibility = 1-smoothstep(.19,.53,max(fwidth(i.layers.x),fwidth(i.layers.y)));
                    c *= 1-.235*(.44+visibility*weave)*half3(.3895,.5322,.5379);
                    half fold=saturate(1-abs(normalize(i.normal).z));
                    c*=1-.035*fold*fold;
                #elif defined(OC_SILVER)
                    half gleam=saturate(dot(normalize(i.normal),half3(.196,.36,-.912)));
                    gleam*=gleam; gleam*=gleam; gleam*=gleam;
                    c+=(1-c)*.50*gleam*gleam*half3(.86,.94,1);
                #elif defined(OC_LEATHER)
                    half rim=1-abs(normalize(i.normal).z);
                    c+=half3(.016,.021,.032)*rim*rim;
                #endif
                return half4(DisplayColor(c),1);
            }
            ENDCG
        }
        UsePass "OCLive/Hair/CONTOUR"
    }
}
