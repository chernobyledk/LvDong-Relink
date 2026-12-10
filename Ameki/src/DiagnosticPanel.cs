using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class MainForm
{
    private static readonly string[] DiagnosticStages = { "账号连接", "消息接收", "消息队列", "本地命令", "消息后端", "消息返回", "消息发送" };
    private ComboBox _diagAccount, _diagModule, _diagTime, _diagLevel;
    private Label _diagSummary;
    private Button _diagRun, _diagExport, _diagCopy;
    private Label[] _diagRoute;
    private ReadOnlyTable _diagTable;
    private TextBox _diagDetails;
    private DiagnosticReport _diagReport;
    private DiagnosticEntry[] _visibleDiagnostics = new DiagnosticEntry[0];
    private bool _diagnosing, _renderingDiagnostic;
    private readonly Queue<Tuple<string, DateTime, bool>> _diagnosticStops = new Queue<Tuple<string, DateTime, bool>>();

    private void RecordDiagnosticStop(string id, Dictionary<string, object> frame)
    {
        if (Json.Value(frame, "phase") != "stopped") return;
        var outcome = Json.Value(Json.Child(frame, "cleanup"), "outcome");
        _diagnosticStops.Enqueue(Tuple.Create(id, DateTime.UtcNow, outcome == "success"));
        if (_diagnosticStops.Count > 48) _diagnosticStops.Dequeue();
    }

    private Control BuildDiagnosticsOverview()
    {
        var page = Stack(38, 26, 48, 36, -1, 51);
        var actions = Row();
        _diagRun = Button("一键自动诊断", 135, async (s, e) => await DiagnoseAsync(), true);
        _diagCopy = Button("复制摘要", 94, (s, e) => CopyDiagnostic());
        _diagExport = Button("导出报告", 94, (s, e) => ExportDiagnostic());
        _diagCopy.Enabled = _diagExport.Enabled = false;
        actions.Controls.AddRange(new Control[] { _diagRun, _diagCopy, _diagExport });
        page.Controls.Add(actions, 0, 0);
        _diagSummary = Notice("读取本机会话、链路和组件状态。报告使用账号别名及结构化记录。");
        page.Controls.Add(_diagSummary, 0, 1);
        var route = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = DiagnosticStages.Length, Margin = Padding.Empty };
        _diagRoute = new Label[DiagnosticStages.Length];
        for (int i = 0; i < DiagnosticStages.Length; i++)
        {
            route.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / DiagnosticStages.Length));
            int stage = i;
            var label = Notice(DiagnosticStages[i] + "\r\n—");
            label.TextAlign = ContentAlignment.MiddleCenter;
            label.Margin = new Padding(0, 2, 4, 3);
            label.BackColor = Color.White;
            label.Cursor = Cursors.Hand;
            label.Click += (s, e) => {
                if (!_diagModule.Items.Contains(DiagnosticStages[stage])) return;
                _diagModule.SelectedItem = DiagnosticStages[stage];
                _diagLevel.SelectedIndex = 1;
            };
            route.Controls.Add(label, i, 0);
            _diagRoute[i] = label;
        }
        page.Controls.Add(route, 0, 2);
        var filters = Row();
        _diagAccount = Choice("账号与实例", 133, "所有账号");
        _diagModule = Choice("模块", 107, "所有模块");
        _diagTime = Choice("时间范围", 109, "全部时间", "近 15 分钟", "近 1 小时", "近 24 小时");
        _diagLevel = Choice("问题等级", 116, "重点问题", "全部状态", "正常", "警告", "故障", "未启动", "未配置", "无法确认");
        filters.Controls.AddRange(new Control[] { _diagAccount, _diagModule, _diagTime, _diagLevel });
        foreach (var field in new[] { _diagAccount, _diagModule, _diagTime, _diagLevel })
            field.SelectedIndexChanged += (s, e) => RenderDiagnosticReport();
        page.Controls.Add(filters, 0, 3);

        _diagTable = new ReadOnlyTable("时间", "范围", "模块", "状态", "观察") { AccessibleName = "诊断模块状态和事件" };
        for (int i = 0; i < 4; i++) _diagTable.Columns[i].FillWeight = 67;
        _diagTable.Columns[4].FillWeight = 237;
        _diagTable.SelectionChanged += (s, e) => RenderDiagnosticDetail();
        page.Controls.Add(_diagTable, 0, 4);
        _diagDetails = Detail("诊断说明与处理建议");
        page.Controls.Add(_diagDetails, 0, 5);
        return page;
    }

    private sealed class AccountCheck
    {
        internal string Id, Alias;
        internal ViridisSession Session;
        internal bool Active, HasError;
    }

    private async Task DiagnoseAsync()
    {
        if (_diagnosing || _closing) return;
        _diagnosing = true;
        _diagRun.Enabled = _diagCopy.Enabled = _diagExport.Enabled = false;
        _diagSummary.Text = "正在读取本机状态和鉴权快照…";
        string selected = SelectedAccount, profile = Profile;
        var selectedSession = _session;
        var accounts = new List<AccountCheck>();
        var ids = _managed.Keys.Concat(_accountRows.Where(row => row.Length > 0).Select(row => row[0]))
            .Concat(_diagnosticStops.Select(entry => entry.Item1))
            .Concat(new[] { selected }).Where(IsQqId).Distinct().Take(24).ToArray();
        for (int i = 0; i < ids.Length; i++)
        {
            var id = ids[i];
            ManagedAccount account;
            _managed.TryGetValue(id, out account);
            accounts.Add(new AccountCheck { Id = id, Alias = "账号 " + (i + 1), Active = id == selected,
                Session = account == null ? (id == selected ? selectedSession : null) : account.Session,
                HasError = account != null && account.Error.Length > 0 });
        }
        var report = new DiagnosticReport(ReleaseName, Mock ? "模拟会话" : _backupMode ? "UIA 备用模式" : "Relink Core");
        bool backupMode = _backupMode, bound = _backupBound != null;
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(9)))
        try
        {
            var sessions = accounts.Select(async item => {
                if (item.Session == null || item.Session.Stopping) return null;
                try { return await item.Session.ReadDiagnosticSnapshotAsync(deadline.Token); }
                catch (Exception) { return null; }
            }).ToArray();
            var dependencies = Task.Run(() => CheckDiagnosticFiles(report, profile, accounts), deadline.Token);
            var usage = MeasureResourcesAsync();
            QqBridgeInstallation bridge = null;
            try { bridge = CurrentQqConsole(); } catch (Exception) { }
            var status = bridge == null ? Task.FromResult<Dictionary<string, object>>(null) : bridge.ConsoleStatusAsync();
            var snapshots = await Task.WhenAll(sessions);
            await dependencies;
            var usageText = await usage;
            var bridgeFrame = await status;
            if (_closing) return;

            report.Add("本机", "运行资源", "app-resources", DiagnosticLevel.Normal, usageText);
            report.Add("本机", "UIA 备用", "uia-state", backupMode ? (bound ? DiagnosticLevel.Normal : DiagnosticLevel.Unknown) : DiagnosticLevel.Stopped,
                backupMode ? bound ? "已核对官方客户端的当前会话。" : "备用模式启用，尚未核对客户端会话。" : "当前使用核心路径。");
            report.Add("本机", "多账号协作", "managed-instances", DiagnosticLevel.Normal,
                "已发现或管理 " + accounts.Count + " 个账号，收到 " + snapshots.Count(frame => frame != null) + " 份鉴权快照。");
            var selectedScope = accounts.FirstOrDefault(item => item.Active);
            bool qqKnown = _qqBridgeInstall != null;
            report.Add("本机", "QQBridge", "bridge-console", bridgeFrame != null ? DiagnosticLevel.Normal :
                bridge != null ? DiagnosticLevel.Unknown : qqKnown ? DiagnosticLevel.Stopped : DiagnosticLevel.Unconfigured,
                bridgeFrame != null ? "本机控制台的鉴权状态接口已响应。业务双向由会话链路记录。" :
                bridge != null ? "发现候选组件，控制台鉴权状态未证实。" :
                qqKnown ? "已识别匹配的安装，未见选中账号的运行证据。" : "未识别到支持的安装。");
            bool astrConnected = snapshots.Any(frame => Json.Value(frame, "reverse") == "connected");
            report.Add("本机", "AstrBot", "astrbot-connection", astrConnected ? DiagnosticLevel.Normal :
                _astrInstall != null ? DiagnosticLevel.Unknown : DiagnosticLevel.Unconfigured,
                astrConnected ? "OneBot 反向握手已核验。登录或模型推理状态需分别检查。" : _astrInstall != null ?
                "已识别安装，但未核验 AstrBot 当前业务。" : "未识别到支持的安装。");
            if (accounts.Count == 0) report.Add("本机", "账号连接", "no-account", DiagnosticLevel.Unconfigured, "尚未选择或发现账号。");
            bool activeUnchanged = selected == SelectedAccount && ReferenceEquals(selectedSession, _session);
            for (int i = 0; i < accounts.Count; i++)
            {
                var item = accounts[i];
                if (item.HasError)
                    report.Add(item.Alias, "实例管理", "local-instance-error", DiagnosticLevel.Fault, "账号管理记录到实例异常。",
                        "在账号中心查看当前实例和终止回执。");
                if (item.Session == null || item.Session.Stopping)
                    report.Add(item.Alias, "账号连接", "session-stopped", item.Session == null ? DiagnosticLevel.Stopped : DiagnosticLevel.Warning,
                        item.Session == null ? "当前没有受管核心会话。" : "正在等待终止。");
                else report.ReadSnapshot(item.Alias, snapshots[i], item.Active && activeUnchanged, _ready,
                    item.Session.Connected);
                foreach (var stop in _diagnosticStops.Where(entry => entry.Item1 == item.Id))
                    report.AddStop(item.Alias, stop.Item2, stop.Item3);
            }
            _diagReport = report;
            _renderingDiagnostic = true;
            _diagAccount.Items.Clear();
            _diagAccount.Items.Add("所有账号");
            _diagAccount.Items.Add("本机");
            foreach (var item in accounts) _diagAccount.Items.Add(item.Alias + " · " + item.Id);
            _diagAccount.SelectedIndex = selectedScope != null ? accounts.IndexOf(selectedScope) + 2 : 0;
            _diagModule.Items.Clear();
            _diagModule.Items.Add("所有模块");
            _diagModule.Items.AddRange(report.Entries.Select(entry => entry.Module).Distinct().OrderBy(x => x).ToArray());
            _diagModule.SelectedIndex = 0;
        }
        catch (Exception)
        {
            _diagReport = report;
            report.Add("本机", "诊断", "snapshot-incomplete", DiagnosticLevel.Unknown, "诊断未能完成全部检查。",
                "确认应用与组件仍在运行，然后再次执行只读诊断。");
        }
        finally
        {
            _renderingDiagnostic = false;
            _diagnosing = false;
            if (!_closing)
            {
                _diagRun.Enabled = true;
                _diagCopy.Enabled = _diagExport.Enabled = _diagReport != null;
                RenderDiagnosticReport();
            }
        }
    }

    private void CheckDiagnosticFiles(DiagnosticReport report, string profile, IList<AccountCheck> accounts)
    {
        string[] items = { _node, _manager, Path.Combine(_viridis, "contract.v2.json"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView2Loader.dll") };
        int count = items.Count(File.Exists);
        string node = NumericVersion(_node);
        report.Add("本机", "依赖与版本", "dependencies", count == items.Length ? DiagnosticLevel.Normal : DiagnosticLevel.Fault,
            "核对到 " + count + "/" + items.Length + " 个交付文件。便携 Node " + node + "，CLR " + Environment.Version +
            "，" + (Environment.Is64BitProcess ? "x64 进程" : "32 位进程") + "。",
            count == items.Length ? "公开预览文件齐备。" : "核对安装包及其可用的运行依赖。");
        try
        {
            var contract = AccountPolicy.ReadObject(Path.Combine(_viridis, "contract.v2.json"));
            bool match = Json.Value(contract, "protocol") == "2" && Json.Value(contract, "featureVersion") == PeripheralVersion;
            report.Add("本机", "依赖与版本", "contract", match ? DiagnosticLevel.Normal : DiagnosticLevel.Fault,
                match ? "桌面和 viridis 的交付契约版本一致。" : "桌面与 viridis 交付契约不匹配。");
        }
        catch (Exception) { report.Add("本机", "依赖与版本", "contract-read", DiagnosticLevel.Fault, "无法读取运行契约。"); }
        report.Add("本机", "网络", "network-scope", DiagnosticLevel.Unknown,
            "回环就绪由各实例的鉴权快照验证。外网、代理和第三方资源未主动拨测。");
        foreach (var item in accounts)
        {
            try
            {
                var setting = DirectPreference.Load(profile, item.Id);
                bool configured = setting.Kind != "api" || setting.Model.Length > 0;
                string provider = setting.Kind == "codex" ? "Codex" : setting.Kind == "claude" ? "Claude Code" :
                    setting.Kind == "dsh" ? "DSH" : "AI API";
                bool local = setting.Kind == "claude" || setting.Kind == "codex";
                bool toolFound = !local || (configured && FindDirectExecutable(setting.Kind).Length > 0);
                report.Add(item.Alias, provider, "direct-config", !configured ? DiagnosticLevel.Unconfigured :
                    !toolFound ? DiagnosticLevel.Warning : DiagnosticLevel.Unknown,
                    !configured ? "当前配置未选择模型。" : local ? toolFound ? "可定位本机程序，登录与推理未主动探测。" :
                    "配置已选择本机工具，但未定位启动程序。" :
                    setting.Kind == "dsh" ? "已保存 DSH 配置，安全会话能力需在连接页检查。" :
                    "已读取加密模型配置。鉴权及推理状态由已有请求记录确定。",
                    configured ? "可在 AI 直接连接页面执行单独的只读连接检查。" : "");
                int docs = RoleAssets.Keys.Count(key => Json.Value(setting.Role, key).Length > 0);
                report.Add(item.Alias, "角色与上下文", "role-assets", docs > 0 ? DiagnosticLevel.Normal : DiagnosticLevel.Unconfigured,
                    "配置中有 " + docs + " 份自定义 Markdown 资料。",
                    "角色资料与可发送的 Markdown 消息是独立功能。");
            }
            catch (Exception)
            {
                report.Add(item.Alias, "配置文件", "direct-config-read", DiagnosticLevel.Fault, "无法读取当前账号的加密模型配置。",
                    "确认 Windows 用户及配置权限，保留原文件后再处理。");
            }
            try
            {
                AccountPolicy.Load(profile, item.Id);
                bool libraries = Directory.Exists(Path.Combine(profile, "libraries", item.Id));
                report.Add(item.Alias, "数据存储", "local-store", DiagnosticLevel.Normal,
                    libraries ? "访问策略可读取，已发现账号专用资料目录。" : "访问策略可读取，当前未有账号资料目录。",
                    "资料内容和聊天正文未进入诊断报告。");
            }
            catch (Exception) { report.Add(item.Alias, "数据存储", "account-store-read", DiagnosticLevel.Fault, "访问策略或资料目录无法读取。"); }
        }
    }

    private static string NumericVersion(string path)
    {
        if (!File.Exists(path)) return "未找到";
        var value = FileVersionInfo.GetVersionInfo(path);
        return value.FileMajorPart + "." + value.FileMinorPart + "." + value.FileBuildPart;
    }

    private static async Task<string> MeasureResourcesAsync()
    {
        try
        {
            using (var self = Process.GetCurrentProcess())
            {
                var elapsed = Stopwatch.StartNew();
                var before = self.TotalProcessorTime;
                await Task.Delay(260);
                self.Refresh();
                double fraction = (self.TotalProcessorTime - before).TotalMilliseconds /
                    Math.Max(1, elapsed.Elapsed.TotalMilliseconds * Environment.ProcessorCount);
                return "桌面进程 CPU " + (100 * fraction).ToString("F1") + "%（短时采样），工作集 " +
                    (self.WorkingSet64 / (1024 * 1024)) + " MiB。每账号管理器运行时间见实例记录。";
            }
        }
        catch (Exception) { return "本机未提供本次 CPU 或内存采样。"; }
    }

    private void RenderDiagnosticReport()
    {
        if (_diagReport == null || _renderingDiagnostic || _diagTable == null) return;
        string alias = _diagAccount.Text.Split(new[] { " · " }, StringSplitOptions.None)[0];
        var source = _diagReport.Entries.Where(row => alias == "所有账号" || row.Account == alias || row.Account == "本机").ToArray();
        string module = _diagModule.Text;
        var age = _diagTime.SelectedIndex == 1 ? TimeSpan.FromMinutes(15) : _diagTime.SelectedIndex == 2 ? TimeSpan.FromHours(1) :
            _diagTime.SelectedIndex == 3 ? TimeSpan.FromHours(24) : TimeSpan.MaxValue;
        bool issues = _diagLevel.SelectedIndex == 0;
        int level = _diagLevel.SelectedIndex - 2;
        _visibleDiagnostics = source.Where(row =>
            (module == "所有模块" || row.Module == module) && (DateTime.UtcNow - row.Time <= age) &&
            (issues ? row.Level == DiagnosticLevel.Warning || row.Level == DiagnosticLevel.Fault || row.Level == DiagnosticLevel.Unknown :
                level < 0 || (int)row.Level == level))
            .OrderBy(row => row.Level == DiagnosticLevel.Fault ? 0 : row.Level == DiagnosticLevel.Warning ? 1 : 2)
            .ThenByDescending(row => row.Time).ToArray();
        _diagTable.SetRows(_visibleDiagnostics.Select(row => new[] { row.Time.ToLocalTime().ToString("HH:mm:ss"), row.Account, row.Module,
            DiagnosticEntry.LevelText(row.Level), row.Message }).ToArray());
        int faults = source.Count(row => !row.Historical && row.Level == DiagnosticLevel.Fault);
        int warnings = source.Count(row => !row.Historical && row.Level == DiagnosticLevel.Warning);
        _diagSummary.Text = _diagReport.Mode + " · " + _diagReport.TakenAt.ToLocalTime().ToString("HH:mm:ss") + " · 故障 " +
            faults + " · 警告 " + warnings + " · 显示 " + _visibleDiagnostics.Length + " 项";
        for (int i = 0; i < _diagRoute.Length; i++)
        {
            var step = source.Where(row => row.Module == DiagnosticStages[i] && !row.Historical)
                .OrderBy(row => row.Level == DiagnosticLevel.Fault ? 0 : row.Level == DiagnosticLevel.Warning ? 1 :
                    row.Level == DiagnosticLevel.Unknown ? 2 : 3).FirstOrDefault();
            var tone = step == null ? DiagnosticLevel.Unknown : step.Level;
            _diagRoute[i].Text = DiagnosticStages[i] + "\r\n" + DiagnosticEntry.LevelText(tone);
            _diagRoute[i].ForeColor = tone == DiagnosticLevel.Fault ? Danger : tone == DiagnosticLevel.Warning ?
                Color.SaddleBrown : tone == DiagnosticLevel.Normal ? Accent : Muted;
            _diagRoute[i].BackColor = tone == DiagnosticLevel.Fault ? Color.MistyRose : tone == DiagnosticLevel.Warning ?
                Color.LemonChiffon : tone == DiagnosticLevel.Normal ? Mint : Color.White;
        }
        RenderDiagnosticDetail();
    }

    private void RenderDiagnosticDetail()
    {
        if (_diagDetails == null) return;
        int index = _diagTable.CurrentCell == null ? -1 : _diagTable.CurrentCell.RowIndex;
        if (index < 0 || index >= _visibleDiagnostics.Length)
        {
            _diagDetails.Text = "选择一项诊断，查看证据和处理建议。原始日志位于单独的本机标签。";
            return;
        }
        var row = _visibleDiagnostics[index];
        _diagDetails.Text = row.Module + " · " + row.Code + "\r\n" + row.Message +
            (row.Advice.Length > 0 ? "\r\n" + row.Advice : "");
    }

    private void CopyDiagnostic()
    {
        if (_diagReport == null) return;
        try { Clipboard.SetText(_diagReport.Serialize("summary")); _diagSummary.Text = "已复制脱敏 Markdown 诊断摘要。"; }
        catch (System.Runtime.InteropServices.ExternalException) { _diagSummary.Text = "剪贴板正被占用，可导出报告。"; }
    }

    private void ExportDiagnostic()
    {
        if (_diagReport == null) return;
        using (var picker = new SaveFileDialog { Title = "导出脱敏诊断报告", FileName = "Relink-diagnostic-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            Filter = "Markdown (*.md)|*.md|纯文本 (*.txt)|*.txt|JSON (*.json)|*.json", AddExtension = true })
        {
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            var format = picker.FilterIndex == 3 ? "json" : picker.FilterIndex == 2 ? "txt" : "md";
            try { File.WriteAllText(picker.FileName, _diagReport.Serialize(format), new UTF8Encoding(false)); _diagSummary.Text = "诊断报告已导出。"; }
            catch (IOException) { _diagSummary.Text = "报告写入失败，请选择可写位置。"; }
            catch (UnauthorizedAccessException) { _diagSummary.Text = "报告写入失败，请选择可写位置。"; }
        }
    }
}
