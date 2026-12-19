using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OCLive
{
    // Offline frames ordered by pose. Each edge is a delta usable in either
    // direction, including the join between breathing (0) and blinking (11).
    sealed class StageFrames
    {
        internal static readonly int[] Order={10,9,8,7,6,5,4,3,2,1,0,11,12,13,14};
        internal const int Still=5;
        readonly int[][] patches=new int[Order.Length][];
        readonly byte[] buffer=new byte[32768];
        readonly int[] pixels;
        readonly WriteableBitmap image;
        int current=Array.IndexOf(Order,Still);

        static BinaryReader Open(int edge)
        {
            var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("stage"+edge);
            if(stream==null)throw new InvalidDataException("缺少待机帧 "+edge);
            return new BinaryReader(new DeflateStream(stream,CompressionMode.Decompress));
        }

        int[] ReadPixels(BinaryReader reader,int count)
        {
            var result=new int[count];
            int bytes=Buffer.ByteLength(result);
            for(int offset=0;offset<bytes;){
                int n=reader.Read(buffer,0,Math.Min(buffer.Length,bytes-offset));
                if(n==0)throw new EndOfStreamException();
                Buffer.BlockCopy(buffer,0,result,offset,n);
                offset+=n;
            }
            return result;
        }

        public StageFrames()
        {
            using(var reader=Open(0)){
                int width=reader.ReadInt32(),height=reader.ReadInt32();
                pixels=ReadPixels(reader,width*height);
                image=new WriteableBitmap(width,height,96,96,PixelFormats.Pbgra32,null);
                Update();
            }
        }

        int[] Patch(int edge)
        {
            if(patches[edge]==null){
                using(var reader=Open(edge))patches[edge]=ReadPixels(reader,reader.ReadInt32());
            }
            return patches[edge];
        }

        public void WarmBlink()
        {
            for(int i=Array.IndexOf(Order,11);i<Order.Length;i++)Patch(i);
        }

        void Update()
        {
            image.WritePixels(new Int32Rect(0,0,image.PixelWidth,image.PixelHeight),
                pixels,image.PixelWidth*4,0);
        }

        public BitmapSource Show(int frame)
        {
            int target=Array.IndexOf(Order,frame);
            if(target<0)throw new ArgumentOutOfRangeException("frame");
            if(target==current)return image;
            int step=target>current ? 1 : -1;
            while(current!=target){
                int next=current+step;
                var patch=Patch(Math.Max(next,current));
                for(int i=0;i<patch.Length;){
                    int start=patch[i++],length=patch[i++];
                    // Add or subtract whole 32-bit Pbgra pixels modulo 2^32.
                    unchecked {
                        for(int j=0;j<length;j++)pixels[start+j]+=step*patch[i++];
                    }
                }
                current=next;
            }
            Update();
            return image;
        }
    }
}
