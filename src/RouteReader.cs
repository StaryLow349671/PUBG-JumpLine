using System;
using System.Collections.Generic;
using System.Windows;

namespace JumpLine
{
    internal sealed partial class MapScan
    {
        byte At(double x,double y)
        {
            int a=(int)Math.Round(x), b=(int)Math.Round(y);
            if (a<0 || a>=width || b<top || b>=top+size) return 0;
            return mask[b*width+a];
        }

        double MapZoom { get { return output.Position==null ? 1 : output.Position.Side/size; } }

        // Consensus over red pixels gives a line even when the map is busy with place labels.
        bool FindAxis(out Point centre,out Vector u)
        {
            centre=new Point(); u=new Vector();
            if (red.Count<Math.Max(34,size*.065) || red.Count>=100000) return false;
            Random random=new Random(151);
            double tol=Math.Max(2.2,size*Math.Max(.0024,MapZoom*.00047));
            int stride=Math.Max(1,red.Count/2400),best=0;
            for (int i=0;i<530;i++)
            {
                Point a=red[random.Next(red.Count)],b=red[random.Next(red.Count)];
                Vector v=b-a;
                if (v.Length<size*.14) continue;
                v.Normalize();
                int count=0;
                for (int j=0;j<red.Count;j+=stride)
                {
                    Point p=red[j];
                    if (Math.Abs((p.X-a.X)*v.Y-(p.Y-a.Y)*v.X)<tol) count++;
                }
                if (count>best) { best=count; centre=a; u=v; }
            }
            if (best*stride<size*.064) return false;
            // Refine by orthogonal least squares on the actual stroke pixels.
            for (int pass=0;pass<3;pass++)
            {
                double sx=0,sy=0,xx=0,xy=0,yy=0,n=0;
                foreach (Point p in red)
                {
                    if (Math.Abs(Vector.CrossProduct(p-centre,u))>tol) continue;
                    sx+=p.X; sy+=p.Y; n++;
                    xx+=p.X*p.X; xy+=p.X*p.Y; yy+=p.Y*p.Y;
                }
                if (n<24) return false;
                double angle=.5*Math.Atan2(2*(xy-sx*sy/n),xx-yy-(sx*sx-sy*sy)/n);
                u=new Vector(Math.Cos(angle),Math.Sin(angle));
                centre=new Point(sx/n,sy/n);
            }
            return true;
        }

        sealed class Tip
        {
            internal double Circle,Arrow,ArrowT,CircleT;
            internal double Vote { get { return Arrow-Math.Max(Circle,.54); } }
        }

        Tip Symbols(Point origin,Vector u,int end,int sign)
        {
            var best=new Tip();
            Vector v=new Vector(-u.Y,u.X);
            double min=Math.Max(6,size*.0075),max=Math.Max(20,size*.020);
            int step=size>=1900 ? 2 : 1;
            int start=(int)(-size*.018), limit=(int)(size*.115);
            for (int dist=start;dist<=limit;dist+=step)
            {
                int t=end+dist*sign;
                Point p=origin+t*u;
                if (At(p.X,p.Y)!=3) continue;
                Point l=p+v*(min*.27),r=p-v*(min*.27);
                if (At(l.X,l.Y)!=3 || At(r.X,r.Y)!=3) continue;
                for(double d=min; d<=max; d+=Math.Max(1,size*.001))
                {
                    int hitsA=0,hitsC=0,totalA=0,totalC=0,whites=0;
                    int pad=(int)Math.Ceiling(.68*d);
                    for(int y=-pad;y<=pad;y+=step)
                    {
                        if (Math.Abs(y)<Math.Max(1.4,d*.095)) continue;
                        for(int x=-pad;x<=pad;x+=step)
                        {
                            double tx=p.X+x*sign*u.X+y*v.X,ty=p.Y+x*sign*u.Y+y*v.Y;
                            bool white=At(tx,ty)==3;
                            bool tri=x>=-.5*d && Math.Abs(y)<=.55*(.5*d-x);
                            bool disk=x*x+y*y<=.25*d*d;
                            if(white) whites++;
                            if(tri) { totalA++; if(white) hitsA++; }
                            if(disk) { totalC++; if(white) hitsC++; }
                        }
                    }
                    double a=2.0*hitsA/Math.Max(1,totalA+whites);
                    double c=2.0*hitsC/Math.Max(1,totalC+whites);
                    if (a>best.Arrow) { best.Arrow=a; best.ArrowT=t; }
                    if (c>best.Circle) { best.Circle=c; best.CircleT=t; }
                }
            }
            return best;
        }

        void Route()
        {
            Point centre; Vector u;
            if (!FindAxis(out centre,out u)) return;
            Vector normal=new Vector(-u.Y,u.X);
            int span=(int)Math.Ceiling(Math.Sqrt((double)width*width+(double)height*height)),tol=Math.Max(1,(int)Math.Round(size/920.0));
            byte[] track=new byte[2*span+1];
            // The white segments grow with zoom. Keep red runs in the same
            // chain when there are only two visible red dashes at maximum zoom.
            double maxGap=Math.Max(63,size*Math.Max(.101,.026*MapZoom));
            int first=0,last=0,lo=0,hi=0,chain=0,best=0;
            for(int t=-span;t<=span;t++)
            {
                Point p=centre+u*t;
                byte color=0;
                for(int j=-tol;j<=tol;j++)
                {
                    byte test=At(p.X+normal.X*j,p.Y+normal.Y*j);
                    if(test==1) { color=1; break; }
                    if(test>1) color=2;
                }
                track[span+t]=color;
                if (color!=1) continue;
                if(chain==0 || t-hi>maxGap) { lo=t; chain=0; }
                hi=t; chain++;
                if(chain>best) { first=lo; last=hi; best=chain; }
            }
            int length=last-first+1;
            if(length<size*.155) return;
            int varied=0,occupied=0,whites=0,prev=0,run=0;
            for(int j=span+first;j<=span+last;j++)
            {
                int c=track[j];
                if(c==0) continue;
                occupied++;
                if(c==2) whites++;
                if(c!=prev) { run=0; prev=c; }
                if(++run==Math.Max(3,size/210)) varied++;
            }
            bool cropped=MapZoom>=10 && length>size*.52 && occupied>length*.91 &&
                         whites>length*.26 && best>length*.26;
            if(occupied<length*.62 || varied<(cropped ? 3 : 5) || whites<.17*length || best<length*.17) return;
            Tip a=Symbols(centre,u,first,-1),b=Symbols(centre,u,last,1);
            double av=a.Vote,bv=b.Vote;
            bool towardB=bv>=av;
            Tip front=towardB ? b : a;
            Tip back=towardB ? a : b;
            bool solid=front.Arrow>=.79 && front.Vote>.075 && front.Vote-back.Vote>.105;
            bool paired=front.Arrow>=.74 && front.Vote>.03 && back.Circle>.80 && back.Vote<-.07;
            // A bright coastline near the tip can also score as a disk.
            // Require strong evidence at both ends before accepting a narrow vote.
            bool clearPair=front.Arrow>=.85 && front.Vote>.02 && back.Circle>=.89 &&
                back.Vote<-.08 && front.Vote-back.Vote>.11;
            bool know=solid || paired || clearPair;
            int sign=towardB ? 1 : -1;
            double from=towardB ? first : last, to=towardB ? last : first;
            if (know)
            {
                to=front.ArrowT;
                if (back.Circle>.76 && back.Circle>back.Arrow+.05) from=back.CircleT;
            }
            if ((to-from)*sign<size*.14) return;
            output.Start=centre+u*from;
            output.End=centre+u*to;
            output.DirectionKnown=know;
        }
    }
}
