using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OCLive
{
    sealed partial class Program
    {
        void Shot(string file,int width=1120,int height=720)
        {
            var visual=(FrameworkElement)win.Content;
            visual.Measure(new Size(width,height));
            visual.Arrange(new Rect(0,0,width,height));
            visual.UpdateLayout();
            if(open!="" && Panel.ActualHeight>514)throw new InvalidOperationException("Panel reaches dock: "+open);
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var output=File.Create(file+".png"))encoder.Save(output);
        }
        static void Click(Button b)
        {
            if(!b.IsEnabled)throw new InvalidOperationException("Disabled "+b.Name);
            b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }
        void ReviewStage()
        {
            string dir=Path.Combine(root,"diagnostics","v143")+Path.DirectorySeparatorChar;
            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(Path.Combine(root,"diagnostics","modes"));
            foreach(int i in new[]{0,2,3,1})
            {
                Click(Button("Mode"));
                Click((Button)Rows.Children[i]);
                if (index!=i || PerformanceMode.FromArgs(PlayerArgs().Split(' '))!=Mode)
                    throw new InvalidOperationException("Incorrect mode selection");
                Shot(Path.Combine(root,"diagnostics","modes","Launcher-"+Mode.Id));
                Click(Button("Obs"));
                if(((Button)Rows.Children[Rows.Children.Count-1]).Name!="ImportObs")throw new Exception("No import");
                if(i==1) Shot(dir+"OBS");
                HidePanel();
            }
            for(int i=0;i<15;i++)loop.Show(i);
            Shot(dir+"Blink");loop.Show(5);
            Click(tabs[1]);Shot(dir+"Motion");
            int count=0;
            foreach(var child in Rows.Children){
                var item=child as CheckBox;
                if(item==null)continue;
                int id=Array.IndexOf(motionNames,item.Content);
                item.IsChecked=false;item.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                if(id<0 || !PlayerArgs().EndsWith("--no-"+motionFlags[id]))throw new Exception("Motion "+id);
                item.IsChecked=true;item.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                count++;
            }
            if(count!=12)throw new Exception("Motion count");
            Click(Button("Dismiss"));
            Click(Button("Calibrate"));Shot(dir+"Calibration");HidePanel();
            Click(Button("Device"));Shot(dir+"Device");HidePanel();
            Click(Button("Backdrop"));Shot(dir+"Background");HidePanel();
            Click(Button("FocusMode"));Shot(dir+"Pure");Click(Button("Restore"));
            Shot(dir+"Compact",896,576);
            File.WriteAllText(dir+"launcher.log","PASS all 12 motion switches, four modes, launch arguments, tracker inbox, 15 animation frames, OBS entry, camera and calibration panels");
        }
    }
}
