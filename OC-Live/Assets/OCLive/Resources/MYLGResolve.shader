Shader "Hidden/MYLG/PortraitResolve" {
    Properties { _MainTex ("Portrait", 2D) = "white" {} }
    SubShader {
        Cull Off ZTest Always ZWrite Off
        CGINCLUDE
        sampler2D _MainTex;
        float4 _Window; // width, height, left margin, portrait width
        float _ScreenTarget;
        float RowUV(float y) {
            return (_ScreenTarget!=0 ? _Window.y-y : y)/_Window.y;
        }
        ENDCG
        Pass {
            CGPROGRAM
            #pragma target 4.0
            #pragma vertex vert
            #pragma fragment frag
            float4 vert(uint vertex : SV_VertexID) : SV_POSITION {
                return float4(vertex==1 ? 3 : -1, vertex==2 ? 3 : -1, 0, 1);
            }
            float4 frag(float4 pixel : SV_POSITION) : SV_Target {
                // D3D pixel centers land halfway between the four original samples.
                return tex2D(_MainTex, float2((pixel.x-_Window.z)/_Window.w, RowUV(pixel.y)));
            }
            ENDCG
        }
        Pass {
            CGPROGRAM
            #pragma target 4.0
            #pragma vertex edge
            #pragma fragment fill
            struct EdgeRow {
                float4 pos : SV_POSITION;
                nointerpolation float4 tint : COLOR0;
            };
            EdgeRow edge(uint id : SV_VertexID) {
                uint row=id/12, corner=id%6;
                bool right=(id%12)>=6;
                float2 uv=float2(right ? 1 : 0, RowUV(row+.5));
                EdgeRow o;
                o.tint=tex2Dlod(_MainTex,float4(uv,0,0));
                bool outer=corner==0 || corner==3 || corner==5;
                bool lower=corner==2 || corner==4 || corner==5;
                float x=outer ? 1 : _Window.w/_Window.x;
                float y=1-2*(row+(lower ? 1.0 : 0.0))/_Window.y;
                o.pos=all(o.tint==float4(0,1,0,1)) ? float4(0,0,0,1) : float4(right ? x : -x,y,0,1);
                return o;
            }
            float4 fill(EdgeRow i) : SV_Target { return i.tint; }
            ENDCG
        }
    }
    Fallback Off
}
