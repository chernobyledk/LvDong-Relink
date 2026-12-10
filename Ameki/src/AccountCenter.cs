using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    // A central, single-window account panel. Each account keeps its own
    // manager/QQ process, scheduler and configuration. Only one account's
    // conversation is bound to the visible workspace at a time; switching
    // closes the UI WebSocket to the old manager, not the manager itself.
    private sealed class ManagedAccount
    {
        public string Account;
        public ViridisSession Session;
        public string Phase = "正在启动";
        public string Error = "";
        public string Backend = "未配置自动回复";
        public string Generation = "";
        public bool Ready;
        public int QqPid;
        public DateTime Updated = DateTime.Now;
    }

    private sealed class AccountCardView
    {
        public string Account;
        public Panel Card;
        public Label Heading, Status, Detail;
        public Button Start, Stop, View, Config, Details;
        public string StoppedBackend = "";
    }

    private readonly Dictionary<string, ManagedAccount> _managed = new Dictionary<string, ManagedAccount>();
    private readonly Dictionary<string, AccountCardView> _accountCardViews = new Dictionary<string, AccountCardView>();
    private string _activeManagedAccount = "";
    private FlowLayoutPanel _centerCards;
    private TextBox _centerAccount;
    private Label _centerNotice, _centerCurrent;
    private Button _centerRefresh, _centerStart, _centerStop;
    private string _centerAccountKey = "";
    private int _centerCardWidth;
    private bool _centerBusy, _refreshingCenter;
    private DateTime _nextManagedConnect = DateTime.MinValue;
    private static int _nextManagedWsPort = 5701;

    private int AllocateManagedWsPort()
    {
        for (int attempt = 0; attempt < 240; attempt++)
        {
            int port = _nextManagedWsPort++;
            if (_nextManagedWsPort > 5900) _nextManagedWsPort = 5701;
            bool inUse = _managed.Values.Any(value => value.Session != null &&
                !value.Session.Stopping && value.Session.Port == port);
            if (inUse) continue;
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Start();
                return port;
            }
            catch (SocketException) { }
            finally { try { listener.Stop(); } catch { } }
        }
        return 0;
    }

    private Control BuildAccountCenter()
    {
        var page = Stack(43, 40, 43, -1, 35);
        page.Controls.Add(Title("账号中心"), 0, 0);
        var bar = Row();
        _centerAccount = Input("QQ 账号", 150);
        _centerAccount.MaxLength = 10;
        _centerRefresh = Button("刷新本机账号", 111, async (s, e) => {
            await RefreshAccountsAsync();
            RefreshAccountCenter(true);
        });
        _centerStart = Button("启动/切换", 96, async (s, e) => await StartManagedAccountAsync(
            _centerAccount.Text.Trim().Length > 0 ? _centerAccount.Text.Trim() : SelectedAccount, true), true);
        _centerStop = Button("停止账号", 91, async (s, e) => await StopManagedAccountAsync(
            _centerAccount.Text.Trim().Length > 0 ? _centerAccount.Text.Trim() : SelectedAccount));
        bar.Controls.AddRange(new Control[] { Tag("账号", 50), _centerAccount, _centerRefresh, _centerStart, _centerStop });
        page.Controls.Add(bar, 0, 1);
        _centerCurrent = Notice("当前操作账号：未选择。切换账号只改变当前窗口，不停止其他账号。");
        page.Controls.Add(_centerCurrent, 0, 2);
        _centerCards = new BufferedFlow {
            Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false,
            FlowDirection = FlowDirection.TopDown, BackColor = Canvas, Margin = Padding.Empty,
            Padding = new Padding(0, 0, 5, 0)
        };
        // Resize only updates existing card widths; it never rebuilds the page.
        _centerCards.Resize += (s, e) => RefreshAccountCenter();
        page.Controls.Add(_centerCards, 0, 3);
        _centerNotice = Notice("每个账号独立运行、独立队列；故障不会影响其他账号。请只启动已获授权的账号。");
        page.Controls.Add(_centerNotice, 0, 4);
        return page;
    }

    private void RefreshAccountCenter(bool force = false)
    {
        // Status updates call UpdateAccountCard; this method only rebuilds the
        // card container when the account list changes. Resize/status/polling
        // paths update existing controls in place, never clearing the page.
        if (_centerCards == null || _account == null || _refreshingCenter) return;
        _refreshingCenter = true;
        try
        {
            var accounts = new List<string>();
            foreach (var row in _accountRows)
                if (row.Length > 0 && IsQqId(row[0]) && !accounts.Contains(row[0])) accounts.Add(row[0]);
            foreach (string account in _managed.Keys)
                if (!accounts.Contains(account)) accounts.Add(account);
            if (IsQqId(SelectedAccount) && !accounts.Contains(SelectedAccount)) accounts.Add(SelectedAccount);
            accounts.Sort(StringComparer.Ordinal);

            int available = ClientSize.Width - 230;
            if (available < 460) available = 460;
            if (available > 820) available = 820;
            int cardWidth = Math.Max(460, Math.Min(available, _centerCards.ClientSize.Width - 30));
            _centerCardWidth = cardWidth;
            string accountKey = string.Join("|", accounts);
            bool rebuild = accountKey != _centerAccountKey || _centerCards.Controls.Count == 0;
            if (rebuild)
            {
                _centerCards.SuspendLayout();
                try
                {
                    _centerCards.Controls.Clear();
                    _accountCardViews.Clear();
                    foreach (string account in accounts)
                    {
                        AccountCardView view = BuildAccountCard(account, cardWidth);
                        _centerCards.Controls.Add(view.Card);
                    }
                    if (accounts.Count == 0)
                    {
                        _centerCards.Controls.Add(new Label {
                            Text = "尚未发现 QQ 账号。点击「刷新本机账号」，或在「当前账号设置」输入账号。",
                            AutoSize = false, Width = cardWidth, Height = 70, ForeColor = Muted,
                            Font = new Font(Font.FontFamily, 10F), Padding = new Padding(10)
                        });
                    }
                    _centerAccountKey = accountKey;
                }
                finally { _centerCards.ResumeLayout(true); }
            }
            foreach (string account in accounts)
            {
                AccountCardView view;
                if (_accountCardViews.TryGetValue(account, out view)) UpdateAccountCard(view, cardWidth);
            }
            UpdateCenterSummary(accounts);
        }
        finally { _refreshingCenter = false; }
    }

    private void RefreshAccountCard(string account)
    {
        AccountCardView view;
        if (!_accountCardViews.TryGetValue(account, out view)) return;
        UpdateAccountCard(view, _centerCardWidth);
    }

    private void UpdateCenterSummary(List<string> accounts)
    {
        if (_centerCurrent == null) return;
        string active = _activeManagedAccount.Length > 0 ? _activeManagedAccount : IsQqId(SelectedAccount) ? SelectedAccount : "未选择";
        int running = _managed.Values.Count(value => value.Session != null && !value.Session.Stopping);
        _centerCurrent.Text = "当前操作账号：" + active + " · 已发现 " + accounts.Count + " 个 · 运行 " +
            running + " 个。切换不会停止其他账号。";
        _centerCurrent.ForeColor = active == "未选择" ? Muted : Accent;
        if (_centerAccount != null && _centerAccount.TextLength == 0 && IsQqId(SelectedAccount))
            _centerAccount.Text = SelectedAccount;
    }

    private AccountCardView BuildAccountCard(string account, int width)
    {
        ManagedAccount runtime;
        _managed.TryGetValue(account, out runtime);
        var view = new AccountCardView {
            Account = account,
            StoppedBackend = runtime == null ? BackendSummaryFor(account, null) : runtime.Backend
        };
        float scale = DeviceDpi / 96F;
        Func<int, int> px = value => (int)Math.Round(value * scale);
        view.Card = new Panel {
            Width = width, Height = px(117), BackColor = Color.White,
            Margin = new Padding(0, 0, 0, px(8))
        };
        view.Heading = new Label {
            Left = px(12), Top = px(8), Width = width - px(24), Height = px(23),
            Font = new Font(Font.FontFamily, 11F, FontStyle.Bold)
        };
        view.Status = new Label { Left = px(12), Top = px(32), Width = width - px(24), Height = px(21), ForeColor = Muted, AutoEllipsis = true };
        view.Detail = new Label {
            Left = px(12), Top = px(54), Width = width - px(24), Height = px(21), ForeColor = Muted, AutoEllipsis = true
        };
        view.Card.Controls.Add(view.Heading);
        view.Card.Controls.Add(view.Status);
        view.Card.Controls.Add(view.Detail);
        var actions = new FlowLayoutPanel {
            Left = px(12), Top = px(78), Width = width - px(24), Height = px(34),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty
        };
        view.Start = SmallButton("启动", 68, async () => {
            ManagedAccount state;
            bool running = _managed.TryGetValue(view.Account, out state) && state.Session != null && !state.Session.Stopping;
            if (running) await StopManagedAccountAsync(view.Account);
            await StartManagedAccountAsync(view.Account, true);
        });
        view.Stop = SmallButton("停止", 68, async () => await StopManagedAccountAsync(view.Account));
        view.View = SmallButton("查看会话", 86, async () => await ActivateManagedAccountAsync(view.Account, "会话"));
        view.Config = SmallButton("配置", px(58), async () => await ActivateManagedAccountAsync(view.Account, "外部连接"));
        view.Details = SmallButton("详情", px(57), async () => await ShowManagedDetailsAsync(view.Account));
        actions.Controls.AddRange(new Control[] { view.Start, view.Stop, view.View, view.Config, view.Details });
        view.Card.Controls.Add(actions);
        _accountCardViews[account] = view;
        UpdateAccountCard(view, width);
        return view;
    }

    private void UpdateAccountCard(AccountCardView view, int width)
    {
        if (view == null || view.Card == null) return;
        ManagedAccount runtime;
        _managed.TryGetValue(view.Account, out runtime);
        bool active = view.Account == (_activeManagedAccount.Length > 0 ? _activeManagedAccount : SelectedAccount);
        bool running = runtime != null && runtime.Session != null && !runtime.Session.Stopping;
        view.Card.Width = width;
        view.Card.BackColor = active ? Color.FromArgb(244, 251, 246) : Color.White;
        view.Heading.Text = "QQ " + view.Account + (active ? "  ·  当前操作账号" : "");
        view.Heading.Width = width - view.Heading.Left * 2;
        view.Heading.ForeColor = active ? Accent : Ink;
        string state;
        if (runtime == null) state = AccountDiscoveryState(view.Account);
        else if (runtime.Error.Length > 0) state = "异常 · " + runtime.Error;
        else if (runtime.Ready) state = "运行中 · 已就绪";
        else state = "运行中 · " + (runtime.Phase.Length > 0 ? runtime.Phase : "启动中");
        view.Status.Text = state;
        view.Status.Width = view.Heading.Width;
        view.Status.ForeColor = runtime != null && runtime.Error.Length > 0 ? Danger : Muted;
        string backend = runtime == null ? view.StoppedBackend : runtime.Backend;
        view.Detail.Text = "后端：" + (backend.Length > 0 ? backend : "未启动") +
            (runtime == null || runtime.QqPid <= 0 ? "" : "   ·   QQ PID " + runtime.QqPid) +
            (runtime == null ? "" : "   ·   更新 " + runtime.Updated.ToString("HH:mm:ss"));
        view.Detail.Width = view.Heading.Width;
        view.Start.Text = running ? "重新启动" : "启动";
        view.Start.Enabled = !_centerBusy && !_backupMode && !_backupSwitching;
        view.Stop.Enabled = !_centerBusy && running;
        view.View.Enabled = running;
        view.Config.Enabled = running || _session == null;
        view.Details.Enabled = true;
    }

    private Button SmallButton(string text, int width, Func<Task> action)
    {
        int height = (int)Math.Round(29 * DeviceDpi / 96F);
        var button = new Button {
            Text = text, MinimumSize = new Size(width, height), Height = height, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 7, 0),
            FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = ColorTranslator.FromHtml("#172E26"),
            Font = new Font(Font.FontFamily, 9F)
        };
        button.FlatAppearance.BorderColor = ColorTranslator.FromHtml("#A6BDB1");
        button.Click += async (s, e) => {
            try { await action(); } catch (Exception ex) { MessageBox.Show(ex.Message, "操作失败"); }
        };
        return button;
    }

    private string AccountDiscoveryState(string account)
    {
        var row = _accountRows.FirstOrDefault(value => value.Length > 0 && value[0] == account);
        if (row == null) return "未启动 · 未发现本机实例";
        if (row.Length > 2 && row[2] != "—") return "QQ 已登录 · 未由 Ivy 管理；请先在原实例退出";
        return "未启动 · 可启动独立实例";
    }

    private string BackendSummaryFor(string account, ManagedAccount runtime)
    {
        if (runtime != null && account == _activeManagedAccount)
        {
            if (_activeBridgeKind == "direct") return "直接 AI 服务";
            if (_activeBridgeKind == "astrbot") return "AstrBot 反向连接";
            if (_activeBridgeKind == "onebot") return "通用 OneBot 外部连接";
            if (_activeBridgeKind == "qqbridge") return "QQBridge 外部连接";
        }
        try
        {
            var direct = DirectPreference.Load(Profile, account);
            if (direct.Automatic) return "直接 AI · " + (direct.Model.Length > 0 ? direct.Model : direct.Provider);
            var bridge = BridgePreference.Load(Profile, account);
            if (bridge.Enabled)
                return bridge.Provider == "astrbot" ? "AstrBot" : bridge.Provider == "onebot" ? "通用 OneBot" : "QQBridge";
        }
        catch { return "配置待核对"; }
        return "未配置自动回复";
    }

    private async Task StartManagedAccountAsync(string account, bool activate)
    {
        if (_closing || _backupMode || _backupSwitching) return;
        if (!IsQqId(account))
        {
            _centerNotice.Text = "请输入有效的账号号码。";
            return;
        }

        if (activate && !HasSession)
        {
            _account.Text = account;
            LoadPolicyControls(account);
            LoadDirectControls(account);
        }
        _centerNotice.Text = "公开预览可查看账号配置。请从开发者页开启模拟演示，或选择客户端备用模式。";
        RefreshAccountCenter(true);
        await Task.FromResult(0);
    }

    private async Task ActivateManagedAccountAsync(string account, string page)
    {
        ManagedAccount runtime;
        if (!_managed.TryGetValue(account, out runtime) || runtime.Session == null)
        {
            if (page == "外部连接" && _session == null)
            {
                _account.Text = account;
                LoadPolicyControls(account);
                RefreshAccountCenter();
                Navigate(page);
                return;
            }
            _centerNotice.Text = "QQ " + account + " 尚未启动；请先点「启动」。";
            return;
        }
        if (_activeManagedAccount == account && ReferenceEquals(_session, runtime.Session))
        {
            if (!string.IsNullOrEmpty(page)) Navigate(page);
            return;
        }
        var previous = _session;
        _session = runtime.Session;
        if (previous != null && !ReferenceEquals(previous, runtime.Session)) previous.CloseSocket();
        _activeManagedAccount = account;
        _account.Text = account;
        _sessionQuota = runtime.Session.SendArmed;
        ResetView();
        _sessionAccount = account;
        _generation = runtime.Generation;
        _ready = runtime.Ready;
        _phase = runtime.Phase;
        _sessionQuota = AccountPolicy.Load(Profile, account).QuotaEnabled;
        LoadPolicyControls(account);
        _accountState = "当前操作账号：" + account + "。其他账号仍各自运行。";
        _bridgeFeedback = "";
        _centerNotice.Text = "已切换到 QQ " + account + "；其他账号保持原状。";
        UpdateControls();
        RefreshAccountCenter(true);
        try
        {
            if (!runtime.Session.Connected)
                await runtime.Session.ConnectAsync(ex => Post(() => {
                    if (ReferenceEquals(_session, runtime.Session)) Disconnect(runtime.Session,
                        ex == null ? "管理器关闭了 WebSocket" : ex.Message);
                }));
            _nextPoll = DateTime.MinValue;
        }
        catch (Exception ex)
        {
            runtime.Session.CloseSocket();
            _centerNotice.Text = "已切换；本地 WebSocket 暂未就绪：" + ex.Message;
        }
        if (!string.IsNullOrEmpty(page)) Navigate(page);
        RenderViews();
        UpdateControls();
    }

    private async Task EnsureActiveManagedConnectedAsync()
    {
        var session = _session;
        if (session == null || !(_activeManagedAccount.Length > 0) || session.Connected ||
            session.ConnectingOrConnected || session.Stopping || _closing ||
            DateTime.UtcNow < _nextManagedConnect) return;
        ManagedAccount runtime;
        if (!_managed.TryGetValue(_activeManagedAccount, out runtime) || runtime.Session != session) return;
        _nextManagedConnect = DateTime.UtcNow.AddSeconds(2);
        try
        {
            await session.ConnectAsync(ex => Post(() => {
                if (ReferenceEquals(_session, session)) Disconnect(session,
                    ex == null ? "管理器关闭了 WebSocket" : ex.Message);
            }));
            _nextPoll = DateTime.MinValue;
        }
        catch { session.CloseSocket(); /* manager may still be starting; retry from Pulse */ }
    }

    private async Task StopManagedAccountAsync(string account)
    {
        if (_centerBusy) return;
        ManagedAccount runtime;
        if (!_managed.TryGetValue(account, out runtime) || runtime.Session == null)
        {
            _centerNotice.Text = "QQ " + account + " 当前没有由 Ivy 管理的运行实例。";
            return;
        }
        _centerBusy = true;
        try
        {
            bool active = account == _activeManagedAccount;
            string issue;
            if (active)
            {
                // Reuse the active-session path so the visible UI, quota and
                // external-state flags are cleaned exactly as before.
                await StopAsync();
                issue = "";
                _managed.Remove(account);
                _activeManagedAccount = "";
                _session = null;
            }
            else
            {
                runtime.Phase = "正在停止";
                runtime.Updated = DateTime.Now;
                RefreshAccountCenter(true);
                issue = await runtime.Session.StopAsync();
                _managed.Remove(account);
                await RefreshAccountsAsync();
                if (issue.Length > 0) _centerNotice.Text = "停止 QQ " + account + " 有待核对：" + issue;
            }
            Log("信息", "账号中心", "已停止 QQ " + account + (issue.Length > 0 ? " · " + issue : "。"));
            _centerNotice.Text = issue.Length > 0 ? "停止 QQ " + account + " 有待核对：" + issue :
                "已停止 QQ " + account + "；其他账号不受影响。";
        }
        catch (Exception ex) { _centerNotice.Text = "停止失败：" + ex.Message; }
        finally
        {
            _centerBusy = false;
            RefreshAccountCenter(true);
            UpdateControls();
        }
    }

    private async Task ShowManagedDetailsAsync(string account)
    {
        ManagedAccount runtime;
        _managed.TryGetValue(account, out runtime);
        string details = "QQ 账号：" + account + Environment.NewLine +
            "运行状态：" + (runtime == null ? AccountDiscoveryState(account) :
                runtime.Error.Length > 0 ? "异常 · " + runtime.Error : runtime.Ready ? "已就绪" : runtime.Phase) +
            Environment.NewLine +
            "当前后端：" + (runtime == null ? "未启动" : runtime.Backend) + Environment.NewLine +
            "QQ PID：" + (runtime == null || runtime.QqPid == 0 ? "—" : runtime.QqPid.ToString()) + Environment.NewLine +
            "配置文件：policies\\" + account + "*.json" + Environment.NewLine +
            "说明：每个账号有独立队列、白名单、命令、资料库和外部连接配置。";
        MessageBox.Show(this, details, "账号详情 · " + account, MessageBoxButtons.OK, MessageBoxIcon.Information);
        if (runtime != null && runtime.Session != null && !runtime.Session.Stopping)
            await ActivateManagedAccountAsync(account, "账号中心");
    }

    private void OnManagedExit(string account, ViridisSession session, int code)
    {
        ManagedAccount runtime;
        if (!_managed.TryGetValue(account, out runtime) || runtime.Session != session) return;
        runtime.Ready = false;
        runtime.Phase = code == 0 ? "已停止" : "管理器退出（" + code + "）";
        runtime.Error = code == 0 ? "" : runtime.Phase;
        runtime.Updated = DateTime.Now;
        if (account == _activeManagedAccount && ReferenceEquals(_session, session) && !session.Stopping)
            Disconnect(session, runtime.Error.Length > 0 ? runtime.Error : "管理器已退出");
        RefreshAccountCenter(true);
    }

    private async Task StopAllManagedAsync()
    {
        var active = _activeManagedAccount;
        var sessions = _managed.Values
            .Where(value => value.Session != null && !value.Session.Stopping)
            .Select(value => value.Session).Distinct().ToArray();
        foreach (var session in sessions)
        {
            try { await session.StopAsync(); } catch { }
        }
        _managed.Clear();
        _activeManagedAccount = "";
        if (active.Length > 0) RefreshAccountCenter(true);
    }

    private void UpdateManagedFromFrame(ViridisSession session, Dictionary<string, object> frame, bool stderr)
    {
        ManagedAccount runtime = null;
        foreach (var item in _managed.Values)
            if (ReferenceEquals(item.Session, session)) { runtime = item; break; }
        if (runtime == null) return;
        string phase = Json.Value(frame, "phase");
        string stage = Json.Value(frame, "stage");
        string detail = Json.Value(frame, "reason");
        if (detail.Length == 0) detail = Json.Value(frame, "error");
        if (phase.Length > 0) runtime.Phase = phase;
        if (stage.Length > 0) runtime.Phase += " / " + stage;
        if (phase == "ready")
        {
            runtime.Ready = true;
            runtime.Error = "";
            runtime.Generation = Json.Value(frame, "generation");
        }
        else if (phase == "unavailable" || phase == "launcher-error" || stage == "error")
        {
            runtime.Ready = false;
            runtime.Error = detail.Length > 0 ? detail : phase;
        }
        else if (phase == "stopped" || phase == "stopping")
        {
            runtime.Ready = false;
        }
        int pid;
        if (int.TryParse(Json.Value(frame, "pid"), out pid) && pid > 0) runtime.QqPid = pid;
        if (phase == "ready" || phase == "unavailable" || phase == "launcher-error" || stage == "error")
            runtime.Backend = BackendSummaryFor(runtime.Account, runtime);
        runtime.Updated = DateTime.Now;
        // Targeted update: never rebuild the whole card page for a manager frame.
        RefreshAccountCard(runtime.Account);
    }
}
