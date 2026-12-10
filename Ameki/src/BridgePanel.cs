using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    private BridgePreference _bridgePreference = new BridgePreference();
    private bool _bridgeSaving, _readingBridge, _checkingBridge, _loadingBridge, _bridgeCheckFailed, _startingBridge;
    private Task _bridgeStartup = Task.FromResult(0);
    private int _bridgeClients, _activeBridgePort;
    private string _bridgeFeedback = "", _bridgeHealthError = "", _reverseState = "";
    private string _activeBridgeKind = "", _astrConfig = "", _astrInstance = "", _astrAccount = "", _chosenAstrRoot = "";
    private ComboBox _bridgeKind;
    private CheckBox _bridgeAuto;
    private NumericUpDown _bridgePort;
    private Button _saveBridge, _checkBridge, _connectBridge, _chooseBridge, _modelSetup, _disconnectBridge, _copyBridge;
    private Label _bridgeAccount, _bridgeStatus, _bridgeAddresses, _bridgeResult, _bridgeLocation;
    private QqBridgeInstallation _qqBridgeInstall;
    private QqBridgeInstallation _qqRuntime;
    private string _qqConsoleAccount = "";
    private string _ownedBridgeHome = "";
    private bool _checkingComponents;
    private Button _scanComponents, _retryBridge, _configureDsh;
    private TabControl _externalTabs;
    private TabPage _settingsTab, _qqConsoleTab, _astrConsoleTab;
    private AstrBotInstallation _astrInstall;
    private AstrBotEndpoint _astrEndpoint;
    private Process _ownedBridge;
    private string _ownedBridgeKind = "", _ownedBridgeAccount = "";

    private bool SelectingAstr { get { return _bridgeKind.SelectedIndex == 1; } }
    private bool SelectingGeneric { get { return _bridgeKind.SelectedIndex == 2; } }
    private string ForwardBridgeName { get { return _activeBridgeKind == "onebot" ? "通用 OneBot" : "QQBridge"; } }
    private string ManagedAstrProfile { get { return Path.Combine(Profile, "astrbot", SelectedAccount); } }

    private Control BuildBridge()
    {
        var tabs = new TabControl { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var settings = BuildBridgeSettings();
        var scroll = settings as ScrollableControl;
        if (scroll != null) scroll.AutoScroll = true;
        _settingsTab = DevTab("连接设置", settings);
        tabs.TabPages.Add(_settingsTab);
        _qqConsolePage = BuildComponentConsole(false);
        _astrConsolePage = BuildComponentConsole(true);
        _qqConsoleTab = DevTab("QQBridge 控制台", _qqConsolePage.Page);
        _astrConsoleTab = DevTab("AstrBot 控制台", _astrConsolePage.Page);
        tabs.TabPages.Add(_qqConsoleTab);
        tabs.TabPages.Add(_astrConsoleTab);
        _externalTabs = tabs;
        var page = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        page.Controls.Add(tabs);
        return page;
    }

    private void ReturnToExternalSettings()
    {
        if (_externalTabs != null && _settingsTab != null) _externalTabs.SelectedTab = _settingsTab;
    }

    private async Task OpenSelectedConsoleTabAsync()
    {
        if (SelectingGeneric)
        {
            _bridgeFeedback = "通用 OneBot 端点没有内置控制台；请使用对应外部软件自己的界面。";
            UpdateControls();
            return;
        }
        bool astr = SelectingAstr;
        if (_externalTabs != null)
            _externalTabs.SelectedTab = astr ? _astrConsoleTab : _qqConsoleTab;
        ComponentConsole pane = astr ? _astrConsolePage : _qqConsolePage;
        if (pane != null) await ShowComponentConsoleAsync(pane);
    }

    private Control BuildBridgeSettings()
    {
        var page = Stack(43, 31, 45, 44, 42, 42, 39, 46, 62, 44, 35);
        page.Controls.Add(Title("外部连接"), 0, 0);
        _bridgeAccount = Notice();
        page.Controls.Add(_bridgeAccount, 0, 1);

        var selection = Row();
        _bridgeKind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 146,
            AccessibleName = "外部软件", Margin = new Padding(0, 5, 10, 0) };
        _bridgeKind.Items.AddRange(new object[] { "QQBridge", "AstrBot", "通用 OneBot" });
        _bridgeKind.SelectedIndex = 0;
        _bridgeKind.SelectedIndexChanged += (s, e) => {
            if (_loadingBridge || !_initialized) return;
            _loadingBridge = true;
            _bridgePort.Value = SelectingAstr ? _bridgePreference.AstrPort : _bridgePreference.Port;
            _loadingBridge = false;
            _bridgeFeedback = "";
            UpdateControls();
        };
        _chooseBridge = Button("手工选目录", 119, (s, e) => ChooseBridgeDirectory());
        _scanComponents = Button("重新扫描", 96, async (s, e) => await ScanComponentsAsync());
        selection.Controls.AddRange(new Control[] { Tag("外部软件", 80), _bridgeKind, _chooseBridge, _scanComponents });
        page.Controls.Add(selection, 0, 2);

        var setup = Row();
        _bridgePort = new NumericUpDown { AccessibleName = "本机连接端口", Width = 90,
            Minimum = 1024, Maximum = 65535, Value = BridgePreference.DefaultPort,
            BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 5, 12, 0) };
        _saveBridge = Button("保存连接设置", 132, async (s, e) => await SaveBridgeAsync());
        _bridgeAuto = Check("QQ 就绪后自动启动并连接");
        setup.Controls.AddRange(new Control[] { Tag("连接端口", 80), _bridgePort, _saveBridge, _bridgeAuto });
        page.Controls.Add(setup, 0, 3);

        var actions = Row();
        _connectBridge = Button("一键启动并连接", 155, async (s, e) => await ConnectExternalBridgeAsync(false), true);
        _checkBridge = Button("检查连接", 100, async (s, e) => await CheckBridgeAsync());
        _disconnectBridge = Button("断开外部连接", 126, async (s, e) => await DisconnectExternalBridgeAsync());
        _modelSetup = Button("首次登录与模型设置", 162, async (s, e) => {
            if (_startingBridge || _closing) return;
            _bridgeStartup = OpenAstrSetupAsync();
            await _bridgeStartup;
        });
        var openConsole = Button("打开所选控制台", 133, async (s, e) => await OpenSelectedConsoleTabAsync());
        actions.Controls.AddRange(new Control[] { _connectBridge, _checkBridge, _disconnectBridge, _modelSetup, openConsole });
        page.Controls.Add(actions, 0, 4);

        var extra = Row();
        _automationToggle = Button("暂停桥接自动化", 139, async (s, e) => await ToggleAutomationAsync());
        _copyBridge = Button("复制连接参数", 132, (s, e) => CopyForwardConnection());
        _retryBridge = Button("重新连接", 104, async (s, e) => await ConnectExternalBridgeAsync(false));
        _configureDsh = Button("配置桥的 DSH", 126, async (s, e) => await ConfigureBundledDshAsync());
        extra.Controls.AddRange(new Control[] { _automationToggle, _copyBridge, _retryBridge, _configureDsh });
        page.Controls.Add(extra, 0, 5);
        _bridgeStatus = Notice();
        _bridgeStatus.Font = new System.Drawing.Font(Font.FontFamily, 10, System.Drawing.FontStyle.Bold);
        _bridgeLocation = Notice();
        _bridgeAddresses = Paragraph();
        _bridgeResult = Paragraph();
        page.Controls.Add(_bridgeStatus, 0, 6);
        page.Controls.Add(_bridgeLocation, 0, 7);
        page.Controls.Add(_bridgeAddresses, 0, 8);
        page.Controls.Add(_bridgeResult, 0, 9);
        page.Controls.Add(Paragraph("QQBridge 使用 HTTP/WebSocket；AstrBot 使用反向 OneBot。控制台在顶部标签页中直接打开。"), 0, 10);
        return page;
    }

    private void UpdateBridgeControls(bool editable, bool live)
    {
        bool hasAccount = IsQqId(SelectedAccount) && (!Mock || _qaRelay);
        bool busy = _bridgeSaving || _startingBridge || _checkingBridge || _checkingComponents || _directBusy || _closing;
        bool running = _ready && _session != null && _session.BridgeEnabled;
        _bridgeKind.Enabled = !busy;
        _bridgePort.Enabled = !busy && (!live || SelectingAstr);
        _chooseBridge.Enabled = !busy && !_qaRelay && !SelectingGeneric;
        _scanComponents.Enabled = !busy;
        _saveBridge.Enabled = hasAccount && !busy && !_qaRelay;
        _bridgeAuto.Enabled = _saveBridge.Enabled;
        _connectBridge.Enabled = hasAccount && !busy && (!_qaProfile || _qaRelay && (SelectingAstr || _qqBridgeInstall != null && _qqBridgeInstall.Bundled));
        _retryBridge.Enabled = _connectBridge.Enabled;
        _configureDsh.Enabled = hasAccount && !busy && !Mock && !SelectingAstr && !SelectingGeneric &&
            _qqBridgeInstall != null && _qqBridgeInstall.Bundled;
        _connectBridge.Text = SelectingGeneric ? "启用 OneBot 连接" : "一键启动并连接";
        _copyBridge.Enabled = running && !busy && !_qaRelay && _activeBridgeKind != "astrbot" && _activeBridgeKind != "direct";
        _checkBridge.Enabled = hasAccount && !busy;
        _disconnectBridge.Enabled = (running || _ownedBridge != null) && !busy && _activeBridgeKind != "direct";
        _modelSetup.Visible = SelectingAstr;
        _modelSetup.Enabled = hasAccount && !busy && (_astrInstall != null || _astrConfig.Length > 0 || _astrEndpoint != null);
        _bridgeAccount.Text = Mock ? "合成账号验收，不使用真实 QQ。" : hasAccount ?
            "当前配置账号 · QQ " + SelectedAccount + " · " +
            (SelectingAstr ? "AstrBot" : SelectingGeneric ? "通用 OneBot" : "QQBridge") +
            "；配置按账号分别保存" : "先在「账号中心」选择并启动一个 QQ 账号。";
        _bridgeLocation.Text = SelectingAstr ?
            (_astrConfig.Length > 0 ? "已选择 AstrBot 配置 · " + _astrConfig :
                _astrInstall != null ? "找到 AstrBot " + AstrBotInstallation.SupportedVersion +
                    (_astrInstall.CanLaunch ? " · 运行环境齐全" : " · 缺独立 Python 环境") + " · " + _astrInstall.Root :
                    "未找到受支持的 AstrBot 安装") :
            SelectingGeneric ? "供本机 OneBot v11 软件连接，支持正向 HTTP 与 WebSocket。" :
                (_qqBridgeInstall == null ? "未找到 QQBridge 安装" : "找到 QQBridge " + _qqBridgeInstall.Version +
                    (_qqBridgeInstall.Bundled ? " · 随包" : "") + (_qqBridgeInstall.DependenciesReady ? " · 依赖齐全" : " · 缺运行依赖") +
                    " · " + _qqBridgeInstall.Root);
        bool selectedConnected = _activeBridgeKind == "astrbot" ? _reverseState == "connected" : _bridgeClients > 0;
        _bridgeStatus.Text = _startingBridge ? "正在启动或连接…" : !running ? "等待连接" :
            _activeBridgeKind == "direct" ? "此账号正在使用直接连接" :
            _automationPaused ? "连接保留 · 自动化已暂停" :
            selectedConnected ? "已连接 · " + (_activeBridgeKind == "astrbot" ? "AstrBot" : ForwardBridgeName) :
            _reverseState == "reconnecting" ? "AstrBot 断线 · 正在重连" : "连接中 · 等待握手";
        _bridgeStatus.ForeColor = selectedConnected && _bridgeHealthError.Length == 0 ? Accent : Ink;
        string auth;
        if (SelectingAstr)
        {
            auth = _astrEndpoint != null || _astrConfig.Length > 0 ?
                "鉴权：使用 AstrBot 原控制台登录；首次密码可从下方控制台复制，不会显示在界面或日志。" :
                "鉴权：启动或选择 AstrBot 后使用原控制台登录。";
        }
        else
        {
            string consoleToken = "";
            try { if (_qqBridgeInstall != null) consoleToken = _qqBridgeInstall.ConsoleToken(); } catch { }
            auth = consoleToken.Length > 0 ?
                "鉴权：已读取本机 QQBridge 控制台令牌；打开下方控制台会自动使用。" :
                "鉴权：启动 QQBridge 后自动读取本机令牌；不会显示完整令牌或写入日志。";
        }
        string addresses = _activeBridgeKind == "astrbot" && _activeBridgePort > 0 ?
            "反向连接   ws://127.0.0.1:" + _activeBridgePort + "/ws" :
            _activeBridgePort > 0 ? "HTTP   http://127.0.0.1:" + _activeBridgePort +
                Environment.NewLine + "WebSocket   ws://127.0.0.1:" + _activeBridgePort + "/" : "";
        _bridgeAddresses.Text = (addresses.Length > 0 ? addresses + Environment.NewLine : "") + auth;
        _bridgeResult.Text = _bridgeFeedback.Length > 0 ? _bridgeFeedback : _bridgeHealthError;
        _bridgeResult.ForeColor = _bridgeCheckFailed || _bridgeHealthError.Length > 0 ? Danger : Muted;
    }

    private async Task RefreshBridgeStateAsync(ViridisSession session)
    {
        if (_readingBridge) return;
        _readingBridge = true;
        try
        {
            var info = await DataAsync(session, "get_bridge_info");
            int count;
            if (!Current(session) || Json.Value(info, "account") != session.Account) return;
            if (int.TryParse(Json.Value(info, "clients"), out count)) _bridgeClients = count;
            _reverseState = Json.Value(Json.Child(info, "reverse"), "state");
            _directRuntime = Json.Child(info, "direct");
            if (!_settingAutomation) _automationPaused = Json.Flag(info, "automation_paused");
            _bridgeHealthError = "";
            if (session.BridgeEnabled && _activeBridgeKind.Length == 0)
            {
                _activeBridgeKind = "qqbridge";
                _activeBridgePort = session.Port;
            }
        }
        catch (Exception)
        {
            if (Current(session)) _bridgeHealthError = "暂时读不到桥接状态。";
        }
        finally { _readingBridge = false; }
    }

    private void LoadPreferencesForAccount()
    {
        _bridgeFeedback = _bridgeHealthError = "";
        _bridgeCheckFailed = false;
        _bridgePreference = new BridgePreference();
        _qqBridgeInstall = null;
        _astrInstall = null;
        _astrConfig = "";
        _chosenAstrRoot = "";
        try
        {
            if (IsQqId(SelectedAccount) && !Mock)
                _bridgePreference = BridgePreference.Load(Profile, SelectedAccount);
            _astrInstall = AstrBotInstallation.Discover(_bridgePreference.AstrRoot);
        }
        catch (Exception ex) { _bridgeFeedback = ex.Message; _bridgeCheckFailed = true; }
        _astrConfig = ComponentLocations.LoadPath(_bridgePreference.AstrConfig);
        if (_astrConfig.Length > 0 && !File.Exists(_astrConfig)) _astrConfig = _bridgePreference.AstrConfig = "";
        _qqBridgeInstall = QqBridgeCandidates(_bridgePreference.QqBridgeRoot).FirstOrDefault(item => !_qaRelay || item.Bundled);
        _loadingBridge = true;
        _bridgeKind.SelectedIndex = _bridgePreference.Provider == "astrbot" ? 1 : _bridgePreference.Provider == "onebot" ? 2 : 0;
        _bridgePort.Value = SelectingAstr ? _bridgePreference.AstrPort : _bridgePreference.Port;
        _bridgeAuto.Checked = _bridgePreference.StartQqBridge;
        _loadingBridge = false;
    }

    private static IEnumerable<QqBridgeInstallation> QqBridgeCandidates(string saved)
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var roots = ComponentLocations.Nearby().Concat(new[] { ComponentLocations.LoadPath(saved), Path.Combine(user, "qq-bridge"),
            Path.Combine(desktop, "qq-bridge 0.2.2-final") }).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            if (root.Length == 0 || !File.Exists(Path.Combine(root, "package.json"))) continue;
            QqBridgeInstallation candidate = null;
            try { candidate = new QqBridgeInstallation(root); }
            catch (IOException) { }
            catch (InvalidDataException) { }
            catch (ArgumentException) { }
            catch (UnauthorizedAccessException) { }
            if (candidate != null) yield return candidate;
        }
    }

    private async Task ScanComponentsAsync()
    {
        if (_checkingComponents || _startingBridge || _closing) return;
        _checkingComponents = true;
        string qq = _bridgePreference.QqBridgeRoot, astr = _bridgePreference.AstrRoot;
        _bridgeFeedback = "正在查找安装和依赖…";
        UpdateControls();
        try
        {
            var found = await Task.Run(() => new {
                QQ = QqBridgeCandidates(qq).FirstOrDefault(item => !_qaRelay || item.Bundled),
                Astr = AstrBotInstallation.Discover(astr)
            });
            _qqBridgeInstall = found.QQ;
            _astrInstall = found.Astr;
            _bridgeCheckFailed = false;
            _bridgeFeedback = "扫描完成。找到程序后可启动或检查连接。";
        }
        catch (Exception ex) { BridgeError(ex); }
        finally { _checkingComponents = false; UpdateControls(); }
    }

    private void ChooseBridgeDirectory()
    {
        using (var dialog = new FolderBrowserDialog {
            Description = SelectingAstr ? "选择 AstrBot 安装目录或包含 cmd_config.json 的 data 目录" :
                "选择包含 QQBridge 项目清单和启动文件的目录",
            SelectedPath = SelectingAstr && _astrInstall != null ? _astrInstall.Root :
                !SelectingAstr && _qqBridgeInstall != null ? _qqBridgeInstall.Root : ComponentLocations.ProductRoot,
            ShowNewFolderButton = false
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                if (SelectingAstr)
                {
                    string root = dialog.SelectedPath;
                    string config = new[] { Path.Combine(root, "cmd_config.json"), Path.Combine(root, "data", "cmd_config.json") }
                        .FirstOrDefault(File.Exists);
                    if (File.Exists(Path.Combine(root, "pyproject.toml")))
                    {
                        _astrInstall = new AstrBotInstallation(root);
                        _chosenAstrRoot = root;
                        _astrConfig = "";
                    }
                    else if (config != null)
                    {
                        var endpoint = AstrBotInstallation.ReadEndpoint(config, (int)_bridgePort.Value);
                        _astrConfig = config;
                        _bridgePort.Value = endpoint.Port;
                    }
                    else throw new InvalidDataException("目录中没有可识别的 AstrBot 安装或本机配置。");
                }
                else
                {
                    _qqBridgeInstall = new QqBridgeInstallation(dialog.SelectedPath);
                }
                _bridgeFeedback = "已选择。点击保存或一键启动并连接。";
                _bridgeCheckFailed = false;
            }
            catch (Exception ex) { BridgeError(ex); }
        }
        UpdateControls();
    }

    private BridgePreference ReadBridgeSelection(bool astr)
    {
        var current = _bridgePreference;
        return new BridgePreference {
            Enabled = true, Provider = astr ? "astrbot" : SelectingGeneric ? "onebot" : "qqbridge", StartQqBridge = _bridgeAuto.Checked,
            Port = astr ? current.Port : (int)_bridgePort.Value,
            Token = current.Token.Length == 32 ? current.Token : Guid.NewGuid().ToString("N"),
            QqBridgeRoot = _qqBridgeInstall != null ? ComponentLocations.SavePath(_qqBridgeInstall.Root) : current.QqBridgeRoot,
            AstrConfig = ComponentLocations.SavePath(_astrConfig),
            AstrRoot = ComponentLocations.SavePath(_chosenAstrRoot.Length > 0 ? _chosenAstrRoot : _astrInstall == null ? "" : _astrInstall.Root),
            AstrPort = astr ? (int)_bridgePort.Value : current.AstrPort,
            AstrDashboard = current.AstrDashboard, AstrToken = current.AstrToken.Length == 32 ? current.AstrToken : Guid.NewGuid().ToString("N")
        };
    }

    private async Task SaveBridgeAsync()
    {
        if (_bridgeSaving || _startingBridge || Mock || !IsQqId(SelectedAccount)) return;
        string account = SelectedAccount, profile = Profile;
        BridgePreference preference = ReadBridgeSelection(SelectingAstr);
        _bridgeSaving = true;
        UpdateControls();
        try
        {
            await Task.Run(() => {
                preference.Save(profile, account);
                if (preference.StartQqBridge)
                {
                    var direct = DirectPreference.Load(profile, account);
                    if (direct.Automatic) { direct.Automatic = false; direct.Save(profile, account); }
                }
            });
            _bridgePreference = preference;
            if (preference.StartQqBridge) _directAuto.Checked = false;
            _bridgeFeedback = "设置已保存。可点击一键启动并连接。";
            _bridgeCheckFailed = false;
        }
        catch (Exception ex) { BridgeError(ex); }
        finally { _bridgeSaving = false; UpdateControls(); }
    }

    private Task ConnectExternalBridgeAsync(bool automatic)
    {
        if (_startingBridge || _bridgeSaving || _checkingComponents || _directBusy || _closing || !IsQqId(SelectedAccount) ||
            (_qaProfile && (!_qaRelay || !SelectingAstr && (_qqBridgeInstall == null || !_qqBridgeInstall.Bundled))) ||
            (Mock && !_qaRelay)) return _bridgeStartup;
        _bridgeStartup = StartExternalBridgeAsync(automatic);
        return _bridgeStartup;
    }

    private async Task StartExternalBridgeAsync(bool automatic)
    {
        if (_backupMode || _backupSwitching) return;
        string account = SelectedAccount, profile = Profile;
        var preference = automatic ? _bridgePreference : ReadBridgeSelection(SelectingAstr);
        bool astr = preference.Provider == "astrbot";
        _startingBridge = true;
        _bridgeCheckFailed = false;
        _bridgeFeedback = "检查本机安装和连接配置…";
        UpdateControls();
        try
        {
            if (preference.Provider == "qqbridge" && _qqBridgeInstall == null)
                throw new InvalidOperationException("QQBridge 未安装或无法识别，请选择已安装的位置。");
            if (astr && _astrInstall == null && preference.AstrConfig.Length == 0 && AstrBotInstallation.ExistingConfig().Length == 0)
                throw new InvalidOperationException("未发现 AstrBot 安装。可选择正在运行的本机配置。");
            if (!_qaRelay) await Task.Run(() => preference.Save(profile, account));
            _bridgePreference = preference;
            if (account != SelectedAccount || _closing) return;

            if (!HasSession)
            {
                _bridgeFeedback = "正在加载 QQ，需验证时请在 QQ 窗口完成。";
                await RunLifecycleAsync(false, true);
                if (_session == null) throw new InvalidOperationException(_accountState);
            }
            var session = _session;
            if (!await WaitForBridgeAsync(() => Task.FromResult(_ready && Current(session)), 90, session))
                throw new InvalidOperationException("QQ 尚未完成连接。请检查 QQ 登录或当前连接状态。");
            if (!Current(session) || account != session.Account || _closing) return;
            string generation = _generation;
            if (_ownedBridge != null && (_ownedBridgeKind != preference.Provider || _ownedBridgeAccount != account))
                await StopOwnedBridgeAsync();

            if (astr) await ConnectAstrBotAsync(session, generation, preference, profile);
            else if (preference.Provider == "onebot")
            {
                preference.Port = session.Port;
                _bridgePort.Value = session.Port;
                await Task.Run(() => preference.Save(profile, session.Account));
                if (!Current(session) || _closing) return;
                await session.ConfigureBridgeAsync(generation, "forward", preference.Token, session.Port, "");
                _activeBridgeKind = "onebot";
                _activeBridgePort = session.Port;
                _reverseState = "";
                _bridgeFeedback = "通用 OneBot 端点已启用。复制连接参数到本机外部软件。";
                await RefreshBridgeStateAsync(session);
            }
            else await ConnectQqBridgeAsync(session, generation, preference, profile);
            _bridgeCheckFailed = false;
        }
        catch (Exception ex) { BridgeError(ex); }
        finally { _startingBridge = false; UpdateControls(); }
    }

    private void CopyForwardConnection()
    {
        if (_session == null || !_session.BridgeEnabled || _activeBridgeKind == "astrbot" || _bridgePreference.Token.Length == 0) return;
        try
        {
            Clipboard.SetText(Json.Serialize(_bridgePreference.QqBridgeSettings()));
            _bridgeFeedback = "已复制此账号的本机连接地址和令牌。";
            _bridgeCheckFailed = false;
        }
        catch (System.Runtime.InteropServices.ExternalException) { BridgeError(new InvalidOperationException("剪贴板忙，请再试一次。")); }
        UpdateControls();
    }

    private async Task ConnectQqBridgeAsync(ViridisSession session, string generation, BridgePreference preference, string profile)
    {
        preference.Port = session.Port;
        _bridgePort.Value = session.Port;
        _bridgeFeedback = "检查 QQBridge 配置和依赖…";
        UpdateControls();
        var install = await Task.Run(() => {
            if (!_qaRelay)
            {
                var active = QqBridgeCandidates(preference.QqBridgeRoot).FirstOrDefault(candidate =>
                    !candidate.Bundled && candidate.Running() && candidate.MatchesConnection(preference));
                if (active != null) return active;
            }
            return _qqBridgeInstall.ForAccount(profile, session.Account);
        });
        if (_ownedBridge != null && _ownedBridgeKind == "qqbridge" &&
            !string.Equals(_ownedBridgeHome, install.Root, StringComparison.OrdinalIgnoreCase))
            await StopOwnedBridgeAsync();
        await Task.Run(() => {
            install.Apply(preference);
            if (!_qaRelay) preference.Save(profile, session.Account);
        });
        if (!Current(session) || _closing) return;
        _qqRuntime = install;
        _qqConsoleAccount = session.Account;
        await session.ConfigureBridgeAsync(generation, "forward", preference.Token, session.Port, "");
        _activeBridgeKind = "qqbridge";
        _activeBridgePort = session.Port;
        _reverseState = "";
        _bridgeFeedback = install.Running() ? "已发现运行中的 QQBridge，正在核对接口…" : "正在启动 QQBridge…";
        UpdateControls();
        if (_ownedBridge == null || _ownedBridge.HasExited)
        {
            var process = await Task.Run(() => install.Launch(_node, preference, _qaRelay));
            if (process != null)
            {
                RememberBridge(process, "qqbridge", session.Account);
                _ownedBridgeHome = install.Root;
            }
        }
        Dictionary<string, object> status = null;
        if (!await WaitForBridgeAsync(async () => (status = await install.ConsoleStatusAsync()) != null, 20, session))
            throw new InvalidOperationException("QQBridge 进程已启动，控制台接口未就绪。请核对实际端口和令牌。");
        _bridgeFeedback = "配置与控制台接口已核验，正在等待 OneBot 握手…";
        UpdateControls();
        if (!await WaitForBridgeAsync(async () => {
            var info = await DataAsync(session, "get_bridge_info");
            status = await install.ConsoleStatusAsync();
            int count;
            return int.TryParse(Json.Value(info, "clients"), out count) && count > 0 &&
                Json.Flag(Json.Child(status, "snowluma"), "connected");
        }, 24, session)) throw new InvalidOperationException("QQBridge 未连接到此账号。请检查该安装的启动状态和 OneBot 地址。");
        _bridgeFeedback = Json.Flag(status, "dshReady") ? "QQBridge 与 DSH 已就绪。双向业务以实际回执为准。" :
            "QQBridge OneBot 已连接，DSH 尚未就绪。可在开发者侧栏的 QQBridge 控制台检查设置。";
        await RefreshBridgeStateAsync(session);
    }

    private async Task ConfigureBundledDshAsync()
    {
        var candidate = _qqBridgeInstall;
        string account = SelectedAccount, profile = Profile;
        if (candidate == null || !candidate.Bundled || !IsQqId(account) || _startingBridge || _bridgeSaving || Mock) return;
        _bridgeSaving = true;
        UpdateControls();
        try
        {
            var install = await Task.Run(() => candidate.ForAccount(profile, account));
            if (install.Running()) throw new InvalidOperationException("请先断开本软件启动的 QQBridge，再保存 DSH 连接。");
            using (var dialog = new Form { Text = "QQBridge · 配置本机 DSH", Font = Font,
                Width = 535, Height = 232, StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog })
            {
                var page = Stack(41, 36, 36, 30, 39);
                page.Padding = new Padding(12, 5, 10, 0);
                page.Controls.Add(Notice("在 DSH 中取得本机地址和官方授权令牌。留空可保留先前的令牌。"), 0, 0);
                var endpoint = Input("DSH 本机 HTTP 地址", 0);
                endpoint.Text = install.DshAddress();
                var token = Input("DSH 官方授权令牌", 0);
                token.UseSystemPasswordChar = true;
                page.Controls.Add(DirectField("DSH 地址", endpoint), 0, 1);
                page.Controls.Add(DirectField("授权令牌", token), 0, 2);
                var note = Notice();
                page.Controls.Add(note, 0, 3);
                var save = Button("保存", 94, (s, e) => {
                    Uri value;
                    if (!Uri.TryCreate(endpoint.Text.Trim(), UriKind.Absolute, out value) || value.Scheme != Uri.UriSchemeHttp ||
                        !value.IsLoopback || value.AbsolutePath != "/" || value.UserInfo.Length > 0 ||
                        value.Query.Length > 0 || value.Fragment.Length > 0 ||
                        token.Text.Length > 2048 || token.Text.Contains("\r") || token.Text.Contains("\n"))
                    {
                        note.Text = "请使用本机 HTTP 地址，并单独填写令牌。";
                        return;
                    }
                    try
                    {
                        install.SaveDshConnection(value, token.Text.Trim(), _activePolicy);
                        dialog.DialogResult = DialogResult.OK;
                    }
                    catch (Exception) { note.Text = "QQBridge 配置未保存。请检查实例状态。"; }
                }, true);
                page.Controls.Add(save, 0, 4);
                dialog.AcceptButton = save;
                dialog.Controls.Add(page);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    _bridgeFeedback = "本账号的 DSH 连接已保存。请启动 QQBridge，再检查握手。";
            }
        }
        catch (Exception ex) { BridgeError(ex); }
        finally { _bridgeSaving = false; UpdateControls(); }
    }

    private async Task ConnectAstrBotAsync(ViridisSession session, string generation, BridgePreference preference, string profile)
    {
        var endpoint = await PrepareAstrBotAsync(preference, profile, session.Account);
        if (endpoint == null || !Current(session) || _closing) return;
        _activeBridgeKind = "astrbot";
        _activeBridgePort = endpoint.Port;
        _bridgeFeedback = "正在进行 AstrBot OneBot v11 握手…";
        await session.ConfigureBridgeAsync(generation, "reverse", endpoint.Token, endpoint.Port, _astrInstance);
        if (!await WaitForBridgeAsync(async () => {
            var info = await DataAsync(session, "get_bridge_info");
            return Json.Value(Json.Child(info, "reverse"), "state") == "connected";
        }, 18, session)) throw new InvalidOperationException("AstrBot 反向 WebSocket 未通过握手。请核对本机端口和适配器凭据。");
        _bridgeFeedback = endpoint.HasModel ? "AstrBot OneBot 已连接，已发现启用的模型配置。" :
            "AstrBot OneBot 已连接。使用「首次登录与模型设置」添加模型后才能使用模型回复。";
        await RefreshBridgeStateAsync(session);
    }

    private async Task<AstrBotEndpoint> PrepareAstrBotAsync(BridgePreference preference, string profile, string account)
    {
        if (_ownedBridge != null && (_ownedBridgeKind != "astrbot" || _ownedBridgeAccount != account))
            await StopOwnedBridgeAsync();
        string managed = Path.Combine(profile, "astrbot", account);
        AstrBotEndpoint endpoint = null;
        bool explicitlySelected = preference.AstrConfig.Length > 0 && !_qaRelay;
        string existing = _qaRelay ? "" : explicitlySelected ? ComponentLocations.LoadPath(preference.AstrConfig) : AstrBotInstallation.ExistingConfig(_astrInstall);
        if (existing.Length > 0)
        {
            try
            {
                var candidate = AstrBotInstallation.ReadEndpoint(existing, preference.AstrPort);
                if (await LocalListenerAsync(candidate.Port)) endpoint = candidate;
                else if (explicitlySelected) throw new InvalidOperationException("所选已有 AstrBot 当前未监听。可选用本软件的独立安装。");
            }
            catch (Exception) { if (explicitlySelected) throw; }
        }
        string instance;
        if (endpoint == null)
        {
            if (_astrInstall == null) throw new InvalidOperationException("未找到可启动的 AstrBot 独立安装。");
            int port = _qaRelay && preference.AstrPort == 6199 ? 16199 : preference.AstrPort;
            int dashboard = _qaRelay ? 16185 : preference.AstrDashboard;
            if (_ownedBridge != null && !_ownedBridge.HasExited && _astrAccount == account && _astrEndpoint != null &&
                _astrEndpoint.Port == port && _astrEndpoint.Dashboard == dashboard && _astrEndpoint.Token == preference.AstrToken)
            {
                endpoint = _astrEndpoint;
                instance = _astrInstance;
            }
            else
            {
                if (_ownedBridge != null) await StopOwnedBridgeAsync();
                if (port == dashboard || await LocalListenerAsync(port) || await LocalListenerAsync(dashboard))
                    throw new InvalidOperationException("AstrBot 的反向连接或控制台端口已被占用，请选择对应的已有配置或使用可用端口。");
                endpoint = new AstrBotEndpoint(port, dashboard, preference.AstrToken,
                    Path.Combine(managed, "data", "cmd_config.json"));
                _bridgeFeedback = "正在启动 AstrBot，等待 OneBot 适配器就绪…";
                var process = await Task.Run(() => _astrInstall.Launch(
                    Path.Combine(_viridis, "components", "astrbot-host.py"), managed, endpoint));
                RememberBridge(process, "astrbot", account);
                instance = Guid.NewGuid().ToString("N");
                if (!await WaitForBridgeAsync(() => LocalListenerAsync(port), 42, null) || process.HasExited)
                {
                    await StopOwnedBridgeAsync();
                    if (_closing) return null;
                    throw new InvalidOperationException("AstrBot 未启动监听。请检查 Python 环境、端口和控制台组件。");
                }
            }
        }
        else
        {
            instance = _astrAccount == account && _astrEndpoint != null && _astrEndpoint.ConfigFile == endpoint.ConfigFile ?
                _astrInstance : Guid.NewGuid().ToString("N");
        }
        if (_closing) return null;
        _astrEndpoint = endpoint;
        _astrAccount = account;
        _astrInstance = instance;
        return endpoint;
    }

    private static async Task<bool> LocalListenerAsync(int port)
    {
        using (var tcp = new TcpClient())
        {
            try
            {
                var connect = tcp.ConnectAsync(IPAddress.Loopback, port);
                if (await Task.WhenAny(connect, Task.Delay(600)) != connect) return false;
                await connect;
                return tcp.Connected;
            }
            catch (SocketException) { return false; }
            catch (ObjectDisposedException) { return false; }
        }
    }

    private async Task<bool> WaitForBridgeAsync(Func<Task<bool>> check, int seconds, ViridisSession session)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!_closing && DateTime.UtcNow < deadline && (session == null || Current(session)))
        {
            if (await check()) return true;
            await Task.Delay(320);
        }
        return false;
    }

    private void RememberBridge(Process process, string kind, string account)
    {
        if (_ownedBridge != null) _ownedBridge.Dispose();
        _ownedBridge = process;
        _ownedBridgeKind = kind;
        _ownedBridgeAccount = account;
    }

    private async Task StopOwnedBridgeAsync()
    {
        var process = _ownedBridge;
        string kind = _ownedBridgeKind;
        _ownedBridge = null;
        _ownedBridgeKind = _ownedBridgeAccount = "";
        _ownedBridgeHome = "";
        if (process == null) return;
        await Task.Run(() => {
            using (process)
            {
                try
                {
                    if (process.HasExited) return;
                    if (kind == "astrbot")
                    {
                        process.StandardInput.Close();
                        if (process.WaitForExit(6500)) return;
                    }
                    process.Kill();
                    process.WaitForExit(3000);
                }
                catch (InvalidOperationException) { }
            }
        });
    }

    private async Task DisconnectExternalBridgeAsync()
    {
        var session = _session;
        try
        {
            if (Current(session) && session.BridgeEnabled)
                await session.ConfigureBridgeAsync(_generation, "off", "", 0, "");
            await StopOwnedBridgeAsync();
            _bridgeClients = _activeBridgePort = 0;
            _activeBridgeKind = _reverseState = "";
            _bridgeFeedback = "已断开外部连接。";
        }
        catch (Exception ex) { BridgeError(ex); }
        UpdateControls();
    }

    private async Task OpenAstrSetupAsync()
    {
        if (_ownedBridge != null && !_ownedBridge.HasExited && _ownedBridgeKind != "astrbot")
        {
            BridgeError(new InvalidOperationException("请先断开由 LvDong Relink 启动的 QQBridge，再打开 AstrBot 设置。"));
            return;
        }
        string account = SelectedAccount, profile = Profile;
        var preference = ReadBridgeSelection(true);
        _startingBridge = true;
        _bridgeCheckFailed = false;
        _bridgeFeedback = "正在打开 AstrBot 设置…";
        UpdateControls();
        AstrBotEndpoint endpoint;
        try
        {
            if (!_qaRelay)
            {
                await Task.Run(() => preference.Save(profile, account));
                _bridgePreference = preference;
            }
            endpoint = await PrepareAstrBotAsync(preference, profile, account);
            if (endpoint == null || _closing) return;
            _bridgeFeedback = "AstrBot 设置已就绪。QQ 的连接状态仍显示在顶栏。";
        }
        catch (Exception ex) { BridgeError(ex); return; }
        finally { _startingBridge = false; UpdateControls(); }
        ShowAstrSetup(endpoint);
    }

    private void ShowAstrSetup(AstrBotEndpoint endpoint)
    {
        if (endpoint == null || endpoint.Dashboard == 0) return;
        string address = "http://127.0.0.1:" + endpoint.Dashboard + "/";
        string profile = ManagedAstrProfile;
        using (var dialog = new Form { Text = "AstrBot 首次登录与模型设置", StartPosition = FormStartPosition.CenterParent,
            Width = 555, Height = 248, MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog,
            Font = Font })
        {
            var panel = Stack(52, 42, 40, -1);
            panel.Padding = new Padding(14);
            panel.Controls.Add(Paragraph("在 AstrBot 控制台完成首次登录，再添加您自己的模型和凭据。请使用已配置的账号。"), 0, 0);
            var row = Row();
            row.Controls.Add(Button("打开 AstrBot 控制台", 185, (s, e) => Process.Start(address), true));
            string passwordFile = Path.Combine(profile, "dashboard-initial-password.bin");
            if (File.Exists(passwordFile) && endpoint.ConfigFile == Path.Combine(profile, "data", "cmd_config.json"))
                row.Controls.Add(Button("复制首次登录密码", 159, (s, e) => Clipboard.SetText(AstrBotInstallation.InitialPassword(profile))));
            panel.Controls.Add(row, 0, 1);
            panel.Controls.Add(Paragraph("管理用户名通常为 astrbot。新建实例使用 ! 唤醒前缀，例如 !help。已有实例可在 AstrBot 控制台设置命令前缀。"), 0, 2);
            dialog.Controls.Add(panel);
            dialog.ShowDialog(this);
        }
    }

    private async Task CheckBridgeAsync()
    {
        if (_checkingBridge || !IsQqId(SelectedAccount)) return;
        var session = _session;
        _checkingBridge = true;
        _bridgeCheckFailed = false;
        UpdateControls();
        try
        {
            if (!Current(session) || !session.BridgeEnabled)
            {
                if (SelectingAstr)
                    _bridgeFeedback = await LocalListenerAsync((int)_bridgePort.Value) ?
                        "发现端口正在监听。点击一键启动并连接以核对协议。" : "端口未监听。AstrBot 将在连接时启动。";
                else
                    _bridgeFeedback = "正向桥使用已连接账号的本机端口。请先启用连接。";
            }
            else if (_activeBridgeKind == "astrbot")
            {
                await RefreshBridgeStateAsync(session);
                if (_reverseState != "connected") throw new InvalidOperationException("AstrBot 尚未完成反向握手。");
                _bridgeFeedback = "AstrBot 反向 WebSocket 已连接，当前 QQ " + session.Account + "。";
            }
            else
            {
                await session.ProbeBridgeAsync(_generation);
                _bridgeFeedback = "HTTP 和 WebSocket 鉴权通过，当前 QQ " + session.Account + "。";
            }
        }
        catch (Exception ex) { BridgeError(ex); }
        finally { _checkingBridge = false; UpdateControls(); }
    }

    private void BridgeError(Exception ex)
    {
        _bridgeFeedback = ex.Message;
        foreach (string secret in new[] { _bridgePreference.Token, _bridgePreference.AstrToken, _astrEndpoint == null ? "" : _astrEndpoint.Token })
            if (secret.Length > 0) _bridgeFeedback = _bridgeFeedback.Replace(secret, "（凭据已隐藏）");
        _bridgeCheckFailed = true;
    }
}
