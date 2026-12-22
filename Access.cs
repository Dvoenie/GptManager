using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Runtime.InteropServices;

public partial class Manager {
    string searchText="";
    string PrivacyPath {get{return Path.Combine(root,"privacy");}}
    bool Private {get{return File.Exists(PrivacyPath);}}
    string CardName(Account a){
        if(!Private)return a.Name;
        int n=accounts.FindIndex(x=>x.Id==(a==external?active:a.Id));
        return n<0?"Codex":Lang.Get("Профиль")+" "+(n+1);
    }
    string GroupLabel(Account a){
        return (a.Pinned?"★ ":"")+CardName(a)+(Private||String.IsNullOrEmpty(a.Group)?"":" · "+a.Group);
    }
    IEnumerable<Account> OrderedCards(IEnumerable<Account> list,string query){
        return list.Where(a=>String.IsNullOrWhiteSpace(query)||GroupLabel(a).IndexOf(query.Trim(),StringComparison.CurrentCultureIgnoreCase)>=0)
            .OrderByDescending(a=>a.Pinned).ThenBy(a=>a.SortKey);
    }
    void TogglePrivacy(){
        Flip(PrivacyPath);searchText="";notice.Text="GPT Manager";notice.ToolTip=null;
        if(tray!=null)tray.Text="GPT Manager";
        CloseMini();Draw();
    }
    void MoveCard(Account source,Account target){
        if(source==target||!accounts.Contains(source)||!accounts.Contains(target))return;
        var list=OrderedCards(accounts,"").ToList();
        int slot=list.IndexOf(target);
        list.Remove(source);list.Insert(slot,source);source.Pinned=target.Pinned;
        for(int i=0;i<list.Count;i++)list[i].SortKey=i+1;
        Save();Draw();
    }
    void Draggable(FrameworkElement box,FrameworkElement grip,Account a){
        if(a==external)return;
        Point? start=null;
        grip.Cursor=Cursors.SizeAll;
        grip.PreviewMouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(grip);};
        grip.PreviewMouseLeftButtonUp+=delegate{start=null;};
        grip.MouseMove+=(s,e)=>{
            if(start==null||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(grip)-start.Value).Length<7)return;
            start=null;
            DragDrop.DoDragDrop(grip,new DataObject("GptManager.Profile",a.Id),DragDropEffects.Move);
        };
        box.AllowDrop=true;
        box.Drop+=(s,e)=>{
            var id=e.Data.GetData("GptManager.Profile") as string;
            var from=accounts.FirstOrDefault(x=>x.Id==id);
            if(from!=null)MoveCard(from,a);
        };
    }
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    IntPtr keyWindow;
    readonly HashSet<int> registered=new HashSet<int>();
    bool Bind(int key){
        return keyWindow==IntPtr.Zero||RegisterHotKey(keyWindow,100+key,0x4003,(uint)(0x30+key%10));
    }
    void RebindKeys(){
        if(keyWindow==IntPtr.Zero)return;
        foreach(var k in registered)UnregisterHotKey(keyWindow,100+k);
        registered.Clear();
        foreach(var a in accounts.Where(x=>x.Shortcut>0)){
            if(Bind(a.Shortcut))registered.Add(a.Shortcut);
            else notice.Text=Lang.Get("Сочетание занято")+" · Ctrl+Alt+"+(a.Shortcut%10);
        }
    }
    void ValidateKey(Account a,int key){
        if(key==0)return;
        if(accounts.Any(x=>x!=a&&x.Shortcut==key))throw new Exception(Lang.Get("Сочетание занято"));
        if(!registered.Contains(key)&&keyWindow!=IntPtr.Zero){
            if(!Bind(key))throw new Exception(Lang.Get("Сочетание занято"));
            UnregisterHotKey(keyWindow,100+key);
        }
    }
    void SearchProfiles(){FindAndSelect(SelectProfile);}
    void FindAndSelect(Action<Account> select,bool forSkill=false){
        var d=new Dialog(this,Lang.Get(forSkill?"Куда установить скиллы":"Найти профиль"));
        var field=d.Field(Lang.Get("Имя или группа · ↑ ↓ Enter"),forSkill?"":searchText);
        var list=new ListBox{Height=240,Background=B(panel),Foreground=B(ink),FontSize=16,BorderThickness=new Thickness(0)};
        d.body.Children.Add(Gap(list,0,10));
        Account[] matches=null;
        Action fill=()=>{
            matches=OrderedCards(forSkill?accounts:DisplayAccounts(),field.Text).ToArray();
            list.ItemsSource=matches.Select(GroupLabel).ToArray();
            list.SelectedIndex=matches.Length>0?0:-1;
        };
        field.TextChanged+=delegate{fill();};fill();
        Account chosen=null;
        Action pick=()=>{if(list.SelectedIndex>=0){chosen=matches[list.SelectedIndex];d.Close();}};
        field.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Enter){e.Handled=true;pick();return;}
            if(e.Key==Key.Down||e.Key==Key.Up){
                list.SelectedIndex=Math.Min(matches.Length-1,Math.Max(0,list.SelectedIndex+(e.Key==Key.Down?1:-1)));
                if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
                e.Handled=true;
            }
        };
        list.MouseDoubleClick+=delegate{pick();};
        var open=Btn(Lang.Get(forSkill?"Выбрать профиль":"Показать"),pick,true);open.IsDefault=true;
        var actions=forSkill?Row(Hint(Lang.Get("Выбор не переключает аккаунт.")),open):
            Row(Hint("Ctrl + F"),Btn(Lang.Get("Фильтр"),()=>{searchText=field.Text;balanceFilter=0;d.Close();}),open);
        d.body.Children.Add(Gap(actions,0,16));
        editing=true;try{d.ShowDialog();}finally{editing=false;Draw();}
        if(chosen!=null)select(chosen);
    }
    bool showPauses;
    void QuickTools(Button status){
        if(status==null){
            rows.Children.Add(Btn(Lang.Get("Скрывать имена и почту"),TogglePrivacy,false,gold));
            return;
        }
        var rules=Btn(Lang.Get("Правила"),ShowRules,false,soft,gear,Lang.Get("Правила перехода"),true);
        var label=T(NextLabel(),14,ink,true);
        status.Margin=new Thickness(0);
        var pause=Paused
            ?Btn(Lang.Get("Возобновить")+" · "+pausedUntil.ToLocalTime().ToString("HH:mm"),()=>PauseFor(0),false,gold,clock)
            :Btn(Lang.Get("Пауза"),()=>{showPauses=!showPauses;Draw();},false,showPauses?gold:soft,"M8 5 V19 M16 5 V19",Lang.Get("Приостановить переходы"),true);
        var summary=new DockPanel();
        summary.Children.Add(status);
        summary.Children.Add(Gap(new Border{Width=1,Height=18,Background=B("#46484B")},8,0,15));
        summary.Children.Add(label);
        var tools=Stack(Row(summary,rules,pause));
        if(showPauses&&!Paused){
            var times=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            foreach(var m in new[]{15,30,60})
                times.Children.Add(Btn(m+Lang.Get(" мин"),()=>{showPauses=false;PauseFor(m);},false,soft));
            tools.Children.Add(Gap(times,0,4,0,4));
        }
        rows.Children.Add(Gap(Wrap(tools,panel,10,new Thickness(6,4,8,4)),0,12));
        if(searchText!=""){
            var clear=Btn("×  "+searchText,()=>{searchText="";Draw();},false,gold);
            clear.HorizontalAlignment=HorizontalAlignment.Left;rows.Children.Add(clear);
        }
    }
}
