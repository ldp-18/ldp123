using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LdpPublic
{
    internal static partial class Setup
    {
        const string Signature = "LDP Public Windows 1";
        const string Start = "# >>> LDP-PUBLIC MANAGED V1";
        const string End = "# <<< LDP-PUBLIC MANAGED V1";
        static readonly string[] Plugin = { "README.md", "package.json", "index.js", "cordis.patch.yml" };
        static readonly string[] Commands = { "connect-codex.cmd", "disconnect-codex.cmd",
            "connect-dsh.cmd", "disconnect-dsh.cmd", "update.cmd", "uninstall.cmd" };
        static readonly string[] Binaries = {"LdpPublic.exe", "Library.exe"};
        static string Under(string relative) { return Path.Combine(Store.Root, relative); }
        static string Owner { get { return Under(".ldp-public"); } }
        static string CodexConfig
        {
            get
            {
                if (Store.Testing) return Path.Combine(Store.Sandbox, "codex", "config.toml");
                var root = Environment.GetEnvironmentVariable("CODEX_HOME");
                if (String.IsNullOrEmpty(root))
                    root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
                if (!Path.IsPathRooted(root)) throw new InvalidDataException("CODEX_HOME 需要绝对路径。");
                return Path.Combine(root, "config.toml");
            }
        }

        static void VerifyFolder(bool installing)
        {
            if (Directory.Exists(Store.Root) &&
                (File.GetAttributes(Store.Root) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装位置是目录链接，已停止。");
            if (File.Exists(Owner) && Json.ReadFile(Owner) == Signature) return;
            if (!installing || (Directory.Exists(Store.Root) && Directory.EnumerateFileSystemEntries(Store.Root).Any()))
                throw new IOException("没有找到可识别的公共版安装标记，未改动目录。");
        }

        static string Shortcut
        {
            get
            {
                var desktop = Store.Testing ? Path.Combine(Store.Sandbox, "desktop")
                    : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (String.IsNullOrEmpty(desktop)) throw new IOException("未找到桌面。");
                return Path.Combine(desktop, "LDP 公共经验库.lnk");
            }
        }
        static void Link(bool remove)
        {
            string file = Shortcut;
            if (Store.Testing) Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (remove && !File.Exists(file)) return;
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            var link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod,
                null, shell, new object[] {file});
            string path = Under("Library.exe");
            if (File.Exists(file))
            {
                var previous = (string)link.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null);
                if (!String.Equals(previous, path, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("桌面已存在其他同名快捷方式，已保留。");
            }
            if (remove) File.Delete(file);
            else
            {
                link.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] {path});
                link.GetType().InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] {Store.Root});
                link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            }
        }

        public static void Install(string source)
        {
            VerifyFolder(true);
            string kit = Path.GetFullPath(source);
            string compiled = AppDomain.CurrentDomain.BaseDirectory;
            string json = Json.ReadFile(Path.Combine(kit, "knowledge", "public.json"));
            int revision;
            var cards = Store.Parse(json, false, out revision);
            var files = new Dictionary<string,string>();
            foreach (string tool in Binaries) files[tool] = Path.Combine(compiled, tool);
            foreach (string doc in Commands.Concat(new[] { "README.md", "CONTRIBUTING.md" }))
                files[doc] = Path.Combine(kit, doc);
            foreach (string file in Plugin)
                files[Path.Combine("dsh-plugin", file)] = Path.Combine(kit, "dsh-plugin", file);
            foreach (var file in files)
            {
                if (!File.Exists(file.Value)) throw new IOException("安装包文件缺失，请完整解压后重试：" + file.Key);
                if (File.Exists(Under(file.Key)))
                    using (File.Open(Under(file.Key), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }

            Directory.CreateDirectory(Store.Root);
            Json.Atomic(Owner, Signature);
            Directory.CreateDirectory(Under("dsh-plugin"));
            Directory.CreateDirectory(Store.Home);
            Store.Migrate();
            foreach (var item in files) File.Copy(item.Value, Under(item.Key), true);
            Json.Atomic(Store.Bundle, json);
            try { Link(false); } catch (Exception e) { Console.WriteLine("创建快捷方式失败：" + e.Message); }
            Console.WriteLine("安装完成。内置 " + cards.Count + " 条公共经验，本机数据单独保存。");
            Console.WriteLine(Under("Library.exe"));
            if (Store.Testing)
            {
                if (File.Exists(Under("codex.section"))) Codex(true);
                return;
            }
            try { OfferConnections(); }
            catch (Exception e) { MessageBox.Show(e.Message, "接入未完成，桌面版已安装"); }
            System.Diagnostics.Process.Start(Under("Library.exe"));
        }

        static string Quote(string s)
        {
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        static string Section(string nl, bool v1 = false)
        {
            var exe = Under("LdpPublic.exe").Replace('\\', '/');
            if (exe.Any(Char.IsControl) || exe.IndexOfAny(new []{'%', '$', '\x60', '"'}) >= 0)
                throw new InvalidDataException("安装路径含不支持的命令字符，请手动配置 MCP。");
            var lines = new List<string> {
                "", v1 ? Start : Start.Replace("V1","V2"), "[mcp_servers.ldp_public]", "command = " + Quote(exe), "args = [\"mcp\"]", "",
                "[[hooks.UserPromptSubmit]]", "[[hooks.UserPromptSubmit.hooks]]",
                "type = \"command\"", "command = " + Quote("\"" + exe + "\" hook"), "timeout = 5",
                "statusMessage = \"检索本机与公共经验\""
            };
            if (!v1) lines.AddRange(new[] { "", "[[hooks.Stop]]", "[[hooks.Stop.hooks]]",
                "type = \"command\"", "command = " + Quote("\"" + exe + "\" stop"), "timeout = 5",
                "statusMessage = \"核对经验保存状态\"" });
            lines.Add(v1 ? End : End.Replace("V1","V2"));
            lines.Add("");
            return String.Join(nl, lines);
        }

        // Save only the bytes added by this program. Keep unrelated user edits in place.
        public static void Codex(bool enable)
        {
            VerifyFolder(false);
            var owned = Under("codex.section");
            var location = Under("codex.location");
            if (!enable && !File.Exists(owned)) return;
            var file = CodexConfig;
            if (File.Exists(location) && !String.Equals(Json.ReadFile(location), file, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Codex 配置目录已切换。请先在原配置下断开。");
            if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("配置为文件链接，未写入。");
            var bytes = File.Exists(file) ? File.ReadAllBytes(file) : new byte[0];
            string config = Json.Utf8.GetString(bytes);
            string nl = config.Contains("\r\n") ? "\r\n" : "\n";
            if (File.Exists(owned))
            {
                var saved = Json.ReadFile(owned);
                bool v1 = saved == Section("\n",true) || saved == Section("\r\n",true);
                if (!v1 && saved != Section("\n") && saved != Section("\r\n"))
                    throw new IOException("接入记录异常，未改动 Codex 配置。");
                int pos = config.IndexOf(saved, StringComparison.Ordinal);
                if (pos < 0 && (config.Contains(">>> LDP-PUBLIC MANAGED") || config.Contains("<<< LDP-PUBLIC MANAGED")))
                    throw new IOException("接入段有手动修改，出于保护已停止。请检查 LDP-PUBLIC 标记。");
                if (pos >= 0 && config.LastIndexOf(saved,StringComparison.Ordinal)!=pos)
                    throw new IOException("检测到重复的托管段，请先人工核对。");
                if (pos >= 0 && enable)
                {
                    if (v1)
                    {
                        var updated = Section(nl);
                        if (!File.ReadAllBytes(file).SequenceEqual(bytes)) throw new IOException("配置已变化，请重试。");
                        Json.Atomic(file, config.Remove(pos,saved.Length).Insert(pos,updated));
                        try { Json.Atomic(owned,updated); }
                        catch { Json.Atomic(file,config); throw; }
                    }
                    Console.WriteLine("Codex 已接入。");
                    return;
                }
                if (!enable)
                {
                    if (pos >= 0)
                    {
                        string restored = config.Remove(pos, saved.Length);
                        if (!File.ReadAllBytes(file).SequenceEqual(bytes)) throw new IOException("配置已变化，请重试。");
                        if (restored.Length == 0 && File.Exists(Under("codex.created"))) File.Delete(file);
                        else Json.Atomic(file, restored);
                    }
                    File.Delete(owned);
                    File.Delete(location);
                    File.Delete(Under("codex.created"));
                    Console.WriteLine("已断开 Codex，其他配置保持原样。");
                    return;
                }
            }
            if (!enable) return;
            if (config.Contains(">>> LDP-PUBLIC MANAGED") || config.Contains("<<< LDP-PUBLIC MANAGED") || Regex.IsMatch(config,
                @"(?im)^\s*(?:\[+\s*['""]?mcp_servers['""]?\s*\.\s*['""]?ldp_public\b|(?:hooks|mcp_servers)\s*=|hooks\.(?:UserPromptSubmit|Stop)\s*=)"))
                throw new InvalidDataException("配置存在同名或内联表，请手动检查，不自动覆盖。");
            var section = Section(nl);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            Json.Atomic(owned, section);
            Json.Atomic(location, file);
            if (!File.Exists(file)) Json.Atomic(Under("codex.created"), "1");
            else if (!File.ReadAllBytes(file).SequenceEqual(bytes)) throw new IOException("配置已变化，请重试。");
            Json.Atomic(file, config + section);
            Console.WriteLine("已接入。请重启 Codex，在 /hooks 审阅钩子。");
        }

        public static void Uninstall()
        {
            VerifyFolder(false);
            if(File.Exists(Under("dsh.installed"))) Dsh(false);
            Codex(false);
            try { Link(true); } catch (Exception e) { Console.WriteLine(e.Message); }
            foreach (var bin in Binaries)
                if (File.Exists(Under(bin))) using (File.Open(Under(bin), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            foreach (var file in Binaries.Concat(Commands).Concat(new [] {"README.md", "CONTRIBUTING.md", "public.json"}))
                File.Delete(Under(file));
            foreach (var file in Plugin) File.Delete(Under(Path.Combine("dsh-plugin", file)));
            Console.WriteLine("已卸载。保留本机数据和安装标记，重新安装可继续使用。");
            Console.WriteLine(Store.Home);
        }
    }
}
