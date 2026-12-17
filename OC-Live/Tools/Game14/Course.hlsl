// Lantern Run. A fixed-step hovercraft slalom seen from a chase camera.
cbuffer Course : register(b0) {
    float4 resolution; // width, height, samples, time
    float4 runner;     // lateral position, lateral speed, distance, impact flash
    float4 gates0;     // z distance to gate, safe lane center
    float4 gates1;
};
float4 VS(uint id:SV_VertexID) : SV_POSITION {
    float2 p=float2((id<<1)&2,id&2);
    return float4(p*float2(2,-2)+float2(-1,1),0,1);
}
float box(float3 p, float3 b) {
    float3 d=abs(p)-b;
    return length(max(d,0))+min(max(d.x,max(d.y,d.z)),0);
}
float gate(float3 p,float2 opening) {
    float3 d=float3(abs(p.x-opening.y)-3.50,p.y-1.32,p.z-opening.x);
    return box(d,float3(2.02,1.32,.43));
}
float2 scene(float3 p) {
    float road=p.y;
    float z=p.z+runner.z;
    float x=abs(p.x);
    float rail=box(float3(x-5.15,p.y-.25,0),float3(.18,.43,1));
    float pillar=box(float3(x-6.0,p.y-2.1,frac(z/12)*12-6),float3(.3,2.1,.28));
    float walls=min(min(gate(p,gates0.xy),gate(p,gates0.zw)),
                    min(gate(p,gates1.xy),gate(p,gates1.zw)));
    float3 car=p-float3(runner.x,.68+.05*sin(6*resolution.w),0);
    car.y+=.022*runner.y*car.x;
    float hull=box(car,float3(.72,.19,1.12))-.09;
    float canopy=length((car-float3(0,.23,.1))*float3(1,1.35,.75))-.46;
    float engine=box(float3(abs(car.x)-.83,car.y,car.z+.38),float3(.15,.14,.73))-.04;
    float2 hit=float2(road,1);
    if (rail<hit.x) hit=float2(rail,2);
    if (pillar<hit.x) hit=float2(pillar,3);
    if (walls<hit.x) hit=float2(walls,4);
    if (hull<hit.x) hit=float2(hull,5);
    if (canopy<hit.x) hit=float2(canopy,6);
    if (engine<hit.x) hit=float2(engine,7);
    return hit;
}
float3 race(float2 uv) {
    float3 eye=float3(runner.x*.52,3.25,-6.7);
    float3 dir=normalize(float3(uv.x,uv.y-.23,1.22));
    float3 sun=normalize(float3(-.42,.32,1));
    float3 sky=lerp(float3(.94,.47,.34),float3(.09,.19,.48),saturate(dir.y*2.8));
    sky+=float3(1,.72,.23)*pow(saturate(dot(dir,sun)),250);
    float t=0;
    float2 h=0;
    float3 p=eye;
    [loop] for(int j=0;j<54;j++){
        p=eye+t*dir;
        h=scene(p);
        if(h.x<.003 || t>90) break;
        t+=h.x*.93;
    }
    if(t>90 || h.x>=.003) return sky;
    const float2 e=float2(.002,0);
    float3 n=normalize(float3(scene(p+e.xyy).x-scene(p-e.xyy).x,
                              scene(p+e.yxy).x-scene(p-e.yxy).x,
                              scene(p+e.yyx).x-scene(p-e.yyx).x));
    float3 c=float3(.076,.092,.151);
    float3 glow=0;
    float x=abs(p.x), z=p.z+runner.z;
    if(h.y==1) {
        c*=.86+.14*step(.05,frac(z*.36));
        if(abs(x-1.55)<.035 && frac(z*.2)<.56) c=.82;
        if(abs(x-4.7)<.12) glow=float3(.2,.89,.94);
        c*=.45+.55*saturate(length((p.xz-float2(runner.x,0))*float2(.6,.4)));
    } else if(h.y<=3) {
        c=float3(.14,.18,.24);
        if(p.y>.6) glow=float3(.17,.65,.96);
    } else if(h.y==4) {
        c=lerp(float3(.25,.06,.09),float3(1,.39,.08),step(.5,frac((p.x+p.y)*.81)));
        if (p.y>2.49) glow=float3(1,.27,.04);
    } else if(h.y==5) {
        c=float3(.97,.55,.05);
    } else if(h.y==7 && p.z<-1.1) {
        glow=float3(.02,.84,1);
    }
    c*=.48+.6*saturate(dot(n,sun));
    c+=glow+.3*pow(saturate(dot(reflect(dir,n),sun)),24);
    return lerp(c,sky,1-exp(-t*.012));
}
float4 PS(float4 pos:SV_POSITION) : SV_Target {
    float3 color=0;
    [loop] for(int s=0;s<(int)resolution.z;s++) {
        float2 offset=frac(float2(.75487766,.56984029)*s+.5)-.5;
        color+=race((pos.xy+offset-resolution.xy*.5)*float2(1,-1)/resolution.y);
    }
    return float4(sqrt(saturate(color/resolution.z+runner.w*float3(.35,.03,.01))),1);
}
