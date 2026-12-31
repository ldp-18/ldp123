using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace LdpPublic
{
    internal static partial class Setup
    {
        internal static string Tool(params string[] names)
        {
            var dirs = Store.Testing ? new [] { Path.Combine(Store.Sandbox,"bin") } :
                (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';');
            foreach (var value in dirs)
            {
                string dir = value.Trim().Trim('"');
                if (dir.Length < 3 || !Char.IsLetter(dir[0]) || dir[1] != ':' || dir[2] != '\\') continue;
                foreach (string name in names)
                {
                    string file = Path.Combine(dir,name);
                    if (File.Exists(file)) return file;
                }
            }
            return null;
        }

        internal static void Dsh(bool add)
        {
            VerifyFolder(false);
            string tool=Tool("dsh.cmd","dsh.exe");
            if (tool==null) throw new IOException("没有找到 dsh 命令，请先启动一次 DeepSeek Harness 桌面版并检查 PATH。");
            var info=new ProcessStartInfo { UseShellExecute=false, WorkingDirectory=Store.Root };
            string action=add ? "add \"dsh-plugin\"" : "remove @local/ldp-public";
            if (tool.EndsWith(".cmd",StringComparison.OrdinalIgnoreCase))
            {
                info.FileName=Path.Combine(Environment.SystemDirectory,"cmd.exe");
                info.EnvironmentVariables["LDP_DSH_TOOL"]=tool;
                info.EnvironmentVariables["LDP_DSH_BUNDLE"]=Under("dsh-plugin");
                info.Arguments="/d /v:off /s /c \"\"%LDP_DSH_TOOL%\" plugin --profile desktop "+
                    (add ? "add \"%LDP_DSH_BUNDLE%\"" : action)+"\"";
            }
            else
            {
                info.FileName=tool;
                info.Arguments="plugin --profile desktop "+(add ? "add \""+Under("dsh-plugin")+"\"" : action);
            }
            using(var proc=Process.Start(info))
            {
                proc.WaitForExit();
                if (proc.ExitCode!=0) throw new IOException("DeepSeek Harness 插件操作未完成，请检查客户端是否已退出及终端输出。");
            }
            if (add) Json.Atomic(Under("dsh.installed"),"2");
            else File.Delete(Under("dsh.installed"));
        }

        static void OfferConnections()
        {
            bool previous=File.Exists(Under("codex.section"));
            bool codex=previous || File.Exists(CodexConfig) || Tool("codex.exe","codex.cmd")!=null;
            bool dsh=Tool("dsh.cmd","dsh.exe")!=null;
            if (!codex && !dsh) return;
            Application.EnableVisualStyles();
            using (var window=new Form {
                Text="LDP 公共经验库 2.0  ·  接入 AI", StartPosition=FormStartPosition.CenterScreen,
                ClientSize=new Size(520,285), FormBorderStyle=FormBorderStyle.FixedDialog, ShowIcon=false,
                MaximizeBox=false, MinimizeBox=false, Font=new Font("Microsoft YaHei UI",10),
                AutoScaleMode=AutoScaleMode.Dpi, AutoScaleDimensions=new SizeF(96,96), BackColor=Color.White })
            {
                var title=new Label {Text="选择要接入的客户端", Bounds=new Rectangle(24,16,470,32),
                    Font=new Font(window.Font, FontStyle.Bold),ForeColor=Color.FromArgb(13,70,67)};
                var first=new CheckBox {Text=previous ? "Codex（更新已接入的钩子与工具）" : "Codex（加入提问、结束钩子和 MCP 工具）",
                    Bounds=new Rectangle(24,50,470,30), Enabled=codex,Checked=codex};
                var second=new CheckBox {Text="DeepSeek Harness 桌面版（安装本机插件）",
                    Bounds=new Rectangle(24,84,470,30), Enabled=dsh,Checked=dsh};
                var tip=new Label {Text="请先退出所选客户端。匹配的卡片会随任务提供给模型。验证后的摘要可写入本机，私有同步默认关闭。\n\n未检测到的客户端，可稍后用安装包中的接入脚本配置。",
                    Bounds=new Rectangle(24,124,472,94)};
                var ok=new Button {Text="启用所选",Bounds=new Rectangle(356,228,136,38),DialogResult=DialogResult.OK,
                    BackColor=Color.Teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
                var cancel=new Button {Text="保留现有设置",Bounds=new Rectangle(195,228,145,38),DialogResult=DialogResult.Cancel};
                window.Controls.AddRange(new Control[]{title,first,second,tip,ok,cancel});
                window.AcceptButton=ok;
                window.CancelButton=cancel;
                if(window.ShowDialog()!=DialogResult.OK) return;
                var messages=new List<string>();
                if(first.Checked)
                {
                    try { Codex(true); messages.Add("Codex 已配置。重启后在 /hooks 审阅并批准提问与结束钩子，确认 ldp_public 已连接。"); }
                    catch(Exception ex) { messages.Add("Codex 接入未完成。"+ex.Message); }
                }
                if(second.Checked)
                {
                    try { Dsh(true); messages.Add("已安装 DeepSeek Harness 插件，请重启客户端。"); }
                    catch(Exception ex) { messages.Add(ex.Message); }
                }
                if(messages.Count>0) MessageBox.Show(String.Join("\n\n",messages),"LDP 公共经验库");
            }
        }
    }
}
