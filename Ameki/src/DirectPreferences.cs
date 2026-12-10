using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

internal sealed class DirectPreference
{
    public string Provider = "DeepSeek", Endpoint = "https://api.deepseek.com", Protocol = "chat";
    public string Model = "", Key = "", Name = "";
    public string Id = "default", Effort = "auto";
    public int Timeout = 30;
    public int Output;
    public bool Automatic;
    public Dictionary<string, object> Role = new Dictionary<string, object>();

    public string Kind
    {
        get { return Provider == "DSH" ? "dsh" : Provider == "Codex" ? "codex" : Provider == "Claude Code" ? "claude" : "api"; }
    }

    public Dictionary<string, object> ToRecord()
    {
        return new Dictionary<string, object> {
            { "provider", Provider }, { "endpoint", Endpoint }, { "protocol", Protocol }, { "model", Model },
            { "key", Key }, { "timeout", Timeout }, { "automatic", Automatic }, { "name", Name },
            { "profileId", Id }, { "effort", Effort }, { "output", Output }, { "role", Role }
        };
    }

    private static DirectPreference FromRecord(Dictionary<string, object> data)
    {
        int timeout, output;
        return new DirectPreference {
            Provider = Json.Value(data, "provider"), Endpoint = Json.Value(data, "endpoint"),
            Protocol = Json.Value(data, "protocol") == "responses" ? "responses" : "chat",
            Model = Json.Value(data, "model"), Key = Json.Value(data, "key"), Name = Json.Value(data, "name"),
            Id = ValueOr(data, "profileId", "default"), Effort = ValueOr(data, "effort", "auto"),
            Output = int.TryParse(Json.Value(data, "output"), out output) && output >= 0 && output <= 32768 ? output : 0,
            Role = Json.Child(data, "role") ?? new Dictionary<string, object>(),
            Timeout = int.TryParse(Json.Value(data, "timeout"), out timeout) && timeout >= 5 && timeout <= 120 ? timeout : 30,
            Automatic = Json.Flag(data, "automatic")
        };
    }

    private static string ValueOr(Dictionary<string, object> data, string key, string fallback)
    {
        string value = Json.Value(data, key);
        return value.Length == 0 ? fallback : value;
    }
    public DirectPreference Copy()
    {
        var copy = FromRecord(ToRecord());
        copy.Role = new Dictionary<string, object>(Role);
        return copy;
    }

    private static string Folder(string profile) { return Path.Combine(profile, "direct"); }
    private static string FileName(string profile, string account) { return Path.Combine(Folder(profile), account + ".dpapi"); }

    private static void WriteEncrypted(string file, object value)
    {
        var data = Encoding.UTF8.GetBytes(Json.Serialize(value));
        try
        {
            byte[] protectedValue = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            ViridisSession.WriteAtomic(file, Convert.ToBase64String(protectedValue));
        }
        finally { Array.Clear(data, 0, data.Length); }
    }

    private static object ReadEncrypted(string file)
    {
        byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(File.ReadAllText(file)), null, DataProtectionScope.CurrentUser);
        try { return Json.Parse(Encoding.UTF8.GetString(data)); }
        finally { Array.Clear(data, 0, data.Length); }
    }

    public static DirectPreference Load(string profile, string account)
    {
        string file = FileName(profile, account);
        if (!File.Exists(file)) return new DirectPreference();
        var data = Json.Object(ReadEncrypted(file));
        if (data == null || Json.Value(data, "account") != account) throw new InvalidDataException("直连配置的绑定无效。");
        return FromRecord(data);
    }

    public void Save(string profile, string account)
    {
        string catalog = Path.Combine(Folder(profile), account + ".catalog.dpapi");
        var entries = SavedProfiles(profile, account).Where(value => value.Id != Id).ToList();
        entries.Insert(0, this);
        WriteEncrypted(catalog, new Dictionary<string, object> {
            { "account", account }, { "entries", entries.Select(value => value.ToRecord()).ToArray() }
        });
        var record = ToRecord();
        record["account"] = account;
        WriteEncrypted(FileName(profile, account), record);
    }

    public static IList<DirectPreference> SavedProfiles(string profile, string account)
    {
        string file = Path.Combine(Folder(profile), account + ".catalog.dpapi");
        if (!File.Exists(file))
            return File.Exists(FileName(profile, account)) ? new[] { Load(profile, account) } : new DirectPreference[0];
        var data = Json.Object(ReadEncrypted(file));
        if (data == null || Json.Value(data, "account") != account) throw new InvalidDataException("模型配置账号不匹配。");
        return (Json.Array(data, "entries") ?? new object[0]).Select(Json.Object).Where(value => value != null).Select(FromRecord).ToArray();
    }

    public static IList<DirectPreference> Imported(string profile)
    {
        var file = Path.Combine(Folder(profile), "ivy-connect-profiles.dpapi");
        if (!File.Exists(file)) return new DirectPreference[0];
        var root = Json.Object(ReadEncrypted(file));
        var profiles = (Json.Array(root, "entries") ?? new object[0]).Select(Json.Object)
            .Where(data => data != null).Select(FromRecord).ToArray();
        foreach (var profileEntry in profiles) profileEntry.Key = "";
        return profiles;
    }

    public static IList<DirectPreference> Import(string profile, string original)
    {
        var item = new FileInfo(original);
        if (!item.Exists || item.Length < 1 || item.Length > 2 * 1024 * 1024)
            throw new InvalidDataException("旧配置文件缺失或大小异常。");
        byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(original), null, DataProtectionScope.CurrentUser);
        var document = new XmlDocument { XmlResolver = null };
        try
        {
            using (var stream = new MemoryStream(clear))
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024
            })) document.Load(reader);
        }
        finally { Array.Clear(clear, 0, clear.Length); }
        var result = new List<DirectPreference>();
        if (document.DocumentElement.Name == "PrivateModelCatalog")
        {
            string active = Field(document.DocumentElement, "ActiveId");
            var nodes = document.DocumentElement.SelectNodes("Profiles/PrivateModelProfile").Cast<XmlNode>();
            foreach (var row in nodes.OrderByDescending(node => Field(node, "Id") == active).Take(50))
            {
                var settings = row.SelectSingleNode("Settings");
                if (settings != null) result.Add(FromLegacy(settings, Field(row, "Name")));
            }
        }
        else if (document.DocumentElement.Name == "PrivateModelSettings")
            result.Add(FromLegacy(document.DocumentElement, "旧版 默认配置"));
        if (result.Count == 0) throw new InvalidDataException("旧文件没有可迁移的模型配置。");
        WriteEncrypted(Path.Combine(Folder(profile), "ivy-connect-profiles.dpapi"), new Dictionary<string, object> {
            { "entries", result.Select(setting => setting.ToRecord()).ToArray() }
        });
        return result;
    }

    private static string Field(XmlNode node, string name)
    {
        var field = node.SelectSingleNode(name);
        return field == null ? "" : field.InnerText;
    }

    private static DirectPreference FromLegacy(XmlNode settings, string name)
    {
        var role = new Dictionary<string, object> {
            { "name", Field(settings, "RoleName") }, { "core", Field(settings, "RolePrompt") },
            { "turns", Integer(settings, "ContextTurns", 3) }, { "window", Integer(settings, "ContextWindowTokens", 0) },
            { "full", Field(settings, "FullMemory") == "true" }, { "mode", "custom" },
        };
        ImportDocument(settings, role, "Skill", "skill");
        ImportDocument(settings, role, "OriginalMemory", "original");
        ImportDocument(settings, role, "AddedMemory", "added");
        string effort = Field(settings, "ThinkingEffort");
        string mode = Field(settings, "ThinkingMode");
        return FromRecord(new Dictionary<string, object> {
            { "name", name }, { "provider", Field(settings, "Provider") }, { "endpoint", Field(settings, "Endpoint") },
            { "protocol", Field(settings, "Protocol") }, { "model", Field(settings, "Model") },
            { "profileId", Guid.NewGuid().ToString("N") }, { "timeout", Field(settings, "TimeoutSeconds") },
            { "effort", mode == "disabled" ? "off" : effort != "" && effort != "default" ? effort : mode == "enabled" ? "on" : "auto" },
            { "output", Integer(settings, "OutputTokens", 0) }, { "role", role }
        });
    }

    private static int Integer(XmlNode node, string key, int fallback)
    {
        int value;
        return int.TryParse(Field(node, key), out value) ? value : fallback;
    }

    private static void ImportDocument(XmlNode settings, Dictionary<string, object> role, string field, string key)
    {
        var node = settings.SelectSingleNode(field);
        if (node == null || Field(node, "Utf8").Length == 0) return;
        role[key] = RoleAssets.Decode(Convert.FromBase64String(Field(node, "Utf8")));
        role[key + "File"] = Path.GetFileName(Field(node, "FileName"));
    }
}
