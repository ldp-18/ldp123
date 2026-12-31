using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace LdpPublic
{
    internal sealed class Card
    {
        public string Id, Title, When, Method, Evidence, Limit;
        public string[] Tags = new string[0];
        public bool Local;

        public object Data(string id)
        {
            return new { id = id, title = Title, when = When, method = Method,
                evidence = Evidence, limit = Limit, tags = Tags, @checked = true };
        }
    }

    internal static class Json
    {
        public static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        static JavaScriptSerializer Codec()
        {
            return new JavaScriptSerializer { MaxJsonLength = 4194304, RecursionLimit = 32 };
        }
        public static string Dump(object o) { return Codec().Serialize(o); }
        public static Map Read(string text)
        {
            var result = Codec().DeserializeObject(text.TrimStart('\uFEFF')) as Map;
            if (result == null) throw new InvalidDataException("需要 JSON 对象。");
            return result;
        }
        public static string Get(Map obj, string key)
        {
            object v;
            return obj != null && obj.TryGetValue(key, out v) && v is string ? (string)v : "";
        }
        public static object[] Items(Map obj, string key)
        {
            object v;
            if (obj.TryGetValue(key, out v) && v is object[]) return (object[])v;
            throw new InvalidDataException("需要数组：" + key);
        }
        public static string ReadFile(string file)
        {
            if (new FileInfo(file).Length > 4194304) throw new InvalidDataException("数据文件超过 4 MiB。");
            return File.ReadAllText(file, Utf8);
        }
        public static void Atomic(string file, string text)
        {
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, Utf8);
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal static class Store
    {
        public static readonly string Sandbox = Environment.GetEnvironmentVariable("LDP_PUBLIC_SANDBOX");
        public static bool Testing { get { return !String.IsNullOrEmpty(Sandbox); } }
        public static string Root
        {
            get { return Path.Combine(Testing ? Path.GetFullPath(Sandbox) :
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LdpPublic"); }
        }
        public static string Home { get { return Path.Combine(Root, "data"); } }
        public static string Bundle { get { return Path.Combine(Root, "public.json"); } }
        static string LocalFile { get { return Path.Combine(Home, "local.json"); } }
        static string Cache { get { return Path.Combine(Home, "public-cache.json"); } }
        const string Feed = "https://api.github.com/repos/ldp-18/ldp123/contents/knowledge/public.json?ref=main";
        const string RawFeed = "https://raw.githubusercontent.com/ldp-18/ldp123/main/knowledge/public.json";
        const int MaxBytes = 4194304;

        // The file handle is released by the OS even after an interrupted write.
        static FileStream Lock()
        {
            Directory.CreateDirectory(Home);
            for (int i = 0; ; i++)
            {
                try { return File.Open(Path.Combine(Home, "write.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { if (i >= 60) throw; Thread.Sleep(40); }
            }
        }

        static string Field(string text, string label, int min, int max)
        {
            var s = (text ?? "").Trim();
            if (s.Length < min || s.Length > max || s.Any(Char.IsControl) || Regex.IsMatch(s, @"[\u2028-\u202e\u2066-\u2069]"))
                throw new InvalidDataException(label + "应为单行文本，长度 " + min + "–" + max + "。");
            return s;
        }
        static readonly Regex Sensitive = new Regex(
            @"(?:[a-z]:[\\/]|\\\\[^\\\s]+\\|(?:^|\s)/(?:home|Users|var|tmp|etc)/|[\w.+-]+@[\w.-]+\.[a-z]{2,}|(?<!\d)1[3-9]\d{9}(?!\d)|\b\d{17}[\dx]\b|https?://|\b(?:password|token|secret|api[-_ ]?key|密码|密钥)\s*[:=：]|(?:gh[pousr]_|github_pat_|sk-)[a-z0-9_-]{8,}|bearer\s+\S{8,}|-----BEGIN .*PRIVATE KEY)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
        static void Validate(Card c)
        {
            c.Title = Field(c.Title, "标题", 2, 70);
            c.When = Field(c.When, "场景", 2, 320);
            c.Method = Field(c.Method, "方法", 4, 1400);
            c.Evidence = Field(c.Evidence, "依据", 2, 500);
            c.Limit = Field(c.Limit, "限制", 2, 320);
            c.Tags = (c.Tags ?? new string[0]).Select(t => Field(t, "标签", 1, 24))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (c.Tags.Length > 8) throw new InvalidDataException("标签最多 8 个。");
            foreach (var s in new []{c.Title, c.When, c.Method, c.Evidence, c.Limit}.Concat(c.Tags))
                if (Sensitive.IsMatch(s)) throw new InvalidDataException("内容可能包含个人信息、地址或凭证，请先脱敏。");
        }

        public static Card Decode(Map obj)
        {
            object confirmed;
            if (obj == null || !obj.TryGetValue("checked", out confirmed) || !true.Equals(confirmed))
                throw new InvalidDataException("仅收录已验证的方法，请提供真实验证依据。");
            var c = new Card { Id = Json.Get(obj, "id"), Title = Json.Get(obj, "title"),
                When = Json.Get(obj, "when"), Method = Json.Get(obj, "method"),
                Evidence = Json.Get(obj, "evidence"), Limit = Json.Get(obj, "limit"),
                Tags = Json.Items(obj, "tags").Select(t => t as string).ToArray() };
            Validate(c);
            return c;
        }
        internal static List<Card> Parse(string text, bool local, out int revision)
        {
            var doc = Json.Read(text);
            object version;
            if (!doc.TryGetValue("version", out version) || !(version is int) || (int)version < 1)
                throw new InvalidDataException("版本号无效。");
            revision = (int)version;
            var rows = Json.Items(doc, "cards");
            if ((!local && rows.Length == 0) || rows.Length > 4000)
                throw new InvalidDataException("卡片数量不在允许范围。");
            var result = new List<Card>();
            var ids = new HashSet<string>();
            var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in rows)
            {
                var c = Decode(item as Map);
                if (!Regex.IsMatch(c.Id, local ? @"^local-[0-9a-f]{32}\z" : @"^pub-[a-z0-9-]{2,48}\z")
                    || !ids.Add(c.Id) || !titles.Add(c.Title))
                    throw new InvalidDataException("卡片编号无效或存在重复。");
                c.Local = local;
                result.Add(c);
            }
            return result;
        }
        static List<Card> Local()
        {
            int v;
            if (!File.Exists(LocalFile)) return new List<Card>();
            return Parse(Json.ReadFile(LocalFile), true, out v);
        }
        static List<Card> Public(out int revision)
        {
            var builtIn = Parse(Json.ReadFile(Bundle), false, out revision);
            if (!File.Exists(Cache)) return builtIn;
            try
            {
                int v;
                var cards = Parse(Json.ReadFile(Cache), false, out v);
                if (v > revision) { revision = v; return cards; }
            }
            catch (Exception) { /* A damaged cache never replaces the bundled data. */ }
            return builtIn;
        }
        static void WriteLocal(List<Card> cards)
        {
            var text = Json.Dump(new { version = 1, cards = cards.Select(c => c.Data(c.Id)).ToArray() });
            if (Json.Utf8.GetByteCount(text) > MaxBytes || cards.Count > 4000)
                throw new InvalidDataException("本机库已达容量限制，原文件未改动。");
            Json.Atomic(LocalFile, text);
        }
        public static string Add(Card c)
        {
            Validate(c);
            using (Lock())
            {
                var all = Local();
                var old = all.Find(r => String.Equals(r.Title, c.Title, StringComparison.OrdinalIgnoreCase)
                    || (r.When == c.When && r.Method == c.Method));
                if (old != null)
                {
                    if (old.Method == c.Method && old.When == c.When) return "已有相同经验，未重复保存。";
                    throw new InvalidDataException("同名经验已存在，请用更具体的标题。");
                }
                c.Id = "local-" + Guid.NewGuid().ToString("N");
                c.Local = true;
                all.Insert(0, c);
                WriteLocal(all);
                return "已保存到本机，未上传。";
            }
        }
        public static void Remove(string id)
        {
            using (Lock())
            {
                var all = Local();
                if (all.RemoveAll(c => c.Id == id) != 1) throw new InvalidDataException("只能移除已存在的本机经验。");
                WriteLocal(all);
            }
        }
        public static string Export(string id)
        {
            var c = Local().SingleOrDefault(x => x.Id == id);
            if (c == null) throw new InvalidDataException("请先选择一条本机经验。");
            Validate(c);
            return Json.Dump(c.Data("pub-" + Guid.NewGuid().ToString("N").Substring(0,12)));
        }

        // Chinese bigrams and word matches. Never tokenize or store the user's project files.
        static IEnumerable<string> Terms(string input)
        {
            foreach (Match m in Regex.Matches(input, @"[a-z0-9][a-z0-9+#_.-]*|[\u3400-\u9fff]+"))
            {
                string s = m.Value;
                if (s[0] < 0x3400 || s.Length <= 2) { yield return s; continue; }
                if (s.Length <= 24) yield return s;
                for (int i = 1; i < s.Length; i++) yield return s.Substring(i - 1, 2);
            }
        }
        public static List<Card> Search(string query, string scope)
        {
            int v;
            var entries = new List<Card>();
            if (scope != "public") entries.AddRange(Local());
            if (scope != "local") entries.AddRange(Public(out v));
            var q = (query ?? "").Trim().ToLowerInvariant();
            if (q.Length == 0) return entries;
            var terms = Terms(q.Substring(0, Math.Min(q.Length, 1024))).Distinct().Take(128).ToArray();
            if (terms.Length == 0) return new List<Card>();
            return entries.Select(c => {
                string title = c.Title.ToLowerInvariant();
                string tags = String.Join(" ", c.Tags).ToLowerInvariant();
                string when = c.When.ToLowerInvariant();
                string method = c.Method.ToLowerInvariant();
                int score = 0;
                foreach (var t in terms)
                    score += (title.Contains(t) ? 9 : 0) + (tags.Contains(t) ? 6 : 0) +
                             (when.Contains(t) ? 4 : 0) + (method.Contains(t) ? 1 : 0);
                return new { c, score };
            }).Where(x => x.score > 0).OrderByDescending(x => x.score)
              .ThenByDescending(x => x.c.Local).Select(x => x.c).ToList();
        }

        internal static string AcceptFeed(string text)
        {
            if (Json.Utf8.GetByteCount(text) > MaxBytes) throw new InvalidDataException("公共库过大。");
            int next;
            var cards = Parse(text, false, out next);
            using (Lock())
            {
                int current;
                Public(out current);
                if (next < current) throw new InvalidDataException("远端版本更旧，已保留当前数据。");
                if (next == current) return "公共库已是最新版本 v" + current + "。";
                Json.Atomic(Cache, Json.Dump(new { version = next, cards = cards.Select(c => c.Data(c.Id)).ToArray() }));
            }
            return "公共库已更新至 v" + next + "，共 " + cards.Count + " 条。";
        }
        static string UpdateFlag { get { return Path.Combine(Home, "auto-update"); } }
        public static bool AutoUpdate
        {
            get { return File.Exists(UpdateFlag); }
            set
            {
                using (Lock())
                {
                    if (value) Json.Atomic(UpdateFlag, "enabled");
                    else File.Delete(UpdateFlag);
                }
            }
        }
        public static void TryRefresh()
        {
            try
            {
                var marker = Path.Combine(Home, "last-attempt");
                using (Lock())
                {
                    if (!AutoUpdate || File.GetLastWriteTimeUtc(marker) > DateTime.UtcNow.AddDays(-1)) return;
                    Json.Atomic(marker, "checked");
                }
                Update();
            }
            catch (Exception) { /* Offline: the library remains available. */ }
        }
        public static string Update()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            foreach (var url in new[] { Feed, RawFeed })
            {
                string text;
                try { text = Download(url); }
                catch (WebException ex)
                {
                    if (ex.Response != null) ex.Response.Close();
                    continue;
                }
                // A validation failure must not be hidden by another download.
                return AcceptFeed(text);
            }
            throw new IOException("无法从 GitHub 下载公共库，已保留原数据。请检查网络后重试。");
        }

        static string Download(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            if (url == Feed) req.Accept = "application/vnd.github.raw+json";
            req.AllowAutoRedirect = false;
            req.UserAgent = "LdpPublic/1.0";
            req.Timeout = req.ReadWriteTimeout = 12000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var buffer = new MemoryStream())
            {
                if (resp.StatusCode != HttpStatusCode.OK) throw new IOException("公共库下载失败。");
                byte[] chunk = new byte[8192];
                int n;
                while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    if (buffer.Length + n > MaxBytes) throw new InvalidDataException("下载内容过大。");
                    buffer.Write(chunk, 0, n);
                }
                return Json.Utf8.GetString(buffer.ToArray());
            }
        }
    }
}
