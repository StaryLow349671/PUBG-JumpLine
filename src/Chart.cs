using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace JumpLine
{
    internal static class Ink
    {
        internal static SolidColorBrush Color(string code)
        {
            SolidColorBrush b = (SolidColorBrush)new BrushConverter().ConvertFromString(code);
            b.Freeze();
            return b;
        }
        internal static readonly Brush Mint = Color("#54F1BB"), Gold = Color("#FFD06B"), Blue = Color("#89CEFF"),
            Light = Color("#F1F7FC"), Dim = Color("#ADC0CF"), Under = Color("#C50B121B"), Dark = Color("#081820"),
            Amber = Color("#FFA664"), HUD = Color("#F20E1A26"), Edge = Color("#6D87A2B9");
        static readonly Typeface Normal = new Typeface("Microsoft YaHei UI");
        static readonly Typeface Bold = new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        internal static FormattedText Text(string s, Brush color, double size, bool bold)
        {
            return new FormattedText(s, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, bold ? Bold : Normal, size, color, 1.0);
        }
        internal static void Print(DrawingContext dc, string s, double x, double y, Brush color, double size, bool bold)
        {
            dc.DrawText(Text(s, color, size, bold), new Point(x, y));
        }
        internal static void Center(DrawingContext dc, string s, Point p, Brush color, double size)
        {
            FormattedText t = Text(s, color, size, true);
            dc.DrawText(t, new Point(p.X - t.Width / 2, p.Y - t.Height / 2));
        }
        internal static Pen Stroke(Brush c, double width, bool dashed)
        {
            Pen pen = new Pen(c, width);
            pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
            if (dashed) pen.DashStyle = new DashStyle(new double[] { 4, 4 }, 0);
            return pen;
        }
        internal static void Segment(DrawingContext dc, Point a, Point b, Brush c, double w, bool dashed)
        {
            dc.DrawLine(Stroke(Under, w + 2, false), a, b);
            dc.DrawLine(Stroke(c, w, dashed), a, b);
        }
        internal static void Chevron(DrawingContext dc, Point tip, Vector u, Brush c, double size)
        {
            Vector n = new Vector(-u.Y, u.X);
            Point tail = tip - size * u;
            foreach (double k in new double[] { 5, 2.5 })
            {
                Pen line = Stroke(k > 3 ? Under : c, k, false);
                dc.DrawLine(line, tail + n * (.57 * size), tip);
                dc.DrawLine(line, tail - n * (.57 * size), tip);
            }
        }
    }

    // Logical screen coordinates. Visuals are redrawn only on user input or resize.
    internal sealed class Chart : FrameworkElement
    {
        internal Flight Model;
        internal bool Practice;
        internal double SourceWidth, SourceHeight;
        private KeyMap keys=KeyMap.Preset(false);
        private double scanWidth=108,hudWidth=264,rulerWidth=298;
        internal KeyMap Bindings
        {
            get { return keys; }
            set
            {
                keys=value;
                Func<int,string> label=keys.Label;
                scanWidth=Math.Max(108,Math.Ceiling(Ink.Text(label(Hotkey.Scan)+" 识别地图",Ink.Dark,13,true).Width)+22);
                double rest=Ink.Text(HeaderKeys(),Ink.Dark,12.5,false).Width;
                double prompt=Ink.Text(label(Hotkey.Scan)+" 重新识别航线",Ink.Dark,12,false).Width;
                hudWidth=Math.Max(264,Math.Ceiling(Math.Max(scanWidth+rest+40,prompt+28)));
                rulerWidth=Math.Max(Math.Max(hudWidth,298),Math.Ceiling(Ink.Text(MeasureKeys(false),Ink.Dark,12,false).Width)+30);
            }
        }
        private string HeaderKeys()
        {
            return keys.Label(Hotkey.Rooms)+" 密室    "+keys.Label(Hotkey.Landing)+" 选落点";
        }
        private string MeasureKeys(bool second)
        {
            return keys.Label(Hotkey.Measure)+(second ? " 取第二点" : " 继续加点")+"     "+
                keys.Label(Hotkey.UndoMeasure)+" 撤销     "+keys.Label(Hotkey.ClearMeasure)+" 清空测距";
        }
        internal int Corner;
        internal Action Updated;
        internal Action ArrangeButton;
        internal Rect ButtonBox=Rect.Empty;
        internal bool Hover { get; set; }
        private DrawingGroup background;
        private int dragging;
        private double w, h;
        private readonly List<Rect> occupied = new List<Rect>();
        private readonly List<Point> marks = new List<Point>();
        private Rect hudRect;

        internal Chart(Flight flight, bool practice)
        {
            Model = flight;
            Practice = practice;
            ClipToBounds = true;
            IsHitTestVisible = practice;
        }
        internal void DemoReset()
        {
            Model.Reset();
            Model.Scale = .128;
            Model.A = new Point(63, 218);
            Model.B = new Point(407, 77);
            // Use the same 800 m example when toggling between early and standard.
            Vector axis=Model.B.Value-Model.A.Value;
            axis.Normalize();
            Model.Target=Model.A.Value+222*axis+(800*Model.Scale)*new Vector(-axis.Y,axis.X);
            Refresh();
        }
        internal void Refresh()
        {
            InvalidateVisual();
            if (Updated != null) Updated();
        }
        private int Hit(Point p)
        {
            if ((p - Model.Target.Value).Length <= 17) return 3;
            if ((p - Model.A.Value).Length <= 17) return 1;
            if ((p - Model.B.Value).Length <= 17) return 2;
            return 0;
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (!Practice) return;
            dragging = Hit(e.GetPosition(this));
            if (dragging == 0) dragging = 3;
            CaptureMouse();
            Drag(e.GetPosition(this));
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!Practice) return;
            Point p = e.GetPosition(this);
            Cursor = dragging != 0 || Hit(p) > 0 ? Cursors.Hand : Cursors.Cross;
            if (dragging != 0) Drag(p);
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            dragging = 0;
            ReleaseMouseCapture();
        }
        protected override void OnLostMouseCapture(MouseEventArgs e) { dragging = 0; }
        private void Drag(Point p)
        {
            p.X = Math.Max(16, Math.Min(ActualWidth - 16, p.X));
            p.Y = Math.Max(16, Math.Min(ActualHeight - 16, p.Y));
            if (dragging == 1 && (p - Model.B.Value).Length > 32) Model.A = p;
            if (dragging == 2 && (p - Model.A.Value).Length > 32) Model.B = p;
            if (dragging == 3) Model.Target = p;
            Refresh();
        }
        private static double Terrain(double x, double y)
        {
            return Math.Cos(x * .023 + Math.Sin(y * .037)) * .6 + Math.Sin(y * .032 + x * .012) * .45
                + Math.Cos(.006 * x - .019 * y) + .16 * Math.Sin(x * .058 - .032 * y);
        }
        private DrawingGroup MakeMap()
        {
            DrawingGroup g = new DrawingGroup();
            using (DrawingContext dc = g.Open())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(27, 52, 61), Color.FromRgb(16, 35, 46), 45), null, new Rect(0, 0, w, h));
                // Draw a small procedural contour map for the interactive practice area.
                StreamGeometry topo = new StreamGeometry();
                using (StreamGeometryContext lines = topo.Open())
                {
                    const int step = 5;
                    for (int y = -step; y < h; y += step)
                    for (int x = -step; x < w; x += step)
                    {
                        Point[] corners = { new Point(x,y), new Point(x+step,y), new Point(x+step,y+step), new Point(x,y+step) };
                        double[] z = { Terrain(x,y), Terrain(x+step,y), Terrain(x+step,y+step), Terrain(x,y+step) };
                        for (double level = -2.4; level < 2.4; level += .23)
                        {
                            bool open = false;
                            for (int i = 0; i < 4; i++)
                            {
                                int j = (i + 1) % 4;
                                if ((z[i] >= level) == (z[j] >= level)) continue;
                                Point crossing = corners[i] + (corners[j] - corners[i]) * ((level - z[i]) / (z[j] - z[i]));
                                if (!open) lines.BeginFigure(crossing, false, false);
                                else lines.LineTo(crossing, true, false);
                                open = !open;
                            }
                        }
                    }
                }
                topo.Freeze();
                dc.DrawGeometry(null, new Pen(Ink.Color("#335B9399"), 1), topo);
                Pen major = new Pen(Ink.Color("#617FA2AD"), 1), minor = new Pen(Ink.Color("#186C9EA4"), .7);
                for (int i = 0; i <= w / 12.8; i++)
                    dc.DrawLine(i % 10 == 0 ? major : minor, new Point(i*12.8,0), new Point(i*12.8,h));
                for (int i = 0; i <= h / 12.8; i++)
                    dc.DrawLine(i % 10 == 0 ? major : minor, new Point(0,i*12.8), new Point(w,i*12.8));
                Pen bar = new Pen(Ink.Dim, 1.4);
                dc.DrawLine(bar, new Point(18,h-18), new Point(82,h-18));
                foreach (double x in new double[] { 18, 82 })
                    dc.DrawLine(bar, new Point(x,h-22), new Point(x,h-18));
                Ink.Print(dc, "500 m", 32,h-38,Ink.Dim,11,true);
            }
            g.Freeze();
            return g;
        }
        private Point Map(Point pt) { return Practice ? pt : new Point(pt.X * w / SourceWidth, pt.Y * h / SourceHeight); }
        private void DrawLabel(DrawingContext dc, string caption, Point p, Brush color, bool above)
        {
            FormattedText txt = Ink.Text(caption, color, Practice ? 12 : 14, true);
            double tw = Math.Ceiling(txt.Width) + 18, th = Math.Ceiling(txt.Height) + 6;
            double sign = above ? -1 : 1;
            Vector[] offsets = { new Vector(0,sign*(th/2+17)),new Vector(0,-sign*(th/2+17)),
                new Vector(tw/2+19,0),new Vector(-tw/2-19,0), new Vector(tw/2+11,sign*(th/2+11)),
                new Vector(-tw/2-11,sign*(th/2+11)), new Vector(tw/2+11,-sign*(th/2+11)),new Vector(-tw/2-11,-sign*(th/2+11)) };
            double best = double.MaxValue;
            Rect pick = Rect.Empty;
            foreach (Vector v in offsets)
            {
                double x = Math.Max(3,Math.Min(w-tw-3,p.X+v.X-tw/2));
                double y = Math.Max(3,Math.Min(h-th-3,p.Y+v.Y-th/2));
                Rect box = new Rect(x, y, tw, th);
                double score = (new Point(x+tw/2,y+th/2) - (p+v)).Length;
                foreach (Rect r in occupied) if (box.IntersectsWith(r)) score += 100;
                foreach (Point q in marks) if (box.IntersectsWith(new Rect(q.X-14,q.Y-14,28,28))) score += 70;
                if (score < best) { best = score; pick = box; }
                if (score == 0) break;
            }
            occupied.Add(pick);
            dc.DrawRoundedRectangle(Ink.HUD, new Pen(Ink.Under, 1), pick, 5, 5);
            dc.DrawText(txt, new Point(pick.X + 9,pick.Y + 3));
        }
        private void Pin(DrawingContext dc, Point p, string label)
        {
            dc.DrawEllipse(Ink.Dark, new Pen(Ink.Under, 4), p, 11, 11);
            dc.DrawEllipse(Ink.Blue, new Pen(Ink.Dark, 1.5), p, 11, 11);
            Ink.Center(dc, label, p, Ink.Dark, 12);
        }
        private void Route(DrawingContext dc, Point a, Point b)
        {
            Vector u = b - a;
            u.Normalize();
            Point centre=new Point(w*.5,h*.5);
            a+=u*Vector.Multiply(centre-a,u);
            double length = Math.Sqrt(w*w+h*h);
            Ink.Segment(dc, a - u * length, a + u * length, Ink.Blue, 2.1, false);
            if (Model.Pending) return;
            double spacing = Practice ? 110 : 158;
            for (double t = spacing * .55 - Math.Floor(length/spacing)*spacing; t < length; t += spacing)
            {
                Point tip = a + u*t;
                if (marks.Exists(delegate(Point q) { return (tip-q).Length < 28; })) continue;
                Ink.Chevron(dc,tip,u,Ink.Blue,9);
            }
        }
        private bool Outside(Point p) { return p.X < 0 || p.Y < 0 || p.X > w || p.Y > h; }
        private Point EdgePoint(Point p, Point a, Point b)
        {
            Point from = new Point((a.X+b.X)/2,(a.Y+b.Y)/2);
            Point mid = new Point(w/2,h/2);
            if (from.X < 22 || from.X > w-22 || from.Y < 22 || from.Y > h-22) from = mid;
            Vector d = p-from;
            double fx = Math.Abs(d.X) < .001 ? double.MaxValue : ((d.X < 0 ? 15 : w-15)-from.X)/d.X;
            double fy = Math.Abs(d.Y) < .001 ? double.MaxValue : ((d.Y < 0 ? 15 : h-15)-from.Y)/d.Y;
            return from + d * Math.Min(fx,fy);
        }
        protected override void OnRender(DrawingContext dc)
        {
            w = ActualWidth; h = ActualHeight;
            if (w < 50 || h < 50 || (!Practice && (SourceWidth <= 0 || SourceHeight <= 0))) return;
            if (Practice)
            {
                if (background == null) background = MakeMap();
                dc.DrawDrawing(background);
            }
            marks.Clear(); occupied.Clear();
            if(!Practice && Model.Reacquiring)
            {
                hudRect=ChooseHud();
                DrawHud(dc,null,false);
                return;
            }
            Point a = Map(Model.A.GetValueOrDefault()), b = Map(Model.B.GetValueOrDefault());
            Point target = Map(Model.Target.GetValueOrDefault());
            Result r = Model.Answer;
            Point j = r == null ? new Point() : Map(r.Jump);
            bool off = r != null && Outside(j);
            Point marker = off ? EdgePoint(j,a,b) : j;
            Brush signal = r != null && !r.ReachesCircle ? Ink.Amber : Ink.Mint;
            Point[] measured=new Point[Model.MeasureCount];
            for(int i=0;i<measured.Length;i++)
            {
                measured[i]=Map(Model.MeasurePoint(i));
                marks.Add(measured[i]);
            }
            if (Model.A.HasValue) marks.Add(a);
            if (Model.B.HasValue) marks.Add(b);
            if (Model.Target.HasValue) marks.Add(target);
            if (r != null) marks.Add(marker);
            if (!Practice)
            {
                hudRect = ChooseHud();
                occupied.Add(hudRect);
            }
            if (Model.Target.HasValue)
            {
                double pixels = r==null ? Model.BaseRadius*Model.Scale : r.RadiusPixels;
                double radius = pixels * (Practice ? 1 : w / SourceWidth);
                dc.DrawEllipse(null,new Pen(Ink.Under,2.6),target,radius,radius);
                dc.DrawEllipse(null,Ink.Stroke(Ink.Gold,1.4,true),target,radius,radius);
            }
            if (Model.B.HasValue) Route(dc,a,b);
            if (r != null && !off) Ink.Segment(dc,marker,target,signal,2,true);
            if (Model.Scanned && Model.B.HasValue)
            {
                Vector step=(b-a)*Math.Min(.17,32/Math.Max(1,(b-a).Length));
                a+=step; b-=step;
            }
            if (Model.A.HasValue) Pin(dc,a,Model.Pending ? "?" : "A");
            if (Model.B.HasValue) Pin(dc,b,Model.Pending ? "?" : "B");
            if (Model.Target.HasValue)
            {
                dc.DrawEllipse(Ink.Under,new Pen(Ink.Dark,5),target,9,9);
                dc.DrawEllipse(null,new Pen(Ink.Gold,2.5),target,9,9);
                dc.DrawEllipse(Ink.Gold,null,target,3,3);
            }
            if (r != null)
            {
                string kind = !r.ReachesCircle ? "最近点" : r.Early!=null ? "提前跳" : r.IsOptimal ? "推荐" : "跳点";
                if (off)
                {
                    Vector arrow = j-marker; arrow.Normalize();
                    Ink.Chevron(dc,marker,arrow,signal,13);
                    DrawLabel(dc,kind+"在屏外",marker,signal,true);
                }
                else
                {
                    dc.DrawEllipse(null,new Pen(Ink.Dark,6),marker,11,11);
                    dc.DrawEllipse(null,new Pen(signal,3),marker,11,11);
                    dc.DrawEllipse(signal,new Pen(Ink.Dark,1.5),marker,4,4);
                    DrawLabel(dc,kind + "  " + r.JumpText,marker,signal,true);
                }
            }
            if (Model.Target.HasValue && !Outside(target)) DrawLabel(dc,"落点",target,Ink.Gold,false);
            PlaneTracker.Snapshot planeSnap = !Practice && Model.Plane!=null && Model.Plane.HasTargets ?
                Model.Plane.Step(Model.Plane.Clock(), false) : null;
            if(planeSnap!=null && planeSnap.Locked)
            {
                Point? pm=Model.ScreenFromMapMeters(planeSnap.PlaneMapMeters);
                if(pm.HasValue)
                {
                    Point pp=Map(pm.Value);
                    if(!Outside(pp))
                    {
                        dc.DrawEllipse(Ink.Under,new Pen(Ink.Dark,4),pp,9,9);
                        dc.DrawEllipse(null,new Pen(Ink.Light,2.5),pp,9,9);
                        dc.DrawEllipse(Ink.Blue,null,pp,3.5,3.5);
                        DrawLabel(dc,"✈ "+Math.Round(planeSnap.SpeedMps).ToString("0")+" m/s",pp,Ink.Light,true);
                    }
                }
            }
            DrawMeasurement(dc,measured);
            if (!Practice) DrawHud(dc, r, off, planeSnap);
        }

        private static readonly Brush PathColor=Ink.Color("#E4ACFF"), DirectColor=Ink.Color("#79F5FF");
        private void DrawMeasurement(DrawingContext dc, Point[] pts)
        {
            if(pts.Length==0) return;
            if(pts.Length>2)
                Ink.Segment(dc,pts[0],pts[pts.Length-1],DirectColor,1.8,true);
            for(int i=1;i<pts.Length;i++)
                Ink.Segment(dc,pts[i-1],pts[i],pts.Length==2 ? DirectColor : PathColor,2,false);
            for(int i=0;i<pts.Length;i++)
            {
                if(Outside(pts[i])) continue;
                dc.DrawEllipse(i==0 || i==pts.Length-1 ? DirectColor : PathColor,
                    new Pen(Ink.Dark,2),pts[i],10,10);
                Ink.Center(dc,(i+1).ToString(),pts[i],Ink.Dark,11);
            }
        }
        private Rect ChooseHud()
        {
            double width = hudWidth, height = 76;
            if(Model.MeasureCount>0 && !Model.Reacquiring)
            {
                width=rulerWidth;
                height=Model.MeasureCount==1 ? 101 : 125;
            }
            if(!Practice && Model.DynamicOptimal && Model.Answer!=null && Model.Answer.IsOptimal) width=Math.Max(width,348);
            if(!Practice && Model.Plane!=null && Model.Plane.HasTargets) {width=Math.Max(width,372); height+=23;}
            Rect first = Rect.Empty;
            for (int n=0;n<4;n++)
            {
                int i = (Corner+n)%4;
                Rect box = new Rect(i==1 || i==2 ? w-width-18 : 18,i>=2 ? h-height-18 : 18,width,height);
                if (n==0) first = box;
                Rect pad = box; pad.Inflate(28,32);
                if (!marks.Exists(pad.Contains)) return box;
            }
            return first;
        }
        private void DrawHud(DrawingContext dc,Result r,bool outside,PlaneTracker.Snapshot planeSnap=null)
        {
            Rect box=hudRect;
            Brush grey=Ink.Color("#475565"), text=Ink.Color("#182332"),
                green=Ink.Color("#006B50"), orange=Ink.Color("#A64100");
            dc.DrawRoundedRectangle(Ink.Color("#41091F35"),null,new Rect(box.X,box.Y+3,box.Width,box.Height),10,10);
            dc.DrawRoundedRectangle(Ink.Color("#FAF5F8FC"),new Pen(Ink.Color("#C7D4E2"),1),box,9,9);
            double x=box.X+13, y=box.Y+10;
            string scan=keys.Label(Hotkey.Scan);
            string landing=keys.Label(Hotkey.Landing);
            ButtonBox=new Rect(x,y,scanWidth,29);
            dc.DrawRoundedRectangle(Ink.Color(Hover ? "#00569F" : "#0067C0"),null,ButtonBox,5,5);
            Ink.Center(dc,scan+" 识别地图",new Point(x+ButtonBox.Width/2,y+14.5),Brushes.White,13);
            if(ArrangeButton!=null) ArrangeButton();
            FormattedText header=Ink.Text(HeaderKeys(),grey,12.5,false);
            dc.DrawText(header,new Point(box.Right-13-header.Width,y+(29-header.Height)/2));
            string status;
            Brush accent=text;
            if(Model.Error!=null) { status=Model.Error; accent=orange; }
            else if(Model.Reacquiring) status=Model.A.HasValue || Model.Target.HasValue || Model.MeasureCount>0 ?
                "已保留记录，正在重新定位…" : "正在重新定位地图…";
            else if(!Model.Calibrated)
            {
                status=Model.Scanned ? "请缩小到完整地图，再按 "+scan : "打开大地图后识别航线";
                if(Model.Scanned) accent=orange;
            }
            else if(!Model.A.HasValue && Model.View!=null) status="地图跟随中   "+keys.Label(Hotkey.Measure)+" 测距";
            else if(!Model.A.HasValue) status=scan+" 重新识别航线";
            else if(!Model.B.HasValue) status=scan+" 重新识别航线";
            else if(Model.Pending) { status=Model.View==null ? "航向未定，请重新识别地图" : "缩回完整地图按 "+scan+" 重新识别"; accent=orange; }
            else if(r==null)
            {
                status=Model.View==null ? "已识别航线，移动地图后请重新识别" :
                    Model.BaseRadius==600 ? "卡拉金 600 m   ·   "+landing+" 选落点" : "航线跟随中，指向落点按 "+landing;
            }
            else
            {
                if(r.Early!=null)
                    status="提前跳 "+r.JumpText+" · 垂距 "+r.Meters(r.MinMeters)+" · "+r.Early.ShortHint+(outside ? " · 屏外" : "");
                else if(r.ReachesCircle && r.IsOptimal)
                    status="推荐 "+r.JumpText+" · 垂距 "+r.Meters(r.MinMeters)+" · "+r.AngleDeg.ToString("0")+"° · ~"+r.CruiseKmh+"km/h"+(outside ? " · 屏外" : "");
                else
                    status=(r.ReachesCircle ? "跳点 "+r.JumpText+"   ·   最近 "+r.Meters(r.MinMeters) :
                        "最近点 "+r.JumpText)+(outside ? "   ·   屏外" : "");
                accent=r.ReachesCircle ? green : orange;
            }
            FormattedText line=Ink.Text(status,accent,13.5,true);
            if(line.Width>box.Width-26) line=Ink.Text(status,accent,12,false);
            dc.DrawText(line,new Point(x,y+36));
            if(planeSnap!=null && planeSnap.HasTargets)
            {
                string pText;
                Brush pColor=Ink.Color("#00569F");
                string singleName=planeSnap.JumpLabel;
                if(!planeSnap.Locked)
                    pText="✈ 等待飞机 · "+singleName+" 倒计时";
                else
                {
                    pText="✈ "+Math.Round(planeSnap.SpeedMps).ToString("0")+" m/s   "+singleName+" "+PlaneTracker.FormatEta(planeSnap.SingleEta);
                    pColor=green;
                }
                FormattedText pl=Ink.Text(pText,pColor,12.5,true);
                if(pl.Width>box.Width-26) pl=Ink.Text(pText,pColor,12*(box.Width-26)/pl.Width,false);
                dc.DrawText(pl,new Point(x,y+60));
                y+=23;
            }
            if(Model.Reacquiring || Model.MeasureCount==0) return;
            if(Model.MeasureCount>1)
            {
                // Format without the jump calculator's special rounding near the jump radius.
                Ink.Print(dc,"直线  "+Model.DirectMeters.ToString("0")+" m",x,y+60,Ink.Color("#006988"),14,true);
                Ink.Print(dc,"沿路线  "+Model.PathMeters.ToString("0")+" m",x+box.Width*.44,y+60,Ink.Color("#723091"),14,true);
            }
            string help=MeasureKeys(Model.MeasureCount==1);
            Ink.Print(dc,help,x,y+(Model.MeasureCount==1 ? 61 : 85),grey,12,false);
        }
    }
}
