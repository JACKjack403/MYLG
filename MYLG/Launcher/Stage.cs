using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Windows.Controls.Primitives;
using Icon = System.Windows.Shapes.Path;

namespace OCLive
{
sealed partial class Program
{
    readonly Button[] tabs=new Button[4];
    readonly string[] stages={"极光湖畔","深蓝影棚","浅色影棚"};
    StageLoop loop;
    int stage;
    bool large, animate=true;
    string open="",state="";
    Button owner;
    string StagePath {get{return Path.ChangeExtension(settings,"stage143");}}
    StackPanel Rows {get{return Get<StackPanel>("Rows");}}
    Border Panel {get{return Get<Border>("Panel");}}
    Brush Paint(string key){return (Brush)win.FindResource(key);}
    const string ClosePath="M4,4 L16,16 M16,4 L4,16";
    const string Arrow="M2,8 L7,3 L12,8";
    const string Scene="M3,1 H17 Q20,1 20,4 V16 Q20,19 17,19 H3 Q0,19 0,16 V4 Q0,1 3,1 Z M1,15 L6,9 L10,13 L14,8 L20,14 M7,5 A1.5,1.5 0 1 0 7,8 A1.5,1.5 0 1 0 7,5";
    static Icon Glyph(string path,Brush brush,double size=18)
    {
        return new Icon {Data=Geometry.Parse(path),Stroke=brush,StrokeThickness=1.7,Width=size,Height=size,
            StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center};
    }
    static TextBlock Text(string value,double size,Brush color,bool bold=false)
    {
        return new TextBlock {Text=value,FontSize=size,Foreground=color,FontWeight=bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment=VerticalAlignment.Center};
    }
    static void Set(Button b, object content,string label)
    {
        b.Content=content;
        AutomationProperties.SetName(b,label);
    }
    static void Caption(Button b,string path,string label,Brush color,int size=15)
    {
        var row=new StackPanel {Orientation=Orientation.Horizontal};
        var glyph=Glyph(path,color,size+2);
        glyph.Margin=new Thickness(0,0,9,0);
        row.Children.Add(glyph);
        row.Children.Add(Text(label,size,color,true));
        Set(b,row,label);
    }
    void Field(string id,string path,string title,string value,bool fixedValue=false,string suffix="")
    {
        var row=new DockPanel();
        var icon=Glyph(path,Paint("Muted"),22);
        icon.Margin=new Thickness(0,0,14,0);
        row.Children.Add(icon);
        if (!fixedValue){
            var up=Glyph(Arrow,Paint("Muted"),12);
            DockPanel.SetDock(up,Dock.Right); row.Children.Add(up);
        }
        var stack=new StackPanel();
        stack.Children.Add(Text(title,14,Paint("Muted")));
        var selected=Text(value,suffix=="" ? 17 : 15,Brushes.White,true);
        selected.TextTrimming=TextTrimming.CharacterEllipsis;
        var line=new DockPanel { Margin=new Thickness(0,3,4,0),HorizontalAlignment=HorizontalAlignment.Left };
        if(suffix!=""){
            var units=Text(suffix,15,Brushes.White,true);
            DockPanel.SetDock(units,Dock.Right);
            line.Children.Add(units);
        }
        line.Children.Add(selected);
        stack.Children.Add(line);
        row.Children.Add(stack);
        Set(Button(id),row,title+"，"+value+suffix);
    }
    void Tab(int index,string path,string title,Action action)
    {
        var b=tabs[index]=new Button {Height=42,Padding=new Thickness(17,0,17,0),Margin=new Thickness(2,0,2,0),Tag=path,ToolTip=title};
        b.Click+=delegate {action();};
        Get<StackPanel>("Tabs").Children.Add(b);
    }
    void Highlight(int active)
    {
        for(int i=0;i<tabs.Length;i++){
            var tab=tabs[i];
            tab.Background=i==active ? new SolidColorBrush(Color.FromArgb(42,99,231,216)) : Brushes.Transparent;
            Caption(tab,(string)tab.Tag,(string)tab.ToolTip,i==active ? Paint("Mint") : Brushes.White);
        }
    }
    void WindowButton(string title,string path,Action click)
    {
        var b=new Button {Width=40,Height=40,ToolTip=title};
        Set(b,Glyph(path,Brushes.White,14),title);
        b.Click+=delegate{click();};
        Get<StackPanel>("WindowTools").Children.Add(b);
    }
    void Resize()
    {
        var area=SystemParameters.WorkArea;
        double scale=Math.Min((area.Width-24)/1120,(area.Height-24)/720);
        scale=large ? scale : Math.Min(1,scale);
        win.Width=1120*scale; win.Height=720*scale;
        if (win.IsVisible){win.Left=area.Left+(area.Width-win.Width)/2; win.Top=area.Top+(area.Height-win.Height)/2;}
    }
    void Fade(UIElement element,bool show)
    {
        element.IsHitTestVisible=show;
        element.Visibility=Visibility.Visible;
        if (!win.IsVisible || !SystemParameters.ClientAreaAnimation){
            element.Visibility=show ? Visibility.Visible : Visibility.Collapsed; return;
        }
        var a=new DoubleAnimation(show ? 0 : 1,show ? 1 : 0,TimeSpan.FromMilliseconds(160)) {
           EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}};
        if(!show) a.Completed+=delegate{if (!element.IsHitTestVisible) element.Visibility=Visibility.Collapsed;};
        element.BeginAnimation(UIElement.OpacityProperty,a);
    }
    void FocusStage(bool pure)
    {
        HidePanel();
        Preview(false);
        var chrome=Get<Grid>("Chrome");
        chrome.IsEnabled=!pure;
        Fade(chrome,!pure);
        Button("Restore").Visibility=pure ? Visibility.Visible : Visibility.Collapsed;
        (pure ? Button("Restore") : Button("FocusMode")).Focus();
    }
    void CameraState(string next)
    {
        if (state==next) return;
        state=next;
        ShowDevice();
    }
    void ShowDevice()
    {
        string name=camera==null ? "选择摄像头" : camera.Name;
        string caption=!CameraOn ? "已关闭" : releasing ? "正在关闭" :
            tracker==null ? "摄像头面捕" : state;
        Field("Device","M3,3 H12 Q15,3 15,6 V16 Q15,19 12,19 H3 Q0,19 0,16 V6 Q0,3 3,3 M15,9 L22,5 V17 L15,13",
            caption,name,tracker!=null,"  · "+rates[index]+" Hz");
        Button("Device").ToolTip=tracker!=null ? "先关闭面捕再切换摄像头或频率" :
            (camera==null ? "选择摄像头" : camera.Label)+" · 选择设备和面捕频率";
        ToolTipService.SetShowOnDisabled(Button("Device"),true);
    }

    void RefreshStage()
    {
        bool running=player!=null;
        var start=Button("Start");
        start.Background=running ? Brushes.LightSalmon : Paint("Mint");
        var play=new Icon {Data=Geometry.Parse(running ? "M0,0 H14 V14 H0 Z" : "M0,0 L14,8 L0,16 Z"),
            Fill=Paint("Ink"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,11,0)};
        var row=new StackPanel {Orientation=Orientation.Horizontal};
        string label=stopping ? "正在停止…" : running ? "停止角色" : CameraOn ? "启动角色和面捕" : "仅启动角色";
        row.Children.Add(play);row.Children.Add(Text(label,18,Paint("Ink"),true)); Set(start,row,label);
        Field("Mode","M0,6 L11,0 L22,6 L11,12 Z M0,11 L11,17 L22,11 M0,16 L11,22 L22,16","性能模式",
            Mode.Label.Replace("模式","")+" · "+(Extreme ? "400×384" : Mode.Height+"p"),running);
        bool fixedRate=Mode.OutputRates.Length==1;
        Field("OutputRate","M3,1 H19 Q22,1 22,4 V14 Q22,17 19,17 H3 Q0,17 0,14 V4 Q0,1 3,1 Z M11,17 V21 M6,21 H16",
            "输出帧率",outputs[index]+" FPS",running || fixedRate);
        ShowDevice();
        Button("Mode").IsEnabled=tabs[1].IsEnabled=!running;
        Button("OutputRate").IsEnabled=!running && !fixedRate;
        Button("OutputRate").ToolTip=fixedRate ? "精致模式固定 60 FPS" : running ? "请先停止角色" : "切换角色输出帧率";
        ToolTipService.SetShowOnDisabled(Button("OutputRate"),true);
        Get<Image>("Hero").Height=Extreme ? 850 : 710;
        Get<Image>("Hero").Margin=new Thickness(0,0,0,Extreme ? -144 : -18);
    }
    void SyncAnimation()
    {
        // The character is user-controlled content. Windows still controls chrome transitions.
        loop.SetActive(animate && win.IsActive && win.IsVisible && !previewOpen && !calOpen,
            win.WindowState==WindowState.Minimized);
    }
    void ApplyBackdrop()
    {
        var scene=Get<Image>("Scene");
        if(stage==0 && scene.Source==null)scene.Source=StageLoop.Load("aurora");
        if(stage!=0)scene.Source=null;
        var ground=Get<System.Windows.Shapes.Rectangle>("Ground");
        if(stage>0)ground.Fill=new LinearGradientBrush(stage==1 ? Color.FromRgb(20,44,70) : Color.FromRgb(136,164,188),
            stage==1 ? Color.FromRgb(47,93,125) : Color.FromRgb(218,234,242),90);
        Caption(Button("Backdrop"),Scene,stages[stage],Brushes.White,14);
    }
    void SaveStage()
    {
        if(review)return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(settings));
            File.WriteAllText(StagePath,stage+","+(animate ? "1" : "0"));
        }catch(IOException){Status("舞台设置仅本次有效",true);}
        catch(UnauthorizedAccessException){Status("舞台设置仅本次有效",true);}
    }

    void HidePanel()
    {
        if(open=="") return;
        if(calOpen) ShowCalibration(false);
        open="";
        Panel.Visibility=Visibility.Collapsed;
        Button("FocusMode").Visibility=Visibility.Visible;
        Button("Backdrop").Visibility=Visibility.Visible;
        Rows.Children.Clear();
        Highlight(0);
        if(owner!=null) owner.Focus();
    }
    void Option(string label,string detail,bool selected,Action select,bool available=true)
    {
        var button=new Button {IsEnabled=available,HorizontalContentAlignment=HorizontalAlignment.Stretch,Background=selected ? Paint("Tile") : Brushes.Transparent,
            Margin=new Thickness(0,2,0,2),Padding=new Thickness(12,10,12,10)};
        var row=new DockPanel();
        if(selected){
            var mark=Glyph("M0,7 L5,12 L16,0",Paint("Mint"),16);
            DockPanel.SetDock(mark,Dock.Right); row.Children.Add(mark);
        }
        var text=new StackPanel();
        var name=Text(label,16,selected ? Paint("Mint") : Brushes.White,true);
        name.TextTrimming=TextTrimming.CharacterEllipsis;
        button.ToolTip=label;
        text.Children.Add(name);
        if(detail!=""){
            var sub=Text(detail,13,Paint("Muted"));
            sub.Margin=new Thickness(0,3,0,0);
            text.Children.Add(sub);
        }
        row.Children.Add(text);
        Set(button,row,label+" "+detail+(selected?"，已选":""));
        button.Click+=delegate {HidePanel();select();};
        Rows.Children.Add(button);
    }
    void Note(string content)
    {
        var note=Text(content,14,Paint("Muted"));
        note.TextWrapping=TextWrapping.Wrap;
        note.LineHeight=22;
        note.Margin=new Thickness(8,6,8,10);
        Rows.Children.Add(note);
    }
    Button ActionButton(string label,Action action)
    {
        var button=new Button {Content=label,Height=43,Background=Paint("Mint"),Foreground=Paint("Ink"),FontWeight=FontWeights.Bold,Margin=new Thickness(3,9,3,3)};
        button.Click+=delegate{action();};
        Rows.Children.Add(button);
        return button;
    }

    void SelectMode(int n)
    {
        if(player!=null) return;
        index=n;
        UpdateSettings();
        Save();
    }
    void ObsPanel()
    {
        Highlight(3);
        if (Extreme) Note("极限模式 · 400 × 384 固定特写");
        else foreach(GreenSize size in Enum.GetValues(typeof(GreenSize))){
            string name=size==GreenSize.Tight ? "贴边绿幕" : size==GreenSize.Narrow ? "窄绿幕" : "标准绿幕";
            Option(name,GreenWidth(size)+" × "+Mode.Height,green==size,
                delegate {
                    if(player==null){
                        green=size;
                        Save();
                        UpdateSettings();
                        Menu("Obs",tabs[3]);
                    }
                },player==null);
        }
        if(player!=null && !Extreme)Note("停止角色后可更换绿幕尺寸。");
        Note("场景集合   "+CollectionName+"\n"+(UseTight ? "保留角色细节，左右裁切设为 0。" : "保留 OBS 中已有的场景和设置。"));
        ActionButton("导入 OBS 场景集合",ShowObs).Name="ImportObs";
    }

    void DevicePanel()
    {
        ScanCameras();
        ShowDevice();
        if(cameras.Count==0)Note("未找到摄像头，请连接后刷新。");
        foreach(var device in cameras){
            string label=device.Label;
            if(cameras.Count(c=>c.Name==device.Name)>1) label+=" · "+(device.Index+1);
            Option(label,"",camera==device,delegate{
                selectedKey=device.Key;
                ScanCameras();
                Save();
                UpdateSettings();
            });
        }
        var refresh=new Button {Content="刷新设备列表",Height=36,Background=Paint("Tile"),Margin=new Thickness(0,4,0,6)};
        refresh.Click+=delegate {HidePanel(); Menu("Device",Button("Device"));};
        Rows.Children.Add(refresh);
        Note("面捕频率");
        var bar=new UniformGrid {Rows=1,Columns=Mode.CaptureRates.Length};
        foreach(int rate in Mode.CaptureRates.OrderBy(v=>v)){
            bool selected=rates[index]==rate;
            var item=new Button {Content=rate+" Hz",Height=38,FontSize=14,Margin=new Thickness(2,0,2,0),
                Background=Paint(selected ? "Mint" : "Tile"),Foreground=selected ? Paint("Ink") : Brushes.White};
            item.Click+=delegate{rates[index]=rate;HidePanel();UpdateSettings();Save();};
            bar.Children.Add(item);
        }
        Rows.Children.Add(bar);
    }
    void MotionPanel()
    {
        Highlight(1);
        Note("运行时生效，修改会自动保存。");
        foreach(int id in new[]{3,5,4,6,7,8,0,9,10,11,1,2}){
            var item=new CheckBox {Content=motionNames[id],IsChecked=motionOn[id],Height=32};
            item.Click+=delegate {
                motionOn[id]=item.IsChecked==true;
                if(review)return;
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(settings));
                    File.WriteAllLines(MotionPath,motionFlags.Where((flag,k)=>!motionOn[k]));
                }
                catch(IOException){Status("动作设置仅本次有效",true);}
                catch(UnauthorizedAccessException){Status("动作设置仅本次有效",true);}
            };
            Rows.Children.Add(item);
        }
    }
    void Menu(string id,Button anchor)
    {
        bool same=open==id;
        HidePanel();
        if(same)return;
        owner=anchor;open=id;
        bool top=id=="Motion" || id=="Cal" || id=="Obs";
        double left=id=="OutputRate"?244:top || id=="Device"?770:28;
        if(id=="Motion" || id=="Device" || id=="Cal") Button("FocusMode").Visibility=Visibility.Hidden;
        if(id=="Mode" || id=="OutputRate") Button("Backdrop").Visibility=Visibility.Hidden;
        Panel.Width=top || id=="Device" ? 322 : 292;
        Panel.VerticalAlignment=top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Panel.HorizontalAlignment=HorizontalAlignment.Left;
        Panel.Margin=new Thickness(left,top ? 78 : 0,0,top ? 0 : id=="Backdrop" ? 186 : 130);
        var title=Get<TextBlock>("Caption");
        if(id=="Mode"){
            title.Text="性能模式";
            for(int i=0;i<PerformanceMode.All.Length;i++){
                int choice=i;
                var p=PerformanceMode.All[i];
                Option(p.Label,p.Use+"   ·   "+(p==PerformanceMode.Extreme?"400 × 384":p.Height+"p")+"   ·   "+outputs[i]+" FPS",
                    i==index,delegate{SelectMode(choice);});
            }
        }else if(id=="OutputRate"){
            title.Text="输出帧率";
            foreach(int n in Mode.OutputRates)Option(n+" FPS","",n==outputs[index],delegate{outputs[index]=n;UpdateSettings();Save();});
        }else if(id=="Device"){
            title.Text="摄像头面捕";DevicePanel();
        }else if(id=="Backdrop"){
            title.Text="预览背景";
            for(int i=0;i<stages.Length;i++){
                int choice=i;
                Option(stages[i],"",stage==i,delegate{stage=choice;ApplyBackdrop();SaveStage();});
            }
            var toggle=new CheckBox {Content="待机动画",Height=40,IsChecked=animate,ToolTip="仅在启动器处于前台时循环眨眼和呼吸"};
            toggle.Click+=delegate{animate=toggle.IsChecked==true;SyncAnimation();SaveStage();};
            Rows.Children.Add(toggle);
            Note("仅影响启动器，切到后台自动暂停。");
        }else if(id=="Motion"){
            title.Text="动作设置";MotionPanel();
        }else if(id=="Cal"){
            Highlight(2);title.Text="表情校准";ShowCalibration(true);
        }else if(id=="Obs"){
            title.Text="OBS 输出";ObsPanel();
        }
        Fade(Panel,true);
        Button("Dismiss").Focus();
    }

    void InitStage()
    {
        if(!review && File.Exists(StagePath)){
            try{
                var values=File.ReadAllText(StagePath).Split(',');
                int n;
                if(values.Length==2 && int.TryParse(values[0],out n) && n>=0 && n<stages.Length){
                    stage=n; animate=values[1]!="0";
                }
            }catch(IOException){}
            catch(UnauthorizedAccessException){}
        }
        loop=new StageLoop(Get<Image>("Hero"));
        ApplyBackdrop();
        Tab(0,"M1,6 V2 H6 M14,2 H19 V6 M1,14 V18 H6 M14,18 H19 V14 M10,5 A3,3 0 1 0 10,11 A3,3 0 1 0 10,5 M5,16 C5,11 15,11 15,16","角色舞台",HidePanel);
        Tab(1,"M0,10 H5 L8,2 L13,18 L16,10 H21","动作设置",delegate{Menu("Motion",tabs[1]);});
        Tab(2,"M10,0 A10,10 0 1 0 10,20 A10,10 0 1 0 10,0 M6,7 V9 M14,7 V9 M6,12 Q10,17 14,12","表情校准",delegate{Menu("Cal",tabs[2]);});
        Tab(3,"M10,2 H2 V18 H18 V11 M8,12 L20,0 M12,0 H20 V8","OBS 输出",delegate{Menu("Obs",tabs[3]);});
        Highlight(0);
        WindowButton("最小化","M0,8 H14",delegate{win.WindowState=WindowState.Minimized;});
        WindowButton("调整窗口大小","M0,0 H14 V14 H0 Z",delegate{large=!large;Resize();});
        WindowButton("关闭启动器",ClosePath,win.Close);
        Set(Button("Dismiss"),Glyph(ClosePath,Brushes.White,14),"关闭面板");
        Button("Dismiss").Click+=delegate{HidePanel();};
        Caption(Button("FocusMode"),"M0,7 V0 H7 M13,0 H20 V7 M20,13 V20 H13 M7,20 H0 V13","纯净预览",Brushes.White,14);
        Button("FocusMode").Click+=delegate{FocusStage(true);};
        Button("Restore").Click+=delegate{FocusStage(false);};
        foreach(string id in new[]{"Backdrop","Mode","OutputRate","Device"})
            Button(id).Click+=delegate{Menu(id,Button(id));};
        ToolTipService.SetShowOnDisabled(tabs[1],true);
        win.RegisterName("Calibrate",tabs[2]);
        win.RegisterName("Obs",tabs[3]);
        win.Activated+=delegate{SyncAnimation();};
        win.Deactivated+=delegate{SyncAnimation();};
        win.IsVisibleChanged+=delegate{SyncAnimation();};
        win.Closed+=delegate{loop.SetActive(false,true);};
        win.PreviewKeyDown+=(sender,e)=>{
            if(e.Key==Key.Escape){
                if(Button("Restore").Visibility==Visibility.Visible) FocusStage(false);
                else if(previewOpen) Preview(false);
                else HidePanel();
                e.Handled=true;
            }
        };
        win.MouseLeftButtonDown+=(sender,e)=>{
            if(Panel.IsMouseOver || Get<Border>("Viewfinder").IsMouseOver)return;
            if(open!="")HidePanel();
            else if(e.ButtonState==MouseButtonState.Pressed)win.DragMove();
        };
        if(camera==null && !review)Get<CheckBox>("Camera").IsChecked=false;
        if(!review)Resize();
    }
}
}
