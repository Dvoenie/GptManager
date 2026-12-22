using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Text;
using Map=System.Collections.Generic.Dictionary<string,object>;

public partial class Manager {
    sealed class TeamMemory:IDisposable {
        readonly TeamPipe pipe;
        readonly string fileName;
        int sequence;
        public TeamMemory(string exe,Project p,TeamRun r,TeamJob j){
            if(!MemoryEnabled(p)||!File.Exists(exe))throw new IOException();
            // Indexing may rewrite front matter in every note in the root. Isolate the project checkpoint.
            string folder=Directory.CreateDirectory(MemoryFolder(p)+".team").FullName;
            if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            fileName="team-"+TeamKey(r)+"-"+j.Id+".md";
            string path=Path.Combine(folder,fileName);
            if(!File.Exists(path)){
                using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false)))
                    writer.WriteLine("# Team "+TeamKey(r)+" / "+j.Id);
            }
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
            var info=new ProcessStartInfo(exe,"mcp --project main"){
                WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            var env=info.EnvironmentVariables;
            env["BASIC_MEMORY_CONFIG_DIR"]=folder+".config";
            env["BASIC_MEMORY_HOME"]=folder;
            env["BASIC_MEMORY_PROJECT_ROOT"]=folder;
            env["BASIC_MEMORY_FORCE_LOCAL"]="true";
            env["BASIC_MEMORY_FORCE_CLOUD"]="false";
            env["HF_HUB_OFFLINE"]=env["PYTHONUTF8"]="1";
            pipe=new TeamPipe(info);
            try{
                Request("initialize",new{protocolVersion="2025-06-18",capabilities=new{},clientInfo=new{name="gpt_manager",version=version}});
                pipe.Send(new{jsonrpc="2.0",method="notifications/initialized"});
            }catch{Dispose();throw;}
        }
        Map Request(string method,object args){
            int id=++sequence;
            pipe.Send(new{jsonrpc="2.0",id=id,method=method,@params=args});
            while(true){
                var reply=pipe.Receive(30000,delegate{});
                if(!Object.Equals(ValueOf(reply,"id"),id))continue;
                var result=ObjectOf(reply,"result");
                if(result==null)throw new IOException();
                return result;
            }
        }
        public Map Read(){
            for(int i=0;i<20;i++){
                var result=Request("tools/call",new{name="bm_read",arguments=new{project="main",identifier=fileName,output_format="json"}});
                if(!Object.Equals(ValueOf(result,"isError"),true)){
                    var data=ObjectOf(result,"structuredContent")??DecodeTeam(FieldOf(ItemsOf(result,"content").FirstOrDefault(),"text"));
                    data=ObjectOf(data,"result")??data;
                    if(!String.IsNullOrEmpty(FieldOf(data,"checksum"))&&FieldOf(data,"content")!=null)return data;
                }
                Thread.Sleep(500);
            }
            throw new IOException(Lang.Get("Не удалось прочитать заметку задачи."));
        }
        public bool Write(string text,string checksum){
            if(String.IsNullOrWhiteSpace(checksum))throw new InvalidDataException();
            var result=Request("tools/call",new{name="bm_write",arguments=new{project="main",identifier=fileName,content=text,expected_checksum=checksum}});
            return !Object.Equals(ValueOf(result,"isError"),true);
        }
        public void Dispose(){pipe.Dispose();}
    }
    partial class TeamBoard {
        void SyncMemory(TeamJob j){
            string proposed=String.Join("\n\n",new[]{"# "+j.Title,j.Commit,j.Report,j.Review});
            Work(()=>{
                using(var memory=new TeamMemory(MemoryExe,project,r,j)){
                    var current=memory.Read();
                    for(int i=0;i<2;i++){
                        string previous=FieldOf(current,"content");
                        var answer=Window.Dispatcher.Invoke(()=>{
                            Details(i==0?Lang.Get("Текущая заметка задачи"):Lang.Get("Заметка изменилась. Сверьте версии."),previous);
                            return Ask("Basic Memory",new[]{Lang.Get("Новая версия заметки задачи")},proposed);
                        });
                        if(answer==null)return;
                        proposed=answer[0];
                        if(memory.Write(proposed,FieldOf(current,"checksum")))return;
                        current=memory.Read();
                    }
                    throw new IOException(Lang.Get("Заметка изменилась. Сверьте версии."));
                }
            });
        }
    }
}
