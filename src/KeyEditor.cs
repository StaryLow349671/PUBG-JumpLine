using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace JumpLine
{
    internal sealed partial class MainPanel
    {
        private string configFile,returnPage;
        private KeyMap currentKeys,customKeys,draft;
        private int recording;
        internal Func<ModifierKeys> ReadModifiers=()=>Keyboard.Modifiers;
        private readonly Dictionary<int,Button> cells=new Dictionary<int,Button>();
        private const string EditHint="点击右侧键位，再按新键。支持 Ctrl、Alt、Shift 组合。";

        private void SetupEditor(string path,bool isolated)
        {
            configFile=isolated && path!=null ? path+".early02" : path;
            if(File.Exists(configFile)) path=configFile;
            else if(isolated && path!=null && File.Exists(path+".early01")) path+=".early01";
            string mode; bool failed;
            customKeys=KeyMap.Load(path,out mode,out failed);
            Option(mode).IsChecked=true;
            ShowKeys(mode);
            if(failed) Text("Status").Text="读取键位失败，已使用默认 F 键";
            foreach(string name in new[]{"Plain","Control","Custom"})
            {
                string choice=name;
                Option(choice).Checked+=delegate {
                    ShowKeys(choice);
                    if(draft==null && !Persist(customKeys,choice)) Text("Status").Text="本次已切换，未能写入键位设置";
                };
            }
            foreach(int id in Hotkey.All)
            {
                int command=id;
                Grid row=new Grid {Height=40,Margin=new Thickness(12,0,9,0)};
                var title=new TextBlock {Text=Hotkey.Title(id),VerticalAlignment=VerticalAlignment.Center};
                var button=new Button {MinWidth=96,Height=30,Padding=new Thickness(10,2,10,2),
                    HorizontalAlignment=HorizontalAlignment.Right,FontSize=13,FontWeight=FontWeights.DemiBold};
                System.Windows.Automation.AutomationProperties.SetName(button,"修改"+title.Text+"快捷键");
                button.Click+=delegate { Record(command); };
                cells.Add(id,button);
                row.Children.Add(title);
                row.Children.Add(button);
                Get<StackPanel>("KeyRows").Children.Add(row);
            }
            Get<Button>("EditKeys").Click+=delegate { Edit("Shortcuts"); };
            Get<Button>("EditMore").Click+=delegate { Edit("Details"); };
            Get<Button>("CancelEdit").Click+=delegate { EndEdit(); };
            Get<Button>("DefaultKeys").Click+=delegate {
                draft=KeyMap.Preset(false);
                Record(0);
                Text("KeyHint").Text="已还原为默认 F 键，保存后生效。";
            };
            Get<Button>("SaveKeys").Click+=delegate { SaveEditor(); };
            Home.PreviewKeyDown+=CaptureBinding;
            Home.Deactivated+=delegate { if(recording!=0) Record(0); };
        }
        private void ShowKeys(string mode)
        {
            currentKeys=mode=="Custom" ? customKeys : KeyMap.Preset(mode=="Control");
            foreach(int id in Hotkey.All) Text("Key"+id).Text=currentKeys.Label(id);
            Layer.Canvas.Bindings=currentKeys;
            Text("Status").Text=string.Format(initial,currentKeys.Label(Hotkey.Toggle),currentKeys.Label(Hotkey.Scan));
            ArmWake();
        }
        private bool Persist(KeyMap map,string mode)
        {
            try { map.Save(configFile,mode); return true; }
            catch(IOException) { return false; }
            catch(UnauthorizedAccessException) { return false; }
        }
        private void Edit(string page)
        {
            if(Active) return;
            returnPage=page;
            draft=customKeys.Copy();
            ArmWake();
            ShowPage("Editor");
            Get<ScrollViewer>("KeyScroll").ScrollToTop();
            Record(0);
        }
        private void EndEdit()
        {
            recording=0;
            draft=null;
            ArmWake();
            ShowPage(returnPage);
        }
        internal void Record(int id)
        {
            recording=id;
            foreach(var pair in cells)
            {
                bool listening=pair.Key==id;
                pair.Value.Content=listening ? "请按键…" : draft.Label(pair.Key);
                pair.Value.Background=Ink.Color(listening ? "#0067C0" : "#EDF4FC");
                pair.Value.Foreground=listening ? Brushes.White : Ink.Color("#075CA5");
            }
            Text("KeyHint").Foreground=Ink.Color("#506071");
            Text("KeyHint").Text=id==0 ? EditHint : "正在设置「"+Hotkey.Title(id)+"」，按 Esc 取消录入。";
            if(id!=0) cells[id].BringIntoView();
        }
        private void Warn(string message)
        {
            Text("KeyHint").Foreground=Ink.Color("#A64100");
            Text("KeyHint").Text=message;
        }
        private void CaptureBinding(object sender,KeyEventArgs e)
        {
            if(draft==null) return;
            Key key=e.Key==Key.System ? e.SystemKey : e.Key==Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if(key==Key.Escape)
            {
                e.Handled=true;
                if(!e.IsRepeat) { if(recording!=0) Record(0); else EndEdit(); }
                return;
            }
            if(recording==0) return;
            e.Handled=true;
            if(e.IsRepeat || key==Key.LeftCtrl || key==Key.RightCtrl || key==Key.LeftAlt ||
                key==Key.RightAlt || key==Key.LeftShift || key==Key.RightShift) return;
            Bind(new Chord((uint)KeyInterop.VirtualKeyFromKey(key),(uint)ReadModifiers()));
        }
        internal void Bind(Chord chord)
        {
            if(recording==0) return;
            if(!chord.Valid) { Warn("该按键不可用，请换一个键，或按 Esc 取消。"); return; }
            int id=recording;
            int swap=draft.Assign(id,chord);
            Record(0);
            Text("KeyHint").Text=swap==0 ? Hotkey.Title(id)+" 已设为 "+chord+"，保存后生效。" :
                "已与「"+Hotkey.Title(swap)+"」交换键位，保存后生效。";
        }
        private void SaveEditor()
        {
            if(recording!=0) { Warn("请先按下新键，或按 Esc 取消录入。"); return; }
            // Test the entire profile while paused. Release the temporary registrations immediately.
            if(Keys!=null)
            {
                var probe=new ShortcutSet(new WindowInteropHelper(Home).Handle){Bindings=draft};
                string problem;
                try { problem=probe.Claim(); }
                finally { probe.Release(false); }
                if(problem!=null)
                {
                    int id=Array.Find(Hotkey.All,k=>draft.Label(k)==problem);
                    cells[id].BringIntoView();
                    Warn(problem+" 已被占用，请修改「"+Hotkey.Title(id)+"」。");
                    return;
                }
            }
            if(!Persist(draft,"Custom")) { Warn("无法保存，请检查本地文件夹的写入权限。"); return; }
            customKeys=draft;
            if(Option("Custom").IsChecked==true) ShowKeys("Custom");
            else Option("Custom").IsChecked=true;
            EndEdit();
        }
    }
}
