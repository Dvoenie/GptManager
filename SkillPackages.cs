using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

public partial class Manager {
    class Skill {
        public string Id {get;set;}
        public string Title {get;set;}
        public string Category {get;set;}
        public string Ru {get;set;}
        public string En {get;set;}
        public string Repo {get;set;}
        public string Commit {get;set;}
        public string Folder {get;set;}
        public string Hash {get;set;}
        public readonly string Icon,Color;
        public Skill(){}
        public Skill(string id,string title,string summary,string icon,string color,string category){
            Id=id;Title=title;Ru=summary;Icon=icon;Color=color;Category=category;
            bool ui=id=="ui-research";
            Repo=ui?"emilkowalski/skills":"openai/skills";
            Commit=ui?"82d613b20ae1ef6e8c1951232d8f8edabf784f95":"49f948faa9258a0c61caceaf225e179651397431";
            Folder=(ui?"skills/":"skills/.curated/")+id;
        }
        public string Author {get{
            string owner=Repo.Split('/')[0];
            return owner=="openai"?"OpenAI":owner=="emilkowalski"?"Emil Kowalski":owner;
        }}
        public bool Online {get{return Hash!=null;}}
        public string Url {get{return "https://github.com/"+Repo+"/tree/"+Commit+"/"+Folder;}}
        public string Archive {get{return "https://codeload.github.com/"+Repo+"/zip/"+Commit;}}
        public string Description {get{
            string text=Online?(Lang.English?En:Ru):Lang.Get(Ru);
            if(Category=="google"&&Id!="gws-shared")text+=" "+Lang.Get("Нужны gws и gws-shared.");
            return text;
        }}
    }
    static readonly Lazy<Skill[]> skillCatalog=new Lazy<Skill[]>(ReadSkills);
    static Skill[] ReadSkills(){
        Skill[] online;
        using(var reader=new StreamReader(typeof(Manager).Assembly.GetManifestResourceStream("skills-online.json")))
            online=new JavaScriptSerializer().Deserialize<Skill[]>(reader.ReadToEnd());
        foreach(var item in online){
            if(!Regex.IsMatch(item.Repo,@"\A[\w-]+/[\w.-]+\z")||!Regex.IsMatch(item.Commit,@"\A[a-f0-9]{40}\z")
                ||!Regex.IsMatch(item.Hash,@"\A[a-f0-9]{64}\z")||!ValidSkillPath(item.Folder)
                ||new[]{item.Ru,item.En,item.Title}.Any(String.IsNullOrWhiteSpace))throw new InvalidDataException();
        }
        var result=online.Concat(catalog).ToArray();
        if(result.Select(x=>x.Id).Distinct().Count()!=result.Length||result.Any(x=>
            !Regex.IsMatch(x.Id,@"\A[a-z0-9]+(-[a-z0-9]+)*\z")||!ValidSkillPath(x.Id)||!skillCategories.ContainsKey(x.Category)))
            throw new InvalidDataException();
        return result;
    }

    // Only the embedded catalog supplies URLs. No profile data or credentials leave the machine.
    static async Task<byte[]> DownloadSkills(Skill item,CancellationToken cancel){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        using(var handler=new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false})
        using(var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(90),MaxResponseContentBufferSize=32*1024*1024}){
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GPT-Manager/Skills");
            using(var response=await client.GetAsync(item.Archive,HttpCompletionOption.ResponseContentRead,cancel).ConfigureAwait(false)){
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }
    }
    static bool ValidSkillPath(string name){
        return name.Split('/').All(part=>part.Length>0&&!part.EndsWith(".")&&!part.EndsWith(" ")
            &&part.IndexOfAny(Path.GetInvalidFileNameChars())<0
            &&!Regex.IsMatch(part,@"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant));
    }
    static string SkillDigest(byte[] bytes){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    }
    // Hash relative paths and file contents in ordinal order, independent of GitHub ZIP timestamps.
    static string SkillTreeDigest(Dictionary<string,byte[]> files){
        var manifest=new StringBuilder();
        foreach(var pair in files.OrderBy(x=>x.Key,StringComparer.Ordinal))
            manifest.Append(pair.Key).Append('\n').Append(SkillDigest(pair.Value)).Append('\n');
        return SkillDigest(Encoding.UTF8.GetBytes(manifest.ToString()));
    }
    static Dictionary<string,byte[]> ReadSkillFiles(Skill item,Stream data,CancellationToken cancel){
        var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        using(var zip=new ZipArchive(data,ZipArchiveMode.Read,true)){
            string top=item.Online?item.Repo.Split('/')[1]+"-"+item.Commit+"/":"";
            string prefix=item.Online?top+item.Folder+"/":item.Id+"/";
            var entries=zip.Entries.Where(x=>x.FullName.StartsWith(prefix,StringComparison.Ordinal)&&!x.FullName.EndsWith("/")).ToList();
            if(item.Online&&!entries.Any(x=>x.FullName.StartsWith(prefix+"LICENSE",StringComparison.OrdinalIgnoreCase))){
                var license=zip.Entries.FirstOrDefault(x=>x.FullName==top+"LICENSE"||x.FullName==top+"LICENSE.md");
                if(license!=null)entries.Add(license);
            }
            if(entries.Count>1024)throw new InvalidDataException();
            long remaining=24*1024*1024;
            foreach(var entry in entries){
                cancel.ThrowIfCancellationRequested();
                string path=entry.FullName.StartsWith(prefix,StringComparison.Ordinal)?entry.FullName.Substring(prefix.Length):entry.Name;
                if(!ValidSkillPath(path)||files.ContainsKey(path)||(entry.ExternalAttributes&0xF0000000)==0xA0000000
                    ||entry.Length<0||entry.Length>remaining)throw new InvalidDataException();
                remaining-=entry.Length;
                byte[] bytes=new byte[(int)entry.Length];
                using(var input=entry.Open()){
                    int count=0;
                    while(count<bytes.Length){
                        int read=input.Read(bytes,count,bytes.Length-count);
                        if(read==0)throw new InvalidDataException();
                        count+=read;
                    }
                    if(input.ReadByte()!=-1)throw new InvalidDataException();
                }
                files.Add(path,bytes);
            }
        }
        if(!files.Keys.Contains("SKILL.md",StringComparer.Ordinal)||files["SKILL.md"].Length==0
            ||(item.Online&&SkillTreeDigest(files)!=item.Hash))throw new InvalidDataException();
        return files;
    }
    static void InstallSkill(Skill item,string folder,byte[] archive=null,CancellationToken cancel=default(CancellationToken)){
        if(!skillCatalog.Value.Contains(item)||item.Online!=(archive!=null))throw new InvalidDataException();
        var target=Path.Combine(folder,item.Id);
        if(Directory.Exists(target)||File.Exists(target))throw new IOException();
        Dictionary<string,byte[]> files;
        using(var data=item.Online?(Stream)new MemoryStream(archive,false):typeof(Manager).Assembly.GetManifestResourceStream("skills.zip"))
            files=ReadSkillFiles(item,data,cancel);
        cancel.ThrowIfCancellationRequested();
        Directory.CreateDirectory(folder);
        if(((File.GetAttributes(folder)|File.GetAttributes(Path.GetDirectoryName(folder)))&FileAttributes.ReparsePoint)!=0)
            throw new IOException();
        // Keep incomplete skills outside Codex's discovery directory.
        var stage=Path.Combine(Path.GetDirectoryName(folder),".install-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try{
            foreach(var pair in files){
                cancel.ThrowIfCancellationRequested();
                string dest=Path.Combine(stage,pair.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                using(var output=File.Open(dest,FileMode.CreateNew,FileAccess.Write))
                    output.Write(pair.Value,0,pair.Value.Length);
            }
            cancel.ThrowIfCancellationRequested();
            Directory.Move(stage,target);
        }finally{
            if(Directory.Exists(stage))Directory.Delete(stage,true);
        }
    }
}
