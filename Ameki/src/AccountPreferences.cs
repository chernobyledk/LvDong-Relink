using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

internal sealed class AccountPolicy
{
    public bool Enabled;
    public List<string> Groups = new List<string>();
    public List<string> Users = new List<string>();
    public bool QuotaEnabled;
    public int QuotaLimit = 100;
    public string Mode = "all";
    public List<string> Admins = new List<string>();
    public bool AdminOnly = true;
    public bool AllowMemberAdd;
    public bool AllowMemberLibrary;

    public bool Allows(bool group, string target)
    {
        return !Enabled || (group ? Groups : Users).Contains(target);
    }

    public Dictionary<string, object> AccessRecord()
    {
        return new Dictionary<string, object> { { "enabled", Enabled }, { "groups", Groups }, { "users", Users } };
    }

    public Dictionary<string, object> QuotaPreference()
    {
        return new Dictionary<string, object> { { "enabled", QuotaEnabled }, { "limit", QuotaLimit } };
    }

    public Dictionary<string, object> CommandRecord()
    {
        return new Dictionary<string, object> {
            { "admins", Admins }, { "adminOnly", AdminOnly },
            { "allowMemberAdd", AllowMemberAdd }, { "allowMemberLibrary", AllowMemberLibrary }
        };
    }

    public Dictionary<string, object> FileRecord(string account)
    {
        var record = AccessRecord();
        record["account"] = account;
        record["mode"] = Mode;
        record["quotaEnabled"] = QuotaEnabled;
        record["quotaLimit"] = QuotaLimit;
        foreach (var pair in CommandRecord()) record[pair.Key] = pair.Value;
        return record;
    }

    public static string CommandFileFor(string profile, string account)
    {
        return Path.Combine(profile, "policies", account + ".commands.json");
    }

    public static string PathFor(string profile, string account)
    {
        return Path.Combine(profile, "policies", account + ".json");
    }

    public static AccountPolicy Load(string profile, string account)
    {
        var file = PathFor(profile, account);
        Dictionary<string, object> entry;
        if (File.Exists(file))
        {
            entry = ReadObject(file);
            if (Json.Value(entry, "account") != account) throw new InvalidDataException("白名单文件属于另一账号。");
        }
        else
        {
            // Read the 0.3 file as a fallback. The per-account file supersedes
            // it after an explicit save, leaving other accounts' rules intact.
            string legacy = Path.Combine(profile, "access-policies.json");
            if (!File.Exists(legacy)) return new AccountPolicy();
            var accounts = Json.Child(ReadObject(legacy), "accounts");
            if (accounts == null) throw new InvalidDataException("旧版白名单格式错误。");
            if (!accounts.ContainsKey(account)) return new AccountPolicy();
            entry = Json.Child(accounts, account);
        }
        var access = FromManager(entry);
        int limit;
        if (!int.TryParse(Json.Value(entry, "quotaLimit"), out limit) || limit < 1 || limit > 1000000)
            throw new InvalidDataException("发送额度上限无效。");
        access.QuotaLimit = limit;
        access.QuotaEnabled = Json.Flag(entry, "quotaEnabled");
        string mode = Json.Value(entry, "mode");
        if (access.Enabled && new[] { "groups", "users", "both" }.Contains(mode))
            access.Mode = mode;
        var admins = Json.Array(entry, "admins");
        if (admins != null) access.Admins = ReadIds(admins, false);
        object adminOnlyValue = Json.Get(entry, "adminOnly");
        access.AdminOnly = adminOnlyValue is bool ? (bool)adminOnlyValue : true;
        access.AllowMemberAdd = Json.Flag(entry, "allowMemberAdd");
        access.AllowMemberLibrary = Json.Flag(entry, "allowMemberLibrary");
        // The manager persists command policy in a separate file; it survives
        // access-policy rewrites without losing admin/library permissions.
        string commandFile = CommandFileFor(profile, account);
        if (File.Exists(commandFile))
        {
            var command = ReadObject(commandFile);
            if (Json.Value(command, "account") != account)
                throw new InvalidDataException("命令策略属于另一账号。");
            var commandAdmins = Json.Array(command, "admins");
            if (commandAdmins != null) access.Admins = ReadIds(commandAdmins, false);
            object commandOnlyValue = Json.Get(command, "adminOnly");
            access.AdminOnly = commandOnlyValue is bool ? (bool)commandOnlyValue : true;
            access.AllowMemberAdd = Json.Flag(command, "allowMemberAdd");
            access.AllowMemberLibrary = Json.Flag(command, "allowMemberLibrary");
        }
        return access;
    }

    public static AccountPolicy FromManager(Dictionary<string, object> entry)
    {
        if (!(Json.Get(entry, "enabled") is bool) || Json.Array(entry, "groups") == null || Json.Array(entry, "users") == null)
            throw new InvalidDataException("白名单格式错误。");
        var result = new AccountPolicy {
            Enabled = Json.Flag(entry, "enabled"),
            Groups = ReadIds(Json.Array(entry, "groups"), true),
            Users = ReadIds(Json.Array(entry, "users"), false)
        };
        result.Mode = !result.Enabled ? "all" :
            result.Groups.Count != 0 && result.Users.Count == 0 ? "groups" :
            result.Groups.Count == 0 && result.Users.Count != 0 ? "users" : "both";
        return result;
    }

    private static List<string> ReadIds(object[] values, bool group)
    {
        return ValidateIds(values.Select(value => Convert.ToString(value, CultureInfo.InvariantCulture)), group);
    }

    public static List<string> ParseIds(string text, bool group)
    {
        return ValidateIds(text.Split(new[] { '\r', '\n', ' ', '\t', ',', '，', '、', ';', '；', '　' },
            StringSplitOptions.RemoveEmptyEntries), group);
    }

    private static List<string> ValidateIds(IEnumerable<string> values, bool group)
    {
        var list = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in values)
        {
            if (!(group ? MainForm.IsDigits(id, 12) : MainForm.IsQqId(id)))
                throw new InvalidDataException((group ? "群号" : "QQ 号") + "格式无效：" + id);
            if (ids.Add(id)) list.Add(id);
            if (list.Count > 500) throw new InvalidDataException("每类白名单最多可保存 500 个号码。");
        }
        return list;
    }

    public static Dictionary<string, object> ReadObject(string file)
    {
        var value = Json.Object(Json.Parse(File.ReadAllText(file)));
        if (value == null) throw new InvalidDataException("配置文件格式错误：" + Path.GetFileName(file));
        return value;
    }
}

internal sealed class BridgePreference
{
    public const int DefaultPort = 5701;
    public bool Enabled;
    public int Port = DefaultPort;
    public string Token = "";
    public string QqBridgeRoot = "";
    public bool StartQqBridge;
    public string Provider = "qqbridge";
    public string AstrConfig = "";
    public string AstrRoot = "";
    public int AstrPort = 6199;
    public int AstrDashboard = 6185;
    public string AstrToken = "";

    public string HttpAddress { get { return "http://127.0.0.1:" + Port; } }
    public string WebSocketAddress { get { return "ws://127.0.0.1:" + Port + "/"; } }

    public Dictionary<string, object> QqBridgeSettings()
    {
        return new Dictionary<string, object> {
            { "wsUrl", WebSocketAddress }, { "httpUrl", HttpAddress },
            { "accessToken", Token }, { "followDiscoveredEndpoint", false }
        };
    }

    public static string PathFor(string profile, string account)
    {
        return Path.Combine(profile, "policies", account + ".bridge.json");
    }

    public static BridgePreference Load(string profile, string account)
    {
        string file = PathFor(profile, account);
        if (!File.Exists(file)) return new BridgePreference();
        var entry = AccountPolicy.ReadObject(file);
        int port;
        if (Json.Value(entry, "account") != account ||
            !int.TryParse(Json.Value(entry, "port"), out port) || port < 1024 || port > 65535)
            throw new InvalidDataException("桥接配置的账号或端口无效。");
        string token = Json.Value(entry, "token");
        bool enabled = Json.Flag(entry, "enabled");
        if (enabled && (token.Length != 32 || !token.All(c => Uri.IsHexDigit(c))))
            throw new InvalidDataException("桥接连接凭据无效。");
        string provider = Json.Value(entry, "provider");
        return new BridgePreference { Enabled = enabled, Port = port, Token = token,
            QqBridgeRoot = Json.Value(entry, "qqBridgeRoot"), StartQqBridge = Json.Flag(entry, "startQqBridge"),
            Provider = provider == "astrbot" || provider == "onebot" ? provider : "qqbridge",
            AstrConfig = Json.Value(entry, "astrConfig"), AstrRoot = Json.Value(entry, "astrRoot"), AstrPort = ReadPort(entry, "astrPort", 6199),
            AstrDashboard = ReadPort(entry, "astrDashboard", 6185), AstrToken = Json.Value(entry, "astrToken")
        };
    }

    public void Save(string profile, string account)
    {
        ViridisSession.WriteAtomic(PathFor(profile, account), Json.Serialize(new Dictionary<string, object> {
            { "account", account }, { "enabled", Enabled }, { "port", Port }, { "token", Token },
            { "qqBridgeRoot", QqBridgeRoot }, { "startQqBridge", StartQqBridge },
            { "provider", Provider }, { "astrConfig", AstrConfig }, { "astrRoot", AstrRoot }, { "astrPort", AstrPort },
            { "astrDashboard", AstrDashboard }, { "astrToken", AstrToken }
        }));
    }

    private static int ReadPort(Dictionary<string, object> entry, string key, int fallback)
    {
        int value;
        return int.TryParse(Json.Value(entry, key), out value) && value >= 1024 && value <= 65535 ? value : fallback;
    }
}
