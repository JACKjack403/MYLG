#ifndef OC_PORTRAIT_RAMP
#define OC_PORTRAIT_RAMP
// A-Original uses a linear seven-stop ramp driven by the surface normal.
half4 _Ramp0, _Ramp1, _Ramp2, _Ramp3, _Ramp4, _Ramp5, _Ramp6;
half3 PortraitRamp(half3 normal)
{
    half t = saturate(dot(normal, half3(.33515,.58436,-.73905)));
    half3 c = lerp(_Ramp0.rgb,_Ramp1.rgb,saturate(t/.17));
    c = lerp(c,_Ramp2.rgb,saturate((t-.17)/.035));
    c = lerp(c,_Ramp3.rgb,saturate((t-.205)/.235));
    c = lerp(c,_Ramp4.rgb,saturate((t-.44)/.045));
    c = lerp(c,_Ramp5.rgb,saturate((t-.485)/.315));
    return lerp(c,_Ramp6.rgb,saturate((t-.8)/.2));
}
half3 DisplayColor(half3 c)
{
    #ifdef UNITY_COLORSPACE_GAMMA
        return LinearToGammaSpace(c);
    #else
        return c;
    #endif
}
#endif
