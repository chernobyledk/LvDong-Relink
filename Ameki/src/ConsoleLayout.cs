using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

internal sealed class ReadOnlyTable : DataGridView
{
    private IList<string[]> _rows = new string[0][];

    public ReadOnlyTable(params string[] headers)
    {
        Dock = DockStyle.Fill;
        BackgroundColor = Color.White;
        BorderStyle = BorderStyle.FixedSingle;
        RowHeadersVisible = false;
        ReadOnly = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        VirtualMode = true;
        MultiSelect = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        GridColor = ColorTranslator.FromHtml("#C5D7CE");
        DefaultCellStyle.ForeColor = ColorTranslator.FromHtml("#172E26");
        DefaultCellStyle.SelectionBackColor = ColorTranslator.FromHtml("#C7E4D5");
        DefaultCellStyle.SelectionForeColor = ColorTranslator.FromHtml("#102F24");
        DefaultCellStyle.Padding = new Padding(6, 0, 5, 0);
        AlternatingRowsDefaultCellStyle.BackColor = ColorTranslator.FromHtml("#F3F8F5");
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
        EnableHeadersVisualStyles = false;
        ColumnHeadersDefaultCellStyle.BackColor = ColorTranslator.FromHtml("#E1EFE7");
        ColumnHeadersDefaultCellStyle.ForeColor = DefaultCellStyle.ForeColor;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        foreach (string header in headers)
        {
            Columns.Add(new DataGridViewTextBoxColumn {
                HeaderText = header, SortMode = DataGridViewColumnSortMode.NotSortable, MinimumWidth = 42
            });
        }
        CellValueNeeded += (sender, e) => {
            if (e.RowIndex >= 0 && e.RowIndex < _rows.Count)
                e.Value = _rows[e.RowIndex][e.ColumnIndex];
        };
        CellToolTipTextNeeded += (sender, e) => {
            if (e.RowIndex >= 0 && e.RowIndex < _rows.Count && e.ColumnIndex >= 0)
                e.ToolTipText = _rows[e.RowIndex][e.ColumnIndex];
        };
    }

    public string[] SelectedRow
    {
        get
        {
            int index = CurrentCell == null ? -1 : CurrentCell.RowIndex;
            return SelectedRows.Count > 0 && index >= 0 && index < _rows.Count ? _rows[index] : null;
        }
    }

    public void SetRows(IList<string[]> rows, int keyColumn = -1, bool follow = false)
    {
        string key = keyColumn >= 0 && SelectedRow != null ? SelectedRow[keyColumn] : null;
        int first = FirstDisplayedScrollingRowIndex;
        ReplaceRows(rows);
        Invalidate();
        ClearSelection();
        CurrentCell = null;
        if (rows.Count == 0 || !Visible || !IsHandleCreated) return;
        if (key != null)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i][keyColumn] != key) continue;
                var column = Columns[keyColumn].Visible ? Columns[keyColumn] : Columns.GetFirstColumn(DataGridViewElementStates.Visible);
                CurrentCell = Rows[i].Cells[column.Index];
                Rows[i].Selected = true;
                break;
            }
        }
        if (CurrentCell == null && ClientSize.Height > ColumnHeadersHeight + RowTemplate.Height)
        {
            try { FirstDisplayedScrollingRowIndex = follow ? rows.Count - 1 : Math.Min(Math.Max(first, 0), rows.Count - 1); }
            catch (InvalidOperationException) { } // tab/resize layout can temporarily leave no display rows
        }
    }

    public void UpdateTimeline(IList<string[]> rows, bool conversationChanged)
    {
        if (!conversationChanged && rows.SequenceEqual(_rows)) return;
        int first = FirstDisplayedScrollingRowIndex;
        int displayed = Math.Max(1, DisplayedRowCount(false));
        bool follow = conversationChanged || first < 0 || first + displayed >= _rows.Count;
        var anchor = !follow && first < _rows.Count ? _rows[first] : null;
        var selected = conversationChanged ? null : SelectedRow;
        ReplaceRows(rows);
        if (selected != null && !ReferenceEquals(SelectedRow, selected))
        {
            int index = rows.IndexOf(selected);
            if (index >= 0) CurrentCell = Rows[index].Cells[0];
            else ClearSelection();
        }
        if (selected == null && (conversationChanged || CurrentCell != null))
        {
            ClearSelection();
            CurrentCell = null;
        }
        if (rows.Count > 0 && Visible && IsHandleCreated)
        {
            int next = follow ? Math.Max(0, rows.Count - displayed) : Math.Max(0, rows.IndexOf(anchor));
            if (next != FirstDisplayedScrollingRowIndex) FirstDisplayedScrollingRowIndex = next;
        }
        Invalidate();
    }

    private void ReplaceRows(IList<string[]> rows)
    {
        if (RowCount == rows.Count) { _rows = rows; return; }
        var sizing = AutoSizeRowsMode;
        SuspendLayout();
        try
        {
            // WinForms can auto-measure a removed virtual row while shrinking a hidden grid.
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
            if (CurrentCell != null && CurrentCell.RowIndex >= rows.Count) CurrentCell = null;
            _rows = rows;
            RowCount = rows.Count;
        }
        finally
        {
            AutoSizeRowsMode = sizing;
            ResumeLayout();
        }
    }
}


internal sealed partial class MainForm
{
    private static readonly Color Ink = ColorTranslator.FromHtml("#172E26");
    private static readonly Color Muted = ColorTranslator.FromHtml("#415B50");
    private static readonly Color Canvas = ColorTranslator.FromHtml("#F3F7F7");
    private static readonly Color Rail = ColorTranslator.FromHtml("#163137");
    private static readonly Color Accent = ColorTranslator.FromHtml("#146855");
    private static readonly Color Line = ColorTranslator.FromHtml("#CFDEDB");
    private static readonly Color Mint = ColorTranslator.FromHtml("#D4EADD");
    private static readonly Color Danger = ColorTranslator.FromHtml("#902B34");

    private readonly Dictionary<string, Button> _navigation = new Dictionary<string, Button>();
    private readonly Dictionary<string, Control> _pages = new Dictionary<string, Control>();
    private Panel _content;
    private string _activePage;
    private Label _headerMode, _headerAccount, _headerTarget, _headerState, _statusBar, _accountNotice;
    private Label _contactNotice, _targetName, _targetInfo, _result, _draftNote, _timelineNotice;
    private Label _taskNotice, _logNotice, _settingsNotice, _environmentNotice, _policyNotice, _policyAccount, _demoNotice;
    private TextBox _account, _qqPath, _contactSearch, _message, _logSearch, _logDetail, _diagnostics;
    private TextBox _accessGroups, _accessUsers, _rawDetail, _developerResult;
    private ComboBox _contactKind, _logLevel, _policyMode, _queryChoice;
    private Button _browse, _refresh, _start, _stop, _reconnect, _contactRefresh, _manualTarget;
    private Button _send, _attach, _face, _quote, _messageActions, _clearAttachment, _taskRefresh, _taskCancel;
    private Button _checkConfig, _policySave, _demoToggle, _demoSend;
    private Button _olderMessages, _latestMessages;
    private CheckBox _allowSending, _pauseLogs, _quotaEnabled;
    private TextBox _commandAdmins;
    private CheckBox _commandAdminOnly, _commandMemberAdd, _commandMemberLibrary;
    private Label _commandAccount, _commandNotice;
    private Button _commandSave;
    private NumericUpDown _quotaLimit;
    private ReadOnlyTable _accounts, _contacts, _timeline, _rawEvents, _tasks, _logs;

    private void BuildLayout()
    {
        BackColor = Canvas;
        ForeColor = Ink;
        Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        var shell = Stack(64, -1, 29);
        var header = Grid(216, -1, 152, 286);
        header.BackColor = Color.White;
        header.Padding = new Padding(13, 4, 11, 3);
        header.Margin = new Padding(0, 0, 0, 1);
        var brand = Row();
        brand.Padding = new Padding(3, 6, 0, 0);
        brand.Controls.Add(new PictureBox { Image = Icon.ToBitmap(), Width = 26, Height = 27,
            SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 5, 6, 0) });
        var brandName = Title("LvDong Relink", 163);
        brandName.Font = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
        brand.Controls.Add(brandName);
        header.Controls.Add(brand, 0, 0);
        var context = Stack(28, 23);
        _headerAccount = Notice();
        _headerAccount.Font = new Font(Font.FontFamily, 10, FontStyle.Bold);
        _headerAccount.ForeColor = Ink;
        _headerTarget = Notice();
        context.Controls.Add(_headerAccount, 0, 0);
        context.Controls.Add(_headerTarget, 0, 1);
        header.Controls.Add(context, 1, 0);
        var connection = Stack(28, 23);
        _headerMode = Notice();
        _headerMode.Font = new Font(Font.FontFamily, 9.5F, FontStyle.Bold);
        _headerState = Notice();
        connection.Controls.Add(_headerMode, 0, 0);
        connection.Controls.Add(_headerState, 0, 1);
        header.Controls.Add(connection, 2, 0);
        var shortcuts = Row();
        shortcuts.Padding = new Padding(0, 7, 0, 0);
        _modeToggle = Button("简易模式", 94, (s, e) => ToggleSimpleMode());
        shortcuts.Controls.Add(_modeToggle);
        shortcuts.Controls.Add(Button("备用模式", 78, (s, e) => Navigate("老年备用")));
        shortcuts.Controls.Add(Button("收进托盘", 98, (s, e) => MoveToTray()));
        header.Controls.Add(shortcuts, 3, 0);
        shell.Controls.Add(header, 0, 0);

        var workspace = Grid(172, -1);
        var navigation = Stack(-1, 54);
        navigation.BackColor = Rail;
        navigation.Margin = new Padding(0, 0, 1, 0);
        var nav = new BufferedFlow {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(9, 10, 6, 3), AutoScroll = true,
            BackColor = Rail, FlowDirection = FlowDirection.TopDown, WrapContents = false
        };
        var devNav = Row();
        devNav.Padding = new Padding(9, 5, 6, 4);
        navigation.Controls.Add(nav, 0, 0);
        navigation.Controls.Add(devNav, 0, 1);
        var frame = Stack(37, -1);
        frame.Padding = new Padding(20, 6, 20, 8);
        _sectionTitle = Notice();
        _sectionTitle.Font = new Font("Microsoft YaHei UI", 9, FontStyle.Bold);
        frame.Controls.Add(_sectionTitle, 0, 0);
        _content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        frame.Controls.Add(_content, 0, 1);
        workspace.Controls.Add(navigation, 0, 0);
        workspace.Controls.Add(frame, 1, 0);
        shell.Controls.Add(workspace, 0, 1);
        GroupTitle(nav, "工作台");
        AddPage(nav, "总览", BuildHome());
        AddPage(nav, "账号中心", BuildAccountCenter());
        AddPage(nav, "会话", BuildWorkspace());
        AddPage(nav, "发送任务", BuildTasks(), "发送记录");
        GroupTitle(nav, "连接与规则");
        AddPage(nav, "账号与连接", BuildAccounts(), "当前账号设置");
        AddPage(nav, "直接连接", BuildDirect(), "AI 直接连接");
        AddPage(nav, "外部连接", BuildBridge());
        AddPage(nav, "角色与上下文", BuildRoles());
        AddPage(nav, "白名单", BuildAccessPolicy());
        AddPage(nav, "本地命令", BuildCommands());
        GroupTitle(nav, "本机工具");
        AddPage(nav, "老年备用", BuildBackup(), "老年备用模式");
        AddPage(nav, "常用设置", BuildSettings());
        AddPage(devNav, "开发者", BuildDeveloper());

        var footer = Grid(-1, 151);
        footer.BackColor = Color.White;
        footer.Padding = new Padding(10, 0, 7, 0);
        _statusBar = Notice();
        footer.Controls.Add(_statusBar, 0, 0);
        var version = Notice("v1.0 · 公开预览");
        version.TextAlign = ContentAlignment.MiddleRight;
        footer.Controls.Add(version, 1, 0);
        shell.Controls.Add(footer, 0, 2);
        Controls.Add(shell);
        Navigate("总览");
    }

    private void AddPage(FlowLayoutPanel nav, string title, Control content, string label = null)
    {
        var button = Button(label ?? title, 141, (sender, e) => Navigate(title));
        button.Height = 34;
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Padding = new Padding(10, 0, 0, 0);
        button.Margin = new Padding(0, 2, 0, 4);
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = ColorTranslator.FromHtml("#285057");
        button.FlatAppearance.MouseDownBackColor = ColorTranslator.FromHtml("#31636B");
        button.BackColor = Rail;
        button.ForeColor = ColorTranslator.FromHtml("#D9E7E8");
        _navigation.Add(title, button);
        nav.Controls.Add(button);
        _pages.Add(title, content);
        content.Hide();
        _content.Controls.Add(content);
    }

    private void Navigate(string name)
    {
        if (_activePage == "角色与上下文") ReadRoleEditor();
        if (_activePage != null)
        {
            var previous = _navigation[_activePage];
            previous.BackColor = Rail;
            previous.ForeColor = ColorTranslator.FromHtml("#D9E7E8");
            _pages[_activePage].Hide();
        }
        _activePage = name;
        _navigation[name].BackColor = ColorTranslator.FromHtml("#2A5C60");
        _navigation[name].ForeColor = Color.White;
        _sectionTitle.Text = name == "总览" ? "LvDong Relink  /  工作台" : "LvDong Relink  /  " + _navigation[name].Text;
        var page = _pages[name];
        page.Show();
        page.BringToFront();
        if (_initialized) { UpdateControls(); RenderViews(); }
        if (_initialized && name == "账号中心") RefreshAccountCenter(true);
        if (name == "总览") RefreshHome();
    }

    private Control BuildAccounts()
    {
        var page = Stack(39, 41, 41, 36, -1);
        page.Controls.Add(Title("当前账号设置"), 0, 0);
        var choice = Row();
        _account = Input("要连接的 QQ 账号", 160);
        _account.MaxLength = 10;
        _account.TextChanged += (s, e) => AccountChanged();
        _refresh = Button("刷新本机账号", 122, async (s, e) => await RefreshAccountsAsync());
        choice.Controls.AddRange(new Control[] { Tag("登录账号", 75), _account, _refresh });
        page.Controls.Add(choice, 0, 1);
        var actions = Row();
        _start = Button("启动当前账号", 129, async (s, e) => await RunLifecycleAsync(false, true), true);
        _stop = Button("停止当前账号", 120, async (s, e) => await RunLifecycleAsync(true, false));
        _reconnect = Button("重新连接当前账号", 139, async (s, e) => await RunLifecycleAsync(true, true));
        actions.Controls.AddRange(new Control[] { _start, _stop, _reconnect,
            Button("收进托盘", 99, (s, e) => MoveToTray()),
            Button("退出软件", 89, (s, e) => ExitConsole()) });
        page.Controls.Add(actions, 0, 2);
        _accountNotice = Notice("在下方表格选中账号只会填入输入框；请再按「启动当前账号」。日常多账号管理请用「账号中心」的卡片按钮。");
        page.Controls.Add(_accountNotice, 0, 3);
        _accounts = new ReadOnlyTable("QQ 账号", "实例状态", "PID", "程序路径") { AccessibleName = "本机 QQ 账号与实例" };
        _accounts.Columns[2].FillWeight = 65;
        _accounts.Columns[3].FillWeight = 210;
        _accounts.SelectionChanged += (s, e) => {
            var row = _accounts.SelectedRow;
            if (row != null && !_renderingAccounts && _account.Enabled) _account.Text = row[0];
        };
        page.Controls.Add(_accounts, 0, 4);
        return page;
    }

    private Control BuildWorkspace()
    {
        var page = Stack(38, 0, -1);
        _workspaceLayout = page;
        page.Controls.Add(Title("会话"), 0, 0);
        page.Controls.Add(BuildSimpleControls(), 0, 1);
        var columns = Grid(220, -1);
        _workspaceColumns = columns;
        var listing = Stack(38, 32, 34, -1);
        listing.Margin = new Padding(0, 0, 9, 0);
        var contactActions = Grid(-1, 65, 104);
        _contactKind = Choice("会话类型", 112, "最近会话", "群聊", "联系人");
        _contactKind.Dock = DockStyle.Fill;
        _contactRefresh = Button("刷新", 62, async (s, e) => await RefreshListsAsync());
        var openContact = Button("打开所选会话", 101, (s, e) => OpenSelectedContact());
        contactActions.Controls.Add(_contactKind, 0, 0);
        contactActions.Controls.Add(_contactRefresh, 1, 0);
        contactActions.Controls.Add(openContact, 2, 0);
        listing.Controls.Add(contactActions, 0, 0);
        _contactSearch = Input("搜索会话名称或号码", 0);
        _contactSearch.Dock = DockStyle.Fill;
        _contactSearch.TextChanged += (s, e) => _contactsDirty = true;
        _contactKind.SelectedIndexChanged += (s, e) => { _contactsDirty = true; RenderViews(); };
        var search = Grid(41, -1);
        search.Controls.Add(Notice("搜索"), 0, 0);
        search.Controls.Add(_contactSearch, 1, 0);
        listing.Controls.Add(search, 0, 1);
        _contactNotice = Notice();
        listing.Controls.Add(_contactNotice, 0, 2);
        _contacts = new ReadOnlyTable("名称", "号码", "搜索名称", "会话类型", "会话标识") { AccessibleName = "当前账号的会话列表" };
        _contacts.Columns[0].FillWeight = 130;
        _contacts.Columns[2].Visible = false;
        _contacts.Columns[3].Visible = false;
        _contacts.Columns[4].Visible = false;
        _contacts.SelectionChanged += (s, e) => {
            var row = _contacts.SelectedRow;
            if (_renderingContacts || !_ready || row == null) return;
            int version = _version;
            BeginInvoke((Action)(() => {
                var selected = _contacts.SelectedRow;
                if (!_closing && _ready && version == _version && selected != null && selected[4] == row[4])
                    BindTarget(row[3] == "群聊", row[1]);
            }));
        };
        listing.Controls.Add(_contacts, 0, 3);
        columns.Controls.Add(listing, 0, 0);

        var conversation = Stack(32, 26, -1, 32, 27, 57, 38);
        _conversationLayout = conversation;
        conversation.Margin = new Padding(0);
        var heading = Grid(-1, 86, 86, 116);
        _targetName = Notice();
        _targetName.Font = new Font(Font.FontFamily, 12, FontStyle.Bold);
        _targetName.ForeColor = Ink;
        _manualTarget = Button("按号码选会话", 110, (s, e) => PickTarget());
        _olderMessages = Button("较早消息", 80, (s, e) => TurnHistoryPage(false));
        _latestMessages = Button("最新消息", 80, (s, e) => TurnHistoryPage(true));
        heading.Controls.Add(_targetName, 0, 0);
        heading.Controls.Add(_olderMessages, 1, 0);
        heading.Controls.Add(_latestMessages, 2, 0);
        heading.Controls.Add(_manualTarget, 3, 0);
        conversation.Controls.Add(heading, 0, 0);
        _targetInfo = Notice();
        conversation.Controls.Add(_targetInfo, 0, 1);
        var timelineArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty,
            BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        _timeline = new ReadOnlyTable("时间", "发送者", "消息") { AccessibleName = "当前会话消息" };
        _timeline.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
        _timeline.RowTemplate.Height = 26;
        _timeline.Columns[0].FillWeight = 55;
        _timeline.Columns[1].FillWeight = 95;
        _timeline.Columns[2].FillWeight = 325;
        _timeline.SelectionChanged += (s, e) => { if (_initialized && !_renderingTimeline) UpdateMessageActions(); };
        _timeline.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) ShowMessageDetail(); };
        _timelineNotice = Notice();
        _timelineNotice.BackColor = Color.White;
        _timelineNotice.TextAlign = ContentAlignment.MiddleCenter;
        timelineArea.Controls.Add(_timeline);
        timelineArea.Controls.Add(_timelineNotice);
        conversation.Controls.Add(timelineArea, 0, 2);

        var tools = Row();
        _messageFormat = Choice("消息格式", 116, "文本", "Markdown", "JSON 卡片", "XML 卡片");
        _messageFormat.SelectedIndex = 0;
        _messageFormat.SelectedIndexChanged += (s, e) => UpdateMessageActions();
        _attach = Button("图片 / GIF", 87, (s, e) => AttachImage());
        _face = Button("表情", 62, (s, e) => PickFace());
        _quote = Button("引用回复", 83, (s, e) => QuoteSelection());
        var messageDetail = Button("查看消息详情", 103, (s, e) => ShowMessageDetail());
        _messageActions = Button("消息操作", 85, (s, e) => ShowMessageMenu());
        tools.Controls.AddRange(new Control[] { _messageFormat, _attach, _face, _quote, messageDetail, _messageActions });
        conversation.Controls.Add(tools, 0, 3);

        var attachment = Grid(-1, 74);
        _draftNote = Notice();
        _clearAttachment = Button("清除", 68, (s, e) => ClearAttachments());
        _clearAttachment.Height = 23;
        attachment.Controls.Add(_draftNote, 0, 0);
        attachment.Controls.Add(_clearAttachment, 1, 0);
        conversation.Controls.Add(attachment, 0, 4);
        _message = ListInput("输入消息");
        _message.MaxLength = 65536;
        _message.AcceptsReturn = true;
        _message.TextChanged += (s, e) => UpdateMessageActions();
        conversation.Controls.Add(_message, 0, 5);

        var sendBar = Grid(-1, 101);
        _sendLayout = sendBar;
        _result = Notice();
        _send = Button("发送", 96, async (s, e) => await SendDraftAsync(), true);
        sendBar.Controls.Add(_result, 0, 0);
        sendBar.Controls.Add(_send, 1, 0);
        conversation.Controls.Add(sendBar, 0, 6);
        columns.Controls.Add(conversation, 1, 0);
        page.Controls.Add(columns, 0, 2);
        return page;
    }

    private Control BuildAccessPolicy()
    {
        var page = Stack(39, 29, 38, -1, 35, 37, 38, 47);
        page.Controls.Add(Title("白名单"), 0, 0);
        _policyAccount = Notice();
        page.Controls.Add(_policyAccount, 0, 1);
        var bar = Row();
        _policyMode = Choice("本账号允许范围", 221, "允许全部会话", "仅指定群聊", "仅指定个人私聊", "指定群聊和个人私聊");
        _policyMode.SelectedIndexChanged += (s, e) => UpdatePolicyControls();
        bar.Controls.AddRange(new Control[] { Tag("允许范围", 78), _policyMode });
        page.Controls.Add(bar, 0, 2);

        var lists = Grid(-1, -1);
        var groups = Stack(27, -1);
        var users = Stack(27, -1);
        groups.Margin = new Padding(0, 0, 6, 0);
        users.Margin = new Padding(6, 0, 0, 0);
        groups.Controls.Add(Notice("群号 · 每行一项"), 0, 0);
        users.Controls.Add(Notice("个人 QQ 号 · 每行一项"), 0, 0);
        _accessGroups = ListInput("允许的群号");
        _accessUsers = ListInput("允许的个人 QQ 号");
        groups.Controls.Add(_accessGroups, 0, 1);
        users.Controls.Add(_accessUsers, 0, 1);
        lists.Controls.Add(groups, 0, 0);
        lists.Controls.Add(users, 1, 0);
        page.Controls.Add(lists, 0, 3);
        page.Controls.Add(Notice("白名单同时用于收到的事件和发出的操作。受限类别留空时，该类会话全部拒绝。"), 0, 4);

        var quota = Row();
        _quotaEnabled = Check("启用本账号发送额度");
        _quotaEnabled.CheckedChanged += (s, e) => UpdatePolicyControls();
        _quotaLimit = new NumericUpDown { AccessibleName = "发送额度上限", Width = 92, Minimum = 1,
            Maximum = 1000000, Value = 100, Margin = new Padding(0, 6, 7, 0) };
        quota.Controls.AddRange(new Control[] { _quotaEnabled, _quotaLimit, Tag("条 · 下次连接生效", 155) });
        page.Controls.Add(quota, 0, 5);
        var actions = Row();
        _policySave = Button("保存白名单", 127, async (s, e) => await SavePolicyAsync(), true);
        actions.Controls.Add(_policySave);
        page.Controls.Add(actions, 0, 6);
        _policyNotice = Notice();
        page.Controls.Add(_policyNotice, 0, 7);
        return page;
    }

    private Control BuildCommands()
    {
        var page = Stack(39, 29, -1, 35, 35, 35, 38, 32, 40);
        page.Controls.Add(Title("本地命令"), 0, 0);
        _commandAccount = Notice();
        page.Controls.Add(_commandAccount, 0, 1);
        var admins = Stack(27, -1);
        admins.Controls.Add(Notice("管理员 QQ 号 · 每行一项"), 0, 0);
        _commandAdmins = ListInput("管理员 QQ 号");
        admins.Controls.Add(_commandAdmins, 0, 1);
        page.Controls.Add(admins, 0, 2);
        _commandAdminOnly = Check("斜杠管理命令仅管理员可用");
        page.Controls.Add(_commandAdminOnly, 0, 3);
        _commandMemberAdd = Check("/添加 允许白名单内的非管理员");
        page.Controls.Add(_commandMemberAdd, 0, 4);
        _commandMemberLibrary = Check("/库 允许白名单内的非管理员");
        page.Controls.Add(_commandMemberLibrary, 0, 5);
        var actions = Row();
        _commandSave = Button("保存命令与权限", 137, async (s, e) => await SavePolicyAsync(), true);
        actions.Controls.Add(_commandSave);
        page.Controls.Add(actions, 0, 6);
        _commandNotice = Notice();
        page.Controls.Add(_commandNotice, 0, 7);
        page.Controls.Add(Notice("所有以 / 开头的消息都在本地处理，不进入外部桥/模型；/lvdong、/restart 和 /xiaobao 受“仅管理员”开关约束。" +
            " /添加、/库 可单独向白名单成员开放。来点 库名 是公开的随机取用。资料库按账号/会话保存在本机用户数据目录的 libraries 子目录。"), 0, 8);
        return page;
    }

    private Control BuildTasks()
    {
        var page = Stack(39, 40, 32, -1);
        page.Controls.Add(Title("发送记录"), 0, 0);
        var bar = Row();
        _taskRefresh = Button("刷新任务", 100, async (s, e) => await QueryTasksAsync());
        _taskCancel = Button("取消排队任务", 116, async (s, e) => await CancelTaskAsync());
        bar.Controls.AddRange(new Control[] { _taskRefresh, _taskCancel });
        page.Controls.Add(bar, 0, 1);
        _taskNotice = Notice();
        page.Controls.Add(_taskNotice, 0, 2);
        _tasks = new ReadOnlyTable("任务 ID", "账号", "目标", "状态", "返回码", "反馈") { AccessibleName = "发送任务" };
        _tasks.Columns[5].FillWeight = 145;
        _tasks.SelectionChanged += (s, e) => UpdateControls();
        page.Controls.Add(_tasks, 0, 3);
        return page;
    }

    private Control BuildSettings()
    {
        var page = Stack(43, 46, 39, 32, 35, 42, 44, 43, -1);
        page.Controls.Add(Title("常用设置"), 0, 0);
        var path = Grid(86, -1, 111);
        path.Controls.Add(Notice("QQ 程序"), 0, 0);
        _qqPath = Input("QQ.exe 路径", 0);
        _qqPath.Dock = DockStyle.Fill;
        path.Controls.Add(_qqPath, 1, 0);
        _browse = Button("选择 QQ 程序", 105, (s, e) => BrowseQq());
        path.Controls.Add(_browse, 2, 0);
        page.Controls.Add(path, 0, 1);

        var account = Row();
        account.Controls.Add(Button("保存常用设置", 113, async (s, e) => await SaveSettingsAsync(), true));
        _checkConfig = Button("检查 QQ 程序", 108, async (s, e) => await CheckEnvironmentAsync());
        account.Controls.Add(_checkConfig);
        page.Controls.Add(account, 0, 2);
        _settingsNotice = Notice();
        page.Controls.Add(_settingsNotice, 0, 3);
        _environmentNotice = Notice();
        page.Controls.Add(_environmentNotice, 0, 4);
        var send = Row();
        _allowSending = Check("手动连接时允许发送消息");
        _allowSending.Checked = true;
        send.Controls.Add(_allowSending);
        page.Controls.Add(send, 0, 5);
        var startup = Row();
        _autoLoad = Check("打开软件时自动连接所选账号");
        _autoSend = Check("允许自动连接的会话发送消息");
        _autoLoad.CheckedChanged += (s, e) => UpdateAutomationControls();
        startup.Controls.AddRange(new Control[] { _autoLoad, _autoSend });
        page.Controls.Add(startup, 0, 6);
        page.Controls.Add(Paragraph("启动选项在保存后生效。关闭窗口可继续在托盘运行，完整退出请用「当前账号设置」或托盘菜单。"), 0, 7);
        page.Controls.Add(Paragraph("开启发送后，手动操作、桥接请求和自动回复均使用当前账号的白名单和发送额度。"), 0, 8);
        return page;
    }

    private Control BuildDeveloper()
    {
        var page = Stack(43, -1);
        page.Controls.Add(Title("开发者"), 0, 0);
        var tabs = new TabControl { Dock = DockStyle.Fill, Margin = Padding.Empty };
        tabs.TabPages.Add(DevTab("自动诊断", BuildDiagnosticsOverview()));
        var demo = Stack(49, 48, 49, 55, -1);
        var demoBar = Row();
        _demoToggle = Button("开启模拟演示", 125, async (s, e) => await SwitchDemoAsync(!Mock), true);
        demoBar.Controls.Add(_demoToggle);
        if (_qaProfile)
            demoBar.Controls.Add(Button("启动回环桥验收", 139, async (s, e) => await StartQaRelayAsync()));
        demo.Controls.Add(demoBar, 0, 0);
        _demoNotice = Paragraph();
        demo.Controls.Add(_demoNotice, 0, 1);
        var simulation = Row();
        _demoSend = Button("发送一条模拟消息", 148, async (s, e) => await SendDemoSampleAsync());
        simulation.Controls.Add(_demoSend);
        demo.Controls.Add(simulation, 0, 2);
        demo.Controls.Add(Paragraph("开启演示后，在「当前账号设置」加载演示账号，再在「会话」选择演示群或好友。模拟消息和白名单规则存入独立配置。"), 0, 3);
        tabs.TabPages.Add(DevTab("模拟与测试", demo));
        tabs.TabPages.Add(DevTab("本机日志", BuildLogs()));
        _diagnostics = Detail("详细诊断");
        tabs.TabPages.Add(DevTab("详细诊断", _diagnostics));

        var raw = Stack(-1, 110);
        _rawEvents = new ReadOnlyTable("时间", "类别", "会话", "摘要") { AccessibleName = "当前会话原始事件" };
        _rawEvents.Columns[3].FillWeight = 220;
        _rawDetail = Detail("事件 JSON");
        _rawEvents.SelectionChanged += (s, e) => ShowRawSelection();
        raw.Controls.Add(_rawEvents, 0, 0);
        raw.Controls.Add(_rawDetail, 0, 1);
        tabs.TabPages.Add(DevTab("原始事件", raw));

        var query = Stack(41, -1);
        var queryBar = Row();
        _queryChoice = Choice("只读接口", 191, "get_status", "get_version_info", "get_login_info", "get_capabilities",
            "get_group_list", "get_friend_list", "get_bridge_info", "get_access_policy", "get_tasks", "get_diagnostic_snapshot");
        queryBar.Controls.Add(_queryChoice);
        queryBar.Controls.Add(Button("查询", 76, async (s, e) => await RunDeveloperQueryAsync(), true));
        query.Controls.Add(queryBar, 0, 0);
        _developerResult = Detail("只读接口结果");
        query.Controls.Add(_developerResult, 0, 1);
        tabs.TabPages.Add(DevTab("接口与协议", query));
        page.Controls.Add(tabs, 0, 1);
        return page;
    }

    private Control BuildLogs()
    {
        var page = Stack(37, 29, -1, 88);
        var filter = Row();
        _logLevel = Choice("日志级别", 93, "全部级别", "信息", "成功", "警告", "错误");
        _logSearch = Input("搜索日志", 113);
        _logLevel.SelectedIndexChanged += (s, e) => { _logsDirty = true; RenderViews(true); };
        _logSearch.TextChanged += (s, e) => _logsDirty = true;
        _pauseLogs = Check("暂停");
        _pauseLogs.CheckedChanged += (s, e) => { if (!_pauseLogs.Checked) RenderViews(); };
        filter.Controls.AddRange(new Control[] { _logLevel, _logSearch, _pauseLogs,
            Button("刷新", 62, (s, e) => RenderViews(true)),
            Button("导出", 62, async (s, e) => await ExportLogsAsync()) });
        page.Controls.Add(filter, 0, 0);
        _logNotice = Notice();
        page.Controls.Add(_logNotice, 0, 1);
        _logs = new ReadOnlyTable("时间", "级别", "来源", "内容") { AccessibleName = "控制台日志" };
        _logs.Columns[3].FillWeight = 260;
        _logDetail = Detail("日志详情");
        _logs.SelectionChanged += (s, e) => { var row = _logs.SelectedRow; _logDetail.Text = row == null ? "" : row[3]; };
        page.Controls.Add(_logs, 0, 2);
        page.Controls.Add(_logDetail, 0, 3);
        return page;
    }

    private static TabPage DevTab(string title, Control content)
    {
        var tab = new TabPage(title) { Padding = new Padding(7), BackColor = Canvas };
        tab.Controls.Add(content);
        return tab;
    }

    private static TableLayoutPanel Stack(params int[] heights)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = heights.Length };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in heights)
            panel.RowStyles.Add(new RowStyle(height < 0 ? SizeType.Percent : SizeType.Absolute, height < 0 ? 100 : height));
        return panel;
    }

    private static TableLayoutPanel Grid(params int[] widths)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = widths.Length, RowCount = 1 };
        foreach (int width in widths)
            panel.ColumnStyles.Add(new ColumnStyle(width < 0 ? SizeType.Percent : SizeType.Absolute, width < 0 ? 100 : width));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return panel;
    }

    private static FlowLayoutPanel Row()
    {
        return new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
    }

    private static Label Title(string text, int width = 0)
    {
        return new Label { Text = text, Width = width, Height = 37, ForeColor = Ink,
            Font = new Font("Microsoft YaHei UI", 14, FontStyle.Bold), Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft, Dock = width > 0 ? DockStyle.None : DockStyle.Fill };
    }

    private new static Label Tag(string text, int width)
    {
        return new Label { Text = text, Width = width, Height = 32, ForeColor = Muted,
            TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 5, 0) };
    }

    private static Label Notice(string text = "")
    {
        return new Label { Text = text, Dock = DockStyle.Fill, ForeColor = Muted,
            TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 2, 0), AutoEllipsis = true,
            UseMnemonic = false };
    }

    private static Label Paragraph(string text = "")
    {
        var label = Notice(text);
        label.TextAlign = ContentAlignment.TopLeft;
        label.Padding = new Padding(0, 4, 4, 0);
        label.AutoEllipsis = false;
        return label;
    }

    private static Button Button(string text, int width, EventHandler action, bool primary = false)
    {
        var button = new Button { Text = text, Width = width, Height = 31,
            Margin = new Padding(0, 2, 6, 0), FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
            BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink };
        button.FlatAppearance.BorderColor = primary ? Accent : Line;
        button.FlatAppearance.MouseOverBackColor = primary ? ColorTranslator.FromHtml("#24745B") : Mint;
        button.FlatAppearance.MouseDownBackColor = primary ? ColorTranslator.FromHtml("#114534") : Mint;
        if (primary) button.EnabledChanged += (s, e) => {
            button.BackColor = button.Enabled ? Accent : Mint;
            button.ForeColor = button.Enabled ? Color.White : Muted;
            button.FlatAppearance.BorderColor = button.Enabled ? Accent : Line;
        };
        button.Click += action;
        return button;
    }

    private static CheckBox Check(string text)
    {
        return new CheckBox { Text = text, AutoSize = true, ForeColor = Ink, Margin = new Padding(3, 8, 10, 0) };
    }

    private static ComboBox Choice(string name, int width, params string[] choices)
    {
        var combo = new ComboBox { AccessibleName = name, Width = width, DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 5, 7, 0) };
        combo.Items.AddRange(choices);
        if (choices.Length > 0) combo.SelectedIndex = 0;
        return combo;
    }

    private static TextBox Input(string name, int width)
    {
        return new TextBox { AccessibleName = name, Width = width, BorderStyle = BorderStyle.FixedSingle,
            ForeColor = Ink, Margin = new Padding(0, 5, 7, 1) };
    }

    private static TextBox ListInput(string name)
    {
        return new TextBox { AccessibleName = name, Dock = DockStyle.Fill, Multiline = true,
            ScrollBars = ScrollBars.Vertical, Margin = Padding.Empty, BorderStyle = BorderStyle.FixedSingle, ForeColor = Ink };
    }

    private static TextBox Detail(string name)
    {
        var box = ListInput(name);
        box.ReadOnly = true;
        box.BackColor = Color.White;
        return box;
    }
}
