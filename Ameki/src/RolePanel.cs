using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

internal static class RoleAssets
{
    internal static readonly string[] Keys = { "skill", "original", "added" };
    internal static string Decode(byte[] bytes)
    {
        if (bytes.Length > 180000) throw new InvalidDataException("Markdown 文件超出可用大小。");
        int skip = bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191 ? 3 : 0;
        string text = new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip);
        if (text.Length > 60000 || text.Contains("\0")) throw new InvalidDataException("Markdown 需要有效的 UTF-8 正文。");
        return text;
    }
    internal static string Read(string path)
    {
        if (new FileInfo(path).Length > 180000) throw new InvalidDataException("Markdown 文件超出可用大小。");
        return Decode(File.ReadAllBytes(path));
    }
    internal static Dictionary<string, object> Effective(Dictionary<string, object> source)
    { return new Dictionary<string, object>(source); }
}

internal sealed partial class MainForm
{
    private Label _roleAccount, _roleNotice;
    private Label[] _roleFiles;
    private TextBox _roleName, _roleCore;
    private ComboBox _roleTurns, _roleRule;
    private CheckBox _roleFull;
    private NumericUpDown _roleWindow;
    private Button _roleSave;
    private readonly string[] _roleLabels = { "行为与表达", "原有记忆", "新增记忆" };
    private readonly string[] _roleUse = { "作为持续的行为说明", "按需检索长期背景", "保留之后确认补充的事实" };

    private Control BuildRoles()
    {
        var page = Stack(49, 29, 75, 48, 48, 48, 36, 38, 46, 37, -1);
        page.Controls.Add(Title("角色与上下文"), 0, 0);
        _roleAccount = Notice();
        page.Controls.Add(_roleAccount, 0, 1);
        var identity = Grid(-1);
        var editor = Stack(34, -1);
        _roleName = Input("角色名称", 0);
        _roleName.MaxLength = 60;
        _roleCore = Input("核心人设", 0);
        _roleCore.Multiline = true;
        _roleCore.MaxLength = 60000;
        editor.Controls.Add(DirectField("角色名称", _roleName), 0, 0);
        editor.Controls.Add(DirectField("核心人设", _roleCore), 0, 1);
        identity.Controls.Add(editor, 0, 0);
        page.Controls.Add(identity, 0, 2);
        _roleFiles = new Label[3];
        for (int slot = 0; slot < _roleFiles.Length; slot++)
        {
            int index = slot;
            var file = Grid(-1, 66, 66, 66, 66);
            file.BackColor = Color.White;
            _roleFiles[slot] = Notice();
            _roleFiles[slot].Padding = new Padding(10, 0, 8, 0);
            file.Controls.Add(_roleFiles[slot], 0, 0);
            file.Controls.Add(Button("查看", 62, (s, e) => PreviewRole(index)), 1, 0);
            file.Controls.Add(Button("更换", 62, (s, e) => ImportRole(index, false)), 2, 0);
            file.Controls.Add(Button("重载", 62, (s, e) => ImportRole(index, true)), 3, 0);
            file.Controls.Add(Button("清除", 62, (s, e) => ClearRole(index)), 4, 0);
            page.Controls.Add(file, 0, 3 + slot);
        }
        var options = Row();
        _roleTurns = Choice("保留对话轮数", 100, "不保留", "3 轮", "10 轮", "50 轮", "不限轮次");
        _roleRule = Choice("群消息处理", 126, "白名单内全部", "群聊仅原生 @");
        _roleFull = Check("优先完整记忆");
        _roleWindow = new NumericUpDown { Minimum = 0, Maximum = 2000000, Increment = 512, Width = 87, AccessibleName = "上下文窗口 Token" };
        options.Controls.AddRange(new Control[] { Tag("上下文", 62), _roleTurns, _roleRule });
        page.Controls.Add(options, 0, 6);
        var details = Row();
        details.Controls.AddRange(new Control[] { _roleFull, Tag("窗口 Token", 85), _roleWindow });
        page.Controls.Add(details, 0, 7);
        var actions = Row();
        _roleSave = Button("保存角色配置", 122, async (s, e) => await SaveRoleAsync(false), true);
        actions.Controls.AddRange(new Control[] { _roleSave, Button("开始新对话", 112, async (s, e) => await SaveRoleAsync(true)) });
        page.Controls.Add(actions, 0, 8);
        _roleNotice = Notice("优先使用核心人设与行为说明，随后按问题选择相关记忆。");
        page.Controls.Add(_roleNotice, 0, 9);
        return ScrollWorkspace(page, 510);
    }

    private static readonly int[] RoleTurnOptions = { 0, 3, 10, 50, -1 };
    private Dictionary<string, object> CurrentRole { get { return _editedDirect.Role; } }

    private void LoadRoleEditor()
    {
        if (_roleAccount == null) return;
        var role = CurrentRole;
        _roleAccount.Text = (IsQqId(SelectedAccount) ? "QQ " + SelectedAccount : "尚未选择账号") + "  ·  " +
            (string.IsNullOrWhiteSpace(_editedDirect.Name) ? "当前 AI 配置" : _editedDirect.Name);
        _roleName.Text = Json.Value(role, "name");
        _roleCore.Text = Json.Value(role, "core");
        int turns, window;
        int.TryParse(Json.Value(role, "turns"), out turns);
        int.TryParse(Json.Value(role, "window"), out window);
        _roleTurns.SelectedIndex = Math.Max(0, Array.IndexOf(RoleTurnOptions, turns));
        _roleWindow.Value = Math.Max(0, Math.Min(2000000, window));
        _roleFull.Checked = Json.Flag(role, "full");
        _roleRule.SelectedIndex = Json.Value(role, "replyRule") == "mentions" ? 1 : 0;
        _roleSave.Enabled = IsQqId(SelectedAccount);
        UpdateRoleFiles();
    }

    private void UpdateRoleFiles()
    {
        for (int slot = 0; slot < _roleFiles.Length; slot++)
        {
            string file = Json.Value(CurrentRole, RoleAssets.Keys[slot] + "File");
            _roleFiles[slot].Text = _roleLabels[slot] + "  ·  " + _roleUse[slot] + "  ·  " + (file.Length > 0 ? file : "未导入");
        }
    }

    private void PreviewRole(int index)
    {
        try
        {
            string body = Json.Value(RoleAssets.Effective(CurrentRole), RoleAssets.Keys[index]);
            using (var modal = new Form { Text = _roleLabels[index], Size = new Size(700, 525), StartPosition = FormStartPosition.CenterParent })
            {
                modal.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, Font = Font,
                    ScrollBars = ScrollBars.Vertical, Text = body.Length == 0 ? "尚未导入 Markdown。" : body.Replace("\r\n", "\n").Replace("\n", "\r\n") });
                modal.ShowDialog(this);
            }
        }
        catch (Exception) { _roleNotice.Text = "无法加载选中的 Markdown。"; }
    }

    private void ImportRole(int index, bool reload)
    {
        string key = RoleAssets.Keys[index], path = Json.Value(CurrentRole, key + "Path");
        if (reload && path.Length == 0) { _roleNotice.Text = "此资料没有保存原路径，请用「更换」重新选择。"; return; }
        if (!reload)
        {
            using (var picker = new OpenFileDialog { Filter = "Markdown (*.md)|*.md", CheckFileExists = true, Title = "导入" + _roleLabels[index] })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                path = picker.FileName;
            }
        }
        try
        {
            string body = RoleAssets.Read(path);
            CurrentRole["mode"] = "custom";
            CurrentRole[key] = body;
            CurrentRole[key + "File"] = Path.GetFileName(path);
            CurrentRole[key + "Path"] = path;
            _roleName.ReadOnly = _roleCore.ReadOnly = false;
            UpdateRoleFiles();
            _roleNotice.Text = "已读取 UTF-8 Markdown，保存后应用。";
        }
        catch (Exception ex) { _roleNotice.Text = "读取失败，原资料保留。 " + ex.Message; }
    }

    private void ClearRole(int index)
    {
        string key = RoleAssets.Keys[index];
        CurrentRole.Remove(key);
        CurrentRole.Remove(key + "Path");
        CurrentRole.Remove(key + "File");
        UpdateRoleFiles();
        _roleNotice.Text = "已清除该资料，保存后应用。";
    }

    private void ReadRoleEditor()
    {
        if (_roleAccount == null || _roleTurns.SelectedIndex < 0) return;
        CurrentRole["name"] = _roleName.Text;
        CurrentRole["core"] = _roleCore.Text;
        CurrentRole["turns"] = RoleTurnOptions[_roleTurns.SelectedIndex];
        CurrentRole["window"] = (int)_roleWindow.Value;
        CurrentRole["full"] = _roleFull.Checked;
        CurrentRole["replyRule"] = _roleRule.SelectedIndex == 1 ? "mentions" : "all";
    }

    private async System.Threading.Tasks.Task SaveRoleAsync(bool fresh)
    {
        if (!IsQqId(SelectedAccount) || _directBusy) { _roleNotice.Text = "先选择一个 QQ 账号。"; return; }
        ReadRoleEditor();
        if (fresh) CurrentRole["revision"] = Guid.NewGuid().ToString("N");
        string account = SelectedAccount;
        if (!await SaveDirectAsync()) { _roleNotice.Text = _directMessage; return; }
        if (account == SelectedAccount && _activeBridgeKind == "direct") await StartDirectAsync(false);
        _roleNotice.Text = fresh ? "新对话从空上下文开始。" : "资料与上下文设置已保存。";
    }
}
