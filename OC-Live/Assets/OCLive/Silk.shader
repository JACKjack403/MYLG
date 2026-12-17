Shader "OCLive/Silk" {
    Properties {
        _Ink ("Contour", Color) = (.4,.4,.537,1)
        _Width ("Contour width", Float) = .00035
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Cull Off
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Varyings { float4 position : SV_POSITION; half4 color : COLOR; };
            Varyings vert(appdata_full v) {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                #ifdef UNITY_COLORSPACE_GAMMA
                    o.color.rgb = LinearToGammaSpace(o.color.rgb);
                #endif
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return half4(i.color.rgb, 1); }
            ENDCG
        }
        UsePass "OCLive/Hair/CONTOUR"
    }
}
