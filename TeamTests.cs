using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

public partial class Manager {
    static IEnumerable<Button> TeamButtons(DependencyObject element){
        if(element is Button){yield return (Button)element;yield break;}
        foreach(var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            foreach(var button in TeamButtons(child))yield return button;
    }
    static void PressTeamButton(Dialog window,string name){
        var b=TeamButtons(window.body).Single(x=>AutomationProperties.GetName(x)==Lang.Get(name));
        Check(b.IsEnabled);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    async Task TestTeamWindow(){
        var folder=Directory.CreateDirectory(Path.Combine(root,"Окно команды")).FullName;
        var p=new Project{Folder=folder,Id=ProjectId(folder)};
        accounts=new List<Account>{new Account{Name="A"},new Account{Name="B"}};
        foreach(var a in accounts){
            a.Desktop=true;a.Login="Вход выполнен";
            a.Email=a.Name;
            a.Limits.Add(new Quota{Automatic=true,Left=65,Updated=DateTime.Now});
        }
        for(int pass=0;pass<2;pass++){
            var board=new TeamBoard(this,p);
            var d=board.Window;
            d.ShowInTaskbar=false;
            d.Show();
            try{
                for(int i=0;i<200&&!d.body.IsEnabled;i++)await Task.Delay(50);
                Check(d.body.IsEnabled&&d.ActualWidth==780&&d.ActualHeight<=510);
                if(pass==0){
                    var fields=d.body.Children.OfType<TextBox>().ToList();
                    Check(fields.Count==3);
                    fields[0].Text="Demo";fields[1].Text="OK";fields[2].Text="exit 0";
                    foreach(var box in d.body.Children.OfType<CheckBox>())box.IsChecked=true;
                    PressTeamButton(d,"Собрать предложения");
                    Check(ReadTeam(p).Goal=="Demo"&&TeamProtected(accounts[0]));
                    PressTeamButton(d,"Пауза");
                    Check(ReadTeam(p).Hold);
                }else{
                    PressTeamButton(d,"Продолжить");
                    Check(!ReadTeam(p).Hold);
                    Check(TeamButtons(d.body).Count(x=>AutomationProperties.GetName(x)==Lang.Get("Открыть в Codex"))==2);
                    bool inspected=false;
                    var inspect=d.Dispatcher.BeginInvoke(new Action(()=>{
                        var approval=d.OwnedWindows.OfType<Dialog>().Single();
                        var text=approval.body.Children.OfType<TextBox>().Single();
                        inspected=text.IsReadOnly&&text.Text.Contains(folder)&&text.Text.Contains("Demo")&&text.Text.Contains("exit 0");
                        approval.Close();
                    }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    TeamButtons(d.body).First(x=>AutomationProperties.GetName(x)==Lang.Get("Автозапуск"))
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await inspect.Task;
                    Check(inspected&&ReadTeam(p).Turns.Count==0);
                }
            }finally{d.Close();}
        }
        var run=ReadTeam(p);
        run.Closed=true;SaveTeam(p,run);
    }
    static void ExpectTeamFailure(Action action){
        try{action();}catch(InvalidOperationException){return;}
        throw new Exception("Expected a team validation error");
    }
    static string TeamFixtureCommit(string folder,string name,string value){
        File.WriteAllText(Path.Combine(folder,name),value+"\n");
        TeamProcess.Require(folder,"add","--",name);
        TeamProcess.Require(folder,"-c","user.name=Test","-c","user.email=test@localhost","commit","-m","fixture");
        return TeamProcess.Head(folder);
    }
    void PreviewTeam(){
        var run=new TeamRun{Folder=SelectedProject.Folder,Branch="main",Head=new string('a',40),
            Goal=Lang.English?"Improve project search":"Улучшить поиск по проекту",
            Criteria=Lang.English?"Tests pass":"Тесты проходят",Members=accounts.Take(2).Select(a=>a.Id).ToList()};
        PlanJobs(run,Lang.English?"1|0|Filter results|Search.cs|Keyboard support\n2|0|Add tests|Tests.cs|Empty query":
            "1|0|Фильтр результатов|Search.cs|Работает с клавиатуры\n2|0|Добавить тесты|Tests.cs|Пустой запрос");
        run.Jobs[0].State="review";run.Jobs[0].Commit=new string('b',40);
        var board=new TeamBoard(this,SelectedProject);
        board.Preview(run,Lang.English?"en-team":"team");
        run.Turns.Add(new TeamTurn{Job=1,Owner=run.Jobs[0].Reviewer,Role="review",ReadOnly=true,
            Base=run.Jobs[0].Commit,Thread="example",Turn="example",State="unknown"});
        board.Preview(run,Lang.English?"en-team-recover":"team-recover");
        run.Turns.Clear();
        run.Members.Clear();
        board.Preview(run,Lang.English?"en-team-setup":"team-setup");
    }
    void TestTeam(){
        TestTeamServer();
        var m=new Manager();
        m.accounts.Clear();
        var a=new Account{Desktop=true,Login="Вход выполнен",Name="Alpha"};
        var b=new Account{Desktop=true,Login="Вход выполнен",Name="Beta"};
        m.accounts.AddRange(new[]{a,b});
        foreach(var item in m.accounts)item.Limits.Add(new Quota{Left=80,Updated=DateTime.Now,Automatic=true});
        string folder=Directory.CreateDirectory(Path.Combine(root,"Тест & проект")).FullName;
        var p=new Project{Folder=folder,Id=ProjectId(folder)};
        var r=new TeamRun{Folder=folder,Members=new List<string>{a.Id,b.Id},Goal="Test",Criteria="ok"};
        Check(m.TeamAvailable(r,a.Id));
        a.Email=b.Email="fixture@example.org";Check(!m.TeamAvailable(r,a.Id));b.Email="";
        a.Limits[0].Left=0;Check(!m.TeamAvailable(r,a.Id));a.Limits[0].Left=80;
        ApplyResult(a,null);Check(!m.TeamAvailable(r,a.Id));a.Login="Вход выполнен";
        r.Ideas[a.Id]="A|src|test";r.Ideas[b.Id]="A|src|test\nB|src/B|test";
        PlanJobs(r,TeamPlan(r));Check(r.Jobs.Count==2&&r.Jobs[1].After==0&&r.Jobs[0].Analysis);
        PrepareTeamJob(r,r.Jobs[0]);SubmitTeamJob(r,r.Jobs[0],"report",null);
        m.ReviewTeamJob(r,r.Jobs[0],b.Id,true,"reproduced");
        Check(!Directory.EnumerateFileSystemEntries(folder).Any());
        if(!(Environment.GetEnvironmentVariable("PATH")??"").Split(';').Any(d=>File.Exists(Path.Combine(d,"git.exe"))))return;
        TeamProcess.Require(folder,"init","-b","main");
        r.Head=TeamFixtureCommit(folder,"base.txt","original");
        PlanJobs(r,TeamPlan(r));Check(r.Jobs[1].After==1&&!r.Jobs[0].Analysis);
        File.WriteAllText(Path.Combine(folder,"base.txt"),"unsaved");
        File.WriteAllText(Path.Combine(folder,"local.txt"),"private");
        var before=TeamProcess.Status(folder);
        ExpectTeamFailure(()=>PlanJobs(r,"1|0|A|src|test\n2|0|B|src/B|test"));
        PlanJobs(r,"1|0|A|a.txt|test\n2|0|B|b.txt|test\n1|1|C|a.txt|test");
        r.Hold=true;SaveTeam(p,r);
        Check(TeamProtected(a)&&!a.KeepOpen);
        r=ReadTeam(p);
        var x=r.Jobs[0];var y=r.Jobs[1];var z=r.Jobs[2];
        ExpectTeamFailure(()=>PrepareTeamJob(r,x));r.Hold=false;
        ExpectTeamFailure(()=>PrepareTeamJob(r,z));
        PrepareTeamJob(r,x);PrepareTeamJob(r,y);ExpectTeamFailure(()=>PrepareTeamJob(r,x));
        Check(x.Reviewer==b.Id&&y.Reviewer==a.Id);
        var first=Task.Run(()=>TeamFixtureCommit(TeamPath(r,x),"a.txt","1"));
        var second=Task.Run(()=>TeamFixtureCommit(TeamPath(r,y),"b.txt","2"));
        Task.WaitAll(first,second);
        m.ApplyTurnResult(r,new TeamTurn{Job=x.Id,Role="author",Owner=x.Author,State="result",Base=x.Base,Result="ok",Checks="passed",Verdict="ready"});
        SubmitTeamJob(r,y,"ok",second.Result);
        Check(TeamProcess.Head(TeamPath(r,x,true))==first.Result&&TeamPath(r,x)!=TeamPath(r,x,true));
        ExpectTeamFailure(()=>m.ReviewTeamJob(r,x,a.Id,true,"self"));
        m.ReviewTeamJob(r,x,b.Id,false,"a.txt:1\nread\n3\n1");
        ExpectTeamFailure(()=>SubmitTeamJob(r,x,"ok",first.Result));
        string revised=TeamFixtureCommit(TeamPath(r,x),"a.txt","3");
        SubmitTeamJob(r,x,"ok",revised);
        m.ApplyTurnResult(r,new TeamTurn{Job=x.Id,Role="review",Owner=b.Id,ReadOnly=true,Base=x.Commit,State="result",Result="ok",Checks="passed",Verdict="approve"});
        m.ReviewTeamJob(r,y,a.Id,true,"ok");
        string changed=TeamFixtureCommit(TeamPath(r,x),"a.txt","4");
        ExpectTeamFailure(()=>PrepareTeamJob(r,z));
        Check(RefreshTeam(r)&&x.Approved==null&&x.State=="fix"&&!CanStartTeamJob(r,z));
        SubmitTeamJob(r,x,"ok",changed);m.ReviewTeamJob(r,x,b.Id,true,"ok");
        PrepareTeamJob(r,z);Check(z.Base==changed);
        SubmitTeamJob(r,z,"ok",TeamFixtureCommit(TeamPath(r,z),"a.txt","5"));
        m.ReviewTeamJob(r,z,b.Id,true,"ok");
        SaveTeam(p,r);r=ReadTeam(p);m.IntegrateTeam(p,r);
        Check(r.Merged==3&&TeamDiff(r).Contains("b.txt"));
        r.Checks="exit 9";TestIntegration(p,r);Check(!r.Passed);
        r.Checks="if (!(Test-Path a.txt) -or !(Test-Path b.txt) -or !$env:TEAM_PORT) {exit 2}";
        TestIntegration(p,r);Check(ReadTeam(p).Passed);
        var conflict=new TeamRun{Members=r.Members,Folder=folder,Head=r.Head};
        PlanJobs(conflict,"1|0|A|one|test\n2|0|B|two|test");
        foreach(var job in conflict.Jobs){
            PrepareTeamJob(conflict,job);
            SubmitTeamJob(conflict,job,"ok",TeamFixtureCommit(TeamPath(conflict,job),"base.txt",job.Title));
            m.ReviewTeamJob(conflict,job,job.Reviewer,true,"ok");
        }
        m.IntegrateTeam(p,conflict);
        Check(ReadTeam(p).Conflict.Contains("base.txt")&&conflict.Merged==1);
        TeamFixtureCommit(IntegrationPath(conflict),"base.txt","resolved");
        m.IntegrateTeam(p,conflict);Check(conflict.Merged==2&&conflict.Conflict==null);
        conflict.Closed=true;SaveTeam(p,conflict);Check(!TeamProtected(a));
        Check(TeamProcess.Head(folder)==r.Head&&TeamProcess.Status(folder)==before&&
            File.ReadAllText(Path.Combine(folder,"base.txt"))=="unsaved"&&File.ReadAllText(Path.Combine(folder,"local.txt"))=="private");
    }
}
