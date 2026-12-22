using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

public partial class Manager {
    public class TeamTurn {
        public int Job,Revision;
        public string Owner,Role,AccountStamp,Thread,Turn,Base;
        public string Attempt=Guid.NewGuid().ToString("N"),State="preparing";
        public string Result,Checks,Verdict;
        public bool ReadOnly,LimitReached;
    }
    static string EncodeTeam(object data){
        return new JavaScriptSerializer{MaxJsonLength=16777216}.Serialize(data);
    }
    static Map DecodeTeam(string data){
        return new JavaScriptSerializer{MaxJsonLength=16777216}.Deserialize<Map>(data);
    }
    static object ValueOf(Map map,string name){
        object value;
        return map!=null&&map.TryGetValue(name,out value)?value:null;
    }
    static string FieldOf(Map map,string name){return ValueOf(map,name) as string;}
    static Map ObjectOf(Map map,string name){return ValueOf(map,name) as Map;}
    static IEnumerable<Map> ItemsOf(Map map,string name){
        var items=ValueOf(map,name) as System.Collections.IEnumerable;
        return items==null?Enumerable.Empty<Map>():items.OfType<Map>();
    }
    // One UTF-8 stream pair per child. Neither stderr nor raw notifications enter the journal.
    sealed class TeamPipe:IDisposable {
        readonly Process child;
        readonly StreamWriter input;
        readonly StreamReader output;
        Task<string> next;
        public TeamPipe(ProcessStartInfo info){
            info.StandardOutputEncoding=new UTF8Encoding(false);
            child=Process.Start(info);
            child.BeginErrorReadLine();
            input=new StreamWriter(child.StandardInput.BaseStream,new UTF8Encoding(false)){AutoFlush=true};
            output=child.StandardOutput;
        }
        public void Send(object message){input.WriteLine(EncodeTeam(message));}
        public Map Receive(int timeout,Action tick){
            var timer=Stopwatch.StartNew();
            if(next==null)next=output.ReadLineAsync();
            while(!next.Wait(150)){
                tick();
                if(timer.ElapsedMilliseconds>timeout)throw new TimeoutException();
            }
            var line=next.Result;next=null;
            if(line==null)throw new EndOfStreamException();
            return DecodeTeam(line);
        }
        public void Dispose(){
            try{
                try{input.Close();}catch(IOException){}
                if(!child.WaitForExit(3000))child.Kill();
            }catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            finally{child.Dispose();}
        }
    }
    static readonly object schemaLock=new object();
    static string verifiedSchema;
    static void CheckTeamSchema(string exe){
        lock(schemaLock){
            var key=exe+"|"+File.GetLastWriteTimeUtc(exe).Ticks;
            if(verifiedSchema==key)return;
            var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"GptTeam-"+Guid.NewGuid().ToString("N"))).FullName;
            var info=StartInfo(exe,folder,false);
            info.Arguments="app-server generate-json-schema --out schema";
            using(var child=Process.Start(info)){
                child.StandardInput.Close();child.BeginOutputReadLine();child.BeginErrorReadLine();
                if(!child.WaitForExit(20000)){child.Kill();throw new TimeoutException();}
                if(child.ExitCode!=0)throw new InvalidDataException();
            }
            Action<string,string> require=(fileName,names)=>{
                var schema=File.ReadAllText(Path.Combine(folder,"schema",fileName+".json"));
                if(names.Split(' ').Any(s=>!schema.Contains("\""+s+"\"")))throw new InvalidDataException();
            };
            require("ClientRequest","initialize account/read account/rateLimits/read thread/start thread/read thread/resume thread/turns/list turn/start turn/interrupt");
            require("ServerRequest","item/commandExecution/requestApproval item/fileChange/requestApproval item/permissions/requestApproval");
            require("ServerNotification","turn/completed item/completed");
            require(@"v2\ThreadStartParams","approvalsReviewer user sandbox workspace-write read-only");
            require(@"v2\TurnStartParams","outputSchema clientUserMessageId sandboxPolicy workspaceWrite readOnly writableRoots");
            require(@"v2\ThreadTurnsListParams","itemsView full");
            verifiedSchema=key;
        }
    }
    static string TeamIdentity(string email,string plan){
        if(String.IsNullOrWhiteSpace(email))return null;
        return BlockHash(email.Trim().ToUpperInvariant()+"\n"+(plan??"").ToUpperInvariant());
    }
    static ProcessStartInfo TeamStartInfo(string exe,string profile){
        var info=StartInfo(exe,profile,false);
        info.Arguments="app-server --stdio";
        foreach(string name in new[]{"OPENAI_API_KEY","CODEX_API_KEY","OPENAI_BASE_URL","CODEX_THREAD_ID","CODEX_INTERNAL_ORIGINATOR_OVERRIDE"})
            info.EnvironmentVariables.Remove(name);
        // Keep project-wide Basic Memory tools out of every team thread, including analysis.
        var config=ReadProfileText(Path.Combine(profile,"codex","config.toml"));
        foreach(System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(config,@"\[mcp_servers\.(gpt_memory_[a-f0-9]{12})\]"))
            info.Arguments+=" -c mcp_servers."+match.Groups[1].Value+".enabled=false";
        return info;
    }
    sealed class TeamServer {
        readonly TeamTurn turn;
        readonly string folder;
        readonly Action<object> send;
        readonly Func<int,Action,Map> receive;
        readonly Action save;
        readonly Func<string,string,bool> approve;
        readonly CancellationToken cancel;
        int sequence;
        bool sentStop,listening;
        readonly Queue<Map> early=new Queue<Map>();
        readonly Stopwatch stopTimer=new Stopwatch();
        string finalText,terminal;
        readonly Dictionary<string,string> changes=new Dictionary<string,string>();
        public TeamServer(TeamTurn attempt,string cwd,Action<object> write,Func<int,Action,Map> read,
            Action checkpoint,Func<string,string,bool> consent,CancellationToken token){
            turn=attempt;folder=cwd;send=write;receive=read;save=checkpoint;approve=consent;cancel=token;
        }
        void Mark(string state){turn.State=state;save();}
        void Tick(){
            if(!cancel.IsCancellationRequested)return;
            if(!listening){
                if(turn.State!="sending"||turn.Thread==null)throw new OperationCanceledException();
                return;
            }
            if(!sentStop){
                sentStop=true;stopTimer.Start();
                send(new{id=++sequence,method="turn/interrupt",@params=new{threadId=turn.Thread,turnId=turn.Turn}});
                Mark("stopping");
            }
            if(stopTimer.ElapsedMilliseconds>20000)throw new TimeoutException();
        }
        public Map Call(string method,object args){
            int id=++sequence;
            send(new{id=id,method=method,@params=args});
            var timer=Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<60000){
                var message=receive(60000,Tick);
                if(FieldOf(message,"method")==null&&Object.Equals(ValueOf(message,"id"),id)){
                    var result=ObjectOf(message,"result");
                    if(result==null)throw new InvalidDataException();
                    return result;
                }
                // A notification or approval can arrive before the turn/start response.
                // Bind to the returned turn ID before consuming any of those events.
                if(method=="turn/start"&&FieldOf(message,"method")!=null){
                    if(early.Count>=256)throw new InvalidDataException();
                    early.Enqueue(message);
                }else Event(message);
            }
            throw new TimeoutException();
        }
        public void Initialize(){
            Call("initialize",new{clientInfo=new{name="gpt_manager_team",title="GPT Manager",version=version}});
            send(new{method="initialized",@params=new{}});
        }
        public void VerifyAccount(bool recovery){
            var identity=ObjectOf(Call("account/read",new{refreshToken=false}),"account");
            if(FieldOf(identity,"type")!="chatgpt"||String.IsNullOrEmpty(turn.AccountStamp)||
                TeamIdentity(FieldOf(identity,"email"),FieldOf(identity,"planType"))!=turn.AccountStamp)
                throw new UnauthorizedAccessException();
            if(recovery)return;
            var rates=Call("account/rateLimits/read",new{});
            var parsed=new JavaScriptSerializer().Deserialize<Result>(EncodeTeam(rates));
            var quotas=ParseSnapshot(parsed.rateLimits);
            if(quotas.Count==0||quotas.Any(q=>q.Value<=0)||
                quotas.Count!=new[]{parsed.rateLimits.primary,parsed.rateLimits.secondary}.Count(w=>w!=null))
                throw new InvalidOperationException();
        }
        public void Bind(string thread){
            var parameters=new Map{{"cwd",folder},{"approvalPolicy","on-request"},{"approvalsReviewer","user"},
                {"sandbox",turn.ReadOnly?"read-only":"workspace-write"}};
            if(thread!=null){parameters["threadId"]=thread;parameters["excludeTurns"]=true;}
            var reply=Call(thread==null?"thread/start":"thread/resume",parameters);
            var id=FieldOf(ObjectOf(reply,"thread"),"id");
            var sandbox=ObjectOf(reply,"sandbox");
            if(String.IsNullOrWhiteSpace(id)||(thread!=null&&thread!=id)||
                !SameFolder(FieldOf(reply,"cwd"))||FieldOf(reply,"approvalsReviewer")!="user"||
                FieldOf(reply,"approvalPolicy")!="on-request"||
                !Object.Equals(ValueOf(sandbox,"networkAccess")??false,false)||
                FieldOf(sandbox,"type")!=(turn.ReadOnly?"readOnly":"workspaceWrite")){
                if(thread==null)turn.State="sandbox";
                throw new InvalidDataException();
            }
            turn.Thread=id;
        }
        bool SameFolder(string path){
            return !String.IsNullOrWhiteSpace(path)&&String.Equals(Path.GetFullPath(path).TrimEnd('\\'),Path.GetFullPath(folder).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
        }
        public void Start(string prompt){
            cancel.ThrowIfCancellationRequested();
            Bind(null);
            var policy=new Map{{"type",turn.ReadOnly?"readOnly":"workspaceWrite"},{"networkAccess",false}};
            if(!turn.ReadOnly){
                policy["writableRoots"]=new[]{folder};policy["excludeSlashTmp"]=true;policy["excludeTmpdirEnvVar"]=true;
            }
            var schema=new{type="object",additionalProperties=false,required=new[]{"report","checks","verdict"},
                properties=new{report=new{type="string"},checks=new{type="string"},
                    verdict=new{type="string",@enum=new[]{"ready","approve","revise","blocked"}}}};
            cancel.ThrowIfCancellationRequested();
            Mark("sending");
            var result=Call("turn/start",new{threadId=turn.Thread,clientUserMessageId=turn.Attempt,cwd=folder,
                input=new[]{new{type="text",text=prompt}},approvalPolicy="on-request",approvalsReviewer="user",
                sandboxPolicy=policy,outputSchema=schema});
            turn.Turn=FieldOf(ObjectOf(result,"turn"),"id");
            if(String.IsNullOrWhiteSpace(turn.Turn))throw new InvalidDataException();
            Mark("running");
            Listen();
        }
        void Listen(){
            listening=true;
            while(terminal==null){
                Tick();
                Event(early.Count>0?early.Dequeue():receive(1800000,Tick));
            }
            Complete();
        }
        bool Matches(Map p){
            return !String.IsNullOrEmpty(turn.Turn)&&turn.Thread==FieldOf(p,"threadId")&&turn.Turn==FieldOf(p,"turnId");
        }
        void Permission(string method,object id,Map p){
            bool command=method=="item/commandExecution/requestApproval";
            bool file=method=="item/fileChange/requestApproval";
            bool permissions=method=="item/permissions/requestApproval";
            if(!command&&!file&&!permissions){
                send(new{id=id,error=new{code=-32601,message="Unsupported request"}});return;
            }
            var request=ObjectOf(p,"permissions");
            string item=FieldOf(p,"itemId"),detail=null;
            if(item!=null)changes.TryGetValue(item,out detail);
            bool allowed=Matches(p)&&item!=null&&!turn.ReadOnly&&!cancel.IsCancellationRequested&&
                (command?!String.IsNullOrWhiteSpace(FieldOf(p,"command")):file?detail!=null||FieldOf(p,"grantRoot")!=null:request!=null);
            bool yes=allowed&&approve(method,(detail??"")+"\n"+EncodeTeam(p))&&!cancel.IsCancellationRequested;
            if(permissions)send(new{id=id,result=new{permissions=yes?request:new Map(),scope="turn"}});
            else send(new{id=id,result=new{decision=yes?"accept":"decline"}});
        }
        void Capture(Map item){
            if(FieldOf(item,"type")!="agentMessage")return;
            string phase=FieldOf(item,"phase");
            if(phase==null||phase=="final_answer")finalText=FieldOf(item,"text");
        }
        void Event(Map message){
            string method=FieldOf(message,"method");
            if(method==null)return;
            var p=ObjectOf(message,"params");
            if(ValueOf(message,"id")!=null){Permission(method,message["id"],p);return;}
            if(method=="account/rateLimits/updated"&&!turn.LimitReached){
                var snapshot=new JavaScriptSerializer().Deserialize<Result>(EncodeTeam(p));
                if(snapshot!=null&&ParseSnapshot(snapshot.rateLimits).Any(q=>q.Value==0)){
                    turn.LimitReached=true;
                    save();
                }
                return;
            }
            if(listening&&method=="turn/completed"&&turn.Thread!=null&&FieldOf(p,"threadId")==turn.Thread){
                var ended=ObjectOf(p,"turn");
                if(!String.IsNullOrEmpty(turn.Turn)&&FieldOf(ended,"id")==turn.Turn){
                    terminal=FieldOf(ended,"status");
                    foreach(var item in ItemsOf(ended,"items"))Capture(item);
                }
            }
            if(!Matches(p))return;
            var current=ObjectOf(p,"item");
            if(method=="item/started"&&FieldOf(current,"type")=="fileChange"&&FieldOf(current,"id")!=null)
                changes[FieldOf(current,"id")]=EncodeTeam(ValueOf(current,"changes"));
            if(method=="item/completed")Capture(current);
        }
        void Complete(){
            if(terminal=="interrupted"||terminal=="failed"){Mark(terminal);return;}
            if(terminal!="completed")throw new InvalidDataException();
            if(sentStop){Mark("invalid");return;}
            Map output=null;
            try{if(finalText!=null&&finalText.Length<=24000)output=DecodeTeam(finalText);}catch(ArgumentException){}catch(InvalidOperationException){}
            string report=FieldOf(output,"report"),checks=FieldOf(output,"checks"),verdict=FieldOf(output,"verdict");
            if(String.IsNullOrWhiteSpace(report)||String.IsNullOrWhiteSpace(checks)||
                !(turn.Role=="review"?new[]{"approve","revise","blocked"}:new[]{"ready","blocked"}).Contains(verdict)){
                Mark("invalid");return;
            }
            turn.Result=report;turn.Checks=checks;turn.Verdict=verdict;
            Mark(verdict=="blocked"?"blocked":"result");
        }
        public void Recover(){
            if(String.IsNullOrEmpty(turn.Thread))throw new InvalidDataException();
            var thread=ObjectOf(Call("thread/read",new{threadId=turn.Thread,includeTurns=false}),"thread");
            if(FieldOf(thread,"id")!=turn.Thread||!SameFolder(FieldOf(thread,"cwd")))throw new InvalidDataException();
            var page=Call("thread/turns/list",new{threadId=turn.Thread,itemsView="full",limit=10,sortDirection="desc"});
            var match=ItemsOf(page,"data").SingleOrDefault(t=>!String.IsNullOrEmpty(turn.Turn)?
                FieldOf(t,"id")==turn.Turn:ItemsOf(t,"items").Any(i=>FieldOf(i,"type")=="userMessage"&&FieldOf(i,"clientId")==turn.Attempt));
            if(match==null||String.IsNullOrWhiteSpace(FieldOf(match,"id")))throw new InvalidDataException();
            turn.Turn=FieldOf(match,"id");terminal=FieldOf(match,"status");
            foreach(var item in ItemsOf(match,"items"))Capture(item);
            if(terminal!="inProgress"){Complete();return;}
            terminal=null;Bind(turn.Thread);Mark("running");Listen();
        }
    }
}
