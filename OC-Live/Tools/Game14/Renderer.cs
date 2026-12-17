// D3D11 offscreen renderer. The only readback per frame is a single pixel,
// used as a blocking completion fence and a check against a blank workload.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using P = System.IntPtr;

sealed unsafe class Renderer : IDisposable {
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid,out P factory);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(P adapter,int type,P module,uint flags,
        P levels,uint count,uint sdk,out P device,out int level,out P context);
    [DllImport("d3dcompiler_47.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
    static extern int D3DCompile(byte[] data,UIntPtr size,string name,P defines,P include,
        string entry,string profile,uint flags,uint flags2,out P code,out P errors);

    // COM vtable slots are for the base ID3D11Device / ID3D11DeviceContext.
    static T Fn<T>(P obj,int slot) where T:class {
        P addr=Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*P.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(addr,typeof(T));
    }
    static void Check(int hr) { if(hr<0) Marshal.ThrowExceptionForHR(hr); }
    static void Release(P p) { if(p!=P.Zero) Marshal.Release(p); }
    delegate int Next(P factory,uint i,out P adapter);
    delegate int Describe(P adapter,P desc);
    delegate P Bytes(P blob);
    delegate UIntPtr Length(P blob);
    delegate int Create(P dev,uint* desc,P initial,out P obj);
    delegate int CreateShader(P dev,P code,UIntPtr size,P link,out P shader);
    delegate int View(P dev,P texture,P desc,out P view);
    delegate void Bind(P ctx,uint first,uint count,ref P obj);
    delegate void SetShader(P ctx,P shader,P classes,uint count);
    delegate void SetTopology(P ctx,uint topology);
    delegate void SetTargets(P ctx,uint count,ref P target,P depth);
    delegate void SetViewport(P ctx,uint count,float* viewport);
    delegate void Update(P ctx,P buffer,uint sub,P box,float* data,uint pitch,uint depthPitch);
    delegate void Draw(P ctx,uint count,uint first);
    delegate void Copy(P ctx,P dst,uint dsub,uint x,uint y,uint z,P src,uint ssub,uint* box);
    [StructLayout(LayoutKind.Sequential)]
    struct Mapping { public P Data; public uint RowPitch,DepthPitch; }
    delegate int Map(P ctx,P texture,uint sub,uint mode,uint flags,out Mapping mapped);
    delegate void Unmap(P ctx,P texture,uint sub);
    delegate int CreateQuery(P dev,uint* desc,out P query);
    delegate void Mark(P ctx,P query);
    delegate int GetData(P ctx,P query,void* result,uint size,uint flags);

    P device,ctx,target,view,readback,constants,vs,ps,disjoint,beginStamp,endStamp;
    readonly uint x,y;
    readonly Update update;
    readonly Draw draw;
    readonly Copy copy;
    readonly Map map;
    readonly Unmap unmap;
    readonly Mark begin,end;
    readonly GetData get;
    public string Adapter { get; private set; }
    public uint Pixel { get; private set; }

    P Hardware(int preferred) {
        Guid id=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        P factory,best=P.Zero;
        Check(CreateDXGIFactory1(ref id,out factory));
        byte* desc=stackalloc byte[320];
        long memory=-1;
        try {
            for(uint i=0;;i++) {
                P a;
                int status=Fn<Next>(factory,12)(factory,i,out a);
                if(status==unchecked((int)0x887a0002)) break; // DXGI_ERROR_NOT_FOUND
                Check(status);
                try {
                    Check(Fn<Describe>(a,10)(a,(P)desc));
                    // DXGI_ADAPTER_DESC1 on x64: name[128], 4 uints, 3 SIZE_T, LUID, flags.
                    if((*(uint*)(desc+304)&2)!=0 || (preferred>=0 && i!=preferred)) continue;
                    long dedicated=*(long*)(desc+272);
                    if(dedicated>memory) {
                        memory=dedicated;
                        Adapter=i+" "+Marshal.PtrToStringUni((P)desc);
                        Release(best); best=a; a=P.Zero;
                    }
                } finally { Release(a); }
            }
        } finally { Release(factory); }
        if(best==P.Zero) throw new Exception("No requested hardware DXGI adapter");
        return best;
    }

    P Shader(byte[] src,string entry,string profile,int slot) {
        P blob,errors;
        int hr=D3DCompile(src,(UIntPtr)src.Length,"Course.hlsl",P.Zero,P.Zero,entry,profile,0x8000,0,out blob,out errors);
        try {
            if(hr<0 && errors!=P.Zero) throw new Exception(Marshal.PtrToStringAnsi(Fn<Bytes>(errors,3)(errors)));
            Check(hr);
            P result;
            Check(Fn<CreateShader>(device,slot)(device,Fn<Bytes>(blob,3)(blob),Fn<Length>(blob,4)(blob),P.Zero,out result));
            return result;
        } finally { Release(errors); Release(blob); }
    }

    public Renderer(int width,int height,int preferred) {
        P adapter=Hardware(preferred);
        try {
            int feature;
            Check(D3D11CreateDevice(adapter,0,P.Zero,0,P.Zero,0,7,out device,out feature,out ctx));
            if(feature<0xb000) throw new Exception("D3D feature level 11.0 required");
        } finally { Release(adapter); }
        byte[] src;
        using(var input=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Course.hlsl")))
            src=Encoding.UTF8.GetBytes(input.ReadToEnd());
        vs=Shader(src,"VS","vs_5_0",12);
        ps=Shader(src,"PS","ps_5_0",15);
        fixed(uint* rt=new uint[]{(uint)width,(uint)height,1,1,28,1,0,0,32,0,0})
            Check(Fn<Create>(device,5)(device,rt,P.Zero,out target));
        fixed(uint* staging=new uint[]{1,1,1,1,28,1,0,3,0,0x20000,0})
            Check(Fn<Create>(device,5)(device,staging,P.Zero,out readback));
        Check(Fn<View>(device,9)(device,target,P.Zero,out view));
        fixed(uint* cb=new uint[]{64,0,4,0,0,0})
            Check(Fn<Create>(device,3)(device,cb,P.Zero,out constants));
        Fn<SetTargets>(ctx,33)(ctx,1,ref view,P.Zero);
        fixed(float* viewport=new float[]{0,0,width,height,0,1})
            Fn<SetViewport>(ctx,44)(ctx,1,viewport);
        Fn<SetTopology>(ctx,24)(ctx,4);
        Fn<SetShader>(ctx,11)(ctx,vs,P.Zero,0);
        Fn<SetShader>(ctx,9)(ctx,ps,P.Zero,0);
        Fn<Bind>(ctx,16)(ctx,0,1,ref constants);
        update=Fn<Update>(ctx,48); draw=Fn<Draw>(ctx,13);
        copy=Fn<Copy>(ctx,46); map=Fn<Map>(ctx,14); unmap=Fn<Unmap>(ctx,15);
        x=(uint)(width*.54); y=(uint)(height*.67);
        uint* query=stackalloc uint[2];
        query[0]=3; query[1]=0;
        var create=Fn<CreateQuery>(device,24);
        Check(create(device,query,out disjoint));
        query[0]=2;
        Check(create(device,query,out beginStamp));
        Check(create(device,query,out endStamp));
        begin=Fn<Mark>(ctx,27); end=Fn<Mark>(ctx,28); get=Fn<GetData>(ctx,29);
    }

    public double Frame(float[] data) {
        fixed(float* p=data) update(ctx,constants,0,P.Zero,p,0,0);
        begin(ctx,disjoint);
        end(ctx,beginStamp);
        draw(ctx,3,0);
        end(ctx,endStamp);
        end(ctx,disjoint);
        uint* box=stackalloc uint[6];
        box[0]=x; box[1]=y; box[2]=0; box[3]=x+1; box[4]=y+1; box[5]=1;
        copy(ctx,readback,0,0,0,0,target,0,box);
        Mapping m;
        Check(map(ctx,readback,0,1,0,out m));
        Pixel=*(uint*)m.Data;
        unmap(ctx,readback,0);
        ulong* info=stackalloc ulong[2];
        ulong first=0,last=0;
        if(get(ctx,disjoint,info,16,1)!=0 || info[0]==0 || (uint)info[1]!=0 ||
           get(ctx,beginStamp,&first,8,1)!=0 || get(ctx,endStamp,&last,8,1)!=0 || last<first) return -1;
        return (last-first)*1000.0/info[0];
    }

    public void Dispose() {
        foreach(P obj in new[]{beginStamp,endStamp,disjoint,ps,vs,constants,readback,view,target,ctx,device}) Release(obj);
    }
}
