using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using Bitmap = System.Drawing.Bitmap;
using Rectangle = System.Drawing.Rectangle;

namespace JumpLine
{
    internal sealed class ScanResult
    {
        internal double Kilometre;
        internal Placement Position;
        internal Vector Offset;
        internal bool FromWhite;
        internal Point? Start, End;
        internal bool DirectionKnown;
        internal bool HasLine { get { return Start.HasValue && End.HasValue; } }
    }

    // A single frame is analysed in RAM and discarded. All points are in physical pixels.
    internal sealed partial class MapScan
    {
        readonly int width, height, left, top, size;
        readonly byte[] grey, mask;
        private byte[] pixelRow;
        readonly List<Point> red = new List<Point>();
        readonly ScanResult output = new ScanResult();
        static int Clamp(int value,int low,int high) { return Math.Min(high,Math.Max(low,value)); }
        internal MapScan(Bitmap bmp,bool terrainOnly=false)
        {
            width=bmp.Width; height=bmp.Height;
            size=Math.Min(width,height);
            left=(width-size)/2; top=(height-size)/2;
            mask=terrainOnly ? null : new byte[width*height]; grey=new byte[width*height];
            ReadPixels(bmp);
        }
        internal void ReadPixels(Bitmap bmp)
        {
            bool terrainOnly=mask==null;
            BitmapData b=bmp.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try
            {
                byte[] row=pixelRow ?? (pixelRow=new byte[width*4]);
                // At higher zoom the map (including both route icons) can fill the entire monitor.
                int first=terrainOnly ? left : 0, count=terrainOnly ? size : width;
                for (int y=top; y<top+size; ++y)
                {
                    Marshal.Copy(IntPtr.Add(b.Scan0,b.Stride*y+first*4),row,0,count*4);
                    for (int x=first,i=0;x<first+count;x++,i+=4)
                    {
                        int j=width*y+x, r=row[i+2],g=row[i+1],blue=row[i];
                        int v=(r*2+g*5+blue)>>3;
                        grey[j]=(byte)v;
                        if(terrainOnly) continue;
                        if (r>=102 && r-g>=58 && r-blue>=51 && g<=116 && blue<128 && Math.Abs(g-blue)<57)
                        {
                            mask[j]=1;
                            if (red.Count<100000) red.Add(new Point(x,y));
                        }
                        else if (v>=148 && Math.Abs(r-g)<53 && Math.Abs(blue-g)<53)
                            mask[j]=(byte)(v>=215 && r>190 && blue>190 ? 3 : 2);
                    }
                }
            }
            finally { bmp.UnlockBits(b); }
        }
        internal static ScanResult Read(Bitmap image)
        {
            MapScan scan=new MapScan(image);
            if (scan.size>=250)
            {
                scan.output.Position=scan.Locate(null);
                scan.output.Offset=new Vector(scan.left,scan.top);
                if(scan.output.Position!=null)
                    scan.output.Kilometre=scan.output.Position.Side/scan.output.Position.Map.Cells;
                scan.Route();
            }
            return scan.output;
        }
        // The selected map tab and the leftmost map tool keep their screen positions
        // while the terrain zooms. These edges may keep a session alive but cannot
        // establish the scale, move a marker, or make a lost placement visible.
        private bool PanelEdge(bool vertical,int position,int start,int end)
        {
            double unit=size/1080.0;
            int axis=(int)Math.Round(position*unit), range=Math.Max(4,(int)Math.Ceiling(unit*5));
            int delta=Math.Max(2,(int)Math.Round(unit*3))*(vertical ? 1 : width);
            for(int k=axis-range;k<=axis+range;++k)
            {
                int hits=0;
                for(int i=0;i<32;i++)
                {
                    int q=(int)((start+(end-start)*i/31.0)*unit);
                    int n=left+width*top+(vertical ? q*width+k : k*width+q);
                    int c=grey[n];
                    if(c>135 && c-grey[n-delta]>26 && c-grey[n+delta]>26) hits++;
                }
                if(hits>=19) return true;
            }
            return false;
        }
        internal bool MapPanelVisible()
        {
            if(size<480) return false;
            int tab=(PanelEdge(false,20,168,400)?1:0)+(PanelEdge(false,57,168,400)?1:0)
                +(PanelEdge(true,158,25,52)?1:0)+(PanelEdge(true,411,25,52)?1:0);
            if(tab>=3) return true;
            if(tab<1) return false;
            int tools=(PanelEdge(true,809,1015,1046)?1:0)+(PanelEdge(true,852,1015,1046)?1:0)
                +(PanelEdge(false,1009,815,846)?1:0)+(PanelEdge(false,1052,815,846)?1:0);
            return tools>=3 || (tools==2 && tab==2);
        }
        // Each neighbour differs from the centre by -255..255. Tabulate the
        // signed ridge strength once, preserving the original thresholds exactly.
        private static readonly sbyte[] ridgeStrength=BuildRidges();
        private static sbyte[] BuildRidges()
        {
            var table=new sbyte[512*512];
            for(int a=-255;a<=255;a++)
            for(int b=-255;b<=255;b++)
            {
                int diff=a*b<=0 ? 0 : (a>0 ? Math.Min(a,b) : Math.Max(a,b));
                table[((a+255)<<9)+b+255]=(sbyte)Clamp(diff,-36,36);
            }
            return table;
        }

        // Signed responses of thin dark/light stripes. Suppress isolated texture and map labels.
        internal double[] Profile(bool vertical)
        {
            var sum=new double[size];
            int edge=Math.Max(6,size/50), d=Clamp((int)Math.Round(size/450.0),2,6);
            int step=mask==null ? Math.Max(1,size/300) : 1;
            int sy=vertical ? step : 1, sx=vertical ? 1 : step;
            for (int y=edge;y<size-edge;y+=sy)
            {
                int row=(y+top)*width+left;
                int delta=vertical ? d : d*width;
                for (int x=edge;x<size-edge;x+=sx)
                {
                    int i=x+row,v=grey[i];
                    int a=grey[i-delta]-v, b=grey[i+delta]-v;
                    sum[vertical ? x : y]+=ridgeStrength[((a+255)<<9)+b+255];
                }
            }
            for (int i=0;i<size;++i) sum[i]/=(size-2*edge+step-1)/step;
            return sum;
        }
    }
}
