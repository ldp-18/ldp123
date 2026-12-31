using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace LdpPublic
{
    sealed class Fake : Remote
    {
        internal bool hidden=true, offline, badRead;
        internal string cloud;
        internal int writes;
        internal string repo="fiction/example";
        public Map Call(string route,object put=null)
        {
            if(offline) throw new IOException("offline");
            if(route=="user") return new Map{{"login","fiction"}};
            if(route=="repos/"+repo) return new Map {{"id",17},{"private",hidden},{"visibility",hidden?"private":"public"},
                {"full_name",repo},{"permissions",new Map{{"push",true}}},{"owner",new Map{{"type","User"}}}};
            if(route!="repos/"+repo+"/contents/"+PrivateSync.FileName) throw new Exception("unexpected route");
            if(put!=null)
            {
                var payload=(Map)put;
                if((cloud!=null)!=payload.ContainsKey("sha")) throw new Exception("version check");
                cloud=Json.Utf8.GetString(Convert.FromBase64String((string)payload["content"]));
                writes++;
                return new Map();
            }
            if(cloud==null) return null;
            string body=badRead && writes==1 ? cloud+" " : cloud;
            return new Map{{"type","file"},{"encoding","base64"},{"sha",new string('a',40)},{"content",Convert.ToBase64String(Json.Utf8.GetBytes(body))}};
        }
    }
    internal static class Verification
    {
        static void Verify(bool ok,string label){if(!ok) throw new Exception(label);}
        static void Reject(Action action)
        {
            try {action();} catch(IOException){return;} catch(InvalidDataException){return;}
            throw new Exception("expected rejection");
        }
        static Card Find(string id){return Store.Database().Items.Single(x=>x.Id==id);}
        public static void Main()
        {
            if(!Store.Testing) throw new Exception("isolated test only");
            var c=Store.Database().Items.Single(x=>x.Title=="通用虚构样例");
            var id=c.Id;
            var corrected=Store.Unpack(Store.Pack(c));
            corrected.Method="更正虚构方法后复测并核对";
            Store.Replace(c,corrected,"测试纠错");
            Reject(()=>Store.Toggle(c));
            var prev=Store.Unpack(Store.Database().history[0].previous);
            Store.Replace(Find(id),prev,"恢复");
            Verify(Find(id).Method==c.Method,"restore");
            Store.Toggle(Find(id));
            Verify(Store.Search("通用虚构样例","bin").Any(x=>x.Id==id),"bin");
            Verify(!Store.Search("通用虚构样例","local").Any(x=>x.Id==id),"bin isolation");
            Store.Toggle(Find(id));
            var project=Store.Database().Items.First(x=>x.Project!="");
            Reject(()=>Store.Export(project.Id));
            var task=new Map{{"prompt","验证样本数据"},{"session_id","fiction"},{"cwd",@"Z:\mock\one"}};
            Store.Begin(task);
            Store.Pause(project.Project,true);
            Verify(Json.Dump(Store.Begin(task))=="{}","exclude");
            Verify(!Store.Database().turns.Any(x=>x.project==project.Project),"revoke turn");
            task["cwd"]=@"Z:\mock\other";
            Verify(Json.Dump(Store.Begin(task)).Contains("task_id"),"other project allowed");
            Store.Pause("",true);
            Verify(Json.Dump(Store.Begin(task))=="{}","pause all");
            Store.Pause("",false);
            Store.Pause(project.Project,false);
            Verify(Json.Dump(Store.Begin(task)).Contains("task_id"),"resume");
            var client=new Fake {hidden=false};
            Reject(()=>PrivateSync.Configure(client,client.repo));
            Verify(client.writes==0,"no public writes");
            client.hidden=true;
            PrivateSync.Configure(client,client.repo);
            Reject(()=>PrivateSync.Select(project));
            PrivateSync.Select(Find(id));
            client.offline=true;
            Reject(()=>PrivateSync.Exchange(client));
            Verify(PrivateSync.Pending(Store.Database())==1,"queued");
            client.offline=false;
            client.badRead=true;
            Reject(()=>PrivateSync.Exchange(client));
            Verify(PrivateSync.Pending(Store.Database())==1,"readback");
            client.badRead=false;
            PrivateSync.Exchange(client);
            Verify(PrivateSync.Pending(Store.Database())==0 && client.writes==1,"idempotent retry");
            Verify(!client.cloud.Contains(project.Title) && !client.cloud.Contains("旧版合成数据") &&
                !client.cloud.Contains("turns") && !client.cloud.Contains("stats"),"boundary");
            var other=Store.Unpack(Store.Pack(Find(id)));
            other.Id="local-"+Guid.NewGuid().ToString("N");
            other.Title="其他终端通用样本";
            other.Method="从其他终端复测虚构方法";
            var remote=Store.Unpack(Store.Pack(Find(id)));
            remote.Method="虚构的新版本记录";
            remote.Revision=Guid.NewGuid().ToString("N");
            client.cloud=Json.Dump(new {format="ldp-public/general-v2",cards=new[]{Store.Pack(remote),Store.Pack(other)}});
            PrivateSync.Exchange(client);
            Verify(Find(other.Id).Method==other.Method && Find(id).Method==remote.Method,"private pull");
            var local=Store.Unpack(Store.Pack(Find(id)));
            local.Method="不同终端各自修改记录";
            Store.Replace(Find(id),local,"纠错");
            PrivateSync.Select(Find(id));
            remote.Method="远端同时修改了模拟记录";
            client.cloud=Json.Dump(new {format="ldp-public/general-v2",cards=new[]{Store.Pack(remote),Store.Pack(other)}});
            Verify(PrivateSync.Exchange(client).Contains("冲突 1") && client.writes==1 &&
                Find(id).Method==local.Method,"preserve both");
            client.hidden=false;
            Reject(()=>PrivateSync.Exchange(client));
            Verify(client.writes==1,"visibility changed");
            PrivateSync.Configure(null,"");
            Verify(Store.Database().Items.All(x=>!x.Share),"disabled");
            Console.WriteLine("CHECKED");
        }
    }
}
