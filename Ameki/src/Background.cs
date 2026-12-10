using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    private EventWaitHandle _showRequest;
    private NotifyIcon _tray;
    private ToolStripMenuItem _trayAutomation, _trayStatus;
    private Button _automationToggle;
    private CheckBox _autoLoad, _autoSend;
    private bool _exitRequested, _automationPaused, _settingAutomation, _loadingSettings;
    private bool _qaRelay;

    private void InitializeTray(EventWaitHandle showRequest)
    {
        _showRequest = showRequest;
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开控制台", null, (s, e) => OpenConsole());
        _trayStatus = new ToolStripMenuItem { Enabled = false };
        menu.Items.Add(_trayStatus);
        menu.Items.Add(new ToolStripSeparator());
        _trayAutomation = new ToolStripMenuItem("暂停桥接自动化");
        _trayAutomation.Click += async (s, e) => await ToggleAutomationAsync();
        menu.Items.Add(_trayAutomation);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("完全退出 LvDong Relink", null, (s, e) => ExitConsole());
        _tray = new NotifyIcon { Icon = Icon, Text = "LvDong Relink", ContextMenuStrip = menu };
        _tray.DoubleClick += (s, e) => OpenConsole();
        FormClosed += (s, e) => { _tray.Dispose(); menu.Dispose(); };
    }

    private void MoveToTray()
    {
        if (_closing) return;
        _tray.Visible = true;
        Hide();
    }

    private void OpenConsole()
    {
        if (_closing) return;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        _tray.Visible = false;
        Activate();
        UpdateControls();
        RenderViews();
    }

    private void ExitConsole()
    {
        if (_backupRequest != null) _backupRequest.Cancel();
        _exitRequested = true;
        Close();
    }

    private void UpdateAutomationControls()
    {
        if (_tray == null) return;
        string label = _automationPaused ? "继续桥接自动化" : "暂停桥接自动化";
        bool canToggle = !_settingAutomation && !_closing && _ready && _session != null && _session.BridgeEnabled;
        _automationToggle.Enabled = _trayAutomation.Enabled = canToggle;
        _automationToggle.Text = _trayAutomation.Text = label;
        _trayStatus.Text = (Mock ? "模拟 · " : "") + (_ready ? "QQ 已就绪 · " : _phase + " · ") + BridgeSummary();
        _tray.Text = "LvDong Relink · " + (Mock ? "模拟演示" : _automationPaused ? "桥接已暂停" : _ready ? "连接运行中" : "未连接");
        _autoLoad.Enabled = _autoSend.Enabled = !Mock && !_closing && !_saving;
        _autoSend.Enabled = _autoSend.Enabled && _autoLoad.Checked;
    }

    private string BridgeSummary()
    {
        if (_startingBridge) return "外部连接启动中";
        if (!_ready || _session == null || !_session.BridgeEnabled) return "外部连接未启用";
        if (_automationPaused) return "自动化已暂停";
        if (_activeBridgeKind == "direct") return "直接处理运行中";
        if (_activeBridgeKind == "astrbot")
            return _reverseState == "connected" ? "AstrBot 已连接" : "AstrBot 等待连接";
        return ForwardBridgeName + (_bridgeClients > 0 ? " 已连接" : " 等待连接");
    }

    private async Task ToggleAutomationAsync()
    {
        var session = _session;
        if (_settingAutomation || !_ready || !Current(session) || !session.BridgeEnabled) return;
        _settingAutomation = true;
        UpdateControls();
        try
        {
            var reply = await session.ActionAsync("set_bridge_automation", new Dictionary<string, object> {
                { "paused", !_automationPaused }, { "self_id", session.Account }, { "relink_generation", _generation }
            });
            Json.RequireSuccess(reply);
            if (!Current(session)) return;
            var data = Json.Child(reply, "data");
            _automationPaused = Json.Flag(data, "paused");
            _bridgeFeedback = _automationPaused ?
                "桥接自动化已暂停。桌面仍可手动操作。已撤销排队任务 " + Json.Value(data, "revoked") + " 个。" :
                "桥接自动化已继续，处理此后的新事件。";
            _bridgeCheckFailed = false;
            Log("信息", "外部连接", _automationPaused ? "已暂停桥接自动化" : "已继续桥接自动化");
        }
        catch (Exception)
        {
            if (Current(session))
            {
                _bridgeFeedback = "暂未确认暂停或继续，请查看连接状态后重试。";
                _bridgeCheckFailed = true;
            }
        }
        finally { _settingAutomation = false; UpdateControls(); }
    }

    private async Task AutoLoadAsync()
    {
        bool launch = !_qaProfile && _autoLoad.Checked && IsQqId(SelectedAccount);
        string account = SelectedAccount;
        await RefreshAccountsAsync();
        if (!launch || _closing || account != SelectedAccount || !_autoLoad.Checked || HasSession || _busy ||
            _lastProbe == default(DateTime)) return;
        _allowSending.Checked = _autoSend.Checked;
        await RunLifecycleAsync(false, true);
    }

    private async Task StartQaRelayAsync()
    {
        if (!_qaProfile || _activePage != "开发者" || HasSession || _modeChanging || _busy || _closing) return;
        if (!Mock) await SwitchDemoAsync(true);
        if (!Mock || HasSession || _closing) return;
        _account.Text = "10001";
        _busy = true;
        bool failed = false;
        try
        {
            _bridgePreference = new BridgePreference { Enabled = true, Port = 0, Token = Guid.NewGuid().ToString("N") };
            var session = new ViridisSession(SelectedAccount, "", true, _bridgePreference, qaRelay: true);
            _bridgePreference.Port = session.Port;
            _bridgePort.Value = session.Port;
            _qaRelay = true;
            _session = session;
            _phase = "等待模拟回环";
            string file = Path.Combine(Profile, "qa-bridge.json");
            await Task.Run(() => session.WriteQaBridgeConfig(file));
            if (!_closing)
                session.Start(_node, Path.Combine(_viridis, "tests", "desktop-bridge-fixture.mjs"), file,
                    (frame, line, stderr) => ManagerReport(session, frame, line, stderr),
                    code => Post(() => Disconnect(session, "模拟回环已结束 · " + code)));
        }
        catch (Exception ex)
        {
            Error("模拟回环", ex.Message);
            failed = true;
        }
        finally { _busy = false; UpdateControls(); }
        if (failed && HasSession) await RunLifecycleAsync(true, false);
    }
}
