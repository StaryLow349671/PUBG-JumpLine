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
                else state.Follow(view);
                Canvas.Refresh();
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
                Canvas.Model.Reset();
                Area = area;
                Canvas.SourceWidth = Area.Width;
                Canvas.SourceHeight = Area.Height;
            }
        }
        internal void Present()
        {
            if (!IsVisible) Show();
            // Use physical monitor coordinates for both input and placement.
            lastButton=Rect.Empty;
            Native.SetWindowPos(Handle, new IntPtr(-1), Area.X, Area.Y, Area.Width, Area.Height, 0x0010);
            if(Canvas.Model.View!=null && !Watch.Running)
            {
                Watch.Start(Area,Canvas.Model.View);
            }
            Canvas.Refresh();
        }
        internal void RouteKey(int key, System.Drawing.Point cursor)
        {
            if (key == Hotkey.MoveHud) { Canvas.Corner=(Canvas.Corner+1)%4; Present(); return; }
            if (!Area.Contains(cursor) && (key==Hotkey.Landing || key==Hotkey.Route || key==Hotkey.Measure))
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
        internal const int Rooms=5, Scan=6, Landing=7, Route=8, Toggle=9, Clear=10;
        internal const int Reverse=Route+10, MoveHud=Toggle+10;
        internal static readonly int[] All={Rooms,Scan,Landing,Route,Toggle,Clear,Reverse,MoveHud,Measure,UndoMeasure,ClearMeasure};
        internal static string Label(int key,string prefix)
        {
            return prefix+(key>10 ? "Shift+" : "")+"F"+(key>10 ? key-10 : key);
        }
    }

    internal sealed class ShortcutSet
    {
        private readonly IntPtr hwnd;
        private readonly List<int> held = new List<int>();
        internal bool Ctrl;
        internal string Prefix { get { return Ctrl ? "Ctrl+" : ""; } }
        internal ShortcutSet(IntPtr owner) { hwnd=owner; }
        internal string Claim()
        {
            foreach (int id in Hotkey.All)
            {
                if (held.Contains(id)) continue;
                int f = id > 10 ? id-10 : id;
                uint modifiers = 0x4000u | (Ctrl ? 2u : 0u) | (id > 10 ? 4u : 0u);
                if (!Native.RegisterHotKey(hwnd,id,modifiers,(uint)(0x6F+f)))
                {
                    Release(false);
                    return Hotkey.Label(id,Prefix);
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
