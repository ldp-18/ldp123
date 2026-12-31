using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace LdpPublic
{
    // Only the user's installed CLI handles authentication. No tokens in local data or arguments.
    internal interface Remote
    {
        Map Call(string route, object put = null);
    }
    internal sealed class Github : Remote
    {
        public Map Call(string route, object put = null)
        {
            string cli=Setup.Tool("gh.exe");
            if (cli==null) throw new IOException("未找到 GitHub CLI，请安装 gh 并自行完成登录。");
            var info=new ProcessStartInfo(cli,"api --hostname github.com "+route+(put==null ? "" : " --method PUT --input -")) {
                UseShellExecute=false, WorkingDirectory=Store.Root, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
                StandardOutputEncoding=Json.Utf8
            };
            info.EnvironmentVariables["GH_PROMPT_DISABLED"]="1";
            info.EnvironmentVariables["GH_NO_UPDATE_NOTIFIER"]="1";
            using(var p=Process.Start(info))
            {
                var output=p.StandardOutput.ReadToEndAsync();
                var errors=p.StandardError.ReadToEndAsync();
                if (put!=null)
                {
                    byte[] body=Json.Utf8.GetBytes(Json.Dump(put));
                    p.StandardInput.BaseStream.Write(body,0,body.Length);
                }
                p.StandardInput.Close();
                p.WaitForExit();
                string response=output.Result;
                errors.Wait();
                if(p.ExitCode!=0)
                {
                    if(put==null && route.EndsWith(PrivateSync.FileName,StringComparison.Ordinal)
                        && response.Length<2000 && response.TrimStart().StartsWith("{") &&
                        Convert.ToString(Json.Read(response)["status"])=="404") return null;
                    throw new IOException("GitHub 请求未完成，请检查网络、登录、权限与仓库状态。");
                }
                return put==null ? Json.Read(response) : new Map();
            }
        }
    }

    internal static class PrivateSync
    {
        internal const string FileName="ldp-public-v2.json";
        const string Format="ldp-public/general-v2";
        static string Endpoint(string repo) { return "repos/"+repo+"/contents/"+FileName; }
        static string Verify(Remote client, string repo)
        {
            if(!Regex.IsMatch(repo,@"^[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_][a-zA-Z0-9._-]{0,99}\z"))
                throw new InvalidDataException("请输入 账号名/仓库名。");
            var user=client.Call("user");
            var data=client.Call("repos/"+repo);
            if (!Store.Yes(data,"private") || Json.Get(data,"visibility")!="private" ||
                !String.Equals(Json.Get(data,"full_name"),repo,StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(repo.Split('/')[0],Json.Get(user,"login"),StringComparison.OrdinalIgnoreCase) ||
                !Store.Yes(data["permissions"] as Map,"push") || Json.Get(data["owner"] as Map,"type")!="User")
                throw new InvalidDataException("仅支持当前账号拥有、可写的私有仓库。");
            string id=Convert.ToString(data["id"]);
            if (!Regex.IsMatch(id,@"^[1-9]\d*\z")) throw new InvalidDataException("无法确认仓库编号。");
            return id;
        }
        internal static void Configure(Remote client, string repo)
        {
            repo=repo.Trim();
            string id=repo=="" ? "" : Verify(client,repo);
            using(Store.Lock())
            {
                var db=Store.Database();
                if (db.repoId!=id)
                {
                    foreach(var c in db.Items) c.Share=false;
                    db.confirmed.Clear();
                }
                db.destination=repo;
                db.repoId=id;
                db.lastCheck="";
                Store.Commit(db);
            }
        }
        internal static void Select(Card c)
        {
            using(Store.Lock())
            {
                var db=Store.Database();
                var selected=db.Items.SingleOrDefault(x=>x.Id==c.Id && x.Revision==c.Revision && !x.Removed && x.Project=="");
                if(selected==null || db.destination=="") throw new InvalidDataException("请先启用私有同步，并选中有效的本机通用记录。");
                selected.Share=!selected.Share;
                if (selected.Share && selected.Revision=="") selected.Revision=Guid.NewGuid().ToString("N");
                Store.Commit(db);
            }
        }
        static string Download(Remote client, string repo, out string sha)
        {
            var file=client.Call(Endpoint(repo));
            sha="";
            if(file==null) return "";
            sha=Json.Get(file,"sha");
            if (Json.Get(file,"type")!="file" || Json.Get(file,"encoding")!="base64" ||
                !Regex.IsMatch(sha,@"^[a-f0-9]{40,64}\z"))
                throw new InvalidDataException("远端文件过大或类型不符，已停止。");
            var text=Json.Utf8.GetString(Convert.FromBase64String(Json.Get(file,"content")));
            if(text.Length==0) throw new InvalidDataException("远端文件为空，未覆盖。");
            return text;
        }
        static Dictionary<string,Card> RemoteCards(string text)
        {
            var list=new Dictionary<string,Card>();
            if (text=="") return list;
            var root=Json.Read(text);
            if(Json.Get(root,"format")!=Format) throw new InvalidDataException("远端同名文件并非本程序生成。");
            foreach(object obj in Json.Items(root,"cards"))
            {
                var item=Store.Unpack(obj as Map);
                if(item.Project!="" || item.Removed || !item.Share || item.Revision=="")
                    throw new InvalidDataException("远端通用卡片无效，未导入。");
                list.Add(item.Id,item);
            }
            return list;
        }
        static string Identity(Card c) { return Store.Key(Json.Dump(Store.Pack(c))); }
        internal static int Pending(Book db)
        {
            return db.Items.Count(c=>c.Share && !c.Removed &&
                (!db.confirmed.ContainsKey(c.Id) || db.confirmed[c.Id]!=Identity(c)));
        }
        // Optimistic merge. Never erase another device's changes or resurrect local removals.
        internal static string Exchange(Remote client)
        {
            var db=Store.Database();
            var repo=db.destination;
            if (repo=="") return "私有同步已关闭。";
            if(Verify(client,repo)!=db.repoId) throw new InvalidDataException("仓库已改变，已暂停同步。");
            string sha;
            var cloud=RemoteCards(Download(client,repo,out sha));
            var before=db.Items.ToDictionary(c=>c.Id);
            int sent=0, received=0, conflicts=0;
            foreach (var c in db.Items.Where(x=>x.Share && !x.Removed && x.Project==""))
            {
                string baseline;
                Card remote;
                bool known=db.confirmed.TryGetValue(c.Id,out baseline);
                if (cloud.TryGetValue(c.Id,out remote))
                {
                    if(Identity(remote)==Identity(c) || baseline==Identity(c)) continue;
                    if(!known || baseline!=Identity(remote)) { conflicts++; continue; }
                }
                else if(known) { conflicts++; continue; }
                cloud[c.Id]=c;
                sent++;
            }
            if(sent>0)
            {
                string payload=Json.Dump(new {format=Format,cards=cloud.Values.Select(Store.Pack).ToArray()});
                if(Json.Utf8.GetByteCount(payload)>950000) throw new IOException("远端库超过 950 KB，已暂停上传。");
                var put=new Map{{"message","Update private experience library"},
                    {"content",Convert.ToBase64String(Json.Utf8.GetBytes(payload))}};
                if(sha!="") put["sha"]=sha;
                var now=Store.Database();
                if(now.repoId!=db.repoId || Verify(client,repo)!=db.repoId)
                    throw new IOException("私有目标已变化，请重试。");
                foreach(var c in db.Items.Where(x=>x.Share && !x.Removed))
                    if(!now.Items.Any(x=>x.Id==c.Id && Identity(x)==Identity(c))) throw new IOException("记录已变更，暂停本轮上传。");
                client.Call(Endpoint(repo),put);
                if(Download(client,repo,out sha)!=payload) throw new IOException("远端回读不一致，未确认同步。");
            }
            using(Store.Lock())
            {
                var current=Store.Database();
                if(current.repoId!=db.repoId) throw new IOException("目标已变化，未合并。");
                foreach (var pair in cloud)
                {
                    Card remote=pair.Value;
                    string id=pair.Key;
                    var local=current.Items.FirstOrDefault(x=>x.Id==id);
                    if(local!=null && (!local.Share || local.Removed || local.Project!="")) continue;
                    if(local!=null && Identity(local)==Identity(remote)) { current.confirmed[id]=Identity(remote); continue; }
                    if(local!=null && (!current.confirmed.ContainsKey(id) || current.confirmed[id]!=Identity(local))) continue;
                    if(local==null && before.ContainsKey(id)) continue;
                    if(current.Items.Any(x=>x.Project=="" && x.Id!=id &&
                       (String.Equals(x.Title,remote.Title,StringComparison.OrdinalIgnoreCase) ||
                       (x.When==remote.When && x.Method==remote.Method)))) { conflicts++; continue; }
                    if(local!=null)
                    {
                        Store.Before(current,local,"私有同步");
                        current.Items.Remove(local);
                    }
                    current.Items.Add(remote);
                    current.confirmed[id]=Identity(remote);
                    received++;
                }
                current.lastCheck=DateTime.Now.ToString("MM-dd HH:mm")+"  上传 "+sent+"  下载 "+received+"  冲突 "+conflicts;
                Store.Commit(current);
                return current.lastCheck;
            }
        }
        internal static string Run()
        {
            if(Store.Testing) throw new IOException("隔离测试不连接私人仓库。");
            try
            {
                using(new FileStream(Path.Combine(Store.Home,"sync.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                    return Exchange(new Github());
            }
            catch(Exception)
            {
                using(Store.Lock())
                {
                    var db=Store.Database();
                    db.lastCheck=DateTime.Now.ToString("MM-dd HH:mm")+"  未确认，稍后重试";
                    Store.Commit(db);
                }
                throw;
            }
        }
        internal static void Schedule()
        {
            try
            {
                if(Store.Testing || Store.Database().destination=="") return;
                Process.Start(new ProcessStartInfo(Path.Combine(Store.Root,"LdpPublic.exe"),"sync-worker") {
                    WorkingDirectory=Store.Root, UseShellExecute=false, CreateNoWindow=true
                }).Dispose();
            }
            catch(Exception) { /* Local commits remain valid while offline. */ }
        }
    }
}
