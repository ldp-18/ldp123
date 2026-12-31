using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace LdpPublic
{
    internal sealed class Metrics
    {
        public int offered, used, solved;
    }
    internal sealed class Change
    {
        public string date, action;
        public Map previous;
    }
    internal sealed class Book
    {
        public int version = 2;
        public bool paused;
        public List<string> excluded = new List<string>();
        public bool Enabled(string project) { return !paused && !excluded.Contains(project); }
        public List<Change> history = new List<Change>();
        public Dictionary<string,Metrics> stats = new Dictionary<string,Metrics>();
        public List<Turn> turns = new List<Turn>();
        public string destination = "", repoId = "", lastCheck = "";
        public Dictionary<string,string> confirmed = new Dictionary<string,string>();
        [ScriptIgnore] public List<Card> Items = new List<Card>();
        public Map[] cards
        {
            get { return Items.Select(Store.Pack).ToArray(); }
            set { Items = value.Select(Store.Unpack).ToList(); }
        }
        public Metrics Count(string id)
        {
            Metrics result;
            if (!stats.TryGetValue(id, out result)) stats[id] = result = new Metrics();
            return result;
        }
    }

    internal static partial class Store
    {
        internal static string Key(string value)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }
        internal static string ProjectKey(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path, @"^[A-Za-z]:[\\/]")) return "";
            return Key(Path.GetFullPath(path).TrimEnd('\\','/').ToUpperInvariant());
        }
        internal static bool Yes(Map m, string name)
        {
            object b;
            return m != null && m.TryGetValue(name, out b) && true.Equals(b);
        }
        internal static Map Pack(Card c)
        {
            return new Map {{"id",c.Id},{"title",c.Title},{"when",c.When},{"method",c.Method},
                {"limit",c.Limit},{"tags",c.Tags},{"checked",true},{"evidence",c.Evidence},
                {"project",c.Project},{"revision",c.Revision},{"removed",c.Removed},{"share",c.Share}};
        }
        internal static Card Unpack(Map row)
        {
            Card c = Decode(row);
            c.Project = Json.Get(row, "project");
            c.Revision = Json.Get(row, "revision");
            if (!Regex.IsMatch(c.Id, @"^local-[0-9a-f]{32}\z") ||
                !(c.Project == "" || Regex.IsMatch(c.Project, @"^[0-9a-f]{64}\z")) ||
                !(c.Revision == "" || Regex.IsMatch(c.Revision, @"^[0-9a-f]{32}\z")))
                throw new InvalidDataException("本机记录格式异常。");
            c.Local = true;
            c.Removed = Yes(row,"removed");
            c.Share = c.Project == "" && Yes(row,"share");
            return c;
        }
        internal static Book Database()
        {
            if (!File.Exists(LocalFile)) return new Book();
            if (new FileInfo(LocalFile).Length > 16777216) throw new InvalidDataException("本机库过大。");
            string raw = File.ReadAllText(LocalFile, Json.Utf8);
            var db = Json.Load<Book>(raw);
            if (db == null || (db.version != 1 && db.version != 2) || db.Items == null ||
                !Regex.IsMatch(raw, @"""cards""\s*:\s*\[") || db.Items.Count != db.Items.Select(x=>x.Id).Distinct().Count())
                throw new InvalidDataException("本机库格式异常，已停止写入。");
            return db;
        }
        internal static void Pause(string project, bool disabled)
        {
            using(Lock())
            {
                var db=Database();
                if (project=="") db.paused=disabled;
                else
                {
                    db.excluded.Remove(project);
                    if (disabled) db.excluded.Add(project);
                }
                db.turns.RemoveAll(t=>!db.Enabled(t.project));
                Commit(db);
            }
        }
        internal static void Migrate()
        {
            if(!File.Exists(LocalFile)) return;
            using(Lock())
            {
                var db=Database();
                if(db.version==1) Commit(db);
            }
        }
        internal static void Commit(Book db)
        {
            if (db.version == 1)
            {
                string file = Path.Combine(Home, "before-v2.json");
                if (!File.Exists(file)) File.Copy(LocalFile, file);
                db.version = 2;
            }
            if (db.Items.Count > 4000) throw new InvalidDataException("本机库已达 4000 条，请先整理。");
            string text = Json.Serialize(db);
            if (Json.Utf8.GetByteCount(text) > 16777216)
                throw new InvalidDataException("本机库已达 16 MiB，原文件未改动。");
            Json.Atomic(LocalFile, text);
        }
        static string GuidText() { return Guid.NewGuid().ToString("N"); }
        internal static void Before(Book db, Card item, string action)
        {
            db.history.Insert(0, new Change { action = action, date = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                previous = Pack(item) });
            if (db.history.Count > 300) db.history.RemoveRange(300, db.history.Count-300);
        }
        static bool Same(string x, string y)
        {
            return String.Equals(x.Trim(), y.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        static string Put(Book db, Card c)
        {
            Validate(c);
            var others = db.Items.Where(x => x.Project == c.Project && !x.Removed);
            var old = others.FirstOrDefault(x=>x.When==c.When && x.Method==c.Method);
            if (old != null)
            {
                if (old.Limit != c.Limit) throw new InvalidDataException("限制不同，请人工核对。");
                var tags = old.Tags.Concat(c.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                string evidence = old.Evidence;
                if (!evidence.Split(new[]{" ｜ "},StringSplitOptions.None).Contains(c.Evidence))
                    evidence += " ｜ " + c.Evidence;
                if (tags.Length > 8 || evidence.Length > 500) throw new InvalidDataException("合并后超限，请人工核对。");
                if (evidence == old.Evidence && tags.Length == old.Tags.Length) return "已有相同经验，未重复保存。";
                Before(db, old, "补充验证");
                old.Tags = tags;
                old.Evidence = evidence;
                old.Revision = GuidText();
                old.Share = old.Share && c.Share;
                return "已补充验证和标签，保留原编号。";
            }
            if (others.Any(x=>Same(x.Title,c.Title))) throw new InvalidDataException("同名不同方法，请先人工核对。");
            c.Id = "local-" + GuidText();
            c.Revision = GuidText();
            c.Local = true;
            db.Items.Insert(0,c);
            return c.Project == "" ? "已保存到本机。" : "已保存到当前项目。";
        }
        internal static string Add(Card c)
        {
            using (Lock())
            {
                Book db = Database();
                string result = Put(db,c);
                if (!result.Contains("重复")) Commit(db);
                return result;
            }
        }
        static Card Current(Book db, Card snapshot)
        {
            var item = db.Items.SingleOrDefault(x=>x.Id==snapshot.Id);
            if (item == null || item.Revision != snapshot.Revision || item.Project != snapshot.Project)
                throw new InvalidDataException("记录已变化，请刷新后重试。");
            return item;
        }
        public static void Replace(Card expected, Card next, string reason)
        {
            Validate(next);
            using (Lock())
            {
                var db = Database();
                var old = Current(db,expected);
                if (!next.Removed && db.Items.Any(x=>x.Id!=old.Id && !x.Removed && x.Project==old.Project &&
                    (Same(x.Title,next.Title) || (x.When==next.When && x.Method==next.Method))))
                    throw new InvalidDataException("已有同名或同方法记录，未覆盖。");
                Before(db,old,reason);
                next.Local=true;
                next.Project=old.Project;
                next.Id=old.Id;
                next.Share=false;
                next.Revision=GuidText();
                db.Items[db.Items.IndexOf(old)]=next;
                Commit(db);
            }
        }
        internal static void Toggle(Card c)
        {
            var next = Unpack(Pack(c));
            next.Removed = !c.Removed;
            Replace(c, next, c.Removed ? "恢复" : "移入回收站");
        }
        public static string Export(string id)
        {
            var c = Database().Items.SingleOrDefault(x => x.Id==id && !x.Removed && x.Project=="");
            if (c == null) throw new InvalidDataException("仅可导出本机通用经验。");
            Validate(c);
            return Json.Dump(c.Data("pub-" + GuidText().Substring(0,12)));
        }
    }
}
