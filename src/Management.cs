using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LdpPublic
{
    internal partial class Desktop
    {
        private Button pauseAi, exclude;
        void ChangePrivacy(bool global)
        {
            try
            {
                if (!global && project=="") return;
                Store.Pause(global ? "" : project, global ? !snapshot.paused : !snapshot.excluded.Contains(project));
                Reload(CurrentId());
            }
            catch(Exception ex){ Alert(this,ex); }
        }
        Control ProjectBar()
        {
            var row=Grid(new[]{-100,108,90,116,112},new[]{-100});
            row.Padding=Pad(22,0,18,11);
            projectLabel=Caption("当前范围   /   通用经验     ·     选择文件夹后可同时查看项目专用记录",small,Slate);
            row.Controls.Add(projectLabel,0,0);
            row.Controls.Add(ActionButton("选择项目",Mint,Teal,delegate {
                using(var picker=new FolderBrowserDialog { Description="选择与 AI 相同的项目工作目录，不读取其中的文件。",ShowNewFolderButton=false })
                {
                    if(picker.ShowDialog(this)!=DialogResult.OK) return;
                    try
                    {
                        string id=Store.ProjectKey(picker.SelectedPath);
                        if(id.Length==0) throw new InvalidOperationException("请选择本地目录。");
                        project=id;
                        projectLabel.Text="当前项目   /   "+picker.SelectedPath+"     ·     新增经验仅限该项目";
                        Reload(null);
                    }
                    catch(Exception e){ Alert(this,e); }
                }
            }),1,0);
            row.Controls.Add(ActionButton("仅通用",Color.White,Slate,delegate {
                project="";
                projectLabel.Text="当前范围   /   通用经验     ·     选择文件夹后可同时查看项目专用记录";
                Reload(null);
            }),2,0);
            exclude=ActionButton("排除此项目",Color.White,Slate,delegate{ChangePrivacy(false);});
            pauseAi=ActionButton("暂停 AI",Color.White,Slate,delegate{ChangePrivacy(true);});
            row.Controls.Add(exclude,3,0);
            row.Controls.Add(pauseAi,4,0);
            return row;
        }

        void Manage()
        {
            try
            {
                Reload(CurrentId());
                using(var form=Dialog("管理与同步",795,610))
                {
                    var tabs=new TabControl { Dock=DockStyle.Fill, Padding=new Point(Px(18),Px(8)) };
                    var history=new TabPage("记录与统计") {BackColor=Pale};
                    var sync=new TabPage("私有同步") {BackColor=Pale};
                    tabs.TabPages.Add(history);
                    tabs.TabPages.Add(sync);
                    history.Controls.Add(History(form, Current()));
                    sync.Controls.Add(SyncPanel(form, Current()));
                    form.Controls.Add(tabs);
                    form.ShowDialog(this);
                    Reload(CurrentId());
                }
            }
            catch(Exception e){Alert(this,e);}
        }

        Control History(Form window,Card selected)
        {
            var root=Grid(new[]{-100},new[]{50,46,38,-100,54});
            root.Padding=Pad(18,12,18,18);
            var totals=snapshot.stats.Values;
            root.Controls.Add(Caption("全库推荐  "+totals.Sum(x=>x.offered)+"      采用  "+totals.Sum(x=>x.used)+
                "      解决  "+totals.Sum(x=>x.solved),heading,Pine),0,0);
            root.Controls.Add(Caption(selected==null ? "请在主界面选择一条记录" : selected.Title,bold,Ink),0,1);
            var versions=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};
            var preview=ReadOnlyText();
            var changes=snapshot.history.Where(x=>selected!=null && Json.Get(x.previous,"id")==selected.Id).ToList();
            foreach(var v in changes) versions.Items.Add(v.date+"    "+v.action+"    ·    更改前");
            versions.SelectedIndexChanged+=delegate {
                if(versions.SelectedIndex<0)return;
                var c=Store.Unpack(changes[versions.SelectedIndex].previous);
                preview.Text=c.Title+"\n\n适用场景\n"+c.When+"\n\n操作方法\n"+c.Method+
                    "\n\n验证依据\n"+c.Evidence+"\n\n限制\n"+c.Limit+"\n\n标签\n"+String.Join(" · ",c.Tags);
            };
            if(changes.Count>0) versions.SelectedIndex=0;
            else preview.Text="暂无旧版。选中本机记录并点击「纠错」后，可在这里查看更改前的版本。\n\n仅实际收到模型反馈时才计入采用和解决次数。未反馈不代表无效。";
            root.Controls.Add(versions,0,2);
            root.Controls.Add(preview,0,3);
            var actions=Grid(new[]{-100,145},new[]{-100});
            actions.Padding=Pad(0,12,0,0);
            actions.Controls.Add(Caption("全库保留最近 300 次变更。回收站内的记录请先恢复。",small,Slate),0,0);
            var restore=ActionButton("恢复这个版本",Teal,Color.White,delegate {
                if(versions.SelectedIndex<0 || MessageBox.Show(window,"恢复所选版本并保留当前版本？此记录的私有同步将暂停。","恢复旧版",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                try {
                    var prev=Store.Unpack(changes[versions.SelectedIndex].previous);
                    prev.Removed=false;
                    Store.Replace(selected,prev,"恢复旧版");
                    window.Close();
                } catch(Exception e){Alert(window,e);}
            });
            restore.Enabled=selected!=null && selected.Local && !selected.Removed && changes.Count>0;
            actions.Controls.Add(restore,1,0);
            root.Controls.Add(actions,0,4);
            return root;
        }

        Control SyncPanel(Form window, Card selected)
        {
            var root=Grid(new[]{-100},new[]{48,-100,38,44,50,52,56});
            root.Padding=Pad(18,12,18,18);
            root.Controls.Add(Caption("同步到自己的 GitHub 私有仓库",heading,Pine),0,0);
            var info=ReadOnlyText();
            info.Text="默认关闭。先安装 GitHub CLI 并登录，准备自己拥有、仅自己可访问、已初始化的私有仓库。\n\n开启后，从该仓库拉取通用卡片，并自动上传 AI 明确标记允许同步的通用经验和你选中的记录。项目记录、聊天、统计与历史不会上传。请勿保存敏感内容。\n\n打开程序或有新经验时会再次尝试。若两端同时修改，保留本机内容并提示冲突。暂停、删除和关闭不会清除 GitHub 上的副本。";
            root.Controls.Add(info,0,1);
            var target=new TextBox {Text=snapshot.destination, Dock=DockStyle.Fill, MaxLength=140, AccessibleName="私有仓库 账号名/仓库名"};
            var label=Caption("目标仓库    /    账号名/仓库名",small,Slate);
            root.Controls.Add(label,0,2);
            root.Controls.Add(target,0,3);
            var statusLine=Caption(snapshot.destination=="" ? "未启用同步" : snapshot.lastCheck+"    待确认 "+PrivateSync.Pending(snapshot)+" 条",body,Teal);
            root.Controls.Add(statusLine,0,4);
            var select=ActionButton(selected!=null && selected.Share ? "暂停所选记录的同步" : "将所选通用记录加入同步", Mint,Teal,delegate {
                try{
                    if(!selected.Share && MessageBox.Show(window,"将《"+selected.Title+"》加入当前私有仓库同步？","确认范围",MessageBoxButtons.YesNo)!=DialogResult.Yes) return;
                    PrivateSync.Select(selected);
                    PrivateSync.Schedule();
                    window.Close();
                }catch(Exception e){Alert(window,e);}
            });
            select.Enabled=selected!=null && selected.Local && !selected.Removed && selected.Project=="" && snapshot.destination!="";
            root.Controls.Add(select,0,5);
            var buttons=Grid(new[]{-100,-100,-100},new[]{-100});
            buttons.Padding=Pad(0,12,0,0);
            var enable=ActionButton("验证并启用",Teal,Color.White,async delegate {
                if(target.Text.Trim()=="" || MessageBox.Show(window,"确认启用私有同步到 "+target.Text.Trim()+"？会下载该库内容，并在以后自动上传已允许的通用摘要。",
                    "启用同步",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                var repo=target.Text.Trim();
                await Background(window,root,statusLine,()=>{
                    PrivateSync.Configure(new Github(),repo);
                    return PrivateSync.Run();
                });
            });
            var check=ActionButton("立即同步",Teal,Color.White,async delegate {
                if(target.Text.Trim()!=snapshot.destination) {statusLine.Text="请先验证新仓库。";return;}
                await Background(window,root,statusLine,PrivateSync.Run);
            });
            var off=ActionButton("关闭同步",Color.White,Red,delegate {
                try{PrivateSync.Configure(null,"");window.Close();}catch(Exception e){Alert(window,e);}
            });
            check.Enabled=off.Enabled=snapshot.destination!="";
            buttons.Controls.Add(enable,0,0);
            buttons.Controls.Add(check,1,0);
            buttons.Controls.Add(off,2,0);
            root.Controls.Add(buttons,0,6);
            return root;
        }
        async Task Background(Form window, Control root, Label text, Func<string> action)
        {
            root.Enabled=false;
            text.Text="正在连接 GitHub…";
            try {
                string result=await Task.Run(action);
                if(!window.IsDisposed) MessageBox.Show(window,result,"私有同步");
            }
            catch(Exception e){if(!window.IsDisposed) Alert(window,e);}
            finally {if(!window.IsDisposed) window.Close();}
        }
    }
}
