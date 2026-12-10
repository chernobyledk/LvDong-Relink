using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

internal enum DiagnosticLevel { Normal, Warning, Fault, Stopped, Unconfigured, Unknown }

internal sealed class DiagnosticEntry
{
    public readonly string Account, Module, Code, Message, Advice;
    public readonly DiagnosticLevel Level;
    public readonly DateTime Time;
    public readonly bool Historical;

    internal DiagnosticEntry(string account, string module, string code, DiagnosticLevel level,
        string message, string advice, DateTime time, bool historical)
    {
        Account = account; Module = module; Code = code; Level = level;
        Message = message; Advice = advice; Time = time; Historical = historical;
    }

    internal static string LevelText(DiagnosticLevel level)
    {
        return new[] { "正常", "警告", "故障", "未启动", "未配置", "无法确认" }[(int)level];
    }
}

// Reports are built from structured, pseudonymous observations. Free-form
// exception text, upstream frames and the existing raw logs are never copied.
internal sealed class DiagnosticReport
{
    private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Dictionary<string, string[]> Timeline = new Dictionary<string, string[]> {
        { "ready", new[] { "账号连接", "获得经核验的核心就绪帧", "normal" } },
        { "unavailable", new[] { "账号连接", "核心失去当前会话证据", "fault" } },
        { "receive", new[] { "消息接收", "收到当前账号的事件", "normal" } },
        { "blocked", new[] { "本地命令", "访问策略拦截了消息", "normal" } },
        { "queued", new[] { "消息队列", "发送任务进入队列", "normal" } },
        { "running", new[] { "消息队列", "调度器取出任务", "normal" } },
        { "cancelled", new[] { "消息队列", "排队任务已取消", "warning" } },
        { "backlog", new[] { "消息队列", "事件等待队列已满", "fault" } },
        { "command", new[] { "本地命令", "消息由本地命令器处理", "normal" } },
        { "forward", new[] { "消息后端", "事件交给外部连接", "normal" } },
        { "direct", new[] { "消息后端", "事件进入直连分流", "normal" } },
        { "reply", new[] { "消息返回", "AI 返回了可用回复", "normal" } },
        { "direct-backend-failed", new[] { "消息返回", "直连处理失败", "fault" } },
        { "direct-backend-timeout", new[] { "消息返回", "直连请求超时", "fault" } },
        { "direct-backend-cancelled", new[] { "消息返回", "直连请求已取消", "warning" } },
        { "accepted", new[] { "消息发送", "核心受理了操作", "normal" } },
        { "confirmed", new[] { "消息发送", "客户端确认操作", "normal" } },
        { "failed", new[] { "消息发送", "核心明确拒绝了操作", "fault" } },
        { "unknown", new[] { "消息发送", "结果无法确认，未重试", "warning" } },
        { "conversion-failed", new[] { "消息接收", "消息转换失败", "fault" } },
        { "stopped", new[] { "实例管理", "核心确认资源已释放", "normal" } },
        { "stop-uncertain", new[] { "实例管理", "核心停止回执不完整", "fault" } }
    };
    private static readonly Dictionary<string, string> AdviceByModule = new Dictionary<string, string> {
        { "账号连接", "查看当前实例和受支持客户端版本，重新核对登录状态。" },
        { "消息接收", "确认当前核心已就绪，查看原始事件和白名单。" },
        { "消息队列", "查看发送记录和在途任务。检查积压、取消及重连状态。" },
        { "本地命令", "在本地命令和白名单页检查账号规则。" },
        { "消息后端", "打开所选后端的状态页，检查鉴权及连接。" },
        { "消息返回", "核对后端及模型配置，查看已发生请求的状态。" },
        { "消息发送", "核对实际客户端状态。未知结果交由人确认。" },
        { "实例管理", "查看停止回执和受管实例，在状态确认后重启。" },
    };
    private readonly List<DiagnosticEntry> entries = new List<DiagnosticEntry>();
    internal readonly DateTime TakenAt = DateTime.UtcNow;
    internal readonly string Mode, Version;
    internal IEnumerable<DiagnosticEntry> Entries { get { return entries; } }

    internal DiagnosticReport(string version, string mode) { Version = version; Mode = mode; }

    internal void Add(string id, string module, string code, DiagnosticLevel level, string message, string advice = "")
    {
        entries.Add(new DiagnosticEntry(id, module, code, level, message, advice, TakenAt, false));
    }

    internal void AddStop(string alias, DateTime at, bool stopped)
    {
        entries.Add(new DiagnosticEntry(alias, "实例管理", stopped ? "stopped" : "stop-uncertain",
            stopped ? DiagnosticLevel.Normal : DiagnosticLevel.Fault,
            stopped ? "已记录明确的停止回执。" : "未观察到完整的停止回执。",
            stopped ? "" : AdviceByModule["实例管理"], at, true));
    }

    private static int Count(Dictionary<string, object> bag, string key)
    {
        int value;
        return int.TryParse(Json.Value(bag, key), NumberStyles.None, CultureInfo.InvariantCulture, out value) ? value : 0;
    }

    internal void ReadSnapshot(string alias, Dictionary<string, object> frame, bool active, bool uiReady, bool connected)
    {
        if (frame == null)
        {
            Add(alias, "账号连接", "snapshot-unavailable", DiagnosticLevel.Unknown, "没有收到账号管理器的鉴权诊断快照。",
                "本机检查实例是否仍在运行以及 UI 与运行目录的版本。");
            return;
        }
        bool ready = Json.Flag(frame, "ready"), fenced = Json.Flag(frame, "fenced"), stopping = Json.Flag(frame, "stopping");
        var totals = Json.Child(frame, "totals");
        var queue = Json.Child(frame, "queue");
        int waiting = Count(queue, "queued"), inflight = Count(queue, "running"), eventPending = Count(frame, "eventPending");
        Add(alias, "账号连接", "core-evidence", ready ? DiagnosticLevel.Normal : fenced ? DiagnosticLevel.Fault : DiagnosticLevel.Warning,
            ready ? "核心已核验。健康证据约 " + Count(frame, "healthAgeMs") + " 毫秒前。" :
                stopping ? "正在等待停止回执。" : fenced ? "核心已关闭会话入口。" : "尚未得到当前会话的健康证据。",
            ready ? "" : AdviceByModule["账号连接"]);
        Add(alias, "实例管理", "manager-uptime", stopping ? DiagnosticLevel.Warning : DiagnosticLevel.Normal,
            "鉴权快照已响应。管理器运行约 " + Count(frame, "uptimeMs") / 1000 + " 秒。");
        if (active)
        {
            bool mismatch = ready != uiReady || (ready && !connected);
            Add(alias, "界面状态", "ui-runtime", mismatch ? DiagnosticLevel.Warning : DiagnosticLevel.Normal,
                mismatch ? "选中账号的界面状态和管理器证据尚未一致。" : "选中账号的界面和管理器状态一致。",
                mismatch ? "刷新选中账号的视图，再检查会话代次和 WebSocket。" : "");
        }
        int received = Count(totals, "receive"), blocked = Count(totals, "blocked"), conversion = Count(totals, "conversion-failed");
        Add(alias, "消息接收", "receive-observed", conversion > 0 ? DiagnosticLevel.Warning : received > 0 ? DiagnosticLevel.Normal : DiagnosticLevel.Unknown,
            "观察到事件 " + received + " 项，规则拦截 " + blocked + " 项，转换失败 " + conversion + " 项。",
            received == 0 ? "监听就绪和实际收到事件分别记录。" : "");
        Add(alias, "消息队列", "queue-depth", waiting >= 20 || eventPending >= 20 ? DiagnosticLevel.Warning : DiagnosticLevel.Normal,
            "排队 " + waiting + " 项，在途 " + inflight + " 项，事件积压 " + eventPending + " 项，累计取消 " +
            Count(totals, "cancelled") + " 项。", waiting >= 20 ? AdviceByModule["消息队列"] : "");
        var command = Json.Child(frame, "commands");
        var access = Json.Child(frame, "access");
        Add(alias, "本地命令", "access-and-command", DiagnosticLevel.Normal,
            (Json.Flag(access, "enabled") ? "白名单已启用" : "白名单关闭") + "，管理员 " + Count(command, "admins") +
            " 位，已分流本地命令 " + Count(totals, "command") + " 项。");
        string backend = Json.Value(frame, "backend");
        bool paused = Json.Flag(frame, "automationPaused");
        int clients = Count(frame, "bridgeClients");
        string backendLabel = backend == "api" ? "AI API" : backend == "codex" ? "Codex" : backend == "claude" ? "Claude Code" :
            backend == "dsh" ? "DSH" : backend == "reverse" ? "AstrBot 或反向 OneBot" : backend == "forward" ? "正向 OneBot" : "";
        bool conn = backend == "reverse" ? Json.Value(frame, "reverse") == "connected" : backend == "forward" ? clients > 0 : false;
        int offered = Count(totals, "direct") + Count(totals, "forward");
        Add(alias, "消息后端", "selected-backend", backendLabel.Length == 0 ? DiagnosticLevel.Unconfigured :
            paused ? DiagnosticLevel.Warning : conn ? DiagnosticLevel.Normal : DiagnosticLevel.Unknown,
            backendLabel.Length == 0 ? "当前账号没有启用后端。" : backendLabel + (paused ? " · 自动化暂停" :
            conn ? " · 已核验协议连接" : " · 活动配置已识别，服务可用性待证实") + "。已分流 " + offered + " 项。",
            backendLabel.Length == 0 || conn ? "" : AdviceByModule["消息后端"]);
        int replies = Count(totals, "reply"), failed = Count(totals, "direct-backend-failed") + Count(totals, "direct-backend-timeout");
        Add(alias, "消息返回", "reply-observed", failed > 0 ? DiagnosticLevel.Warning : replies > 0 ? DiagnosticLevel.Normal : DiagnosticLevel.Unknown,
            "已观察到 AI 返回 " + replies + " 项，失败或超时 " + failed + " 项，进行中 " +
            Count(Json.Child(frame, "model"), "pending") + " 项。",
            replies == 0 ? "仅汇总发生过的请求，不会主动生成回复用于探测。" : "");
        int accepted = Count(totals, "accepted"), confirmed = Count(totals, "confirmed"), uncertain = Count(totals, "unknown");
        Add(alias, "消息发送", "send-observed", uncertain > 0 ? DiagnosticLevel.Warning :
            accepted + confirmed > 0 ? DiagnosticLevel.Normal : DiagnosticLevel.Unknown,
            "仅受理 " + accepted + " 项，客户端确认 " + confirmed + " 项，结果未知 " + uncertain + " 项。",
            uncertain > 0 ? AdviceByModule["消息发送"] : "");
        foreach (var raw in Json.Array(frame, "recent") ?? new object[0])
        {
            var item = Json.Object(raw);
            string code = Json.Value(item, "code");
            string[] spec;
            long at;
            if (!Timeline.TryGetValue(code, out spec) || !long.TryParse(Json.Value(item, "at"), out at) ||
                at < 0 || at > (DateTime.MaxValue - Epoch).TotalMilliseconds - 1) continue;
            var level = spec[2] == "fault" ? DiagnosticLevel.Fault : spec[2] == "warning" ? DiagnosticLevel.Warning : DiagnosticLevel.Normal;
            int elapsed = Count(item, "duration");
            entries.Add(new DiagnosticEntry(alias, spec[0], code, level,
                spec[1] + (elapsed > 0 ? " · " + elapsed + " 毫秒" : ""), level == DiagnosticLevel.Normal ? "" : AdviceByModule[spec[0]],
                Epoch.AddMilliseconds(at), true));
        }
    }

    internal string Serialize(string format)
    {
        if (format == "json")
            return Json.Serialize(new Dictionary<string, object> {
                { "schema", 1 }, { "version", Version }, { "mode", Mode }, { "capturedUtc", TakenAt.ToString("o") },
                { "observations", entries.Select(row => new Dictionary<string, object> {
                    { "account", row.Account }, { "module", row.Module }, { "code", row.Code },
                    { "level", DiagnosticEntry.LevelText(row.Level) }, { "message", row.Message },
                    { "advice", row.Advice }, { "at", row.Time.ToString("o") }, { "historical", row.Historical }
                }).ToArray() }
            });
        bool md = format == "md" || format == "summary";
        var result = new StringBuilder();
        result.AppendLine((md ? "# " : "") + "Relink 诊断报告");
        result.AppendLine(Version + " · " + Mode + " · " + TakenAt.ToString("u")).AppendLine();
        result.AppendLine((md ? "## " : "") + "模块状态");
        foreach (var row in entries.Where(row => !row.Historical))
        {
            result.AppendLine("- " + row.Account + " / " + row.Module + " / " + DiagnosticEntry.LevelText(row.Level) + " · " + row.Message);
            if (row.Advice.Length > 0) result.AppendLine("  " + row.Advice);
        }
        if (format == "summary") return result.ToString();
        result.AppendLine().AppendLine((md ? "## " : "") + "近期结构化记录");
        foreach (var row in entries.Where(row => row.Historical).OrderByDescending(row => row.Time))
            result.AppendLine("- " + row.Time.ToString("u") + " " + row.Account + " / " + row.Module + " · " + row.Message);
        return result.ToString();
    }
}
