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
    private sealed class ChatEntry
    {
        public bool Group, Notice, Outbound;
        public string Target, Id, Sender, Body, Context;
        public Dictionary<string, object> Frame;
        public string[] TimelineRow, RawRow;
        public IEnumerable<Dictionary<string, object>> Segments
        {
            get { return (Json.Array(Frame, "message") ?? new object[0]).Select(Json.Object).Where(part => part != null); }
        }
    }

    private readonly List<ChatEntry> _chatEntries = new List<ChatEntry>();
    private readonly List<Dictionary<string, object>> _attachments = new List<Dictionary<string, object>>();
    private const int HistoryPageSize = 48;
    private ChatEntry _quoted, _historyBefore, _firstShownMessage;
    private ComboBox _messageFormat;
    private string _currentTarget = "";
    private int _timelineTargetVersion = -1;
    private bool _currentGroup, _rawDirty, _renderingTimeline;
    private string Target { get { return _currentTarget; } }
    private bool GroupTarget { get { return _currentGroup; } }

    private void ResetConversation()
    {
        _chatEntries.Clear();
        _shownContacts = new string[0][];
        _contacts.SetRows(_shownContacts);
        _rawDirty = true;
        _currentTarget = "";
        _currentGroup = false;
        _quoted = null;
        _historyBefore = _firstShownMessage = null;
        _attachments.Clear();
        _message.Clear();
        _contactSearch.Clear();
        _rawDetail.Clear();
        _developerResult.Clear();
        _bridgeClients = 0;
    }

    private void BindTarget(bool group, string target)
    {
        if (Target == target && GroupTarget == group) return;
        _currentGroup = group;
        _currentTarget = target;
        _targetVersion++;
        _historyBefore = _firstShownMessage = null;
        _attachments.Clear();
        _quoted = null;
        _message.Clear();
        _result.Text = "";
        _eventsDirty = true;
        UpdateControls();
        RenderViews();
    }

    private void OpenSelectedContact()
    {
        var row = _contacts == null ? null : _contacts.SelectedRow;
        if (!_ready)
        {
            _contactNotice.Text = "当前账号还没有就绪。请先在账号中心启动并等待连接。";
            return;
        }
        if (row == null)
        {
            _contactNotice.Text = "请先在左侧选择一个会话，再点「打开所选会话」。";
            return;
        }
        BindTarget(row[3] == "群聊", row[1]);
        _contactNotice.Text = "已打开 " + row[0] + "。";
    }

    private void PickTarget()
    {
        if (!_ready) return;
        using (var dialog = new Form { Text = "按号码打开会话", Width = 340, Height = 185, Font = Font,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Canvas })
        {
            var page = Stack(33, 33, 30, 35);
            page.Padding = new Padding(8, 3, 8, 1);
            var types = Choice("会话类型", 110, "私聊", "群聊");
            types.SelectedIndex = (_contactKind.SelectedIndex == 1 || (_contactKind.SelectedIndex == 0 && GroupTarget)) ? 1 : 0;
            var number = Input("QQ 号或群号", 0);
            number.Dock = DockStyle.Fill;
            number.MaxLength = 12;
            var status = Notice();
            var open = Button("打开会话", 110, (s, e) => {
                bool group = types.SelectedIndex == 1;
                string id = number.Text.Trim();
                if (!(group ? IsDigits(id, 12) : IsQqId(id))) { status.Text = "请输入有效号码。"; return; }
                BindTarget(group, id);
                dialog.DialogResult = DialogResult.OK;
            }, true);
            page.Controls.Add(types, 0, 0);
            page.Controls.Add(number, 0, 1);
            page.Controls.Add(status, 0, 2);
            page.Controls.Add(open, 0, 3);
            dialog.Controls.Add(page);
            dialog.AcceptButton = open;
            dialog.ShowDialog(this);
        }
    }

    private static Dictionary<string, object> Segment(string type, params object[] fields)
    {
        var data = new Dictionary<string, object>();
        for (int i = 0; i < fields.Length; i += 2) data.Add((string)fields[i], fields[i + 1]);
        return new Dictionary<string, object> { { "type", type }, { "data", data } };
    }

    private static string DescribeSegment(Dictionary<string, object> segment)
    {
        var data = Json.Child(segment, "data");
        string type = Json.Value(segment, "type");
        switch (type)
        {
            case "text": return Json.Value(data, "text");
            case "reply": return "引用 #" + (Json.Value(data, "id").Length > 0 ? Json.Value(data, "id") : Json.Value(data, "message_id")) + "  ";
            case "face": return "[QQ 表情 " + Json.Value(data, "id") + "]";
            case "mface": return "[表情包 " + Json.Value(data, "summary") + "]";
            case "markdown": return "[Markdown]\n" + Json.Value(data, "content");
            case "json": return "[JSON 卡片]\n" + Json.Value(data, "data");
            case "xml": return "[XML 卡片]\n" + Json.Value(data, "data");
            case "image":
                string label = Json.Value(data, "format") == "gif" || Json.Value(data, "sub_type") == "1" ? "GIF" : "图片";
                string available = Json.Value(data, "availability");
                string suffix = available == "unavailable" ? " · 资源未缓存" : available == "remote" ? " · QQ 远程资源" : "";
                return "[" + label + suffix + "]";
            default: return "[" + type + "]";
        }
    }

    private void ReceiveConversationEvent(Dictionary<string, object> frame)
    {
        string post = Json.Value(frame, "post_type");
        bool poke = post == "notice" && Json.Value(frame, "notice_type") == "notify" && Json.Value(frame, "sub_type") == "poke";
        if (!poke && post != "message") return;
        string groupId = Json.Value(frame, "group_id");
        string sender = Json.Value(frame, "user_id");
        bool isGroup = groupId.Length != 0;
        string target = isGroup ? groupId : sender;
        if (!_activePolicy.Allows(isGroup, target) || !(isGroup ? IsDigits(target, 12) : IsQqId(target))) return;
        var entry = new ChatEntry {
            Group = isGroup, Target = target, Notice = poke, Sender = IsQqId(sender) ? sender : "发送者待识别",
            Context = Json.Value(frame, "relink_context"), Id = Json.Value(frame, "message_id"), Frame = frame
        };
        entry.Body = poke ? "拍一拍 · " + entry.Sender + " → " + Json.Value(frame, "target_id") :
            string.Concat(entry.Segments.Select(DescribeSegment));
        AddChat(entry);
    }

    private void AddChat(ChatEntry item)
    {
        string shown = item.Sender;
        if (item.Outbound) shown = "我 · " + _sessionAccount;
        string time = Clock();
        item.TimelineRow = new[] { time, shown, item.Body };
        item.RawRow = new[] { time, item.Notice ? "通知" : "消息", (item.Group ? "群 " : "私聊 ") + item.Target, item.Body };
        _chatEntries.Add(item);
        if (_chatEntries.Count > 800) _chatEntries.RemoveAt(0);
        if (_contactKind.SelectedIndex == 0) _contactsDirty = true;
        _eventsDirty = _rawDirty = true;
    }

    private void SeedMockConversation()
    {
        string user = _friends[0][1];
        string group = _groups[0][1];
        int index = 0;
        foreach (string target in new[] { group, user })
        {
            bool isGroup = target == group;
            if (!_activePolicy.Allows(isGroup, target)) continue;
            for (int i = 1; i <= 17; i++)
            {
                string message = i == 17 ? "MOCK 演示消息，可选择后引用。" : "MOCK 活动记录 " + i;
                var frame = new Dictionary<string, object> {
                    { "post_type", "message" }, { "message_type", isGroup ? "group" : "private" },
                    { "self_id", _sessionAccount }, { "user_id", user }, { "message_id", "9000" + (++index) },
                    { "relink_generation", _generation }, { "message", new object[] { Segment("text", "text", message) } }
                };
                if (isGroup) frame["group_id"] = target;
                ReceiveConversationEvent(frame);
            }
        }
        if (_activePolicy.Allows(true, group)) AddMockTask("queued", group, "MOCK 示例排队任务");
    }

    private ChatEntry SelectedChat()
    {
        if (_renderingTimeline) return null;
        var row = _timeline.SelectedRow;
        return row == null ? null : _chatEntries.FirstOrDefault(item => ReferenceEquals(item.TimelineRow, row));
    }

    private void RenderTimeline()
    {
        _eventsDirty = false;
        var matching = _chatEntries.Where(item => item.Group == GroupTarget && item.Target == Target).ToList();
        int end = _historyBefore == null ? matching.Count : matching.IndexOf(_historyBefore);
        if (end <= 0 && _historyBefore != null) { _historyBefore = null; end = matching.Count; }
        int first = Math.Max(0, end - HistoryPageSize);
        var rows = matching.Skip(first).Take(end - first).Select(item => item.TimelineRow).ToArray();
        _firstShownMessage = rows.Length == 0 ? null : matching[first];
        _olderMessages.Enabled = first > 0;
        _latestMessages.Enabled = _historyBefore != null;
        _renderingTimeline = true;
        try
        {
            _timeline.Visible = rows.Length > 0;
            _timelineNotice.Visible = rows.Length == 0;
            _timeline.UpdateTimeline(rows, _timelineTargetVersion != _targetVersion);
            _timelineTargetVersion = _targetVersion;
        }
        finally { _renderingTimeline = false; }
        _timelineNotice.Text = !_ready ? "在「账号中心」启动账号并等待连接。" : Target.Length == 0
            ? "在左栏选择一个群聊或私聊。"
            : !_activePolicy.Allows(GroupTarget, Target) ? "此会话未获当前账号的白名单授权。" : "等待此会话的新消息。";
        UpdateMessageActions();
    }

    private void TurnHistoryPage(bool latest)
    {
        _historyBefore = latest ? null : _firstShownMessage;
        _timelineTargetVersion = -1;
        RenderTimeline();
    }

    private void RenderRawEvents()
    {
        if (!_rawDirty || _activePage != "开发者") return;
        _rawEvents.SetRows(_chatEntries.Where(item => item.Frame != null).Select(item => item.RawRow).ToArray());
        _rawDetail.Clear();
        _rawDirty = false;
    }

    private void ShowRawSelection()
    {
        if (_activePage != "开发者") return;
        var row = _rawEvents.SelectedRow;
        var item = _chatEntries.FirstOrDefault(line => ReferenceEquals(line.RawRow, row));
        _rawDetail.Text = item != null && item.Frame != null ? Json.Serialize(item.Frame) : "";
    }

    private string CurrentContactName()
    {
        var contact = (GroupTarget ? _groups : _friends).FirstOrDefault(row => row[1] == Target);
        return contact == null || contact[0].Length == 0 ? (GroupTarget ? "群聊 " : "私聊 ") + Target : contact[0];
    }

    private string SendRestriction()
    {
        if (!_ready) return "连接 QQ 后可操作会话。";
        if (Target.Length == 0) return "请选择操作目标。";
        if (!_activePolicy.Allows(GroupTarget, Target)) return "该会话不在本账号白名单。";
        if (Mock && !_qaRelay) return "";
        if (_session == null || !_session.Connected || !_groupSendEnabled) return "当前为只读连接。";
        if (_sessionQuota && !_budgetAvailable) return "正在核验本账号额度。";
        if (_sessionQuota && _used >= _limit) return "本账号发送额度已用完。";
        return "";
    }

    private bool CanCompose()
    {
        return !_busy && !_sending && !_closing && !_policySaving && SendRestriction().Length == 0;
    }

    private bool Supports(string type)
    {
        if (Mock && !_qaRelay) return true;
        if (type == "text") return Json.Flag(Json.Child(_capabilities, "text"), "send");
        var capability = Json.Child(Json.Child(_capabilities, "media"), type == "gif" ? "image" : type);
        return Json.Flag(capability, "send") && (type != "gif" || Json.Flag(capability, "gif"));
    }

    private void UpdateMessageActions()
    {
        if (!_initialized || _send == null || IsDisposed) return;
        bool compose = CanCompose();
        var selected = SelectedChat();
        _targetName.Text = Target.Length == 0 ? "未选择会话" : CurrentContactName();
        string restriction = SendRestriction();
        _targetInfo.Text = Target.Length > 0 ? (GroupTarget ? "群号 " : "QQ ") + Target + "  ·  " +
            (restriction.Length > 0 ? restriction : "由 QQ " + _sessionAccount + " 操作") : restriction;
        _targetInfo.ForeColor = _ready && Target.Length > 0 && !_activePolicy.Allows(GroupTarget, Target) ? Danger : Muted;
        bool textFormat = _messageFormat == null || _messageFormat.SelectedIndex == 0;
        string formatType = _messageFormat == null ? "text" :
            _messageFormat.SelectedIndex == 1 ? "markdown" : _messageFormat.SelectedIndex == 2 ? "json" : "xml";
        _message.Enabled = compose && Supports(formatType);
        _attach.Enabled = compose && Supports("image");
        _face.Enabled = compose && Supports("face");
        _quote.Enabled = compose && Supports("reply") && selected != null && !selected.Notice && IsDigits(selected.Id, 20);
        _messageActions.Enabled = selected != null || (compose && Supports("poke") && !GroupTarget);
        _send.Text = Mock ? "模拟发送" : "发送";
        _send.Enabled = compose && (_attachments.Count > 0 || !string.IsNullOrWhiteSpace(_message.Text));
        _draftNote.Text = (_quoted == null ? "" : "引用 " + _quoted.Sender + " · " + _quoted.Body + "  ") +
            string.Join("、", _attachments.Select(part => {
                var data = Json.Child(part, "data");
                string file = Json.Value(data, "file");
                return file.Length > 0 ? Path.GetFileName(file) : DescribeSegment(part);
            }));
        _clearAttachment.Visible = _quoted != null || _attachments.Count > 0;
    }

    private void AttachImage()
    {
        if (!CanCompose() || !Supports("image")) return;
        var session = _session;
        int binding = _targetVersion;
        using (var dialog = new OpenFileDialog { Title = "选择要附加的图片", Filter = Supports("gif")
            ? "图片和 GIF|*.png;*.jpg;*.jpeg;*.webp;*.gif" : "图片|*.png;*.jpg;*.jpeg;*.webp" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK || !CanCompose() || binding != _targetVersion || session != _session) return;
            if (Path.GetExtension(dialog.FileName).Equals(".gif", StringComparison.OrdinalIgnoreCase) && !Supports("gif")) return;
            AddAttachment(Segment("image", "file", dialog.FileName));
        }
    }

    private void PickFace()
    {
        if (!CanCompose() || !Supports("face")) return;
        var menu = new ContextMenuStrip();
        foreach (var face in new[] {
            new KeyValuePair<int, string>(14, "微笑"), new KeyValuePair<int, string>(0, "惊讶"),
            new KeyValuePair<int, string>(5, "流泪"), new KeyValuePair<int, string>(8, "睡") })
        {
            int id = face.Key;
            menu.Items.Add(face.Value + "  ·  QQ 表情 " + id, null, (s, e) => AddAttachment(Segment("face", "id", id)));
        }
        OpenMenu(menu, _face);
    }

    private void AddAttachment(Dictionary<string, object> part)
    {
        if (!CanCompose()) return;
        if (_attachments.Count >= 14) { _result.Text = "此消息的附件已满。"; return; }
        _attachments.Add(part);
        UpdateMessageActions();
    }

    private void ClearAttachments()
    {
        _attachments.Clear();
        _quoted = null;
        UpdateMessageActions();
    }

    private void QuoteSelection()
    {
        var entry = SelectedChat();
        if (!CanCompose() || !Supports("reply") || entry == null || entry.Notice ||
            entry.Group != GroupTarget || entry.Target != Target || !IsDigits(entry.Id, 20)) return;
        _quoted = entry;
        _message.Focus();
        UpdateMessageActions();
    }

    private void ShowMessageMenu()
    {
        var entry = SelectedChat();
        int binding = _targetVersion;
        var menu = new ContextMenuStrip();
        if (entry != null)
        {
            menu.Items.Add("查看完整消息", null, (s, e) => { if (binding == _targetVersion) ShowMessageDetail(); });
            int n = 0;
            foreach (var part in entry.Segments.Where(p => Json.Value(p, "type") == "image"))
            {
                var data = Json.Child(part, "data");
                string id = Json.Value(data, "media_id");
                if (id.Length == 0 || !Current(_session)) continue;
                menu.Items.Add("查看图片 " + (++n), null, async (s, e) => {
                    if (binding == _targetVersion) await ShowImageAsync(id);
                });
            }
            var sticker = entry.Segments.FirstOrDefault(part => Json.Value(part, "type") == "mface");
            if (sticker != null && CanCompose() && Supports("mface"))
                menu.Items.Add("使用这张表情包", null, (s, e) => { if (binding == _targetVersion) AddAttachment(sticker); });
        }

        string person = GroupTarget ? (entry == null || entry.Outbound ? "" : entry.Sender) : Target;
        if (CanCompose() && Supports("poke") && IsQqId(person) && person != _sessionAccount)
            menu.Items.Add("拍一拍 " + person, null, async (s, e) => {
                if (binding == _targetVersion) await SendPokeAsync(person);
            });
        OpenMenu(menu, _messageActions);
    }

    private static void OpenMenu(ContextMenuStrip menu, Control anchor)
    {
        if (menu.Items.Count == 0) { menu.Dispose(); return; }
        menu.Closed += (s, e) => menu.Dispose();
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ShowMessageDetail()
    {
        var selection = SelectedChat();
        if (selection == null) return;
        using (var dialog = new Form { Text = "会话消息", Size = new Size(470, 250), StartPosition = FormStartPosition.CenterParent,
            Font = Font, ShowInTaskbar = false, BackColor = Canvas })
        {
            var panel = Stack(34, -1);
            panel.Padding = new Padding(10);
            panel.Controls.Add(Notice(selection.Sender + " · " + selection.Id), 0, 0);
            var body = Detail("完整消息");
            body.Text = selection.Body;
            panel.Controls.Add(body, 0, 1);
            dialog.Controls.Add(panel);
            dialog.ShowDialog(this);
        }
    }

    private async Task ShowImageAsync(string id)
    {
        var session = _session;
        int binding = _targetVersion;
        if (!Current(session)) return;
        _result.Text = "正在读取图片…";
        try
        {
            byte[] bytes = await session.ReadImageAsync(id);
            if (!Current(session) || binding != _targetVersion || !_activePolicy.Allows(GroupTarget, Target)) return;
            using (var file = new MemoryStream(bytes))
            using (var media = Image.FromStream(file, true, true))
            using (var dialog = new Form { Text = "会话图片", Size = new Size(600, 439), BackColor = Canvas,
                ShowInTaskbar = false, StartPosition = FormStartPosition.CenterParent, Font = Font })
            {
                dialog.Controls.Add(new PictureBox { Image = media, Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
                    AccessibleName = "收到的图片" });
                _result.Text = "";
                dialog.ShowDialog(this);
            }
        }
        catch (Exception ex) { if (binding == _targetVersion) _result.Text = "图片读取失败：" + ex.Message; }
    }

    private async Task SendDraftAsync()
    {
        if (!CanCompose() || !_send.Enabled) return;
        var parts = new List<object>(_attachments);
        if (!string.IsNullOrWhiteSpace(_message.Text))
        {
            int format = _messageFormat == null ? 0 : _messageFormat.SelectedIndex;
            if (format == 1) parts.Add(Segment("markdown", "content", _message.Text));
            else if (format == 2) parts.Add(Segment("json", "data", _message.Text));
            else if (format == 3) parts.Add(Segment("xml", "data", _message.Text));
            else parts.Add(Segment("text", "text", _message.Text));
        }
        if (parts.Count == 0) return;
        string action = GroupTarget ? "send_group_msg" : "send_private_msg";
        var parameters = new Dictionary<string, object> {
            { GroupTarget ? "group_id" : "user_id", Target }, { "message", parts.ToArray() }
        };
        var quoted = _quoted;
        if (quoted != null)
        {
            if (quoted.Target != Target || quoted.Group != GroupTarget || !_chatEntries.Contains(quoted))
            { _result.Text = "引用已离开当前会话，请重新选择。"; return; }
            if (quoted.Context.Length > 0)
            {
                action = "relink_reply";
                parameters = new Dictionary<string, object> {
                    { "context_id", quoted.Context }, { "quote", true }, { "message", parts.ToArray() }
                };
            }
            parts.Insert(0, Segment("reply", "message_id", quoted.Id));
            if (action != "relink_reply") parameters["message"] = parts.ToArray();
        }
        await SendOperationAsync(action, parameters, parts.ToArray(), null);
    }

    private async Task SendPokeAsync(string user)
    {
        if (!CanCompose() || !Supports("poke")) return;
        var parameters = new Dictionary<string, object> { { "user_id", user } };
        if (GroupTarget) parameters["group_id"] = Target;
        await SendOperationAsync("send_poke", parameters, new object[0], user);
    }

    private async Task SendDemoSampleAsync()
    {
        if (_activePage != "开发者" || !Mock || !CanCompose()) return;
        var parts = new object[] { Segment("text", "text", "开发者页面的模拟测试消息") };
        await SendOperationAsync(GroupTarget ? "send_group_msg" : "send_private_msg", new Dictionary<string, object> {
            { GroupTarget ? "group_id" : "user_id", Target }, { "message", parts }
        }, parts, null, clearDraft: false);
    }

    private async Task SendOperationAsync(string action, Dictionary<string, object> parameters, object[] parts, string poke,
        bool clearDraft = true)
    {
        if (!CanCompose()) return;
        var session = _session;
        string target = Target, account = _sessionAccount;
        bool group = GroupTarget;
        int binding = _targetVersion, version = _version;
        string sequence = (group ? "群 " : "私聊 ") + target;
        string body = poke != null ? "拍一拍 · " + poke : string.Concat(parts.Select(Json.Object).Select(DescribeSegment));
        bool demo = Mock;
        _sending = true;
        _result.Text = sequence + " · 等待结果…";
        UpdateControls();
        try
        {
            if (demo && !_qaRelay)
            {
                AddMockTask("succeeded", target, "MOCK 模拟完成", group);
                AddChat(new ChatEntry { Target = target, Group = group, Sender = account, Body = "MOCK · " + body,
                    Id = "9990" + _mockTaskNumber, Context = "", Outbound = true, Notice = poke != null });
                _result.Text = "MOCK 模拟完成";
                Log("成功", "Mock", "模拟操作完成");
            }
            else
            {
                parameters["self_id"] = account;
                parameters["relink_generation"] = _generation;
                var reply = await session.ActionAsync(action, parameters, 115000);
                string code = Json.Value(reply, "retcode");
                var data = Json.Child(reply, "data");
                bool confirmed = Json.Flag(data, "confirmed"), accepted = Json.Flag(data, "accepted");
                string messageId = Json.Value(data, "message_id");
                if (code == "0" && (confirmed || accepted))
                {
                    if (Current(session) && version == _version && _activePolicy.Allows(group, target))
                        AddChat(new ChatEntry { Target = target, Group = group, Sender = account, Body = demo ? "MOCK · " + body : body,
                            Id = confirmed ? messageId : "", Context = "", Outbound = true, Notice = poke != null });
                    if (Current(session) && binding == _targetVersion && version == _version)
                        _result.Text = (demo ? "MOCK · " : "") + (confirmed ? "客户端已确认" : poke != null ? "拍一拍已受理" : "已受理，等待客户端确认");
                }
                else if (Current(session) && binding == _targetVersion && version == _version)
                {
                    _result.Text = code == "1500" || code == "1501" || code == "0"
                        ? "结果未知。未自动重试。" :
                        (code == "1403" ? "会话策略拒绝：" : code == "1409" ? "额度或任务限制：" : "操作失败：") + Json.Value(reply, "message");
                }
                if (code != "0") Log("警告", "消息", sequence + " · 返回码 " + code);
                if (code != "0" || (!confirmed && !accepted)) return;
            }
            if (clearDraft && poke == null && binding == _targetVersion && version == _version)
            {
                _attachments.Clear();
                _quoted = null;
                _message.Clear();
            }
        }
        catch (Exception ex)
        {
            if (binding == _targetVersion && version == _version)
                _result.Text = "结果未知。未自动重试。 " + ex.Message;
            Log("警告", "消息", sequence + " · " + ex.Message);
        }
        finally { _sending = false; UpdateControls(); RenderViews(); }
    }
}
