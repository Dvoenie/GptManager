using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

public partial class Manager {
    sealed class TeamFixture {
        public TeamTurn attempt;
        public string mode="complete";
        public List<string> methods=new List<string>(),states=new List<string>();
        public List<Map> responses=new List<Map>();
        public readonly CancellationTokenSource cancel=new CancellationTokenSource();
        readonly Queue<Map> replies=new Queue<Map>();
        public readonly TeamServer server;
        public int approvals;
        public TeamFixture(TeamTurn t){
            attempt=t;
            server=new TeamServer(t,root,Send,(ms,tick)=>{
                if(replies.Count==0)throw new EndOfStreamException();
                return replies.Dequeue();
            },()=>{
                states.Add(t.State);
                if(mode=="stop"&&t.State=="running")cancel.Cancel();
            },(m,d)=>{approvals++;return m!="item/fileChange/requestApproval";},cancel.Token);
        }
        void Add(object data){replies.Enqueue(DecodeTeam(EncodeTeam(data)));}
        object Answer(){
            return new{type="agentMessage",phase="final_answer",text=EncodeTeam(new{report="Проверка | ? | OK",checks="passed",verdict=attempt.Role=="review"?"approve":"ready"})};
        }
        void Send(object message){
            var obj=DecodeTeam(EncodeTeam(message));
            string method=FieldOf(obj,"method");
            if(method==null){responses.Add(obj);return;}
            methods.Add(method);
            var id=obj["id"];
            switch(method){
                case "account/read":Add(new{id=id,result=new{account=new{type="chatgpt",email="alpha",planType="plus"}}});break;
                case "account/rateLimits/read":Add(new{id=id,result=new{rateLimits=new{primary=new{usedPercent=mode=="empty"?100:35}}}});break;
                case "thread/start":
                case "thread/resume":
                    Add(new{id=id,result=new{cwd=root,thread=new{id="thread"},approvalPolicy="on-request",approvalsReviewer="user",
                        sandbox=new{type=attempt.ReadOnly?"readOnly":"workspaceWrite"}}});
                    if(method=="thread/resume")End("completed");
                    break;
                case "turn/start":
                    Check(states.Last()=="sending"&&attempt.Thread=="thread");
                    var args=ObjectOf(obj,"params");
                    Check(FieldOf(args,"clientUserMessageId")==attempt.Attempt&&FieldOf(ObjectOf(args,"sandboxPolicy"),"type")==
                        (attempt.ReadOnly?"readOnly":"workspaceWrite"));
                    if(mode=="lost")break;
                    Add(new{id=771,result=new{turn=new{id="unrelated"}}});
                    if(mode=="early")End("completed");
                    Add(new{id=id,result=new{turn=new{id="turn"}}});
                    if(mode=="early")break;
                    if(mode=="stop")break;
                    if(mode=="limit")Add(new{method="account/rateLimits/updated",@params=new{rateLimits=new{primary=new{usedPercent=100}}}});
                    Add(new{method="turn/completed",@params=new{threadId="other",turn=new{id="turn",status="failed"}}});
                    Add(new{method="turn/completed",@params=new{threadId="thread",turn=new{id="old",status="failed"}}});
                    foreach(string name in new[]{"commandExecution","fileChange","permissions","other"})
                        Add(new{id=name,method="item/"+name+"/requestApproval",@params=new{threadId="thread",turnId="turn",
                            itemId="item",command="echo 1",grantRoot=root,permissions=new{network=new{enabled=true}}}});
                    Add(new{id=11,method="item/commandExecution/requestApproval",@params=new{threadId="thread",turnId="wrong",itemId="item",command="echo"}});
                    End(mode=="failed"?"failed":"completed");break;
                case "turn/interrupt":
                    Check(FieldOf(ObjectOf(obj,"params"),"turnId")=="turn");
                    Add(new{id=id,result=new{}});End("interrupted");break;
                case "thread/read":Add(new{id=id,result=new{thread=new{id="thread",cwd=root}}});break;
                case "thread/turns/list":
                    Add(new{id=id,result=new{data=new[]{new{id="turn",status=mode=="resume"?"inProgress":"completed",
                        items=new object[]{new{type="userMessage",clientId=mode=="mismatch"?"other":attempt.Attempt},Answer()}}}}});break;
                default:throw new Exception("Unexpected RPC");
            }
        }
        void End(string state){
            Add(new{method="item/completed",@params=new{threadId="thread",turnId="turn",item=Answer()}});
            Add(new{method="turn/completed",@params=new{threadId="thread",turn=new{id="turn",status=state}}});
        }
    }
    void TestTeamServer(){
        var turn=new TeamTurn{AccountStamp=TeamIdentity("Alpha","Plus"),Owner="a",Role="author"};
        var fixture=new TeamFixture(turn);
        fixture.server.VerifyAccount(false);
        fixture.server.Start("test");
        Check(turn.State=="result"&&turn.Turn=="turn"&&turn.Result.Contains("Проверка")&&fixture.approvals==3);
        Check(fixture.states.SequenceEqual(new[]{"sending","running","result"}));
        var responses=fixture.responses;
        Check(responses.Count==5&&FieldOf(responses[0],"id")=="commandExecution"&&
            FieldOf(ObjectOf(responses[0],"result"),"decision")=="accept"&&FieldOf(ObjectOf(responses[1],"result"),"decision")=="decline"&&
            FieldOf(ObjectOf(responses[2],"result"),"scope")=="turn"&&ObjectOf(responses[3],"error")!=null&&
            FieldOf(ObjectOf(responses[4],"result"),"decision")=="decline");
        var limited=new TeamFixture(turn){mode="empty"};
        ExpectTeamFailure(()=>limited.server.VerifyAccount(false));
        bool rejected=false;
        try{new TeamFixture(new TeamTurn()).server.VerifyAccount(false);}catch(UnauthorizedAccessException){rejected=true;}
        Check(rejected);
        foreach(var mode in new[]{"stop","failed","complete","early","limit"}){
            var t=new TeamTurn{ReadOnly=true,Role="review"};
            var test=new TeamFixture(t){mode=mode};
            test.server.Start("review");
            Check(test.approvals==0&&t.State==(mode=="stop"?"interrupted":mode=="failed"?"failed":"result"));
            if(mode=="stop")Check(test.methods.Contains("turn/interrupt"));
            if(mode=="limit")Check(t.LimitReached);
        }
        var plan=new TeamTurn{Job=0,Owner="a",Role="plan",ReadOnly=true};
        var r=new TeamRun{Folder=root,Members=new List<string>{"a","b"}};
        var p=new Project{Folder=root,Id=ProjectId(root)};
        var lost=new TeamFixture(plan){mode="lost"};
        try{lost.server.Start("plan");throw new Exception("missing disconnect");}catch(EndOfStreamException){}
        Check(PendingTurn(plan)&&plan.Thread=="thread"&&plan.Turn==null);
        r.Turns.Add(plan);SaveTeam(p,r);
        var recovered=ReadTeam(p).Turns.Single();
        try{new TeamFixture(recovered){mode="mismatch"}.server.Recover();throw new Exception("wrong attempt");}catch(InvalidDataException){}
        var replay=new TeamFixture(recovered){mode="resume"};
        replay.server.Recover();
        Check(recovered.State=="result"&&!replay.methods.Contains("turn/start")&&replay.methods.Contains("thread/resume"));
        ApplyTurnResult(r,recovered);Check(r.Ideas["a"].Contains("Проверка"));
        recovered.Turn="turn";recovered.State="unknown";
        new TeamFixture(recovered).server.Recover();Check(recovered.State=="result");
        r.Closed=true;SaveTeam(p,r);
        if(Environment.GetCommandLineArgs().Contains("--probe"))ProbeTeamServer();
        if(Environment.GetCommandLineArgs().Contains("--team-memory-probe"))ProbeTeamMemory();
    }
    static void ProbeTeamServer(){
        var dir=Directory.CreateDirectory(Path.Combine(root,"Team probe")).FullName;
        var cli=Cli();
        CheckTeamSchema(cli);
        var info=TeamStartInfo(cli,dir);
        Check(info.EnvironmentVariables["CODEX_HOME"]==Path.Combine(dir,"codex"));
        using(var pipe=new TeamPipe(info)){
            var turn=new TeamTurn{ReadOnly=true};
            var server=new TeamServer(turn,dir,pipe.Send,pipe.Receive,delegate{},(m,d)=>false,CancellationToken.None);
            server.Initialize();
            Check(ObjectOf(server.Call("account/read",new{refreshToken=false}),"account")==null);
            server.Bind(null);
            turn.ReadOnly=false;
            try{server.Bind(null);}
            catch(InvalidDataException){Check(turn.State=="sandbox");}
        }
        // An unconfigured Windows home can demote workspace-write to read-only.
        // Exercise the configured path only in this throwaway home. Never alter user profiles.
        info=TeamStartInfo(cli,dir);
        info.Arguments+=" -c windows.sandbox=mxc";
        using(var pipe=new TeamPipe(info)){
            var server=new TeamServer(new TeamTurn(),dir,pipe.Send,pipe.Receive,delegate{},(m,d)=>false,CancellationToken.None);
            server.Initialize();
            server.Bind(null);
        }
    }
    static void ProbeTeamMemory(){
        var dir=Directory.CreateDirectory(Path.Combine(root,"Заметки команды")).FullName;
        var p=new Project{Folder=dir,Id=ProjectId(dir)};
        var run=new TeamRun{Folder=dir};
        var exe=Path.Combine(Directory.GetCurrentDirectory(),".bm-runtime","Scripts","bm.exe");
        SetMemory(p,true);
        string before=File.ReadAllText(MemoryFile(p));
        using(var memory=new TeamMemory(exe,p,run,new TeamJob{Id=1})){
            var current=memory.Read();
            var stamp=FieldOf(current,"checksum");
            if(!memory.Write("# Team\n\nПроверка",stamp))throw new Exception("MCP initial write rejected");
            if(memory.Write("old",stamp))throw new Exception("MCP accepted stale revision");
            if(!FieldOf(memory.Read(),"content").Contains("Проверка"))throw new Exception("MCP round trip failed");
        }
        if(File.ReadAllText(MemoryFile(p))!=before)throw new Exception("MCP project checkpoint changed");
    }
}
