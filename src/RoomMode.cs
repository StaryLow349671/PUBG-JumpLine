using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Rectangle=System.Drawing.Rectangle;
using Bitmap=System.Drawing.Bitmap;

namespace JumpLine
{
    // One small, click-through, non-activating window per visible site. There is no full-screen
    // background, map texture, keyboard hook or pointer handling in this mode.
    internal sealed class PinVisual : FrameworkElement
    {
        static readonly Brush Yellow=Ink.Color("#FFE366"), Fill=Ink.Color("#FF132231");
        internal static void Draw(DrawingContext dc,Point p)
        {
            dc.PushTransform(new TranslateTransform(p.X,p.Y));
            dc.DrawEllipse(Fill,new Pen(Brushes.Black,1.3),new Point(0,0),9.7,9.7);
            dc.DrawEllipse(Fill,new Pen(Yellow,2.0),new Point(0,0),8.5,8.5);
            dc.DrawEllipse(Yellow,null,new Point(0,-2.1),2.9,2.9);
            dc.DrawRoundedRectangle(Yellow,null,new Rect(-1.4,-1.3,2.8,6.1),.75,.75);
            dc.Pop();
        }
        protected override void OnRender(DrawingContext dc)
        {
            double k=Math.Min(ActualWidth,ActualHeight)/24;
            if(k<=0) return;
            dc.PushTransform(new ScaleTransform(k,k));
            Draw(dc,new Point(12,12));
            dc.Pop();
        }
    }

    internal sealed class RoomPin : Window
    {
        internal IntPtr Hwnd;
        private int lastX=int.MinValue,lastY,lastSize;
        internal RoomPin()
        {
            Title="航线尺 · 密室";
            ShowInTaskbar=ShowActivated=Focusable=IsHitTestVisible=false;
            Topmost=true; WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true; Background=Brushes.Transparent;
            WindowStartupLocation=WindowStartupLocation.Manual;
            Width=Height=1; Left=Top=-30000; Content=new PinVisual();
            SourceInitialized+=delegate
            {
                Hwnd=new WindowInteropHelper(this).Handle;
                int ex=Native.GetWindowLong(Hwnd,Native.StyleIndex);
                Native.SetWindowLong(Hwnd,Native.StyleIndex,ex|Native.NoActivate|Native.Through|Native.Tool);
            };
        }
        internal void Place(int x,int y,int extent)
        {
            if(IsVisible && x==lastX && y==lastY && lastSize==extent) return;
            if(!IsVisible) Show();
            Native.SetWindowPos(Hwnd,new IntPtr(-1),x-extent/2,y-extent/2,extent,extent,0x10);
            lastX=x; lastY=y; lastSize=extent;
        }
    }

    internal sealed class RoomMode
    {
        internal readonly MapWatch Watch=new MapWatch();
        private readonly List<RoomPin> pins=new List<RoomPin>();
        private Rectangle area;
        internal bool Running { get { return Watch.Running; } }
        internal int VisibleCount { get; private set; }
        internal Action Ended;
        internal RoomMode()
        {
            Watch.Changed=delegate(Placement found)
            {
                if(found==null) HideFrom(0);
                else if(found.Map.Rooms.Count==0) Stop();
                else ShowPoints(found);
            };
            Watch.Ended=Finish;
        }
        internal void Start(Rectangle screen)
        {
            if(Running) return;
            area=screen; Watch.Start(screen,null);
        }

        internal static List<Point> InView(Placement match,int width,int height)
        {
            int size=Math.Min(width,height);
            double x0=(width-size)/2,y0=(height-size)/2;
            var points=new List<Point>();
            foreach(Point pt in match.Map.Rooms)
            {
                Point q=match.Pin(pt);
                q.Offset(x0,y0);
                if(q.X>=0 && q.X<width && q.Y>=0 && q.Y<height) points.Add(q);
            }
            return points;
        }
        void ShowPoints(Placement match)
        {
            int n=0;
            int extent=Math.Max(20,Math.Min(38,2*(int)Math.Round(Math.Min(area.Width,area.Height)/90.0)));
            foreach(Point p in InView(match,area.Width,area.Height))
            {
                if(n==pins.Count) pins.Add(new RoomPin());
                pins[n++].Place(area.Left+(int)Math.Round(p.X),area.Top+(int)Math.Round(p.Y),extent);
            }
            HideFrom(n);
        }
        private void HideFrom(int n)
        {
            for(int i=n;i<pins.Count;i++) if(pins[i].IsVisible) pins[i].Hide();
            VisibleCount=n;
        }
        internal void Stop()
        {
            if(!Running) return;
            Watch.Stop();
            Finish();
        }
        private void Finish()
        {
            HideFrom(0);
            if(Ended!=null) Ended();
        }
        internal void Close()
        {
            Ended=null;
            Watch.Stop();
            HideFrom(0);
            foreach(RoomPin pin in pins) { try { pin.Close(); } catch { } }
            pins.Clear();
        }
    }
}
