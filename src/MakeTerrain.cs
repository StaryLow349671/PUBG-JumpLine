using System;
using System.IO;
namespace JumpLine
{
    internal static class MakeTerrain
    {
        public static void Main(string[] args)
        {
            using(BinaryWriter w=new BinaryWriter(File.Create("Terrain.bin")))
            {
                foreach(string id in "erangel miramar taego rondo vikendi deston paramo".Split(' '))
                {
                    byte[] pixels=File.ReadAllBytes(Path.Combine(args[0],id+".raw"));
                    int size=(int)Math.Sqrt(pixels.Length);
                    if(size*size!=pixels.Length) throw new InvalidDataException();
                    w.Write(id); w.Write(new Terrain(pixels,size,0,0,size).Describe());
                }
            }
        }
    }
}
