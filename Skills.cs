using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

public partial class Manager {
    const string skillIcon="M4 3 H10 V9 H4 Z M14 3 H20 V9 H14 Z M4 13 H10 V19 H4 Z M17 12 V20 M13 16 H21";
    const string searchIcon="M16 16 L22 22 M18 10 A8 8 0 1 1 2 10 A8 8 0 1 1 18 10";
    class Skill {
        public readonly string Id,Title,Summary,Icon,Color;
        public Skill(string id,string title,string summary,string icon,string color){
            Id=id;Title=title;Summary=summary;Icon=icon;Color=color;
        }
        public string Url {get{return Id=="ui-research"
            ?"https://github.com/emilkowalski/skills/tree/82d613b20ae1ef6e8c1951232d8f8edabf784f95/skills/ui-research"
            :"https://github.com/openai/skills/tree/49f948faa9258a0c61caceaf225e179651397431/skills/.curated/"+Id;}}
    }
    static readonly Skill[] catalog={
        new Skill("ui-research","UI Research","Сравнить интерфейсы и обосновать решение для проекта.",searchIcon,"#C5ADFF"),
        new Skill("playwright","Playwright","Проверить сценарий в браузере. Нужен Node.js с npx.","M3 4 H21 V20 H3 Z M3 9 H21 M8 14 L11 17 L16 12","#83D7B3"),
        new Skill("pdf","PDF","Читать и создавать PDF. Для проверки вёрстки нужен Poppler.","M5 2 H14 L19 7 V22 H5 Z M14 2 V7 H19 M9 12 H15 M9 16 H13","#FFA695"),
        new Skill("screenshot","Screenshot","Снять экран, окно или выделенную область.","M3 7 V3 H7 M17 3 H21 V7 M3 17 V21 H7 M17 21 H21 V17 M7 8 H17 V16 H7 Z","#92C9FF"),
        new Skill("gh-fix-ci","GitHub Actions","Найти причину сбоя проверок в PR. Нужны gh и Python.","M5 12 L10 17 L20 6","#88DAB7"),
        new Skill("gh-address-comments","GitHub Review","Разобрать комментарии к PR. Нужны gh и Python.","M3 4 H21 V17 H11 L5 21 V17 H3 Z M7 9 H17 M7 12 H14","#E3B4FF"),
        new Skill("jupyter-notebook","Jupyter Notebook","Создать блокнот для экспериментов и анализа данных.",graph,"#F8BF72"),
        new Skill("aspnet-core","ASP.NET Core","Разработать или проверить веб-приложение на .NET.","M8 5 L2 12 L8 19 M16 5 L22 12 L16 19 M14 3 L10 21","#BBA4FC"),
        new Skill("winui-app","WinUI 3","Спроектировать и собрать приложение для Windows.",windowsIcon,"#89C1FF")
    };

    Account skillProfile;
    string SkillRoot {get{
        string dir=Environment.GetCommandLineArgs().Contains("--test")
            ?Path.Combine(root,"demo-skills",skillProfile.Id):Profile(skillProfile);
        return Path.Combine(dir,"codex","skills");
    }}
    bool SkillPresent(Skill item){
        return File.Exists(Path.Combine(SkillRoot,item.Id,"SKILL.md"));
    }
    // Only the embedded catalog is accepted. Publish a complete folder in one rename.
    static void InstallSkill(Skill item,string folder){
        if(!catalog.Contains(item))throw new InvalidDataException();
        var target=Path.Combine(folder,item.Id);
        if(Directory.Exists(target)||File.Exists(target))throw new IOException();
        Directory.CreateDirectory(folder);
        var stage=Path.Combine(folder,".install-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try{
            using(var data=typeof(Manager).Assembly.GetManifestResourceStream("skills.zip"))
            using(var zip=new ZipArchive(data,ZipArchiveMode.Read)){
                string prefix=item.Id+"/";
                foreach(var entry in zip.Entries.Where(x=>x.FullName.StartsWith(prefix,StringComparison.Ordinal))){
                    string name=entry.FullName.Substring(prefix.Length);
                    if(name.Split('/').Any(s=>s==""||s=="."||s==".."||s.IndexOfAny(Path.GetInvalidFileNameChars())>=0))
                        throw new InvalidDataException();
                    var dest=Path.Combine(stage,name);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using(var input=entry.Open())
                    using(var output=File.Open(dest,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
                }
            }
            if(!File.Exists(Path.Combine(stage,"SKILL.md")))throw new InvalidDataException();
            Directory.Move(stage,target);
        }finally{
            if(Directory.Exists(stage))Directory.Delete(stage,true);
        }
    }

    bool installedOnly;
    string skillQuery="";
    TextBox skillSearch;
    readonly StackPanel skillResults=new StackPanel();
    void FocusSkills(){if(skillSearch!=null){skillSearch.Focus();skillSearch.SelectAll();}}
    void SkillsPage(){
        skillSearch=null;
        if(!accounts.Contains(skillProfile))skillProfile=accounts.FirstOrDefault(x=>x.Id==active)??accounts.FirstOrDefault();
        if(skillProfile==null){
            rows.Children.Add(T(Lang.Get("Скиллы"),25,ink,true));
            rows.Children.Add(Gap(Hint(Lang.Get("Сначала добавьте профиль для установки скиллов.")),0,12));
            var add=Btn(Lang.Get("Добавить аккаунт"),()=>Edit(null),true,null,plus);
            add.HorizontalAlignment=HorizontalAlignment.Left;add.Margin=new Thickness(0,16,0,0);
            rows.Children.Add(add);
            return;
        }
        var choose=Btn(Lang.Get("Профиль")+" · "+CardName(skillProfile),()=>FindAndSelect(a=>{
            skillProfile=a;Draw();
        },true),false,gold,people,Lang.Get("Куда установить скиллы"));
        choose.MaxWidth=285;
        var title=Row(T(Lang.Get("Скиллы"),25,ink,true),choose,Btn(Lang.Get("Открыть папку"),()=>{
            Directory.CreateDirectory(SkillRoot);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SkillRoot){UseShellExecute=true});
        },false,soft,folderIcon,null,true));
        rows.Children.Add(title);
        rows.Children.Add(Gap(Hint(Lang.Get("Установка в выбранный профиль Codex без сети. Скрипты при установке не запускаются.")),0,3,0,14));
        skillSearch=new TextBox{Text=skillQuery,Background=System.Windows.Media.Brushes.Transparent,
            BorderThickness=new Thickness(0),CaretBrush=B(ink),Foreground=B(ink),FontSize=15,VerticalContentAlignment=VerticalAlignment.Center,MaxLength=80};
        string hint=Lang.Get("Найти скилл")+"    Ctrl + F";
        System.Windows.Automation.AutomationProperties.SetName(skillSearch,hint);
        var placeholder=T(hint,13,muted);placeholder.IsHitTestVisible=false;
        var field=new Grid();field.Children.Add(placeholder);field.Children.Add(skillSearch);
        var clear=Btn("",()=>{skillSearch.Clear();FocusSkills();},false,muted,"M6 6 L18 18 M6 18 L18 6",Lang.Get("Очистить поиск"),true);
        clear.Height=30;
        var box=Wrap(Row(WithIcon(searchIcon,field),clear),sidebar,9,new Thickness(12,0,4,0));
        box.Height=38;box.BorderThickness=new Thickness(1);box.BorderBrush=B(line);
        skillSearch.GotKeyboardFocus+=delegate{box.BorderBrush=B(gold);};
        skillSearch.LostKeyboardFocus+=delegate{box.BorderBrush=B(line);};
        skillSearch.KeyDown+=(s,e)=>{if(e.Key==Key.Escape){skillSearch.Clear();e.Handled=true;}};
        var filters=new StackPanel{Orientation=Orientation.Horizontal};
        Action refresh=null;
        refresh=()=>{
            skillQuery=skillSearch.Text;
            placeholder.Visibility=skillQuery.Length==0?Visibility.Visible:Visibility.Collapsed;
            clear.Visibility=skillQuery.Length==0?Visibility.Collapsed:Visibility.Visible;
            filters.Children.Clear();
            foreach(bool only in new[]{false,true}){
                bool selected=installedOnly==only;
                var b=Btn(Lang.Get(only?"Установленные":"Все")+"  "+(only?catalog.Count(SkillPresent):catalog.Length),
                    ()=>{installedOnly=only;refresh();},false,selected?gold:soft,null,null,true);
                if(selected)b.Background=B(SelectedTone);
                filters.Children.Add(b);
            }
            DrawSkillResults();
        };
        skillSearch.TextChanged+=delegate{refresh();};
        rows.Children.Add(Gap(Row(box,filters),0,0,0,12));
        rows.Children.Add(skillResults);
        rows.Children.Add(Gap(Hint(Lang.Get("Если скилл не появился, перезапустите Codex. Зависимости устанавливаются отдельно.")),0,12,0,12));
        refresh();
    }
    void DrawSkillResults(){
        skillResults.Children.Clear();
        foreach(var item in catalog){
            bool present=SkillPresent(item);
            string summary=Lang.Get(item.Summary);
            if((installedOnly&&!present)||(item.Id+" "+item.Title+" "+summary).IndexOf(skillQuery.Trim(),StringComparison.OrdinalIgnoreCase)<0)continue;
            var mark=Wrap(Glyph(item.Icon,item.Color,21),"#191B20",10,new Thickness(0));
            mark.Width=mark.Height=42;mark.VerticalAlignment=VerticalAlignment.Center;
            var left=new DockPanel();left.Children.Add(Gap(mark,0,0,14));
            var name=new StackPanel{Orientation=Orientation.Horizontal};
            name.Children.Add(T(item.Title,16,ink,true));
            name.Children.Add(Gap(T(item.Id=="ui-research"?"Emil Kowalski":"OpenAI",12,muted),10));
            left.Children.Add(Stack(name,Gap(Hint(summary),0,3)));
            var source=Btn("",()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Url){UseShellExecute=true}),
                false,muted,arrow,Lang.Get("Исходный код")+" · "+item.Id,true);
            var install=Btn(Lang.Get(present?"Установлен":"Установить"),()=>{
                try{
                    if(!accounts.Contains(skillProfile))return;
                    InstallSkill(item,SkillRoot);
                    notice.Text=item.Title+" · "+Lang.Get("Установлен")+" · "+CardName(skillProfile);
                    Draw();
                }catch(Exception){
                    MessageBox.Show(this,Lang.Get("Установка не удалась. Проверьте права доступа и существующую папку. Файлы не заменены.")+"\n"+item.Id,"GPT Manager");
                    Draw();
                }
            },false,present?green:ink,present?tick:plus,item.Id,present);
            install.IsEnabled=!present;
            install.Width=142;install.Padding=new Thickness(4,0,4,0);
            System.Windows.Automation.AutomationProperties.SetName(install,Lang.Get(present?"Установлен":"Установить")+" "+item.Title);
            if(skillResults.Children.Count>0)skillResults.Children.Add(Rule());
            skillResults.Children.Add(Gap(Row(left,source,install),0,13,0,13));
        }
        if(skillResults.Children.Count==0){
            skillResults.Children.Add(Gap(Hint(Lang.Get(installedOnly&&skillQuery.Trim()==""?"Установленных скиллов из каталога пока нет.":"Ничего не найдено. Измените запрос или фильтр.")),0,16));
        }
    }
    static void TestSkills(){
        Check(typeof(Manager).Assembly.GetManifestResourceNames().Contains("skills.zip"));
        string folder=Path.Combine(root,"install-tests");
        foreach(var item in catalog){
            InstallSkill(item,folder);
            var path=Path.Combine(folder,item.Id,"SKILL.md");
            Check(File.ReadAllLines(path)[1].Replace("\"","").Trim()=="name: "+item.Id);
            Check(Directory.GetFiles(Path.GetDirectoryName(path),"LICENSE*").Length>0);
            File.WriteAllText(path,"custom");
            try{InstallSkill(item,folder);Check(false);}catch(IOException){}
            Check(File.ReadAllText(path)=="custom");
        }
        Check(Directory.GetDirectories(folder).Length==catalog.Length);
    }
}
