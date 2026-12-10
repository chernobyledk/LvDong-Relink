using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    // One account is owned by one UI process and one manager child. The
    // dashboard only exchanges status/stop requests with other processes; it
    // never reaches into their manager, queue or bridge.
    private TextBox _multiAccount;
    private ReadOnlyTable _multiAccounts;
    private Button _multiStart, _multiStop, _multiRefresh;
    private Label _multiNotice;

    private Control BuildMultiAccount()
    {
        var page = Stack(39, 41, 35, -1);
        page.Controls.Add(Title("多账号"), 0, 0);
        var bar = Row();
        _multiAccount = Input("QQ 账号", 160);
        _multiAccount.MaxLength = 10;
        _multiStart = Button("打开并启动", 109, async (s, e) => await StartManagedAccountAsync(), true);
        _multiStop = Button("停止账号", 91, async (s, e) => await StopManagedAccountAsync());
        _multiRefresh = Button("刷新状态", 91, (s, e) => { RefreshRuntimes(); });
        bar.Controls.AddRange(new Control[] { Tag("账号", 53), _multiAccount, _multiStart, _multiStop, _multiRefresh });
        page.Controls.Add(bar, 0, 1);
        _multiNotice = Notice();
        page.Controls.Add(_multiNotice, 0, 2);
        _multiAccounts = new ReadOnlyTable("QQ 账号", "运行状态", "UI PID", "QQ PID", "更新时间") {
            AccessibleName = "多账号运行状态" };
        _multiAccounts.Columns[1].FillWeight = 150;
        _multiAccounts.Columns[4].FillWeight = 110;
        page.Controls.Add(_multiAccounts, 0, 3);
        return page;
    }

    private string RuntimeAccount
    {
        get
        {
            if (IsQqId(_sessionAccount)) return _sessionAccount;
            if (_session != null && IsQqId(_session.Account)) return _session.Account;
            if (IsQqId(SelectedAccount)) return SelectedAccount;
            return IsQqId(_requestedAccount) ? _requestedAccount : "";
        }
    }
    private string RuntimeDirectory { get { return Path.Combine(_profileRoot, "runtimes"); } }
    private string RuntimeFile(string account) { return Path.Combine(RuntimeDirectory, account + ".json"); }
    private string StopFile(string account) { return Path.Combine(RuntimeDirectory, account + ".stop"); }

    private void WriteRuntimeStatus()
    {
        if (_qaProfile || Mock) return;
        string account = RuntimeAccount;
        if (!IsQqId(account)) return;
        var session = _session;
        bool connected = session != null && session.Connected;
        int qqPid = session != null ? session.QqPid : 0;
        string signature = string.Join("|", account, _phase, _ready, session != null,
            connected, qqPid, _generation);
        if (signature == _lastRuntimeSignature && DateTime.UtcNow < _nextRuntimeWrite) return;
        _lastRuntimeSignature = signature;
        _nextRuntimeWrite = DateTime.UtcNow.AddSeconds(1.5);
        var value = new Dictionary<string, object> {
            { "schema", 1 }, { "account", account }, { "phase", _phase }, { "ready", _ready },
            { "session", session != null }, { "connected", connected },
            { "uiPid", Process.GetCurrentProcess().Id }, { "qqPid", qqPid },
            { "generation", _generation }, { "sendArmed", _allowSending.Checked },
            { "version", ReleaseName }, { "updatedAt", DateTime.UtcNow.ToString("o") }
        };
        try
        {
            Directory.CreateDirectory(RuntimeDirectory);
            ViridisSession.WriteAtomic(RuntimeFile(account), Json.Serialize(value));
        }
        catch { }
    }

    private async Task HandleStopRequestAsync()
    {
        if (_handlingStopRequest || _closing) return;
        string account = RuntimeAccount;
        if (!IsQqId(account)) return;
        var file = StopFile(account);
        if (!File.Exists(file)) return;
        _handlingStopRequest = true;
        try
        {
            bool fresh = false;
            try
            {
                var request = Json.Object(Json.Parse(File.ReadAllText(file)));
                DateTime requested;
                fresh = DateTime.TryParse(Json.Value(request, "requestedAt"), out requested) &&
                    Math.Abs((DateTime.UtcNow - requested.ToUniversalTime()).TotalSeconds) < 60;
            }
            catch { }
            try { File.Delete(file); } catch { }
            if (fresh && (_session != null || _mockActive))
                await RunLifecycleAsync(true, false);
        }
        finally { _handlingStopRequest = false; }
    }

    private void RefreshRuntimes()
    {
        if (_multiAccounts == null) return;
        var rows = new List<string[]>();
        try
        {
            Directory.CreateDirectory(RuntimeDirectory);
            foreach (var file in Directory.GetFiles(RuntimeDirectory, "*.json"))
            {
                try
                {
                    var value = Json.Object(Json.Parse(File.ReadAllText(file)));
                    string account = Json.Value(value, "account");
                    if (!IsQqId(account)) continue;
                    int uiPid;
                    int.TryParse(Json.Value(value, "uiPid"), out uiPid);
                    bool alive = false;
                    if (uiPid > 0)
                    {
                        try { using (var process = Process.GetProcessById(uiPid)) alive = !process.HasExited; }
                        catch { alive = false; }
                    }
                    string phase = Json.Value(value, "phase");
                    bool ready = Json.Flag(value, "ready");
                    string state = alive ? (ready ? "运行中 · 已就绪" : "运行中 · " + (phase.Length > 0 ? phase : "连接中")) :
                        "已退出 · 残留状态";
                    rows.Add(new[] { account, state, uiPid > 0 ? uiPid.ToString() : "—",
                        Json.Value(value, "qqPid"), Json.Value(value, "updatedAt") });
                }
                catch { }
            }
        }
        catch { }
        rows = rows.OrderBy(row => row[0]).ToList();
        _multiAccounts.SetRows(rows);
        _multiNotice.Text = rows.Count == 0 ? "暂无运行实例。输入账号后打开新窗口，或在本窗口启动。"
            : "共 " + rows.Count + " 个账号运行状态；每个账号独立进程和队列。";
        if (_multiAccount != null && _multiAccount.TextLength == 0 && IsQqId(SelectedAccount))
            _multiAccount.Text = SelectedAccount;
    }

    private async Task StartManagedAccountAsync()
    {
        string account = _multiAccount != null ? _multiAccount.Text.Trim() : SelectedAccount;
        if (!IsQqId(account))
        {
            _multiNotice.Text = "请输入有效 QQ 账号。";
            return;
        }
        if (account == SelectedAccount && _session == null && !_mockActive)
        {
            _account.Text = account;
            await RunLifecycleAsync(false, true);
            RefreshRuntimes();
            return;
        }
        try
        {
            string arguments = "--account " + account + " --auto-start";
            Process.Start(new ProcessStartInfo {
                FileName = Application.ExecutablePath, Arguments = arguments,
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory, UseShellExecute = true
            });
            _multiNotice.Text = "已打开账号 " + account + " 的独立窗口；请在窗口中确认登录状态。";
        }
        catch (Exception ex) { _multiNotice.Text = "打开账号窗口失败：" + ex.Message; }
        RefreshRuntimes();
    }

    private async Task StopManagedAccountAsync()
    {
        string account = _multiAccount != null ? _multiAccount.Text.Trim() : SelectedAccount;
        if (!IsQqId(account))
        {
            _multiNotice.Text = "请输入有效 QQ 账号。";
            return;
        }
        if (account == SelectedAccount && (_session != null || _mockActive))
        {
            await RunLifecycleAsync(true, false);
            RefreshRuntimes();
            return;
        }
        try
        {
            Directory.CreateDirectory(RuntimeDirectory);
            ViridisSession.WriteAtomic(StopFile(account), Json.Serialize(new Dictionary<string, object> {
                { "account", account }, { "requestedAt", DateTime.UtcNow.ToString("o") },
                { "from", Process.GetCurrentProcess().Id }
            }));
            _multiNotice.Text = "已向账号 " + account + " 的独立实例发送停止请求；它只停止该账号。";
        }
        catch (Exception ex) { _multiNotice.Text = "停止请求失败：" + ex.Message; }
        RefreshRuntimes();
    }
}
