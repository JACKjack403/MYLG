using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OCLive
{
    // Run by the launcher build only. Match the original WPF decoder, then pack
    // the premultiplied pixels at exactly the resolution displayed by StageLoop.
    static class PackStage
    {
        static int width,height;

        static int[] Decode(int frame)
        {
            var png=new BitmapImage();
            using(var stream=File.OpenRead("Launcher/Stage/Stage-"+frame+".png")){
                png.BeginInit();
                png.CacheOption=BitmapCacheOption.OnLoad;
                png.DecodePixelHeight=800;
                png.StreamSource=stream;
                png.EndInit();
            }
            var image=new FormatConvertedBitmap(png,PixelFormats.Pbgra32,null,0);
            if(width!=0 && (width!=image.PixelWidth || height!=image.PixelHeight))
                throw new InvalidDataException("Inconsistent stage dimensions at frame "+frame);
            width=image.PixelWidth;
            height=image.PixelHeight;
            var pixels=new int[width*height];
            image.CopyPixels(pixels,width*4,0);
            return pixels;
        }

        static int[] Patch(int[] previous,int[] next)
        {
            var runs=new List<int>();
            for(int i=0;i<next.Length;){
                if(previous[i]==next[i]){i++;continue;}
                int start=i;
                runs.Add(start);
                int lengthIndex=runs.Count;
                runs.Add(0);
                // Split only after three unchanged pixels. A new run header
                // costs two words, so shorter gaps are cheaper to copy.
                while(i<next.Length){
                    if(i+2<next.Length && previous[i]==next[i] &&
                        previous[i+1]==next[i+1] && previous[i+2]==next[i+2])break;
                    runs.Add(unchecked(next[i]-previous[i]));
                    i++;
                }
                runs[lengthIndex]=i-start;
            }
            return runs.ToArray();
        }

        static void Save(string dir,int edge,int[] values)
        {
            using(var file=File.Create(Path.Combine(dir,"stage"+edge+".bin")))
            using(var stream=new DeflateStream(file,CompressionMode.Compress))
            using(var writer=new BinaryWriter(stream)){
                if(edge==0){writer.Write(width);writer.Write(height);}
                else writer.Write(values.Length);
                var bytes=new byte[Buffer.ByteLength(values)];
                Buffer.BlockCopy(values,0,bytes,0,bytes.Length);
                writer.Write(bytes);
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            int[] previous=null;
            for(int i=0;i<StageFrames.Order.Length;i++){
                int frame=StageFrames.Order[i];
                var next=Decode(frame);
                if(frame==StageFrames.Still)Save(args[0],0,next);
                if(i>0)Save(args[0],i,Patch(previous,next));
                previous=next;
            }
        }
    }
}
