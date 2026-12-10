using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal sealed class AstrBotEndpoint
{
    public readonly int Port, Dashboard;
    public readonly string Token, ConfigFile;

    public AstrBotEndpoint(int port, int dashboard, string token, string configFile)
    {
        Port = port;
        Dashboard = dashboard;
        Token = token;
        ConfigFile = configFile;
    }

    public bool HasModel
    {
        get
        {
            if (!File.Exists(ConfigFile)) return false;
            var config = AccountPolicy.ReadObject(ConfigFile);
            var providers = Json.Array(config, "provider");
            return providers != null && providers.Any(item => Json.Flag(Json.Object(item), "enable"));
        }
    }
}

internal sealed class AstrBotInstallation
{
    public const string SupportedVersion = "4.30.3";
    public readonly string Root, Python, Assets;
    public bool CanLaunch { get { return File.Exists(Python); } }

    private static string ComponentRoot
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LvDong Relink", "components"); }
    }

    public AstrBotInstallation(string root)
    {
        Root = Path.GetFullPath(root);
        Python = Path.Combine(Root, ".venv", "Scripts", "python.exe");
        string project = Path.Combine(Root, "pyproject.toml");
        if (!File.Exists(Path.Combine(Root, "main.py")) || !File.Exists(project) ||
            !Directory.Exists(Path.Combine(Root, "astrbot", "core")) ||
            !File.ReadLines(project).Any(line => line.Trim() == "version = \"" + SupportedVersion + "\""))
            throw new InvalidDataException("目录中未找到受支持的 AstrBot " + SupportedVersion + " 清单和启动入口。");
        string dist = Path.Combine(Root, "dashboard-files");
        Assets = Directory.Exists(dist) ?
            Directory.EnumerateFiles(dist, "index.html", SearchOption.AllDirectories).Select(Path.GetDirectoryName).FirstOrDefault() ?? "" : "";
    }

    public static AstrBotInstallation Discover(string saved)
    {
        var roots = ComponentLocations.Nearby().Concat(new[] {
            ComponentLocations.LoadPath(saved), Path.Combine(ComponentRoot, "AstrBot-" + SupportedVersion),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AstrBot")
        }).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (root.Length == 0 || !File.Exists(Path.Combine(root, "pyproject.toml"))) continue;
            try { return new AstrBotInstallation(root); }
            catch (IOException) { }
            catch (InvalidDataException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    public static string ExistingConfig(AstrBotInstallation installation = null)
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (installation != null)
        {
            string local = Path.Combine(installation.Root, "data", "cmd_config.json");
            if (File.Exists(local)) return local;
        }
        string file = Path.Combine(root, ".astrbot", "data", "cmd_config.json");
        return File.Exists(file) ? file : "";
    }

    public static AstrBotEndpoint ReadEndpoint(string configFile, int preferredPort)
    {
        var config = AccountPolicy.ReadObject(configFile);
        var platforms = Json.Array(config, "platform") ?? new object[0];
        var candidates = new List<AstrBotEndpoint>();
        int dashboard = PortNumber(Json.Child(config, "dashboard"), "port");
        foreach (object value in platforms)
        {
            var adapter = Json.Object(value);
            if (Json.Value(adapter, "type") != "aiocqhttp" || !Json.Flag(adapter, "enable")) continue;
            string host = Json.Value(adapter, "ws_reverse_host");
            int port = PortNumber(adapter, "ws_reverse_port");
            if (port == 0 || (host != "127.0.0.1" && host != "0.0.0.0" && host != "localhost")) continue;
            candidates.Add(new AstrBotEndpoint(port, dashboard, Json.Value(adapter, "ws_reverse_token"), configFile));
        }
        var exact = candidates.FirstOrDefault(item => item.Port == preferredPort);
        if (exact != null) return exact;
        if (candidates.Count == 1) return candidates[0];
        throw new InvalidDataException(candidates.Count == 0 ? "所选 AstrBot 没有可用的本机 OneBot v11 适配器。" :
            "所选 AstrBot 有多个 OneBot v11 适配器，请本页填写对应端口。");
    }

    private static int PortNumber(Dictionary<string, object> data, string key)
    {
        int value;
        return int.TryParse(Json.Value(data, key), out value) && value >= 1024 && value <= 65535 ? value : 0;
    }

    public static string InitialPassword(string profile)
    {
        Directory.CreateDirectory(profile);
        string file = Path.Combine(profile, "dashboard-initial-password.bin");
        if (File.Exists(file))
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser));
        string password = "Ivy-" + Guid.NewGuid().ToString("N");
        byte[] encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser);
        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(encrypted, 0, encrypted.Length);
        return password;
    }

    public Process Launch(string runner, string profile, AstrBotEndpoint endpoint)
    {
        if (!File.Exists(runner)) throw new FileNotFoundException("AstrBot 启动组件缺失。");
        if (!CanLaunch) throw new InvalidDataException("已找到 AstrBot，目录仍缺少它的独立 Python 运行环境。");
        var start = new ProcessStartInfo(Python, "\"" + runner + "\" \"" + Root + "\"") {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
        var settings = new Dictionary<string, object> {
            { "port", endpoint.Port }, { "dashboard", endpoint.Dashboard }, { "token", endpoint.Token },
            { "profile", profile }, { "assets", Assets }, { "password", InitialPassword(profile) }
        };
        var process = new Process { StartInfo = start };
        // Do not retain upstream bootstrap output. It may contain the initial password.
        process.OutputDataReceived += (s, e) => { };
        process.ErrorDataReceived += (s, e) => { };
        if (!process.Start()) throw new InvalidOperationException("无法启动 AstrBot 进程。");
        try
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            byte[] payload = Encoding.UTF8.GetBytes(Json.Serialize(settings) + "\n");
            process.StandardInput.BaseStream.Write(payload, 0, payload.Length);
            process.StandardInput.BaseStream.Flush();
            return process;
        }
        catch
        {
            process.StandardInput.Close();
            process.Dispose();
            throw;
        }
    }
}
