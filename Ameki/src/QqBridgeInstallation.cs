using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

internal sealed class QqBridgeInstallation
{
    public readonly string Root, Version;
    private readonly string _config, _lockFile;
    public readonly bool Bundled;
    public bool DependenciesReady { get { return File.Exists(Path.Combine(Root, "node_modules", "@snowluma", "sdk", "package.json")); } }

    public QqBridgeInstallation(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathRooted(root))
            throw new InvalidDataException("请先选择 QQBridge 安装目录中的 config.json。");
        Root = Path.GetFullPath(root);
        _config = Path.Combine(Root, "config.json");
        _lockFile = Path.Combine(Root, "state", "bridge.lock");
        string package = Path.Combine(Root, "package.json");
        if (!File.Exists(package) || !File.Exists(Path.Combine(Root, "src", "bridge.js")))
            throw new InvalidDataException("所选目录缺少 QQBridge 清单或启动文件。");
        var metadata = AccountPolicy.ReadObject(package);
        if (Json.Value(metadata, "name") != "qq-bridge")
            throw new InvalidDataException("所选程序不是本功能支持的 qq-bridge 项目。");
        Version = Json.Value(metadata, "version");
        if (Version != "0.2.1-r2" && Version != "0.2.2-final")
            throw new InvalidDataException("此 QQBridge 版本尚未通过当前适配器的核验。");
        string stamp = Path.Combine(Root, "ivy-bundle.json");
        Bundled = File.Exists(stamp) && Json.Value(AccountPolicy.ReadObject(stamp), "commit") ==
            "12e66d2cdbea1158c085e68c13e80e004989a099" && !File.Exists(_config);
    }

    public bool Running()
    {
        if (!File.Exists(_lockFile)) return false;
        int pid;
        if (!int.TryParse(File.ReadAllText(_lockFile).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out pid) || pid <= 0)
            return false;
        try
        {
            using (var process = Process.GetProcessById(pid))
                return !process.HasExited && string.Equals(process.ProcessName, "node", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }

    private static bool Matches(Dictionary<string, object> current, Dictionary<string, object> desired)
    {
        return current != null && desired.All(pair => Equals(Json.Get(current, pair.Key), pair.Value));
    }

    public bool MatchesConnection(BridgePreference bridge)
    {
        return File.Exists(_config) && Matches(Json.Child(AccountPolicy.ReadObject(_config), "snowluma"), bridge.QqBridgeSettings());
    }

    public string ConsoleToken()
    {
        if (!File.Exists(_config)) return "";
        string token = Json.Value(AccountPolicy.ReadObject(_config), "consoleToken").Trim();
        string path = Path.Combine(Root, "state", "console-token");
        if (token.Length == 0 && File.Exists(path)) token = File.ReadAllText(path).Trim();
        return token;
    }

    public Uri ConsoleAddress()
    {
        if (!File.Exists(_config)) return null;
        var cfg = AccountPolicy.ReadObject(_config);
        string text = Json.Value(cfg, "consolePort");
        int port = 3100;
        if (text.Length > 0 && (!int.TryParse(text, out port) || port < 1024 || port > 65535)) return null;
        return new Uri("http://127.0.0.1:" + port + "/");
    }

    public string DshAddress()
    {
        return File.Exists(_config) ? Json.Value(Json.Child(AccountPolicy.ReadObject(_config), "dsh"), "baseUrl") : "";
    }

    public void SaveDshConnection(Uri address, string token, AccountPolicy policy)
    {
        if (Running()) throw new InvalidOperationException("请先断开本软件启动的 QQBridge，再保存 DSH 连接。");
        var cfg = AccountPolicy.ReadObject(_config);
        var dsh = Json.Child(cfg, "dsh") ?? new Dictionary<string, object>();
        dsh["baseUrl"] = address.AbsoluteUri.TrimEnd('/');
        if (token.Length > 0) dsh["authToken"] = token;
        dsh["autoDiscoverPort"] = false;
        dsh["allowRemote"] = false;
        cfg["dsh"] = dsh;
        if (policy.Enabled)
        {
            cfg["allow"] = new Dictionary<string, object> {
                { "groups", policy.Groups.ToArray() }, { "private", policy.Users.ToArray() }
            };
            cfg["allowAllWhenEmpty"] = false;
        }
        ViridisSession.WriteAtomic(_config, Json.Serialize(cfg));
    }

    public async Task<Dictionary<string, object>> ConsoleStatusAsync()
    {
        try
        {
            var console = ConsoleAddress();
            string token = ConsoleToken();
            if (console == null || token.Length == 0) return null;
            using (var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 1024 * 1024 })
            {
                client.DefaultRequestHeaders.TryAddWithoutValidation("x-console-token", token);
                var json = Json.Object(Json.Parse(await client.GetStringAsync(new Uri(console, "api/status")).ConfigureAwait(false)));
                return Json.Child(json, "snowluma") == null ? null : json;
            }
        }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) { return null; }
        catch (IOException) { return null; }
    }

    public QqBridgeInstallation ForAccount(string profile, string account)
    {
        if (!DependenciesReady) throw new InvalidDataException("已找到 QQBridge，目录仍缺少必要的 Node.js 依赖。");
        if (!Bundled) return this;
        if (!System.Text.RegularExpressions.Regex.IsMatch(account, "^[1-9][0-9]{0,9}$"))
            throw new InvalidDataException("QQBridge 需要有效的账号绑定。");
        string parent = Path.GetFullPath(Path.Combine(profile, "components", "QQBridge", account));
        string target = Path.Combine(parent, "0.2.2-final-12e66d2");
        if (!File.Exists(Path.Combine(target, "config.json")))
        {
            Directory.CreateDirectory(parent);
            string temporary = Path.GetFullPath(Path.Combine(parent, ".initializing-" + Guid.NewGuid().ToString("N")));
            try
            {
                foreach (string dir in new[] { "src", "dsh", "public", "assets", "roles", "scripts", "plugins", "node_modules" })
                    CopyTree(Path.Combine(Root, dir), Path.Combine(temporary, dir));
                foreach (string file in new[] { "package.json", "package-lock.json", "LICENSE", "NOTICE.md" })
                    File.Copy(Path.Combine(Root, file), Path.Combine(temporary, file));
                var cfg = AccountPolicy.ReadObject(Path.Combine(Root, "config.example.json"));
                var dsh = Json.Child(cfg, "dsh");
                dsh["autoDiscoverPort"] = false;
                dsh["allowRemote"] = false;
                cfg["consoleToken"] = Guid.NewGuid().ToString("N");
                cfg["allow"] = new Dictionary<string, object> { { "private", new object[0] }, { "groups", new object[0] } };
                cfg["allowAllWhenEmpty"] = false;
                cfg["ownerQQ"] = null;
                var listener = new TcpListener(IPAddress.Loopback, 0);
                try { listener.Start(); cfg["consolePort"] = ((IPEndPoint)listener.LocalEndpoint).Port; }
                finally { listener.Stop(); }
                ViridisSession.WriteAtomic(Path.Combine(temporary, "config.json"), Json.Serialize(cfg));
                Directory.Move(temporary, target);
            }
            finally
            {
                if (temporary.StartsWith(parent + Path.DirectorySeparatorChar + ".initializing-", StringComparison.OrdinalIgnoreCase) &&
                    Directory.Exists(temporary)) Directory.Delete(temporary, true);
            }
        }
        return new QqBridgeInstallation(target);
    }

    private static void CopyTree(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("内置组件包含意外的文件链接。");
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }
        foreach (var child in Directory.GetDirectories(source))
        {
            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("内置组件包含意外的目录链接。");
            CopyTree(child, Path.Combine(target, Path.GetFileName(child)));
        }
    }

    public string Apply(BridgePreference bridge)
    {
        if (!File.Exists(_config))
        {
            var example = Path.Combine(Root, "config.example.json");
            if (!File.Exists(example)) throw new InvalidDataException("该 QQBridge 缺少初始配置和配置模板。");
            File.Copy(example, _config);
        }
        var current = AccountPolicy.ReadObject(_config);
        var connection = Json.Child(current, "snowluma");
        var desired = bridge.QqBridgeSettings();
        if (Matches(connection, desired)) return "";
        if (Running()) throw new InvalidOperationException("此 QQBridge 实例正在运行。请在该实例中正常退出后再应用配置。");
        if (connection == null)
        {
            if (Json.Get(current, "snowluma") != null) throw new InvalidDataException("QQBridge 的 snowluma 小节格式不正确。");
            current["snowluma"] = connection = new Dictionary<string, object>();
        }
        foreach (var pair in desired) connection[pair.Key] = pair.Value;
        string backup = _config + ".lvdong-relink-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".bak";
        string tmp = _config + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, Json.Serialize(current), new UTF8Encoding(false));
            File.Replace(tmp, _config, backup);
            return backup;
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public Process Launch(string node, BridgePreference bridge, bool isolatedQa = false)
    {
        if (!Matches(Json.Child(AccountPolicy.ReadObject(_config), "snowluma"), bridge.QqBridgeSettings()))
            throw new InvalidOperationException("QQBridge 配置与此账号地址或凭据不同，请先应用配置。");
        if (Running()) return null;
        if (!DependenciesReady)
            throw new InvalidDataException("此 QQBridge 安装缺少自身运行依赖。");
        var info = new ProcessStartInfo(node, "src/bridge.js") {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true
        };
        // Scope these compatibility overrides to the child and this configured account.
        info.EnvironmentVariables["SNOWLUMA_HTTP_URL"] = bridge.HttpAddress;
        info.EnvironmentVariables["SNOWLUMA_TOKEN"] = bridge.Token;
        if (isolatedQa) info.EnvironmentVariables["DSH_HOME"] = Path.Combine(Root, "state", "test-dsh");
        info.EnvironmentVariables.Remove("NODE_OPTIONS");
        return Process.Start(info);
    }
}
