using System;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using P=System.Windows.Point;
using D=System.Drawing.Point;

namespace JumpLine
{
    internal sealed partial class MapScan
    {
        internal static void CheckRidgeTable()
        {
            for(int a=-255;a<=255;a++)
            for(int b=-255;b<=255;b++)
            {
                int expected=a*b<=0 ? 0 : (a>0 ? Math.Min(a,b) : Math.Max(a,b));
                if(ridgeStrength[((a+255)<<9)+b+255]!=Math.Max(-36,Math.Min(36,expected)))
                    throw new InvalidOperationException("grid response mismatch");
            }
            Console.WriteLine("Grid responses OK: all 261121 neighbour pairs");
        }
    }
    internal sealed partial class MapWatch
    {
        internal static void CheckBuffers()
        {
            var area=System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            int active=1;
            using(var pair=new CapturePair(area.X,area.Y,320,()=>System.Threading.Volatile.Read(ref active)!=0))
            {
                var a=pair.Next(MovingHz);
                var b=pair.Next(MovingHz);
                var c=pair.Next(QuietHz);
                if(a==null || b==null || a==b || a!=c) throw new InvalidOperationException("capture buffer rotation");
                System.Threading.Volatile.Write(ref active,0);
                if(pair.Next(QuietHz)!=null) throw new InvalidOperationException("stale capture after stop");
            }
            Console.WriteLine("Desktop capture buffers OK: rotation and cancellation");
        }
    }
    internal static class Checks
    {
        static int checkedCount;
        static void Assert(bool ok,string what)
        {
            ++checkedCount;
            if (!ok) throw new InvalidOperationException(what);
        }
        static bool Near(double a,double b) { return Math.Abs(a-b)<.000001; }
        static void MathTests()
        {
            Flight m = new Flight();
            m.Take(Hotkey.Landing,new P(0,0));
            Assert(m.Error!=null && !m.Target.HasValue,"reject uncalibrated flight");
            m.Use(new ScanResult{Kilometre=100,Start=new P(300,150),End=new P(400,150),DirectionKnown=true});
            m.Take(Hotkey.Landing,new P(300,150));
            Assert(m.Answer.Jump==new P(220,150),"first along direction / extends before A");
            m.Take(Hotkey.Landing,new P(300,230));
            Assert(m.Answer.Tangent && m.Answer.Jump==new P(300,150),"tangent");
            m.Take(Hotkey.Landing,new P(300,254));
            Assert(m.Answer.ReachesCircle && Near(m.Answer.MinMeters,1040) &&
                m.Answer.JumpText=="1200 m" && m.Answer.Jump.X<300,"1040 m forward entry");
            m.Take(Hotkey.Landing,new P(300,270));
            Assert(m.Answer.Tangent && m.Answer.JumpText=="1200 m" && m.Answer.Jump==new P(300,150),"1200 tangent");
            m.Take(Hotkey.Landing,new P(300,270.01));
            Assert(!m.Answer.ReachesCircle && m.Answer.JumpText=="> 1200 m" && m.Answer.Jump==m.Answer.Closest,"beyond 1200");
            m.Take(Hotkey.Landing,new P(300,230.01));
            Assert(m.Answer.Radius==1200 && m.Answer.Meters(m.Answer.MinMeters)=="> 800 m","above 800 rounding");
            m.Use(new ScanResult{Kilometre=100,Start=new P(70,50),End=new P(70,200),DirectionKnown=true});
            m.Take(Hotkey.Landing,new P(118,200));
            Assert(m.Answer.Jump==new P(70,136) && Near(m.Answer.MinMeters,480),"vertical");
            m.Take(Hotkey.Clear,new P());
            Assert(m.Calibrated && !m.Target.HasValue && !m.A.HasValue && m.Answer==null,"round reset");
            var originalScan=new ScanResult{Position=new Placement{Map=RoomMap.All[0],Side=1080},Offset=new Vector(420,0),
                Start=new P(750,320),End=new P(900,620),DirectionKnown=true};
            m.Use(originalScan); m.Take(7,new P(870,600));
            P target=m.Target.Value, jump=m.Answer.Jump;
            m.Rescan(new ScanResult());
            Assert(m.Reacquiring && m.Target==target && m.Answer==null,"failed recognition does not erase data");
            m.Rescan(new ScanResult{Position=new Placement{Map=RoomMap.All[0],Side=17280,X=-6760,Y=-9000},Offset=originalScan.Offset});
            Assert((m.Target.Value-new P(860,600)).Length<.001 && m.Answer!=null,"16x without line");
            m.Rescan(originalScan);
            Assert((m.Target.Value-target).Length<.001 && (m.Answer.Jump-jump).Length<.001,"same route keeps jump");
            m.Rescan(new ScanResult{Position=originalScan.Position,Start=new P(600,100),End=new P(1100,110),DirectionKnown=true});
            Assert(!m.Target.HasValue && m.A.Value.X==600,"different route resets");
            m.Take(7,target);
            m.Rescan(new ScanResult{Position=new Placement{Map=RoomMap.All[1],Side=1080}});
            Assert(!m.Target.HasValue && !m.A.HasValue,"different map resets");
            var karakin=Array.Find(RoomMap.All,map=>map.Id=="karakin");
            Assert(karakin!=null && karakin.Cells==2 && karakin.Rooms.Count==0,"Karakin profile");
            m.Use(new ScanResult{Position=new Placement{Map=karakin,Side=1080},
                Start=new P(0,150),End=new P(1000,150),DirectionKnown=true});
            m.Take(7,new P(550,150));
            Assert(m.Answer.Jump==new P(226,150) && m.Answer.JumpText=="600 m","600 first");
            m.Use(new ScanResult{Position=new Placement{Map=karakin,Side=1080},
                Start=new P(1000,150),End=new P(0,150),DirectionKnown=true});
            m.Take(7,new P(550,150));
            Assert(m.Answer.Jump==new P(874,150),"600 reverse");
            m.Take(7,new P(550,474));
            Assert(m.Answer.Tangent && m.Answer.ReachesCircle,"600 tangent");
            m.Take(7,new P(550,474.1));
            Assert(!m.Answer.ReachesCircle && m.Answer.JumpText=="> 600 m","600 rounding");
            m.Take(7,new P(550,528));
            Assert(!m.Answer.ReachesCircle && m.Answer.JumpText=="700 m" &&
                   m.Answer.Jump==m.Answer.Closest,"700 m uses nearest on Karakin");
            m.Rescan(originalScan);
            Assert(m.BaseRadius==800 && !m.Target.HasValue,"leaving Karakin resets radius");
            RadiusTests();
            MeasureTests();
            Random rnd = new Random(27);
            for (int i=0;i<10000;i++)
            {
                double k=.015+rnd.NextDouble()*1.2;
                double theta=rnd.NextDouble()*Math.PI*2;
                Vector axis=new Vector(Math.Cos(theta),Math.Sin(theta));
                P start=new P(rnd.Next(4000),rnd.Next(2000));
                P end=start+axis*(20+rnd.Next(2000));
                P mid=start+axis*(rnd.Next(4000)-2000);
                double offset=rnd.NextDouble()*3000-1500;
                P t=mid+new Vector(-axis.Y,axis.X)*(k*offset);
                Result r=Result.Compute(start,end,t,k);
                Assert((r.Closest-mid).Length<1e-7 && Near(r.MinMeters,Math.Abs(offset)),"perpendicular");
                int expected=Math.Abs(offset)<=800 ? 800 : 1200;
                Assert(r.Radius==expected && r.ReachesCircle==(Math.Abs(offset)<=1200),"intersection");
                Assert(Near((r.Jump-t).Length/k,Math.Max(expected,Math.Abs(offset))),"radius");
                Assert(Vector.Multiply(r.Jump-mid,axis)<1e-7,"entry");
                Assert(Math.Abs(Vector.CrossProduct(r.Jump-start,axis))<1e-7,"on route");
            }
            Console.WriteLine("Geometry OK: "+checkedCount+" checks");
        }
        static void RadiusTests()
        {
            var model=new Flight();
            int cases=0;
            foreach(var map in RoomMap.All)
            {
                var home=new Placement{Map=map,Side=1080};
                model.Use(new ScanResult{Position=home,Start=new P(200,150),End=new P(880,150),DirectionKnown=true});
                bool karakin=map.Id=="karakin";
                foreach(double distance in new[]{600,700,800,800.1,960,1199.9,1200,1200.1,1350,750})
                {
                    var point=new P(540,150+distance*model.Scale);
                    model.Take(Hotkey.Landing,point);
                    int radius=karakin ? 600 : distance<=800 ? 800 : 1200;
                    foreach(double zoom in new[]{1.0,2.102,4,8,16,1})
                    {
                        double side=1080*zoom;
                        Assert(model.Follow(new Placement{Map=map,Side=side,X=540-side*.5,Y=400-side*.4}),"zoom");
                        Result r=model.Answer;
                        Assert(r.Radius==radius && Near(r.RadiusPixels,radius*model.Scale),"projected circle");
                        Assert(r.ReachesCircle==(distance<=radius) && Near(r.MinMeters,distance),"threshold");
                        Assert(Near((r.Jump-model.Target.Value).Length/model.Scale,Math.Max(distance,radius)),"physical jump");
                        if(distance==960 && !karakin)
                        {
                            Assert(Near((r.Closest.X-r.Jump.X)/model.Scale,720),"first 1200 m entry");
                            var reversed=new Flight();
                            reversed.Use(new ScanResult{Position=home,Start=new P(880,150),End=new P(200,150),DirectionKnown=true});
                            reversed.Take(Hotkey.Landing,point);
                            Assert(Near((reversed.Answer.Jump.X-reversed.Answer.Closest.X)/reversed.Scale,720),"reverse 1200 m entry");
                        }
                        cases++;
                    }
                    model.Follow(home);
                }
            }
            Console.WriteLine("Jump radius OK: {0} cases, 800 then 1200, Karakin only 600, reverse and zoom",cases);
        }
        static void MeasureTests()
        {
            var m=new Flight();
            m.Use(new ScanResult{Kilometre=135});
            m.Take(3,new P(100,100));
            Assert(m.MeasureCount==0 && m.Error!=null,"no screen-only points");
            int cases=0;
            foreach(var map in RoomMap.All)
            foreach(double z in new[]{1.0,2.102,4.0,8.0,16.0})
            {
                var origin=new Vector(420,0);
                double side=1080*z;
                var pos=new Placement{Map=map,Side=side,X=540-side*.5,Y=540-side*.5};
                m.Use(new ScanResult{Position=pos,Offset=origin});
                double meter=side/(map.Cells*1000.0);
                P a=new P(960-15*meter,540-20*meter);
                P mid=a+new Vector(30*meter,0), end=mid+new Vector(0,40*meter);
                m.Take(3,a); m.Take(3,a);
                Assert(m.MeasureCount==1 && m.Error!=null,"duplicate");
                m.Take(3,end);
                Assert(Near(m.DirectMeters,50) && Near(m.PathMeters,50),"two points");
                m.Take(13,new P()); m.Take(3,mid); m.Take(3,end);
                Assert(Near(m.DirectMeters,50) && Near(m.PathMeters,70),"30+40 right angle");
                m.Take(10,new P());
                Assert(m.MeasureCount==3,"flight clear independent");
                m.Rescan(new ScanResult());
                m.Take(3,end);
                Assert(m.Reacquiring && m.MeasureCount==3,"block while lost");
                m.Rescan(new ScanResult{Position=pos,Offset=origin});
                Assert(!m.Reacquiring && (m.MeasurePoint(2)-end).Length<.001,"rescan measure only");
                m.Take(2,new P());
                Assert(m.MeasureCount==0 && m.Calibrated,"independent clear");
                cases++;
            }
            var home=new Placement{Map=RoomMap.All[0],Side=1080};
            m.Use(new ScanResult{Position=home,Offset=new Vector(420,0)});
            m.Take(3,new P(30,10));
            Assert(m.MeasureCount==0 && m.Error!=null,"off map");
            m.Take(3,new P(960,540));
            m.Follow(new Placement{Map=home.Map,Side=2160,X=-400,Y=-510});
            m.Take(3,new P(1181,570));
            Assert(Near(m.DirectMeters,300),"pan and zoom between clicks");
            m.Follow(home); m.Take(3,new P(1000.5,594));
            Assert(Near(m.DirectMeters,500) && Near(m.PathMeters,700),"cross zoom path");
            m.Rescan(new ScanResult{Position=new Placement{Map=RoomMap.All[1],Side=1080}});
            Assert(m.MeasureCount==0,"different map clears measurement");
            Console.WriteLine("Ruler OK: {0} map/zoom cases, 30+40 vs 50 m, cross-zoom 300+400 vs 500 m",cases);
        }
        static void Save(FrameworkElement element,string file)
        {
            element.UpdateLayout();
            RenderTargetBitmap bmp=new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),(int)Math.Ceiling(element.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render(element);
            PngBitmapEncoder encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (FileStream f=File.Create(file+".png")) encoder.Save(f);
        }
        static void Render(FrameworkElement e,int w,int h,string file)
        {
            e.Measure(new Size(w,h)); e.Arrange(new Rect(0,0,w,h)); Save(e,file);
        }
        static void Preview(MainPanel app)
        {
            FrameworkElement ui = (FrameworkElement)app.Home.Content;
            app.Home.Content=null;
            Border frame=new Border { Background=app.Home.Background,Resources=app.Home.Resources,Child=ui };
            System.Windows.Documents.TextElement.SetForeground(frame,app.Home.Foreground);
            System.Windows.Documents.TextElement.SetFontFamily(frame,app.Home.FontFamily);
            System.Windows.Documents.TextElement.SetFontSize(frame,14);
            Assert(app.Get<TextBlock>("Key5").Text=="F5" && app.Get<TextBlock>("Key6").Text=="F1" &&
                app.Get<TextBlock>("Key7").Text=="F2" && app.Get<TextBlock>("Key2").Text=="F4","new shortcuts");
            Render(frame,424,419,"home");
            Assert(app.Home.FindName("TrialOpen")==null && app.Home.FindName("TrialPage")==null &&
                typeof(MainPanel).Assembly.GetType("JumpLine.Trial")==null,"ordinary mode only");
            Assert(app.Home.FindName("Key8")==null && app.Home.FindName("Key18")==null &&
                app.Home.FindName("Reverse")==null,"manual route controls removed");
            Click(app,"EditKeys");
            Render(frame,424,419,"bindings");
            Click(app,"CancelEdit");
            app.Get<Button>("More").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(app.Get<Grid>("Details").Visibility==Visibility.Visible,"more");
            Render(frame,424,419,"more");
            app.Get<Button>("Try").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(frame,424,419,"practice");
            app.Get<Button>("EndDemo").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            app.Get<RadioButton>("Control").IsChecked=true;
            app.Get<Button>("Back").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(app.Get<TextBlock>("Key7").Text=="Ctrl+F2" && app.Get<TextBlock>("Key19").Text=="Ctrl+Shift+F9","Ctrl labels");
            Render(frame,424,419,"alternate");
            frame.Child=null;
            app.Home.Content=ui;
        }
        private static void Click(MainPanel app,string name)
        {
            app.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void KeyTests()
        {
            string file=Path.Combine(Path.GetTempPath(),"JumpLine-check-"+Guid.NewGuid().ToString("N")+".cfg");
            try
            {
                MainPanel p=new MainPanel(file);
                Assert(String.Join(",",Array.ConvertAll(Hotkey.All,id=>Hotkey.Title(id)))==
                    "自动识别地图,选落点,测距加点,撤销测距点,清空测距,密室位置,唤回或隐藏航线,移动提示框,清空航线和落点",
                    "key rows sorted by F key number");
                Click(p,"EditKeys");
                Assert(p.Get<StackPanel>("KeyRows").Children.Count==Hotkey.All.Length,"all bindings editable");
                p.Record(6); p.Bind(new Chord(0x74,0)); // swap F1 with F5
                p.Record(7); p.Bind(new Chord(0x4B,7));
                p.Record(3); p.Bind(new Chord(0x64,1));
                p.Record(9); p.Bind(new Chord(0x36,2));
                p.Record(19); p.Bind(new Chord(0x7B,0)); // F12 invalid
                Click(p,"SaveKeys");
                Assert(!File.Exists(file) && p.Get<Grid>("Editor").Visibility==Visibility.Visible,"reserved key blocked");
                p.Bind(new Chord(0x72,4)); // Shift+F3 swaps with 撤销测距点
                Click(p,"SaveKeys");
                Assert(p.Get<TextBlock>("Key6").Text=="F5" && p.Get<TextBlock>("Key5").Text=="F1" &&
                    p.Get<TextBlock>("Key7").Text=="Ctrl+Alt+Shift+K" && p.Get<TextBlock>("Key3").Text=="Alt+Num4" &&
                    p.Get<TextBlock>("Key19").Text=="Shift+F3" && p.Get<TextBlock>("Key13").Text=="Shift+F9" &&
                    p.Get<TextBlock>("Status").Text.StartsWith("Ctrl+6"),"binding swap and labels");
                Assert(p.Layer.Canvas.Bindings.Label(7)=="Ctrl+Alt+Shift+K","HUD binding");
                p.Home.Close();
                p=new MainPanel(file);
                Assert(p.Get<RadioButton>("Custom").IsChecked==true && p.Get<TextBlock>("Key6").Text=="F5","reload custom");
                string baseline=File.ReadAllText(file);
                KeyMap.Preset(true).Save(file+".early01","Control");
                string previous=File.ReadAllText(file+".early01");
                var isolated=new MainPanel(file,true);
                Assert(isolated.Get<TextBlock>("Key6").Text=="Ctrl+F1","inherit previous experiment");
                isolated.Get<RadioButton>("Plain").IsChecked=true;
                isolated.Home.Close();
                Assert(File.Exists(file+".early02") && File.ReadAllText(file)==baseline &&
                    File.ReadAllText(file+".early01")==previous,"02 settings isolated");
                Click(p,"EditKeys"); Click(p,"DefaultKeys"); Click(p,"CancelEdit");
                Assert(p.Get<TextBlock>("Key6").Text=="F5","cancel default");
                p.Get<RadioButton>("Control").IsChecked=true;
                p.Home.Close();
                p=new MainPanel(file);
                Assert(p.Get<TextBlock>("Key6").Text=="Ctrl+F1","persist preset");
                p.Get<RadioButton>("Custom").IsChecked=true;
                Assert(p.Get<TextBlock>("Key6").Text=="F5","custom survives switch");
                Click(p,"EditKeys"); Click(p,"DefaultKeys"); Click(p,"SaveKeys");
                Assert(p.Get<TextBlock>("Key6").Text=="F1" && p.Get<TextBlock>("Key13").Text=="Shift+F3" &&
                    p.Get<TextBlock>("Key19").Text=="Shift+F9" && p.Get<TextBlock>("Key2").Text=="F4","reset keys");
                p.Home.Close();
                var legacy=new System.Collections.Generic.List<string>(File.ReadAllLines(file));
                legacy.Add("8,119,0"); legacy.Add("18,119,4");
                File.WriteAllLines(file,legacy);
                string mode; bool failed;
                KeyMap k=KeyMap.Load(file,out mode,out failed);
                Assert(!failed && mode=="Custom" && k.Label(6)=="F1" && k.Label(5)=="F5" && k.Label(9)=="F9",
                    "removed route entries ignored");
                var rows=File.ReadAllLines(file);
                rows[1]="5,112,0"; // duplicate F1
                File.WriteAllLines(file,rows);
                k=KeyMap.Load(file,out mode,out failed);
                Assert(failed && mode=="Plain" && k.Label(5)=="F5","malformed file fallback");
                Assert(!new Chord(0x73,1).Valid && !new Chord(0x41,8).Valid &&
                    !new Chord(0x10,0).Valid && new Chord(0x70,0).Valid,"reserved keys");
                Console.WriteLine("Key profiles OK: save, reload, switch, swap, cancel, reset, invalid file, legacy route entries");
            }
            finally
            {
                foreach(string suffix in new[]{"",".early01",".early02"})
                    if(File.Exists(file+suffix)) File.Delete(file+suffix);
            }
        }
        private static void HiddenKeys()
        {
            var p=new MainPanel(null);
            IntPtr h=new WindowInteropHelper(p.Home).EnsureHandle();
            try
            {
                var map=KeyMap.Preset(false);
                foreach(int id in Hotkey.All) map.Assign(id,new Chord((uint)(0x41+id),7));
                p.Keys.Bindings=map;
                Assert(p.Keys.Claim()==null,"hidden normal keys");
                p.Active=true;
                p.GameWindow=h;
                p.GameForeground=()=>IntPtr.Zero;
                Assert(!Native.IsGame(h) && !Native.IsGame(IntPtr.Zero),"non-game windows rejected");
                SendMessage(h,Native.WmHotkey,new IntPtr(Hotkey.Scan),IntPtr.Zero);
                Assert(!p.Bar.IsVisible && !p.Layer.IsVisible && !p.MiniWatch.Running,"switch away hides game overlays");
                Chord key=map[Hotkey.Scan];
                Assert(Native.RegisterHotKey(h,200,0x4000u|key.Mods,key.KeyCode),"release on focus loss");
                Native.UnregisterHotKey(h,200);
            }
            finally { p.Home.Close(); }
        }
        private static void PlaneTests()
        {
            var m=new Flight();
            m.Plane.SoundEnabled=false;
            var beeps=new System.Collections.Generic.List<string>();
            m.Plane.OnBeep=(rad,sec)=>beeps.Add(rad+":"+sec);
            double simT=0;
            m.Plane.Clock=()=>simT;

            var home=new Placement { Map=RoomMap.All[0], Side=1080 };
            m.Use(new ScanResult { Position=home, Start=new P(135,540), End=new P(945,540), DirectionKnown=true });
            // Target at map (5000m, 4500m) => perp=500m, 1200m jump around x=3909m (s=2909m), 800m jump around x=4375m (s=3375m)
            P targetPx=home.Pin(new P(5000.0/8000.0, 4500.0/8000.0));
            m.Take(Hotkey.Landing, targetPx);
            Assert(m.Plane.HasTargets && !m.Plane.Locked,"normal mode armed");

            // Feed 140 m/s samples with a glitch outlier in the middle
            Assert(m.Plane.Observe(1.0, 1000, "小地图"),"s1");
            Assert(m.Plane.Observe(2.0, 1140, "小地图"),"s2");
            Assert(m.Plane.Observe(2.5, 1900, "小地图") || !m.Plane.Locked,"outlier resisted");
            Assert(m.Plane.Observe(3.0, 1280, "小地图"),"s3");
            Assert(m.Plane.Observe(4.0, 1420, "小地图"),"s4");
            Assert(m.Plane.Locked && Math.Abs(m.Plane.SpeedMps-140.0)<2.0 && m.Plane.SourceLabel=="小地图","locked 140 m/s");

            // Post-jump deceleration sample must be rejected without corrupting speed
            Assert(!m.Plane.Observe(5.0, 1450, "小地图"),"reject post-jump slow sample");
            Assert(Math.Abs(m.Plane.SpeedMps-140.0)<2.0,"speed preserved after rejection");

            // Retargeting must preserve the lock and play exactly one sequence.
            m.Take(Hotkey.Landing,targetPx);
            Assert(m.Plane.Locked && m.Plane.SingleCue.Radius==800,"fixed target preserves lock");
            Assert(m.Plane.Observe(5.0,1560,"大地图") && m.Plane.SourceLabel=="双源","dual source fusion");
            double arrival=(m.Plane.SingleCue.TargetS-860)/140;
            for(double t=5.1; t<=arrival+1.0; t+=0.1)
            {
                simT=t;
                if(t-m.Plane.LastObservedTime>=.24) m.Plane.Observe(t,860+140*t,"小地图");
                m.Plane.Step(simT,true);
            }
            Assert(String.Join(",",beeps)=="800:3,800:2,800:1,800:0","only fixed 800m cues");
            var barView=new CountdownView { Data=m.Plane.Step(arrival-4.2,false) };
            var sz=barView.DesiredBarSize();
            Assert(sz.Height==34,"no additional line on fixed jump bar");
            Render(barView,(int)sz.Width,(int)sz.Height,"countdown-bar");

            // Different route resets tracking
            m.Use(new ScanResult { Position=new Placement { Map=RoomMap.All[1], Side=1080 },
                Start=new P(200,200), End=new P(800,700), DirectionKnown=true });
            Assert(!m.Plane.Locked,"new map resets plane");

            // Dynamic optimal jump curve & countdown bar verification
            var opt=new Flight { DynamicOptimal=true };
            opt.Plane.SoundEnabled=false;
            var optBeeps=new System.Collections.Generic.List<string>();
            opt.Plane.OnBeep=(rad,sec)=>optBeeps.Add(rad+":"+sec);
            double ot=0; opt.Plane.Clock=()=>ot;
            opt.Use(new ScanResult { Position=home, Start=new P(135,540), End=new P(945,540), DirectionKnown=true });
            int prevR=0;
            for(int d=0; d<=1200; d++)
            {
                int rOpt=Result.OptimalRadius(d);
                Assert(rOpt>=d && rOpt<=1200 && (d==0 || Math.Abs(rOpt-prevR)<=5),"reachable and continuous d="+d);
                prevR=rOpt;
            }
            Assert(Result.OptimalRadius(0)==825 && Result.OptimalRadius(400)==855 &&
                Result.OptimalRadius(800)==900 && Result.OptimalRadius(1200)==1200,"outside airport band");
            Assert(Result.OptimalRadius(540)==888 && Result.OptimalRadius(560)==888 &&
                Result.OptimalRadius(579)==887 && Result.OptimalRadius(600)==886 && Result.OptimalRadius(650)==885,
                "jump4 direct glide at 12m");
            foreach(double scale in new[]{.135,.54,1.08})
            foreach(int sign in new[]{-1,1})
            {
                var r=Result.ComputeOptimal(new P(0,0),new P(1000*scale,0),new P(1500*scale,sign*579*scale),scale);
                Assert(r.Radius==887 && Math.Abs(r.Jump.X/scale-(1500-Math.Sqrt(887*887-579*579)))<.001,"scaled entry");
            }
            opt.Take(Hotkey.Landing, home.Pin(new P(5000.0/8000.0, (4000.0+579.0)/8000.0)));
            Assert(opt.Answer.IsOptimal && opt.Answer.Radius==887 && opt.Answer.CruiseKmh==198,"airport 579m");
            Assert(opt.Plane.SingleCue!=null && opt.Plane.SingleCue.IsOptimal && opt.Plane.SingleCue.Radius==887,"plane cue synced");
            Assert(Math.Abs(opt.Plane.SingleCue.TargetS-(4000-Math.Sqrt(887*887-579*579)))<.001,"887m ETA geometry");
            // Feed 140.5 m/s and check every countdown cue at the same map point.
            Assert(opt.Plane.Observe(1.0, 500, "小地图"),"opt s1");
            Assert(opt.Plane.Observe(2.0, 640.5, "小地图"),"opt s2");
            Assert(opt.Plane.Observe(3.0, 781.0, "小地图"),"opt s3");
            Assert(opt.Plane.Locked && Math.Abs(opt.Plane.SpeedMps-140.5)<1.0,"opt locked speed");
            double arrOpt=(opt.Plane.SingleCue.TargetS-359.5)/140.5;
            for(double t=3.1; t<=arrOpt+0.5; t+=0.1)
            {
                ot=t;
                if(t-opt.Plane.LastObservedTime>=.24) opt.Plane.Observe(t,359.5+140.5*t,"小地图");
                opt.Plane.Step(ot,true);
            }
            Assert(optBeeps.Contains("887:3") && optBeeps.Contains("887:2") && optBeeps.Contains("887:1") && optBeeps.Contains("887:0"),"887m optimal cues");

            // Render optimal countdown bar & big-map chart previews
            ot=arrOpt-4.2;
            var optSnap=opt.Plane.Step(ot, false);
            var optBar=new CountdownView { Data=optSnap };
            var osz=optBar.DesiredBarSize();
            Assert(osz.Height==54,"cruise hint retained");
            Render(optBar,(int)osz.Width,(int)osz.Height,"optimal-bar");
            Chart optChart=new Chart(opt,false) { SourceWidth=1080, SourceHeight=1080 };
            var airportKeys=KeyMap.Preset(false);
            airportKeys.Assign(Hotkey.Scan,new Chord(0x74,0));
            airportKeys.Assign(Hotkey.Landing,new Chord(0x75,0));
            optChart.Bindings=airportKeys;
            Border optHost=new Border { Child=optChart, Background=Ink.Color("#2F4B56") };
            Render(optHost,1000,650,"optimal-chart");

            Assert(optSnap.SingleRadius==887 && optSnap.SingleCruiseKmh==198 && Math.Abs(optSnap.SingleEta-4.2)<.01,"bar data");
            opt.DynamicOptimal=false;
            opt.Plane.Sync(opt);
            Assert(opt.Answer.Radius==800 && opt.Plane.SingleCue.Radius==800,"fixed entry still available");
            opt.DynamicOptimal=true;
            Console.WriteLine("Airport direct glide OK: d=579 R=887, 198 km/h, bar + cues + fixed");
            // Beyond 1200m falls back to nearest; Karakin stays fixed 600m
            opt.Take(Hotkey.Landing, home.Pin(new P(5000.0/8000.0, (4000.0+1350.0)/8000.0)));
            Assert(!opt.Answer.ReachesCircle && !opt.Answer.IsOptimal,"beyond 1200 nearest");
            var kar=Array.Find(RoomMap.All,map=>map.Id=="karakin");
            opt.Use(new ScanResult { Position=new Placement{Map=kar,Side=1080}, Start=new P(100,540), End=new P(900,540), DirectionKnown=true });
            opt.Take(Hotkey.Landing, new P(540,540+200*opt.Scale));
            Assert(opt.Answer.Radius==600 && !opt.Answer.IsOptimal,"Karakin stays 600m");

            Console.WriteLine("Plane tracker, dynamic optimal jump, single countdown and previews OK");
        }
        private static void EarlyTests(MainPanel app)
        {
            CheckBox mode=app.Get<CheckBox>("EarlyJump"), dyn=app.Get<CheckBox>("DynamicOpt");
            Assert(mode.IsChecked==true && app.State.EarlyJump && app.Practice.Model.Answer.Radius==1025,"early demo default");
            mode.IsChecked=false;
            Assert(!app.State.EarlyJump && app.Practice.Model.Answer.Radius==900,"1.3.1 comparison");
            mode.IsChecked=true; dyn.IsChecked=false;
            Assert(!mode.IsEnabled && !app.State.EarlyJump && !app.Practice.Model.Answer.IsOptimal,"fixed mode");
            dyn.IsChecked=true;
            Assert(mode.IsEnabled && app.State.EarlyJump && app.Practice.Model.Answer.Early!=null,"re-enable");
            using(var output=new StreamWriter("early-curve.csv"))
            {
                output.WriteLine("d,radius,cs,kmh");
                for(int d=650;d<=900;d+=10)
                {
                    var plan=EarlyPlan.Lookup(d);
                    output.WriteLine(d+","+plan.Radius+","+plan.DiveCs+","+EarlyPlan.Cruise);
                }
            }
            foreach(double scale in new[]{.135,.54,1.08})
            foreach(int side in new[]{-1,1})
            for(int i=0;i<=2600;i++)
            {
                double d=i*.5;
                P a=new P(0,0),b=new P(2000*scale,0),target=new P(1500*scale,d*side*scale);
                Result r=Result.ComputeOptimal(a,b,target,scale,800,true);
                if(d>650 && d<900)
                {
                    if(d>=700 && d<=850)
                        Assert(r.Early==EarlyPlan.Lookup(d) && r.IsOptimal && r.CruiseKmh==185 && r.Radius==r.Early.Radius,"active band");
                    else
                        Assert(r.IsOptimal && r.Radius>=885 && r.Radius<=1030 && r.CruiseKmh>=180 && r.CruiseKmh<=198,"transition band");
                    Assert(Math.Abs(r.Jump.X/scale-(1500-Math.Sqrt(r.Radius*r.Radius-d*d)))<1e-6,"early entry");
                }
                else
                {
                    Result baseResult=Result.ComputeOptimal(a,b,target,scale);
                    Assert(r.Early==null && r.Radius==baseResult.Radius && r.CruiseKmh==baseResult.CruiseKmh &&
                        r.Jump==baseResult.Jump && r.ReachesCircle==baseResult.ReachesCircle,"out-of-band unchanged");
                }
            }
            Assert(EarlyPlan.Lookup(649.999)==null && EarlyPlan.Lookup(900.001)==null,"no rounded band spill");
            Assert(Result.ComputeOptimal(new P(),new P(1000,0),new P(1500,700),1,600,true).Early==null,"Karakin excluded");
            var f=new Flight { DynamicOptimal=true,EarlyJump=true };
            var tr=f.Plane; tr.SoundEnabled=false;
            double now=0;tr.Clock=()=>now;
            var marks=new System.Collections.Generic.List<string>();
            tr.OnBeep=(radius,sec)=>marks.Add(radius+":"+sec);
            var view=new Placement { Map=RoomMap.All[0],Side=1080 };
            f.Use(new ScanResult {Position=view,Start=new P(135,540),End=new P(945,540),DirectionKnown=true});
            f.Take(Hotkey.Landing,view.Pin(new P(.625,.6)));
            double s=4000-Math.Sqrt(1025*1025-800*800);
            Assert(f.Answer.Early!=null && Math.Abs(tr.SingleCue.TargetS-s)<1e-6,"ETA from early entry");
            f.Follow(new Placement { Map=view.Map,Side=2160,X=-320,Y=-120 });
            Assert(f.Answer.Radius==1025 && f.Answer.Early.DiveCs==205,"zoom stable");
            f.Follow(view);
            double arrival=(s-359.5)/140.5;
            for(int i=1;i<=3;i++) tr.Observe(i,359.5+140.5*i,"小地图");
            bool rendered=false;
            for(now=3.1;now<arrival+.6;now+=.05)
            {
                if(now-tr.LastObservedTime>=.24) tr.Observe(now,359.5+140.5*now,"小地图");
                var snap=tr.Step(now,true);
                if(!rendered && arrival-now<4.2)
                {
                    Assert(snap.Locked && snap.SingleRadius==1025 && snap.SingleCruiseKmh==185 &&
                        snap.Early==f.Answer.Early && Math.Abs(snap.SingleEta-(arrival-now))<.01,"early snapshot");
                    var bar=new CountdownView {Data=snap};
                    var size=bar.DesiredBarSize();
                    Render(bar,(int)size.Width,(int)size.Height,"early-bar");
                    var chart=new Chart(f,false) {SourceWidth=1080,SourceHeight=1080};
                    Render(new Border{Child=chart,Background=Ink.Color("#2F4B56")},1000,650,"early-chart");
                    rendered=true;
                }
            }
            Assert(rendered && String.Join(",",marks)=="1025:3,1025:2,1025:1,1025:0","early sequence exactly once");
            f.EarlyJump=false;tr.Sync(f);
            Assert(tr.SingleCue.Early==null && tr.SingleCue.Radius==900,"cue returns to 1.3.1");
            f.EarlyJump=true;tr.Sync(f);
            f.Take(Hotkey.Clear,new P());
            Assert(!tr.HasTargets,"clear drops early cue");
            tr.Dispose();
            Console.WriteLine("Early 02 OK: 15606 geometry checks, toggle, zoom, ETA 1025, cues 3/2/1/0 and clear");
            TransitionTests();
            RescanTests(app);
        }

        private static void TransitionTests()
        {
            Result prev=null;
            using(var output=new StreamWriter("effective-curve.csv"))
            {
                output.WriteLine("d,radius,kmh");
                for(int d=649;d<=901;d++)
                {
                    Result r=Result.ComputeOptimal(new P(),new P(2000,0),new P(1500,d),1,800,true);
                    output.WriteLine(d+","+r.Radius+","+r.CruiseKmh);
                    if(prev!=null)
                    {
                        Assert(Math.Abs(prev.Radius-r.Radius)<=5 && Math.Abs(prev.CruiseKmh-r.CruiseKmh)<=1,"jump or speed discontinuity "+d);
                        Assert(Math.Abs(prev.Jump.X-r.Jump.X)<10,"timing discontinuity "+d);
                    }
                    if(d==675 || d==875)
                        Assert(r.Early!=null && r.Early.Hint.Contains("过渡") && r.CruiseKmh==r.Early.Speed,"transition hint");
                    prev=r;
                }
            }
            Console.WriteLine("Effective curve OK: 649..901 m, 1 m steps, jump displacement <10 m per step");
        }

        private static void RescanTests(MainPanel app)
        {
            var f=app.State;
            var tr=f.Plane;
            var originalClock=tr.Clock;
            double now=0;
            tr.Clock=()=>now;
            var view=new Placement { Map=RoomMap.All[0],Side=1080 };
            var scan=new ScanResult { Position=view, Start=new P(135,540),End=new P(945,540),DirectionKnown=true };
            var target=new P(675,648);
            f.Use(scan);
            f.Take(Hotkey.Landing,target);
            f.Take(Hotkey.Measure,new P(540,540));
            for(int i=0;i<=8;i++) { now=i*.25; tr.Observe(now,100+140*now,"小地图"); }
            Assert(tr.Step(now,false).Locked,"setup live track");
            app.Layer.Conceal();
            app.Get<CheckBox>("EarlyJump").IsChecked=false;
            var snap=tr.Step(now,false);
            double standard=4000-Math.Sqrt(900*900-800*800);
            Assert(f.Answer==null && snap.Locked && snap.SingleRadius==900 &&
                Math.Abs(snap.SingleEta-((standard-100)/140-now))<.001,"hidden toggle updates deadline");
            f.Rescan(scan);
            Assert(f.Answer.Radius==900 && tr.SingleCue.Radius==900,"same route restores current mode");
            app.Layer.Conceal();
            app.Get<CheckBox>("DynamicOpt").IsChecked=false;
            Assert(tr.SingleCue.Radius==800 && !tr.SingleCue.IsOptimal,"fixed mode updates while concealed");
            app.Get<CheckBox>("DynamicOpt").IsChecked=true;
            app.Get<CheckBox>("EarlyJump").IsChecked=true;
            f.Rescan(new ScanResult { Position=view });
            Assert(f.Answer.Radius==1025 && tr.SingleCue.Radius==1025,"cropped re-entry matches HUD");
            PlaneTracker.ScanContext old,ctx;
            Assert(tr.BeginScan(now,out old),"capture before expiry");
            now=15;
            Assert(!tr.NeedsTracking(now),"13s loss stops tracking");
            f.Rescan(scan);
            Assert(tr.BeginScan(now,out ctx) && !tr.Step(now,false).Locked &&
                !tr.CommitScan(old,now,new PlaneObservation{S=100}),"F1 restarts search without stale data");
            for(int i=0;i<=6;i++) { now=15+i*.25; tr.Observe(now,100+140*now,"小地图"); }
            Assert(tr.Step(now,false).Locked,"F1 relock");
            app.Layer.Conceal();
            app.Get<CheckBox>("EarlyJump").IsChecked=false;
            var played=new System.Collections.Generic.List<int>();
            double arrival=double.NaN;
            tr.OnBeep=(radius,mark)=> {
                Assert(radius==900,"old model cue after switch");
                played.Add(mark);
                if(mark==0) arrival=now;
            };
            for(int i=0;i<=450;i++)
            {
                now=16.5+i*.02;
                if(i%12==0) tr.Observe(now,100+140*now,"小地图");
                if(i==50 || i==330 || i==422) f.Rescan(scan);
                tr.Step(now,true);
            }
            Assert(String.Join(",",played)=="3,2,1,0" &&
                Math.Abs(arrival+PlaneTracker.ArrivalLead-(standard-100)/140)<.021,"rescan preserves corrected cue timing");
            tr.OnBeep=null;
            app.Get<CheckBox>("EarlyJump").IsChecked=true;
            Console.WriteLine("Hidden switch 1025 -> 900 m: rescan, cues 3/2/1/0 exactly once, timing within one 20 ms tick");
            var reverse=new ScanResult { Position=view, Start=scan.End, End=scan.Start };
            f.Rescan(reverse);
            Assert(tr.Direction.X>0 && tr.Step(now,false).Locked,"unknown heading preserves lock");
            reverse.DirectionKnown=true;
            f.Rescan(reverse);
            Assert(f.Answer.Jump.X>target.X && tr.Direction.X<0 && !tr.Step(now,false).Locked &&
                f.Target==target && f.MeasureCount==1,"known reverse changes crossing and keeps marks");
            now+=181;
            Assert(!tr.NeedsTracking(now),"cold timeout");
            f.Rescan(new ScanResult { Position=view });
            Assert(tr.BeginScan(now,out ctx) && ctx.Direction.X<0,"cropped F1 rearm");
            f.Reset();
            tr.Clock=originalClock;
            Console.WriteLine("Rescan OK: hidden mode/ETA, 13s loss, F1 relock, 181s expiry, stale frames, reverse heading");
        }

        private static void PlaneVideoCheck(string framesRoot)
        {
            string seqDir=Path.Combine(framesRoot,"seq");
            string bigDir=Path.Combine(framesRoot,"big");
            var erangel=Array.Find(RoomMap.All,map=>map.Id=="erangel");
            var tracker=new PlaneTracker { SoundEnabled=false };
            // Ground-truth flight line on Erangel from the real 1080p recording (Ferry Pier -> Yasnaya)
            var origin=new P(2417.6,5980.1);
            var dir=new Vector(100.59,-98.26); dir.Normalize();
            var flight=new Flight();
            flight.Plane.SoundEnabled=false;
            var full=new Placement { Map=erangel, Side=1080 };
            P aPx=full.Pin(new P(origin.X/8000.0, origin.Y/8000.0));
            P bPx=full.Pin(new P((origin.X+dir.X*4000)/8000.0, (origin.Y+dir.Y*4000)/8000.0));
            flight.Use(new ScanResult { Position=full, Start=aPx, End=bPx, DirectionKnown=true });
            // Target School (~4350m, 3450m)
            flight.Take(Hotkey.Landing, full.Pin(new P(4350.0/8000.0, 3450.0/8000.0)));
            tracker=flight.Plane;

            int miniHits=0, postJumpHits=0;
            for(int k=1;k<=24;k++)
            {
                string f=Path.Combine(seqDir,"f_"+k.ToString("00")+".png");
                if(!File.Exists(f)) continue;
                using(var bmp=new System.Drawing.Bitmap(f))
                {
                    double prior;
                    double? pOpt=tracker.TryPrior(k,out prior) ? (double?)prior : null;
                    var obs=PlaneScan.ReadMinimap(bmp,bmp.Height,erangel,tracker.OriginMeters,tracker.Direction,tracker.CachedMinimap,pOpt);
                    if(obs!=null)
                    {
                        tracker.CachedMinimap=obs.MinimapBox;
                        bool accepted=tracker.Observe(k,obs.S,obs.Source);
                        if(k<=22) miniHits++;
                        else if(accepted) postJumpHits++;
                        Console.WriteLine("Video minimap t={0,2}s s={1:F1}m score={2:F3} box={3},{4},{5} locked={6} v={7:F1}",
                            k,obs.S,obs.Score,obs.MinimapBox.X,obs.MinimapBox.Y,obs.MinimapBox.Width,tracker.Locked,tracker.SpeedMps);
                    }
                    else Console.WriteLine("Video minimap t={0,2}s miss/off-plane",k);
                }
            }
            Assert(miniHits>=14,"minimap hits on real recording: "+miniHits);
            Assert(postJumpHits==0,"post-jump frames rejected: "+postJumpHits);
            Assert(tracker.Locked && tracker.SpeedMps>134 && tracker.SpeedMps<147,"real plane speed: "+tracker.SpeedMps);
            Assert(tracker.FitRms<22.0,"real fit RMS: "+tracker.FitRms);

            // Also test big-map plane detection on b_05 (16.25s) and b_09 (18.25s);
            // note ffmpeg -vf fps=1 emits f_k at (k-0.5)s while -ss 14 -vf fps=2 emits b_j at 14+(j-0.5)/2.
            int bigHits=0;
            foreach(var item in new[]{ Tuple.Create("b_04.png",16.25), Tuple.Create("b_05.png",16.75), Tuple.Create("b_06.png",17.25), Tuple.Create("b_07.png",17.75), Tuple.Create("b_08.png",18.25) })
            {
                string f=Path.Combine(bigDir,item.Item1);
                if(!File.Exists(f)) continue;
                using(var bmp=new System.Drawing.Bitmap(f))
                {
                    Assert(!PlaneScan.HasLobbyCountdown(bmp),"no lobby during flight "+item.Item1);
                    var scan=MapScan.Read(bmp);
                    if(scan.Position!=null)
                    {
                        double predS, spd; P predMap;
                        Assert(tracker.TryPredict(item.Item2,out predS,out spd,out predMap),"predict at "+item.Item1);
                        var obs=PlaneScan.ReadBigMap(bmp,scan.Position,scan.Offset,tracker.OriginMeters,tracker.Direction,predS);
                        if(obs!=null)
                        {
                            double diff=Math.Abs(obs.S-predS);
                            Console.WriteLine("Video bigmap {0} (t={1:F2}s): s={2:F1}m vs pred={3:F1}m (diff={4:F1}m) score={5:F1}",
                                item.Item1,item.Item2,obs.S,predS,diff,obs.Score);
                            Assert(diff<35,"bigmap matches minimap trajectory within 35m: "+diff);
                            bigHits++;
                        }
                        else Console.WriteLine("Video bigmap {0}: missed (pos={1}, side={2:F0})",item.Item1,scan.Position.Map.Id,scan.Position.Side);
                    }
                    else Console.WriteLine("Video bigmap {0}: map not located",item.Item1);
                }
            }
            Assert(bigHits>=1,"bigmap real detection hits: "+bigHits);
            Console.WriteLine("Real video plane verification OK: minimap={0} hits, bigmap={1} hits, v={2:F2} m/s, RMS={3:F1} m",
                miniHits,bigHits,tracker.SpeedMps,tracker.FitRms);
        }
        private static void ChartTests()
        {
            Flight m=new Flight();
            Chart view=new Chart(m,false) { SourceWidth=1000,SourceHeight=650 };
            Border panel=new Border { Child=view,Background=Ink.Color("#2F4B56") };
            Render(panel,1000,650,"start");


            m.Use(new ScanResult{Kilometre=260,Start=new P(159,510),End=new P(896,150),DirectionKnown=true});
            m.Take(Hotkey.Landing,new P(680,404));
            view.Refresh(); Save(panel,"ready");
            m.Take(Hotkey.Landing,new P(435,98));
            Assert(m.Answer.ReachesCircle && m.Answer.Radius==1200,"fallback preview");
            view.Refresh(); Save(panel,"fallback");
            m.Take(Hotkey.Landing,new P(285,78)); view.Bindings=KeyMap.Preset(true); view.Refresh(); Save(panel,"miss");
            m.Take(Hotkey.Landing,new P(49,539)); view.Refresh(); Save(panel,"outside");
            m.Take(Hotkey.Landing,new P(159,510)); view.Refresh(); Save(panel,"overlap");
            m.Use(new ScanResult{Position=new Placement{Map=RoomMap.All[0],Side=1600,X=-320,Y=-520}});
            m.Take(3,new P(280,180)); m.Take(3,new P(630,190)); m.Take(3,new P(710,470));
            view.Refresh(); Save(panel,"measure-ctrl");
            var custom=KeyMap.Preset(false);
            custom.Assign(6,new Chord(0x4B,7)); custom.Assign(5,new Chord(0x70,2));
            custom.Assign(7,new Chord(0x61,1)); custom.Assign(3,new Chord(0x35,2));
            custom.Assign(13,new Chord(0x08,7)); custom.Assign(2,new Chord(0x2E,5));
            view.Bindings=custom;
            view.Refresh(); Save(panel,"measure-custom");
        }
        // Calibration fixture for the supplied 899 x 580 reference map.
        private static void Sample(string path)
        {
            BitmapImage reference=new BitmapImage(new Uri(Path.GetFullPath(path)));
            Assert(reference.PixelWidth==899 && reference.PixelHeight==580,"reference map dimensions");
            Flight model=new Flight();
            using(var b=new System.Drawing.Bitmap(path))
            {
                var scan=MapScan.Read(b);
                scan.Start=new P(66,376); scan.End=new P(804,115); scan.DirectionKnown=true;
                model.Use(scan);
            }
            model.Take(Hotkey.Landing,new P(787,462));
            Chart layer=new Chart(model,false) { SourceWidth=899,SourceHeight=580 };
            Grid host=new Grid();
            host.Children.Add(new Image { Source=reference, Stretch=Stretch.Fill });
            host.Children.Add(layer);
            Render(host,899,580,"sample");
            Result r=model.Answer;
            Assert(Near(r.RadiusPixels,608) && Near((r.Jump-model.Target.Value).Length,608),"sample grid");
            Console.WriteLine("Sample jump: {0:F2} {1:F2}, minimum {2:F2} m",r.Jump.X,r.Jump.Y,r.MinMeters);
        }
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(D point);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RectI r);
        [StructLayout(LayoutKind.Sequential)] struct RectI { public int x0,y0,x1,y1; }
        static void Pump()
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
        }
        static void Until(Func<bool> yes,string label)
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while (!yes() && watch.ElapsedMilliseconds<3500)
            { System.Threading.Thread.Sleep(15); Pump(); }
            Assert(yes(),label);
        }
        static void Desktop(MainPanel app)
        {
            IntPtr before=GetForegroundWindow();
            IntPtr focus=IntPtr.Zero;
            app.GameForeground=()=>focus;
            app.Get<CheckBox>("DynamicOpt").IsChecked=false;
            app.Home.ShowActivated=false; app.Home.ShowInTaskbar=false;
            app.Home.WindowStartupLocation=WindowStartupLocation.Manual;
            app.Home.Left=-8000; app.Home.Top=-8000;
            app.Home.Show(); Pump();
            Save((FrameworkElement)app.Home.Content,"live");
            IntPtr h=new WindowInteropHelper(app.Home).Handle;
            ShortcutSet probe=new ShortcutSet(h);
            // Check before this app claims any keys. Do not mask a leaked registration.
            bool externalCtrlF1=!Native.RegisterHotKey(h,99,0x4002,0x70);
            if(!externalCtrlF1) Native.UnregisterHotKey(h,99);
            string bad=probe.Claim();
            if(bad!=null)
            {
                probe.Bindings=KeyMap.Preset(true); bad=probe.Claim();
                app.Get<RadioButton>("Control").IsChecked=true;
                Console.WriteLine("Testing Ctrl profile");
            }
            if (bad!=null) throw new Exception("Busy key "+bad);
            probe.Release(false);
            app.Get<Button>("Start").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            try
            {
                Overlay view=app.Layer;
                Assert(!view.IsVisible && app.Active,"standby without fullscreen window");
                SendMessage(h,Native.WmHotkey,new IntPtr(6),IntPtr.Zero);
                Assert(!view.IsVisible && !view.KeyWindow.IsVisible,"desktop blocked");
                focus=h;
                view.Capture=delegate { return new ScanResult{Start=new P(20,20),End=new P(350,350)}; };
                SendMessage(h,Native.WmHotkey,new IntPtr(6),IntPtr.Zero);
                Assert(!view.IsVisible && !view.KeyWindow.IsVisible && !app.State.A.HasValue,"lobby false route rejected");
                var firstMap=new Placement{Map=RoomMap.All[0],Side=2400};
                view.Capture=delegate { return new ScanResult{Position=firstMap}; };
                view.Watch.Sample=delegate { return firstMap; };
                SendMessage(h,Native.WmHotkey,new IntPtr(6),IntPtr.Zero);
                Pump();
                Assert(view.IsVisible && app.Active,"visible and active");
                app.Bar.UpdateBar(view.Area,0,new PlaneTracker.Snapshot());
                Assert(app.Bar.IsVisible,"countdown shown before focus change");
                focus=IntPtr.Zero;
                Until(()=>!app.Bar.IsVisible && !view.IsVisible && !view.KeyWindow.IsVisible && !view.Watch.Running,"focus loss hides HUD");
                focus=h;
                SendMessage(h,Native.WmHotkey,new IntPtr(6),IntPtr.Zero);
                Pump();
                int style=Native.GetWindowLong(view.Handle,Native.StyleIndex);
                int needed=Native.Through|Native.NoActivate|Native.Tool|Native.Layered;
                Assert((style&needed)==needed,"styles "+style.ToString("X"));
                IntPtr after=GetForegroundWindow();
                Assert(before==after,"focus unchanged (before="+before+", after="+after+", overlay="+view.Handle+", home="+h+")");
                RectI bounds; GetWindowRect(view.Handle,out bounds);
                Console.WriteLine("Overlay: "+(bounds.x1-bounds.x0)+"x"+(bounds.y1-bounds.y0)+" style="+style.ToString("X"));
                Assert(bounds.x0==view.Area.Left && bounds.y0==view.Area.Top && bounds.x1==view.Area.Right && bounds.y1==view.Area.Bottom-1,"one pixel shell margin");
                P canvasSize=view.PointToScreen(new P(view.Canvas.ActualWidth,view.Canvas.ActualHeight));
                Assert(Math.Abs(canvasSize.X-bounds.x1)<2 && Math.Abs(canvasSize.Y-bounds.y1)<2,"canvas fit");
                int x=view.Area.Left,y=view.Area.Top;
                Assert(WindowFromPoint(new D(x+165,y+40))!=view.Handle,"click-through");
                Assert(view.KeyWindow.IsVisible && WindowFromPoint(new D(x+50,y+40))==new WindowInteropHelper(view.KeyWindow).Handle,"scan target");
                int calls=0;
                Placement baseView=new Placement{Map=RoomMap.All[0],Side=2400};
                Placement simulated=baseView;
                view.Watch.Sample=delegate { return simulated; };
                view.Capture=delegate { calls++; return new ScanResult{Kilometre=300,Start=new P(380,420),End=new P(240,180),DirectionKnown=true,Position=baseView}; };
                view.ScanButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
                Assert(calls==1 && app.State.A.Value.X==380 && app.State.Calibrated,"scan button");
                SendMessage(h,Native.WmHotkey,new IntPtr(6),IntPtr.Zero);
                Pump();
                Assert(calls==2 && view.KeyWindow.IsVisible && app.State.Calibrated,"F6");
                SendMessage(h,Native.WmHotkey,new IntPtr(7),IntPtr.Zero);
                Assert(app.State.Target.HasValue && app.State.Answer!=null,"F7 selects landing");
                Assert(Native.RegisterHotKey(h,95,0x4000u|probe.Bindings[Hotkey.Scan].Mods,0x75),"F6 free during flight"); Native.UnregisterHotKey(h,95);
                app.State.Use(new ScanResult{Position=baseView,Start=new P(160,400),End=new P(750,400),DirectionKnown=true});
                view.RouteKey(Hotkey.Landing,new D(x+500,y+400));
                Assert(app.State.Answer.Jump==new P(260,400),"route on screen");
                SendMessage(h,Native.WmHotkey,new IntPtr(3),IntPtr.Zero);
                Assert(app.State.MeasureCount==1,"F3");
                SendMessage(h,Native.WmHotkey,new IntPtr(13),IntPtr.Zero);
                Assert(app.State.MeasureCount==0,"Shift+F3");
                view.RouteKey(3,new D(x+400,y+400)); view.RouteKey(3,new D(x+550,y+400));
                Assert(Near(app.State.DirectMeters,500),"500m desktop");
                SendMessage(h,Native.WmHotkey,new IntPtr(2),IntPtr.Zero);
                Assert(app.State.MeasureCount==0 && app.State.Answer.Jump==new P(260,400),"F2 keeps flight");
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Assert(!view.IsVisible && !view.KeyWindow.IsVisible && app.Active,"hidden");
                Chord wake=probe.Bindings[Hotkey.Toggle];
                Assert(!Native.RegisterHotKey(h,96,0x4000|wake.Mods,wake.KeyCode),"wake remains registered");
                Assert(Native.RegisterHotKey(h,95,0x4000u|probe.Bindings[Hotkey.Scan].Mods,0x75),"F6 free when hidden");
                Native.UnregisterHotKey(h,95);
                // Drive the real window message path with a locked, silent test flight.
                var plane=app.State.Plane;
                var savedClock=plane.Clock;
                // Match the UI clock epoch so its redraw throttle sees monotonic time.
                double epoch=savedClock()+1.0, miniNow=epoch;
                plane.Clock=()=>miniNow;
                plane.SoundEnabled=false;
                var miniMarks=new System.Collections.Generic.List<int>();
                plane.OnBeep=(r,n)=>miniMarks.Add(n);
                var miniRoute=new ScanResult{Position=baseView,Start=new P(160,400),End=new P(750,400),DirectionKnown=true};
                app.State.Use(miniRoute);
                app.State.Take(Hotkey.Landing,new P(700,400));
                for(int i=0;i<=8;i++) { miniNow=epoch+i*.25; plane.Observe(miniNow,300+140*(miniNow-epoch),"小地图"); }
                Until(()=>app.Bar.IsVisible,"live mini countdown");
                int corner=view.Canvas.Corner;
                foreach(int id in new[]{Hotkey.MoveHud,Hotkey.Clear})
                {
                    Chord k=probe.Bindings[id];
                    Assert(!Native.RegisterHotKey(h,95,0x4000u|k.Mods,k.KeyCode),"mini control held "+id);
                }
                SendMessage(h,Native.WmHotkey,new IntPtr(Hotkey.MoveHud),IntPtr.Zero);
                Assert(view.Canvas.Corner==(corner+1)%4 && app.Bar.IsVisible && !view.IsVisible,"move mini only");
                SendMessage(h,Native.WmHotkey,new IntPtr(Hotkey.Toggle),IntPtr.Zero);
                Assert(!app.Bar.IsVisible && app.MiniWatch.Running && calls==2,"F9 conceals only mini");
                miniNow=epoch+2.25;
                plane.Observe(miniNow,300+140*(miniNow-epoch),"小地图");
                SendMessage(h,Native.WmHotkey,new IntPtr(Hotkey.Toggle),IntPtr.Zero);
                Assert(app.Bar.IsVisible && calls==2,"F9 restores mini without rescan");
                miniNow=epoch+3.05;
                plane.Observe(miniNow,300+140*(miniNow-epoch),"小地图");
                Until(()=>miniMarks.Contains(2),"countdown after toggle");
                SendMessage(h,Native.WmHotkey,new IntPtr(Hotkey.Clear),IntPtr.Zero);
                Assert(!app.Bar.IsVisible && !app.MiniWatch.Running && !plane.HasTargets && !app.State.Target.HasValue,"clear stops mini");
                int count=miniMarks.Count;
                miniNow=epoch+5.0;
                plane.Step(miniNow,true);
                Assert(miniMarks.Count==count,"no audio after clear");
                foreach(int id in new[]{Hotkey.MoveHud,Hotkey.Clear})
                {
                    Chord k=probe.Bindings[id];
                    Assert(Native.RegisterHotKey(h,95,0x4000u|k.Mods,k.KeyCode),"mini control released "+id);
                    Native.UnregisterHotKey(h,95);
                }
                plane.Clock=savedClock; plane.OnBeep=null; plane.SoundEnabled=true;
                app.State.Use(miniRoute);
                app.State.Take(Hotkey.Landing,new P(500,400));
                Console.WriteLine("Mini controls OK: real registration, move, hide/restore without rescan, clear stops audio and frees keys");
                var scan=view.Capture;
                // A closed map or a cropped map may have no readable endpoints.
                view.Capture=delegate { return new ScanResult{Position=simulated}; };
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Until(()=>view.IsVisible && app.State.Answer!=null,"restore");
                simulated=new Placement{Map=RoomMap.All[0],Side=4800,X=-450,Y=-300};
                Until(()=>app.State.Scale>.5,"live zoom");
                Assert((app.State.Target.Value-new P(550,500)).Length<.01,"target follows");
                Assert((app.State.Answer.Jump-new P(70,500)).Length<.01,"jump follows");
                var zoom=simulated;
                bool panelOpen=true;
                view.Watch.PanelSample=delegate { return panelOpen; };
                simulated=null;
                Until(()=>app.State.Reacquiring,"zoom transition");
                var gap=System.Diagnostics.Stopwatch.StartNew();
                Until(()=>gap.ElapsedMilliseconds>650,"long gap");
                Assert(view.Watch.Running && app.State.Target.HasValue && app.State.Answer==null,"wait for terrain");
                simulated=zoom;
                Until(()=>app.State.Answer!=null,"reacquire same position");
                Assert((app.State.Answer.Jump-new P(70,500)).Length<.01,"preserve jump after dropout");
                panelOpen=false;
                simulated=null;
                Until(()=>!view.IsVisible && !view.Watch.Running,"flight auto hide");
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Until(()=>!view.IsVisible && !view.Watch.Running,"resume without map");
                Assert(app.State.Target.HasValue && app.State.B.HasValue,"failed resume keeps records");
                simulated=baseView;
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Until(()=>view.IsVisible && app.State.Answer!=null,"reacquire flight");
                bool mapOpen=true;
                bool roomPanel=true;
                app.Rooms.Watch.PanelSample=delegate { return roomPanel; };
                app.Rooms.Watch.Sample=delegate(System.Drawing.Rectangle area,Placement old)
                {
                    return mapOpen ? new Placement{Map=RoomMap.All[0],Side=Math.Min(area.Width,area.Height)} : null;
                };
                SendMessage(h,Native.WmHotkey,new IntPtr(5),IntPtr.Zero);
                Until(()=>app.Rooms.VisibleCount==15,"F5 / only room markers");
                Assert(!view.IsVisible && !view.KeyWindow.IsVisible && app.Rooms.Running,"no background when mapping");
                Assert(GetForegroundWindow()==before,"pins do not steal focus");
                mapOpen=false;
                Until(()=>app.Rooms.VisibleCount==0,"hide misplaced pins");
                gap.Restart();
                Until(()=>gap.ElapsedMilliseconds>650,"long room gap");
                Assert(app.Rooms.Running,"wait for room terrain");
                mapOpen=true;
                Until(()=>app.Rooms.VisibleCount==15,"room restore without hotkey");
                roomPanel=false; mapOpen=false;
                Until(()=>!app.Rooms.Running,"map auto close");
                Assert(app.Rooms.VisibleCount==0 && !view.IsVisible,"closed map clear");
                mapOpen=true;
                SendMessage(h,Native.WmHotkey,new IntPtr(5),IntPtr.Zero);
                Until(()=>app.Rooms.VisibleCount==15,"second map");
                SendMessage(h,Native.WmHotkey,new IntPtr(5),IntPtr.Zero);
                Assert(!app.Rooms.Running && app.Rooms.VisibleCount==0,"manual close rooms");
                var normalRoomSample=app.Rooms.Watch.Sample;
                app.Rooms.Watch.Sample=(area,old)=>new Placement{Map=Array.Find(RoomMap.All,m=>m.Id=="karakin"),Side=1080};
                SendMessage(h,Native.WmHotkey,new IntPtr(5),IntPtr.Zero);
                Until(()=>!app.Rooms.Running,"no room data stops sampling");
                Assert(app.Rooms.VisibleCount==0,"no placeholder pins");
                app.Rooms.Watch.Sample=normalRoomSample;
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Until(()=>view.IsVisible && view.KeyWindow.IsVisible && app.State.Answer!=null,"restore after rooms");
                Assert(app.State.Answer.Jump==new P(260,400),"switching rooms keeps records");
                SendMessage(h,Native.WmHotkey,new IntPtr(10),IntPtr.Zero);
                Assert(app.State.Calibrated && app.State.Answer==null,"clear");
                view.Capture=scan;
                SendMessage(h,Native.WmHotkey,new IntPtr(5),IntPtr.Zero);
                Until(()=>app.Rooms.VisibleCount==15,"rooms before direct scan");
                SendMessage(h,Native.WmHotkey,new IntPtr(6),IntPtr.Zero);
                Until(()=>!app.Rooms.Running && view.IsVisible && app.State.Calibrated && calls==3,"F5 to F6");
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Assert(!view.IsVisible,"hidden before direct scan");
                SendMessage(h,Native.WmHotkey,new IntPtr(6),IntPtr.Zero);
                Until(()=>view.IsVisible && app.State.Calibrated && calls==4,"F6 while hidden");
                // Lobby changes resolution, next round uses another map.
                view.RouteKey(Hotkey.Landing,new D(x+450,y+400));
                view.RouteKey(Hotkey.Measure,new D(x+450,y+400));
                SendMessage(h,0x007e,IntPtr.Zero,IntPtr.Zero);
                Pump();
                Assert(app.Active && !view.Watch.Running && !view.IsVisible && app.State.Target.HasValue &&
                    app.Home.WindowState==WindowState.Minimized,"display change keeps background");
                var next=new Placement{Map=RoomMap.All[1],Side=1080};
                simulated=next;
                view.Capture=delegate { return new ScanResult{Position=next,Start=new P(150,150),End=new P(550,550),DirectionKnown=true}; };
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Until(()=>view.IsVisible && app.State.View==next && !app.State.Reacquiring,"wake on new map");
                Assert(!app.State.Target.HasValue && app.State.MeasureCount==0 && app.State.B.Value.X==550,"new map clears old points");
                // Zooming out from a cropped line should resolve direction only once.
                simulated=new Placement{Map=next.Map,Side=2160};
                Until(()=>app.State.View==simulated,"zoom before pending route");
                app.State.Use(new ScanResult{Position=simulated,Start=new P(1100,1100),End=new P(300,300)});
                app.State.Take(Hotkey.Landing,new P(760,760));
                app.State.Take(Hotkey.Measure,new P(920,920));
                int retries=0;
                view.Capture=delegate { retries++; return new ScanResult{Position=next,Start=new P(150,150),End=new P(550,550),DirectionKnown=true}; };
                Until(()=>app.State.View==simulated && app.State.Pending,"pending route");
                simulated=next;
                Until(()=>app.State.Answer!=null,"zoom out confirms direction");
                Assert(retries==1 && app.State.B.Value.X==550 && app.State.Target.Value.X==380 && app.State.MeasureCount==1,"retained points");
                view.Capture=scan;
                simulated=baseView;
                app.Home.WindowState=WindowState.Normal;
                Pump();
                Assert(!app.Active && !view.IsVisible,"pause");
                Assert(!Native.RegisterHotKey(h,96,0x4000|wake.Mods,wake.KeyCode),"wake from home registered");
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Until(()=>app.Active && view.IsVisible && calls==5 && app.State.View==baseView,"wake from home");
                app.Home.WindowState=WindowState.Normal; Pump();
                Click(app,"EditKeys");
                Assert(probe.Claim()==null,"released all in editor");
                probe.Release(false);
                probe.Bindings=KeyMap.Preset(true);
                string busyAlternative=probe.Claim();
                if(externalCtrlF1 && busyAlternative=="Ctrl+F1")
                {
                    Console.WriteLine("Ctrl+F1 busy before startup and conflict reported. Testing alternate scan with Ctrl+Shift+F1.");
                    probe.Bindings.Assign(Hotkey.Scan,new Chord(0x70,6));
                    busyAlternative=probe.Claim();
                }
                Assert(busyAlternative==null,"alternative keys, busy: "+busyAlternative);
                probe.Release(false);
                Assert(Native.RegisterHotKey(h,96,0x4002,0x71),"claim Ctrl+F2 for conflict");
                Assert(probe.Claim()=="Ctrl+F2","report conflicting key");
                Native.UnregisterHotKey(h,96);
                Assert(probe.Claim()==null,"recover after conflict");
                probe.Release(false);
                // Exercise routed WPF input and Win32 registrations without sending keystrokes to other apps.
                app.ReadModifiers=()=>System.Windows.Input.ModifierKeys.None;
                var rows=app.Get<StackPanel>("KeyRows");
                var scanKey=(Button)((Grid)rows.Children[0]).Children[1];
                Action<System.Windows.Input.Key> press=delegate(System.Windows.Input.Key key) {
                    var e=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                        HwndSource.FromHwnd(h),0,key){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                    app.Home.RaiseEvent(e);
                    Assert(e.Handled,"capture routed key");
                };
                scanKey.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                press(System.Windows.Input.Key.Escape);
                Assert((string)scanKey.Content=="F1","Escape cancels key");
                scanKey.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                press(System.Windows.Input.Key.F11);
                Assert((string)scanKey.Content=="F11","preview key capture");
                var measureKey=(Button)((Grid)rows.Children[2]).Children[1];
                measureKey.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                app.ReadModifiers=()=>System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift;
                press(System.Windows.Input.Key.K);
                Assert((string)measureKey.Content=="Ctrl+Shift+K","modifier capture");
                // Avoid taking the running app's plain keys when testing the Ctrl profile.
                if(wake.Mods!=0)
                    foreach(int id in Hotkey.All)
                        if(id!=Hotkey.Scan && id!=Hotkey.Measure)
                        { app.Record(id); app.Bind(KeyMap.Preset(true)[id]); }
                app.Record(Hotkey.Toggle); app.Bind(new Chord(0x39,3));
                Assert(Native.RegisterHotKey(h,97,0x4000,0x7A),"reserve F11");
                Click(app,"SaveKeys");
                Assert(app.Get<Grid>("Editor").Visibility==Visibility.Visible &&
                    app.Get<TextBlock>("KeyHint").Text.Contains("F11"),"conflict keeps draft");
                Native.UnregisterHotKey(h,97);
                Click(app,"SaveKeys");
                Assert(app.Get<TextBlock>("Key6").Text=="F11","save custom profile");
                Click(app,"Start"); Pump();
                Assert(calls==6 && app.Active && !Native.RegisterHotKey(h,97,0x4000,0x7A),"resume scan and F11 registered");
                Assert(Native.RegisterHotKey(h,98,0x4000|wake.Mods,0x70),"old scan released");
                Native.UnregisterHotKey(h,98);
                SendMessage(h,Native.WmHotkey,new IntPtr(Hotkey.Scan),IntPtr.Zero);
                Until(()=>calls==7,"custom scan action");
                app.Home.WindowState=WindowState.Normal; Pump();
                Assert(Native.RegisterHotKey(h,97,0x4000,0x7A),"custom binding released");
                Native.UnregisterHotKey(h,97);
                Assert(!Native.RegisterHotKey(h,96,0x4003,0x39),"custom wake registered");
                SendMessage(h,Native.WmHotkey,new IntPtr(9),IntPtr.Zero);
                Until(()=>app.Active && view.IsVisible && calls==8,"custom wake");
                Console.WriteLine("Desktop OK: display change, new map, zoom-out direction, paused wake, custom wake, editor release");
                MapWatch.CheckBuffers();
                Console.WriteLine("Desktop integration OK");
            }
            finally { app.Home.Close(); }
        }
        static void ScanTests(string path)
        {
            Flight model=new Flight();
            using(var b=new System.Drawing.Bitmap(path)) model.Use(MapScan.Read(b));
            Assert(Near(model.Scale,.135) && model.View!=null && !model.Pending,"135 px grid");
            Assert((model.A.Value-new P(813,937)).Length<3 && (model.B.Value-new P(736,129)).Length<3,"route orientation");
            model.Take(Hotkey.Landing,new P(850,542));
            Assert(model.Answer.ReachesCircle && Near((model.Answer.Jump-model.Target.Value).Length,108),"108 px radius");
            BitmapImage reference=new BitmapImage(new Uri(Path.GetFullPath(path)));
            Chart layer=new Chart(model,false) { SourceWidth=1920,SourceHeight=1080 };
            Grid host=new Grid();
            host.Children.Add(new Image { Source=reference, Stretch=Stretch.Fill }); host.Children.Add(layer);
            Render(host,1920,1080,"automatic");
            var pendingView=new Placement{Map=RoomMap.All[0],Side=1080};
            model.Use(new ScanResult{Position=pendingView,Start=new P(100,100),End=new P(600,600),Kilometre=200});
            model.Take(Hotkey.Landing,new P(250,200));
            Assert(model.Pending && model.Answer==null,"ambiguous direction withheld");
            model.Rescan(new ScanResult{Position=pendingView,Start=new P(100,100),End=new P(600,600),Kilometre=200,DirectionKnown=true});
            Assert(!model.Pending && model.Answer!=null,"automatic direction confirmation");
            using(var empty=new System.Drawing.Bitmap(1280,720)) model.Use(MapScan.Read(empty));
            Assert(!model.Calibrated && !model.A.HasValue && model.Answer==null,"do not retain stale geometry");
            Console.WriteLine("Map scan OK");
        }
        static void RoomTests(string[] args)
        {
            var names=new []{"","fullA","fullB","zoomA","zoomB","zoomC","crop"};
            double[] pitch={0,135,135,283.7,540,1080,760};
            double[] ox={0,420,420,-197,-920,-3223,-3052},oy={0,0,0,-612,-1744,-6607,-3248};
            int count=0;
            foreach(RoomMap m in RoomMap.All) count+=m.Rooms.Count;
            Assert(count==87 && Array.FindAll(RoomMap.All,m=>m.Rooms.Count>0).Length==7 && RoomMap.All.Length==9,"atlas count");
            Placement previous=null;
            for(int i=1;i<args.Length;i++)
            {
                using(var b=new System.Drawing.Bitmap(args[i]))
                {
                    ScanResult flight=MapScan.Read(b);
                    var found=new MapScan(b,true).Locate(previous);
                    Assert(found!=null && found.Map.Id=="erangel","track image "+i);
                    var cold=new MapScan(b,true);
                    Assert(cold.Locate(null).Map==found.Map,"cold start");
                    if(i<6) Assert(cold.MapPanelVisible(),"map panel "+i);
                    double screenX=found.X+(b.Width-b.Height)/2;
                    Console.WriteLine("{0}: {1} grid={2:F2} origin={3:F2},{4:F2} score={5:F3}",names[i],found.Map.Id,flight.Kilometre,screenX,found.Y,found.Score);
                    Assert(Math.Abs(flight.Kilometre-pitch[i])<2,"pitch "+i);
                    // Use hand-checked grid spacings, independent of the measured transform.
                    var ruler=new Flight(); ruler.Use(flight);
                    P start=new P(b.Width*.5-pitch[i]*.15,b.Height*.5-pitch[i]*.20);
                    P turn=start+new Vector(pitch[i]*.3,0);
                    ruler.Take(3,start); ruler.Take(3,turn); ruler.Take(3,turn+new Vector(0,pitch[i]*.4));
                    Assert(Math.Abs(ruler.DirectMeters-500)<2 && Math.Abs(ruler.PathMeters-700)<2,"grid ruler "+i);
                    Console.WriteLine("Grid ruler {0} direct={1:F2} path={2:F2}",names[i],ruler.DirectMeters,ruler.PathMeters);
                    Assert(Math.Abs(screenX-ox[i])<10 && Math.Abs(found.Y-oy[i])<10,"origin "+i);
                    if(i<=3) Assert(flight.DirectionKnown && flight.Start.Value.X>flight.End.Value.X,"direction "+i);
                    else Assert(!flight.HasLine,"avoid false line "+i);
                    previous=found;
                    var pins=RoomMode.InView(found,b.Width,b.Height);
                    Console.WriteLine("visible pins "+pins.Count+" "+string.Join(" ",pins.ConvertAll(p=>string.Format("({0:F0},{1:F0})",p.X,p.Y))));
                    if(i<=2) Assert(pins.Count==15,"all 15");
                    if(i==6) continue;
                    Grid host=new Grid();
                    host.Children.Add(new Image {Source=new BitmapImage(new Uri(Path.GetFullPath(args[i]))),Stretch=Stretch.Fill});
                    Canvas sheet=new Canvas();
                    foreach(P point in pins)
                    {
                        var pin=new PinVisual{Width=24,Height=24};
                        Canvas.SetLeft(pin,Math.Round(point.X)-12); Canvas.SetTop(pin,Math.Round(point.Y)-12);
                        sheet.Children.Add(pin);
                    }
                    host.Children.Add(sheet); Render(host,b.Width,b.Height,"rooms-"+names[i]);
                }
            }
            using (var black=new System.Drawing.Bitmap(1000,1000))
            {
                var closed=new MapScan(black,true);
                Assert(closed.Locate(previous)==null && !closed.MapPanelVisible(),"map exit");
            }
        }
        private static void FollowTests(string[] args)
        {
            var frames=new System.Collections.Generic.List<System.Drawing.Bitmap>();
            Flight flight=new Flight();
            for(int i=1;i<args.Length;i++)
            {
                using(var image=new System.Drawing.Bitmap(args[i]))
                {
                    frames.Add(image.Clone(new System.Drawing.Rectangle(420,0,1080,1080),System.Drawing.Imaging.PixelFormat.Format32bppRgb));
                    if(i==1) flight.Use(MapScan.Read(image));
                }
            }
            Assert(flight.View!=null && flight.Answer==null && !flight.Pending,"flight source");
            flight.Take(Hotkey.Landing,new P(810,695));
            flight.Take(3,new P(882,521)); flight.Take(3,new P(1017,521)); flight.Take(3,new P(1017,622.25));
            P a=flight.A.Value,b=flight.B.Value,t=flight.Target.Value,jump=flight.Answer.Jump;
            double minimum=flight.Answer.MinMeters;
            var reader=new MapScan(frames[0],true);
            for(int i=0;i<frames.Count;i++)
            {
                reader.ReadPixels(frames[i]);
                Placement view=reader.Locate(flight.View);
                Assert(flight.Follow(view),"location "+i);
                Assert(Near(minimum,flight.Answer.MinMeters),"physical minimum");
                Assert(Near(flight.DirectMeters,1250) && Near(flight.PathMeters,1750),"1000+750m map");
                Assert((flight.MeasurePoint(0)-new P(420+view.X+462*view.Side/1080,view.Y+521*view.Side/1080)).Length<.001,"measure anchored");
                Assert(Near(flight.Answer.RadiusPixels,view.Side/10),"circle size");
                P jumpGuess=view.Pin(new P((jump.X-420)/1080,jump.Y/1080))+new Vector(420,0);
                Assert((flight.Answer.Jump-jumpGuess).Length<.0001,"jump anchored "+i);
                if(i>1) continue;
                using(var reference=new System.Drawing.Bitmap(args[i+1]))
                {
                    ScanResult seen=MapScan.Read(reference);
                    Vector line=flight.B.Value-flight.A.Value; line.Normalize();
                    double error=Math.Max(Math.Abs(Vector.CrossProduct(seen.Start.Value-flight.A.Value,line)),
                        Math.Abs(Vector.CrossProduct(seen.End.Value-flight.A.Value,line)));
                    Console.WriteLine("Grid {0:F2}px, measured route deviation {1:F2}px",view.Side/8,error);
                    Assert(error<2.8 && Vector.Multiply(line,seen.End.Value-seen.Start.Value)>0,"line follows direction");
                }
                Grid host=new Grid();
                host.Children.Add(new Image{Source=new BitmapImage(new Uri(Path.GetFullPath(args[i+1]))),Stretch=Stretch.Fill});
                host.Children.Add(new Chart(flight,false){SourceWidth=1920,SourceHeight=1080});
                Render(host,1920,1080,"follow-"+i);
            }
            reader.ReadPixels(frames[0]); flight.Follow(reader.Locate(flight.View));
            Assert((flight.A.Value-a).Length<.001 && (flight.B.Value-b).Length<.001 && (flight.Target.Value-t).Length<.001,"return without drift");
            // Positions of A and B read off the old overlay in the user's final example.
            Flight regression=new Flight();
            regression.Use(new ScanResult{Position=flight.View,Offset=new Vector(420,0),DirectionKnown=true,
                Start=new P(1096,96),End=new P(820,905)});
            using(var screenshot=new System.Drawing.Bitmap(args[args.Length-1]))
            {
                var observedLine=MapScan.Read(screenshot);
                Assert(observedLine.HasLine && regression.Follow(observedLine.Position),"zoomed example");
                Vector v=regression.B.Value-regression.A.Value; v.Normalize();
                double err=Math.Max(Math.Abs(Vector.CrossProduct(observedLine.Start.Value-regression.A.Value,v)),
                    Math.Abs(Vector.CrossProduct(observedLine.End.Value-regression.A.Value,v)));
                Console.WriteLine("New user screenshot: max perpendicular separation {0:F2}px",err);
                Assert(err<3.5,"old A and B projected onto red route");
            }
            var watch=new MapWatch { Foreground=()=>IntPtr.Zero };
            var loop=new DispatcherFrame();
            int observed=0,reported=0;
            var wall=new System.Diagnostics.Stopwatch();
            var times=new System.Collections.Generic.List<double>();
            watch.Sample=delegate(System.Drawing.Rectangle area,Placement prev)
            {
                var sw=System.Diagnostics.Stopwatch.StartNew();
                reader.ReadPixels(frames[observed++%frames.Count]);
                var current=reader.Locate(prev);
                times.Add(sw.Elapsed.TotalMilliseconds);
                return current;
            };
            watch.Changed=delegate(Placement found)
            {
                if(found!=null && flight.Follow(found)) reported++;
                if(reported>=120 || observed>140) { watch.Stop(); loop.Continue=false; }
            };
            watch.Ended=delegate{ loop.Continue=false; };
            wall.Start(); watch.Start(new System.Drawing.Rectangle(0,0,1920,1080),null);
            Dispatcher.PushFrame(loop); wall.Stop(); watch.Stop();
            times.Sort();
            Console.WriteLine("{0} updates in {1:F2}s; test frames/s {2:F1}; CPU median {3:F1}ms p95 {4:F1}ms",reported,wall.Elapsed.TotalSeconds,reported/wall.Elapsed.TotalSeconds,times[times.Count/2],times[(int)(.95*times.Count)]);
            foreach(var f in frames) f.Dispose();
            Assert(reported==120,"replay finished");
        }
        // Test-only pipe from tests/video.py. Center a square using each video's dimensions.
        static ScanResult Frame(string file)
        {
            using(var b=new System.Drawing.Bitmap(file)) return MapScan.Read(b);
        }
        static void SmallMaps(string dir)
        {
            var f=new Flight();
            var san=Frame(Path.Combine(dir,"sanhok-full.png"));
            var kar=Frame(Path.Combine(dir,"karakin-full.png"));
            Assert(san.Position!=null && san.Position.Map.Id=="sanhok" && Near(san.Kilometre,270)
                && san.DirectionKnown && san.Start.Value.Y>san.End.Value.Y,"Sanhok full");
            var retry=new Flight();
            retry.Use(Frame(Path.Combine(dir,"sanhok-zoom.png")));
            retry.Take(Hotkey.Landing,new P(1068,172));
            retry.Take(Hotkey.Measure,new P(313,593));
            Assert(retry.Pending && retry.Answer==null,"Sanhok needs direction");
            retry.ConfirmDirection(kar);
            Assert(retry.Pending && retry.View.Map==san.Position.Map,"ignore another map");
            retry.ConfirmDirection(new ScanResult{Position=san.Position,Offset=san.Offset,
                Start=new P(800,200),End=new P(900,650),DirectionKnown=true});
            Assert(retry.Pending && retry.MeasureCount==1,"ignore unrelated line");
            retry.ConfirmDirection(san);
            Assert(!retry.Pending && retry.Answer!=null && retry.MeasureCount==1 &&
                retry.B.Value.Y<retry.A.Value.Y && (retry.Target.Value-new P(940,516)).Length<4,
                "Sanhok real crop to full retry");
            Console.WriteLine("Sanhok crop to full OK: correct direction, retained points, rejected other map and line");
            Assert(kar.Position!=null && kar.Position.Map.Id=="karakin" && Near(kar.Kilometre,540)
                && kar.DirectionKnown && kar.Start.Value.X<kar.End.Value.X,"Karakin full");
            f.Use(san);
            f.Take(7,new P(940,516));
            Assert(f.Answer.ReachesCircle && Near(f.Answer.RadiusPixels,216),"Sanhok 800 m");
            f.Rescan(kar);
            f.Take(7,new P(960,540));
            Assert(f.Answer.ReachesCircle && Near(f.Answer.RadiusPixels,324)
                && Near((f.Answer.Jump-f.Target.Value).Length,324),"Karakin 600 m");
            Console.WriteLine("Small maps full OK: Sanhok 270 px/km, Karakin 540 px/km; both directions detected");
            // The four zoomed Karakin frames are a different flight from karakin-full.
            // Measure against independent red stripe centres in each supplied frame.
            string[] names={"sanhok-zoom","karakin-1","karakin-2","karakin-3","karakin-4"};
            P[] p={new P(511.5,50),new P(943.5,150),new P(337,50),new P(1214.5,100),new P(1046,50)};
            P[] q={new P(182.5,950),new P(1029.5,1000),new P(439,1050),new P(1291,850),new P(1143,1000)};
            double[] zoom={4,2.102,4,8,16};
            f.Rescan(san);
            f.Take(7,new P(940,516));
            f.Take(3,new P(960,540)); f.Take(3,new P(1041,540)); f.Take(3,new P(1041,648));
            MapScan watch=null;
            ScanResult first=null;
            P target=new P(),jump=new P();
            foreach(int i in new[]{0,1,2,3,4,3,2,1})
            using(var b=new System.Drawing.Bitmap(Path.Combine(dir,names[i]+".png")))
            using(var square=b.Clone(new System.Drawing.Rectangle(420,0,1080,1080),System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                ScanResult read=MapScan.Read(b);
                Assert(read.Position!=null && read.Position.Map==(i==0?san:kar).Position.Map &&
                    read.HasLine && !read.DirectionKnown,"cropped F6 "+names[i]);
                if(i==1 && first==null)
                {
                    first=read; f.Rescan(first);
                    Assert(f.MeasureCount==0 && f.Pending,"new flight awaiting direction");
                    f.Pending=false;
                    f.Take(7,new P(970,510));
                    f.Take(3,new P(800,400)); f.Take(3,new P(800+300*f.Scale,400));
                    f.Take(3,new P(800+300*f.Scale,400+400*f.Scale));
                    target=f.Target.Value; jump=f.Answer.Jump;
                }
                if(watch==null) watch=new MapScan(square,true);
                else watch.ReadPixels(square);
                Placement view=watch.Locate(f.View);
                Assert(f.Follow(view) && Math.Abs(view.Side/1080-zoom[i])<.04,"watch "+names[i]);
                // Use nominal 100 m pitch measured on the screenshots, independent of the model.
                double step=new[]{108.0,113.5,216.0,432.0,864.0}[i];
                var ruler=new Flight(); ruler.Use(read);
                ruler.Take(3,new P(480,100)); ruler.Take(3,new P(480+step,100));
                ruler.Take(3,new P(480+step,100+step));
                Assert(Math.Abs(ruler.DirectMeters-Math.Sqrt(20000))<1 &&
                    Math.Abs(ruler.PathMeters-200)<1,"two minor cells "+names[i]);
                Vector axis=f.B.Value-f.A.Value; axis.Normalize();
                double error=Math.Max(Math.Abs(Vector.CrossProduct(p[i]-f.A.Value,axis)),
                    Math.Abs(Vector.CrossProduct(q[i]-f.A.Value,axis)));
                Console.WriteLine("Tracking {0} zoom={1:F3} deviation={2:F2}px radius={3}m",names[i],view.Side/1080,error,f.Answer.Radius);
                Assert(error<3,"route error "+names[i]);
                if(i==0) Assert((f.Target.Value-new P(1067,172)).Length<5,"Bootcamp landmark");
                Assert(Near(f.DirectMeters,500) && Near(f.PathMeters,700),"cross-zoom ruler");
                Assert(f.Answer!=null && f.Answer.ReachesCircle &&
                    Near((f.Answer.Jump-f.Target.Value).Length/f.Scale,i==0 ? 800 : 600),"entry distance");
                f.Rescan(read);
                Assert(f.MeasureCount==3 && f.Answer!=null,"rescan keeps flight");
                if(i==0)
                {
                    f.Rescan(san);
                    Assert((f.Target.Value-new P(940,516)).Length<.001,"Sanhok return");
                }
            }
            Assert((f.Target.Value-target).Length<.001 && (f.Answer.Jump-jump).Length<.001,"Karakin return");
            f.Rescan(kar);
            Assert(f.MeasureCount==0 && !f.Target.HasValue,"different Karakin flight");
            Console.WriteLine("Small maps round trips OK");
        }
        private static void VideoTest(bool lobby=false)
        {
            using(var input=new BinaryReader(Console.OpenStandardInput()))
            {
                int side=input.ReadInt32();
                Assert(side>=480 && side<=4320,"video height");
                int bytes=checked(side*side*4);
                byte[] buffer=new byte[bytes];
                var m=new Flight();
                MapScan scan=null;
                int total=0, lost=0, peak=0, recoveries=0, gated=0, candidates=0, displayed=0, beeps=0;
                m.Plane.SoundEnabled=false;
                m.Plane.Clock=()=>0;
                m.Plane.OnBeep=(r,n)=>beeps++;
                bool returned=false;
                double topZoom=0;
                int peakScaleChecks=0;
                using(var image=new System.Drawing.Bitmap(side,side,System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                for(;;)
                {
                    double time=input.ReadDouble();
                    if(time<0) break;
                    int n=0;
                    while(n<bytes)
                    {
                        int read=input.Read(buffer,n,bytes-n);
                        if(read==0) throw new EndOfStreamException();
                        n+=read;
                    }
                    var pixels=image.LockBits(new System.Drawing.Rectangle(0,0,side,side),
                        System.Drawing.Imaging.ImageLockMode.WriteOnly,System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    try { Marshal.Copy(buffer,0,pixels.Scan0,bytes); }
                    finally { image.UnlockBits(pixels); }
                    if(scan==null) scan=new MapScan(image,true);
                    else scan.ReadPixels(image);
                    Placement view=scan.Locate(m.View);
                    total++;
                    if(lobby)
                    {
                        if(view==null) { lost++; continue; }
                        if(!m.Plane.HasTargets)
                        {
                            var result=MapScan.Read(image);
                            if(!result.HasLine || result.Position==null || !result.DirectionKnown) continue;
                            m.Use(result);
                            m.Take(Hotkey.Landing,result.Start.Value+(result.End.Value-result.Start.Value)*.7);
                            Console.WriteLine("Lobby route at {0:F2}s {1} -> {2}",time,result.Start,result.End);
                        }
                        PlaneTracker.ScanContext context;
                        Assert(m.Plane.BeginScan(time,out context),"preflight scan prematurely stopped");
                        var raw=PlaneScan.ReadBigMap(image,view,new Vector(),context.Origin,context.Direction,context.Prior);
                        if(raw!=null) candidates++;
                        if(PlaneScan.HasLobbyCountdown(image))
                        {
                            gated++;
                            m.Plane.LobbySeen(context,time);
                        }
                        else m.Plane.CommitScan(context,time,raw);
                        if(m.Plane.Step(time,true).Locked) displayed++;
                        continue;
                    }
                    if(view==null)
                    {
                        lost++;
                        m.Reacquiring=true;
                        continue;
                    }
                    Assert(view.Map.Id=="erangel","video map");
                    if(m.View==null)
                    {
                        Assert(Math.Abs(view.Side-side)<5,"start full map");
                        m.Use(new ScanResult{Position=view});
                        double k=side/8000.0;
                        P a=new P(side*.50,side*.71);
                        m.Take(3,a); m.Take(3,a+new Vector(k*300,0)); m.Take(3,a+new Vector(k*300,k*400));
                    }
                    if(m.Reacquiring) recoveries++;
                    Assert(m.Follow(view),"reproject");
                    Assert(Near(m.DirectMeters,500) && Near(m.PathMeters,700),"500 / 700 video");
                    Assert((m.MeasurePoint(2)-view.Pin(new P(.5375,.76))).Length<.01,"video endpoint");
                    topZoom=Math.Max(topZoom,view.Side/side);
                    if(view.Side>side*15.9) peak++;
                    if(time>22.3 && side==1076)
                    {
                        // This clip's final grid has 216 pixels per 100 m. Treat it as
                        // independent ground truth only in this regression test.
                        var check=new Flight();
                        check.Use(new ScanResult{Position=view});
                        check.Take(3,new P(120,80)); check.Take(3,new P(768,80)); check.Take(3,new P(768,944));
                        Assert(Math.Abs(check.DirectMeters-500)<2 && Math.Abs(check.PathMeters-700)<2,"video final scale");
                        peakScaleChecks++;
                    }
                    if(peak>0 && time>13 && view.Side==side) returned=true;
                }
                if(lobby)
                {
                    Console.WriteLine("Lobby clip: frames={0} located={1} HUD={2} raw={3} visible={4} sounds={5}",
                        total,total-lost,gated,candidates,displayed,beeps);
                    Assert(total>80 && gated>40 && displayed==0 && beeps==0,"preflight suppression");
                    return;
                }
                Console.WriteLine("Video frames={0}, located={1}, withheld={2}, recoveries={3}, peak={4:F2}x, peak frames={5}, full return={6}, 500 / 700 m",total,total-lost,lost,recoveries,topZoom,peak,returned);
                Console.WriteLine("Final grid 216 px/100m: {0} video checks within 2 m",peakScaleChecks);
                Assert(peak>0 && returned && recoveries>0 && peakScaleChecks>0,"video coverage");
            }
        }
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                Program.Prepare();
                MathTests();
                Application application=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                MainPanel app=new MainPanel(null);
                application.MainWindow=app.Home;
                if(args.Length==2 && args[0]=="--stability")
                {
                    StabilityChecks.Run(args[1]);
                    app.Home.Close();
                }
                else if(args.Length==0 || (args.Length==1 && args[0]=="--offline-model"))
                {
                    MapScan.CheckRidgeTable();
                    PlaneTests(); EarlyTests(app); KeyTests(); ChartTests(); Preview(app);
                    var localPanel=new MainPanel();
                    Console.WriteLine("Local scan/target/wake: "+localPanel.Get<TextBlock>("Key6").Text+"/"+
                        localPanel.Get<TextBlock>("Key7").Text+"/"+localPanel.Get<TextBlock>("Key9").Text);
                    Assert(localPanel.State.DynamicOptimal,"airport on");
                    localPanel.Home.Close();
                    using(var output=new StreamWriter("airport-curve.csv"))
                    {
                        output.WriteLine("d,airport,display");
                        for(int d=400;d<=800;d++) output.WriteLine(d+","+Result.AirportRadius(d)+","+Result.OptimalRadius(d));
                    }
                    app.Home.Close();
                }
                else if(args.Length>1 && args[0]=="--outside")
                {
                    for(int i=1;i<args.Length;i++)
                    using(var b=new System.Drawing.Bitmap(args[i]))
                    {
                        var scan=MapScan.Read(b);
                        Console.WriteLine("Outside frame {0}: terrain={1}, line={2}",i,scan.Position!=null,scan.HasLine);
                        Assert(scan.Position==null,"no game map in lobby or desktop");
                    }
                    app.Home.Close();
                }
                else if(args.Length==1 && args[0]=="--lobby-video") { VideoTest(true); app.Home.Close(); }
                else if(args.Length==1 && args[0]=="--video") { VideoTest(); app.Home.Close(); }
                else if(args.Length==2 && args[0]=="--plane-video") { PlaneVideoCheck(args[1]); app.Home.Close(); }
                else if (args.Length==2 && args[0]=="--sample") { Sample(args[1]); app.Home.Close(); }
                else if(args.Length==2 && args[0]=="--small") { SmallMaps(args[1]); app.Home.Close(); }
                else if(args.Length==2 && args[0]=="--map") { ScanTests(args[1]); app.Home.Close(); }
                else if(args.Length>1 && args[0]=="--sequence") { RoomTests(args); app.Home.Close(); }
                else if(args.Length>1 && args[0]=="--follow") { FollowTests(args); app.Home.Close(); }
                else if (args.Length==1 && args[0]=="--desktop") Desktop(app);
                else if(args.Length==1 && args[0]=="--hotkeys") { HiddenKeys(); app.Home.Close(); }
                else throw new ArgumentException("Unknown check invocation");
                application.Shutdown();
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
