using System;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using OCLive;

sealed class Preview : Form
{
    [DllImport("opengl32.dll")] static extern void glClearColor(float r,float g,float b,float a);
    [DllImport("opengl32.dll")] static extern void glClear(int mask);
    [DllImport("opengl32.dll")] static extern void glEnable(int mode);
    [DllImport("opengl32.dll")] static extern void glDisable(int mode);
    [DllImport("opengl32.dll")] static extern void glAlphaFunc(int mode,float value);
    [DllImport("opengl32.dll")] static extern void glOrtho(double left,double right,double bottom,double top,double near,double far);
    [DllImport("opengl32.dll")] static extern void glLoadIdentity();
    [DllImport("opengl32.dll")] static extern void glMatrixMode(int m);
    [DllImport("opengl32.dll")] static extern void glTranslatef(float x,float y,float z);
    [DllImport("opengl32.dll")] static extern void glRotatef(float angle,float x,float y,float z);
    [DllImport("opengl32.dll")] static extern void glTexParameteri(int target,int name,int value);
    [DllImport("opengl32.dll")] static extern void glTexImage2D(int target,int level,int components,int w,int h,int border,int format,int type,IntPtr data);
    [DllImport("opengl32.dll")] static extern void glBindTexture(int target,int texture);
    [DllImport("opengl32.dll")] static extern void glInterleavedArrays(int format,int stride,IntPtr data);
    [DllImport("opengl32.dll")] static extern void glDrawArrays(int mode,int start,int count);
    [DllImport("opengl32.dll")] static extern void glReadPixels(int x,int y,int w,int h,int format,int type,IntPtr memory);
    [DllImport("opengl32.dll")] static extern IntPtr glGetString(int name);
    [DllImport("opengl32.dll")] static extern IntPtr wglCreateContext(IntPtr dc);
    [DllImport("opengl32.dll")] static extern bool wglMakeCurrent(IntPtr dc,IntPtr ctx);
    [DllImport("opengl32.dll")] static extern bool wglDeleteContext(IntPtr ctx);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr win);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr win,IntPtr dc);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder name,int capacity);
    [DllImport("gdi32.dll")] static extern int ChoosePixelFormat(IntPtr dc, byte[] format);
    [DllImport("gdi32.dll")] static extern bool SetPixelFormat(IntPtr dc,int idx,byte[] format);
    [DllImport("gdi32.dll")] static extern int SetDIBitsToDevice(IntPtr dc,int x,int y,int w,int h,int sx,int sy,int start,int count,IntPtr bits,int[] info,int mode);
    class Part
    {
        public bool mask,head;
        public int texture,count;
        public float[] rest, current;
        public float[][] delta;
        public GCHandle pinned;
    }
    List<Part> parts = new List<Part>();
    IntPtr dc,ctx;
    // Keep OpenGL on a dedicated surface and present a DIB so that OBS
    // can also capture this window via BitBlt on hybrid GPU laptops.
    Form surface = new Form { ClientSize = new Size(960,540) };
    IntPtr pixels = Marshal.AllocHGlobal(960*540*4);
    int[] dib = {40,960,540,0x200001,0,960*540*4,0,0,0,0};
    EcoReceiver receiver;
    float[] pivot;
    Stopwatch clock = new Stopwatch();
    double next,previous;
    int frames;
    bool test;
    Timer timer = new Timer();
    static float[] Read(BinaryReader b, int count)
    {
        float[] ret = new float[count];
        Buffer.BlockCopy(b.ReadBytes(count*4),0,ret,0,count*4);
        return ret;
    }
    Preview(bool auto)
    {
        test=auto;
        Text="MYLG Preview";
        ClientSize=new Size(960,540);
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint,true);
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        dc=GetDC(surface.Handle);
        var pf=new byte[40];
        pf[0]=40;pf[2]=1;pf[4]=37;pf[9]=32;pf[23]=24;
        if (!SetPixelFormat(dc,ChoosePixelFormat(dc,pf),pf)) throw new Exception("Pixel format");
        ctx=wglCreateContext(dc);
        if(!wglMakeCurrent(dc,ctx)) throw new Exception("OpenGL context");
        File.WriteAllText("preview.log",Marshal.PtrToStringAnsi(glGetString(0x1F01))+"\n");
        var name = new System.Text.StringBuilder(512);
        GetClassName(Handle,name,name.Capacity);
        File.WriteAllText("window-class.txt",name.ToString());
        glMatrixMode(0x1701);
        glOrtho(-.48,.48,-.27,.27,-3,3);
        glMatrixMode(0x1700);
        glEnable(0xB71);
        glAlphaFunc(0x204,.42f);
        glClearColor(0,1,0,1);
        foreach(int id in new int[]{19,20,22})
        using(var bmp=new Bitmap("tex"+id+".png"))
        {
            bmp.RotateFlip(RotateFlipType.RotateNoneFlipY);
            var raw=bmp.LockBits(new Rectangle(0,0,bmp.Width,bmp.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            glBindTexture(3553,id);
            glTexParameteri(3553,0x2801,9729);
            glTexParameteri(3553,0x2800,9729);
            glTexImage2D(3553,0,4,bmp.Width,bmp.Height,0,0x80E1,0x1401,raw.Scan0);
            bmp.UnlockBits(raw);
        }
        using(var b=new BinaryReader(File.OpenRead("model.bin")))
        {
            pivot=Read(b,3);
            while(true)
            {
                Part p=new Part();
                p.count=b.ReadInt32();
                if(p.count==0) break;
                p.texture=b.ReadInt32();p.mask=b.ReadBoolean();p.head=b.ReadBoolean();
                bool face=b.ReadBoolean();
                p.current=Read(b,p.count*8);
                p.pinned=GCHandle.Alloc(p.current,GCHandleType.Pinned);
                if(face)
                {
                    p.rest=(float[])p.current.Clone();
                    p.delta=new float[4][];
                    for(int k=0;k<4;k++) p.delta[k]=Read(b,p.count*3);
                }
                parts.Add(p);
            }
        }
        receiver=new EcoReceiver();
        timer.Interval=5;
        timer.Tick+=(s,args)=>Render();
        clock.Start();timer.Start();
    }
    void Render()
    {
        double t=clock.Elapsed.TotalSeconds;
        if(t<next) return;
        next=Math.Max(t,next+1.0/30);
        receiver.Tick((float)t,(float)(t-previous));
        previous=t;
        float[] v=receiver.Smooth;
        glClear(0x4100);
        foreach(Part p in parts)
        {
            glLoadIdentity();
            glTranslatef(0,-.35f,0);glRotatef(-90,1,0,0);
            if(p.head)
            {
                glTranslatef(pivot[0],pivot[1],pivot[2]);
                glRotatef(-v[1],0,0,1);glRotatef(-v[0],1,0,0);glRotatef(-v[2],0,1,0);
                glTranslatef(-pivot[0],-pivot[1],-pivot[2]);
            }
            if(p.delta!=null)
            {
                for(int j=0;j<p.count;j++)
                for(int axis=0;axis<3;axis++)
                {
                    int i=j*8+5+axis,d=j*3+axis;
                    p.current[i]=p.rest[i]+p.delta[0][d]*v[3]+p.delta[1][d]*v[4]+
                        p.delta[2][d]*v[5]*.8f+p.delta[3][d]*v[6]*.65f*(1-.6f*v[5]);
                }
            }
            if(p.texture!=0) {glEnable(3553);glBindTexture(3553,p.texture);} else glDisable(3553);
            if(p.mask) glEnable(0xBC0);else glDisable(0xBC0);
            glInterleavedArrays(0x2A2A,0,p.pinned.AddrOfPinnedObject());
            glDrawArrays(4,0,p.count);
        }
        if(test && (frames==3 || frames==95))
        using(var bmp=new Bitmap(960,540))
        {
            var data=bmp.LockBits(new Rectangle(0,0,960,540),ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
            glReadPixels(0,0,960,540,0x80E1,0x1401,data.Scan0);
            bmp.UnlockBits(data);
            bmp.RotateFlip(RotateFlipType.RotateNoneFlipY);
            bmp.Save("frame"+frames+".png",ImageFormat.Png);
        }
        glReadPixels(0,0,960,540,0x80E1,0x1401,pixels);
        IntPtr output = GetDC(Handle);
        SetDIBitsToDevice(output,0,0,960,540,0,0,0,540,pixels,dib,0);
        ReleaseDC(Handle,output);
        frames++;
        if(frames%90==0) File.AppendAllText("preview.log",String.Format("{0:F2}s {1} frames {2} UDP\n",t,frames,receiver.Frames));
        if(test && t>=100) Close();
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Stop();
        if(receiver!=null) receiver.Dispose();
        wglMakeCurrent(IntPtr.Zero,IntPtr.Zero); wglDeleteContext(ctx);ReleaseDC(surface.Handle,dc);
        surface.Dispose();
        Marshal.FreeHGlobal(pixels);
        foreach(var p in parts) p.pinned.Free();
        base.OnFormClosed(e);
    }
    [STAThread] static int Main(string[] args)
    {
        Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
        SetProcessDPIAware();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        try {Application.Run(new Preview(Array.IndexOf(args,"--test")>=0));return 0;}
        catch(Exception e) {File.AppendAllText("preview.log",e.ToString());return 1;}
    }
}
