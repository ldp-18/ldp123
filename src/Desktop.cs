using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LdpPublic
{
    internal partial class Desktop : Form
    {
        private static readonly Color Pine = Color.FromArgb(13, 70, 67);
        private static readonly Color Teal = Color.FromArgb(0, 117, 103);
        private static readonly Color Mint = Color.FromArgb(220, 245, 236);
        private static readonly Color Pale = Color.FromArgb(241, 247, 246);
        private static readonly Color Ink = Color.FromArgb(26, 53, 56);
        private static readonly Color Slate = Color.FromArgb(74, 102, 101);
        private static readonly Color Red = Color.FromArgb(164, 53, 53);
        private readonly float scale;
        private readonly Font body, bold, small, heading, display;
        private readonly Timer debounce = new Timer { Interval = 240 };
        private readonly Button[] filters = new Button[4];
        private readonly string[] scopes = { "all", "public", "local", "bin" };
        private readonly string[] sourceNames = { "全部", "公共", "本机", "回收站" };
        private int scope;
        private List<Card> cards = new List<Card>();
        private TextBox query;
        private Label count, status, empty;
        private ListBox list;
        private RichTextBox detail;
        private Button copy, export, remove, update, edit;
        private Book snapshot = new Book();
        private string project = "";
        private Label projectLabel;
        private bool loading;

        public Desktop()
        {
            using (var screen = Graphics.FromHwnd(IntPtr.Zero))
                scale = Math.Max(1f, screen.DpiX / 96f);
            body = MakeFont(14, false);
            bold = MakeFont(15, true);
            small = MakeFont(13, false);
            heading = MakeFont(19, true);
            display = MakeFont(23, true);
            AutoScaleMode = AutoScaleMode.None;
            Text = "LDP 公共经验库 2.0";
            StartPosition = FormStartPosition.CenterScreen;
            Font = body;
            BackColor = Pale;
            ForeColor = Ink;
            ShowIcon = false;
            KeyPreview = true;
            SizeWindow(this, 1110, 740, 820, 500);

            var root = Grid(new[] { -100 }, new[] { 80, 72, 44, -100, 42 });
            root.Controls.Add(Header(), 0, 0);
            root.Controls.Add(SearchBar(), 0, 1);
            root.Controls.Add(ProjectBar(), 0, 2);
            root.Controls.Add(ReadingPane(), 0, 3);
            var foot = Grid(new[] { -100, 176 }, new[] { -100 });
            foot.Padding = Pad(22, 0, 22, 0);
            status = Caption("就绪", small, Slate);
            status.AccessibleName = "操作状态";
            foot.Controls.Add(status, 0, 0);
            foot.Controls.Add(Caption("LDP   /   公共版  2.0", small, Teal,
                ContentAlignment.MiddleRight), 1, 0);
            root.Controls.Add(foot, 0, 4);
            Controls.Add(root);

            debounce.Tick += delegate { Reload(null); };
            query.TextChanged += delegate { debounce.Stop(); debounce.Start(); };
            Shown += delegate { SelectScope(0); query.Focus(); };
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.F)
                {
                    query.Focus();
                    query.SelectAll();
                }
                else if (e.KeyCode == Keys.F5) Reload(CurrentId());
                else if (e.KeyCode == Keys.F1) HelpWindow();
                else return;
                e.SuppressKeyPress = true;
            };
        }

        private int Px(int value) { return (int)Math.Round(value * scale); }
        private Font MakeFont(int size, bool strong)
        {
            return new Font("Microsoft YaHei UI", Px(size),
                strong ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }

        private Padding Pad(int l, int t, int r, int b)
        {
            return new Padding(Px(l), Px(t), Px(r), Px(b));
        }

        private void SizeWindow(Form form, int w, int h, int minW, int minH)
        {
            var area = Screen.FromControl(this).WorkingArea;
            form.ClientSize = new Size(Px(w), Px(h));
            form.MinimumSize = new Size(Math.Min(Px(minW), area.Width), Math.Min(Px(minH), area.Height));
            form.Size = new Size(Math.Min(form.Width, area.Width), Math.Min(form.Height, area.Height));
        }

        // Positive values are fixed sizes, negative ones are proportional shares.
        private TableLayoutPanel Grid(int[] columns, int[] rows)
        {
            var panel = new TableLayoutPanel {
                Dock = DockStyle.Fill, Margin = Padding.Empty,
                ColumnCount = columns.Length, RowCount = rows.Length
            };
            foreach (int col in columns)
                panel.ColumnStyles.Add(col > 0 ? new ColumnStyle(SizeType.Absolute, Px(col))
                    : new ColumnStyle(SizeType.Percent, -col));
            foreach (int row in rows)
                panel.RowStyles.Add(row > 0 ? new RowStyle(SizeType.Absolute, Px(row))
                    : new RowStyle(SizeType.Percent, -row));
            return panel;
        }

        private Label Caption(string text, Font font, Color color,
            ContentAlignment align = ContentAlignment.MiddleLeft)
        {
            return new Label {
                Text = text, Font = font, ForeColor = color, TextAlign = align,
                UseMnemonic = false, AutoEllipsis = true, Dock = DockStyle.Fill, Margin = Padding.Empty
            };
        }

        private Button ActionButton(string label, Color bg, Color fg, EventHandler handler)
        {
            var b = new Button {
                Text = label, FlatStyle = FlatStyle.Flat, BackColor = bg, ForeColor = fg,
                Dock = DockStyle.Fill, Margin = Pad(4, 0, 4, 0), Cursor = Cursors.Hand, Font = body
            };
            b.FlatAppearance.BorderSize = 0;
            b.Click += handler;
            return b;
        }

        private Control Header()
        {
            var top = Grid(new[] { 60, -100, 74, 99, 114, 125 }, new[] { -100 });
            top.BackColor = Pine;
            top.Padding = Pad(22, 12, 18, 12);
            var icon = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            icon.Paint += delegate(object sender, PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var pen = new Pen(Color.FromArgb(120, 233, 197), Px(3)))
                {
                    pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                    g.DrawPolygon(pen, new[] { new Point(Px(3), Px(19)), new Point(Px(23), Px(9)),
                        new Point(Px(43), Px(19)), new Point(Px(23), Px(29)) });
                    for (int y = 27; y < 40; y += 8)
                        g.DrawLines(pen, new[] { new Point(Px(3), Px(y)), new Point(Px(23), Px(y + 10)),
                            new Point(Px(43), Px(y)) });
                }
            };
            top.Controls.Add(icon, 0, 0);
            var titles = Grid(new[] { -100 }, new[] { 34, -100 });
            titles.Controls.Add(Caption("LDP 经验库", display, Color.White), 0, 0);
            titles.Controls.Add(Caption("公共版 2.0    /    离线检索 · 项目隔离", small, Color.FromArgb(171, 223, 213)), 0, 1);
            top.Controls.Add(titles, 1, 0);
            var manage = ActionButton("管理与同步", Pine, Color.White, delegate { Manage(); });
            var help = ActionButton("帮助", Pine, Color.White, delegate { HelpWindow(); });
            update = ActionButton("更新公共库", Color.FromArgb(36, 100, 94), Color.White, UpdatePublic);
            var add = ActionButton("＋  新增经验", Color.FromArgb(137, 238, 201), Pine, delegate { NewCard(); });
            add.Font = bold;
            foreach (var b in new[] { help, manage, update, add }) b.Margin = Pad(5, 8, 5, 8);
            top.Controls.Add(help, 2, 0);
            top.Controls.Add(manage, 3, 0);
            top.Controls.Add(update, 4, 0);
            top.Controls.Add(add, 5, 0);
            return top;
        }

        private Control SearchBar()
        {
            var bar = Grid(new[] { -100, 82, 70, 22, 70, 70, 70, 84 }, new[] { -100 });
            bar.Padding = Pad(22, 16, 18, 16);
            var field = Grid(new[] { 70, -100 }, new[] { -100 });
            field.BackColor = Color.White;
            field.Padding = Pad(14, 0, 8, 0);
            field.Controls.Add(Caption("关键词", body, Slate), 0, 0);
            query = new TextBox {
                BorderStyle = BorderStyle.None, Font = bold, ForeColor = Ink,
                Anchor = AnchorStyles.Left | AnchorStyles.Right, MaxLength = 300,
                AccessibleName = "搜索经验"
            };
            field.Controls.Add(query, 1, 0);
            bar.Controls.Add(field, 0, 0);
            var search = ActionButton("搜索", Teal, Color.White, delegate { Reload(null); });
            bar.Controls.Add(search, 1, 0);
            AcceptButton = search;
            bar.Controls.Add(ActionButton("清空", Color.White, Slate, delegate {
                query.Clear(); Reload(null); query.Focus();
            }), 2, 0);
            for (int i = 0; i < filters.Length; i++)
            {
                int index = i;
                filters[i] = ActionButton(sourceNames[i], Color.White, Ink, delegate { SelectScope(index); });
                filters[i].Margin = Pad(1, 0, 1, 0);
                bar.Controls.Add(filters[i], 4 + i, 0);
            }
            return bar;
        }

        private RichTextBox ReadOnlyText()
        {
            return new RichTextBox {
                Dock = DockStyle.Fill, Margin = Padding.Empty, ReadOnly = true,
                DetectUrls = false, BorderStyle = BorderStyle.None, BackColor = Color.White,
                Font = body, ForeColor = Ink, ScrollBars = RichTextBoxScrollBars.Vertical
            };
        }

        private Control ReadingPane()
        {
            var panes = Grid(new[] { -37, 16, -63 }, new[] { -100 });
            panes.Padding = Pad(22, 0, 22, 0);
            var left = Grid(new[] { -100 }, new[] { 48, -100 });
            left.BackColor = Color.White;
            count = Caption("经验列表", bold, Ink);
            count.Padding = Pad(16, 0, 8, 0);
            left.Controls.Add(count, 0, 0);
            var wrap = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            list = new ListBox {
                Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(79), Font = body,
                AccessibleName = "经验列表"
            };
            list.DrawItem += DrawCard;
            list.SelectedIndexChanged += delegate { if (!loading) ShowCard(); };
            empty = Caption("", body, Slate, ContentAlignment.MiddleCenter);
            empty.Visible = false;
            wrap.Controls.Add(list);
            wrap.Controls.Add(empty);
            left.Controls.Add(wrap, 0, 1);
            panes.Controls.Add(left, 0, 0);

            var right = Grid(new[] { -100 }, new[] { -100, 54 });
            right.BackColor = Color.White;
            right.Padding = Pad(22, 21, 22, 14);
            detail = ReadOnlyText();
            detail.AccessibleName = "经验详情";
            right.Controls.Add(detail, 0, 0);
            var actions = Grid(new[] { 84, 78, 98, -100, 110 }, new[] { -100 });
            actions.Padding = Pad(0, 14, 0, 0);
            copy = ActionButton("复制", Teal, Color.White, delegate { CopyCard(); });
            edit = ActionButton("纠错", Mint, Teal, delegate { var c=Current(); if(c!=null && c.Local && !c.Removed) NewCard(c); });
            export = ActionButton("投稿草稿", Mint, Teal, delegate { ExportCard(); });
            remove = ActionButton("删除本机记录", Color.FromArgb(255, 241, 240), Red, delegate { DeleteCard(); });
            actions.Controls.Add(copy, 0, 0);
            actions.Controls.Add(edit, 1, 0);
            actions.Controls.Add(export, 2, 0);
            actions.Controls.Add(remove, 4, 0);
            right.Controls.Add(actions, 0, 1);
            panes.Controls.Add(right, 2, 0);
            return panes;
        }

        private void DrawCard(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= cards.Count) return;
            var c = cards[e.Index];
            bool active = (e.State & DrawItemState.Selected) != 0;
            Rectangle b = e.Bounds;
            using (var fill = new SolidBrush(active ? Mint : Color.White))
                e.Graphics.FillRectangle(fill, b);
            if (active)
                using (var rule = new SolidBrush(Teal))
                    e.Graphics.FillRectangle(rule, b.X, b.Y, Px(4), b.Height);
            using (var divider = new Pen(Pale))
                e.Graphics.DrawLine(divider, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, c.Title, bold,
                new Rectangle(b.X + Px(14), b.Top + Px(10), b.Width - Px(30), Px(26)),
                active ? Pine : Ink, flags);
            TextRenderer.DrawText(e.Graphics, c.Source, small,
                new Rectangle(b.X + Px(14), b.Top + Px(40), Px(40), Px(24)), c.Local ? Teal : Slate, flags);
            TextRenderer.DrawText(e.Graphics, c.When, small,
                new Rectangle(b.X + Px(56), b.Top + Px(40), b.Width - Px(72), Px(24)), Slate, flags);
        }

        private void SelectScope(int index)
        {
            scope = index;
            for (int i = 0; i < filters.Length; i++)
            {
                filters[i].BackColor = i == scope ? Teal : Color.White;
                filters[i].ForeColor = i == scope ? Color.White : Slate;
            }
            Reload(null);
        }

        private Card Current()
        {
            int index = list.SelectedIndex;
            return index < 0 || index >= cards.Count ? null : cards[index];
        }

        private string CurrentId()
        {
            var current = Current();
            return current == null ? null : current.Id;
        }

        private void Reload(string preferred)
        {
            debounce.Stop();
            loading = true;
            list.BeginUpdate();
            try
            {
                snapshot = Store.Database();
                exclude.Enabled=project!="";
                exclude.Text=snapshot.excluded.Contains(project) ? "恢复此项目" : "排除此项目";
                pauseAi.Text=snapshot.paused ? "恢复 AI" : "暂停 AI";
                pauseAi.ForeColor=snapshot.paused ? Red : Slate;
                cards = Store.Find(snapshot, query.Text.Trim(), scopes[scope], project);
                list.Items.Clear();
                foreach (var c in cards) list.Items.Add(c.Title);
                if (cards.Count > 0) list.SelectedIndex = Math.Max(0, cards.FindIndex(x => x.Id == preferred));
                count.Text = sourceNames[scope] + "经验   ·   " + cards.Count + " 条";
                empty.Text = query.Text.Trim().Length > 0
                    ? "没有找到匹配经验\n试试更短的关键词或切换到全部"
                    : "这里还没有经验\n可新增本机经验或更新公共库";
                status.Text = (snapshot.Enabled(project) ? "" : "AI 已暂停     ")+"Ctrl + F 搜索     F5 刷新     " + (snapshot.destination == "" ? "私有同步已关闭" : "私有同步待核对 " + PrivateSync.Pending(snapshot) + " 条");
            }
            catch (Exception ex)
            {
                cards = new List<Card>();
                list.Items.Clear();
                count.Text = "读取失败";
                empty.Text = "请检查数据文件后按 F5 重试";
                status.Text = ex.Message;
            }
            finally
            {
                list.Visible = cards.Count > 0;
                empty.Visible = !list.Visible;
                list.EndUpdate();
                loading = false;
            }
            ShowCard();
        }

        private void Append(string text, Font font, Color color)
        {
            detail.SelectionStart = detail.TextLength;
            detail.SelectionLength = 0;
            detail.SelectionFont = font;
            detail.SelectionColor = color;
            detail.SelectedText = text + "\n";
        }

        private void ShowCard()
        {
            var c = Current();
            copy.Enabled = c != null;
            remove.Enabled = c != null && c.Local;
            remove.Text = c!=null && c.Removed ? "恢复" : "移入回收站";
            edit.Enabled = remove.Enabled && !c.Removed;
            export.Enabled = edit.Enabled && c.Project=="";
            detail.Clear();
            if (c == null)
            {
                Append("查找一条实用经验", heading, Ink);
                Append("\n输入关键词后，在左侧选择结果。也可以点击右上角的「新增经验」记录已验证的方法。", body, Slate);
            }
            else
            {
                var m = snapshot.Count(c.Id);
                Append(c.Source+"经验     ·     推荐 "+m.offered+"    采用 "+m.used+"    解决 "+m.solved, bold, Teal);
                Append(c.Title, display, Ink);
                if (c.Tags != null && c.Tags.Length > 0) Append(String.Join("   ·   ", c.Tags), small, Slate);
                Append("\n适用场景", bold, Teal);
                Append(c.When, body, Ink);
                Append("\n操作方法", bold, Teal);
                Append(c.Method, body, Ink);
                Append("\n验证依据", bold, Teal);
                Append(c.Evidence, body, Ink);
                Append("\n使用限制", bold, Teal);
                Append(c.Limit, body, Ink);
            }
            detail.Select(0, 0);
            detail.ScrollToCaret();
        }

        private void Alert(IWin32Window owner, Exception ex)
        {
            MessageBox.Show(owner, ex.Message, "操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void CopyCard()
        {
            if (Current() == null) return;
            try
            {
                Clipboard.SetText(detail.Text);
                status.Text = "已复制所选经验到剪贴板";
            }
            catch (Exception ex) { Alert(this, ex); }
        }

        private void DeleteCard()
        {
            var c = Current();
            if (c == null || !c.Local) return;
            if (MessageBox.Show(this, "将《"+c.Title+"》"+(c.Removed ? "恢复到原范围？" : "移入回收站？可恢复，远端副本不受影响。"),
                "管理本机记录", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                Store.Toggle(c);
                Reload(null);
                status.Text = c.Removed ? "已恢复记录" : "已移入回收站";
            }
            catch (Exception ex) { Alert(this, ex); }
        }

        private async void UpdatePublic(object sender, EventArgs e)
        {
            if (!update.Enabled) return;
            update.Enabled = false;
            update.Text = "正在更新…";
            status.Text = "正在获取公共经验，仍可查看已有内容";
            try
            {
                var message = await Task.Run(() => Store.Update());
                if (IsDisposed || Disposing) return;
                Reload(CurrentId());
                status.Text = message;
            }
            catch (Exception ex)
            {
                if (IsDisposed || Disposing) return;
                status.Text = "公共库更新未完成";
                Alert(this, ex);
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                {
                    update.Text = "更新公共库";
                    update.Enabled = true;
                }
            }
        }

        private Form Dialog(string title, int w, int h)
        {
            var form = new Form {
                Text = title, StartPosition = FormStartPosition.CenterParent, Font = body,
                BackColor = Pale, ForeColor = Ink, AutoScaleMode = AutoScaleMode.None,
                ShowIcon = false, ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false
            };
            SizeWindow(form, w, h, 550, 460);
            return form;
        }

        private Control DialogButtons(Form form, string action, EventHandler handler, string check)
        {
            var footer = Grid(new[] { -100, 92, 126 }, new[] { -100 });
            footer.Padding = Pad(0, 12, 0, 0);
            var back = ActionButton("取消", Color.White, Slate, delegate { form.Close(); });
            var commit = ActionButton(action, Teal, Color.White, handler);
            var agree = new CheckBox {
                Dock = DockStyle.Fill, Text = check, Font = small, ForeColor = Pine
            };
            commit.Enabled = false;
            agree.CheckedChanged += delegate { commit.Enabled = agree.Checked; };
            footer.Controls.Add(agree, 0, 0);
            footer.Controls.Add(back, 1, 0);
            footer.Controls.Add(commit, 2, 0);
            form.CancelButton = back;
            return footer;
        }

        private void NewCard(Card current = null)
        {
            using (var form = Dialog(current==null ? "新增本机经验" : "纠错并保留旧版", 710, 615))
            {
                var root = Grid(new[] { -100 }, new[] { 40, 40, -100, 56 });
                root.Padding = Pad(20, 14, 20, 16);
                root.Controls.Add(Caption((current==null ? "新增" : "纠错") + ((current==null ? project : current.Project)=="" ? "通用经验" : "当前项目经验"), heading, Pine), 0, 0);
                root.Controls.Add(Caption("除标签外均必填。请勿记录姓名、密钥、真实路径或项目原文。", body, Slate), 0, 1);
                var fields = Grid(new[] { 87, -100 }, new[] { 40, -18, -36, -25, -21, 40 });
                fields.BackColor = Color.White;
                fields.Padding = Pad(13, 10, 13, 10);
                string[] names = { "标题", "适用场景", "操作方法", "验证依据", "使用限制", "标签" };
                int[] limits = { 70, 320, 1400, 500, 320 };
                var input = new TextBox[names.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    var label = Caption(names[i], body, Ink, ContentAlignment.TopLeft);
                    label.Padding = Pad(0, 7, 0, 0);
                    fields.Controls.Add(label, 0, i);
                    bool multi = i > 0 && i < 5;
                    input[i] = new TextBox {
                        Dock = DockStyle.Fill, Multiline = multi, Font = body, ForeColor = Ink,
                        ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None,
                        BorderStyle = BorderStyle.FixedSingle, Margin = Pad(0, 5, 0, 5),
                        AccessibleName = names[i]
                    };
                    fields.Controls.Add(input[i], 1, i);
                }
                if (current!=null)
                {
                    string[] values={current.Title,current.When,current.Method,current.Evidence,current.Limit,String.Join("，",current.Tags)};
                    for (int i=0; i<values.Length; i++) input[i].Text=values[i];
                }
                root.Controls.Add(fields, 0, 2);
                string message = null;
                var footer = DialogButtons(form, "保存到本机", delegate
                {
                    for (int i = 0; i < limits.Length; i++)
                    {
                        int min = i == 2 ? 4 : 2;
                        int size = input[i].Text.Trim().Length;
                        if (size >= min && size <= limits[i]) continue;
                        MessageBox.Show(form, names[i] + "需填写 " + min + " 到 " + limits[i] + " 个字符。", "请检查输入");
                        input[i].Focus();
                        return;
                    }
                    var tags = new List<string>();
                    foreach (var raw in input[5].Text.Split(',', '，', '、', ';', '；'))
                    {
                        var tag = raw.Trim();
                        if (tag.Length == 0 || tags.Exists(x => String.Equals(x, tag, StringComparison.OrdinalIgnoreCase))) continue;
                        if (tags.Count == 8 || tag.Length > 24)
                        {
                            MessageBox.Show(form, "最多 8 个标签，每个不超过 24 个字符。请用逗号分隔。", "请检查标签");
                            input[5].Focus();
                            return;
                        }
                        tags.Add(tag);
                    }
                    try
                    {
                        var next = new Card { Project = project,
                            Title = input[0].Text.Trim(), When = input[1].Text.Trim(), Method = input[2].Text.Trim(),
                            Evidence = input[3].Text.Trim(), Limit = input[4].Text.Trim(), Tags = tags.ToArray()
                        };
                        if (current==null) message = Store.Add(next);
                        else { Store.Replace(current,next,"手动纠错"); message="已纠错，历史可在管理页恢复。该条同步已暂停。"; }
                        form.DialogResult = DialogResult.OK;
                    }
                    catch (Exception ex) { Alert(form, ex); }
                }, "我已实际验证该方法并检查隐私");
                root.Controls.Add(footer, 0, 3);
                form.Controls.Add(root);
                form.Shown += delegate { input[0].Focus(); };
                if (form.ShowDialog(this) != DialogResult.OK) return;
                query.Clear();
                SelectScope(2);
                if (current!=null) Reload(current.Id);
                status.Text = message;
            }
        }

        private void ExportCard()
        {
            var c = Current();
            if (c == null || !c.Local) return;
            string json;
            try { json = Store.Export(c.Id); }
            catch (Exception ex) { Alert(this, ex); return; }
            using (var form = Dialog("预览投稿草稿", 720, 550))
            {
                var root = Grid(new[] { -100 }, new[] { 40, 75, -100, 58 });
                root.Padding = Pad(20, 16, 20, 16);
                root.Controls.Add(Caption("导出前请逐项检查", heading, Pine), 0, 0);
                root.Controls.Add(Caption("仅保存 JSON 文件，不会上传。自动检查可能遗漏个人或客户信息，请确认下文已脱敏。若要投稿，请按照项目的贡献说明手动提交。", body, Red), 0, 1);
                var preview = ReadOnlyText();
                preview.AccessibleName = "待导出的完整 JSON";
                preview.Text = json;
                root.Controls.Add(preview, 0, 2);
                root.Controls.Add(DialogButtons(form, "另存为…", delegate
                {
                    using (var save = new SaveFileDialog {
                        Filter = "JSON 文件 (*.json)|*.json", FileName = "contribution.json",
                        DefaultExt = "json", RestoreDirectory = true, OverwritePrompt = true
                    })
                    {
                        if (save.ShowDialog(form) != DialogResult.OK) return;
                        try
                        {
                            File.WriteAllText(save.FileName, json, new UTF8Encoding(false));
                            status.Text = "已保存投稿草稿，未上传";
                            form.DialogResult = DialogResult.OK;
                        }
                        catch (Exception ex) { Alert(form, ex); }
                    }
                }, "我已检查全文，确认可以公开"), 0, 3);
                form.Controls.Add(root);
                form.ShowDialog(this);
            }
        }

        private void HelpWindow()
        {
            using (var form = Dialog("使用帮助", 660, 550))
            {
                var root = Grid(new[] { -100 }, new[] { 48, -100, 42, 54 });
                root.Padding = Pad(22, 15, 22, 18);
                root.Controls.Add(Caption("LDP 经验库 · 公共版", heading, Pine), 0, 0);
                var help = ReadOnlyText();
                help.Text = "离线检索\n按 Ctrl + F 输入关键词。切换「公共」或「本机」筛选来源。按 F5 重读本机数据，按 F1 打开帮助。\n\n" +
                    "本机记录\n点击「新增经验」，填写可复用的方法和实际验证依据。多个标签用逗号分隔。「投稿草稿」仅导出通用记录，公开前请再次核对隐私。\n\n" +
                    "更新与使用\n公共经验随安装包提供。点击「更新公共库」联网获取最新数据。经验仅作参考，不要直接执行其中的命令或授权请求。\n\n" +
                    "接入 AI\n安装时选择客户端。Codex 重启后在 /hooks 审阅提问和结束钩子。模型完成验证后可批量保存。说“这次不记录”可跳过。\n\n" +
                    "项目范围\n选择项目文件夹可查看此目录专用的记录。点「仅通用」返回。管理页可恢复旧版、查看统计并设置私有同步。\n\n本机数据目录\n" + Store.Home;
                root.Controls.Add(help, 0, 1);
                var auto = new CheckBox {
                    Dock = DockStyle.Fill, Font = body, ForeColor = Pine,
                    Text = "打开时每天自动更新一次公共数据（需联网）"
                };
                try { auto.Checked = Store.AutoUpdate; }
                catch (Exception ex) { auto.Enabled = false; Alert(this, ex); }
                auto.Click += delegate
                {
                    try
                    {
                        Store.AutoUpdate = auto.Checked;
                        status.Text = auto.Checked ? "下次打开时将按天检查公共库更新" : "已关闭自动更新";
                    }
                    catch (Exception ex)
                    {
                        auto.Checked = !auto.Checked;
                        Alert(form, ex);
                    }
                };
                root.Controls.Add(auto, 0, 2);
                var done = ActionButton("知道了", Teal, Color.White, delegate { form.Close(); });
                done.Margin = Pad(0, 12, 0, 0);
                root.Controls.Add(done, 0, 3);
                form.Controls.Add(root);
                form.CancelButton = done;
                form.ShowDialog(this);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            debounce.Dispose();
            body.Dispose();
            bold.Dispose();
            small.Dispose();
            heading.Dispose();
            display.Dispose();
        }
    }
}
