using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace JumpLine
{
    internal sealed class RoomMap
    {
        internal string Id;
        internal int Cells;
        internal readonly List<Point> Rooms=new List<Point>();
        internal byte[] Descriptors;
        private static readonly Lazy<RoomMap[]> Maps=new Lazy<RoomMap[]>(Load);
        internal static RoomMap[] All { get { return Maps.Value; } }
        internal static readonly int[] Spans=All.Select(m=>m.Cells).Distinct().ToArray();
        private static RoomMap[] Load()
        {
            Assembly asm=Assembly.GetExecutingAssembly();
            List<RoomMap> all=new List<RoomMap>();
            using (StreamReader rows=new StreamReader(asm.GetManifestResourceStream("Rooms.csv")))
            using (BinaryReader shapes=new BinaryReader(asm.GetManifestResourceStream("Terrain.bin")))
            {
                rows.ReadLine();
                string row;
                RoomMap current=null;
                while ((row=rows.ReadLine())!=null)
                {
                    if (row.Length==0) continue;
                    string[] c=row.Split(',');
                    if (current==null || c[0]!=current.Id)
                    {
                        current=new RoomMap { Id=c[0],Cells=int.Parse(c[1]) };
                        if (current.Id!=shapes.ReadString()) throw new InvalidDataException();
                        current.Descriptors=shapes.ReadBytes(Terrain.N*Terrain.N);
                        all.Add(current);
                    }
                    current.Rooms.Add(new Point(double.Parse(c[2],CultureInfo.InvariantCulture),double.Parse(c[3],CultureInfo.InvariantCulture)));
                }
            }
            // Tracking also covers maps without any room locations.
            using(var data=new BinaryReader(asm.GetManifestResourceStream("SmallMaps.bin")))
            {
                foreach(var map in new[]{new RoomMap { Id="sanhok",Cells=4 },
                                         new RoomMap { Id="karakin",Cells=2 }})
                {
                    if(data.ReadString()!=map.Id) throw new InvalidDataException("SmallMaps.bin");
                    map.Descriptors=data.ReadBytes(Terrain.N*Terrain.N);
                    if(map.Descriptors.Length!=Terrain.N*Terrain.N) throw new EndOfStreamException();
                    all.Add(map);
                }
            }
            return all.ToArray();
        }
    }
    internal sealed class Placement
    {
        internal RoomMap Map;
        internal double X,Y,Side,Score;
        internal byte[] Changes;
        internal Point Pin(Point fraction) { return new Point(X+Side*fraction.X,Y+Side*fraction.Y); }
    }

    // Direction and strength of local brightness changes, independent of absolute brightness.
    // A descriptor packs two signed values. No map imagery is rendered by the tool.
    internal sealed class Terrain
    {
        internal const int N=384;
        readonly int[] sums;
        readonly int size,pitch;
        internal Terrain(byte[] grey,int stride,int left,int top,int n)
        {
            size=n; pitch=n+1; sums=new int[pitch*pitch];
            Set(grey,stride,left,top);
        }
        internal void Set(byte[] grey,int stride,int left,int top)
        {
            int n=size;
            for(int y=0;y<n;y++)
            {
                int row=(y+top)*stride+left,k=y*pitch+1,s=0;
                for(int x=0;x<n;x++,k++)
                {
                    s+=grey[row+x]; sums[k+pitch]=sums[k]+s;
                }
            }
        }
        int Box(int x,int y,int r)
        {
            int a=(y-r)*pitch+x-r, w=2*r+1, off=w*pitch;
            return sums[a]+sums[a+w+off]-sums[a+w]-sums[a+off];
        }
        internal byte Local(int x,int y,double side)
        {
            int d=Math.Max(2,(int)Math.Round(side/144));
            int r=Math.Max(1,(int)Math.Round(side/260));
            if(x<r+d || x>=size-r-d || y<r+d || y>=size-r-d) return 0x77;
            int u=Box(x+d,y,r)-Box(x-d,y,r),v=Box(x,y+d,r)-Box(x,y-d,r);
            double m=7.9/(Math.Sqrt((double)u*u+(double)v*v)+7*(2*r+1)*(2*r+1));
            return (byte)((7+(int)(m*u))*16+7+(int)(m*v));
        }
        internal byte[] Describe()
        {
            byte[] result=new byte[N*N];
            for(int y=0;y<N;y++)
            for(int x=0;x<N;x++)
                result[y*N+x]=Local((int)((x+.5)*size/N),(int)((y+.5)*size/N),size);
            return result;
        }
        // Use a sparse sample of the visible map when checking thousands of possible cells.
        internal sealed class Probe
        {
            readonly int[] offsets,dx,dy;
            int count,energy;
            readonly double unit;
            internal Probe(Terrain terrain,double side,int density)
            {
                unit=N/side;
                int total=density*density;
                offsets=new int[total]; dx=new int[total];dy=new int[total];
                for(int j=0;j<density;j++)
                for(int i=0;i<density;i++)
                {
                    double fx=.065+.87*(i+.34+.27*(j%2))/density;
                    double fy=.070+.86*(j+.24+.23*(i%3))/density;
                    int x=(int)(terrain.size*fx),y=(int)(terrain.size*fy);
                    byte c=terrain.Local(x,y,side);
                    int u=(c>>4)-7,v=(c&15)-7;
                    if(u*u+v*v<3) continue;
                    offsets[count]=(int)(x*unit)+(int)(y*unit)*N;
                    dx[count]=u; dy[count]=v;
                    energy+=u*u+v*v; count++;
                }
            }
            internal double Score(byte[] data,double x,double y)
            {
                int off=(int)Math.Round(-x*unit)+N*(int)Math.Round(-y*unit);
                if(count<32 || offsets[0]+off<0 || offsets[count-1]+off>=data.Length) return 0;
                int q=0,cross=0;
                for(int i=0;i<count;i++)
                {
                    int index=offsets[i]+off;
                    if(index<0 || index>=data.Length) continue;
                    int val=data[index],a=(val>>4)-7,b=(val&15)-7;
                    q+=a*a+b*b; cross+=a*dx[i]+b*dy[i];
                }
                return q<150 ? 0 : cross/Math.Sqrt((double)q*energy);
            }
        }
    }

    internal sealed partial class MapScan
    {
        static void Try(Placement best,RoomMap map,Terrain.Probe sample,double x,double y,double side)
        {
            double score=sample.Score(map.Descriptors,x,y);
            if (score<=best.Score) return;
            best.X=x; best.Y=y; best.Side=side; best.Map=map; best.Score=score;
        }

        // Align corresponding game grid lines. Only terrain correlation can validate a candidate;
        // a window with a regular table or a grid cannot turn on the overlay on its own.
        private Terrain field;
        private void Align(Placement best,RoomMap[] candidates,int cells,Fit grid,double side)
        {
            // A fully zoomed 8 km map spans 16 screen heights, plus capture rounding.
            if(side<size*1.009 || side>size*16.5) return;
            var coarse=new Terrain.Probe(field,side,19);
            double step=grid.Slope,slack=Math.Max(4,side*.002);
            double x0=grid.OriginX-Math.Ceiling((grid.OriginX-slack)/step)*step;
            double y0=grid.OriginY-Math.Ceiling((grid.OriginY-slack)/step)*step;
            foreach(RoomMap map in candidates)
            {
                if(map.Cells!=cells) continue;
                for(double y=y0;y>=size-side-slack;y-=step)
                for(double x=x0;x>=size-side-slack;x-=step)
                    Try(best,map,coarse,x,y,side);
            }
        }
        private bool Verified(Placement best,double threshold)
        {
            if(best.Map==null || best.Score<.215) return false;
            var dense=new Terrain.Probe(field,best.Side,49);
            best.Score=dense.Score(best.Map.Descriptors,best.X,best.Y);
            return best.Score>=threshold;
        }
        internal Placement Locate(Placement last)
        {
            // Avoid running the full search on a stationary map. Store only the sign of
            // sparse local brightness differences, never the screenshot itself.
            byte[] changes=new byte[48*48];
            int changed=0;
            for(int i=0;i<changes.Length;i++)
            {
                int x=left+(int)(((i%48)+.5)*size/48);
                int y=top+(int)(((i/48)+.5)*size/48);
                int pos=x+y*width;
                int dx=grey[pos+1]-grey[pos-1],dy=grey[pos+width]-grey[pos-width];
                changes[i]=(byte)((dx>5 ? 1 : dx< -5 ? 2 : 0)+(dy>5 ? 4 : dy< -5 ? 8 : 0));
                if(last!=null && last.Changes!=null && changes[i]!=last.Changes[i]) changed++;
            }
            if(last!=null && last.Changes!=null && changed<12) return last;
            Grid();
            if(field==null) field=new Terrain(grey,width,left,top,size);
            else field.Set(grey,width,left,top);
            Placement best=new Placement();
            RoomMap[] candidates=last==null ? RoomMap.All : new[]{last.Map};
            var full=new Terrain.Probe(field,size,28);
            foreach(RoomMap m in candidates) Try(best,m,full,0,0,size);
            int[] spans=last==null ? RoomMap.Spans : new[]{last.Map.Cells};
            if(lattice!=null && best.Score<.50)
                foreach(int cells in spans) Align(best,candidates,cells,lattice,output.Kilometre*cells);
            if(!Verified(best,best.Side>size*5 ? .51 : lattice==null ? .55 : .395))
            {
                bool visible=MapPanelVisible();
                bool small=last==null || last.Map.Cells<=4;
                if(!visible && (last==null || !small)) return null;
                best=new Placement();
                if(visible)
                {
                    Fit weak=FaintGrid();
                    if(weak.Hits>0)
                        foreach(int cells in spans) Align(best,candidates,cells,weak,weak.Slope*10*cells);
                }
                if(!Verified(best,.64))
                {
                    if(!small) return null;
                    best=new Placement();
                    foreach(Fit grid in SparseGrid())
                    foreach(int cells in spans)
                        if(cells==3 || cells==4) Align(best,candidates,cells,grid,grid.Slope*10*cells);
                    if(!Verified(best,.78))
                    {
                        if(!visible || !spans.Contains(2)) return null;
                        best=new Placement();
                        foreach(Fit grid in TwoCellGrid())
                            Align(best,candidates,2,grid,grid.Slope*20);
                        if(!Verified(best,.65)) return null;
                    }
                }
                output.FromWhite=true;
                output.Kilometre=best.Side/best.Map.Cells;
            }
            best.Changes=changes;
            return best;
        }
    }
}
