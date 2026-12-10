using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class ViridisSession
{
    private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
    private readonly SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<Dictionary<string, object>>> _pending =
        new ConcurrentDictionary<string, TaskCompletionSource<Dictionary<string, object>>>();
    private readonly ConcurrentQueue<Dictionary<string, object>> _activity = new ConcurrentQueue<Dictionary<string, object>>();
    private readonly string _token = Guid.NewGuid().ToString("N");
    private ClientWebSocket _socket;
    private int _activityCount;
    private int _droppedActivity;
    private volatile bool _stopping;
    private int _echo;
    private int _disconnected;

    public readonly string Account;
    // Explicit per-session real-send arm; never a fixed total quota.
    public readonly bool SendArmed;
    public bool BridgeEnabled { get; private set; }
    public readonly int Port;
    public Process Process { get; private set; }
    public bool Connected { get { return _socket != null && _socket.State == WebSocketState.Open; } }
    public bool ConnectingOrConnected { get { return _socket != null; } }
    public bool Stopping { get { return _stopping; } }
    public bool Disconnected { get { return Volatile.Read(ref _disconnected) != 0; } }
    public int QqPid { get { return 0; } }

    internal async Task<Dictionary<string, object>> ReadDiagnosticSnapshotAsync(CancellationToken cancellation)
    {
        // The diagnostic read owns no foreground WebSocket and cannot switch the selected account.
        using (var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        using (var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 65536 })
        using (var request = new HttpRequestMessage(HttpMethod.Post,
            new Uri("http://127.0.0.1:" + Port + "/get_diagnostic_snapshot")))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            request.Content = new StringContent(Json.Serialize(new Dictionary<string, object> { { "self_id", Account } }),
                Encoding.UTF8, "application/json");
            using (var response = await http.SendAsync(request, cancellation).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var result = Json.Object(Json.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false)));
                Json.RequireSuccess(result);
                var frame = Json.Child(result, "data");
                if (Json.Value(frame, "schema") != "1") throw new InvalidDataException("Diagnostic schema mismatch.");
                return frame;
            }
        }
    }

    private string _bridgeToken;

    public ViridisSession(string account, string qqPath, bool armed, BridgePreference bridge, bool qaRelay = false)
    {
        Account = account;
        SendArmed = armed;
        BridgeEnabled = qaRelay;
        _bridgeToken = bridge.Token;
        var listener = new TcpListener(IPAddress.Loopback, bridge.Port);
        try { listener.Start(); }
        catch (SocketException)
        {
            listener.Stop();
            if (BridgeEnabled) throw;
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
        }
        try { Port = ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    public void Start(string node, string manager, string configPath,
        Action<Dictionary<string, object>, string, bool> output, Action<int> exited)
    {
        var process = new Process {
            StartInfo = StartInfo(node, Path.GetDirectoryName(manager), manager, "--start", configPath),
            EnableRaisingEvents = true
        };
        process.StartInfo.RedirectStandardInput = true;
        process.OutputDataReceived += (s, e) => Report(e.Data, false, output);
        process.ErrorDataReceived += (s, e) => Report(e.Data, true, output);
        process.Exited += (s, e) => {
            try { exited(process.ExitCode); }
            catch (InvalidOperationException) { }
        };
        Process = process;
        if (!process.Start()) throw new InvalidOperationException("无法启动 viridis 管理器。");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    private void Report(string line, bool stderr, Action<Dictionary<string, object>, string, bool> callback)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var frame = Json.Object(Json.Parse(line));
        callback(frame, line, stderr);
    }

    public void WriteQaBridgeConfig(string file)
    {
        if (Account != "10001" || !BridgeEnabled) throw new InvalidOperationException("验收测试只使用模拟账号。");
        WriteAtomic(file, Json.Serialize(new Dictionary<string, object> {
            { "send", "qa-fixture" }, { "account", Account }, { "port", Port },
            { "desktopToken", _token }, { "bridgeToken", _bridgeToken }
        }));
    }

    public async Task ConfigureBridgeAsync(string generation, string mode, string token, int port, string instance)
    {
        var reply = await ActionAsync("set_bridge_connection", new Dictionary<string, object> {
            { "mode", mode }, { "token", token }, { "port", port }, { "instance", instance },
            { "self_id", Account }, { "relink_generation", generation }
        });
        Json.RequireSuccess(reply);
        BridgeEnabled = mode != "off";
        _bridgeToken = mode == "forward" ? token : "";
    }

    public async Task ConfigureDirectAsync(string generation, Dictionary<string, object> settings)
    {
        var reply = await ActionAsync("set_bridge_connection", new Dictionary<string, object> {
            { "mode", "direct" }, { "config", settings }, { "self_id", Account }, { "relink_generation", generation }
        });
        Json.RequireSuccess(reply);
        BridgeEnabled = true;
        _bridgeToken = "";
    }

    public async Task<byte[]> ReadImageAsync(string mediaId)
    {
        if (mediaId.Length != 32 || !mediaId.All(c => (c >= 'a' && c <= 'z') ||
            (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_'))
            throw new InvalidDataException("图片没有可读取的缓存标识。");
        using (var handler = new System.Net.Http.HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        using (var client = new System.Net.Http.HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 16 * 1024 * 1024 })
        {
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
            using (var response = await client.GetAsync("http://127.0.0.1:" + Port + "/relink/media/" + mediaId, _lifetime.Token))
            {
                if (!response.IsSuccessStatusCode) throw new IOException("图片未缓存、已过期或会话授权已变更。");
                return await response.Content.ReadAsByteArrayAsync();
            }
        }
    }

    public async Task ProbeBridgeAsync(string generation)
    {
        if (!BridgeEnabled || generation.Length == 0) throw new InvalidOperationException("此 QQ 会话未开放外部连接。");
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token))
        using (var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        using (var http = new HttpClient(handler) { MaxResponseContentBufferSize = 65536 })
        using (var socket = new ClientWebSocket())
        {
            deadline.CancelAfter(7000);
            var cancellation = deadline.Token;
            var binding = new Dictionary<string, object> { { "self_id", Account }, { "relink_generation", generation } };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _bridgeToken);
            using (var payload = new StringContent(Json.Serialize(binding), Encoding.UTF8, "application/json"))
            using (var response = await http.PostAsync("http://127.0.0.1:" + Port + "/get_status", payload, cancellation))
            {
                if (!response.IsSuccessStatusCode) throw new IOException("HTTP 鉴权或状态查询失败，状态码 " + (int)response.StatusCode + "。");
                var status = Json.Object(Json.Parse(await response.Content.ReadAsStringAsync()));
                var data = Json.Child(status, "data");
                if (Json.Value(status, "retcode") != "0" || !Json.Flag(data, "online") || !Json.Flag(data, "good"))
                    throw new IOException("HTTP 已响应，但该 QQ 会话还未就绪。");
            }

            socket.Options.Proxy = new WebProxy();
            await socket.ConnectAsync(new Uri("ws://127.0.0.1:" + Port + "/?access_token=" + _bridgeToken), cancellation);
            string echo = "check-" + Guid.NewGuid().ToString("N");
            var request = new Dictionary<string, object> { { "action", "get_login_info" }, { "params", binding }, { "echo", echo } };
            await socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(Json.Serialize(request))),
                WebSocketMessageType.Text, true, cancellation);
            var login = await ReceiveProbeReplyAsync(socket, echo, cancellation);
            if (Json.Value(login, "retcode") != "0" || Json.Value(Json.Child(login, "data"), "user_id") != Account)
                throw new IOException("WebSocket 响应的 QQ 账号或连接会话不一致。");
        }
    }

    private static async Task<Dictionary<string, object>> ReceiveProbeReplyAsync(ClientWebSocket socket, string echo,
        CancellationToken cancellation)
    {
        var buffer = new byte[8192];
        using (var message = new MemoryStream())
        {
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellation);
                if (result.MessageType != WebSocketMessageType.Text) break;
                message.Write(buffer, 0, result.Count);
                if (message.Length > 131072) throw new InvalidDataException("WebSocket 检查收到了过长的响应。");
                if (!result.EndOfMessage) continue;
                var frame = Json.Object(Json.Parse(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)));
                if (Json.Value(frame, "echo") == echo) return frame;
                message.SetLength(0);
            }
        }
        throw new IOException("WebSocket 在返回账号前断开。");
    }

    public async Task ConnectAsync(Action<Exception> disconnected)
    {
        var socket = new ClientWebSocket();
        _socket = socket;
        socket.Options.SetRequestHeader("Authorization", "Bearer " + _token);
        try
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token))
            {
                deadline.CancelAfter(10000);
                await socket.ConnectAsync(new Uri("ws://127.0.0.1:" + Port), deadline.Token);
            }
        }
        catch
        {
            if (ReferenceEquals(_socket, socket)) _socket = null;
            try { socket.Dispose(); } catch { }
            throw;
        }
        var receive = ReceiveLoopAsync(socket, disconnected);
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, Action<Exception> disconnected)
    {
        Exception failure = null;
        var buffer = new byte[32768];
        try
        {
            using (var message = new MemoryStream())
            {
                while (socket.State == WebSocketState.Open && !_lifetime.IsCancellationRequested)
                {
                    var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), _lifetime.Token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    message.Write(buffer, 0, result.Count);
                    if (message.Length > 8 * 1024 * 1024) throw new InvalidDataException("管理器帧超过 8 MiB。");
                    if (!result.EndOfMessage) continue;
                    string text = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
                    message.SetLength(0);
                    var frame = Json.Object(Json.Parse(text));
                    if (frame == null) continue;
                    string echo = Json.Value(frame, "echo");
                    TaskCompletionSource<Dictionary<string, object>> waiter;
                    if (echo.Length > 0)
                    {
                        if (_pending.TryRemove(echo, out waiter)) waiter.TrySetResult(frame);
                        continue;
                    }
                    if (Interlocked.Increment(ref _activityCount) <= 2000) _activity.Enqueue(frame);
                    else
                    {
                        Interlocked.Decrement(ref _activityCount);
                        Interlocked.Increment(ref _droppedActivity);
                    }
                }
            }
        }
        catch (Exception ex) { failure = ex; }
        finally
        {
            if (!_stopping) disconnected(failure);
        }
    }

    public bool TryReadActivity(out Dictionary<string, object> frame)
    {
        if (!_activity.TryDequeue(out frame)) return false;
        Interlocked.Decrement(ref _activityCount);
        return true;
    }

    public int ReadDroppedActivity() { return Interlocked.Exchange(ref _droppedActivity, 0); }

    public async Task<Dictionary<string, object>> ActionAsync(string action, Dictionary<string, object> parameters = null, int timeoutMs = 5000)
    {
        var socket = _socket;
        if (_stopping || socket == null || socket.State != WebSocketState.Open)
            throw new InvalidOperationException("本地 WebSocket 未连接。");
        string echo = "ui-" + Interlocked.Increment(ref _echo) + "-" + DateTime.UtcNow.Ticks;
        var request = new Dictionary<string, object> { { "action", action }, { "echo", echo } };
        if (parameters != null) request["params"] = parameters;
        var waiter = new TaskCompletionSource<Dictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[echo] = waiter;
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token))
        {
            deadline.CancelAfter(timeoutMs);
            try
            {
                var bytes = Encoding.UTF8.GetBytes(Json.Serialize(request));
                await _writeLock.WaitAsync(deadline.Token).ConfigureAwait(false);
                try
                {
                    await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, deadline.Token).ConfigureAwait(false);
                }
                finally { _writeLock.Release(); }
                using (deadline.Token.Register(() => waiter.TrySetCanceled()))
                    return await waiter.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (_lifetime.IsCancellationRequested) throw new IOException("连接已关闭。");
                throw new TimeoutException(action + " 等待响应超时。");
            }
            finally { _pending.TryRemove(echo, out waiter); }
        }
    }

    public void Disconnect()
    {
        if (Interlocked.Exchange(ref _disconnected, 1) != 0) return;
        _lifetime.Cancel();
        if (_socket == null) return;
        _socket.Abort();
        _socket.Dispose();
    }

    // Detach the UI WebSocket without terminating the manager or QQ session.
    // Used when the central account panel switches the active account. The
    // receive loop's disconnect callback checks Current(session), so it does
    // not tear down the manager after the switch.
    public void CloseSocket()
    {
        var socket = Interlocked.Exchange(ref _socket, null);
        if (socket == null) return;
        try { socket.Abort(); } catch { }
        try { socket.Dispose(); } catch { }
    }

    public Task<string> StopAsync()
    {
        _stopping = true;
        return Task.Run(() => {
            var notes = new List<string>();
            try { Disconnect(); }
            catch (Exception ex) { notes.Add("关闭 WebSocket：" + ex.Message); }
            if (Process != null)
            {
                try
                {
                    if (!Process.HasExited)
                    {
                        Process.StandardInput.Close();
                        if (!Process.WaitForExit(10000))
                        {
                            Process.Kill();
                            if (!Process.WaitForExit(3000)) notes.Add("管理器终止等待超时");
                            else notes.Add("管理器未按时退出，已结束管理器进程");
                        }
                    }
                    if (Process.HasExited)
                    {
                        Process.WaitForExit(); // flush the final redirected evidence
                        if (Process.ExitCode != 0) notes.Add("管理器退出码 " + Process.ExitCode);
                    }
                }
                catch (Exception ex) { notes.Add("停止管理器：" + ex.Message); }
                finally { Process.Dispose(); }
            }
            return string.Join("；", notes);
        });
    }

    private static ProcessStartInfo StartInfo(string node, string directory, params string[] args)
    {
        // All arguments are an option or absolute file path; Windows file names cannot contain quotes.
        var info = new ProcessStartInfo(node, string.Join(" ", args.Select(arg => "\"" + arg + "\""))) {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        return info;
    }

    public static async Task<Dictionary<string, object>> RunQueryAsync(string node, string manager, params string[] args)
    {
        if (!File.Exists(node) || !File.Exists(manager)) throw new FileNotFoundException("viridis 运行文件缺失。");
        using (var process = System.Diagnostics.Process.Start(StartInfo(node, Path.GetDirectoryName(manager), new[] { manager }.Concat(args).ToArray())))
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            bool exited = await Task.Run(() => process.WaitForExit(60000)).ConfigureAwait(false);
            if (!exited)
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                throw new TimeoutException("本地诊断查询超时。");
            }
            var data = Json.Object(Json.Parse(await output.ConfigureAwait(false)));
            string errors = await error.ConfigureAwait(false);
            if (process.ExitCode != 0 || data == null)
            {
                var detail = Json.Value(Json.Object(Json.Parse(errors)), "reason");
                throw new InvalidOperationException(detail.Length == 0 ? "查询失败，退出码 " + process.ExitCode : detail);
            }
            return data;
        }
    }

    public static void WriteAtomic(string file, string contents)
    {
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        try
        {
            File.WriteAllText(temporary, contents, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temporary, file, null);
            else File.Move(temporary, file);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

internal static class Json
{
    private static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }; }
    public static string Serialize(object value) { return Serializer().Serialize(value); }
    public static object Parse(string text)
    {
        try { return Serializer().DeserializeObject(text); }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }
    public static Dictionary<string, object> Object(object value) { return value as Dictionary<string, object>; }
    public static object Get(Dictionary<string, object> value, string key)
    {
        object result;
        return value != null && value.TryGetValue(key, out result) ? result : null;
    }
    public static Dictionary<string, object> Child(Dictionary<string, object> value, string key) { return Object(Get(value, key)); }
    public static string Value(Dictionary<string, object> value, string key)
    {
        return Convert.ToString(Get(value, key), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }
    public static bool Flag(Dictionary<string, object> value, string key) { return Equals(Get(value, key), true); }
    public static object[] Array(Dictionary<string, object> value, string key) { return Get(value, key) as object[]; }
    public static void RequireSuccess(Dictionary<string, object> response)
    {
        string code = Value(response, "retcode");
        if (code != "0") throw new InvalidOperationException("返回码 " + (code.Length == 0 ? "未知" : code) + " " + Value(response, "message"));
    }
}
