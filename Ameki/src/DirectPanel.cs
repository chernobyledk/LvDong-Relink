using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    private readonly string[][] _directProviders = {
        new[] { "DeepSeek", "https://api.deepseek.com", "chat" },
        new[] { "通义千问 / 百炼", "https://dashscope.aliyuncs.com/compatible-mode/v1", "chat" },
        new[] { "Kimi / 月之暗面", "https://api.moonshot.cn/v1", "chat" },
        new[] { "智谱 GLM", "https://open.bigmodel.cn/api/paas/v4", "chat" },
        new[] { "豆包 / 火山方舟", "https://ark.cn-beijing.volces.com/api/v3", "chat" },
        new[] { "MiniMax", "https://api.minimax.cn/v1", "chat" },
        new[] { "OpenAI GPT", "https://api.openai.com/v1", "responses" },
        new[] { "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "chat" },
        new[] { "xAI Grok", "https://api.x.ai/v1", "responses" },
        new[] { "自定义兼容服务", "", "chat" },
        new[] { "DSH", "http://127.0.0.1:3080", "chat" },
        new[] { "Codex", "", "chat" },
        new[] { "Claude Code", "", "chat" }
    };
    private static readonly string[] LegacyProviderIds = { "DeepSeek Chat Completions", "DashScope", "Moonshot", "Zhipu", "Volcengine",
        "MiniMax", "OpenAI Chat Completions", "Gemini", "xAI", "自定义 Chat Completions" };
    private ComboBox _directProvider, _directProtocol, _directModel, _importedDirect;
    private TextBox _directEndpoint, _directKey;
    private NumericUpDown _directTimeout;
    private NumericUpDown _directOutput;
    private ComboBox _directEffort, _savedDirect;
    private TextBox _directName;
    private Panel _directAdvanced;
    private DirectPreference _editedDirect = new DirectPreference();
    private IList<DirectPreference> _accountDirect = new DirectPreference[0];
    private Dictionary<string, object> _effortData;
    private readonly string[] _effortCodes = { "auto", "off", "on", "low", "medium", "high", "xhigh", "max" };
    private readonly string[] _effortLabels = { "自动 · 模型默认", "关闭思考", "开启思考", "低", "中", "高", "极高", "最高" };
    private Label _directAccount, _directFeedback, _directStatus;
    private CheckBox _directAuto;
    private Button _directSave, _directCheck, _directStart, _directStop, _directCancel, _directImport;
    private bool _loadingDirect, _directBusy;
    private IList<DirectPreference> _legacyDirect = new DirectPreference[0];
    private Dictionary<string, object> _directRuntime;
    private string _directMessage = "";

    private Control BuildDirect()
    {
        var page = Stack(49, 31, 41, 42, 40, 40, 42, 41, 42, 40, 34, 65, 36, 48);
        page.Controls.Add(Title("AI 直接连接"), 0, 0);
        _directAccount = Notice("为当前账号选择一个 AI 服务。每个账号同一时间只启用一种自动回复方式。");
        page.Controls.Add(_directAccount, 0, 1);
        var profiles = Row();
        _savedDirect = Choice("账号已保存模型配置", 185, "当前配置");
        _directName = Input("配置名称", 173);
        _directName.MaxLength = 50;
        _savedDirect.SelectionChangeCommitted += (s, e) => {
            if (_savedDirect.SelectedIndex >= 0 && _savedDirect.SelectedIndex < _accountDirect.Count)
                SetDirectEditor(_accountDirect[_savedDirect.SelectedIndex]);
        };
        profiles.Controls.AddRange(new Control[] { Tag("配置", 88), _savedDirect, _directName,
            Button("新建配置", 96, (s, e) => SetDirectEditor(new DirectPreference { Id = Guid.NewGuid().ToString("N") })) });
        page.Controls.Add(profiles, 0, 2);
        var provider = Row();
        _directProvider = Choice("AI 服务", 207, _directProviders.Select(entry => entry[0]).ToArray());
        _directProtocol = Choice("连接接口", 170, "标准对话（Chat）", "统一响应（Responses）");
        provider.Controls.AddRange(new Control[] { Tag("AI 服务", 88), _directProvider, _directProtocol });
        page.Controls.Add(provider, 0, 3);
        _directProvider.SelectedIndexChanged += (s, e) => {
            if (_loadingDirect || _directProvider.SelectedIndex < 0) return;
            var choice = _directProviders[_directProvider.SelectedIndex];
            _directEndpoint.Text = choice[1];
            _directProtocol.SelectedIndex = choice[2] == "responses" ? 1 : 0;
            _directModel.Items.Clear();
            _directModel.Text = "";
            _directKey.Clear();
            _directMessage = "";
            if (_initialized) UpdateControls();
        };
        _directEndpoint = Input("AI 服务地址（HTTPS，或本机 HTTP）", 0);
        _directKey = Input("访问密钥或本机授权令牌", 0);
        _directKey.UseSystemPasswordChar = true;
        var address = Grid(-1, 120);
        address.Controls.Add(DirectField("服务地址", _directEndpoint), 0, 0);
        address.Controls.Add(Button("识别服务", 108, (s, e) => DetectDirectAddress()), 1, 0);
        page.Controls.Add(address, 0, 4);
        page.Controls.Add(DirectField("访问密钥", _directKey), 0, 5);
        var model = Grid(88, -1, 83, -1);
        model.ColumnStyles[1].Width = 57;
        model.ColumnStyles[3].Width = 43;
        _directModel = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 240, AccessibleName = "模型", MaxLength = 180 };
        _directTimeout = new NumericUpDown { Minimum = 5, Maximum = 120, Value = 30, Width = 58, AccessibleName = "请求超时秒数" };
        _directEffort = Choice("思考强度 Effort", 170, _effortLabels[0]);
        _directEffort.KeyDown += (s, e) => {
            if (e.KeyCode != Keys.Left && e.KeyCode != Keys.Right) return;
            _directEffort.SelectedIndex = Math.Max(0, Math.Min(_directEffort.Items.Count - 1,
                _directEffort.SelectedIndex + (e.KeyCode == Keys.Left ? -1 : 1)));
            e.SuppressKeyPress = true;
        };
        _directModel.TextChanged += (s, e) => RefreshEffort();
        _directEndpoint.TextChanged += (s, e) => RefreshEffort();
        _directProtocol.SelectedIndexChanged += (s, e) => RefreshEffort();
        _directModel.Dock = _directEffort.Dock = DockStyle.Fill;
        model.Controls.Add(Tag("模型", 83), 0, 0);
        model.Controls.Add(_directModel, 1, 0);
        model.Controls.Add(Tag("思考强度", 79), 2, 0);
        model.Controls.Add(_directEffort, 3, 0);
        page.Controls.Add(model, 0, 6);
        var changes = Row();
        _directCheck = Button("检查服务连接", 105, async (s, e) => await CheckDirectAsync());
        _directSave = Button("保存此账号配置", 117, async (s, e) => await SaveDirectAsync());
        _directAuto = Check("QQ 就绪后自动启用此 AI 服务");
        changes.Controls.AddRange(new Control[] { _directCheck, _directSave, _directAuto });
        page.Controls.Add(changes, 0, 7);
        var actions = Row();
        _directStart = Button("启用此 AI 服务", 132, async (s, e) => await StartDirectAsync(false), true);
        _directStop = Button("停止此 AI 服务", 132, async (s, e) => await StopDirectAsync(false));
        _directCancel = Button("取消当前 AI 请求", 132, async (s, e) => await StopDirectAsync(true));
        actions.Controls.AddRange(new Control[] { _directStart, _directStop, _directCancel });
        page.Controls.Add(actions, 0, 8);
        var migration = Row();
        _directImport = Button("导入 旧版", 147, (s, e) => ImportDirectProfiles());
        _importedDirect = Choice("从 旧版 导入的配置", 244, "选择已导入的配置");
        _importedDirect.SelectionChangeCommitted += (s, e) => {
            int index = _importedDirect.SelectedIndex - 1;
            if (index < 0 || index >= _legacyDirect.Count) return;
            SetDirectEditor(_legacyDirect[index]);
            _directMessage = "已填入历史配置。保存后应用到当前 QQ 账号。";
            UpdateControls();
        };
        migration.Controls.AddRange(new Control[] { _directImport, _importedDirect });
        page.Controls.Add(migration, 0, 9);
        page.Controls.Add(Button("高级参数", 105, (s, e) => {
            _directAdvanced.Visible = !_directAdvanced.Visible;
            page.RowStyles[11].Height = _directAdvanced.Visible ? 65 : 0;
        }), 0, 10);
        _directOutput = new NumericUpDown { Minimum = 0, Maximum = 32768, Width = 80, AccessibleName = "输出 Token 上限，0 使用默认" };
        _directAdvanced = Row();
        _directAdvanced.Controls.AddRange(new Control[] { Tag("超时秒数", 82), _directTimeout,
            Tag("输出 Token", 91), _directOutput, Tag("0 使用默认上限", 128) });
        page.Controls.Add(_directAdvanced, 0, 11);
        page.RowStyles[11].Height = 0;
        _directAdvanced.Visible = false;
        _directStatus = Notice();
        page.Controls.Add(_directStatus, 0, 12);
        _directFeedback = Paragraph();
        page.Controls.Add(_directFeedback, 0, 13);
        return ScrollWorkspace(page, 565);
    }

    private static Control DirectField(string title, Control editor)
    {
        var row = Grid(88, -1);
        editor.Dock = DockStyle.Fill;
        row.Controls.Add(Tag(title, 82), 0, 0);
        row.Controls.Add(editor, 1, 0);
        return row;
    }

    private void LoadDirectControls(string account)
    {
        if (_directProvider == null) return;
        _directMessage = "";
        try
        {
            SetDirectEditor(IsQqId(account) ? DirectPreference.Load(Profile, account) : new DirectPreference());
            LoadDirectCatalog(account);
            UpdateImportedDirect(DirectPreference.Imported(Profile));
        }
        catch (Exception)
        {
            SetDirectEditor(new DirectPreference());
            _accountDirect = new DirectPreference[0];
            _savedDirect.Items.Clear();
            _directMessage = "无法读取当前账号的加密配置。可重新保存配置。";
        }
    }

    private void SetDirectEditor(DirectPreference preference)
    {
        _editedDirect = preference.Copy();
        _loadingDirect = true;
        try
        {
            int index = Array.IndexOf(LegacyProviderIds, preference.Provider);
            if (index < 0) index = Array.FindIndex(_directProviders, value => value[0] == preference.Provider);
            _directProvider.SelectedIndex = index < 0 ? 9 : index;
            _directEndpoint.Text = preference.Endpoint;
            _directProtocol.SelectedIndex = preference.Protocol == "responses" ? 1 : 0;
            _directModel.Text = preference.Model;
            _directKey.Text = preference.Key;
            _directTimeout.Value = preference.Timeout;
            _directAuto.Checked = preference.Automatic;
            _directName.Text = preference.Name;
            _directOutput.Value = preference.Output;
        }
        finally { _loadingDirect = false; }
        RefreshEffort(preference.Effort);
        LoadRoleEditor();
    }

    private void LoadDirectCatalog(string account)
    {
        _accountDirect = IsQqId(account) ? DirectPreference.SavedProfiles(Profile, account) : new DirectPreference[0];
        _savedDirect.Items.Clear();
        foreach (var value in _accountDirect) _savedDirect.Items.Add(value.Name.Length == 0 ? value.Provider + " · " + value.Model : value.Name);
        _savedDirect.SelectedIndex = _accountDirect.ToList().FindIndex(item => item.Id == _editedDirect.Id);
    }

    private Dictionary<string, object> EffortData
    {
        get { return _effortData ?? (_effortData = AccountPolicy.ReadObject(Path.Combine(_viridis, "model-effort.json"))); }
    }

    private string EffortSelection()
    {
        int index = Array.IndexOf(_effortLabels, _directEffort.Text);
        return index < 0 ? "auto" : _effortCodes[index];
    }

    private void RefreshEffort(string preferred = null)
    {
        if (_loadingDirect || _directEffort == null) return;
        string selected = preferred ?? EffortSelection();
        _directEffort.Items.Clear();
        _directEffort.Items.Add(_effortLabels[0]);
        Uri uri;
        if (Uri.TryCreate(_directEndpoint.Text.Trim(), UriKind.Absolute, out uri) &&
            (uri.IsLoopback || Json.Value(Json.Child(EffortData, "hosts"), uri.Host) == _directProvider.Text))
        {
            string protocol = _directProtocol.SelectedIndex == 1 ? "responses" : "chat";
            var rules = Json.Array(EffortData, "rules") ?? new object[0];
            foreach (var entry in rules)
            {
                var rule = ((System.Collections.IEnumerable)entry).Cast<object>().Select(value => value.ToString()).ToArray();
                if (rule[0] != _directProvider.Text || rule[1] != "*" && rule[1] != protocol ||
                    !rule[2].Split(' ').Contains(_directModel.Text.Trim())) continue;
                string choices = (rule[4].Length > 0 ? "on " : "") + (rule[5].Length > 0 ? "off " : "") + rule[6];
                for (int i = 1; i < _effortCodes.Length; i++)
                    if (choices.Split(' ').Contains(_effortCodes[i])) _directEffort.Items.Add(_effortLabels[i]);
                break;
            }
        }
        int previous = Array.IndexOf(_effortCodes, selected);
        _directEffort.SelectedIndex = previous >= 0 && _directEffort.Items.Contains(_effortLabels[previous]) ? _directEffort.Items.IndexOf(_effortLabels[previous]) : 0;
    }

    private void DetectDirectAddress()
    {
        Uri uri;
        if (!Uri.TryCreate(_directEndpoint.Text.Trim(), UriKind.Absolute, out uri))
        { _directMessage = "请先输入完整的 API 地址。"; UpdateControls(); return; }
        string provider = Json.Value(Json.Child(EffortData, "hosts"), uri.Host);
        string protocol = uri.AbsolutePath.TrimEnd('/').EndsWith("/responses", StringComparison.Ordinal) ? "responses" :
            uri.AbsolutePath.TrimEnd('/').EndsWith("/chat/completions", StringComparison.Ordinal) ? "chat" : "";
        if (provider.Length == 0 && protocol.Length == 0)
        { _directMessage = "此地址无法确定服务商及接口，请按服务方的文档选择。"; UpdateControls(); return; }
        _loadingDirect = true;
        try
        {
            _directProvider.SelectedIndex = provider.Length > 0 ? Array.FindIndex(_directProviders, entry => entry[0] == provider) : 9;
            if (protocol.Length > 0) _directProtocol.SelectedIndex = protocol == "responses" ? 1 : 0;
        }
        finally { _loadingDirect = false; }
        RefreshEffort();
        _directMessage = "已根据地址识别。点击「检查服务连接」查询实际模型列表。";
        UpdateControls();
    }

    private DirectPreference ReadDirectEditor()
    {
        return new DirectPreference {
            Provider = _directProvider.Text, Endpoint = _directEndpoint.Text.Trim(), Key = _directKey.Text.Trim(),
            Protocol = _directProtocol.SelectedIndex == 1 ? "responses" : "chat", Model = _directModel.Text.Trim(),
            Automatic = _directAuto.Checked, Timeout = (int)_directTimeout.Value,
            Id = _editedDirect.Id, Name = _directName.Text.Trim(), Output = (int)_directOutput.Value,
            Effort = EffortSelection(), Role = new Dictionary<string, object>(_editedDirect.Role)
        };
    }

    private void UpdateImportedDirect(IList<DirectPreference> entries)
    {
        _legacyDirect = entries;
        _importedDirect.Items.Clear();
        _importedDirect.Items.Add("选择已导入的配置");
        foreach (var entry in entries) _importedDirect.Items.Add(entry.Name.Length == 0 ? entry.Provider : entry.Name);
        _importedDirect.SelectedIndex = 0;
    }

    private void ImportDirectProfiles()
    {
        using (var dialog = new OpenFileDialog { Title = "选择 旧版 的 model-profiles.dpapi",
            Filter = "旧版 加密配置 (*.dpapi)|*.dpapi" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                UpdateImportedDirect(DirectPreference.Import(Profile, dialog.FileName));
                _directMessage = "已读取旧版模型和角色配置。请在本机填写要使用的密钥。";
            }
            catch (Exception) { _directMessage = "导入失败。请选择当前 Windows 用户保存的 旧版 模型配置。"; }
        }
        UpdateControls();
    }

    private Dictionary<string, object> DirectWire(DirectPreference value)
    {
        var fields = value.ToRecord();
        fields["role"] = RoleAssets.Effective(value.Role);
        fields["kind"] = value.Kind;
        fields["maxTokenField"] = value.Provider == "Kimi / 月之暗面" || value.Provider == "豆包 / 火山方舟" ||
            value.Provider == "OpenAI GPT" || value.Provider == "MiniMax" ? "max_completion_tokens" : "max_tokens";
        if (value.Kind == "codex" || value.Kind == "claude")
        {
            string program = FindDirectExecutable(value.Kind);
            if (program.Length == 0) throw new InvalidOperationException("未发现对应的本机安装。");
            fields["program"] = program;
        }
        return fields;
    }

    private static string FindDirectExecutable(string kind)
    {
        string name = kind == "codex" ? "codex.exe" : "claude.exe";
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (!Path.IsPathRooted(directory)) continue;
            string target = Path.Combine(directory, name);
            if (File.Exists(target)) return target;
        }
        if (kind == "claude")
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "npm", "node_modules", "@anthropic-ai", "claude-code");
            string manifest = Path.Combine(root, "package.json");
            if (!File.Exists(manifest)) return "";
            var metadata = AccountPolicy.ReadObject(manifest);
            if (Json.Value(metadata, "name") != "@anthropic-ai/claude-code") return "";
            string entry = Json.Value(Json.Child(metadata, "bin"), "claude");
            if (entry != "bin/claude.exe" && entry != "cli.js" && entry != "./cli.js") return "";
            string cli = Path.GetFullPath(Path.Combine(root, entry));
            return File.Exists(cli) ? cli : "";
        }
        foreach (var process in Process.GetProcessesByName("codex"))
        {
            using (process)
            {
                try
                {
                    string path = process.MainModule.FileName;
                    if (string.Equals(Path.GetFileName(path), "codex.exe", StringComparison.OrdinalIgnoreCase)) return path;
                }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        return "";
    }

    private async Task CheckDirectAsync()
    {
        if (_directBusy || _closing) return;
        _directBusy = true;
        _directMessage = "正在检查程序、鉴权或模型列表…";
        UpdateControls();
        try
        {
            var preferences = ReadDirectEditor();
            if (preferences.Kind == "dsh" && preferences.Endpoint.TrimEnd('/') == "http://127.0.0.1:3080")
            {
                string detected = await FindDshAddressAsync();
                if (detected.Length > 0) preferences.Endpoint = _directEndpoint.Text = detected;
            }
            var arguments = DirectWire(preferences);
            arguments.Remove("role");
            var start = new ProcessStartInfo(_node, "\"" + Path.Combine(_viridis, "direct-probe.mjs") + "\"") {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _viridis,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables.Remove("NODE_OPTIONS");
            using (var process = Process.Start(start))
            {
                var reply = process.StandardOutput.ReadToEndAsync();
                var ignored = process.StandardError.ReadToEndAsync();
                byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(arguments));
                await process.StandardInput.BaseStream.WriteAsync(bytes, 0, bytes.Length);
                process.StandardInput.Close();
                if (await Task.WhenAny(reply, Task.Delay(16000)) != reply) { process.Kill(); throw new TimeoutException(); }
                var frame = Json.Object(Json.Parse(await reply));
                await ignored;
                if (!Json.Flag(frame, "ok")) throw new InvalidOperationException(Json.Value(frame, "error"));
                var data = Json.Child(frame, "data");
                _directMessage = Json.Value(data, "detail") + " " + Json.Value(data, "version");
                var names = Json.Array(data, "models");
                if (names != null)
                {
                    string chosen = _directModel.Text;
                    _directModel.Items.Clear();
                    _directModel.Items.AddRange(names);
                    _directModel.Text = chosen;
                }
            }
        }
        catch (TimeoutException) { _directMessage = "检查超时，请核对地址或程序状态。"; }
        catch (Exception ex) { _directMessage = RedactDirect(ex.Message); }
        finally { _directBusy = false; UpdateControls(); }
    }

    private static async Task<string> FindDshAddressAsync()
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("DeepSeek Harness"))
        {
            using (process) ids.Add(process.Id);
        }
        if (ids.Count == 0) return "";
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netstat.exe"), "-ano -p TCP") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        using (var proc = Process.Start(start))
        {
            var output = proc.StandardOutput.ReadToEndAsync();
            if (await Task.WhenAny(output, Task.Delay(4200)) != output) { proc.Kill(); return ""; }
            var matches = System.Text.RegularExpressions.Regex.Matches(await output,
                @"(?m)^\s*TCP\s+127\.0\.0\.1:(\d+)\s+\S+\s+LISTENING\s+(\d+)\s*$");
            var ports = matches.Cast<System.Text.RegularExpressions.Match>().Where(line => ids.Contains(int.Parse(line.Groups[2].Value)))
                .Select(line => line.Groups[1].Value).Distinct().ToArray();
            return ports.Length == 1 ? "http://127.0.0.1:" + ports[0] : "";
        }
    }

    private async Task<bool> SaveDirectAsync()
    {
        if (_directBusy || !IsQqId(SelectedAccount) || _closing) return false;
        string profile = Profile, account = SelectedAccount;
        var save = ReadDirectEditor();
        if (_accountDirect.Any(item => item.Id == save.Id &&
            (item.Model != save.Model || item.Provider != save.Provider || item.Protocol != save.Protocol)))
            save.Id = Guid.NewGuid().ToString("N");
        if (_accountDirect.Count >= 64 && !_accountDirect.Any(item => item.Id == save.Id))
        { _directMessage = "当前账号已保存 64 个模型配置。"; UpdateControls(); return false; }
        _directBusy = true;
        UpdateControls();
        try
        {
            await Task.Run(() => {
                save.Save(profile, account);
                if (save.Automatic)
                {
                    var external = BridgePreference.Load(profile, account);
                    if (external.StartQqBridge) { external.StartQqBridge = false; external.Save(profile, account); }
                }
            });
            if (save.Automatic) { _bridgeAuto.Checked = false; _bridgePreference.StartQqBridge = false; }
            _editedDirect = save;
            LoadDirectCatalog(account);
            _directMessage = "本账号的配置已加密保存。";
            return true;
        }
        catch (Exception) { _directMessage = "保存失败，请核对本机配置目录。"; return false; }
        finally { _directBusy = false; UpdateControls(); }
    }

    private async Task StartDirectAsync(bool automatic)
    {
        var session = _session;
        if (_directBusy || _startingBridge || !_ready || !Current(session) || Mock && !_qaRelay) return;
        _directBusy = true;
        try
        {
            if (!_groupSendEnabled) throw new InvalidOperationException("当前 QQ 会话为只读。允许此会话发送后再启用直接处理。");
            var config = automatic ? DirectPreference.Load(Profile, session.Account) : ReadDirectEditor();
            var parameters = DirectWire(config);
            await session.ConfigureDirectAsync(_generation, parameters);
            if (!Current(session)) return;
            _activeBridgeKind = "direct";
            _activeBridgePort = 0;
            await StopOwnedBridgeAsync();
            await RefreshBridgeStateAsync(session);
            _directMessage = "本账号已使用直接处理。菜单切换或收进托盘时仍可处理。";
        }
        catch (Exception ex) { _directMessage = RedactDirect(ex.Message); }
        finally { _directBusy = false; UpdateControls(); }
    }

    private async Task StopDirectAsync(bool cancel)
    {
        var session = _session;
        if (_activeBridgeKind != "direct" || !Current(session) || _directBusy) return;
        _directBusy = true;
        try
        {
            if (cancel)
            {
                var reply = await DataAsync(session, "cancel_direct_request");
                _directMessage = "已请求取消 " + Json.Value(reply, "cancelled") + " 项后台处理。";
            }
            else
            {
                await session.ConfigureBridgeAsync(_generation, "off", "", 0, "");
                _activeBridgeKind = "";
                _directRuntime = null;
                _directMessage = "直接处理已停止。";
            }
        }
        catch (Exception ex) { _directMessage = RedactDirect(ex.Message); }
        finally { _directBusy = false; UpdateControls(); }
    }

    private string RedactDirect(string message)
    {
        return _directKey.Text.Length == 0 ? message : message.Replace(_directKey.Text, "（凭据已隐藏）");
    }

    private void UpdateDirectControls(bool editable)
    {
        if (_directProvider == null) return;
        string value = _directProvider.Text;
        bool cli = value == "Codex" || value == "Claude Code";
        bool dsh = value == "DSH";
        bool ready = editable && !_directBusy;
        _directProvider.Enabled = _directTimeout.Enabled = ready;
        _directEndpoint.Enabled = _directKey.Enabled = ready && !cli;
        _directProtocol.Enabled = _directModel.Enabled = ready && !cli && !dsh;
        _directEffort.Enabled = ready && !cli && !dsh && _directEffort.Items.Count > 1;
        _savedDirect.Enabled = _directName.Enabled = ready;
        _directAccount.Text = "当前账号 · " + (IsQqId(SelectedAccount) ? SelectedAccount : "未选择 QQ 账号");
        _directCheck.Enabled = ready;
        _directSave.Enabled = ready && IsQqId(SelectedAccount);
        _directAuto.Enabled = _directSave.Enabled && !dsh;
        _directImport.Enabled = _importedDirect.Enabled = ready;
        _directStart.Enabled = ready && _ready && _session != null && !dsh;
        _directStop.Enabled = _directCancel.Enabled = ready && _activeBridgeKind == "direct";
        string status = Json.Value(_directRuntime, "last");
        var pending = Json.Array(_directRuntime, "pending");
        _directStatus.Text = _activeBridgeKind == "direct" ? (_automationPaused ? "直接处理已暂停" : "直接处理") +
            " · 进行中 " + (pending == null ? 0 : pending.Length) +
            " · 成功 " + Json.Value(_directRuntime, "succeeded") + "  " + status : "直接处理未启用";
        _directFeedback.Text = _directMessage.Length > 0 ? _directMessage : dsh ?
            "可检查本机 DSH API 和官方授权。自动提交需要可核验的会话级工具限制。" :
            "启用后由此账号选中的服务处理文字，结果经白名单返回原会话。使用模型可能消耗您已有的额度。";
    }
}
