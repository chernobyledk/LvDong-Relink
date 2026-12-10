using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

// The spare transport uses the same ordinary UIA roles as 旧版
// QqUia.Controls.Discover and its ValuePattern editor. It never invokes Send.
internal static class LegacyClientView
{
    internal sealed class Window
    {
        internal IntPtr Handle;
        internal int Pid;
        internal long Born;
        public override string ToString() { return "QQ · PID " + Pid; }
    }
    internal sealed class Snapshot
    {
        internal string Header;
        internal string Anchor;
        internal string Text;
        internal ValuePattern Editor;
    }
    internal static Window[] List()
    {
        var results = new List<Window>();
        foreach (var proc in Process.GetProcessesByName("QQ"))
        {
            using (proc)
            {
                try
                {
                    if (proc.MainWindowHandle != IntPtr.Zero && !proc.HasExited)
                        results.Add(new Window { Pid = proc.Id, Born = proc.StartTime.Ticks, Handle = proc.MainWindowHandle });
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        return results.ToArray();
    }
    private static bool HasClass(AutomationElement element, string name)
    {
        return (element.Current.ClassName ?? "").Split(' ').Contains(name);
    }
    private static AutomationElement Unique(IEnumerable<AutomationElement> elements)
    {
        var pair = elements.Take(2).ToArray();
        return pair.Length == 1 ? pair[0] : null;
    }
    internal static Snapshot Read(Window window, string peer, bool includeText)
    {
        using (var proc = Process.GetProcessById(window.Pid))
        {
            if (proc.HasExited || proc.StartTime.Ticks != window.Born || proc.MainWindowHandle != window.Handle ||
                !string.Equals(proc.ProcessName, "QQ", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("QQ 窗口已变化，请重新选择。");
        }
        var root = AutomationElement.FromHandle(window.Handle);
        if (root == null || root.Current.ProcessId != window.Pid || root.Current.IsOffscreen)
            throw new InvalidOperationException("请把官方 QQ 的聊天窗口展开。");
        var nodes = root.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Take(2500).ToArray();
        var header = Unique(nodes.Where(node => HasClass(node, "chat-header__contact-name")));
        var selected = Unique(nodes.Where(node => HasClass(node, "recent-contact-item") && HasClass(node, "recent-contact-item--selected")));
        var history = Unique(nodes.Where(node => node.Current.AutomationId == "ml-root" || HasClass(node, "message-list")));
        if (header == null || selected == null || history == null || string.IsNullOrWhiteSpace(header.Current.Name))
            throw new InvalidOperationException("找不到能核验的会话。请在 QQ 中打开目标私聊。");
        string title = header.Current.Name.Trim();
        if (MainForm.IsQqId(title) && title != peer)
            throw new InvalidOperationException("客户端标题中的 QQ 号与选定号码不符。");
        var lines = !includeText ? new string[0] : history.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>()
            .Select(node => node.Current.Name).Where(text => !string.IsNullOrWhiteSpace(text)).ToArray();
        var edit = Unique(nodes.Where(node => HasClass(node, "qq-msg-editor")));
        object pattern = null;
        if (edit != null && edit.Current.IsEnabled)
        {
            if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
            {
                edit = Unique(edit.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).Cast<AutomationElement>());
                if (edit != null && edit.Current.IsEnabled) edit.TryGetCurrentPattern(ValuePattern.Pattern, out pattern);
            }
        }
        return new Snapshot {
            Header = title,
            Anchor = string.Join("/", selected.GetRuntimeId()) + ":" + string.Join("/", header.GetRuntimeId()) +
                ":" + string.Join("/", history.GetRuntimeId()),
            Text = string.Join("\r\n", lines.Skip(Math.Max(0, lines.Length - 16)).Select(line => line.Substring(0, Math.Min(400, line.Length)))),
            Editor = pattern as ValuePattern
        };
    }
}

internal sealed partial class MainForm
{
    private bool _backupMode, _backupSwitching, _backupReading;
    private ComboBox _backupWindows;
    private TextBox _backupPeer, _backupInput, _backupDraft;
    private Label _backupNotice, _backupHeader;
    private Button _backupToggle, _backupScan, _backupRead, _backupGenerate, _backupWrite, _backupCancel, _backupCopy;
    private LegacyClientView.Window _backupWindow;
    private LegacyClientView.Snapshot _backupBound;
    private string _backupAccount = "", _backupPeerBound = "";
    private CancellationTokenSource _backupRequest;

    private Control BuildBackup()
    {
        var page = Stack(48, 47, 45, 44, 35, 30, -1, 43, 34);
        page.Controls.Add(Title("老年备用模式"), 0, 0);
        page.Controls.Add(Paragraph("使用官方 QQ 客户端的无障碍接口。先打开获准的私聊，核对账号与对方号码，然后读取、整理草稿。"), 0, 1);
        var mode = Row();
        _backupToggle = Button("切换到备用模式", 149, async (s, e) => await ToggleBackupAsync(), true);
        _backupScan = Button("查找 QQ 窗口", 124, async (s, e) => await ScanBackupAsync());
        mode.Controls.AddRange(new Control[] { _backupToggle, _backupScan });
        page.Controls.Add(mode, 0, 2);
        var bind = Row();
        _backupWindows = Choice("选择 QQ 窗口", 144);
        _backupPeer = Input("对方 QQ 号码", 119);
        _backupPeer.MaxLength = 10;
        _backupRead = Button("核对并读取会话", 130, async (s, e) => await ReadBackupAsync());
        bind.Controls.AddRange(new Control[] { _backupWindows, Tag("对方 QQ", 76), _backupPeer, _backupRead });
        page.Controls.Add(bind, 0, 3);
        _backupHeader = Notice();
        page.Controls.Add(_backupHeader, 0, 4);
        var fields = Grid(-1, -1);
        fields.ColumnStyles[0].Width = fields.ColumnStyles[1].Width = 50;
        page.Controls.Add(Notice("最近可见文字和本次来信                                待确认的回复草稿"), 0, 5);
        _backupInput = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = new Font(Font.FontFamily, 12F), AccessibleName = "本次来信" };
        _backupDraft = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = _backupInput.Font, AccessibleName = "回复草稿" };
        fields.Controls.Add(_backupInput, 0, 0);
        fields.Controls.Add(_backupDraft, 1, 0);
        page.Controls.Add(fields, 0, 6);
        var actions = Row();
        _backupGenerate = Button("生成 AI 草稿", 125, async (s, e) => await GenerateBackupAsync());
        _backupCancel = Button("取消生成", 94, (s, e) => { if (_backupRequest != null) _backupRequest.Cancel(); });
        _backupWrite = Button("填入 QQ 编辑框", 139, async (s, e) => await WriteBackupAsync(), true);
        _backupCopy = Button("复制草稿", 104, (s, e) => {
            if (_backupDraft.TextLength == 0) return;
            try { Clipboard.SetText(_backupDraft.Text); _backupNotice.Text = "草稿已复制，请在 QQ 中核对会话。"; }
            catch (System.Runtime.InteropServices.ExternalException) { _backupNotice.Text = "剪贴板正被占用，请稍后再试。"; }
        });
        actions.Controls.AddRange(new Control[] { _backupGenerate, _backupCancel, _backupWrite, _backupCopy });
        page.Controls.Add(actions, 0, 7);
        _backupNotice = Notice();
        page.Controls.Add(_backupNotice, 0, 8);
        _backupWindows.SelectionChangeCommitted += (s, e) => ClearBackupBinding();
        _backupPeer.TextChanged += (s, e) => ClearBackupBinding();
        _backupDraft.TextChanged += (s, e) => UpdateBackupControls();
        return ScrollWorkspace(page, 552);
    }

    private async Task ToggleBackupAsync()
    {
        if (_backupSwitching || _closing || _centerBusy || _busy || _startingBridge || _directBusy || _backupReading) return;
        if (_backupRequest != null) { _backupRequest.Cancel(); _backupNotice.Text = "正在停止生成。完成后可切换。"; return; }
        _backupSwitching = true;
        UpdateControls();
        try
        {
            if (!_backupMode)
            {
                Mutex original;
                if (Mutex.TryOpenExisting(@"Local\QQPrivateApp.Phase3.Control", out original))
                { original.Dispose(); throw new InvalidOperationException("旧 旧版 正在运行，请先结束它的会话。"); }
                foreach (var item in _managed.Values.Where(item => item.Session != null && item.Session != _session).ToArray())
                {
                    if (item.Session.Stopping) throw new InvalidOperationException("等待其他账号已完成停止。");
                    string issue = await item.Session.StopAsync();
                    _managed.Remove(item.Account);
                    if (issue.Length > 0) throw new InvalidOperationException(issue);
                }
                if (_session != null || _ownedBridge != null || _mockActive) await StopAsync();
                if (_session != null || _managed.Count > 0) throw new InvalidOperationException("请停止核心会话后再切换。");
            }
            ClearBackupBinding();
            _backupMode = !_backupMode;
            _backupNotice.Text = _backupMode ? "备用模式已启用。请选择已登录的官方客户端窗口。" : "已返回核心模式，请从账号中心启动账号。";
            Log("信息", "接入模式", _backupMode ? "进入客户端备用模式" : "返回核心模式");
            if (!_backupMode) Navigate("账号中心");
        }
        catch (Exception ex) { _backupNotice.Text = "切换暂停 · " + ex.Message; }
        finally { _backupSwitching = false; UpdateControls(); }
    }

    private void ClearBackupBinding()
    {
        _backupWindow = null;
        _backupBound = null;
        _backupAccount = _backupPeerBound = "";
        if (_backupRequest != null) _backupRequest.Cancel();
        if (_backupInput != null) _backupInput.Clear();
        if (_backupDraft != null) _backupDraft.Clear();
        UpdateBackupControls();
    }

    private async Task ScanBackupAsync()
    {
        if (!_backupMode || _backupReading) return;
        _backupReading = true;
        ClearBackupBinding();
        try
        {
            var windows = await Task.Run(() => LegacyClientView.List());
            _backupWindows.Items.Clear();
            _backupWindows.Items.AddRange(windows);
            if (windows.Length > 0) _backupWindows.SelectedIndex = 0;
            _backupNotice.Text = windows.Length == 0 ? "未发现已展开的 QQ 主窗口。" : "请选择实际登录到当前账号的 QQ 窗口。";
        }
        finally { _backupReading = false; UpdateBackupControls(); }
    }

    private async Task ReadBackupAsync()
    {
        var window = _backupWindows.SelectedItem as LegacyClientView.Window;
        string account = SelectedAccount, peer = _backupPeer.Text.Trim();
        if (!_backupMode || _backupReading || window == null || !IsQqId(account) || !IsQqId(peer)) return;
        if (!AccountPolicy.Load(Profile, account).Allows(false, peer)) { _backupNotice.Text = "当前账号的白名单拒绝此私聊。"; return; }
        _backupReading = true;
        UpdateBackupControls();
        try
        {
            var snapshot = await Task.Run(() => LegacyClientView.Read(window, peer, false));
            if (!_backupMode || account != SelectedAccount || _backupPeer.Text.Trim() != peer) return;
            if (MessageBox.Show(this, "请在 QQ 账号和联系人资料中核对数字标识。所选窗口应登录 QQ " + account + "，当前私聊应为 QQ " + peer +
                "，会话标题是「" + snapshot.Header + "」。确认两个号码后读取可见文字？", "确认备用会话",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            var confirmed = await Task.Run(() => LegacyClientView.Read(window, peer, true));
            if (account != SelectedAccount || peer != _backupPeer.Text.Trim() || snapshot.Anchor != confirmed.Anchor || snapshot.Header != confirmed.Header ||
                !AccountPolicy.Load(Profile, account).Allows(false, peer)) return;
            _backupWindow = window;
            _backupBound = snapshot;
            _backupAccount = account;
            _backupPeerBound = peer;
            _backupInput.Text = confirmed.Text;
            _backupNotice.Text = "已读取可见文字。可编辑引用范围，然后生成回复草稿。";
        }
        catch (Exception ex) { ClearBackupBinding(); _backupNotice.Text = ex is InvalidOperationException ? ex.Message : "无法读取已核对的客户端会话。"; }
        finally { _backupReading = false; UpdateBackupControls(); }
    }

    private bool BackupBindingIsCurrent()
    {
        return _backupMode && !_backupSwitching && _backupBound != null && SelectedAccount == _backupAccount &&
            _backupPeer.Text.Trim() == _backupPeerBound && AccountPolicy.Load(Profile, _backupAccount).Allows(false, _backupPeerBound);
    }

    private async Task GenerateBackupAsync()
    {
        if (!BackupBindingIsCurrent() || _backupRequest != null || _backupReading) return;
        var binding = _backupBound;
        var window = _backupWindow;
        var settings = DirectPreference.Load(Profile, _backupAccount);
        if (settings.Kind != "api") { _backupNotice.Text = "请先在 AI 直接连接保存一个模型 API。"; return; }
        if (MessageBox.Show(this, "使用已保存的模型生成草稿。当前「本次来信」会提交到该模型服务，可能使用现有额度。继续？",
            "生成草稿", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        string body = _backupInput.Text;
        _backupRequest = new CancellationTokenSource();
        var cancel = _backupRequest;
        UpdateBackupControls();
        try
        {
            var current = await Task.Run(() => LegacyClientView.Read(window, _backupPeerBound, false));
            if (binding.Anchor != current.Anchor || binding.Header != current.Header || !BackupBindingIsCurrent())
                throw new InvalidOperationException("会话已变化。");
            var start = new ProcessStartInfo(_node, "\"" + Path.Combine(_viridis, "direct-draft.mjs") + "\"") {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _viridis,
                RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables.Remove("NODE_OPTIONS");
            using (var proc = Process.Start(start))
            using (cancel.Token.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch (InvalidOperationException) { } }))
            {
                var result = proc.StandardOutput.ReadToEndAsync();
                byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(new Dictionary<string, object> { { "settings", DirectWire(settings) }, { "text", body } }));
                await proc.StandardInput.BaseStream.WriteAsync(bytes, 0, bytes.Length);
                proc.StandardInput.Close();
                var packet = Json.Object(Json.Parse(await result));
                if (!Json.Flag(packet, "ok")) throw new InvalidOperationException(Json.Value(packet, "error"));
                if (BackupBindingIsCurrent() && ReferenceEquals(binding, _backupBound) && !cancel.IsCancellationRequested)
                {
                    _backupDraft.Text = Json.Value(packet, "answer");
                    _backupNotice.Text = "草稿已生成，请核对内容与 QQ 会话。";
                }
            }
        }
        catch (Exception) { _backupNotice.Text = cancel.IsCancellationRequested ? "已取消生成。" : "生成未完成，请核对当前会话和模型配置。"; }
        finally { _backupRequest = null; cancel.Dispose(); UpdateBackupControls(); }
    }

    private async Task WriteBackupAsync()
    {
        if (!BackupBindingIsCurrent() || _backupReading || !_backupDraft.Text.Trim().Any()) return;
        string draft = _backupDraft.Text.Trim(), peer = _backupPeerBound;
        if (draft.Length > 2000) { _backupNotice.Text = "草稿最多 2,000 字符。"; return; }
        var expected = _backupBound;
        var window = _backupWindow;
        _backupReading = true;
        UpdateBackupControls();
        try
        {
            var scene = await Task.Run(() => LegacyClientView.Read(window, peer, false));
            if (!BackupBindingIsCurrent() || scene.Anchor != expected.Anchor || scene.Header != expected.Header ||
                scene.Header != peer || scene.Editor == null || scene.Editor.Current.IsReadOnly || scene.Editor.Current.Value != "")
                throw new InvalidOperationException();
            scene.Editor.SetValue(draft);
            _backupNotice.Text = "已填入编辑框。请在官方 QQ 中核对后自行发送。";
        }
        catch (Exception)
        {
            _backupNotice.Text = "编辑框非空、当前会话已变化或标题无可核对的 QQ 号码，可手动复制草稿。";
        }
        finally { _backupReading = false; UpdateBackupControls(); }
    }

    private void UpdateBackupControls()
    {
        if (_backupNotice == null) return;
        bool bound = _backupMode && _backupBound != null && SelectedAccount == _backupAccount;
        bool idle = !_backupReading && !_backupSwitching && _backupRequest == null;
        _backupToggle.Text = _backupMode ? "返回核心模式" : "切换到备用模式";
        _backupToggle.Enabled = !_backupSwitching && !_backupReading;
        _backupScan.Enabled = _backupMode && idle;
        _backupRead.Enabled = _backupMode && idle && _backupWindows.SelectedIndex >= 0 && IsQqId(SelectedAccount) && IsQqId(_backupPeer.Text.Trim());
        _backupGenerate.Enabled = bound && idle;
        _backupWrite.Enabled = bound && idle && _backupDraft.TextLength > 0;
        _backupCopy.Enabled = bound && idle && _backupDraft.TextLength > 0;
        _backupCancel.Enabled = _backupRequest != null;
        SetLabel(_backupHeader, bound ? "已核对  ·  QQ " + _backupAccount + "  →  " + _backupBound.Header :
            (_backupMode ? "待核对会话" : "正在使用核心模式 · 仅手动切换"));
    }
}
