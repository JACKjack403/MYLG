Shader "OCLive/PortraitFace" {
    Properties {
        _MainTex ("Face atlas", 2D) = "white" {}
        _Ink ("Contour", Color) = (.42,.216,.216,1)
        _Width ("Contour width", Float) = .00064
        _Underside ("Lower jaw", Range(0,1)) = 0
    }
    SubShader {
        Tags { "RenderType"="Opaque" }
        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            half _Underside, _FringeStrength;
            float4 _Fringe;
            float4x4 _WorldToRest;
            struct Varyings {
                float4 position:SV_POSITION;
                float2 uv:TEXCOORD0;
                float2 rest:TEXCOORD1;
            };
            Varyings vert(appdata_base v) {
                Varyings o;
                o.position=UnityObjectToClipPos(v.vertex);
                o.uv=v.texcoord.xy;
                o.rest=mul(_WorldToRest,mul(unity_ObjectToWorld,v.vertex)).xy;
                return o;
            }
            half4 frag(Varyings i):SV_Target {
                half3 skin=tex2D(_MainTex,i.uv).rgb;
                float h=i.rest.y-.331-.50*abs(i.rest.x);
                half rim=(1-smoothstep(.001,.021,h))*(1-smoothstep(.369,.397,i.rest.y));
                // Only warm the bottom of the jaw. Eyes and mouth have separate materials.
                half3 tint=lerp(half3(.994,.949,.944),half3(1.01,.95,.965),_Underside);
                // Soft silhouette in head space, sampled from three moving locks.
                float x=i.rest.x, y=i.rest.y;
                float mid=abs(x-.017-_Fringe.x+.91*(y-.416-_Fringe.y));
                float center=(1-smoothstep(.006,.026,mid))*smoothstep(.393,.423,y-_Fringe.y);
                float sides=1-smoothstep(.007,.026,min(abs(x+.064-_Fringe.z-.45*(y-.445)),
                                                        abs(x-.070-_Fringe.w+.46*(y-.445))));
                // The face atlas already contains a broad patch of shade in
                // the exposed triangle between the centre and swept locks.
                // Limit the correction to that opening in rest coordinates.
                float gapX=x+.65*(y-.443);
                half gap=smoothstep(-.025,-.009,gapX)*(1-smoothstep(.040,.055,gapX))
                    *smoothstep(.409,.424,y)*(1-smoothstep(.472,.49,y))*(1-_Underside);
                half skinTone=smoothstep(.74,.808,skin.g)*(1-smoothstep(.90,.924,skin.g));
                half3 lit=half3(.937,.902,.878);
                // Keep only a short soft falloff under the moving hair edges.
                float edge=.454-.46*x+.45*_Fringe.w;
                half contact=smoothstep(edge-.014,edge-.002,y);
                skin+=max(lit-skin,0)*((.96-.12*contact)*gap*skinTone);
                half shade=lerp(max(center,sides*smoothstep(.419,.457,y)),.52*contact,gap)
                    *_FringeStrength*(1-_Underside);
                skin*=1-half3(.055,.081,.098)*shade;
                return half4(skin*lerp(half3(1,1,1),tint,rim),1);
            }
            ENDCG
        }
        UsePass "OCLive/Hair/CONTOUR"
    }
}
