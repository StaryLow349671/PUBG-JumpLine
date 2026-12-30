using System;
using System.Collections.Generic;
using System.IO;

namespace JumpLine
{
    // ModifierKeys and RegisterHotKey use the same bits for Alt, Ctrl and Shift.
    internal struct Chord
    {
        internal readonly uint KeyCode, Mods;
        internal Chord(uint key, uint mods) { KeyCode=key; Mods=mods; }
        internal bool Valid
        {
            get
            {
                uint v=KeyCode;
                if(Mods>7 || v==0x7B || (v==0x73 && (Mods&1)!=0)) return false;
                return (v>=0x30 && v<=0x39) || (v>=0x41 && v<=0x5A) ||
                    (v>=0x60 && v<=0x87 && v!=0x6C) || (v>=0x20 && v<=0x28) ||
                    v==0x2D || v==0x2E || v==8 || v==9 || v==13 ||
                    (v>=0xBA && v<=0xC0) || (v>=0xDB && v<=0xDE);
            }
        }
        private string Name()
        {
            uint v=KeyCode;
            if(v>=0x70 && v<=0x87) return "F"+(v-0x6F);
            if(v>=0x60 && v<=0x69) return "Num"+(v-0x60);
            if(v>=0x6A && v<=0x6F) return "Num"+"*+,-./"[(int)v-0x6A];
            if(v>=0xBA && v<=0xC0) return ";=,-./\x60"[(int)v-0xBA].ToString();
            if(v>=0xDB && v<=0xDE) return "[\\]'"[(int)v-0xDB].ToString();
            if(v>=0x20 && v<=0x28) return new[]{"Space","PgUp","PgDn","End","Home","←","↑","→","↓"}[v-0x20];
            switch(v)
            {
                case 8: return "Backspace";
                case 9: return "Tab";
                case 13: return "Enter";
                case 0x2D: return "Ins";
                case 0x2E: return "Del";
                default: return ((char)v).ToString();
            }
        }
        public override string ToString()
        {
            return ((Mods&2)!=0 ? "Ctrl+" : "")+((Mods&1)!=0 ? "Alt+" : "")+((Mods&4)!=0 ? "Shift+" : "")+Name();
        }
    }

    internal sealed class KeyMap
    {
        private readonly Dictionary<int,Chord> bindings=new Dictionary<int,Chord>();
        internal Chord this[int id] { get { return bindings[id]; } }
        internal string Label(int id) { return this[id].ToString(); }
        internal static KeyMap Preset(bool ctrl)
        {
            var map=new KeyMap();
            uint mods=ctrl?2u:0u;
            foreach(int id in Hotkey.All)
            {
                map.bindings.Add(id,DefaultChord(id,mods));
            }
            return map;
        }
        private static Chord DefaultChord(int id,uint mods)
        {
            switch(id)
            {
                case Hotkey.Rooms: return new Chord(0x74,mods);          // F5
                case Hotkey.Scan: return new Chord(0x70,mods);           // F1
                case Hotkey.Landing: return new Chord(0x71,mods);        // F2
                case Hotkey.Measure: return new Chord(0x72,mods);        // F3
                case Hotkey.UndoMeasure: return new Chord(0x72,mods|4u); // Shift+F3
                case Hotkey.ClearMeasure: return new Chord(0x73,mods);   // F4
                case Hotkey.Toggle: return new Chord(0x78,mods);         // F9
                case Hotkey.MoveHud: return new Chord(0x78,mods|4u);     // Shift+F9
                case Hotkey.Clear: return new Chord(0x79,mods);          // F10
                default: throw new ArgumentOutOfRangeException("id");
            }
        }
        internal KeyMap Copy()
        {
            var map=new KeyMap();
            foreach(var pair in bindings) map.bindings.Add(pair.Key,pair.Value);
            return map;
        }
        internal int Assign(int id,Chord value)
        {
            if(!value.Valid) throw new ArgumentException("Invalid shortcut");
            int swap=Array.Find(Hotkey.All,k=>k!=id && this[k].Equals(value));
            if(swap!=0) bindings[swap]=this[id];
            bindings[id]=value;
            return swap;
        }
        internal static KeyMap Load(string file,out string mode,out bool failed)
        {
            mode="Plain"; failed=false;
            if(file==null || !File.Exists(file)) return Preset(false);
            try
            {
                string[] lines=File.ReadAllLines(file);
                if(lines.Length<Hotkey.All.Length+1 ||
                    (lines[0]!="Plain" && lines[0]!="Control" && lines[0]!="Custom")) throw new InvalidDataException();
                var map=new KeyMap();
                for(int i=1;i<lines.Length;i++)
                {
                    string[] row=lines[i].Split(',');
                    int id; uint key,mods;
                    if(row.Length!=3 || !int.TryParse(row[0],out id) || !uint.TryParse(row[1],out key) ||
                        !uint.TryParse(row[2],out mods)) throw new InvalidDataException();
                    if(id==8 || id==18) continue; // removed 修正航线 / 反转航向 entries in older configs
                    if(Array.IndexOf(Hotkey.All,id)<0 || map.bindings.ContainsKey(id)) throw new InvalidDataException();
                    var chord=new Chord(key,mods);
                    if(!chord.Valid || map.bindings.ContainsValue(chord)) throw new InvalidDataException();
                    map.bindings.Add(id,chord);
                }
                if(map.bindings.Count!=Hotkey.All.Length) throw new InvalidDataException();
                mode=lines[0];
                return map;
            }
            catch(IOException) { failed=true; }
            catch(InvalidDataException) { failed=true; }
            catch(UnauthorizedAccessException) { failed=true; }
            return Preset(false);
        }
        internal void Save(string file,string mode)
        {
            if(file==null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var lines=new List<string>{mode};
            foreach(int id in Hotkey.All) lines.Add(id+","+this[id].KeyCode+","+this[id].Mods);
            string tmp=file+".tmp";
            File.WriteAllLines(tmp,lines);
            if(File.Exists(file)) File.Replace(tmp,file,null);
            else File.Move(tmp,file);
        }
    }
}
