using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public partial class Manager {
    public class TeamJob {
        public int Id,After,Revision;
        public string Title,Scope,Criteria,Author,Reviewer,Base,Commit,Approved,Report,Feedback,Review;
        public bool Analysis;
        public List<string> Authors=new List<string>();
        public string State="queued";
    }
    public class TeamRun {
        public string Key=Guid.NewGuid().ToString("N"),Folder,Branch,Head,Goal,Criteria,Checks,Plan;
        public List<string> Members=new List<string>();
        public Dictionary<string,string> Ideas=new Dictionary<string,string>();
        public List<TeamJob> Jobs=new List<TeamJob>();
        public List<TeamTurn> Turns=new List<TeamTurn>();
        public bool Hold,Closed,Passed;
        public int Attempt,Merged;
        public string Integrated,Conflict,Results,Risks;
    }
    static string TeamIndex(Project p){
        return Path.Combine(root,"Teams",Guid.ParseExact(p.Id,"N").ToString("N")+".json");
    }
    static string TeamKey(TeamRun r){return Guid.ParseExact(r.Key,"N").ToString("N");}
    static string TeamDirectory(TeamRun r){
        var parent=Environment.GetCommandLineArgs().Contains("--test")?root:Path.Combine(local,"GptManager");
        string path=Path.Combine(parent,"TeamWork",TeamKey(r));
        if(path.StartsWith(r.Folder.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
            throw new IOException(Lang.Get("Выберите отдельную папку проекта вне хранилища рабочих копий."));
        return path;
    }
    static string TeamPath(TeamRun r,TeamJob j,bool review=false){
        string id=j.Id+"-"+j.Revision;
        return Path.Combine(TeamDirectory(r),review?"r"+id+"-"+j.Commit:"t"+id);
    }
    static string TeamBranch(TeamRun r,TeamJob j=null){
        return "codex/team-"+TeamKey(r)+"/"+(j==null?"integration-"+r.Attempt:"task-"+j.Id+"-"+j.Revision);
    }
    static string IntegrationPath(TeamRun r){return Path.Combine(TeamDirectory(r),"integration-"+r.Attempt);}
    static TeamRun ReadTeam(Project p){
        string path=TeamIndex(p);
        if(!File.Exists(path))return null;
        var r=new JavaScriptSerializer().Deserialize<TeamRun>(File.ReadAllText(path));
        TeamKey(r);
        if(r.Folder!=p.Folder||r.Members.Count<2||r.Members.Distinct().Count()!=r.Members.Count||r.Turns==null||
            r.Turns.Any(t=>PendingTurn(t)&&(!MatchesJob(r,t)||!r.Members.Contains(t.Owner)))||
            r.Jobs.Where((j,i)=>j.Id!=i+1||j.After<0||j.After>i||!r.Members.Contains(j.Author)||
                !j.Authors.Contains(j.Author)||(!j.Analysis&&r.Head==null)||
                ((j.State=="accepted"||j.State=="review")&&r.Head!=null&&j.Commit==null)).Any())
            throw new InvalidDataException();
        foreach(var hash in r.Jobs.SelectMany(j=>new[]{j.Base,j.Commit,j.Approved}).Concat(new[]{r.Head,r.Integrated}))
            if(hash!=null&&!Regex.IsMatch(hash,@"\A[0-9a-f]{40}(?:[0-9a-f]{24})?\z"))throw new InvalidDataException();
        return r;
    }
    // A single coordinator owns the index. Notes are local, regenerable views, never a shared queue.
    static void SaveTeam(Project p,TeamRun r){
        string index=TeamIndex(p);
        string dir=Path.Combine(Path.GetDirectoryName(index),TeamKey(r));
        foreach(var j in r.Jobs){
            var path=Path.Combine(dir,j.Id+".md");
            string body=String.Join("\n\n",new[]{"# "+j.Title,j.Scope,j.Criteria,j.Commit,j.Report,j.Feedback,j.Review});
            if(!File.Exists(path)||File.ReadAllText(path)!=body)WriteLocal(path,body);
        }
        var json=new JavaScriptSerializer().Serialize(r);
        if(r.Closed)WriteLocal(Path.Combine(dir,"archive.json"),json);
        WriteLocal(index,json);
    }
    static bool TeamProtected(Account a){
        try{
            var path=Path.Combine(root,"Teams");
            if(Directory.Exists(path))
                foreach(string fileName in Directory.EnumerateFiles(path,"*.json")){
                    var run=new JavaScriptSerializer().Deserialize<TeamRun>(File.ReadAllText(fileName));
                    if(!run.Closed&&run.Members.Contains(a.Id))return true;
                }
            return false;
        }catch(Exception){return true;}
    }
    static void TeamRequire(bool ok,string message){
        if(!ok)throw new InvalidOperationException(message);
    }
    Account Member(string id){return accounts.FirstOrDefault(a=>a.Id==id);}
    string TeamName(string id){var a=Member(id);return a==null?Lang.Get("Нет профиля"):CardName(a);}
    string TeamBlock(Account a){
        if(a==null||!a.Desktop||!Recent().Contains(a.Id)||!a.Limits.Any(q=>q.Automatic))
            return Lang.Get("Нет свежих данных");
        if(a.Limits.Any(q=>q.Value==0))return Lang.Get("Лимит исчерпан");
        if(a.Limits.Any(q=>q.Value<0))return Lang.Get("Нужна проверка");
        return a.Unresponsive?Lang.Get("Окно не отвечает"):"";
    }
    bool TeamAvailable(TeamRun r,string id){
        var a=Member(id);
        return r.Members.Contains(id)&&TeamBlock(a)==""&&!r.Members.Any(x=>SameLogin(a,Member(x)));
    }
    void TeamReady(TeamRun r,string id){
        TeamRequire(!r.Hold&&!r.Closed&&TeamAvailable(r,id),
            Lang.Get("Обновите лимиты или смените участника. Проверьте, что входы разные."));
    }
    static string[] TeamLines(string text){
        return (text??"").Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)
            .Select(s=>s.Trim()).Where(s=>s!="").ToArray();
    }
    static bool Overlap(string a,string b){
        a=a.Trim().Replace('\\','/').Trim('/').ToLowerInvariant();
        b=b.Trim().Replace('\\','/').Trim('/').ToLowerInvariant();
        return a=="."||b=="."||a=="*"||b=="*"||(a+"/").StartsWith(b+"/",StringComparison.Ordinal)||(b+"/").StartsWith(a+"/",StringComparison.Ordinal);
    }
    static string TeamPlan(TeamRun r){
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lines=new List<string>();
        var scopes=new List<string>();
        foreach(string id in r.Members){
            foreach(string idea in TeamLines(r.Ideas[id])){
                var fields=idea.Split('|').Select(s=>s.Trim()).ToArray();
                TeamRequire(fields.Length==3&&fields.All(s=>s!=""),Lang.Get("Нужны три поля через | в каждой строке."));
                if(!seen.Add(fields[0]+"|"+fields[1]))continue;
                int after=r.Head==null||fields[1]=="?"?0:scopes.FindLastIndex(s=>s!="?"&&Overlap(s,fields[1]))+1;
                lines.Add((lines.Count%r.Members.Count+1)+" | "+after+" | "+String.Join(" | ",fields));
                scopes.Add(fields[1]);
            }
        }
        return String.Join("\r\n",lines);
    }
    static bool Depends(TeamRun r,TeamJob j,int id){
        while(j.After!=0){
            if(j.After==id)return true;
            j=r.Jobs[j.After-1];
        }
        return false;
    }
    static void PlanJobs(TeamRun r,string plan){
        var jobs=new List<TeamJob>();
        foreach(string lineText in TeamLines(plan)){
            var f=lineText.Split('|').Select(s=>s.Trim()).ToArray();
            int who=0,after=0;
            TeamRequire(f.Length==5&&f.All(s=>s!="")&&Int32.TryParse(f[0],out who)&&who>=1&&who<=r.Members.Count&&
                Int32.TryParse(f[1],out after)&&after>=0&&after<=jobs.Count,
                Lang.Get("Проверьте поля плана, номер автора и номер предыдущей задачи."));
            var j=new TeamJob{Id=jobs.Count+1,After=after,Title=f[2],Scope=f[3],Criteria=f[4],
                Author=r.Members[who-1],Reviewer=r.Members[who%r.Members.Count],Analysis=r.Head==null||f[3]=="?"};
            j.Authors.Add(j.Author);
            if(!j.Analysis){
                TeamRequire(j.Scope=="."||j.Scope=="*"||(!Path.IsPathRooted(j.Scope)&&
                    !j.Scope.Replace('\\','/').Split('/').Any(s=>s=="."||s==".."||s.Trim()==""||s.Contains("*")||s.Contains("?"))),
                    Lang.Get("Укажите один относительный путь или точку для всего проекта."));
                foreach(var prev in jobs.Where(x=>!x.Analysis&&Overlap(x.Scope,j.Scope))){
                    int n=after;
                    while(n>0&&n!=prev.Id)n=jobs[n-1].After;
                    TeamRequire(n!=0,Lang.Get("Области пересекаются. Укажите зависимость от задачи №")+prev.Id);
                }
            }
            jobs.Add(j);
        }
        TeamRequire(jobs.Count>0,Lang.Get("Добавьте задачу."));
        r.Jobs=jobs;r.Plan=plan;
    }
    static bool CanStartTeamJob(TeamRun r,TeamJob j){
        return !r.Hold&&!r.Closed&&(j.After==0||r.Jobs[j.After-1].State=="accepted");
    }
    static void PrepareTeamJob(TeamRun r,TeamJob j){
        TeamRequire(CanStartTeamJob(r,j)&&j.State=="queued",Lang.Get("Ожидает принятия основы"));
        j.Base=r.Head;
        for(int i=j.After;i>0;i=r.Jobs[i-1].After){
            var prerequisite=r.Jobs[i-1];
            ValidateTeamCommit(r,prerequisite);
            if(prerequisite.Commit!=null&&j.Base==r.Head)j.Base=prerequisite.Commit;
        }
        if(j.Base!=null)TeamProcess.Tree(r.Folder,TeamPath(r,j),TeamBranch(r,j),j.Base);
        j.State="working";
    }
    static void SubmitTeamJob(TeamRun r,TeamJob j,string report,string expected){
        TeamRequire(CanStartTeamJob(r,j)&&(j.State=="working"||j.State=="fix")&&!String.IsNullOrWhiteSpace(report),
            Lang.Get("Добавьте отчёт и результаты проверок."));
        if(j.Base!=null){
            string path=TeamPath(r,j);
            TeamProcess.Tree(r.Folder,path,TeamBranch(r,j),j.Base);
            TeamProcess.Clean(path,TeamBranch(r,j),expected);
            TeamRequire(j.Analysis?expected==j.Base:expected!=j.Base&&expected!=j.Commit,
                Lang.Get("Нужен новый коммит. Для анализа оставьте исходный коммит."));
            var prior=j.Commit;
            j.Commit=expected;
            try{TeamProcess.Tree(r.Folder,TeamPath(r,j,true),"",j.Commit);}
            catch{j.Commit=prior;throw;}
        }
        j.Report=report;j.Approved=null;j.Review=null;j.State="review";
    }
    static void ValidateTeamCommit(TeamRun r,TeamJob j){
        if(j.Commit==null){TeamRequire(r.Head==null&&j.Analysis,Lang.Get("Ожидает независимой проверки"));return;}
        TeamRequire(TeamProcess.Head(TeamPath(r,j))==j.Commit,Lang.Get("Изменился коммит. Обновите очередь и повторите проверку."));
        TeamProcess.Clean(TeamPath(r,j),TeamBranch(r,j),j.Commit);
        TeamProcess.Clean(TeamPath(r,j,true),"",j.Commit);
    }
    void ReviewTeamJob(TeamRun r,TeamJob j,string reviewer,bool accept,string text){
        TeamRequire(CanStartTeamJob(r,j)&&j.State=="review"&&reviewer==j.Reviewer&&r.Members.Contains(reviewer)&&
            !j.Authors.Contains(reviewer)&&Member(reviewer)!=null&&!j.Authors.Any(id=>SameLogin(Member(reviewer),Member(id)))&&
            !String.IsNullOrWhiteSpace(text),Lang.Get("Нужен независимый проверяющий и его отчёт."));
        ValidateTeamCommit(r,j);
        j.State=accept?"accepted":"fix";
        j.Approved=accept?j.Commit:null;
        if(accept)j.Review=text;else j.Feedback=text;
    }
    static void ResetIntegration(TeamRun r){
        r.Integrated=r.Results=r.Conflict=r.Risks=null;r.Passed=false;r.Merged=0;r.Attempt++;
    }
    static void ReopenTeamJob(TeamRun r,TeamJob j){
        j.State="fix";j.Approved=null;j.Review=null;
        foreach(var child in r.Jobs.Where(x=>Depends(r,x,j.Id))){
            child.State="queued";child.Approved=child.Base=child.Commit=child.Review=null;
            child.Revision++;
        }
        ResetIntegration(r);
    }
    static bool RefreshTeam(TeamRun r){
        bool changed=false;
        if(r.Closed)return false;
        foreach(var j in r.Jobs.Where(x=>x.State=="accepted"||x.State=="review")){
            if(j.Commit!=null&&TeamProcess.Head(TeamPath(r,j))!=j.Commit){
                ReopenTeamJob(r,j);changed=true;
            }
        }
        return changed;
    }
    void CheckApprovals(TeamRun r){
        TeamRequire(!r.Closed&&!r.Hold&&r.Jobs.Count>0&&r.Jobs.All(j=>j.State=="accepted"&&j.Approved==j.Commit&&
            r.Members.Contains(j.Reviewer)&&!j.Authors.Contains(j.Reviewer)&&Member(j.Reviewer)!=null&&!j.Authors.Any(id=>SameLogin(Member(j.Reviewer),Member(id)))),
            Lang.Get("Ожидает независимой проверки"));
        foreach(var j in r.Jobs)ValidateTeamCommit(r,j);
    }
    void IntegrateTeam(Project p,TeamRun r){
        CheckApprovals(r);
        if(r.Head==null||r.Jobs.All(j=>j.Analysis))return;
        var path=IntegrationPath(r);
        string branch=TeamBranch(r);
        TeamProcess.Tree(r.Folder,path,branch,r.Head);
        if(r.Integrated==null)r.Integrated=r.Head;
        var jobs=r.Jobs.Where(j=>!j.Analysis).ToList();
        while(r.Merged<jobs.Count){
            var j=jobs[r.Merged];
            var head=TeamProcess.Head(path);
            if(head==r.Integrated){
                TeamProcess.Clean(path,branch,head);
                var merge=TeamProcess.Git(path,"-c","user.name=GPT Manager","-c","user.email=team@localhost",
                    "merge","--no-ff","--no-edit","--no-stat","-m","Team task "+j.Id,j.Approved);
                if(merge.Code!=0){
                    r.Conflict=TeamProcess.Status(path);
                    if(r.Conflict=="")r.Conflict=Lang.Get("Слияние не выполнено. Проверьте Git.");
                    SaveTeam(p,r);return;
                }
                head=TeamProcess.Head(path);
            }
            TeamProcess.Clean(path,branch,head);
            // Recover only the expected two-parent merge after a crash or a manual conflict resolution.
            TeamRequire(TeamProcess.Require(path,"show","-s","--format=%P",head)==r.Integrated+" "+j.Approved,
                Lang.Get("Неожиданные родители коммита слияния."));
            r.Integrated=head;r.Merged++;r.Conflict=null;SaveTeam(p,r);
        }
        TeamProcess.Clean(path,branch,r.Integrated);
        SaveTeam(p,r);
    }
    static string TeamDiff(TeamRun r){
        return TeamProcess.Require(IntegrationPath(r),"diff","--no-ext-diff","--no-textconv",r.Head,r.Integrated,"--");
    }
    static int TeamPort(TeamRun r,int number){return 18000+Convert.ToInt32(r.Key.Substring(0,4),16)%20000+number;}
    static void TestIntegration(Project p,TeamRun r,System.Threading.CancellationToken cancel=default(System.Threading.CancellationToken)){
        var path=IntegrationPath(r);
        TeamRequire(r.Integrated!=null&&r.Merged==r.Jobs.Count(x=>!x.Analysis)&&r.Conflict==null&&!r.Hold&&!r.Closed,
            Lang.Get("Завершите интеграцию."));
        TeamProcess.Clean(path,TeamBranch(r),r.Integrated);
        r.Results="";r.Passed=false;SaveTeam(p,r);
        int i=0;
        foreach(string command in TeamLines(r.Checks)){
            int code=TeamProcess.TestCommand(path,command,"team_"+r.Key,TeamPort(r,0),cancel);
            r.Results+="#"+(++i)+" · exit "+code+"\n";SaveTeam(p,r);
            if(code!=0)return;
            TeamProcess.Clean(path,TeamBranch(r),r.Integrated);
        }
        r.Passed=i>0;SaveTeam(p,r);
    }
}
