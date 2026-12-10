using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    private static readonly string[] PolicyModes = { "all", "groups", "users", "both" };
    private AccountPolicy _activePolicy = new AccountPolicy();
    private bool _policySaving, _sessionQuota, _modeChanging;
    private bool _realAutoLoad, _realAutoSend;

    private void UpdateControls()
    {
        if (!_initialized || IsDisposed) return;
        bool live = HasSession;
        bool editable = !_busy && !_closing && !_modeChanging && !_bridgeSaving && !_startingBridge && !_checkingBridge && !_checkingComponents && !_policySaving && !_directBusy;
        _headerMode.Text = _backupMode ? "客户端备用模式" : Mock ? "模拟演示 · 无真实操作" : "公开预览";
        _headerMode.BackColor = Mock ? ColorTranslator.FromHtml("#FBE7B6") : Color.White;
        _headerMode.ForeColor = Mock ? Color.SaddleBrown : Accent;
        string name = _ready ? _sessionAccount + (_loginName.Length > 0 ? "  " + _loginName : "") : SelectedAccount;
        _headerAccount.Text = "当前账号 · " + (name.Length == 0 ? "未选择" : name);
        _headerTarget.Text = "当前会话 · " + (Target.Length == 0 ? "未选择" : (GroupTarget ? "群 " : "私聊 ") + Target);
        _headerState.Text = _phase + (_ready && !Mock ? _groupSendEnabled ? " · 可发送" : " · 只接收" : "");
        _headerState.ForeColor = _ready ? Accent : _phase.Contains("失败") ? Danger : Muted;
        _statusBar.Text = _lastIssue.Length > 0 ? _lastIssue :
            _ready ? _budgetText + (_activePolicy.Enabled ? "  ·  白名单已启用" : "") :
            "先在「账号中心」启动并选择 QQ 账号。";
        _statusBar.ForeColor = _lastIssue.Length > 0 ? Danger : Muted;
        _accountNotice.Text = _accountState;
        _account.Enabled = editable && !live;
        _refresh.Enabled = editable && !_discovering;
        _start.Text = Mock ? "加载演示账号" : "加载并连接 QQ";
        _start.Enabled = editable && !_backupMode && !_backupSwitching && !live && !_discovering && IsQqId(SelectedAccount);
        _stop.Enabled = _reconnect.Enabled = editable && live && !_discovering;
        _qqPath.Enabled = _browse.Enabled = editable && !live && !_checking && !Mock;
        _allowSending.Enabled = editable && !Mock && !live;
        _checkConfig.Enabled = !_checking && !_closing;
        _contactRefresh.Enabled = _ready && !_loadingLists && !_closing;
        _manualTarget.Enabled = _ready && editable;
        _taskRefresh.Enabled = _ready && !_queryingTasks && !_closing;
        _taskCancel.Enabled = _ready && !_cancelling && !_closing && HasQueuedSelection();
        UpdateBridgeControls(editable && !_backupMode && !_backupSwitching, live);
        UpdateDirectControls(editable);
        _demoToggle.Text = Mock ? "退出模拟演示" : "开启模拟演示";
        _demoToggle.Enabled = editable && !_backupMode && !_backupSwitching && !_discovering && (!live || Mock);
        _demoSend.Enabled = Mock && editable && CanCompose();
        _demoNotice.Text = Mock ? "模拟演示已开启。当前只使用演示账号和会话。" :
            live ? "请先停止当前会话，再开启模拟演示。" : "当前为公开预览。开启模拟演示后使用独立测试数据。";
        UpdatePolicyControls();
        UpdateMessageActions();
        UpdateAutomationControls();
        UpdateSimpleControls(editable, live);
        UpdateBackupControls();
        if (_activePage == "总览") RefreshHome();
        if (_activePage == "开发者") RenderDiagnostics();
    }

    private void LoadSettings()
    {
        var perAccount = IsQqId(_requestedAccount) ? Path.Combine(Profile, "ui-settings-" + _requestedAccount + ".json") : "";
        var file = perAccount.Length > 0 && File.Exists(perAccount) ? perAccount : Path.Combine(Profile, "ui-settings.json");
        if (!File.Exists(file)) return;
        try
        {
            var saved = AccountPolicy.ReadObject(file);
            string path = Json.Value(saved, "qqPath");
            string account = Json.Value(saved, "account");
            _loadingSettings = true;
            if (path.Length > 0) _qqPath.Text = path;
            if (IsQqId(account)) _account.Text = account;
            _autoLoad.Checked = !Mock && IsQqId(account) && Json.Flag(saved, "autoLoad");
            _autoSend.Checked = _autoLoad.Checked && Json.Flag(saved, "autoSend");
        }
        catch (Exception ex)
        {
            _settingsNotice.Text = "首选项读取失败，已使用默认设置。";
            Error("设置", ex.Message);
        }
        finally { _loadingSettings = false; }
    }

    private async Task SaveSettingsAsync()
    {
        if (_saving || _closing || _modeChanging) return;
        if (_autoLoad.Checked && !IsQqId(SelectedAccount))
        {
            _settingsNotice.Text = "请在「账号中心」选择要自动连接的 QQ。";
            return;
        }
        _saving = true;
        _settingsNotice.Text = "正在保存…";
        string generic = Path.Combine(Profile, "ui-settings.json");
        string file = IsQqId(SelectedAccount) ? Path.Combine(Profile, "ui-settings-" + SelectedAccount + ".json") : generic;
        var values = new Dictionary<string, object> {
            { "account", IsQqId(SelectedAccount) ? SelectedAccount : "" }, { "qqPath", _qqPath.Text.Trim() },
            { "autoLoad", !Mock && _autoLoad.Checked }, { "autoSend", !Mock && _autoLoad.Checked && _autoSend.Checked }
        };
        try
        {
            string body = Json.Serialize(values);
            await Task.Run(() =>
            {
                ViridisSession.WriteAtomic(file, body);
                // A window opened without --account still needs the last
                // selected account to be discoverable after a restart.
                if (!string.Equals(file, generic, StringComparison.OrdinalIgnoreCase))
                    ViridisSession.WriteAtomic(generic, body);
            });
            _settingsNotice.Text = "已保存常用设置。";
            Log("成功", "设置", "已保存本地首选项");
        }
        catch (Exception ex) { _settingsNotice.Text = "保存失败：" + ex.Message; Error("设置", ex.Message); }
        finally { _saving = false; UpdateControls(); }
    }

    private void LoadPolicyControls(string account)
    {
        if (_policyMode == null) return;
        AccountPolicy policy = new AccountPolicy();
        _policyNotice.Text = "";
        if (IsQqId(account))
        {
            try
            {
                policy = AccountPolicy.Load(Profile, account);
                _policyNotice.Text = "已读取本账号规则 · 群 " + policy.Groups.Count + " 个 / 个人 " + policy.Users.Count + " 个";
            }
            catch (Exception ex)
            {
                // An unreadable allowlist prevents real startup until repaired.
                policy = new AccountPolicy { Enabled = true, Mode = "both" };
                _policyNotice.Text = "无法读取规则：" + ex.Message;
                Error("白名单", ex.Message);
            }
        }
        _activePolicy = policy;
        _policyMode.SelectedIndex = Math.Max(0, Array.IndexOf(PolicyModes, policy.Mode));
        _accessGroups.Text = string.Join(Environment.NewLine, policy.Groups);
        _accessUsers.Text = string.Join(Environment.NewLine, policy.Users);
        _quotaEnabled.Checked = policy.QuotaEnabled;
        _quotaLimit.Value = policy.QuotaLimit;
        if (_commandAdmins != null) {
            _commandAdmins.Text = string.Join(Environment.NewLine, policy.Admins);
            _commandAdminOnly.Checked = policy.AdminOnly;
            _commandMemberAdd.Checked = policy.AllowMemberAdd;
            _commandMemberLibrary.Checked = policy.AllowMemberLibrary;
        }
        LoadPreferencesForAccount();
        LoadDirectControls(account);
        UpdatePolicyControls();
    }

    private void UpdatePolicyControls()
    {
        if (!_initialized || _policyMode == null) return;
        bool account = IsQqId(SelectedAccount);
        bool canEdit = account && !_closing && !_busy && !_policySaving && !_modeChanging &&
            (_session == null || _session.Connected && !_session.Disconnected);
        _policyAccount.Text = account ? "规则账号 · QQ " + SelectedAccount +
            (_ready ? " · 当前会话" : " · 下次连接使用") : "先在「账号中心」启动并选择一个 QQ 账号。";
        int mode = _policyMode.SelectedIndex;
        _policyMode.Enabled = canEdit;
        _accessGroups.Enabled = canEdit && (mode == 1 || mode == 3);
        _accessUsers.Enabled = canEdit && (mode == 2 || mode == 3);
        _quotaEnabled.Enabled = canEdit;
        _quotaLimit.Enabled = canEdit && _quotaEnabled.Checked;
        _policySave.Enabled = canEdit;
        _policySave.Text = HasSession ? "保存并应用" : "保存白名单";
        if (_commandAdmins != null) {
            _commandAdmins.Enabled = canEdit;
            _commandAdminOnly.Enabled = _commandMemberAdd.Enabled = _commandMemberLibrary.Enabled = canEdit;
            _commandSave.Enabled = canEdit;
            _commandAccount.Text = account ? "命令策略 · QQ " + SelectedAccount +
                (_ready ? " · 当前会话" : " · 下次连接使用") : "先在「账号中心」启动并选择一个 QQ 账号。";
        }
    }

    private void SetActivePolicy(Dictionary<string, object> reply)
    {
        ApplyActivePolicy(AccountPolicy.FromManager(reply));
    }

    private void ApplyActivePolicy(AccountPolicy policy)
    {
        _activePolicy = policy;
        _chatEntries.RemoveAll(item => !policy.Allows(item.Group, item.Target));
        _eventsDirty = _rawDirty = true;
        if (Target.Length > 0 && !policy.Allows(GroupTarget, Target)) ClearAttachments();
    }

    private async Task SavePolicyAsync()
    {
        string account = SelectedAccount;
        if (_policySaving || _closing || !IsQqId(account)) return;
        var session = _session;
        if (session != null && (!session.Connected || session.Account != account)) return;
        int mode = _policyMode.SelectedIndex;
        var policy = new AccountPolicy { Enabled = mode > 0, Mode = PolicyModes[mode],
            QuotaEnabled = _quotaEnabled.Checked, QuotaLimit = Decimal.ToInt32(_quotaLimit.Value) };
        try
        {
            if (mode == 0 || mode == 1 || mode == 3) policy.Groups = AccountPolicy.ParseIds(_accessGroups.Text, true);
            if (mode == 0 || mode == 2 || mode == 3) policy.Users = AccountPolicy.ParseIds(_accessUsers.Text, false);
            policy.Admins = AccountPolicy.ParseIds(_commandAdmins.Text, false);
            policy.AdminOnly = _commandAdminOnly.Checked;
            policy.AllowMemberAdd = _commandMemberAdd.Checked;
            policy.AllowMemberLibrary = _commandMemberLibrary.Checked;
        }
        catch (InvalidDataException ex) { _policyNotice.Text = ex.Message; if (_commandNotice != null) _commandNotice.Text = ex.Message; return; }

        _policySaving = true;
        _policyNotice.Text = "正在保存白名单…";
        UpdateControls();
        string profile = Profile;
        try
        {
            if (session != null)
            {
                var parameters = new Dictionary<string, object> {
                    { "account", account }, { "policy", policy.AccessRecord() },
                    { "quota", policy.QuotaPreference() }, { "view_mode", policy.Mode }
                };
                var reply = await session.ActionAsync("set_access_policy", parameters);
                Json.RequireSuccess(reply);
                var data = Json.Child(reply, "data");
                if (!Json.Flag(data, "persisted") || Json.Value(data, "account") != account)
                    throw new InvalidDataException("管理器未确认规则持久化。");
                if (!Current(session)) return;
                var commandReply = await session.ActionAsync("set_command_policy", policy.CommandRecord());
                Json.RequireSuccess(commandReply);
                if (!Current(session)) return;
                SetActivePolicy(data);
                _policyNotice.Text = "已保存并应用。撤销排队任务 " + Json.Value(data, "revoked") + " 项。额度下次连接生效。";
                if (_commandNotice != null) _commandNotice.Text = "命令策略已保存并应用。";
            }
            else
            {
                var path = AccountPolicy.PathFor(profile, account);
                var commandPath = AccountPolicy.CommandFileFor(profile, account);
                await Task.Run(() => {
                    ViridisSession.WriteAtomic(path, Json.Serialize(policy.FileRecord(account)));
                    var command = policy.CommandRecord();
                    command["account"] = account;
                    ViridisSession.WriteAtomic(commandPath, Json.Serialize(command));
                });
                ApplyActivePolicy(policy);
                _policyNotice.Text = Mock ? "MOCK 规则已保存到演示配置。" : "已保存此账号的规则，下次连接生效。";
                if (_commandNotice != null) _commandNotice.Text = "命令策略已保存，下次连接生效。";
            }
            Log("成功", "白名单", "已保存 QQ " + account + " 的规则");
            if (_lastIssue.StartsWith("白名单 · ", StringComparison.Ordinal)) _lastIssue = "";
        }
        catch (Exception ex) { _policyNotice.Text = "保存未确认：" + ex.Message; Error("白名单", ex.Message); }
        finally { _policySaving = false; UpdateControls(); RenderViews(); }
    }

    private async Task SwitchDemoAsync(bool enable)
    {
        if (_activePage != "开发者" || _modeChanging || _busy || _closing || _discovering || _saving ||
            _policySaving || _bridgeSaving || _checkingBridge || (HasSession && !Mock) || Mock == enable) return;
        _modeChanging = true;
        UpdateControls();
        try
        {
            if (Mock && HasSession) await StopAsync();
            try { await _logWrite; } catch (IOException) { }
            await FlushLogAsync();
            if (_closing) return;
            if (Mock) _mockAccount = SelectedAccount;
            else
            {
                _realAccount = SelectedAccount;
                _realAutoLoad = _autoLoad.Checked;
                _realAutoSend = _autoSend.Checked;
            }
            _demo = enable;
            _logEntries.Clear();
            _logBuffer.Clear();
            _shownLogs = new string[0][];
            _logs.SetRows(_shownLogs);
            _logsDirty = true;
            _accountRows = new string[0][];
            _account.Text = Mock ? _mockAccount : _realAccount;
            _allowSending.Checked = !Mock;
            _autoLoad.Checked = !Mock && _realAutoLoad;
            _autoSend.Checked = !Mock && _realAutoSend;
            _phase = "未连接";
            _lastIssue = _environmentReport = _bridgeFeedback = "";
            _lastProbe = default(DateTime);
            _accountState = Mock ? "刷新并选择演示账号。" : "刷新本机账号，或输入已知的 QQ 号。";
            _developerResult.Clear();
            _rawDetail.Clear();
            RenderAccounts();
            LoadPolicyControls(SelectedAccount);
            ResetView();
            Log("信息", "ameki", Mock ? "已主动开启模拟演示" : "返回公开预览");
        }
        catch (Exception ex) { Error("运行模式", ex.Message); }
        finally { _modeChanging = false; UpdateControls(); RenderViews(); }
    }

    private async Task RunDeveloperQueryAsync()
    {
        if (Mock || !Current(_session))
        {
            _developerResult.Text = "连接真实会话后可执行这里的只读接口查询。";
            return;
        }
        var session = _session;
        _developerResult.Text = "查询中…";
        try
        {
            var reply = await session.ActionAsync(_queryChoice.Text, timeoutMs: 25000);
            if (Current(session)) _developerResult.Text = Json.Serialize(reply);
        }
        catch (Exception ex) { if (Current(session)) _developerResult.Text = ex.Message; }
    }
}
