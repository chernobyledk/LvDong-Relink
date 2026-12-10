using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    private bool _simpleMode;
    private Font _simpleFont;
    private Button _modeToggle, _simpleConnect, _simpleRefresh;
    private ComboBox _simpleAccounts;
    private Label _simpleConnection;
    private Control _simpleControls;
    private TableLayoutPanel _workspaceLayout, _workspaceColumns, _conversationLayout, _sendLayout;

    private string LayoutSetting { get { return Path.Combine(_profileRoot, "layout.json"); } }

    private Control BuildSimpleControls()
    {
        _simpleFont = new Font(Font.FontFamily, 13F);
        FormClosed += (s, e) => _simpleFont.Dispose();
        var panel = Stack(48, 28);
        panel.BackColor = Color.White;
        panel.Margin = new Padding(0, 0, 0, 8);
        panel.Padding = new Padding(8, 0, 7, 0);
        var row = Grid(97, -1, 92, 145);
        var caption = Notice("QQ 账号");
        caption.Font = _simpleFont;
        _simpleAccounts = Choice("简易模式 · 选择 QQ 账号", 0, "请选择 QQ 账号");
        _simpleAccounts.Dock = DockStyle.Fill;
        _simpleAccounts.Font = _simpleFont;
        _simpleAccounts.SelectionChangeCommitted += (s, e) => {
            if (_simpleAccounts.SelectedIndex > 0 && _account.Enabled) _account.Text = _simpleAccounts.Text;
        };
        _simpleRefresh = Button("找账号", 85, async (s, e) => await RefreshAccountsAsync());
        _simpleConnect = Button("一键连接", 138, async (s, e) => {
            if (HasSession) await RunLifecycleAsync(true, false);
            else if (!Mock && _bridgePreference.Enabled) await ConnectExternalBridgeAsync(true);
            else await RunLifecycleAsync(false, true);
        }, true);
        _simpleRefresh.Height = _simpleConnect.Height = 42;
        _simpleRefresh.Font = _simpleConnect.Font = _simpleFont;
        row.Controls.Add(caption, 0, 0);
        row.Controls.Add(_simpleAccounts, 1, 0);
        row.Controls.Add(_simpleRefresh, 2, 0);
        row.Controls.Add(_simpleConnect, 3, 0);
        _simpleConnection = Notice();
        panel.Controls.Add(row, 0, 0);
        panel.Controls.Add(_simpleConnection, 0, 1);
        _simpleControls = panel;
        return panel;
    }

    private void LoadSimpleMode()
    {
        try
        {
            if (File.Exists(LayoutSetting)) _simpleMode = Json.Flag(AccountPolicy.ReadObject(LayoutSetting), "simpleMode");
        }
        catch (Exception ex) { Error("界面设置", ex.Message); }
        ApplySimpleMode();
        RefreshSimpleAccounts();
    }

    private void ToggleSimpleMode()
    {
        _simpleMode = !_simpleMode;
        ApplySimpleMode();
        try { ViridisSession.WriteAtomic(LayoutSetting, _simpleMode ? "{\"simpleMode\":true}" : "{\"simpleMode\":false}"); }
        catch (Exception ex) { Error("界面设置", ex.Message); }
    }

    private void ApplySimpleMode()
    {
        SuspendLayout();
        try
        {
            float scale = DeviceDpi / 96F;
            _modeToggle.Text = _simpleMode ? "标准模式" : "简易模式";
            _simpleControls.Visible = _simpleMode;
            _workspaceLayout.RowStyles[1].Height = _simpleMode ? (float)Math.Ceiling(scale * 85) : 0;
            _navigation["发送任务"].Visible = _navigation["常用设置"].Visible = _navigation["开发者"].Visible = !_simpleMode;
            _contacts.Font = _timeline.Font = _message.Font = _send.Font = _simpleMode ? _simpleFont : Font;
            _workspaceColumns.ColumnStyles[0].Width = (float)Math.Ceiling(scale * (_simpleMode ? 278 : 220));
            _contacts.Columns[1].MinimumWidth = (int)Math.Ceiling(scale * (_simpleMode ? 118 : 90));
            _timeline.Columns[0].MinimumWidth = (int)Math.Ceiling(scale * (_simpleMode ? 98 : 77));
            _send.Height = (int)Math.Ceiling(scale * (_simpleMode ? 43 : 31));
            _send.Width = (int)Math.Ceiling(scale * (_simpleMode ? 109 : 96));
            _sendLayout.ColumnStyles[1].Width = (float)Math.Ceiling(scale * (_simpleMode ? 115 : 101));
            _conversationLayout.RowStyles[6].Height = (float)Math.Ceiling(scale * (_simpleMode ? 49 : 38));
            if (_simpleMode && _activePage != "会话") Navigate("会话");
        }
        finally { ResumeLayout(true); }
        UpdateSimpleControls(_account.Enabled || _stop.Enabled, HasSession);
    }

    private void RefreshSimpleAccounts()
    {
        var accounts = _accountRows.Select(row => row[0]).Concat(new[] { SelectedAccount }).Where(IsQqId).Distinct().ToArray();
        _simpleAccounts.BeginUpdate();
        try
        {
            _simpleAccounts.Items.Clear();
            _simpleAccounts.Items.Add("请选择 QQ 账号");
            _simpleAccounts.Items.AddRange(accounts);
            _simpleAccounts.SelectedIndex = Array.IndexOf(accounts, SelectedAccount) + 1;
        }
        finally { _simpleAccounts.EndUpdate(); }
    }

    private void UpdateSimpleControls(bool editable, bool live)
    {
        if (!_simpleMode) return;
        _simpleAccounts.Enabled = _account.Enabled;
        _simpleRefresh.Enabled = _refresh.Enabled && !live;
        _simpleConnect.Enabled = editable && !_discovering && (live || IsQqId(SelectedAccount));
        _simpleConnect.Text = live ? "断开 QQ" : "一键连接";
        _simpleConnection.Text = _lastIssue.Length > 0 ? _lastIssue : _phase + "  ·  " + BridgeSummary();
        _simpleConnection.ForeColor = _lastIssue.Length > 0 ? Danger : Muted;
    }
}
