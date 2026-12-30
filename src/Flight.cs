using System;
using System.Windows;
using System.Collections.Generic;

namespace JumpLine
{
    internal sealed class Result
    {
        internal const int DefaultRadius = 800, FallbackRadius = 1200;
        private const double Epsilon = 1e-7;
        // Original distance curve outside the airport calibration interval.
        private static readonly double[] OptD = { 0, 200, 400, 560, 650, 750, 800, 900, 1000, 1100, 1200 };
        private static readonly double[] OptR = { 825, 835, 855, 875, 890, 900, 900, 1000, 1115, 1200, 1200 };
        internal int Radius;
        private const int AirportCruiseKmh = 198;
        internal int CruiseKmh;
        internal bool IsOptimal;
        internal Point Closest, Jump;
        internal double MinMeters, RadiusPixels;
        internal bool ReachesCircle;
        internal bool Tangent { get { return Math.Abs(MinMeters - Radius) <= Epsilon; } }
        internal string Caption { get { return !ReachesCircle ? "最近点" : IsOptimal ? "推荐跳点" : Tangent ? "相切跳点" : "首次到达"; } }
        internal string JumpText { get { return ReachesCircle ? Radius+" m" : Meters(MinMeters); } }
        internal double AngleDeg { get { return Radius <= 0 ? 0 : Math.Asin(Math.Min(1, MinMeters / Radius)) * 180.0 / Math.PI; } }
        // jump4/simulate.py, roof=12 m, turn=False. Integrating the fixed control
        // schedule once gives these components in the target-aligned frame.
        // The inherited velocity stays on the aircraft axis as the bearing changes.
        private const double Drift = 27.37977498351, Forward = 866.28909995133, Lateral = -17.70980214896;
        internal static int AirportRadius(double d)
        {
            double best = double.PositiveInfinity;
            int radius = 0;
            for (int r = 830; r <= 930; r++)
            {
                if (r < d) continue;
                double sin = d/r;
                double along = Forward + Drift*Math.Sqrt(1-sin*sin) - r;
                double across = Lateral + Drift*sin;
                double err = along*along + across*across;
                if (err < best) { best=err; radius=r; }
            }
            return radius;
        }
        private static double AirportWeight(double d)
        {
            // Blend only around the two observed airport bearings.
            return Math.Max(0, Math.Min(1, Math.Min((d-400)/140, (800-d)/150)));
        }
        internal static int OptimalRadius(double d)
        {
            if (d <= 0) return (int)OptR[0];
            if (d >= OptD[OptD.Length - 1]) return (int)OptR[OptR.Length - 1];
            for (int i = 0; i < OptD.Length - 1; i++)
            {
                if (d <= OptD[i + 1])
                {
                    double f = (d - OptD[i]) / (OptD[i + 1] - OptD[i]);
                    double r = OptR[i] + f * (OptR[i + 1] - OptR[i]);
                    double weight = AirportWeight(d);
                    if (weight>0)
                        return (int)Math.Round(r + weight*(AirportRadius(d)-r), MidpointRounding.AwayFromZero);
                    int rounded = (int)Math.Round(r / 5.0) * 5;
                    return Math.Max((int)Math.Ceiling(d), Math.Min(FallbackRadius, rounded));
                }
            }
            return FallbackRadius;
        }
        internal static string CruiseHint(int kmh)
        {
            return kmh==AirportCruiseKmh ? "197–200 km/h · 高度约 340 m 压头 · 开伞直飞" :
                "巡航 ~"+kmh+" km/h · 250m 前压满冲伞";
        }
        internal static int RecommendedCruiseKmh(int radius)
        {
            return radius <= 905 ? 197 : radius <= 1040 ? 180 : 160;
        }
        internal static Result ComputeOptimal(Point a, Point b, Point target, double pixelsPerMeter, int baseRadius = DefaultRadius)
        {
            if (baseRadius != DefaultRadius)
                return Compute(a, b, target, pixelsPerMeter, baseRadius, false);
            Result probe = Compute(a, b, target, pixelsPerMeter, FallbackRadius, false);
            if (!probe.ReachesCircle) return probe;
            int optR = OptimalRadius(probe.MinMeters);
            Result res = Compute(a, b, target, pixelsPerMeter, optR, false);
            res.IsOptimal = true;
            res.CruiseKmh = AirportWeight(probe.MinMeters)>=1-1e-8 ? AirportCruiseKmh : RecommendedCruiseKmh(optR);
            return res;
        }
        internal string Meters(double value)
        {
            // Preserve which side of the threshold a rounded minimum falls on.
            if (Radius==FallbackRadius && value>DefaultRadius+Epsilon && value<DefaultRadius+.5)
                return "> "+DefaultRadius+" m";
            if (value > Radius + Epsilon && value < Radius + .5) return "> "+Radius+" m";
            if (value < Radius - Epsilon && value >= Radius - .5) return "< "+Radius+" m";
            return Math.Round(value, MidpointRounding.AwayFromZero).ToString("0") + " m";
        }

        // A and B specify an oriented line. They are not limits of the flight.
        internal static Result Compute(Point a, Point b, Point target, double pixelsPerMeter, int radius=DefaultRadius,bool fallback=true)
        {
            Vector u = b - a;
            if (u.Length < 1e-6 || !(pixelsPerMeter > 0) || double.IsInfinity(pixelsPerMeter))
                throw new ArgumentException("无效的航线或比例尺");
            u.Normalize();
            Point closest = a + u * Vector.Multiply(target - a, u);
            double d = (target - closest).Length / pixelsPerMeter;
            // Prefer the 800 m entry even though the plane crosses 1200 m earlier.
            // Karakin uses only its own 600 m circle.
            if (fallback && radius==DefaultRadius && d>DefaultRadius+Epsilon) radius=FallbackRadius;
            bool hit = d <= radius + Epsilon;
            double back = hit ? Math.Sqrt(Math.Max(0, (radius - d) * (radius + d))) : 0;
            if (Math.Abs(d - radius) <= Epsilon) back = 0;
            return new Result { Closest = closest, MinMeters = d, ReachesCircle = hit,
                Radius = radius, RadiusPixels = radius * pixelsPerMeter, Jump = closest - u * (back * pixelsPerMeter) };
        }
    }

    internal sealed class Flight
    {
        internal readonly PlaneTracker Plane=new PlaneTracker();
        internal bool DynamicOptimal;
        internal Point Coordinates(Point p)
        {
            if(View==null) return p;
            Point q=ToMap(p).Value;
            return new Point(q.X*View.Map.Cells*1000,q.Y*View.Map.Cells*1000);
        }
        internal Point? ScreenFromMapMeters(Point mapMeters)
        {
            if(View==null) return null;
            double m=View.Map.Cells*1000.0;
            return ToScreen(new Point(mapMeters.X/m,mapMeters.Y/m));
        }
        internal Point? A,B,Target;
        internal double Scale;
        internal string Error;
        internal bool Pending, WhiteGrid, Scanned, Reacquiring;
        internal Placement View;
        private Point? first,second,landing;
        private Vector offset;
        // Waypoints live in the same map coordinates as the flight, independent of its target.
        private readonly List<Point> waypoints = new List<Point>();
        internal int MeasureCount { get { return waypoints.Count; } }
        internal Point MeasurePoint(int i) { return ToScreen(waypoints[i]).Value; }
        internal double DirectMeters
        {
            get { return MeasureCount<2 ? 0 :
                (waypoints[MeasureCount-1]-waypoints[0]).Length * View.Map.Cells * 1000.0; }
        }
        internal double PathMeters
        {
            get
            {
                if(MeasureCount<2) return 0;
                double total=0;
                for(int i=1;i<MeasureCount;i++) total+=(waypoints[i]-waypoints[i-1]).Length;
                return total * View.Map.Cells * 1000.0;
            }
        }
        private void AddWaypoint(Point screen)
        {
            if(View==null) { Error="请缩小至全图后重新识别地图"; return; }
            var q=ToMap(screen).Value;
            if(q.X<0 || q.X>1 || q.Y<0 || q.Y>1) { Error="请在地图范围内取点"; return; }
            if(MeasureCount>0 && (waypoints[MeasureCount-1]-q).Length<1e-10)
            { Error="与上一点重合，请换个位置"; return; }
            if(MeasureCount>=99) { Error="已取 99 点，请先清空测距"; return; }
            waypoints.Add(q);
        }
        private Point? ToMap(Point? point)
        {
            if(!point.HasValue) return null;
            var p=point.Value-offset;
            return new Point((p.X-View.X)/View.Side,(p.Y-View.Y)/View.Side);
        }
        private Point? ToScreen(Point? point)
        {
            return point.HasValue ? (Point?)(View.Pin(point.Value)+offset) : null;
        }
        // Always project from map space, never from a previously rounded screen position.
        private void Remember()
        {
            if(View==null) return;
            first=ToMap(A); second=ToMap(B); landing=ToMap(Target);
        }
        private bool SameLine(ScanResult result)
        {
            if(!result.HasLine || !A.HasValue || !B.HasValue) return false;
            Vector axis=B.Value-A.Value;
            axis.Normalize();
            double tolerance=Math.Max(4,Scale*20);
            return Math.Abs(Vector.CrossProduct(result.Start.Value-A.Value,axis))<=tolerance &&
                   Math.Abs(Vector.CrossProduct(result.End.Value-A.Value,axis))<=tolerance;
        }
        // An automatic direction retry must never replace user points or adopt a different flight.
        internal void ConfirmDirection(ScanResult result)
        {
            if(!Pending || !result.DirectionKnown || View==null || result.Position==null ||
               result.Position.Map!=View.Map) return;
            if(result.Position!=View)
            {
                offset=result.Offset;
                Follow(result.Position);
            }
            if(!SameLine(result)) return;
            A=result.Start; B=result.End; Pending=false; Error=null;
            Remember();
            Plane.Sync(this);
        }
        internal void Rescan(ScanResult result)
        {
            // Re-scanning a cropped view must not replace a complete route with
            // missing endpoints. Only compare lines in the new coordinate frame.
            if(View!=null && (first.HasValue || landing.HasValue || MeasureCount>0))
            {
                if(result.Position==null)
                {
                    Reacquiring=true;
                    Error=null;
                    return;
                }
                if(result.Position.Map==View.Map)
                {
                    offset=result.Offset;
                    Follow(result.Position);
                    Error=null;
                    if(!result.HasLine) return;
                    if(A.HasValue && B.HasValue)
                    {
                        if(SameLine(result))
                        {
                            ConfirmDirection(result);
                            return;
                        }
                    }
                    else if(landing.HasValue || MeasureCount>0)
                    {
                        A=result.Start; B=result.End; Pending=!result.DirectionKnown;
                        Remember();
                        Plane.Sync(this);
                        return;
                    }
                }
            }
            Use(result);
        }
        internal void Use(ScanResult result)
        {
            Reset();
            Scanned=true;
            Scale=result.Kilometre/1000;
            WhiteGrid=result.FromWhite;
            if(result.HasLine)
            {
                A=result.Start; B=result.End;
                Pending=!result.DirectionKnown;
            }
            if(result.Position!=null)
            {
                offset=result.Offset;
                View=result.Position;
                Scale=View.Side/(View.Map.Cells*1000.0);
                Remember();
            }
            Plane.Sync(this);
        }
        internal bool Follow(Placement view)
        {
            if(View==null || view==null || view.Map!=View.Map || view.Side<=0) return false;
            if(Reacquiring) Error=null;
            Reacquiring=false;
            View=view;
            A=ToScreen(first); B=ToScreen(second); Target=ToScreen(landing);
            Scale=view.Side/(view.Map.Cells*1000.0);
            return true;
        }
        internal bool Calibrated { get { return Scale>0; } }
        internal int BaseRadius { get { return View!=null && View.Map.Id=="karakin" ? 600 : Result.DefaultRadius; } }
        internal Result Answer
        {
            get
            {
                if(Pending || Reacquiring || !Calibrated || !A.HasValue || !B.HasValue || !Target.HasValue) return null;
                return DynamicOptimal ? Result.ComputeOptimal(A.Value,B.Value,Target.Value,Scale,BaseRadius)
                    : Result.Compute(A.Value,B.Value,Target.Value,Scale,BaseRadius);
            }
        }
        internal void Reset()
        {
            Plane.Reset();
            waypoints.Clear();
            A=B=Target=first=second=landing=null;
            Pending=Scanned=WhiteGrid=Reacquiring=false;
            Error=null; Scale=0; View=null; offset=new Vector();
        }
        internal void Take(int key,Point p)
        {
            Error=null;
            if(key==Hotkey.ClearMeasure) { waypoints.Clear(); return; }
            if(key==Hotkey.UndoMeasure)
            {
                if(MeasureCount>0) waypoints.RemoveAt(MeasureCount-1);
                return;
            }
            if(key==Hotkey.Clear)
            {
                A=B=Target=null; Pending=false;
                Remember(); Plane.Sync(this); return;
            }
            if(!Calibrated) { Error="请先识别地图"; return; }
            if(Reacquiring) { Error="请稍候，正在重新定位"; return; }
            if(key==Hotkey.Measure) { AddWaypoint(p); return; }
            if(key==Hotkey.Route)
            {
                if(Pending)
                {
                    Vector axis=B.Value-A.Value;
                    double side=Vector.Multiply(p-(A.Value+axis*.5),axis)/axis.LengthSquared;
                    if(Math.Abs(side)<.08) { Error="请指向飞机飞往的那一端"; return; }
                    if(side<0) { Point? old=A; A=B; B=old; }
                    Pending=false;
                }
                else if(!A.HasValue || B.HasValue) { A=p; B=null; }
                else
                {
                    if((p-A.Value).Length<15) { Error="两点太近，请在前方更远处取 B"; return; }
                    B=p;
                }
            }
            else if(key==Hotkey.Landing) Target=p;
            else if(key==Hotkey.Reverse)
            {
                if(!B.HasValue) { Error="先取齐航线上的 A、B 两点"; return; }
                if(Pending) { Error="请先按航线键指定箭头方向"; return; }
                Point? start=A; A=B; B=start;
            }
            Remember();
            Plane.Sync(this);
        }
    }
}
