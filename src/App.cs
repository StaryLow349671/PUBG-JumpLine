using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using Screen = System.Windows.Forms.Screen;

[assembly: AssemblyTitle("航线尺 · JumpLine")]
[assembly: AssemblyDescription("自动识别地图网格和航向的跳点计算工具")]
[assembly: AssemblyProduct("JumpLine")]
[assembly: AssemblyVersion("1.2.3.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace JumpLine
{
    internal sealed partial class MainPanel
    {
        internal readonly Window Home;
        internal readonly Chart Practice;
        internal readonly Flight State = new Flight();
        internal readonly Overlay Layer;
        internal readonly RoomMode Rooms=new RoomMode();
        internal ShortcutSet Keys;
        private HwndSource source;
        internal bool Active;
        private bool started, wakeArmed;
        private readonly string initial;
        internal T Get<T>(string name) where T : FrameworkElement { return (T)Home.FindName(name); }
        private TextBlock Text(string name) { return Get<TextBlock>(name); }
        private RadioButton Option(string name) { return Get<RadioButton>(name); }
        internal MainPanel() : this(System.IO.Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"JumpLine","keys.cfg")) {}
        internal MainPanel(string settingsFile)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Home = (Window)XamlReader.Load(s);
            Rect space = SystemParameters.WorkArea;
            double ratio = Math.Min(1, Math.Min((space.Width-16)/Home.Width,(space.Height-16)/Home.Height));
            Home.Width *= ratio; Home.Height *= ratio;
            initial=Text("Status").Text;
            Layer = new Overlay(State);
            Layer.TrackingClosed=delegate { if(Active) Keys.Release(true); };
            Rooms.Ended=delegate { if(Active) Keys.Release(true); };
            Practice = new Chart(new Flight(),true);
            Get<Grid>("PracticeHost").Children.Add(Practice);
            Practice.Updated=RefreshDemo;
            Practice.DemoReset();
            Get<Button>("Restore").Click += delegate { Practice.DemoReset(); };
            Get<Button>("Reverse").Click += delegate { Practice.Model.Take(Hotkey.Reverse,new Point()); Practice.Refresh(); };
            Get<Button>("More").Click+=delegate { ShowPage("Details"); };
            Get<Button>("Back").Click+=delegate { ShowPage("Shortcuts"); };
            Get<Button>("Try").Click+=delegate { ShowPage("Demo"); };
            Get<Button>("EndDemo").Click+=delegate { ShowPage("Details"); };
            Get<Button>("Start").Click += delegate { Enter(); };
            SetupEditor(settingsFile);
            Home.SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(Home).Handle;
                Keys = new ShortcutSet(hwnd);
                source = HwndSource.FromHwnd(hwnd);
                source.AddHook(Receive);
                int dark=0;
                Native.DwmSetWindowAttribute(hwnd,20,ref dark,4);
            };
            Home.StateChanged += delegate
            {
                if (Home.WindowState!=WindowState.Minimized && Active) Pause();
            };
            Home.Closing += delegate
            {
                if (Keys!=null) Keys.Release(false);
                if (source!=null) source.RemoveHook(Receive);
                Active=false;
                Rooms.Close();
                Layer.Close();
            };
        }
        private void RefreshDemo()
        {
            Result r=Practice.Model.Answer;
            Brush color=r.ReachesCircle ? Ink.Color("#08775B") : Ink.Color("#AB4800");
            Get<Ellipse>("Dot").Fill=color;
            Text("ResultTitle").Foreground=color;
            Text("ResultTitle").Text=r.Caption+"   "+r.JumpText;
            Text("Nearest").Text=r.ReachesCircle ? "航线最近距离   "+r.Meters(r.MinMeters) : "未进入 "+r.Radius+" m 范围";
        }
        internal void ShowPage(string name)
        {
            foreach(string page in new[]{"Shortcuts","Details","Demo","Editor"})
                Get<Grid>(page).Visibility=page==name ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("Start").IsDefault=name=="Shortcuts";
        }
        private void Enter()
        {
            if (Active) return;
            Keys.Bindings=currentKeys;
            string problem=Keys.Claim();
            if (problem!=null) { Conflict(problem); return; }
            System.Drawing.Point p;
            Native.GetCursorPos(out p);
            Layer.SetMonitor(Screen.FromPoint(p).Bounds);
            bool resume=started;
            started=Active=true;
            wakeArmed=false;
            Home.WindowState=WindowState.Minimized;
            if(resume) Layer.Recognize(Layer.Area);
            else Layer.Present();
        }
        private void Pause()
        {
            Active=false;
            Rooms.Stop();
            Layer.Conceal();
            Get<Button>("Start").Content="继续悬浮";
            ArmWake();
        }
        private void ArmWake()
        {
            if(!started || Active || Keys==null) return;
            wakeArmed=false;
            Keys.Release(false);
            if(draft!=null) return;
            Keys.Bindings=currentKeys;
            wakeArmed=Keys.Claim(true)==null;
            string label=currentKeys.Label(Hotkey.Toggle);
            Text("Status").Text=wakeArmed ? "后台待命 · "+label+" 唤回并识别地图" :
                label+" 已被占用，请修改唤回键";
        }
        private void Conflict(string key)
        {
            if (Active) Pause();
            else ArmWake();
            Home.WindowState=WindowState.Normal;
            Home.Activate();
            MessageBox.Show(Home,key+" 已被占用。请先退出旧版航线尺，或在「键位设置」中修改快捷键。","无法开启悬浮",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        internal IntPtr Receive(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if (Active && msg==0x007e)
            {
                // Resolution switches between lobby and game should not restore Home.
                // Keep map-space records until the next scan identifies the map.
                Rooms.Stop();
                Layer.Conceal();
                Keys.Release(true);
            }
            if (msg!=Native.WmHotkey) return IntPtr.Zero;
            int key=wp.ToInt32();
            if(!Active)
            {
                if(wakeArmed && key==Hotkey.Toggle)
                {
                    handled=true;
                    Enter();
                }
                return IntPtr.Zero;
            }
            handled=true;
            if(key==Hotkey.Rooms)
            {
                if(Rooms.Running) { Rooms.Stop(); return IntPtr.Zero; }
                System.Drawing.Point cursor;
                if(!Native.GetCursorPos(out cursor)) return IntPtr.Zero;
                Layer.Conceal();
                Keys.Release(true);
                Rooms.Start(Screen.FromPoint(cursor).Bounds);
            }
            else if(key==Hotkey.Scan)
            {
                System.Drawing.Point cursor;
                if(!Native.GetCursorPos(out cursor)) return IntPtr.Zero;
                Rooms.Stop();
                string error=Keys.Claim();
                if(error!=null) { Conflict(error); return IntPtr.Zero; }
                Layer.Recognize(Screen.FromPoint(cursor).Bounds);
            }
            else if (key==Hotkey.Toggle)
            {
                Rooms.Stop();
                if (Layer.IsVisible)
                {
                    Layer.Conceal();
                    Keys.Release(true);
                }
                else
                {
                    string error=Keys.Claim();
                    if (error!=null) Conflict(error);
                    else
                    {
                        System.Drawing.Point cursor;
                        Layer.Recognize(Native.GetCursorPos(out cursor) ? Screen.FromPoint(cursor).Bounds : Layer.Area);
                    }
                }
            }
            else if (Layer.IsVisible)
            {
                System.Drawing.Point p;
                if (Native.GetCursorPos(out p)) Layer.RouteKey(key,p);
            }
            return IntPtr.Zero;
        }
    }
    internal static class Program
    {
        internal static void Prepare()
        {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
        }
        [STAThread]
        public static void Main()
        {
            bool first;
            using (Mutex mutex = new Mutex(true,@"Local\JumpLineAuto_v11",out first))
            {
                if (!first)
                {
                    MessageBox.Show("航线尺正在运行。单击任务栏中的航线尺图标可返回主窗口。","航线尺");
                    return;
                }
                try
                {
                    Prepare();
                    Application app=new Application();
                    app.ShutdownMode=ShutdownMode.OnMainWindowClose;
                    MainPanel panel=new MainPanel();
                    app.Run(panel.Home);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.GetBaseException().Message,"航线尺",MessageBoxButton.OK,MessageBoxImage.Error);
                }
            }
        }
    }
}
