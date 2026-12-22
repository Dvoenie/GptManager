using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public partial class Manager {
    // All Git arguments are fixed switches, generated names, absolute paths or full object IDs.
    class TeamProcess {
        public int Code;
        public string Output;
        static string Read(StreamReader reader){
            var buffer=new char[4096];
            var output=new StringBuilder();
            int n;
            while((n=reader.Read(buffer,0,buffer.Length))>0)
                if(output.Length<256000)output.Append(buffer,0,n);
            return output.Length>=256000?output+"\n…":output.ToString().TrimEnd('\r','\n');
        }
        public static TeamProcess Run(ProcessStartInfo info,int timeout,CancellationToken cancel=default(CancellationToken)){
            info.UseShellExecute=false;
            info.CreateNoWindow=true;
            info.RedirectStandardInput=info.RedirectStandardOutput=info.RedirectStandardError=true;
            info.StandardOutputEncoding=info.StandardErrorEncoding=Encoding.UTF8;
            foreach(string k in info.EnvironmentVariables.Keys.Cast<string>().ToArray())
                if(k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)||k=="CODEX_HOME"||k=="CODEX_ELECTRON_USER_DATA_PATH")
                    info.EnvironmentVariables.Remove(k);
            info.EnvironmentVariables["GIT_TERMINAL_PROMPT"]="0";
            info.EnvironmentVariables["GIT_OPTIONAL_LOCKS"]="0";
            cancel.ThrowIfCancellationRequested();
            using(var p=Process.Start(info))
            using(cancel.Register(()=>{try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}})){
                p.StandardInput.Close();
                var stdout=Task.Run(()=>Read(p.StandardOutput));
                var stderr=Task.Run(()=>Read(p.StandardError));
                if(!p.WaitForExit(timeout)){
                    try{p.Kill();}catch(InvalidOperationException){}
                    throw new TimeoutException(Lang.Get("Время ожидания истекло"));
                }
                if(cancel.IsCancellationRequested)throw new OperationCanceledException(Lang.Get("Проверки остановлены. Проверьте дочерние процессы."));
                if(!Task.WaitAll(new Task[]{stdout,stderr},5000))throw new IOException();
                return new TeamProcess{Code=p.ExitCode,Output=stdout.Result};
            }
        }
        public static TeamProcess Git(string folder,params string[] args){
            var exe=(Environment.GetEnvironmentVariable("PATH")??"").Split(';')
                .Where(x=>Regex.IsMatch(x,@"^[A-Za-z]:[\\/]"))
                .Select(x=>Path.Combine(x,"git.exe")).FirstOrDefault(File.Exists);
            if(exe==null||!Directory.Exists(folder)||args.Any(x=>x.Contains("\"")||x.EndsWith("\\")))
                throw new IOException(Lang.Get("Проверьте Git и папку проекта."));
            var command="-c core.quotepath=false -c core.hooksPath=NUL -c core.fsmonitor=false -c commit.gpgSign=false -c rerere.enabled=false "+
                String.Join(" ",args.Select(x=>"\""+x+"\""));
            return Run(new ProcessStartInfo(exe,command){WorkingDirectory=folder},90000);
        }
        public static string Require(string folder,params string[] args){
            var result=Git(folder,args);
            if(result.Code!=0)throw new IOException(Lang.Get("Git не завершил операцию. Проверьте папку, ветку и состояние рабочей копии."));
            return result.Output;
        }
        public static string Head(string path){
            string head=Require(path,"rev-parse","--verify","HEAD");
            if(!Regex.IsMatch(head,@"\A[0-9a-f]{40}(?:[0-9a-f]{24})?\z"))throw new InvalidDataException();
            return head;
        }
        public static string Status(string path){
            return Require(path,"status","--porcelain","--untracked-files=all");
        }
        public static string Branch(string path){
            return Require(path,"branch","--show-current");
        }
        public static void CheckRoot(string path){
            if(!String.Equals(new DirectoryInfo(Require(path,"rev-parse","--show-toplevel")).FullName.TrimEnd('\\'),
                new DirectoryInfo(path).FullName.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                throw new IOException(Lang.Get("Выберите корневую папку Git."));
        }
        public static void Clean(string path,string branch,string head){
            CheckRoot(path);
            if(Branch(path)!=branch||Head(path)!=head||Status(path)!=""||Git(path,"rev-parse","--verify","MERGE_HEAD").Code==0)
                throw new IOException(Lang.Get("Сверьте HEAD и ветку. Завершите слияние и сохраните изменения в коммите."));
        }
        public static void Tree(string project,string path,string branch,string from){
            CheckRoot(project);
            if(!Directory.Exists(path)){
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if(branch=="")Require(project,"worktree","add","--detach",path,from);
                else Require(project,"worktree","add","-b",branch,path,from);
            }
            CheckRoot(path);
            if(!String.Equals(Require(path,"rev-parse","--path-format=absolute","--git-common-dir"),
                Require(project,"rev-parse","--path-format=absolute","--git-common-dir"),StringComparison.OrdinalIgnoreCase)||
                Branch(path)!=branch||Git(path,"merge-base","--is-ancestor",from,"HEAD").Code!=0)
                throw new IOException(Lang.Get("Проверьте Git и папку проекта."));
            if(branch=="")Clean(path,"",from);
        }
        public static int TestCommand(string folder,string command,string tag,int port,CancellationToken cancel){
            var exe=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var script="$ErrorActionPreference='Stop'\n$global:LASTEXITCODE=0\n"+command+
                "\nif(!$?){exit 1}\nexit $LASTEXITCODE";
            var info=new ProcessStartInfo(exe,"-NoProfile -NonInteractive -EncodedCommand "+
                Convert.ToBase64String(Encoding.Unicode.GetBytes(script))){WorkingDirectory=folder};
            info.EnvironmentVariables["TEAM_PORT"]=port.ToString();
            info.EnvironmentVariables["TEAM_DB"]=tag;
            info.EnvironmentVariables["TEAM_BUILD"]=Path.Combine(folder,".team-build");
            return Run(info,600000,cancel).Code;
        }
    }
}
