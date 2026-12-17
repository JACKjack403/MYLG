Shader "OCLive/PortraitMask" {
    Properties { _MainTex ("Atlas",2D)="white" {} _Cutoff ("Edge",Range(0,1))=.42 }
    SubShader {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Pass {
            Name "INK"
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            half _Cutoff;
            half4 frag(v2f_img i) : SV_Target {
                half4 c=tex2D(_MainTex,i.uv);
                half feather=clamp(fwidth(c.a)*.56,.035,.26);
                c.a=smoothstep(_Cutoff-feather,_Cutoff+feather,c.a);
                clip(c.a-.03);
                return c;
            }
            ENDCG
        }
    }
}
