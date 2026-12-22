using System;
using System.IO;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

public partial class Manager {
    const string skillIcon="M4 3 H10 V9 H4 Z M14 3 H20 V9 H14 Z M4 13 H10 V19 H4 Z M17 12 V20 M13 16 H21";
    const string searchIcon="M16 16 L22 22 M18 10 A8 8 0 1 1 2 10 A8 8 0 1 1 18 10";
    class SkillCategory {
        public readonly string Name,Icon,Color;
        public SkillCategory(string name,string icon,string color){Name=name;Icon=icon;Color=color;}
    }
    static readonly Dictionary<string,SkillCategory> skillCategories=new Dictionary<string,SkillCategory>{
        {"design",new SkillCategory("Дизайн",pencil,"#D7AEFF")},
        {"agents",new SkillCategory("ИИ и агенты","M12 2 Q13 11 22 12 Q13 13 12 22 Q11 13 2 12 Q11 11 12 2 Z","#FFCC82")},
        {"planning",new SkillCategory("Планирование","M3 5 L5 7 L8 3 M11 5 H21 M3 13 L5 15 L8 11 M11 13 H21 M11 20 H21","#8FD2F8")},
        {"code",new SkillCategory("Разработка","M8 5 L2 12 L8 19 M16 5 L22 12 L16 19 M14 3 L10 21","#BBA4FC")},
        {"git",new SkillCategory("Git и релизы","M6 3 A3 3 0 1 1 5.99 3 M6 15 A3 3 0 1 1 5.99 15 M18 3 A3 3 0 1 1 17.99 3 M6 9 V15 Q18 15 18 9","#FFAC8B")},
        {"testing",new SkillCategory("Тестирование","M3 5 H21 V20 H3 Z M7 12 L11 16 L17 9","#84DCBB")},
        {"web",new SkillCategory("Веб-разработка","M2 12 A10 10 0 1 1 2 12.01 M2 12 H22 M12 2 Q3 12 12 22 Q21 12 12 2","#8DC7FF")},
        {"mobile",new SkillCategory("Мобильные приложения","M6 2 H18 V22 H6 Z M11 18 H13","#ACBFFF")},
        {"docs",new SkillCategory("Документы","M5 2 H14 L19 7 V22 H5 Z M14 2 V7 H19 M9 12 H15 M9 16 H13","#FFC08B")},
        {"media",new SkillCategory("Видео и звук","M3 4 H21 V20 H3 Z M10 8 L16 12 L10 16 Z","#EE9FBE")},
        {"cloud",new SkillCategory("Облако и DevOps","M7 19 H18 A5 5 0 0 0 18 9 A7 7 0 0 0 5 10 A4.6 4.6 0 0 0 7 19 Z","#86C6FF")},
        {"data",new SkillCategory("Данные и ML",graph,"#88DBD1")},
        {"business",new SkillCategory("Продукт и продажи","M3 7 H21 V20 H3 Z M8 7 V3 H16 V7 M3 12 H21 M12 11 V14","#EFBC86")},
        {"marketing",new SkillCategory("Маркетинг и SEO","M3 10 L20 4 V18 L3 13 Z M6 14 L9 21 H12 L10 15","#FDB1D0")},
        {"google",new SkillCategory("Google Workspace",windowsIcon,"#8EDBA1")}
    };
    static readonly Skill[] catalog={
        new Skill("ui-research","UI Research","Сравнить интерфейсы и обосновать решение для проекта.",searchIcon,"#C5ADFF","design"),
        new Skill("playwright","Playwright","Проверить сценарий в браузере. Нужен Node.js с npx.","M3 4 H21 V20 H3 Z M3 9 H21 M8 14 L11 17 L16 12","#83D7B3","testing"),
        new Skill("pdf","PDF","Читать и создавать PDF. Для проверки вёрстки нужен Poppler.","M5 2 H14 L19 7 V22 H5 Z M14 2 V7 H19 M9 12 H15 M9 16 H13","#FFA695","docs"),
        new Skill("screenshot","Screenshot","Снять экран, окно или выделенную область.","M3 7 V3 H7 M17 3 H21 V7 M3 17 V21 H7 M17 21 H21 V17 M7 8 H17 V16 H7 Z","#92C9FF","media"),
        new Skill("gh-fix-ci","GitHub Actions","Найти причину сбоя проверок в PR. Нужны gh и Python.","M5 12 L10 17 L20 6","#88DAB7","git"),
        new Skill("gh-address-comments","GitHub Review","Разобрать комментарии к PR. Нужны gh и Python.","M3 4 H21 V17 H11 L5 21 V17 H3 Z M7 9 H17 M7 12 H14","#E3B4FF","git"),
        new Skill("jupyter-notebook","Jupyter Notebook","Создать блокнот для экспериментов и анализа данных.",graph,"#F8BF72","data"),
        new Skill("aspnet-core","ASP.NET Core","Разработать или проверить веб-приложение на .NET.","M8 5 L2 12 L8 19 M16 5 L22 12 L16 19 M14 3 L10 21","#BBA4FC","code"),
        new Skill("winui-app","WinUI 3","Спроектировать и собрать приложение для Windows.",windowsIcon,"#89C1FF","code")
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
    const int skillPageSize=15;
    const string downloadGlyph="M12 3 V15 M7 10 L12 15 L17 10 M3 16 V21 H21 V16";
    static readonly string[] featuredSkills={
        "find-skills","frontend-design","agent-browser","brainstorming","vercel-react-best-practices",
        "web-design-guidelines","grill-me","remotion-best-practices","supabase-postgres-best-practices",
        "systematic-debugging","docx","playwright","xlsx","mcp-builder","handoff"
    };
    bool installedOnly,offlineSkills;
    int skillPage;
    string skillQuery="",skillCategory="";
    TextBox skillSearch;
    readonly StackPanel skillResults=new StackPanel();
    StackPanel skillToolbar;
    readonly HashSet<string> installedSkills=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource skillTransfer;
    Skill downloading;
    Account downloadProfile;

    void FocusSkills(){if(skillSearch!=null){skillSearch.Focus();skillSearch.SelectAll();}}
    void ScanSkills(){
        installedSkills.Clear();
        if(skillProfile==null)return;
        try{
            if(Directory.Exists(SkillRoot)){
                var dirs=new HashSet<string>(Directory.GetDirectories(SkillRoot).Select(Path.GetFileName),StringComparer.OrdinalIgnoreCase);
                foreach(var item in skillCatalog.Value)
                    if(dirs.Contains(item.Id)&&SkillPresent(item))installedSkills.Add(item.Id);
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void SkillsPage(){
        if(!accounts.Contains(skillProfile))skillProfile=accounts.FirstOrDefault(x=>x.Id==active)??accounts.FirstOrDefault();
        ScanSkills();
        var choose=skillProfile==null?Btn(Lang.Get("Добавить аккаунт"),()=>Edit(null),true,null,plus):
            Btn(Lang.Get("Профиль")+" · "+CardName(skillProfile),()=>FindAndSelect(a=>{
                skillProfile=a;skillPage=0;Draw();
            },true),false,gold,people,Lang.Get("Куда установить скиллы"));
        choose.MaxWidth=265;
        var openFolder=Btn(Lang.Get("Открыть папку"),()=>{
            Directory.CreateDirectory(SkillRoot);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SkillRoot){UseShellExecute=true});
        },false,soft,folderIcon,null,true);
        if(skillProfile==null)openFolder.Visibility=Visibility.Collapsed;
        rows.Children.Add(Row(T(Lang.Get("Скиллы"),25,ink,true),choose,openFolder));
        rows.Children.Add(skillStatus);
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
        Action searchChanged=()=>{
            skillQuery=skillSearch.Text;
            placeholder.Visibility=skillQuery.Length==0?Visibility.Visible:Visibility.Collapsed;
            clear.Visibility=skillQuery.Length==0?Visibility.Collapsed:Visibility.Visible;
        };
        searchChanged();
        skillSearch.TextChanged+=delegate{searchChanged();ChangeSkillPage(0);};
        skillToolbar=new StackPanel();
        rows.Children.Add(Gap(Row(box,skillToolbar),0,0,0,8));
        rows.Children.Add(skillNavigation);
        rows.Children.Add(skillResults);
        rows.Children.Add(Gap(Hint(Lang.Get("Если скилл не появился, перезапустите Codex. Зависимости устанавливаются отдельно.")),0,12,0,12));
        DrawSkillResults();
    }
    readonly StackPanel skillNavigation=new StackPanel();
    void ChangeSkillPage(int index){
        skillPage=index;scroll.ScrollToTop();DrawSkillResults();
    }
    string CategoryLabel(string key){return Lang.Get(key==""?"Все категории":skillCategories[key].Name);}
    void ChooseSkillCategory(){
        var d=new Dialog(this,Lang.Get("Категории скиллов")){Width=620};
        d.body.Children.Add(SkillCategoryGrid(key=>{skillCategory=key;skillPage=0;d.Close();}));
        var close=Btn(Lang.Get("Отмена"),d.Close);
        close.IsCancel=true;close.HorizontalAlignment=HorizontalAlignment.Right;
        d.body.Children.Add(Gap(close,0,12));
        editing=true;try{d.ShowDialog();}finally{editing=false;Draw();}
    }
    FrameworkElement SkillCategoryGrid(Action<string> select){
        var grid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Margin=new Thickness(-4,12,-4,0)};
        foreach(string key in new[]{""}.Concat(skillCategories.Keys)){
            var category=key==""?new SkillCategory("",skillIcon,gold):skillCategories[key];
            int count=FilteredSkills(key).Count();
            var b=Btn(CategoryLabel(key),()=>select(key),false,null,null,null,true);
            b.Content=Row(WithIcon(category.Icon,T(CategoryLabel(key),14,key==skillCategory?gold:ink),category.Color,18),T(count.ToString(),13,muted));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.Background=B(key==skillCategory?SelectedTone:panel);
            b.Padding=new Thickness(10,0,10,0);b.Height=41;b.Margin=new Thickness(4);
            grid.Children.Add(b);
        }
        return grid;
    }
    IEnumerable<Skill> FilteredSkills(string category){
        string[] words=skillQuery.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
        foreach(var item in skillCatalog.Value){
            if((category!=""&&item.Category!=category)||(installedOnly&&!installedSkills.Contains(item.Id))||(offlineSkills&&item.Online))continue;
            if(words.Length>0){
                string text=String.Join(" ",item.Id,item.Title,item.Ru,item.En,item.Description,item.Author,item.Repo,skillCategories[item.Category].Name,CategoryLabel(item.Category));
                if(!words.All(word=>text.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0))continue;
            }
            yield return item;
        }
    }
    int SkillOrder(Skill item){
        if(String.Equals(item.Id,skillQuery.Trim(),StringComparison.OrdinalIgnoreCase))return -1;
        int n=Array.IndexOf(featuredSkills,item.Id);
        return n<0?featuredSkills.Length:n;
    }
    readonly StackPanel skillStatus=new StackPanel();
    void DrawSkillResults(){
        skillStatus.Children.Clear();
        if(skillTransfer==null){
            skillStatus.Children.Add(Gap(Hint(Lang.Get(skillProfile==null?"Сначала добавьте профиль для установки скиллов.":
                "Скиллы с GitHub загрузятся при установке. Скрипты при установке не запускаются.")),0,3,0,12));
        }else{
            var cancel=Btn(Lang.Get("Отменить"),()=>{if(skillTransfer!=null)skillTransfer.Cancel();},false,amber,null,null,true);
            var status=T(Lang.Get("Загрузка с GitHub")+" · "+downloading.Title+" · "+CardName(downloadProfile),13,soft);
            skillStatus.Children.Add(Row(WithIcon(clock,status,amber),cancel));
        }
        skillToolbar.Children.Clear();
        var filters=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(string filter in new[]{"Все","Без сети","Установленные"}){
            bool offline=filter=="Без сети",installed=filter=="Установленные";
            bool selected=offlineSkills==offline&&installedOnly==installed;
            int count=offline?catalog.Length:installed?installedSkills.Count:skillCatalog.Value.Length;
            var b=Btn(Lang.Get(filter)+"  "+count,()=>{
                installedOnly=installed;offlineSkills=offline;skillCategory="";ChangeSkillPage(0);
            },false,selected?gold:soft,null,null,true);
            if(selected)b.Background=B(SelectedTone);
            filters.Children.Add(b);
        }
        skillToolbar.Children.Add(filters);
        var matches=FilteredSkills(skillCategory).OrderBy(SkillOrder).ThenBy(x=>x.Title,StringComparer.OrdinalIgnoreCase).ToArray();
        int last=Math.Max(0,(matches.Length-1)/skillPageSize);
        skillPage=Math.Max(0,Math.Min(skillPage,last));
        int start=skillPage*skillPageSize;
        var category=Btn(CategoryLabel(skillCategory)+"   ▾",ChooseSkillCategory,false,gold,skillIcon,Lang.Get("Категории скиллов"),true);
        category.Margin=new Thickness(0);category.Background=B(panel);
        var left=new StackPanel{Orientation=Orientation.Horizontal};
        left.Children.Add(category);
        if(skillCategory!="")left.Children.Add(Btn("",()=>{skillCategory="";ChangeSkillPage(0);},false,muted,"M6 6 L18 18 M6 18 L18 6",CategoryLabel(""),true));
        string range=matches.Length==0?"0":(start+1)+"–"+Math.Min(matches.Length,start+skillPageSize)+" / "+matches.Length;
        var prev=Btn("",()=>ChangeSkillPage(skillPage-1),false,ink,"M15 5 L8 12 L15 19",Lang.Get("Предыдущая страница"),true);
        var next=Btn("",()=>ChangeSkillPage(skillPage+1),false,ink,"M9 5 L16 12 L9 19",Lang.Get("Следующая страница"),true);
        if(skillPage==0){prev.IsEnabled=false;prev.Opacity=0.3;}
        if(skillPage==last){next.IsEnabled=false;next.Opacity=0.3;}
        skillNavigation.Children.Clear();
        skillNavigation.Children.Add(Row(left,T(range,13,soft),prev,next));
        skillResults.Children.Clear();
        foreach(var item in matches.Skip(start).Take(skillPageSize)){
            bool present=installedSkills.Contains(item.Id),busy=downloading==item&&downloadProfile==skillProfile;
            var kind=skillCategories[item.Category];
            var mark=Wrap(Glyph(item.Icon??kind.Icon,item.Color??kind.Color,21),panel,10,new Thickness(0));
            mark.Width=mark.Height=42;mark.VerticalAlignment=VerticalAlignment.Center;
            var details=new DockPanel();details.Children.Add(Gap(mark,0,0,12));
            var name=T(item.Title,16,ink,true);
            name.ToolTip=item.Id;
            var meta=T(item.Author+"   ·   "+CategoryLabel(item.Category)+(item.Online?"":"   ·   "+Lang.Get("Без сети")),12,muted);
            var heading=new DockPanel();heading.Children.Add(Gap(name,0,0,10));heading.Children.Add(meta);
            details.Children.Add(Stack(heading,Gap(Hint(item.Description),0,3)));
            var source=Btn("",()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Url){UseShellExecute=true}),
                false,muted,arrow,Lang.Get("Исходный код")+" · "+item.Repo+"/"+item.Folder,true);
            string label=Lang.Get(busy?"Отменить":present?"Установлен":"Установить");
            var install=Btn(label,()=>{
                if(busy){if(skillTransfer!=null)skillTransfer.Cancel();return;}
                StartSkillInstall(item);
            },false,busy?amber:present?green:ink,busy?clock:present?tick:item.Online?downloadGlyph:plus,item.Id,present);
            install.IsEnabled=!present&&skillProfile!=null&&(busy||skillTransfer==null);
            if(!install.IsEnabled&&!present)install.Opacity=0.5;
            install.Width=134;install.Padding=new Thickness(4,0,4,0);
            System.Windows.Automation.AutomationProperties.SetName(install,label+" "+item.Title);
            if(skillResults.Children.Count>0)skillResults.Children.Add(Rule());
            skillResults.Children.Add(Gap(Row(details,source,install),0,11,0,11));
        }
        if(matches.Length==0){
            skillResults.Children.Add(Gap(Hint(Lang.Get(installedOnly&&installedSkills.Count==0?"Установленных скиллов из каталога пока нет.":"Ничего не найдено. Измените запрос или фильтр.")),0,16));
        }else if(last>0){
            var back=Btn(Lang.Get("Предыдущая страница"),()=>ChangeSkillPage(skillPage-1));
            var forward=Btn(Lang.Get("Следующая страница"),()=>ChangeSkillPage(skillPage+1));
            if(skillPage==0)back.Visibility=Visibility.Collapsed;
            if(skillPage==last)forward.Visibility=Visibility.Collapsed;
            skillResults.Children.Add(Row(T(range,13,muted),back,forward));
        }
    }
    async void StartSkillInstall(Skill item){
        var profile=skillProfile;
        if(!accounts.Contains(profile)||skillTransfer!=null)return;
        string folder=SkillRoot;
        var transfer=new CancellationTokenSource();
        skillTransfer=transfer;downloading=item;downloadProfile=profile;
        try{
            if(item.Online){
                DrawSkillResults();
                notice.Text=Lang.Get("Загрузка с GitHub")+" · "+item.Title;
                byte[] archive=await DownloadSkills(item,transfer.Token);
                if(!accounts.Contains(profile)){transfer.Cancel();transfer.Token.ThrowIfCancellationRequested();}
                await Task.Run(()=>InstallSkill(item,folder,archive,transfer.Token));
            }else InstallSkill(item,folder);
            notice.Text=item.Title+" · "+Lang.Get("Установлен")+" · "+CardName(profile);
        }catch(Exception e){
            if(transfer.IsCancellationRequested)notice.Text=Lang.Get("Установка отменена")+" · "+item.Title;
            else{
                string error=Lang.Get(e is InvalidDataException?"Содержимое архива не прошло проверку. Скилл не установлен.":
                    e is HttpRequestException||e is OperationCanceledException?"Не удалось скачать скилл. Проверьте подключение к GitHub и повторите попытку.":
                    "Установка не удалась. Проверьте права доступа и существующую папку. Файлы не заменены.");
                notice.Text=error;
                MessageBox.Show(this,error+"\n"+item.Id,"GPT Manager");
            }
        }finally{
            transfer.Dispose();skillTransfer=null;downloading=null;downloadProfile=null;
            if(page==3){ScanSkills();DrawSkillResults();}
        }
    }
    static void TestSkills(){
        Check(typeof(Manager).Assembly.GetManifestResourceNames().Contains("skills.zip"));
        string folder=Path.Combine(root,"install-tests");
        try{InstallSkill(catalog[0],folder,null,new CancellationToken(true));Check(false);}catch(OperationCanceledException){}
        Check(!Directory.Exists(Path.Combine(folder,catalog[0].Id)));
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
        var online=skillCatalog.Value.Where(x=>x.Online).ToArray();
        Check(online.Length>=291&&skillCategories.Keys.All(k=>online.Any(x=>x.Category==k)));
        foreach(string bad in new[]{"../bad","/root","a//b","a/./b","a\\b","D:evil","a/NUL.txt","a. ","a:stream"})
            Check(!ValidSkillPath(bad));
        var sample=online[0];
        string prefix=sample.Repo.Split('/')[1]+"-"+sample.Commit+"/"+sample.Folder+"/";
        foreach(string invalid in new[]{"SKILL.md","../escape","a/../../escape","CON","SKILL.md:stream"}){
            using(var stream=new MemoryStream()){
                using(var zip=new System.IO.Compression.ZipArchive(stream,System.IO.Compression.ZipArchiveMode.Create,true)){
                    using(var writer=new StreamWriter(zip.CreateEntry(prefix+invalid).Open()))writer.Write("invalid");
                }
                try{InstallSkill(sample,folder,stream.ToArray());Check(false);}catch(InvalidDataException){}
                Check(!Directory.Exists(Path.Combine(folder,sample.Id)));
            }
        }
        if(Environment.GetCommandLineArgs().Contains("--skills-probe")){
            string probe=Path.Combine(root,"online-test","codex","skills");
            try{
                foreach(var group in online.GroupBy(x=>x.Archive)){
                    try{
                        byte[] archive=DownloadSkills(group.First(),CancellationToken.None).GetAwaiter().GetResult();
                        foreach(var item in group){
                            InstallSkill(item,probe,archive);
                            string[] lines=File.ReadAllLines(Path.Combine(probe,item.Id,"SKILL.md"));
                            Check(lines[0].Trim()=="---"&&lines.TakeWhile((s,i)=>i==0||s.Trim()!="---")
                                .Any(s=>s.StartsWith("name:")&&s.Substring(5).Trim().Trim('"','\'')==item.Id));
                        }
                        Console.Error.WriteLine(group.First().Repo+" OK "+group.Count());
                    }catch(Exception e){throw new Exception(group.Key,e);}
                }
            }finally{if(Directory.Exists(probe))Directory.Delete(probe,true);}
        }
    }
}
