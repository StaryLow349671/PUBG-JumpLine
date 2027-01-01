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

[assembly: AssemblyTitle("航线尺 · 提前跳实验版 02")]
[assembly: AssemblyDescription("自动识别地图网格和航向的跳点计算工具")]
[assembly: AssemblyProduct("JumpLine · 提前跳实验版")]
[assembly: AssemblyVersion("1.3.1.2")]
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
        internal readonly MinimapWatch MiniWatch;
        internal readonly CountdownBar Bar;
        private readonly System.Windows.Threading.DispatcherTimer planeTick=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(100) };
        internal ShortcutSet Keys;
        private HwndSource source;
        internal bool Active;
        internal Func<IntPtr> GameForeground=Native.GameForeground;
        internal IntPtr GameWindow;
        private bool OnGame()
        {
            return Active && GameWindow!=IntPtr.Zero && GameForeground()==GameWindow;
        }
        private bool SyncFocus()
        {
            IntPtr next=GameForeground();
            if(next==GameWindow) return next!=IntPtr.Zero;
            GameWindow=next;
            MiniWatch.Stop();
            Bar.Conceal();
            Rooms.Stop();
            Layer.Conceal();
            Keys.Release(false);
            if(next==IntPtr.Zero) return false;
            Layer.SetMonitor(Screen.FromHandle(next).Bounds);
            // Advance past cues missed while another application was in front.
            State.Plane.SkipPastCues(State.Plane.Clock());
            string error=Keys.Claim(false,true);
            if(error!=null) { Conflict(error); return false; }
            return true;
        }
        private bool started, wakeArmed, closing;
        private static void Quiet(Action step) { try { step(); } catch { } }
        internal void ShutdownPanel()
        {
            if (closing) return;
            closing=true;
            Active=false;
            wakeArmed=false;
            GameWindow=IntPtr.Zero;
            Quiet(planeTick.Stop);
            Quiet(MiniWatch.Dispose);
            Quiet(delegate { if (Keys!=null) Keys.Release(false); });
            Quiet(delegate { if (source!=null) { source.RemoveHook(Receive); source=null; } });
            Quiet(Bar.Close);
            Quiet(Rooms.Close);
            Quiet(Layer.Close);
            Quiet(State.Plane.Dispose);
        }
        private readonly string initial;
        internal T Get<T>(string name) where T : FrameworkElement { return (T)Home.FindName(name); }
        private TextBlock Text(string name) { return Get<TextBlock>(name); }
        private RadioButton Option(string name) { return Get<RadioButton>(name); }
        internal MainPanel() : this(System.IO.Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"JumpLine","keys.cfg"),true) {}
        internal MainPanel(string settingsFile,bool isolated=false)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Home = (Window)XamlReader.Load(s);
            Rect space = SystemParameters.WorkArea;
            double ratio = Math.Min(1, Math.Min((space.Width-16)/Home.Width,(space.Height-16)/Home.Height));
            Home.Width *= ratio; Home.Height *= ratio;
            initial=Text("Status").Text;
            Layer = new Overlay(State) { CanShow=OnGame };
            Bar = new CountdownBar();
            MiniWatch = new MinimapWatch(State.Plane);
            planeTick.Tick += delegate { StepPlane(); };
            Layer.TrackingClosed=delegate { if(!closing && Active) { Keys.Release(true); StepPlane(); } };
            Rooms.Ended=delegate { if(!closing && Active) Keys.Release(true); };
            Practice = new Chart(new Flight { DynamicOptimal=true },true);
            Get<Grid>("PracticeHost").Children.Add(Practice);
            Practice.Updated=RefreshDemo;
            var optBox=Get<CheckBox>("DynamicOpt");
            var earlyBox=Get<CheckBox>("EarlyJump");
            State.DynamicOptimal=Practice.Model.DynamicOptimal=optBox.IsChecked==true;
            State.EarlyJump=Practice.Model.EarlyJump=earlyBox.IsChecked==true && State.DynamicOptimal;
            Practice.DemoReset();
            RoutedEventHandler syncOpt=delegate
            {
                bool on=optBox.IsChecked==true;
                State.DynamicOptimal=on;
                Practice.Model.DynamicOptimal=on;
                earlyBox.IsEnabled=on;
                State.EarlyJump=Practice.Model.EarlyJump=on && earlyBox.IsChecked==true;
                State.Plane.Sync(State);
                Practice.Refresh();
                if(Layer.IsVisible) Layer.Canvas.Refresh();
            };
            optBox.Checked+=syncOpt;
            optBox.Unchecked+=syncOpt;
            earlyBox.Checked+=syncOpt;
            earlyBox.Unchecked+=syncOpt;
            Get<Button>("Restore").Click += delegate { Practice.DemoReset(); };
            Get<Button>("More").Click+=delegate { ShowPage("Details"); };
            Get<Button>("Back").Click+=delegate { ShowPage("Shortcuts"); };
            Get<Button>("Try").Click+=delegate { ShowPage("Demo"); };
            Get<Button>("EndDemo").Click+=delegate { ShowPage("Details"); };
            Get<Button>("Start").Click += delegate { Enter(); };
            SetupEditor(settingsFile,isolated);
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
                if (!closing && Home.WindowState!=WindowState.Minimized && Active) Pause();
            };
            Home.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                e.Cancel=false;
                ShutdownPanel();
            };
        }
        private bool planeWasVisible, barHidden;
        private double lastPaint;
        private void StepPlane()
        {
            if(closing) return;
            if(!Active || !SyncFocus() || Rooms.Running)
            {
                MiniWatch.Stop();
                Bar.Conceal();
                return;
            }
            double now=State.Plane.Clock();
            bool need=State.Plane.NeedsTracking(now);
            if(!need || Layer.IsVisible) barHidden=false;
            if(!Layer.IsVisible)
            {
                string error=Keys.CountdownControls(need);
                if(error!=null) { Conflict(error); return; }
            }
            var snap=State.Plane.Step(now,need);
            // Poll near the sound edges without redrawing the map at audio rate.
            bool urgent=need && snap.Locked && snap.SingleEta<=3.4 && snap.SingleEta>-.2;
            planeTick.Interval=TimeSpan.FromMilliseconds(urgent ? 20 : 100);
            if(urgent && now-lastPaint<.08 && snap.SingleEta>PlaneTracker.ArrivalLead) return;
            lastPaint=now;
            if(Layer.IsVisible)
            {
                MiniWatch.Stop();
                Bar.Conceal();
                bool showPlane=snap.HasTargets && snap.Locked;
                if(showPlane || planeWasVisible) Layer.Canvas.Refresh();
                planeWasVisible=showPlane;
                return;
            }
            if(need) MiniWatch.Start(Layer.Area,GameWindow);
            else MiniWatch.Stop();
            if(need && snap.Locked && !barHidden)
                Bar.UpdateBar(Layer.Area,Layer.Canvas.Corner,snap);
            else Bar.Conceal();
        }
        private void RefreshDemo()
        {
            Result r=Practice.Model.Answer;
            Brush color=r.ReachesCircle ? Ink.Color("#08775B") : Ink.Color("#AB4800");
            Get<Ellipse>("Dot").Fill=color;
            Text("ResultTitle").Foreground=color;
            Text("ResultTitle").Text=r.Caption+"   "+r.JumpText;
            Text("Nearest").Text=!r.ReachesCircle ? "未进入 "+r.Radius+" m 范围" :
                r.Early!=null ? "垂距 "+r.Meters(r.MinMeters)+" · "+r.Early.ShortHint :
                r.IsOptimal ? "垂距 "+r.Meters(r.MinMeters)+" · "+r.AngleDeg.ToString("0")+"° · 巡航 ~"+r.CruiseKmh+" km/h" :
                "航线最近距离   "+r.Meters(r.MinMeters);
        }
        internal void ShowPage(string name)
        {
            foreach(string page in new[]{"Shortcuts","Details","Demo","Editor"})
                Get<Grid>(page).Visibility=page==name ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("Start").IsDefault=name=="Shortcuts";
        }
        private void Enter()
        {
            if (closing || Active) return;
            Keys.Bindings=currentKeys;
            Keys.Release(false);
            bool resume=started;
            started=Active=true;
            wakeArmed=false;
            State.Plane.PrepareAudio();
            planeTick.Start();
            Home.WindowState=WindowState.Minimized;
            if(SyncFocus() && resume) ScanGame();
        }
        private void ScanGame()
        {
            barHidden=false;
            Rooms.Stop();
            MiniWatch.Stop();
            Bar.Conceal();
            string error=Keys.Claim();
            if(error!=null) { Conflict(error); return; }
            Layer.Recognize(Screen.FromHandle(GameWindow).Bounds);
        }
        private void Pause()
        {
            if (closing) return;
            Active=false;
            GameWindow=IntPtr.Zero;
            planeTick.Stop();
            MiniWatch.Stop();
            Bar.Conceal();
            Rooms.Stop();
            Layer.Conceal();
            Get<Button>("Start").Content="继续悬浮";
            ArmWake();
        }
        private void ArmWake()
        {
            if(closing || !started || Active || Keys==null) return;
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
            MessageBox.Show(Home,key+" 已被占用。请先释放冲突键，或在键位设置中改键。","无法开启悬浮",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        internal IntPtr Receive(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if (closing) return IntPtr.Zero;
            if (Active && msg==0x007e)
            {
                // Resolution switches between lobby and game should not restore Home.
                // Keep map-space records until the next scan identifies the map.
                MiniWatch.Stop();
                Bar.Conceal();
                State.Plane.CachedMinimap=System.Drawing.Rectangle.Empty;
                if(GameWindow!=IntPtr.Zero) Layer.SetMonitor(Screen.FromHandle(GameWindow).Bounds);
                Rooms.Stop();
                Layer.Conceal();
                Keys.Release(true);
            }
            if (msg!=Native.WmHotkey) return IntPtr.Zero;
            int key=wp.ToInt32();
            if(!Active)
            {
                if(wakeArmed && key==Hotkey.Toggle && GameForeground()!=IntPtr.Zero)
                {
                    handled=true;
                    Enter();
                }
                return IntPtr.Zero;
            }
            handled=true;
            if(!SyncFocus()) return IntPtr.Zero;
            if(key==Hotkey.Rooms)
            {
                if(Rooms.Running) { Rooms.Stop(); return IntPtr.Zero; }
                Layer.Conceal();
                MiniWatch.Stop();
                Bar.Conceal();
                Keys.Release(true);
                Rooms.Start(Screen.FromHandle(GameWindow).Bounds);
            }
            else if(key==Hotkey.Scan) ScanGame();
            else if (key==Hotkey.Toggle)
            {
                Rooms.Stop();
                if (Layer.IsVisible)
                {
                    Layer.Conceal();
                    Keys.Release(true);
                    StepPlane();
                }
                else if((Bar.IsVisible || barHidden) && State.Plane.NeedsTracking(State.Plane.Clock()))
                {
                    // Hiding the strip is visual only. Clear cancels the cue and audio.
                    barHidden=!barHidden;
                    if(barHidden) Bar.Conceal();
                    else { lastPaint=double.NegativeInfinity; StepPlane(); }
                }
                else ScanGame();
            }
            else if(!Layer.IsVisible && !Rooms.Running && State.Plane.HasTargets)
            {
                if(key==Hotkey.Clear)
                {
                    State.Take(Hotkey.Clear,new Point());
                    StepPlane();
                }
                else if(key==Hotkey.MoveHud)
                {
                    Layer.Canvas.Corner=(Layer.Canvas.Corner+1)%4;
                    lastPaint=double.NegativeInfinity;
                    StepPlane();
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
    internal sealed class SingleInstanceLock : IDisposable
    {
        private Mutex mutex;
        private bool owned;
        internal bool Acquired { get { return owned; } }
        internal SingleInstanceLock(string name,int waitMs)
        {
            mutex=new Mutex(false,name);
            try { owned=mutex.WaitOne(waitMs,false); }
            catch(AbandonedMutexException) { owned=true; }
            if(!owned) Dispose();
        }
        public void Dispose()
        {
            if(owned && mutex!=null)
            {
                owned=false;
                try { mutex.ReleaseMutex(); } catch { }
            }
            if(mutex!=null)
            {
                try { mutex.Close(); } catch { }
                mutex=null;
            }
        }
    }
    internal static class Program
    {
        internal const string MutexName=@"Local\JumpLineTrial_v123";
        // Normal close returns from app.Run long before this; only a stalled dispatcher reaches it.
        private const int ExitGraceMs=3000;
        internal static void Prepare()
        {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
        }
        [STAThread]
        public static void Main()
        {
            int exitCode=0;
            using (var guard = new SingleInstanceLock(MutexName,800))
            {
                if (!guard.Acquired)
                {
                    // Do not put a modal dialog over the game when the user accidentally launches a second copy.
                    if (Native.GameForeground()==IntPtr.Zero)
                    {
                        Native.FocusExistingInstance();
                        MessageBox.Show("航线尺已在运行。请点击当前运行窗口右上角的 × 退出后再打开新版。","航线尺");
                    }
                    return;
                }
                try
                {
                    Prepare();
                    Application app=new Application();
                    app.ShutdownMode=ShutdownMode.OnMainWindowClose;
                    MainPanel panel=new MainPanel();
                    panel.Home.Closing += delegate { guard.Dispose(); };
                    panel.Home.Closed += delegate
                    {
                        guard.Dispose();
                        var exitWatch = new Thread(() =>
                        {
                            Thread.Sleep(ExitGraceMs);
                            Environment.Exit(0);
                        }) { IsBackground=true };
                        exitWatch.Start();
                        if (app.Dispatcher!=null && !app.Dispatcher.HasShutdownStarted)
                            app.Dispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Send);
                    };
                    app.Run(panel.Home);
                    guard.Dispose();
                }
                catch (Exception ex)
                {
                    guard.Dispose();
                    exitCode=1;
                    MessageBox.Show(ex.GetBaseException().Message,"航线尺",MessageBoxButton.OK,MessageBoxImage.Error);
                }
            }
            Environment.Exit(exitCode);
        }
    }
}
