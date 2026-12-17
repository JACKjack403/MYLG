Shader "OCLive/Iris" {
    Properties { _MainTex ("Iris atlas", 2D) = "white" {} }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Catchlight;
            half4 frag(v2f_img i) : SV_Target {
                // Twin ice coordinates are remapped onto UV0 by export_eco.py.
                float2 uv = i.uv;
                half3 c = tex2D(_MainTex, uv).rgb;
                #ifdef UNITY_COLORSPACE_GAMMA
                    c = GammaToLinearSpace(c);
                #endif
                c *= lerp(half3(1,1,1), half3(.13287,.24620,.45641), .58);
                half3 blue = lerp(half3(.64448,.83077,1), half3(.22323,.50289,1),
                                  saturate((uv.y-.324)/.027));
                c += (1-c)*blue*.32*saturate((.366-uv.y)/.015);
                float2 p=uv-_Catchlight.xy;
                float d=min(distance(p,float2(.034,.367))-.0036,
                            distance(p+_Catchlight.xy*.35,float2(.056,.355))-.0023);
                float edge=max(.000001,fwidth(d)*.63*_Catchlight.z);
                half glint=1-smoothstep(-edge,edge,d);
                c=lerp(c,half3(.90466,.97345,1),glint);
                #ifdef UNITY_COLORSPACE_GAMMA
                    c = LinearToGammaSpace(c);
                #endif
                return half4(c,1);
            }
            ENDCG
        }
    }
}
