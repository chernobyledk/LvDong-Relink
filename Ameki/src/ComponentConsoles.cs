using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed partial class MainForm
{
    private ComponentConsole _qqConsolePage, _astrConsolePage;
    private sealed class ComponentConsole
    {
        public bool Astr, Loading;
        public Control Page;
        public Panel Surface;
        public Label Status;
        public WebView2 View;
        public Uri Origin;
        public string BrowserData;
    }

    private ComponentConsole BuildComponentConsole(bool astr)
    {
        var pane = new ComponentConsole { Astr = astr };
        var page = Stack(40, 29, -1);
        var controls = Row();
        controls.Controls.Add(Button("打开本地控制台", 143, async (s, e) => await ShowComponentConsoleAsync(pane), true));
        controls.Controls.Add(Button("关闭此页面", 114, (s, e) => ClearConsoleView(pane)));
        controls.Controls.Add(Button("用浏览器打开", 123, (s, e) => OpenComponentBrowser(pane)));
        controls.Controls.Add(Button("返回连接设置", 111, (s, e) => ReturnToExternalSettings()));
        if (!astr)
        {
            controls.Controls.Add(Button("复制控制台令牌", 143, (s, e) => CopyQqConsoleToken(pane)));
        }
        else
        {
            controls.Controls.Add(Button("复制首次登录密码", 143, (s, e) => CopyAstrInitialPassword(pane)));
            controls.Controls.Add(Button("首次登录与模型", 143, async (s, e) => {
                if (_startingBridge || _closing || !IsQqId(SelectedAccount) || Mock && !_qaRelay)
                {
                    pane.Status.Text = "请先选择 QQ 账号或加载隔离验收会话。";
                    return;
                }
                _bridgeStartup = OpenAstrSetupAsync();
                await _bridgeStartup;
            }));
        }
        pane.Status = Notice(astr ? "AstrBot 使用原控制台登录；首次密码只复制到剪贴板，不显示在界面或日志。" :
            "QQBridge 使用原控制台登录。请复制当前账号对应的控制台令牌，并在页面中输入。");
        pane.Surface = new Panel { Dock = DockStyle.Fill, BackColor = System.Drawing.Color.White, Margin = Padding.Empty };
        page.Controls.Add(controls, 0, 0);
        page.Controls.Add(pane.Status, 0, 1);
        page.Controls.Add(pane.Surface, 0, 2);
        pane.Page = page;
        return pane;
    }

    private QqBridgeInstallation CurrentQqConsole()
    {
        string account = SelectedAccount;
        if (_qqConsoleAccount == account && _qqRuntime != null && _qqRuntime.Running()) return _qqRuntime;
        if (_qaProfile || Mock || !IsQqId(account)) return null;
        // Managed per-account components live under Profile/components; they
        // are not in the generic installation search roots. Without this,
        // reopening LvDong Relink made a still-running QQBridge console invisible.
        var managed = AccountQqBridgeCandidates(Profile, account).FirstOrDefault(item => item.Running());
        if (managed != null) return managed;
        return _bridgePreference.Port != 0 && _bridgePreference.Token.Length != 0
            ? QqBridgeCandidates(_bridgePreference.QqBridgeRoot).FirstOrDefault(item =>
                item.Running() && item.MatchesConnection(_bridgePreference))
            : null;
    }

    private static IEnumerable<QqBridgeInstallation> AccountQqBridgeCandidates(string profile, string account)
    {
        string parent = Path.Combine(profile, "components", "QQBridge", account);
        if (!Directory.Exists(parent)) yield break;
        string[] directories;
        try { directories = Directory.GetDirectories(parent); }
        catch (IOException) { yield break; }
        catch (UnauthorizedAccessException) { yield break; }
        foreach (string root in directories)
        {
            QqBridgeInstallation candidate = null;
            try { candidate = new QqBridgeInstallation(root); }
            catch (IOException) { }
            catch (InvalidDataException) { }
            catch (ArgumentException) { }
            if (candidate != null) yield return candidate;
        }
    }

    private Uri GetComponentConsoleAddress(bool astr)
    {
        if (!astr)
        {
            var qq = CurrentQqConsole();
            return qq == null ? null : qq.ConsoleAddress();
        }
        var endpoint = _astrAccount == SelectedAccount ? _astrEndpoint : null;
        if (endpoint == null && !_qaProfile && !Mock)
        {
            string selected = _astrConfig;
            if (selected.Length == 0 && IsQqId(SelectedAccount))
            {
                string managed = Path.Combine(Profile, "astrbot", SelectedAccount, "data", "cmd_config.json");
                if (File.Exists(managed)) selected = managed;
            }
            if (selected.Length > 0)
            {
                try { endpoint = AstrBotInstallation.ReadEndpoint(selected, _bridgePreference.AstrPort); }
                catch (Exception) { endpoint = null; }
            }
        }
        return endpoint == null || endpoint.Dashboard == 0 ? null : new Uri("http://127.0.0.1:" + endpoint.Dashboard + "/");
    }

    private static bool IsConsoleUri(Uri origin, string target, bool allowSocket = false)
    {
        Uri requested;
        return Uri.TryCreate(target, UriKind.Absolute, out requested) &&
            (requested.Scheme == "http" || (allowSocket && requested.Scheme == "ws")) &&
            requested.Host == "127.0.0.1" && requested.Port == origin.Port && requested.UserInfo.Length == 0;
    }

    private async Task ShowComponentConsoleAsync(ComponentConsole pane)
    {
        if (pane.Loading || _closing) return;
        pane.Loading = true;
        string account = SelectedAccount;
        try
        {
            Uri origin = GetComponentConsoleAddress(pane.Astr);
            if (origin == null || !await LocalListenerAsync(origin.Port))
            {
                ClearConsoleView(pane);
                pane.Status.Text = "未检测到此组件的本地控制台。可在「外部连接」启动或选择已有安装。";
                return;
            }
            if (_closing || account != SelectedAccount) return;
            string data = Path.Combine(Profile, "webview2", (pane.Astr ? "astrbot-" : "qqbridge-") + origin.Port + "-" +
                (IsQqId(SelectedAccount) ? SelectedAccount : "local"));
            if (pane.View != null && (pane.Origin != origin || pane.BrowserData != data)) ClearConsoleView(pane);
            if (pane.View == null)
            {
                pane.Origin = origin;
                pane.BrowserData = data;
                pane.View = new WebView2 { Dock = DockStyle.Fill };
                pane.Surface.Controls.Add(pane.View);
                pane.Status.Text = "正在加载实际本地控制台…";
                var browser = CoreWebView2Environment.CreateAsync(null, data);
                if (await Task.WhenAny(browser, Task.Delay(12000)) != browser)
                    throw new TimeoutException("等待 WebView2 环境超时");
                if (_closing || pane.View == null) return;
                var attach = pane.View.EnsureCoreWebView2Async(await browser);
                if (await Task.WhenAny(attach, Task.Delay(12000)) != attach)
                    throw new TimeoutException("等待 WebView2 控件超时");
                await attach;
                if (_closing || pane.View == null) return;
                var core = pane.View.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.NavigationStarting += (s, e) => { e.Cancel = !IsConsoleUri(origin, e.Uri); };
                core.FrameNavigationStarting += (s, e) => { e.Cancel = !IsConsoleUri(origin, e.Uri); };
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                    CoreWebView2WebResourceRequestSourceKinds.All);
                core.WebResourceRequested += (s, e) => {
                    Uri resource;
                    if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out resource) &&
                        (resource.Scheme == "data" || resource.Scheme == "blob" || resource.AbsoluteUri == "about:blank"))
                        return;
                    if (!IsConsoleUri(origin, e.Request.Uri, true))
                        e.Response = core.Environment.CreateWebResourceResponse(
                            new MemoryStream(), 403, "Forbidden", "Cache-Control: no-store");
                };
                core.NewWindowRequested += (s, e) => { e.Handled = true; };
                core.DownloadStarting += (s, e) => { e.Cancel = true; };
                core.NavigationCompleted += (s, e) => {
                    pane.Status.Text = e.HttpStatusCode == 401 ? "本地控制台要求登录，请使用原有凭据。" : e.IsSuccess ?
                        "本地控制台已打开 · 127.0.0.1:" + origin.Port + " · 使用原有鉴权" :
                        "控制台页面加载失败。请核对第三方进程是否在运行。";
                };
            }
            pane.View.CoreWebView2.Navigate(origin.AbsoluteUri);
            pane.Status.Text = "当前账号 " + (IsQqId(SelectedAccount) ? SelectedAccount : "未选择") +
                (pane.Astr ? " · AstrBot 原登录" : " · QQBridge 本机令牌/原登录") +
                " · 控制台进程与配置按账号隔离";
        }
        catch (Exception ex)
        {
            ClearConsoleView(pane);
            pane.Status.Text = (ex is TimeoutException ? "内嵌控制台启动超时。" : "内嵌控制台未能加载。") +
                "请检查 WebView2 运行环境，或暂用浏览器打开。";
        }
        finally { pane.Loading = false; }
    }

    private static void ClearConsoleView(ComponentConsole pane)
    {
        if (pane == null) return;
        if (pane.View != null)
        {
            pane.Surface.Controls.Remove(pane.View);
            pane.View.Dispose();
            pane.View = null;
        }
        pane.Origin = null;
        pane.Status.Text = "页面已关闭，桥接进程继续运行。";
    }

    private void OpenComponentBrowser(ComponentConsole pane)
    {
        try
        {
            var address = GetComponentConsoleAddress(pane.Astr);
            if (address != null) Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
            else pane.Status.Text = "请先启动该组件。";
        }
        catch (Exception) { pane.Status.Text = "无法打开此组件的本机控制台。"; }
    }

    private void CopyQqConsoleToken(ComponentConsole pane)
    {
        try
        {
            var bridge = CurrentQqConsole();
            string token = bridge == null ? "" : bridge.ConsoleToken();
            if (token.Length == 0) { pane.Status.Text = "启动 QQBridge 后可取得此实例的原控制台令牌。"; return; }
            Clipboard.SetText(token);
            pane.Status.Text = "已复制当前实例的令牌，可用于原控制台登录；界面和日志不显示完整令牌。";
        }
        catch (Exception) { pane.Status.Text = "未能复制令牌。请检查剪贴板与此组件的启动状态。"; }
    }

    private void CopyAstrInitialPassword(ComponentConsole pane)
    {
        try
        {
            string password = AstrBotInstallation.InitialPassword(ManagedAstrProfile);
            if (string.IsNullOrEmpty(password))
            {
                pane.Status.Text = "当前 AstrBot 没有可读取的首次登录密码；请使用原控制台已有账户登录。";
                return;
            }
            Clipboard.SetText(password);
            pane.Status.Text = "已复制 AstrBot 首次登录密码到剪贴板；不会在界面或日志中显示。";
        }
        catch (Exception)
        {
            pane.Status.Text = "没有可读取的首次登录密码。请使用 AstrBot 原控制台已有账户，或在外部连接页完成首次设置。";
        }
    }
}
