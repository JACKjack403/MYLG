Shader "OCLive/Matte" {
    Properties {
        _Color ("Tint", Color) = (1,1,1,1)
        _Skin ("Neck shading", Range(0,1)) = 0
    }
    SubShader {
        Tags { "RenderType" = "Opaque" }
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            half4 _Color;
            half _Skin;
            struct Varyings { float4 position : SV_POSITION; half3 color : COLOR; };
            Varyings vert(appdata_base v) {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                half n = dot(UnityObjectToWorldNormal(v.normal),half3(-.32,.65,-.68));
                half shade = .74 + .26*smoothstep(-.38,.58,n);
                #ifdef UNITY_COLORSPACE_GAMMA
                    shade = sqrt(shade);
                #endif
                o.color = _Color.rgb * shade;
                half underChin = smoothstep(.19,.315,mul(unity_ObjectToWorld,v.vertex).y);
                o.color *= lerp(half3(1,1,1),half3(.88,.69,.67),_Skin*underChin);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return half4(i.color, 1); }
            ENDCG
        }
    }
}
