using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

internal sealed class BufferedFlow : FlowLayoutPanel
{
    public BufferedFlow() { DoubleBuffered = true; }
}

internal sealed partial class MainForm
{
    private Label _homeAccount, _homeRuntime, _homeBackend, _homeProblem, _sectionTitle;

    private Control BuildHome()
    {
        var page = Stack(34, 31, 97, 52, 29, 72, -1);
        page.Controls.Add(Title("运行总览"), 0, 0);
        page.Controls.Add(Notice("账号、会话和消息后端的实时状态"), 0, 1);
        var cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        for (int index = 0; index < 3; index++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3F));
        cards.Controls.Add(HomeCard("当前账号", out _homeAccount), 0, 0);
        cards.Controls.Add(HomeCard("接入状态", out _homeRuntime), 1, 0);
        cards.Controls.Add(HomeCard("消息后端", out _homeBackend), 2, 0);
        page.Controls.Add(cards, 0, 2);
        page.Controls.Add(Tag("运行提示", 115), 0, 4);
        var info = Stack(-1);
        info.BackColor = Color.White;
        info.Padding = new Padding(15, 10, 15, 11);
        _homeProblem = Paragraph();
        info.Controls.Add(_homeProblem, 0, 0);
        page.Controls.Add(info, 0, 5);
        var actions = Row();
        actions.Padding = new Padding(0, 7, 0, 0);
        actions.Controls.AddRange(new Control[] {
            Button("管理账号", 112, (s, e) => Navigate("账号中心"), true),
            Button("打开会话", 112, (s, e) => Navigate("会话")),
            Button("配置消息后端", 128, (s, e) => Navigate("外部连接")),
            Button("查看开发日志", 128, (s, e) => Navigate("开发者")),
        });
        page.Controls.Add(actions, 0, 3);
        return ScrollWorkspace(page, 326);
    }

    private static Control HomeCard(string caption, out Label value)
    {
        var card = Stack(30, -1);
        card.BackColor = Color.White;
        card.Padding = new Padding(14, 9, 10, 12);
        card.Margin = new Padding(0, 0, 10, 0);
        card.Controls.Add(Notice(caption), 0, 0);
        value = Notice();
        value.Font = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
        value.AutoEllipsis = true;
        value.ForeColor = Ink;
        card.Controls.Add(value, 0, 1);
        return card;
    }

    private void RefreshHome()
    {
        if (_homeAccount == null) return;
        SetLabel(_homeAccount, IsQqId(SelectedAccount) ? SelectedAccount : "未选择账号");
        SetLabel(_homeRuntime, _backupMode ? "客户端备用" : Mock ? _phase : "公开预览");
        SetLabel(_homeBackend, _backupMode ? "手动草稿" : _automationPaused ? "自动化已暂停" : BridgeSummary());
        SetLabel(_homeProblem, _lastIssue.Length > 0 ? _lastIssue :
            _ready ? "当前演示会话已就绪。可观察消息和后端状态。" :
            "此包用于桌面预览。可开启模拟演示，或手动进入客户端备用模式。");
        _homeProblem.ForeColor = _lastIssue.Length > 0 ? Danger : Muted;
    }

    private static void SetLabel(Label label, string value)
    {
        if (label.Text != value) label.Text = value;
    }

    private static Control ScrollWorkspace(Control body, int height)
    {
        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        body.Dock = DockStyle.Top;
        body.Height = height;
        viewport.Controls.Add(body);
        return viewport;
    }

    private static void GroupTitle(FlowLayoutPanel parent, string caption)
    {
        parent.Controls.Add(new Label {
            Text = caption, Width = 141, Height = 29, ForeColor = ColorTranslator.FromHtml("#95B3B2"),
            Font = new Font("Microsoft YaHei UI", 9F), Margin = new Padding(7, 8, 0, 0),
            TextAlign = ContentAlignment.MiddleLeft
        });
    }
}
