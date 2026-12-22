using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

public partial class Manager {
    static string TeamPrompt(TeamRun r,TeamJob j,bool review,string folder){
        string intro=Lang.Get("Работай только в указанной папке. Не публикуй, не меняй ветку, не обновляй общую заметку. Исключи секреты и переписку.")+
            "\n"+folder+"\n"+r.Goal+"\n"+r.Criteria+"\n"+r.Checks+"\n";
        if(j==null)return intro+Lang.Get("Независимо проанализируй проект без записи. Найди риски и предложи задачи, по одной на строку в формате «задача | путь или ? для анализа | критерий».");
        string body=intro+"#"+j.Id+" · "+j.Title+"\n"+j.Scope+"\n"+j.Criteria+"\n";
        int slot=2*j.Id+(review?1:0);
        body+=Lang.Get("Используй отдельные порт, тестовую БД и каталог сборки. Если изоляция невозможна, остановись.")+
            "\nTEAM_PORT="+TeamPort(r,slot)+" TEAM_DB=team_"+r.Key+"_"+slot+" TEAM_BUILD="+Path.Combine(folder,".team-build")+"\n";
        if(review)return body+Lang.Get("Независимо проверь результат без правок. Воспроизведи отчёт. Для каждого замечания укажи файл и строку или функцию, шаги, ожидание и факт.")+
            "\n"+j.Base+".."+j.Commit+"\n"+j.Report;
        return body+(j.Analysis?Lang.Get("Только анализ без записи. Верни воспроизводимый отчёт."):
            Lang.Get("Изменяй только назначенную область. Проверь результат, сделай локальный коммит и сообщи его хеш, результаты проверок и риски."))+
            "\n"+j.Base+"\n"+j.Feedback;
    }
    void ShowTeam(Project p){
        if(launching||editing)return;
        CancelPending();
        var board=new TeamBoard(this,p);
        editing=true;
        try{board.Window.ShowDialog();}
        finally{editing=false;Draw();}
        if(board.LaunchAccount!=null)Open(board.LaunchAccount,false,true,board.Link);
    }
    partial class TeamBoard {
        readonly Manager app;
        string gold {get{return app.gold;}}
        readonly Project project;
        public readonly Dialog Window;
        public Account LaunchAccount;
        public string Link;
        TeamRun r;
        bool busy,preview;
        string dirty="",draftGoal="",draftCriteria="",draftChecks="";
        readonly List<Account> selected=new List<Account>();
        readonly TextBlock status=Hint("");
        readonly Button stop;
        CancellationTokenSource checksCancel;
        readonly StackPanel body;
        public TeamBoard(Manager owner,Project p){
            app=owner;project=p;
            Window=new Dialog(app,Lang.Get("Команда")){SizeToContent=SizeToContent.Manual,Width=780,Height=510,MinWidth=620,MinHeight=400};
            body=Window.body;
            body.Margin=new Thickness(22,16,22,22);
            var view=(ScrollViewer)Window.Content;
            Window.Content=null;
            var frame=new DockPanel();
            stop=Btn(Lang.Get("Остановить проверки"),()=>checksCancel.Cancel(),false,red);
            stop.Visibility=Visibility.Collapsed;
            var footer=Wrap(Row(status,stop,Btn(Lang.Get("Закрыть"),Window.Close)),panel,0,new Thickness(22,8,18,8));
            DockPanel.SetDock(footer,Dock.Bottom);frame.Children.Add(footer);frame.Children.Add(view);
            Window.Content=frame;
            Window.Closing+=(s,e)=>{
                if(busy||activeTurns.Count>0)e.Cancel=true;
                if(activeTurns.Count>0)status.Text=Lang.Get("Сначала прервите активные ходы или дождитесь их завершения.");
            };
            Window.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape&&!busy)Window.Close();};
            Window.Loaded+=delegate{Work(Load);};
        }
        void Load(){
            var stored=ReadTeam(project);
            if(stored!=null&&!stored.Closed){
                if(!stored.Turns.Any(PendingTurn)&&RefreshTeam(stored))SaveTeam(project,stored);
                r=stored;
                return;
            }
            dirty="";
            r=new TeamRun{Folder=project.Folder};
            try{
                TeamProcess.CheckRoot(r.Folder);
                var head=TeamProcess.Head(r.Folder);
                r.Branch=TeamProcess.Branch(r.Folder);
                dirty=TeamProcess.Status(r.Folder);
                r.Head=head;
            }catch(Exception){r.Head=null;}
        }
        void RefreshBalances(){
            var results=new Dictionary<Account,Result>();
            var profiles=app.accounts.Where(a=>a.Desktop).ToList();
            Work(()=>{
                foreach(var a in profiles){
                    try{results[a]=ReadLimits(Profile(a)).GetAwaiter().GetResult();}
                    catch(Exception){results[a]=null;}
                }
            },()=>{
                foreach(var pair in results)ApplyResult(pair.Key,pair.Value);
                app.Save();Render();
            },Lang.Get("Обновляем лимиты…"));
        }
        async void Work(Action action,Action next=null,string progress=null){
            if(busy)return;
            busy=true;body.IsEnabled=false;
            status.Text=progress??Lang.Get("Проверяем рабочие копии…");
            try{
                await Task.Run(action);
                status.Text="";
                if(next!=null)next();else Render();
            }catch(Exception e){
                status.Text=app.Private?Lang.Get("Проверьте Git и папку проекта."):e.Message;
                if(body.Children.Count<2)body.Children.Add(Btn(Lang.Get("Повторить"),()=>Work(Load)));
            }finally{
                if(checksCancel!=null){
                    stop.Visibility=Visibility.Collapsed;
                    checksCancel.Dispose();checksCancel=null;
                }
                body.IsEnabled=true;busy=false;
            }
        }
        void Save(){SaveTeam(project,r);Render();}
        bool Confirm(string message){
            return MessageBox.Show(Window,message,Window.Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        static UIElement Actions(params UIElement[] buttons){
            var row=new WrapPanel{Margin=new Thickness(-8,4,0,0)};
            foreach(var b in buttons.Where(x=>x!=null))row.Children.Add(Gap(b,0,4));
            return row;
        }
        TextBox Input(string label,string value,int height=65){
            var box=Window.Field(label,value??"");
            box.MaxLength=16000;box.Height=height;box.AcceptsReturn=true;
            box.TextWrapping=TextWrapping.Wrap;box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            System.Windows.Automation.AutomationProperties.SetName(box,label);
            return box;
        }
        void Card(params UIElement[] elements){
            body.Children.Add(Gap(Wrap(Stack(elements),panel,12,new Thickness(14,11,14,12)),0,10));
        }
        string Label(string id){
            var a=app.Member(id);
            string block=app.TeamBlock(a);
            return app.TeamName(id)+" · "+(block==""?a.Remaining+"%":block);
        }
        public void Render(){
            body.Children.Clear();
            bool locked=r.Turns.Any(PendingTurn)||activeTurns.Count>0;
            if(locked)body.Children.Add(T(Lang.Get("Команда")+" · Codex",22,ink,true));
            else body.Children.Add(Row(T(Lang.Get("Команда"),22,ink,true),
                Btn(Lang.Get("Обновить лимиты"),RefreshBalances,false,soft),
                Btn(Lang.Get("Обновить"),()=>Work(Load),false,gold)));
            if(!app.Private)body.Children.Add(Gap(Hint(r.Folder),0,5));
            body.Children.Add(Gap(T(r.Head==null?Lang.Get("Нет Git или коммита в корне. Доступен только анализ без записи."):
                (String.IsNullOrEmpty(r.Branch)?"HEAD":r.Branch)+"  ·  "+r.Head,13,gold),0,4));
            if(r.Members.Count==0){Setup();return;}
            body.Children.Add(Gap(Hint(r.Goal+" · "+r.Criteria),0,6));
            body.Children.Add(Gap(Hint(String.Join("     ",r.Members.Select((id,i)=>(i+1)+". "+Label(id)))),0,5));
            if(r.Closed){
                body.Children.Add(Hint(Lang.Get("Работа завершена. Рабочие копии сохранены.")));
                if(r.Risks!=null)body.Children.Add(Gap(Hint(r.Risks+"\n"+r.Results+"\n"+r.Integrated),0,8));
                return;
            }
            body.Children.Add(Actions(Btn(r.Hold?Lang.Get("Продолжить"):Lang.Get("Пауза"),()=>{r.Hold=!r.Hold;Save();}),
                locked?null:Btn(Lang.Get("Добавить участника"),AddMember),
                locked?null:Btn(Lang.Get("Отменить работу"),()=>Finish(false),false,red)));
            if(ShowTurns())return;
            if(r.Hold){body.Children.Add(Hint(Lang.Get("Очередь на паузе. Уже отправленные запросы остановите в Codex.")));return;}
            if(r.Jobs.Count==0){Planning();return;}
            body.Children.Add(Gap(Row(T(Lang.Get("Очередь"),17,ink,true),
                T(r.Jobs.Count(j=>j.State=="accepted")+" / "+r.Jobs.Count,14,green,true)),0,14));
            foreach(var j in r.Jobs)Job(j);
            if(r.Jobs.All(j=>j.State=="accepted"))Summary();
        }
        void Setup(){
            status.Text=Lang.Get("Черновики или запуск через App Server с отдельным подтверждением. Используйте доверенный проект.");
            if(dirty!=""){
                string label=Lang.Get("Изменения вне базового коммита");
                body.Children.Add(app.Private?(UIElement)Hint(label):Btn(label,()=>Details(label,dirty)));
            }
            var goal=Input(Lang.Get("Общая цель"),draftGoal,48);
            var criteria=Input(Lang.Get("Критерии готовности"),draftCriteria,48);
            var checks=Input(Lang.Get("Команды Windows PowerShell, по одной на строку"),draftChecks,50);
            goal.TextChanged+=delegate{draftGoal=goal.Text;};
            criteria.TextChanged+=delegate{draftCriteria=criteria.Text;};
            checks.TextChanged+=delegate{draftChecks=checks.Text;};
            body.Children.Add(Gap(T(Lang.Get("Участники · минимум два разных входа"),15,ink,true),0,14));
            selected.RemoveAll(a=>app.TeamBlock(a)!="");
            foreach(var a in app.accounts.Where(x=>x.Desktop)){
                var box=new CheckBox{Content=T(Label(a.Id)),IsChecked=selected.Contains(a),IsEnabled=app.TeamBlock(a)=="",Margin=new Thickness(0,8,0,4)};
                box.Checked+=delegate{selected.Add(a);};box.Unchecked+=delegate{selected.Remove(a);};
                body.Children.Add(box);
            }
            body.Children.Add(Actions(Btn(Lang.Get("Собрать предложения"),()=>{
                TeamRequire(selected.Count>=2&&selected.All(a=>app.TeamBlock(a)==""&&!selected.Any(b=>SameLogin(a,b)))&&
                    goal.Text.Trim()!=""&&criteria.Text.Trim()!=""&&(r.Head==null||TeamLines(checks.Text).Length>0),
                    Lang.Get("Заполните поля и выберите разные профили со свежими лимитами."));
                r.Members=selected.Select(a=>a.Id).ToList();r.Goal=goal.Text;r.Criteria=criteria.Text;r.Checks=checks.Text;
                Save();
            },true)));
        }
        Dialog Form(string title){
            var d=new Dialog(app,title){Owner=Window,Width=650,MaxHeight=Window.ActualHeight>0?Window.ActualHeight:510};
            d.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)d.Close();};
            return d;
        }
        void Details(string label,string text){
            var d=Form(label);
            var box=d.Field("",text);box.IsReadOnly=true;box.TextWrapping=TextWrapping.Wrap;
            box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;box.Height=275;
            d.body.Children.Add(Actions(Btn(Lang.Get("Закрыть"),d.Close)));
            d.ShowDialog();
        }
        string[] Ask(string title,string[] labels,string initial=""){
            var d=Form(title);
            var fields=labels.Select(label=>{
                var t=d.Field(label,labels.Length==1?initial:"");
                t.MaxLength=8000;t.TextWrapping=TextWrapping.Wrap;t.AcceptsReturn=true;
                t.Height=labels.Length==1?170:58;t.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                return t;
            }).ToArray();
            string[] result=null;
            d.body.Children.Add(Actions(Btn(Lang.Get("Подтвердить"),()=>{
                TeamRequire(fields.All(f=>f.Text.Trim()!=""),Lang.Get("Заполните все поля."));
                result=fields.Select(t=>t.Text.Trim()).ToArray();d.Close();
            },true)));
            d.ShowDialog();return result;
        }
        void Choose(string title,IEnumerable<string> options,Action<string> apply){
            var d=Form(title);
            foreach(string id in options.ToList()){
                string choice=id;
                d.body.Children.Add(Gap(Btn(Label(id),()=>{apply(choice);d.Close();Save();}),0,8));
            }
            if(d.body.Children.Count==1)d.body.Children.Add(Hint(Lang.Get("Нет кандидатов")));
            d.ShowDialog();
        }
        void AddMember(){
            Choose(Lang.Get("Добавить участника"),app.accounts.Where(a=>app.TeamBlock(a)==""&&!r.Members.Contains(a.Id)&&
                !r.Members.Any(id=>SameLogin(a,app.Member(id)))).Select(a=>a.Id),id=>r.Members.Add(id));
        }
        void Planning(){
            string format=Lang.Get("Задача | путь или ? для анализа | критерий");
            foreach(string id in r.Members){
                string current=id;
                string idea;r.Ideas.TryGetValue(id,out idea);
                Card(T(app.TeamName(id),15,ink,true),Hint(idea??format),
                    Actions(AutoButton(current,null),DraftButton(current,null,false),DraftButton(current,null,true),
                        Btn(Lang.Get("Предложения"),()=>{
                            var values=Ask(app.TeamName(current),new[]{format},idea);
                            if(values==null)return;
                            r.Ideas[current]=values[0];r.Plan=null;Save();
                        })));
            }
            if(!r.Members.All(id=>r.Ideas.ContainsKey(id)))return;
            if(r.Plan==null){
                body.Children.Add(Actions(Btn(Lang.Get("Объединить предложения"),()=>{r.Plan=TeamPlan(r);Save();},true)));
                return;
            }
            var plan=Input(Lang.Get("№ автора | после № задачи (0 — сразу) | задача | путь или ? | критерий"),r.Plan,160);
            plan.TextChanged+=delegate{r.Plan=plan.Text;};
            body.Children.Add(Actions(Btn(Lang.Get("Сохранить план"),()=>{r.Plan=plan.Text;Save();}),
                Btn(Lang.Get("Утвердить план"),()=>{PlanJobs(r,plan.Text);Save();},true)));
        }
        Button DraftButton(string id,TeamJob j,bool copy){
            var button=Btn(copy?Lang.Get("Копировать"):Lang.Get("Открыть в Codex"),()=>{
                app.TeamReady(r,id);
                bool review=j!=null&&j.State=="review";
                string folder=r.Head==null?r.Folder:j==null?Path.Combine(TeamDirectory(r),"plan"+r.Members.IndexOf(id)):TeamPath(r,j,review);
                string prompt=TeamPrompt(r,j,review,folder);
                Work(()=>{
                    if(!Directory.Exists(r.Folder))throw new DirectoryNotFoundException();
                    if(r.Head==null)return;
                    if(j==null)TeamProcess.Tree(r.Folder,folder,"",r.Head);
                    else if(review)ValidateTeamCommit(r,j);
                    else TeamProcess.Tree(r.Folder,folder,TeamBranch(r,j),j.Base);
                },()=>{
                    app.TeamReady(r,id);
                    if(copy){Clipboard.SetText(prompt);status.Text=Lang.Get("Задание скопировано.");return;}
                    Link="codex://threads/new?path="+Uri.EscapeDataString(folder)+"&prompt="+Uri.EscapeDataString(prompt);
                    TeamRequire(Link.Length<30000,Lang.Get("Откройте «Команда» и скопируйте задание."));
                    LaunchAccount=app.Member(id);Window.Dispatcher.BeginInvoke(new Action(Window.Close));
                });
            },false,copy?soft:gold);
            button.IsEnabled=app.TeamAvailable(r,id);
            return button;
        }
        void ChangeRole(TeamJob j,bool reviewer){
            Choose(reviewer?Lang.Get("Проверяющий"):Lang.Get("Автор"),
                r.Members.Where(id=>app.TeamAvailable(r,id)&&(reviewer?!j.Authors.Contains(id):id!=j.Author)),id=>{
                    string state="";
                    if(r.Head!=null&&j.State!="queued"){
                        var path=TeamPath(r,j,reviewer);
                        state="\n"+TeamProcess.Head(path)+"\n"+TeamProcess.Status(path);
                    }
                    TeamRequire(Confirm(Lang.Get("Подтвердите остановку предыдущего исполнителя в Codex. Рабочая копия сохранится.")+state),
                        Lang.Get("Отмена"));
                    if(reviewer)j.Reviewer=id;
                    else{
                        j.Author=id;
                        if(j.State=="queued")j.Authors.Clear();
                        if(!j.Authors.Contains(id))j.Authors.Add(id);
                        if(j.Authors.Contains(j.Reviewer))j.Reviewer=r.Members.FirstOrDefault(x=>!j.Authors.Contains(x));
                    }
                });
        }
        void Job(TeamJob j){
            bool review=j.State=="review",done=j.State=="accepted",queued=j.State=="queued";
            string id=review?j.Reviewer:j.Author;
            string state=done?Lang.Get("Принято"):review?Lang.Get("На проверке"):
                queued?Lang.Get("В очереди"):j.State=="fix"?Lang.Get("Доработка"):Lang.Get("В работе");
            string why=done?"":!CanStartTeamJob(r,j)?Lang.Get("Ожидает принятия основы")+" #"+j.After:
                !app.TeamAvailable(r,id)?(app.TeamBlock(app.Member(id))==""?Lang.Get("Одинаковый вход в нескольких профилях"):Label(id)):"";
            if(review&&app.Member(id)==null)why=Lang.Get("Нужен проверяющий. Добавьте независимого участника.");
            var buttons=new List<UIElement>();
            if(!done){
                if(queued&&why=="")buttons.Add(Btn(Lang.Get("Подготовить"),()=>{
                    app.TeamReady(r,j.Author);
                    Work(()=>{PrepareTeamJob(r,j);SaveTeam(project,r);});
                },true));
                if(!queued){
                    if(why==""){buttons.Add(AutoButton(id,j));buttons.Add(DraftButton(id,j,false));buttons.Add(DraftButton(id,j,true));}
                    if(review&&app.Member(id)!=null){
                        buttons.Add(Btn(Lang.Get("Принять"),()=>Review(j,true),true));
                        buttons.Add(Btn(Lang.Get("Вернуть"),()=>Review(j,false),false,red));
                    }else if(!review)buttons.Add(Btn(Lang.Get("Сдать результат"),()=>Submit(j),true));
                }
                buttons.Add(Btn(review?Lang.Get("Проверяющий"):Lang.Get("Автор"),()=>ChangeRole(j,review)));
            }
            if(done||review)buttons.Add(Btn(Lang.Get("Пересмотреть"),()=>{
                if(Confirm(Lang.Get("Снять одобрение и вернуть зависимые задачи в очередь? Предыдущие копии сохранятся. Сначала остановите работу в Codex."))){
                    ReopenTeamJob(r,j);Save();
                }
            }));
            var card=Stack(Row(T("#"+j.Id+"   "+j.Title,16,ink,true),T(state,14,done?green:gold,true)),
                Gap(Hint(Lang.Get("Автор")+" · "+app.TeamName(j.Author)+"     "+Lang.Get("Проверяющий")+" · "+app.TeamName(j.Reviewer)+
                    (j.After>0?"     ← #"+j.After:"")),0,5),Hint(j.Scope+"  ·  "+j.Criteria));
            if(!app.Private&&!queued&&r.Head!=null){
                string path=preview?@"D:\Projects\TeamWork\review-1":TeamPath(r,j,review);
                var location=T(path,12,muted);
                location.ToolTip=path;
                card.Children.Add(location);
            }
            if(j.Commit!=null)card.Children.Add(T(j.Commit,12,soft));
            if(done&&MemoryEnabled(project)&&File.Exists(MemoryExe))
                buttons.Add(Btn("Basic Memory",()=>SyncMemory(j)));
            if(j.Feedback!=null||j.Report!=null||j.Review!=null)
                buttons.Add(Btn(Lang.Get("Отчёты"),()=>Details(j.Title,j.Report+"\n"+j.Feedback+"\n"+j.Review)));
            if(j.Analysis)card.Children.Add(T(Lang.Get("Только анализ"),13,gold));
            if(why!="")card.Children.Add(T(why,13,red));
            card.Children.Add(Actions(buttons.ToArray()));Card(card);
        }
        void Submit(TeamJob j){
            string head=null;
            Work(()=>{if(r.Head!=null)head=TeamProcess.Head(TeamPath(r,j));},()=>{
                var report=Ask(head??j.Title,new[]{Lang.Get("Сводка, результаты проверок и риски")});
                if(report==null)return;
                Window.Dispatcher.BeginInvoke(new Action(()=>Work(()=>{
                    SubmitTeamJob(r,j,report[0],head);SaveTeam(project,r);
                })));
            });
        }
        void Review(TeamJob j,bool approve){
            var labels=approve?new[]{Lang.Get("Что воспроизвёл и проверил участник")}:
                new[]{Lang.Get("Файл и строка или функция"),Lang.Get("Шаги"),Lang.Get("Ожидалось"),Lang.Get("Получено")};
            var report=Ask(app.TeamName(j.Reviewer)+" · "+(j.Commit??j.Title),labels);
            if(report==null)return;
            Work(()=>{app.ReviewTeamJob(r,j,j.Reviewer,approve,String.Join("\n",labels.Zip(report,(a,b)=>a+" — "+b)));SaveTeam(project,r);});
        }
        void Summary(){
            body.Children.Add(Gap(T(Lang.Get("Итоги"),17,ink,true),0,16));
            body.Children.Add(Actions(Btn(Lang.Get("Сводка и риски"),()=>Details(Lang.Get("Сводка и риски"),
                String.Join("\n\n",r.Jobs.Select(j=>"#"+j.Id+" · "+j.Title+"\n"+j.Report+"\n"+j.Review))))));
            if(r.Jobs.All(j=>j.Analysis)){
                body.Children.Add(Actions(Btn(Lang.Get("Завершить"),()=>Finish(true),true)));return;
            }
            string path=IntegrationPath(r);
            if(r.Conflict!=null)Card(T(Lang.Get("Конфликт"),15,red,true),Hint(r.Conflict),
                Hint(Lang.Get("Разрешите конфликт и завершите merge в интеграционной копии. Затем повторите интеграцию.")));
            if(!app.Private)body.Children.Add(Gap(Hint(path),0,10));
            body.Children.Add(Hint(TeamBranch(r)));
            if(r.Merged!=r.Jobs.Count(j=>!j.Analysis)){
                body.Children.Add(Actions(Btn(Lang.Get("Собрать изменения"),()=>Work(()=>app.IntegrateTeam(project,r)),true)));
                return;
            }
            body.Children.Add(Hint(r.Integrated+"\n"+r.Results));
            body.Children.Add(Actions(Btn(Lang.Get("Итоговый diff"),()=>{
                string diff=null;Work(()=>diff=TeamDiff(r),()=>Details("Git diff",diff));
            }),Btn(Lang.Get("Запустить проверки"),()=>{
                if(!Confirm(Lang.Get("Запустить эти команды Windows PowerShell с вашими правами в интеграционной копии?")+
                    "\n"+path+"\n\n"+r.Checks))return;
                checksCancel=new CancellationTokenSource();
                stop.Visibility=Visibility.Visible;
                Work(()=>{app.CheckApprovals(r);TestIntegration(project,r,checksCancel.Token);});
            },true),r.Passed?Btn(Lang.Get("Завершить"),()=>Finish(true)):null));
        }
        void Finish(bool success){
            if(success){
                var result=Ask(Lang.Get("Завершить"),new[]{Lang.Get("Итоги и оставшиеся риски")});
                if(result==null)return;
                Work(()=>{
                    app.CheckApprovals(r);
                    if(r.Jobs.Any(j=>!j.Analysis)){
                        TeamRequire(r.Passed,Lang.Get("Запустите проверки."));
                        TeamProcess.Clean(IntegrationPath(r),TeamBranch(r),r.Integrated);
                    }
                    r.Risks=result[0];r.Closed=true;SaveTeam(project,r);
                });
            }else if(Confirm(Lang.Get("Остановите запросы в Codex. Закрыть очередь и снять защиту окон команды? Рабочие копии и отчёты сохранятся."))){
                r.Closed=true;Save();
            }
        }
        public void Preview(TeamRun run,string name){
            preview=true;r=run;Render();
            app.CaptureElement((FrameworkElement)Window.Content,name,780,510);
        }
    }
}
