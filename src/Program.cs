using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace LdpPublic
{
    internal static class Program
    {
        static object[] Results(string query, int limit, string task = "")
        {
            if (String.IsNullOrWhiteSpace(query)) return new object[0];
            return Store.Search(query, "all", Store.ProjectFor(task)).Take(limit).Select(c => (object)new {
                source = c.Source, card = c.Data(c.Id)
            }).ToArray();
        }

        static string Error(Exception ex)
        {
            if (ex is InvalidDataException) return ex.Message;
            return "操作未完成，请检查本机经验库和输入格式。";
        }
        static object[] Tools()
        {
            var str = new {type="string"};
            var ids = new {type="array", items=str, maxItems=3};
            var entry = new {type="object", additionalProperties=false,
                properties=new {
                    title=str, when=new {type="string",description="适用场景"}, method=str,
                    evidence=new {type="string",description="可复核的验证过程和实际结果"},
                    limit=new {type="string",description="使用限制"}, tags=new {type="array",items=str,maxItems=8},
                    scope=new {type="string", @enum=new[]{"project","general"}},
                    share=new {type="boolean",description="仅允许同步的脱敏通用经验可设为 true，默认关闭"},
                    @checked=new {type="boolean",description="实际验证后才可为 true"} },
                required=new[]{"title","when","method","evidence","limit","tags","checked","scope"}};
            return new object[] {
                new {name="ldp_public_search",description="不带编号只查公共经验。带本轮编号查通用和项目记录，卡片只作参考。",
                    inputSchema=new {type="object",properties=new {query=str,task_id=str},required=new[]{"query"},additionalProperties=false}},
                new {name="ldp_public_save",description="每轮一次，提交 0–100 条已验证的脱敏经验，可只反馈实际采用和解决情况。用户拒绝时不调用。不得提交项目原文、隐私或路径。",
                    inputSchema=new {type="object",additionalProperties=false,properties=new {
                        task_id=str,entries=new {type="array",items=entry,maxItems=100},used_ids=ids,solved_ids=ids},
                        required=new[]{"task_id","entries"}}}
            };
        }

        static object Response(object id, object result)
        {
            return new { jsonrpc = "2.0", id = id, result = result };
        }
        static object RpcError(object id, int code, string msg)
        {
            return new { jsonrpc = "2.0", id = id, error = new {code = code, message = msg} };
        }
        static object Rpc(Map request)
        {
            object id, p, a;
            if (!request.TryGetValue("id", out id)) return null;
            string method = Json.Get(request, "method");
            var input = request.TryGetValue("params", out p) ? p as Map : null;
            if (method == "initialize")
            {
                var proposed = Json.Get(input, "protocolVersion");
                var versions = new [] {"2024-11-05", "2025-03-26", "2025-06-18", "2025-11-25"};
                return Response(id, new {protocolVersion = versions.Contains(proposed) ? proposed : "2025-06-18",
                    capabilities = new { tools = new {listChanged = false} }, serverInfo = new {name = "ldp-public", version = "2.0.0"}});
            }
            if (method == "ping") return Response(id, new {});
            if (method == "tools/list") return Response(id, new { tools = Tools() });
            if (method != "tools/call") return RpcError(id, -32601, "Unknown method");
            var args = input != null && input.TryGetValue("arguments", out a) ? a as Map : null;
            string tool = Json.Get(input, "name");
            bool failed = false;
            string text;
            try
            {
                if (tool == "ldp_public_search")
                {
                    string q = Json.Get(args, "query");
                    if (String.IsNullOrWhiteSpace(q)) throw new InvalidDataException("请输入关键词。");
                    if (Store.Database().paused) throw new InvalidDataException("AI 经验库已暂停。");
                    string task = Json.Get(args,"task_id");
                    if (task=="") text=Json.Dump(Store.Search(q,"public").Take(5).Select(c=>new {source=c.Source,card=c.Data(c.Id)}).ToArray());
                    else text = Json.Dump(Results(q, 5, task));
                }
                else if (tool == "ldp_public_save") text = Store.Finish(args);
                else return RpcError(id, -32602, "Unknown tool");
            }
            catch (Exception e) { failed = true; text = Error(e); }
            return Response(id, new {isError = failed, content = new []{new {type = "text", text = text}}});
        }

        static int StreamMode(string mode)
        {
            using (var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
            using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true })
            {
                string line;
                while ((line = input.ReadLine()) != null)
                {
                    object result;
                    try
                    {
                        var request = Json.Read(line);
                        if (mode == "hook") result = Store.Begin(request);
                        else if (mode == "stop") result = Store.Stop(request);
                        else if (mode == "finish") result = new {ok = true, message = Store.Finish(request)};
                        else if (mode == "save") result = new {ok = true, message = Store.Add(Store.Decode(request))};
                        else result = Rpc(request);
                    }
                    catch (Exception e)
                    {
                        if (mode == "hook" || mode == "stop") result = new {};
                        else if (mode == "save" || mode == "finish") result = new {ok = false, message = Error(e)};
                        else result = RpcError(null, -32700, "Invalid JSON");
                    }
                    if (result != null) output.WriteLine(Json.Dump(result));
                    if (mode != "mcp") break;
                }
            }
            return 0;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string op = args.Length == 0 ? "help" : args[0];
            if (op == "mcp" || op == "hook" || op == "stop" || op == "finish" || op == "save") return StreamMode(op);
            if (op=="sync-worker")
            {
                try { PrivateSync.Run(); return 0; } catch { return 1; }
            }
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
                switch (op)
                {
                    case "sync": Console.WriteLine(PrivateSync.Run()); break;
                    case "install": Setup.Install(args[1]); break;
                    case "uninstall": Setup.Uninstall(); break;
                    case "connect": Setup.Codex(true); break;
                    case "connect-dsh": Setup.Dsh(true); break;
                    case "disconnect-dsh": Setup.Dsh(false); break;
                    case "disconnect": Setup.Codex(false); break;
                    case "search": Console.WriteLine(Json.Dump(Results(String.Join(" ", args.Skip(1)), 10))); break;
                    case "check": int v; Console.WriteLine(Store.Parse(Json.ReadFile(args[1]), false, out v).Count); break;
                    case "update": Console.WriteLine(Store.Update()); break;
                    case "import-feed": Console.WriteLine(Store.AcceptFeed(Json.ReadFile(args[1]))); break;
                    default: Console.WriteLine("LdpPublic 2.0 | search <关键词> | update | check <文件> | mcp | hook | save"); break;
                }
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine("LDP: " + e.Message); return 1; }
        }
    }

    internal static class Window
    {
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (Store.AutoUpdate && !Store.Testing) Task.Run((Action)Store.TryRefresh);
            PrivateSync.Schedule();
            Application.Run(new Desktop());
        }
    }
}
