using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

public partial class Manager {
    static T TeamClone<T>(T value){return new JavaScriptSerializer().Deserialize<T>(EncodeTeam(value));}
    static bool PendingTurn(TeamTurn t){
        return new[]{"preparing","sending","running","stopping","unknown","result"}.Contains(t.State);
    }
    static bool MatchesJob(TeamRun r,TeamTurn t){
        var j=r.Jobs.FirstOrDefault(x=>x.Id==t.Job);
        if(t.Job==0)return t.Role=="plan"&&r.Jobs.Count==0&&r.Members.Contains(t.Owner)&&r.Head==t.Base&&t.ReadOnly;
        if(j==null||j.Revision!=t.Revision)return false;
        if(t.Role=="review")return j.State=="review"&&t.Owner==j.Reviewer&&!j.Authors.Contains(t.Owner)&&t.Base==j.Commit&&t.ReadOnly;
        return t.Role=="author"&&(j.State=="working"||j.State=="fix")&&j.Author==t.Owner&&j.Base==t.Base&&j.Analysis==t.ReadOnly;
    }
    static string TurnFolder(TeamRun r,TeamTurn t){
        if(r.Head==null)return r.Folder;
        return t.Job==0?Path.Combine(TeamDirectory(r),"plan"+r.Members.IndexOf(t.Owner)):
            TeamPath(r,r.Jobs[t.Job-1],t.Role=="review");
    }
    static void CheckTurnFolder(TeamRun r,TeamTurn t){
        TeamRequire(MatchesJob(r,t),Lang.Get("Изменился коммит. Обновите очередь и повторите проверку."));
        string folder=TurnFolder(r,t);
        if(!Directory.Exists(r.Folder))throw new DirectoryNotFoundException();
        if(r.Head==null)return;
        if(t.Job==0){TeamProcess.Tree(r.Folder,folder,"",r.Head);return;}
        var job=r.Jobs[t.Job-1];
        if(t.Role=="review")ValidateTeamCommit(r,job);
        else{
            TeamProcess.Tree(r.Folder,folder,TeamBranch(r,job),job.Base);
            if(t.ReadOnly)TeamProcess.Clean(folder,TeamBranch(r,job),job.Base);
        }
    }
    static string AutoPrompt(TeamRun r,TeamTurn t){
        var job=r.Jobs.FirstOrDefault(j=>j.Id==t.Job);
        return TeamPrompt(r,job,t.Role=="review",TurnFolder(r,t))+"\n"+
            Lang.Get("Заполни report кратким результатом без переписки и личных данных. В checks укажи выполненные проверки и их результаты. Если работа заблокирована, выбери blocked.")+"\n"+
            (t.Role=="review"?Lang.Get("Выбери approve только после независимой проверки. Иначе выбери revise и опиши воспроизводимую проблему."):
            Lang.Get("При успехе выбери ready. Для предложений в report оставь только строки заданного формата."));
    }
    // Validate the completed result against an isolated snapshot. Publishing it is a UI-thread operation.
    void ApplyTurnResult(TeamRun snapshot,TeamTurn t){
        TeamRequire(t.State=="result"&&MatchesJob(snapshot,t),Lang.Get("Ожидает независимой проверки"));
        CheckTurnFolder(snapshot,t);
        snapshot.Hold=false;
        if(t.Job==0){
            TeamRequire(TeamLines(t.Result).All(s=>s.Split('|').Length==3&&s.Split('|').All(f=>f.Trim()!="")),
                Lang.Get("Нужны три поля через | в каждой строке."));
            snapshot.Ideas[t.Owner]=t.Result;
            return;
        }
        var job=snapshot.Jobs[t.Job-1];
        string report=t.Result+"\n\n"+t.Checks;
        if(t.Role=="review")ReviewTeamJob(snapshot,job,t.Owner,t.Verdict=="approve",report);
        else SubmitTeamJob(snapshot,job,report,snapshot.Head==null?null:TeamProcess.Head(TeamPath(snapshot,job)));
    }
    partial class TeamBoard {
        readonly Dictionary<string,CancellationTokenSource> activeTurns=new Dictionary<string,CancellationTokenSource>();
        readonly SemaphoreSlim permissionDialog=new SemaphoreSlim(1,1);
        bool confirming;
        static string TurnLabel(string state){
            switch(state){
                case "preparing":return Lang.Get("Подключение");
                case "sending":return Lang.Get("Отправка");
                case "running":return Lang.Get("Выполняется");
                case "stopping":return Lang.Get("Ожидаем остановки");
                case "result":return Lang.Get("Сверка результата");
                case "applied":return Lang.Get("Результат получен");
                case "failed":return Lang.Get("Ход завершился ошибкой");
                case "blocked":return Lang.Get("Нужна помощь");
                case "interrupted":return Lang.Get("Остановлено");
                case "invalid":return Lang.Get("Проверьте отчёт и состояние Git");
                case "account":return Lang.Get("Проверьте вход и доступные лимиты.");
                case "schema":return Lang.Get("Схема Codex несовместима или недоступна.");
                case "sandbox":return Lang.Get("Проверьте песочницу Windows в Codex. Права не совпали.");
                case "released":return Lang.Get("Остановка подтверждена вручную");
                default:return Lang.Get("Связь потеряна. Нужна сверка.");
            }
        }
        string TurnTitle(TeamTurn t){
            return app.TeamName(t.Owner)+"  ·  "+(t.Job==0?Lang.Get("Предложения"):
                "#"+t.Job+"  ·  "+(t.Role=="review"?Lang.Get("Проверяющий"):Lang.Get("Автор")));
        }
        bool InspectRequest(string title,string text,string ok){
            if(confirming)return false;
            confirming=true;
            try{
                var d=Form(title);
                var box=d.Field("",text);
                box.IsReadOnly=true;box.TextWrapping=TextWrapping.Wrap;box.Height=235;
                box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                bool yes=false;
                d.body.Children.Add(Actions(Btn(Lang.Get("Отмена"),d.Close),Btn(ok,()=>{yes=true;d.Close();},true)));
                d.ShowDialog();return yes;
            }finally{confirming=false;}
        }
        bool CanLaunch(string id,int job){
            return !r.Hold&&!r.Closed&&!confirming&&app.TeamAvailable(r,id)&&
                !r.Turns.Any(t=>PendingTurn(t)&&(t.Owner==id||job!=0&&t.Job==job));
        }
        Button AutoButton(string id,TeamJob job){
            var launch=Btn(Lang.Get("Автозапуск"),()=>LaunchTurn(id,job),false,gold);
            launch.IsEnabled=CanLaunch(id,job==null?0:job.Id);
            return launch;
        }
        void LaunchTurn(string id,TeamJob j){
            int job=j==null?0:j.Id;
            if(!CanLaunch(id,job))return;
            var a=app.Member(id);
            bool review=j!=null&&j.State=="review";
            var t=new TeamTurn{Job=job,Owner=id,Role=j==null?"plan":review?"review":"author",
                Base=j==null?r.Head:review?j.Commit:j.Base,Revision=j==null?0:j.Revision,
                AccountStamp=TeamIdentity(a.Email,a.DetectedPlan),ReadOnly=j==null||review||j.Analysis};
            TeamRequire(t.AccountStamp!=null&&MatchesJob(r,t),Lang.Get("Проверьте вход и доступные лимиты."));
            string prompt=AutoPrompt(r,t);
            string summary=TurnTitle(t)+"\n"+TurnFolder(r,t)+"\n"+(t.Base??Lang.Get("Только анализ"))+"\n"+
                (t.ReadOnly?Lang.Get("Только чтение. Расширение прав запрещено."):
                    Lang.Get("Запись в рабочую копию. Дополнительные права требуют вашего согласия."))+
                "\n"+Lang.Get("Сеть отключена в песочнице. Проверьте команды и запрос перед отправкой. Ход расходует лимит выбранного аккаунта.")+
                "\n\n"+prompt;
            if(!InspectRequest(Lang.Get("Подтверждение запуска"),summary,Lang.Get("Отправить в Codex")))return;
            if(!CanLaunch(id,job)||!MatchesJob(r,t))return;
            r.Turns.Add(t);
            try{SaveTeam(project,r);}catch{r.Turns.Remove(t);throw;}
            RunTurn(t,false,prompt);
        }
        void Publish(TeamTurn t){
            int index=r.Turns.FindIndex(x=>x.Attempt==t.Attempt&&x.Owner==t.Owner);
            if(index<0||!activeTurns.ContainsKey(t.Attempt))throw new InvalidOperationException();
            if(t.LimitReached)r.Hold=true;
            r.Turns[index]=TeamClone(t);SaveTeam(project,r);Render();
        }
        bool RequestPermission(TeamTurn t,string folder,string method,string details,CancellationToken token){
            if(token.IsCancellationRequested||!permissionDialog.Wait(60000))return false;
            try{
                return Window.Dispatcher.Invoke(()=>!token.IsCancellationRequested&&MatchesJob(r,t)&&
                    InspectRequest(TurnTitle(t),method+"\n"+folder+"\n"+details,Lang.Get("Разрешить")));
            }finally{permissionDialog.Release();}
        }
        void ExecuteTurn(TeamRun snapshot,TeamTurn t,bool recovery,string prompt,CancellationToken token){
            string exe;
            try{exe=Cli();CheckTeamSchema(exe);}
            catch{if(!recovery)t.State="schema";throw;}
            if(!recovery)CheckTurnFolder(snapshot,t);
            var info=TeamStartInfo(exe,Profile(app.Member(t.Owner)));
            string folder=TurnFolder(snapshot,t);
            using(var pipe=new TeamPipe(info)){
                var server=new TeamServer(t,folder,pipe.Send,pipe.Receive,
                    ()=>Window.Dispatcher.Invoke(()=>{
                        if(t.State=="sending"&&(r.Hold||r.Closed||token.IsCancellationRequested||
                            !MatchesJob(r,t)||!app.TeamAvailable(r,t.Owner))){
                            t.State="interrupted";throw new OperationCanceledException();
                        }
                        Publish(t);
                    }),
                    (method,details)=>RequestPermission(t,folder,method,details,token),token);
                server.Initialize();
                try{server.VerifyAccount(recovery);}
                catch{if(!recovery)t.State="account";throw;}
                if(recovery)server.Recover();
                else{
                    Window.Dispatcher.Invoke(()=>{
                        if(r.Hold||r.Closed||!MatchesJob(r,t)||!app.TeamAvailable(r,t.Owner))throw new OperationCanceledException();
                    });
                    server.Start(prompt);
                }
            }
        }
        async void RunTurn(TeamTurn source,bool recovery,string prompt){
            if(activeTurns.ContainsKey(source.Attempt)||!MatchesJob(r,source))return;
            var t=TeamClone(source);
            var snapshot=TeamClone(r);
            using(var cancel=new CancellationTokenSource()){
                activeTurns.Add(t.Attempt,cancel);
                try{
                    Render();
                    if(t.State!="result")await Task.Run(()=>ExecuteTurn(snapshot,t,recovery,prompt,cancel.Token));
                    if(t.State=="result"){
                        await Task.Run(()=>app.ApplyTurnResult(snapshot,t));
                        if(!MatchesJob(r,t))throw new InvalidOperationException();
                        if(t.Job==0){r.Ideas[t.Owner]=t.Result;r.Plan=null;}
                        else r.Jobs[t.Job-1]=snapshot.Jobs[t.Job-1];
                        t.State="applied";
                    }
                }catch(Exception){
                    if(t.State=="result")t.State="invalid";
                    else if(t.State=="preparing"&&!recovery)t.State=cancel.IsCancellationRequested?"interrupted":"invalid";
                    else if(PendingTurn(t))t.State="unknown";
                }finally{
                    if(t.State!="applied")r.Hold=true;
                    try{Publish(t);}catch{r.Hold=true;status.Text=Lang.Get("Проверьте доступ на запись в папку менеджера.");}
                    activeTurns.Remove(t.Attempt);
                    Render();
                }
            }
        }
        void ReleaseTurn(TeamTurn t){
            var folder=TurnFolder(r,t);
            var info=Lang.Get("Проверьте остановку в том же профиле Codex и сохранность изменений. Снять блокировку без повторной отправки?")+
                "\n"+folder+"\n"+(r.Head==null?"":TeamProcess.Head(folder)+"\n"+TeamProcess.Status(folder));
            if(!InspectRequest(TurnTitle(t),info,Lang.Get("Остановка подтверждена")))return;
            t.State="released";r.Hold=true;Save();
        }
        bool ShowTurns(){
            if(r.Turns.Count==0)return false;
            var pending=r.Turns.Where(PendingTurn).ToList();
            foreach(var t in r.Turns.GroupBy(x=>x.Job==0?x.Owner:"#"+x.Job).Select(g=>g.Last())){
                var buttons=new List<UIElement>();
                bool active=activeTurns.ContainsKey(t.Attempt);
                if(active)buttons.Add(Btn(Lang.Get("Прервать ход"),()=>{
                    CancellationTokenSource source;
                    if(activeTurns.TryGetValue(t.Attempt,out source))source.Cancel();
                },false,red));
                else if(PendingTurn(t)){
                    if(t.Thread!=null)buttons.Add(Btn(Lang.Get("Сверить с Codex"),()=>RunTurn(t,true,null)));
                    buttons.Add(Btn(Lang.Get("Проверить остановку"),()=>ReleaseTurn(t)));
                }
                if(t.Result!=null)buttons.Add(Btn(Lang.Get("Отчёты"),()=>Details(TurnTitle(t),t.Result+"\n"+t.Checks)));
                var state=!active&&PendingTurn(t)?TurnLabel("unknown"):TurnLabel(t.State);
                if(t.LimitReached)state=Lang.Get("Лимит исчерпан")+" · "+state;
                var heading=Row(T(TurnTitle(t),14,ink,true),T(state,13,t.State=="applied"?green:gold));
                if(!active&&t.State=="applied"&&!t.LimitReached)continue;
                Card(heading,Actions(buttons.ToArray()));
            }
            if(activeTurns.Count==0&&pending.Count==0)return false;
            if(r.Hold)body.Children.Add(Hint(Lang.Get("Очередь на паузе. Активные ходы продолжаются до остановки или завершения.")));
            if(!r.Hold&&pending.All(t=>activeTurns.ContainsKey(t.Attempt))){
                if(r.Jobs.Count==0){
                    foreach(string id in r.Members.Where(x=>CanLaunch(x,0)&&!r.Ideas.ContainsKey(x)))
                        body.Children.Add(Row(T(app.TeamName(id)),AutoButton(id,null)));
                }else foreach(var j in r.Jobs.Where(x=>x.State=="working"||x.State=="fix"||x.State=="review")){
                    string id=j.State=="review"?j.Reviewer:j.Author;
                    if(CanLaunch(id,j.Id))body.Children.Add(Row(T("#"+j.Id+" · "+j.Title),AutoButton(id,j)));
                }
            }
            return true;
        }
    }
}
