Shader "OCLive/PortraitBrow" {
    Properties { _MainTex ("Atlas",2D)="white" {} _Cutoff ("Edge",Range(0,1))=.42 }
    SubShader {
        Tags { "Queue"="AlphaTest+1" "RenderType"="TransparentCutout" }
        // Use the ordinary depth test so the fringe occludes tracked brows.
        UsePass "OCLive/PortraitMask/INK"
    }
}
