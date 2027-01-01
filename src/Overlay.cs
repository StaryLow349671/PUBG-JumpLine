using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;
using Rectangle = System.Drawing.Rectangle;

namespace JumpLine
{
    internal static class Native
    {
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder name,int size);
        private static int gamePid;
        private static IntPtr gameWindow;
        internal static bool IsGame(IntPtr hwnd)
        {
            int pid;
            if(hwnd==IntPtr.Zero || GetWindowThreadProcessId(hwnd,out pid)==0) return false;
            if(hwnd==gameWindow && pid==gamePid) return true;
            var name=new System.Text.StringBuilder(64);
            if(GetClassName(hwnd,name,name.Capacity)==0 || name.ToString()!="UnrealWindow") return false;
            try
            {
                using(var p=System.Diagnostics.Process.GetProcessById(pid))
                    if(!string.Equals(p.ProcessName,"TslGame",StringComparison.OrdinalIgnoreCase)) return false;
            }
            catch(ArgumentException) { return false; }
            catch(InvalidOperationException) { return false; }
            catch(System.ComponentModel.Win32Exception) { return false; }
            gamePid=pid; gameWindow=hwnd;
            return true;
        }
        internal static IntPtr GameForeground()
        {
            IntPtr h=GetForegroundWindow();
            return IsGame(h) ? h : IntPtr.Zero;
        }
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd,int cmd);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd,System.Text.StringBuilder text,int max);
        private delegate bool EnumWindowsProc(IntPtr hwnd,IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback,IntPtr lParam);
        internal static bool FocusExistingInstance()
        {
            int self=System.Diagnostics.Process.GetCurrentProcess().Id;
            IntPtr match=IntPtr.Zero;
            EnumWindows(delegate(IntPtr h,IntPtr l)
            {
                try
                {
                    int pid;
                    if(h==IntPtr.Zero || !IsWindowVisible(h) || GetWindowThreadProcessId(h,out pid)==0 || pid==self) return true;
                    var title=new System.Text.StringBuilder(256);
                    if(GetWindowText(h,title,title.Capacity)==0) return true;
                    string text=title.ToString();
                    // Match the Home window only; ignore the overlay, scan button and room pins.
                    if(text.StartsWith("航线尺",StringComparison.Ordinal) &&
                       text.IndexOf("JumpLine",StringComparison.Ordinal)>=0)
                    {
                        match=h;
                        return false;
                    }
                }
                catch { }
                return true;
            },IntPtr.Zero);
            if(match==IntPtr.Zero) return false;
            if(IsIconic(match)) ShowWindow(match,9);
            SetForegroundWindow(match);
            return true;
        }
        internal const int WmHotkey = 0x0312, StyleIndex = -20, Through = 0x20,
            Tool = 0x80, NoActivate = 0x08000000, Layered = 0x80000;
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out System.Drawing.Point p);
        [DllImport("user32.dll", SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint vk);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] internal static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW")] internal static extern int SetWindowLong(IntPtr hwnd,int index,int style);
        [DllImport("user32.dll",SetLastError=true)] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr order, int x,int y,int cx,int cy,uint flags);
        [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int size);
    }

    internal sealed partial class Overlay : Window
    {
        internal readonly Chart Canvas;
        internal readonly MapWatch Watch=new MapWatch();
        internal Action TrackingClosed;
        internal Func<bool> CanShow;
        internal Rectangle Area;
        internal IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }
        internal Overlay(Flight state)
        {
            Title = "JumpLine Overlay";
            ShowInTaskbar = false;
            ShowActivated = false;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            Focusable = false;
            IsHitTestVisible = false;
            Canvas = new Chart(state, false);
            Watch.Changed=delegate(Placement view)
            {
                if(view==null) state.Reacquiring=true;
                else
                {
                    double full=Math.Min(Area.Width,Area.Height)*1.06;
                    bool retry=state.Pending && state.View!=null && state.View.Side>full && view.Side<=full;
                    state.Follow(view);
                    if(retry)
                    {
                        // Queue one clean capture after leaving the watch callback. Hiding the
                        // blue overlay exposes the white endpoint symbols for RouteReader.
                        IntPtr focus=Watch.Foreground();
                        Dispatcher.BeginInvoke((Action)delegate
                        {
                            if(IsVisible && Watch.Running && state.Pending && !state.Reacquiring &&
                               state.View.Side<=full && Watch.Foreground()==focus)
                                Recognize(Area,true);
                        });
                    }
                }
                Canvas.Refresh();
            };
            Watch.FrameReady=delegate(System.Drawing.Bitmap bmp,Placement view,double captured,Func<bool> active)
            {
                PlaneTracker.ScanContext context;
                if (view==null || !state.Plane.BeginScan(captured,out context,false) || view.Map!=context.Map) return;
                if (PlaneScan.HasLobbyCountdown(bmp))
                {
                    if (active()) state.Plane.LobbySeen(context,captured);
                    return;
                }
                var obs=PlaneScan.ReadBigMap(bmp,view,new Vector(0,0),context.Origin,context.Direction,context.Prior);
                if(obs!=null && active()) state.Plane.CommitScan(context,captured,obs);
            };
            Watch.Ended=delegate
            {
                Conceal();
                if(TrackingClosed!=null) TrackingClosed();
            };
            PrepareButton();
            Content = Canvas;
            Width = 1; Height = 1;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SourceInitialized += delegate
            {
                int style = Native.GetWindowLong(Handle, Native.StyleIndex);
                Native.SetWindowLong(Handle, Native.StyleIndex, style | Native.Through | Native.NoActivate | Native.Tool);
            };
        }
        internal void SetMonitor(Rectangle area)
        {
            if (area != Area)
            {
                Watch.Stop();
                if(Canvas.Model.View==null) Canvas.Model.Reset();
                else Canvas.Model.Reacquiring=true;
                Area = area;
                Canvas.SourceWidth = Area.Width;
                Canvas.SourceHeight = Area.Height-1;
            }
        }
        internal void Present()
        {
            if(closed || Canvas.Model.View==null || !CanShow()) { Conceal(); return; }
            if (!IsVisible) Show();
            // Use physical monitor coordinates for both input and placement.
            lastButton=Rect.Empty;
            // Leave a pixel outside the topmost window so the shell need not treat it as fullscreen.
            Native.SetWindowPos(Handle, new IntPtr(-1), Area.X, Area.Y, Area.Width, Area.Height-1, 0x0010);
            if(Canvas.Model.View!=null && !Watch.Running)
            {
                Watch.Start(Area,Canvas.Model.View);
            }
            Canvas.Refresh();
        }
        internal void RouteKey(int key, System.Drawing.Point cursor)
        {
            if (key == Hotkey.MoveHud) { Canvas.Corner=(Canvas.Corner+1)%4; Present(); return; }
            if (!Area.Contains(cursor) && (key==Hotkey.Landing || key==Hotkey.Measure))
            {
                Canvas.Model.Error = "请在地图所在屏幕取点，或重新识别地图";
                Canvas.Refresh();
                return;
            }
            Canvas.Model.Take(key,new Point(cursor.X-Area.X,cursor.Y-Area.Y));
            Present();
        }
    }

    internal static class Hotkey
    {
        internal const int ClearMeasure=2, Measure=3, UndoMeasure=Measure+10;
        internal const int Rooms=5, Scan=6, Landing=7, Toggle=9, Clear=10;
        internal const int MoveHud=Toggle+10;
        // Keep the key editor and configuration order aligned with the default F-key number.
        internal static readonly int[] All={Scan,Landing,Measure,UndoMeasure,ClearMeasure,Rooms,Toggle,MoveHud,Clear};
        internal static string Title(int id)
        {
            switch(id)
            {
                case Rooms: return "密室位置";
                case Scan: return "自动识别地图";
                case Landing: return "选落点";
                case Measure: return "测距加点";
                case UndoMeasure: return "撤销测距点";
                case ClearMeasure: return "清空测距";
                case Toggle: return "唤回或隐藏航线";
                case MoveHud: return "移动提示框";
                case Clear: return "清空航线和落点";
                default: throw new ArgumentOutOfRangeException("id");
            }
        }
    }

    internal sealed class ShortcutSet
    {
        private readonly IntPtr hwnd;
        private readonly List<int> held = new List<int>();
        internal KeyMap Bindings=KeyMap.Preset(false);
        internal ShortcutSet(IntPtr owner) { hwnd=owner; }
        private static bool CountdownKey(int id)
        {
            return id==Hotkey.MoveHud || id==Hotkey.Clear;
        }
        // Only add the two controls during active minimap tracking.
        internal string CountdownControls(bool enabled)
        {
            if(enabled) return Claim(false,true,true);
            for(int i=held.Count-1;i>=0;i--)
                if(CountdownKey(held[i]))
                {
                    Native.UnregisterHotKey(hwnd,held[i]);
                    held.RemoveAt(i);
                }
            return null;
        }
        internal string Claim(bool wakeOnly=false,bool standby=false,bool countdown=false)
        {
            foreach (int id in Hotkey.All)
            {
                if (wakeOnly && id!=Hotkey.Toggle) continue;
                if (standby && id!=Hotkey.Toggle && id!=Hotkey.Scan && id!=Hotkey.Rooms &&
                    !(countdown && CountdownKey(id))) continue;
                if (held.Contains(id)) continue;
                Chord chord=Bindings[id];
                if (!Native.RegisterHotKey(hwnd,id,0x4000u|chord.Mods,chord.KeyCode))
                {
                    Release(false);
                    return Bindings.Label(id);
                }
                held.Add(id);
            }
            return null;
        }
        internal void Release(bool keepToggle)
        {
            for (int i = held.Count-1; i >= 0; --i)
            {
                if (keepToggle && (held[i]==Hotkey.Toggle || held[i]==Hotkey.Rooms || held[i]==Hotkey.Scan)) continue;
                Native.UnregisterHotKey(hwnd,held[i]);
                held.RemoveAt(i);
            }
        }
    }
}
