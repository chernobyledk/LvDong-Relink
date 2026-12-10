using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal sealed partial class MainForm : Form
{
    private const string ReleaseName = "lvdong-relink-1.0";
    private const string PeripheralVersion = "10";
    private const string DefaultQqPath = @"C:\Program Files\Tencent\QQNT\QQ.exe";
    private readonly string _viridis, _profileRoot, _node, _manager;
    private readonly bool _qaProfile;
    private readonly string _requestedAccount;
    private readonly bool _requestedAutoStart;
    private string _lastRuntimeSignature = "";
    private DateTime _nextRuntimeWrite, _nextRuntimeRefresh;
    private bool _handlingStopRequest;
    private bool _demo;
    private string Profile { get { return Mock ? Path.Combine(_profileRoot, "demo") : _profileRoot; } }
    private readonly System.Windows.Forms.Timer _pulse = new System.Windows.Forms.Timer { Interval = 240 };
    private readonly List<string[]> _logEntries = new List<string[]>();
    private readonly Queue<string> _logBuffer = new Queue<string>();
    private readonly Dictionary<string, Dictionary<string, object>> _taskItems =
        new Dictionary<string, Dictionary<string, object>>();
    private IList<string[]> _accountRows = new string[0][];
    private IList<string[]> _groups = new string[0][], _friends = new string[0][], _shownLogs = new string[0][];
    private Task _logWrite = Task.FromResult(0), _lifecycle = Task.FromResult(0);
    private ViridisSession _session;
    private Dictionary<string, object> _capabilities;
    private bool _initialized, _mockActive, _ready, _busy, _closing, _canClose, _discovering, _checking, _saving;
    private bool _polling, _loadingLists, _queryingTasks, _cancelling, _sending, _renderingContacts, _renderingAccounts;
    private bool _contactsDirty, _tasksDirty, _eventsDirty, _logsDirty, _budgetAvailable, _groupSendEnabled;
    private string[][] _shownContacts = new string[0][];
    private string _phase = "未连接", _generation = "", _accountState = "", _groupState = "", _friendState = "";
    private string _sessionAccount = "", _loginName = "", _lastIssue = "", _environmentReport = "", _taskFeedback = "";
    private string _budgetText = "", _lastStatusError = "";
    private string _realAccount = "", _mockAccount = "";
    private int _version, _targetVersion, _used, _limit, _mockTaskNumber;
    private DateTime _nextPoll, _lastProbe;

    public MainForm(bool qaProfile, EventWaitHandle showRequest, string requestedAccount = null, bool autoStart = false)
    {
        SuspendLayout();
        _qaProfile = qaProfile;
        _requestedAccount = requestedAccount ?? "";
        _requestedAutoStart = autoStart;
        Text = qaProfile ? "LvDong Relink · UI 验收配置" : "LvDong Relink · 公开预览";
        if (!qaProfile && IsQqId(_requestedAccount)) Text += " · " + _requestedAccount;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 10F);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1060, 660);

        string root = Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).FullName;
        _viridis = Path.Combine(root, "viridis");
        _node = Path.Combine(_viridis, "runtime", "node.exe");
        _manager = Path.Combine(_viridis, "manager.mjs");
        _profileRoot = qaProfile ? Path.Combine(Path.GetTempPath(), "lvdong-relink-1.0-public-qa") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LvDong Relink", "Preview");

        BuildLayout();
        InitializeTray(showRequest);
        _qqPath.Text = DefaultQqPath;
        _initialized = true;
        LoadSettings();
        if (!qaProfile && IsQqId(_requestedAccount))
        {
            _loadingSettings = true;
            _account.Text = _requestedAccount;
            _loadingSettings = false;
            _autoLoad.Checked = autoStart;
            // A dashboard-opened account starts read-only. The operator must
            // arm sending explicitly in that window.
            if (autoStart) _autoSend.Checked = false;
        }
        LoadSimpleMode();
        LoadPolicyControls(SelectedAccount);
        ResetView();
        _accountState = "刷新本机账号，或输入已知的 QQ 号。";
        _pulse.Tick += Pulse;
        FormClosing += OnClosing;
        Load += (s, e) => FitViewport(true);
        DpiChanged += (s, e) => BeginInvoke((Action)(() => FitViewport(false)));
        Shown += async (s, e) => {
            Log("信息", "ameki", "LvDong Relink " + ReleaseName + " 启动");
            _pulse.Start();
            await AutoLoadAsync();
        };
        ResumeLayout(true);
        UpdateControls();
    }

    private void FitViewport(bool center)
    {
        Rectangle area = Screen.FromControl(this).WorkingArea;
        int dpi = DeviceDpi;
        MinimumSize = new Size(Math.Min(800 * dpi / 96, area.Width), Math.Min(440 * dpi / 96, area.Height));
        if (WindowState != FormWindowState.Normal) return;
        int width = Math.Min(Width, area.Width), height = Math.Min(Height, area.Height);
        int x = center ? area.Left + (area.Width - width) / 2 : Math.Max(area.Left, Math.Min(Left, area.Right - width));
        int y = center ? area.Top + (area.Height - height) / 2 : Math.Max(area.Top, Math.Min(Top, area.Bottom - height));
        Bounds = new Rectangle(x, y, width, height);
    }

    private bool Mock { get { return _demo; } }
    private bool HasSession { get { return _session != null || _mockActive; } }
    private string SelectedAccount { get { return _account.Text.Trim(); } }

    private void AccountChanged()
    {
        ClearConsoleView(_qqConsolePage);
        ClearConsoleView(_astrConsolePage);
        if (!_initialized || HasSession) return;
        if (!_loadingSettings)
        {
            _autoLoad.Checked = _autoSend.Checked = false;
            _allowSending.Checked = !Mock;
        }
        LoadPolicyControls(SelectedAccount);
        RefreshSimpleAccounts();
        ResetView();
        UpdateControls();
    }

    private void RenderAccounts()
    {
        _renderingAccounts = true;
        try { _accounts.SetRows(_accountRows); RefreshSimpleAccounts(); }
        finally { _renderingAccounts = false; }
    }

    private void TargetChanged()
    {
        if (!_initialized) return;
        _targetVersion++;
        _result.Text = "";
        UpdateControls();
    }

    private void ResetView()
    {
        _version++;
        _ready = false;
        _sessionAccount = _loginName = _generation = _taskFeedback = _lastStatusError = "";
        _budgetAvailable = _groupSendEnabled = false;
        _automationPaused = false;
        _budgetText = Mock ? "Mock 演示" : "等待额度查询";
        _capabilities = null;
        _groups = _friends = new string[0][];
        _groupState = _friendState = "会话就绪后可刷新。";
        _taskItems.Clear();
        _activeBridgeKind = _reverseState = "";
        _activeBridgePort = 0;
        _directRuntime = null;
        ResetConversation();
        _result.Text = "";
        _contactsDirty = _eventsDirty = _tasksDirty = true;
        RenderViews();
    }

    private async Task RefreshAccountsAsync()
    {
        if (_discovering || _closing) return;
        _discovering = true;
        _accountState = "正在查询账号与实例…";
        UpdateControls();
        try
        {
            if (Mock)
            {
                _accountRows = new[] {
                    new[] { "10001", "Mock 演示账号", "—", "演示资料" },
                    new[] { "10003", "Mock 演示账号", "—", "演示资料" }
                };
            }
            else
            {
                var reply = await ViridisSession.RunQueryAsync(_node, _manager, "--list-accounts");
                var accounts = Json.Array(reply, "accounts");
                if (Json.Value(reply, "phase") != "accounts" || accounts == null)
                    throw new InvalidDataException("账号查询响应格式错误。");
                _accountRows = await Task.Run(() => accounts.SelectMany(AccountRows).ToArray());
            }
            if (_closing) return;
            RenderAccounts();
            RefreshAccountCenter(true);
            _lastProbe = DateTime.Now;
            _accountState = _accountRows.Count == 0 ? "未发现本机 QQ 账号，可在「账号中心」输入已知 QQ 号。"
                : "共 " + _accountRows.Select(row => row[0]).Distinct().Count() + " 个账号。请在「账号中心」选择并启动。";
            Log("成功", Mock ? "Mock" : "账号查询", "已刷新账号与实例");
        }
        catch (Exception ex)
        {
            _accountRows = new string[0][];
            RenderAccounts();
            _lastProbe = default(DateTime);
            _accountState = "账号查询失败：" + ex.Message;
            Error("账号查询", ex.Message);
        }
        finally
        {
            _discovering = false;
            UpdateControls();
        }
    }

    private static IEnumerable<string[]> AccountRows(object item)
    {
        var entry = Json.Object(item);
        var owners = Json.Array(entry, "owners") ?? new object[0];
        string account = Json.Value(entry, "account");
        if (account.Length == 0) yield break;
        if (owners.Length == 0)
        {
            string status = Json.Value(entry, "queryStatus");
            yield return new[] { account, status == "no-owners" ? "未检测到登录实例" :
                status == "resource-missing" ? "未找到账号数据，状态未知" : "实例检查失败，状态未知", "—", "—" };
            yield break;
        }
        foreach (var itemOwner in owners)
        {
            var owner = Json.Object(itemOwner);
            string check = Json.Value(owner, "processCheck");
            yield return new[] {
                account, check == "identity-matched" ? "已登录" : "发现占用 · " + check,
                Json.Value(owner, "pid"), Json.Value(owner, "image")
            };
        }
    }

    private Task RunLifecycleAsync(bool stop, bool start)
    {
        if (_busy || _policySaving || _bridgeSaving || _closing) return _lifecycle;
        _lifecycle = ChangeLifecycleAsync(stop, start);
        return _lifecycle;
    }

    private async Task ChangeLifecycleAsync(bool stop, bool start)
    {
        _busy = true;
        UpdateControls();
        bool cleanup = false;
        try
        {
            if (stop) await StopAsync();
            if (start && !_closing)
            {
                if (Mock) StartMock();
                else await StartRealAsync();
            }
        }
        catch (Exception ex)
        {
            _phase = start ? "加载失败" : "停止失败";
            _accountState = _phase + "：" + ex.Message;
            Error("会话", ex.Message);
            cleanup = start && _session != null;
        }
        finally
        {
            _busy = false;
            UpdateControls();
        }
        if (cleanup)
        {
            _busy = true;
            UpdateControls();
            try { await StopAsync(); }
            catch (Exception ex) { Error("停止", ex.Message); }
            finally { _busy = false; UpdateControls(); }
        }
    }

    private void StartMock()
    {
        if (!_accountRows.Any(a => a[0] == SelectedAccount))
            throw new InvalidOperationException("先刷新并选择一个 Mock 演示账号。");
        ResetView();
        _mockActive = _ready = true;
        _sessionAccount = SelectedAccount;
        _generation = "mock-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        _phase = "Mock 就绪 · 演示数据";
        _budgetText = "Mock · 不占用真实额度";
        _accountState = "正在使用 Mock 演示账号 " + _sessionAccount + "。";
        FillMockContacts();
        SeedMockConversation();
        Log("成功", "Mock", "演示会话已加载，未连接 QQ");
    }

    private void FillMockContacts()
    {
        bool first = _sessionAccount == "10001";
        _groups = new[] {
            new[] { first ? "演示群 · 测试讨论" : "演示群 · 值班交接", first ? "20001" : "20003", "" },
            new[] { "演示群 · 桌面体验", first ? "20002" : "20004", "" }
        };
        _friends = new[] { new[] { first ? "演示好友 · 小满" : "演示好友 · 阿禾", first ? "10002" : "10004", "" } };
        _groupState = _friendState = "Mock 演示数据";
        _contactsDirty = true;
    }

    private async Task StartRealAsync()
    {
        if (_backupMode || _backupSwitching) throw new InvalidOperationException("返回核心模式后才能加载核心会话。");
        if (_qaProfile) throw new InvalidOperationException("此验收配置只执行真实只读查询。");
        // All starts now pass through the central account panel, so the old
        // single-account button keeps the same process isolation and also
        // supports other accounts staying online.
        await StartManagedAccountAsync(SelectedAccount, true);
    }

    private async Task StopAsync()
    {
        var session = _session;
        _phase = session == null ? "已停止" : "正在停止本地会话…";
        var endSession = session == null ? Task.FromResult("") : session.StopAsync();
        var endBridge = StopOwnedBridgeAsync();
        _mockActive = false;
        ResetView();
        UpdateControls();
        await endBridge;
        if (session != null)
        {
            string issue = await endSession;
            _session = null;
            if (issue.Length > 0)
            {
                _phase = "已断开 · 停止有待核对";
                _accountState = issue;
                Error("停止", issue);
                throw new InvalidOperationException(issue);
            }
            _accountRows = new string[0][];
            RenderAccounts();
            _lastProbe = default(DateTime);
        }
        if (_qaRelay)
        {
            _qaRelay = false;
            LoadPreferencesForAccount();
        }
        _phase = "已停止";
        _accountState = Mock ? "选择演示账号后可重新加载。" : "会话已停止。刷新本机账号可核对实例。";
        WriteRuntimeStatus();
        Log("信息", Mock ? "Mock" : "viridis", _accountState);
        if (_activeManagedAccount.Length > 0)
        {
            _managed.Remove(_activeManagedAccount);
            _activeManagedAccount = "";
            RefreshAccountCenter(true);
        }
        UpdateControls();
    }

    private void ManagerReport(ViridisSession session, Dictionary<string, object> frame, string line, bool stderr)
    {
        string phase = Json.Value(frame, "phase");
        string stage = Json.Value(frame, "stage");
        string detail = Json.Value(frame, "reason");
        if (detail.Length == 0) detail = Json.Value(frame, "error");
        if (phase.Length == 0 && !stderr) return;

        // Report structured phases without copying launcher internals, payloads or send text into the log.
        Post(async () => {
            RecordDiagnosticStop(session.Account, frame);
            // Background accounts still update the central card/status panel;
            // only the active account drives the visible conversation pages.
            UpdateManagedFromFrame(session, frame, stderr);
            if (!ReferenceEquals(_session, session)) return;
            string level = "信息";
            if (phase == "ready") level = "成功";
            if (phase == "capability-mismatch" || phase == "cleanup-pending" || phase == "budget-refused") level = "警告";
            if (phase == "unavailable" || phase == "launcher-error" || stage == "error" || (frame == null && stderr))
            {
                Error("viridis", detail.Length > 0 ? detail : phase.Length > 0 ? phase + " " + stage : "管理器报告标准错误");
            }
            else
            {
                string description = phase + (stage.Length == 0 ? "" : " / " + stage);
                if (detail.Length > 0) description += " · " + detail;
                if (phase.EndsWith("budget-complete")) description += " · " + Json.Value(frame, "used") + "/" + Json.Value(frame, "limit");
                Log(level, "viridis", description);
            }
            if (!Current(session)) return;
            if (phase == "unavailable" || phase == "launcher-error")
            {
                Disconnect(session, detail.Length == 0 ? phase : detail);
                return;
            }
            if (phase == "ready")
            {
                _generation = Json.Value(frame, "generation");
                _phase = "正在核验会话与登录账号…";
            }
            if (phase == "waiting-host" && Json.Value(frame, "ws") == session.Port.ToString() && !session.ConnectingOrConnected)
            {
                try
                {
                    await session.ConnectAsync(ex => Post(() => Disconnect(session, ex == null ? "管理器关闭了 WebSocket" : ex.Message)));
                    if (!Current(session)) return;
                    Log("成功", "viridis", "本地 WebSocket 已连接，等待状态查询");
                    _nextPoll = DateTime.MinValue;
                }
                catch (Exception ex) { Disconnect(session, ex.Message); }
            }
            UpdateControls();
        });
    }

    private void Disconnect(ViridisSession session, string reason)
    {
        if (!Current(session)) return;
        session.Disconnect();
        ResetView();
        _phase = "已断开";
        _accountState = "会话断开。可停止或重新加载。";
        ManagedAccount managed;
        if (_managed.TryGetValue(_activeManagedAccount, out managed) && ReferenceEquals(managed.Session, session))
        {
            managed.Ready = false;
            managed.Phase = "已断开";
            managed.Error = reason;
            managed.Updated = DateTime.Now;
            RefreshAccountCenter(true);
        }
        Error("连接", reason);
        UpdateControls();
    }

    private bool Current(ViridisSession session)
    {
        return session != null && ReferenceEquals(_session, session) && !session.Stopping && !session.Disconnected && !_closing;
    }

    private async void Pulse(object sender, EventArgs e)
    {
        if (_closing) return;
        if (_showRequest.WaitOne(0)) OpenConsole();
        await HandleStopRequestAsync();
        var session = _session;
        if (Current(session))
        {
            if (!session.Connected && !session.ConnectingOrConnected && !session.Stopping)
            {
                var reconnect = EnsureActiveManagedConnectedAsync();
            }
            if (_ready) DrainActivity(session);
            if (session.Connected && !_polling && DateTime.UtcNow >= _nextPoll)
            {
                var ignored = PollAsync(session);
            }
        }
        WriteRuntimeStatus();
        if (DateTime.UtcNow >= _nextRuntimeRefresh)
        {
            _nextRuntimeRefresh = DateTime.UtcNow.AddSeconds(1.5);
            if (_activePage == "账号中心") RefreshAccountCenter();
        }
        RenderViews();
        await FlushLogAsync();
    }

    private void DrainActivity(ViridisSession session)
    {
        int dropped = session.ReadDroppedActivity();
        if (dropped > 0) Log("警告", "活动", "事件积压，界面略过 " + dropped + " 条活动帧。");
        Dictionary<string, object> frame;
        for (int i = 0; i < 150 && session.TryReadActivity(out frame); i++)
        {
            if (Json.Value(frame, "type") == "task" && Json.Value(frame, "account") == session.Account)
            {
                var task = Json.Child(frame, "task");
                if (Json.Value(task, "generation") == _generation && _generation.Length > 0) SetTask(task);
            }
            else if (Json.Value(frame, "type") == "access_policy" &&
                Json.Value(frame, "account") == session.Account && Json.Value(frame, "generation") == _generation)
            {
                SetActivePolicy(Json.Child(frame, "policy"));
            }
            else if (Json.Value(frame, "self_id") == _sessionAccount && Json.Value(frame, "relink_generation") == _generation)
            {
                ReceiveConversationEvent(frame);
            }
            else if (Json.Value(frame, "post_type") == "meta_event" &&
                Json.Value(frame, "self_id") == session.Account && !Json.Flag(Json.Child(frame, "status"), "good") && _ready)
            {
                Disconnect(session, "管理器报告会话离线");
                break;
            }
        }
    }

    private async Task PollAsync(ViridisSession session)
    {
        _polling = true;
        int version = _version;
        try
        {
            var status = await DataAsync(session, "get_status");
            if (!Current(session) || version != _version) return;
            bool online = Json.Flag(status, "online") && Json.Flag(status, "good");
            if (_ready && !online)
            {
                Disconnect(session, "已核验的会话离线");
                return;
            }
            if (online && !_ready && _generation.Length > 0)
            {
                var login = await DataAsync(session, "get_login_info");
                var caps = await DataAsync(session, "get_capabilities");
                var policy = await DataAsync(session, "get_access_policy");
                if (!Current(session) || version != _version) return;
                if (Json.Value(login, "user_id") != session.Account || Json.Value(caps, "account") != session.Account ||
                    Json.Value(caps, "protocol") != "2" || Json.Value(caps, "featureVersion") != PeripheralVersion ||
                    Json.Value(caps, "generation") != _generation || !Json.Flag(caps, "ready") ||
                    Json.Child(caps, "capabilities") == null || Json.Value(policy, "account") != session.Account)
                {
                    Disconnect(session, "登录账号、能力契约或会话状态核验失败");
                    return;
                }
                _sessionAccount = session.Account;
                _loginName = Json.Value(login, "nickname");
                _capabilities = Json.Child(caps, "capabilities");
                _groupSendEnabled = session.SendArmed && Json.Flag(caps, "sendEnabled");
                SetActivePolicy(policy);
                _phase = Mock ? "模拟回环已就绪" : "会话已就绪";
                _accountState = "操作账号已核验：" + _sessionAccount;
                _ready = true;
                Log("成功", "viridis", _accountState + " · 代次 " + _generation);
                var contacts = RefreshListsAsync();
                var tasks = QueryTasksAsync();
                bool directAuto = false;
                if (!Mock)
                    try { directAuto = DirectPreference.Load(Profile, session.Account).Automatic; }
                    catch (Exception) { Log("警告", "直接连接", "无法读取加密配置，未自动启用直接处理。"); }
                if (directAuto)
                {
                    var direct = StartDirectAsync(true);
                }
                else if (!Mock && _bridgePreference.Enabled && _bridgePreference.StartQqBridge)
                {
                    var bridge = ConnectExternalBridgeAsync(true);
                }
            }
            if (_ready)
            {
                await RefreshBudgetAsync(session);
                if (Current(session) && session.BridgeEnabled) await RefreshBridgeStateAsync(session);
            }
            _lastStatusError = "";
        }
        catch (Exception ex)
        {
            if (Current(session) && version == _version)
            {
                if (_ready) Disconnect(session, "状态查询失败：" + ex.Message);
                else if (_lastStatusError != ex.Message)
                {
                    _lastStatusError = ex.Message;
                    Error("状态查询", ex.Message);
                }
            }
        }
        finally
        {
            _nextPoll = DateTime.UtcNow.AddSeconds(_ready ? 3 : 1);
            _polling = false;
            UpdateControls();
        }
    }

    private static async Task<Dictionary<string, object>> DataAsync(ViridisSession session, string action)
    {
        var reply = await session.ActionAsync(action);
        Json.RequireSuccess(reply);
        var data = Json.Child(reply, "data");
        if (data == null) throw new InvalidDataException(action + " 响应缺少数据。");
        return data;
    }

    private async Task RefreshBudgetAsync(ViridisSession session)
    {
        if (!session.SendArmed) { _budgetText = "读取模式 · 发送关闭"; return; }
        if (!_sessionQuota) { _budgetText = "未配置额度"; return; }
        try
        {
            var budget = await DataAsync(session, "get_test_budget");
            if (!Current(session) || !_ready) return;
            var quota = Json.Child(budget, "quota");
            _budgetAvailable = int.TryParse(Json.Value(quota, "used"), out _used) &&
                int.TryParse(Json.Value(quota, "limit"), out _limit) && _used >= 0 && _limit > 0;
            _budgetText = _budgetAvailable ? "发送额度 " + _used + " / " + _limit : "本账号额度不可核验";
        }
        catch (Exception ex)
        {
            if (!Current(session)) return;
            bool report = _budgetText != "额度查询失败";
            _budgetAvailable = false;
            _budgetText = "额度查询失败";
            if (report) Error("发送额度", ex.Message);
        }
    }

    private async Task RefreshListsAsync()
    {
        if (_loadingLists || !_ready || _closing) return;
        if (Mock && !_qaRelay)
        {
            FillMockContacts();
            RenderViews();
            Log("成功", "Mock", "已刷新演示群和好友");
            return;
        }
        _loadingLists = true;
        var session = _session;
        int version = _version;
        _groupState = _friendState = "正在刷新…";
        UpdateControls();
        RenderContacts();
        try
        {
            // Keep native reads ordered, as in the previous desktop console.
            await FetchContactsAsync(session, version, true);
            if (Current(session) && version == _version) await FetchContactsAsync(session, version, false);
        }
        finally
        {
            _loadingLists = false;
            UpdateControls();
            _contactsDirty = true;
            RenderViews();
        }
    }

    private async Task FetchContactsAsync(ViridisSession session, int version, bool groups)
    {
        string action = groups ? "get_group_list" : "get_friend_list";
        string label = groups ? "群列表" : "好友列表";
        string state;
        IList<string[]> rows = new string[0][];
        try
        {
            if (!Json.Flag(_capabilities, groups ? "groupList" : "friendList"))
                throw new InvalidOperationException("当前会话未声明此能力。");
            var reply = await session.ActionAsync(action, timeoutMs: 25000);
            Json.RequireSuccess(reply);
            var list = Json.Array(reply, "data");
            if (list == null) throw new InvalidDataException("列表响应缺少数据。");
            rows = await Task.Run(() => list.Select(Json.Object).Where(item => item != null).Select(item => {
                string nickname = Json.Value(item, "nickname");
                string remark = Json.Value(item, "remark");
                return groups ? new[] { Json.Value(item, "group_name"), Json.Value(item, "group_id"), "" }
                    : new[] { remark.Length > 0 ? remark : nickname, Json.Value(item, "user_id"), nickname };
            }).ToArray());
            state = rows.Count == 0 ? label + "为空。" : label + "已刷新，共 " + rows.Count + " 项。";
        }
        catch (Exception ex)
        {
            if (!Current(session) || version != _version) return;
            state = label + "不可用：" + ex.Message;
            Error(label, ex.Message);
        }
        if (!Current(session) || version != _version) return;
        if (groups) { _groups = rows; _groupState = state; }
        else { _friends = rows; _friendState = state; }
        _contactsDirty = true;
    }

    private void RenderContacts()
    {
        if (_contactKind == null || _contacts == null) return;
        bool recent = _contactKind.SelectedIndex == 0;
        bool groups = _contactKind.SelectedIndex == 1;
        string search = _contactSearch.Text.Trim();
        IEnumerable<string[]> source = recent ? RecentContacts() :
            (groups ? _groups : _friends).Select(row => ContactRow(row[0], row[1], row[2], groups));
        var rows = (search.Length == 0 ? source : source.Where(row =>
            Contains(row[0], search) || Contains(row[1], search) || Contains(row[2], search))).ToArray();
        if (rows.Length != _shownContacts.Length || rows.Where((row, index) => !row.SequenceEqual(_shownContacts[index])).Any())
        {
            _renderingContacts = true;
            try { _contacts.SetRows(rows, 4); _shownContacts = rows; }
            finally { _renderingContacts = false; }
        }
        _contactsDirty = false;
        _contactNotice.Text = search.Length > 0 ? "匹配 " + rows.Length + " 个会话" : recent ?
            (!_ready ? "连接 QQ 后显示最近会话。" : rows.Length == 0 ? "暂无消息，可切换群聊或联系人。" : "当前连接 · " + rows.Length + " 个会话") :
            groups ? _groupState : _friendState;
    }

    private IEnumerable<string[]> RecentContacts()
    {
        var groups = _groups.GroupBy(row => row[1]).ToDictionary(rows => rows.Key, rows => rows.First());
        var friends = _friends.GroupBy(row => row[1]).ToDictionary(rows => rows.Key, rows => rows.First());
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = _chatEntries.Count - 1; i >= 0; i--)
        {
            var entry = _chatEntries[i];
            if (!_activePolicy.Allows(entry.Group, entry.Target) || !seen.Add(ContactKey(entry.Group, entry.Target))) continue;
            string[] contact;
            (entry.Group ? groups : friends).TryGetValue(entry.Target, out contact);
            string nickname = contact != null ? contact[2] : entry.Group ? "" : Json.Value(Json.Child(entry.Frame, "sender"), "nickname");
            string name = contact != null ? contact[0] : nickname;
            yield return ContactRow((entry.Group ? "群 · " : "私聊 · ") + (name.Length == 0 ? entry.Target : name), entry.Target, nickname, entry.Group);
        }
    }

    private static string[] ContactRow(string name, string target, string alternate, bool group)
    {
        return new[] { name, target, alternate, group ? "群聊" : "私聊", ContactKey(group, target) };
    }

    private static string ContactKey(bool group, string target)
    {
        return (group ? "g:" : "p:") + target;
    }

    private void AddMockTask(string state, string target, string feedback, bool group = true)
    {
        string id = "mock-task-" + ++_mockTaskNumber;
        SetTask(new Dictionary<string, object> {
            { "id", id }, { "account", _sessionAccount }, { "generation", _generation }, { "state", state },
            { "chatType", group ? 2 : 1 }, { "target", target }, { "message", feedback }
        });
    }

    private void SetTask(Dictionary<string, object> task)
    {
        string id = Json.Value(task, "id");
        string state = Json.Value(task, "state");
        if (id.Length == 0 || state.Length == 0) return;
        Dictionary<string, object> known;
        if (_taskItems.TryGetValue(id, out known))
        {
            string previous = Json.Value(known, "state");
            if (previous != "queued" && (state == "queued" || (previous != "running" && state == "running")))
                return;
        }
        _taskItems[id] = task;
        _tasksDirty = true;
    }

    private async Task QueryTasksAsync()
    {
        if (_queryingTasks || !_ready || _closing) return;
        if (Mock && !_qaRelay)
        {
            _taskFeedback = "已刷新演示任务。";
            _tasksDirty = true;
            RenderViews();
            return;
        }
        var session = _session;
        string generation = _generation;
        int version = _version;
        _queryingTasks = true;
        _taskFeedback = "正在读取任务…";
        _tasksDirty = true;
        UpdateControls();
        try
        {
            var data = await DataAsync(session, "get_tasks");
            if (!Current(session) || _version != version) return;
            foreach (var task in (Json.Array(data, "tasks") ?? new object[0]).Select(Json.Object))
                if (Json.Value(task, "account") == _sessionAccount && Json.Value(task, "generation") == generation) SetTask(task);
            _taskFeedback = "已刷新任务。";
        }
        catch (Exception ex)
        {
            if (!Current(session) || _version != version) return;
            _taskFeedback = "读取任务失败：" + ex.Message;
            Error("任务", ex.Message);
        }
        finally
        {
            _queryingTasks = false;
            _tasksDirty = true;
            RenderViews();
            UpdateControls();
        }
    }

    private bool HasQueuedSelection()
    {
        var row = _tasks.SelectedRow;
        return row != null && _taskItems.ContainsKey(row[0]) && Json.Value(_taskItems[row[0]], "state") == "queued";
    }

    private async Task CancelTaskAsync()
    {
        if (!_ready || _cancelling || !HasQueuedSelection()) return;
        string taskId = _tasks.SelectedRow[0];
        if (Mock && !_qaRelay)
        {
            _taskItems[taskId]["state"] = "cancelled";
            _taskItems[taskId]["message"] = "Mock 模拟取消";
            _tasksDirty = true;
            _taskFeedback = "已取消演示任务 " + taskId + "。";
            RenderViews();
            return;
        }
        var session = _session;
        int version = _version;
        _cancelling = true;
        UpdateControls();
        try
        {
            var reply = await session.ActionAsync("cancel_task", new Dictionary<string, object> { { "task_id", taskId } });
            Json.RequireSuccess(reply);
            if (!Current(session) || version != _version) return;
            _taskFeedback = "已取消 " + taskId + "。";
            Log("成功", "任务", _taskFeedback);
            await QueryTasksAsync();
        }
        catch (Exception ex)
        {
            if (!Current(session) || version != _version) return;
            _taskFeedback = "取消失败：" + ex.Message;
            Error("任务", _taskFeedback);
        }
        finally
        {
            _cancelling = false;
            _tasksDirty = true;
            RenderViews();
            UpdateControls();
        }
    }

    private static string TaskStatus(string state)
    {
        switch (state)
        {
            case "queued": return "排队";
            case "running": return "执行中";
            case "succeeded": return "接口成功";
            case "failed": return "失败";
            case "unknown": return "结果未知";
            case "cancelled": return "已取消";
            default: return state;
        }
    }

    private void RenderViews(bool forceLog = false)
    {
        if (!Visible || WindowState == FormWindowState.Minimized) return;
        RenderRawEvents();
        if (_activePage == "会话")
        {
            if (_contactsDirty) RenderContacts();
            if (_eventsDirty) RenderTimeline();
        }
        if (_activePage == "发送任务" && _tasksDirty)
        {
            var rows = _taskItems.Values.Reverse().Select(task => new[] {
                Json.Value(task, "id"), Json.Value(task, "account"),
                (Json.Value(task, "chatType") == "2" ? "群 " : "私聊 ") + Json.Value(task, "target"),
                TaskStatus(Json.Value(task, "state")), Json.Value(task, "retcode"), Json.Value(task, "message")
            }).ToArray();
            _tasks.SetRows(rows, 0);
            _taskNotice.Text = !_ready ? "当前无已连接会话。" :
                (Mock ? "MOCK · " : "") + (_taskItems.Count == 0 ? "暂无发送任务。" :
                _taskItems.Count + " 项 · 排队 " + _taskItems.Values.Count(t => Json.Value(t, "state") == "queued")
                + " · 执行中 " + _taskItems.Values.Count(t => Json.Value(t, "state") == "running")) + "  " + _taskFeedback;
            _tasksDirty = false;
            UpdateControls();
        }
        if (_activePage == "开发者" && (_logsDirty || forceLog))
        {
            if (_pauseLogs.Checked && !forceLog && _logSearch.Text == _lastLogSearch)
            {
                _logNotice.Text = "已暂停视图 · 后台继续记录";
                return;
            }
            string search = _logSearch.Text.Trim();
            _lastLogSearch = _logSearch.Text;
            string level = _logLevel.SelectedIndex == 0 ? "" : _logLevel.Text;
            _shownLogs = _logEntries.Where(row => (level.Length == 0 || row[1] == level)
                && (search.Length == 0 || row.Any(value => Contains(value, search)))).ToArray();
            _logs.SetRows(_shownLogs, follow: !_pauseLogs.Checked);
            _logNotice.Text = _shownLogs.Count + " / " + _logEntries.Count + " 条 · 本次控制台 · " +
                (_pauseLogs.Checked ? "视图已暂停" : "实时更新") + (_shownLogs.Count == 0 ? " · 没有匹配记录" : "");
            _logsDirty = false;
        }
    }

    private string _lastLogSearch = "";

    private void RenderDiagnostics()
    {
        string version = Mock ? "Mock 演示" : _session != null && _session.Connected ? "已连接" : "已断开";
        var report = new List<string> {
            "运行模式    " + (Mock ? "模拟演示" : "公开预览"),
            "窗口 DPI    " + DeviceDpi + " (" + DeviceDpi * 100 / 96 + "%)",
            "窗口客户区  " + ClientSize.Width + " × " + ClientSize.Height + " px",
            "会话状态    " + _phase,
            "当前账号    " + (_sessionAccount.Length == 0 ? "未绑定" : _sessionAccount),
            "会话代次    " + (_generation.Length == 0 ? "—" : _generation),
            "本地连接    " + version,
            "账号查询    " + (_lastProbe == default(DateTime) ? "尚未完成" : _lastProbe.ToString("HH:mm:ss")),
            "最近错误    " + (_lastIssue.Length == 0 ? "暂无" : _lastIssue)
        };
        if (_capabilities != null)
        {
            report.Add("");
            var media = Json.Child(_capabilities, "media");
            report.Add("会话能力    " + string.Join("、", new[] {
                Json.Flag(_capabilities, "groupList") ? "群列表" : "",
                Json.Flag(_capabilities, "friendList") ? "好友列表" : "",
                Json.Flag(_capabilities, "groupText") ? "群文字" : "",
                Json.Flag(_capabilities, "privateText") ? "私聊文字" : "",
                Json.Flag(Json.Child(media, "image"), "send") ? "图片/GIF" : "",
                Json.Flag(Json.Child(media, "face"), "send") ? "普通表情" : "",
                Json.Flag(Json.Child(media, "mface"), "send") ? "表情包" : "",
                Json.Flag(Json.Child(media, "reply"), "send") ? "引用" : "",
                Json.Flag(Json.Child(media, "poke"), "send") ? "拍一拍" : ""
            }.Where(item => item.Length > 0)));
            report.Add("发送授权    " + (_groupSendEnabled ? "本次会话已启用（管理器执行白名单/额度）" : "关闭"));
        }
        if (_environmentReport.Length > 0)
        {
            report.Add("");
            report.Add(_environmentReport);
        }
        string text = string.Join(Environment.NewLine, report);
        if (_diagnostics.Text != text) _diagnostics.Text = text;
    }

    private async Task CheckEnvironmentAsync()
    {
        if (_checking) return;
        _checking = true;
        _environmentReport = "正在检查交付文件与接口版本…";
        UpdateControls();
        try
        {
            var contractPath = Path.Combine(_viridis, "contract.v2.json");
            var contract = await Task.Run(() => Json.Object(Json.Parse(File.ReadAllText(contractPath))));
            if (Json.Value(contract, "protocol") != "2" || Json.Value(contract, "featureVersion") != PeripheralVersion)
                throw new InvalidDataException("桌面与 Viridis 的交付契约不匹配。");
            if (!File.Exists(_node) || !File.Exists(_manager))
                throw new FileNotFoundException("缺少 Viridis 的随包运行件。");
            _environmentReport = "交付文件与 Viridis 接口检查通过。公开包提供模拟会话及本机客户端备用模式。";
            _environmentNotice.Text = "公开预览环境检查通过";
            Log("成功", "诊断", _environmentReport);
        }
        catch (Exception ex)
        {
            _environmentReport = "环境检查失败：" + ex.Message;
            _environmentNotice.Text = _environmentReport;
            Error("诊断", ex.Message);
        }
        finally
        {
            _checking = false;
            UpdateControls();
            RenderDiagnostics();
        }
    }

    private void BrowseQq()
    {
        using (var dialog = new OpenFileDialog { Filter = "QQ.exe|QQ.exe", Title = "选择已安装的 QQ.exe" })
            if (dialog.ShowDialog(this) == DialogResult.OK) _qqPath.Text = dialog.FileName;
    }

    private async Task ExportLogsAsync()
    {
        RenderViews(true);
        string[] lines = _shownLogs.Select(row => string.Join("\t", row)).ToArray();
        using (var dialog = new SaveFileDialog { Filter = "文本文档|*.txt", FileName = "lvdong-relink-log.txt" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                await Task.Run(() => File.WriteAllLines(dialog.FileName, lines, new UTF8Encoding(true)));
                _logNotice.Text = "已导出 " + lines.Length + " 条当前筛选日志。";
            }
            catch (Exception ex) { Error("日志导出", ex.Message); }
        }
    }

    private void Error(string source, string message)
    {
        _lastIssue = source + " · " + message;
        Log("错误", source, message);
        if (_initialized) UpdateControls();
    }

    private void Log(string level, string source, string message)
    {
        string time = Clock();
        string name = (Mock ? "MOCK / " : "真实 / ") + source;
        _logEntries.Add(new[] { time, level, name, message });
        if (_logEntries.Count > 1500) _logEntries.RemoveAt(0);
        if (_logBuffer.Count < 3000) _logBuffer.Enqueue(time + "  [" + level + "] [" + name + "] " + message);
        _logsDirty = true;
    }

    private async Task FlushLogAsync()
    {
        if (!_logWrite.IsCompleted || _logBuffer.Count == 0) return;
        string[] lines = _logBuffer.ToArray();
        _logBuffer.Clear();
        string root = Profile;
        _logWrite = Task.Run(() => {
            Directory.CreateDirectory(root);
            File.AppendAllLines(Path.Combine(root, "ui-events.log"), lines, new UTF8Encoding(false));
        });
        try { await _logWrite; }
        catch (Exception ex)
        {
            _lastIssue = "日志文件 · " + ex.Message;
            _logNotice.Text = "日志文件写入失败：" + ex.Message;
            UpdateControls();
        }
    }

    private async void OnClosing(object sender, FormClosingEventArgs e)
    {
        if (_canClose) return;
        e.Cancel = true;
        if (_closing) return;
        if (!_exitRequested && e.CloseReason == CloseReason.UserClosing && HasSession)
        {
            MoveToTray();
            return;
        }
        _closing = true;
        _pulse.Stop();
        UpdateControls();
        await Task.Yield();
        try
        {
            await _lifecycle;
            await _bridgeStartup;
            if (HasSession || _ownedBridge != null) await StopAsync();
            await StopAllManagedAsync();
        }
        catch (Exception ex) { Error("关闭", ex.Message); }
        WriteRuntimeStatus();
        try { await _logWrite; } catch { }
        await FlushLogAsync();
        _canClose = true;
        Close();
    }

    private void Post(Action action)
    {
        try
        {
            if (!IsDisposed && IsHandleCreated)
                BeginInvoke(new Action(() => { if (!IsDisposed) action(); }));
        }
        catch (InvalidOperationException) { }
    }

    private static bool Contains(string value, string search) { return value.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0; }
    private static string Clock() { return DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture); }
    internal static bool IsDigits(string value, int limit)
    {
        return value.Length > 0 && value.Length <= limit && value[0] != '0' && value.All(c => c >= '0' && c <= '9');
    }
    internal static bool IsQqId(string value)
    {
        uint id;
        return IsDigits(value, 10) && uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool qa = false, autoStart = false;
        string account = "";
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--qa-profile") qa = true;
            else if (args[i] == "--auto-start") autoStart = true;
            else if (args[i] == "--account" && i + 1 < args.Length && MainForm.IsQqId(args[i + 1]))
                account = args[++i];
            else return;
        }
        bool owns;
        string scope = account.Length > 0 ? "." + account : "";
        string title = (qa ? @"Local\LvDongRelink.PublicPreview.Qa" : @"Local\LvDongRelink.PublicPreview") + scope;
        using (var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, title + ".Show"))
        using (var mutex = new Mutex(true, title, out owns))
        {
            if (!owns)
            {
                showRequest.Set();
                return;
            }
            using (var form = new MainForm(qa, showRequest, account, autoStart)) Application.Run(form);
            mutex.ReleaseMutex();
        }
    }
}
