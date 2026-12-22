using System;
using System.IO;
namespace JumpLine
{
    internal sealed partial class MapScan
    {
        public static void Main(string[] args)
        {
            if(args.Length==2 && args[1]=="small")
            {
                using(var stream=new MemoryStream())
                using(var writer=new BinaryWriter(stream))
                {
                    foreach(string id in new[]{"sanhok","karakin"})
                    {
                        writer.Write(id);
                        writer.Write(DescribeFullMap(Path.Combine(args[0],id+"-full.png")));
                    }
                    File.WriteAllBytes("SmallMaps.bin",stream.ToArray());
                }
                return;
            }
            WriteRoomMaps(args[0]);
        }

        private static byte[] DescribeFullMap(string path)
        {
            using(var b=new System.Drawing.Bitmap(path))
            {
                var scan=new MapScan(b,true);
                var field=new Terrain(scan.grey,scan.width,scan.left,scan.top,scan.size);
                byte[] features=field.Describe();
                // Exclude the tab strip and bottom controls from the reference.
                int border=Terrain.N/14;
                for(int i=0;i<border*Terrain.N;i++)
                    features[i]=features[features.Length-i-1]=0x77;
                return features;
            }
        }

        private static void WriteRoomMaps(string directory)
        {
            using(BinaryWriter w=new BinaryWriter(File.Create("Terrain.bin")))
            {
                foreach(string id in "erangel miramar taego rondo vikendi deston paramo".Split(' '))
                {
                    byte[] pixels=File.ReadAllBytes(Path.Combine(directory,id+".raw"));
                    int size=(int)Math.Sqrt(pixels.Length);
                    if(size*size!=pixels.Length) throw new InvalidDataException();
                    w.Write(id); w.Write(new Terrain(pixels,size,0,0,size).Describe());
                }
            }
        }
    }
}
