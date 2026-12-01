using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Starward.Core;
using Starward.Core.DeviceFp;
using Starward.Core.GameRecord;
using Starward.Core.Passport;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics;
using Windows.Storage;
using Windows.System;


namespace Starward.Features.GameRecord;

[INotifyPropertyChanged]
public sealed partial class BBSWebBridgeWindow : WindowBase
{


    private readonly ILogger<BBSWebBridgeWindow> _logger = AppConfig.GetLogger<BBSWebBridgeWindow>();


    private readonly HttpClient _httpClient = AppConfig.GetService<HttpClient>();



    private const string miHoYoJSInterface = """
        if (window.MiHoYoJSInterface === undefined) {
            window.MiHoYoJSInterface = {
                postMessage: function(arg) { chrome.webview.postMessage(arg) },
                closePage: function() { this.postMessage('{"method":"closePage"}') },
            };
        }
        """;


    private const string HideScrollBarScript = """
        let st = document.createElement('style');
        st.innerHTML = '::-webkit-scrollbar{display:none}';
        document.querySelector('body').appendChild(st);
        """;




    public BBSWebBridgeWindow()
    {
        this.InitializeComponent();
        InitializeWindow();
        this.Closed += BBSWebBridgeWindow_Closed;
    }



    private void InitializeWindow()
    {
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        Title = Lang.HoyolabToolboxPage_BattleChronicle;
        RootGrid.RequestedTheme = ShouldAppsUseDarkMode() ? ElementTheme.Dark : ElementTheme.Light;
        AdaptTitleBarButtonColorToActuallTheme();
        SetIcon();
        CenterInScreen();
    }




    private void CenterInScreen()
    {
        Microsoft.UI.WindowId windowId = MainWindowId.Value == 0 ? AppWindow.Id : MainWindowId;
        RectInt32 workArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Nearest).WorkArea;
        int h = (int)(workArea.Height * 0.95);
        int w = (int)(h / 16.0 * 9.0);
        if (w > workArea.Width)
        {
            w = (int)(workArea.Width * 0.95);
            h = (int)(w * 16.0 / 9.0);
        }
        int x = workArea.X + (workArea.Width - w) / 2;
        int y = workArea.Y + (workArea.Height - h) / 2;
        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
    }




    [ObservableProperty]
    private GameRecordRole? _currentRole;
    partial void OnCurrentRoleChanged(GameRecordRole? value)
    {
        try
        {
            if (initialized)
            {
                _ = LoadPageAsync(true);
            }
        }
        catch { }
    }


    public string DocumentTitle { get; set => SetProperty(ref field, value); } = string.Empty;


    public string? WebUrl { get; set; }



    public event EventHandler<object> WebPageClosed;



    private bool initialized;


    private AndroidDeviceInfo? _androidDeviceInfo;

    private readonly Dictionary<string, string> cookieDic = new();



    private GameBiz CurrentGameBiz => new(CurrentRole?.GameBiz);




    private async Task InitializeWebViewAsync()
    {
        try
        {
            if (initialized)
            {
                return;
            }
            const int ERROR_BUSY = unchecked((int)0x800700AA);
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    await webview2.EnsureCoreWebView2Async();
                    break;
                }
                catch (Exception ex) when (attempt < 3 && ex.HResult == ERROR_BUSY)
                {
                    // Another process sharing this user data folder may be
                    // shutting down its last WebView.
                    _logger.LogWarning(ex, "WebView2 is busy, retrying ({Attempt})", attempt + 1);
                    await Task.Delay(300 * (attempt + 1));
                }
            }
            var coreWebView2 = webview2.CoreWebView2;
            coreWebView2.Settings.UserAgent = CurrentGameBiz.IsChinaServer() ? GameRecordClientBase.HyperionUAContent : GameRecordClientBase.HoyolabUAContent;

            coreWebView2.NavigationStarting -= Corewebview2_NavigationStarting;
            coreWebView2.NavigationStarting += Corewebview2_NavigationStarting;
            coreWebView2.DOMContentLoaded -= Corewebview2_DOMContentLoaded;
            coreWebView2.DOMContentLoaded += Corewebview2_DOMContentLoaded;
            coreWebView2.WebMessageReceived -= CoreWebView2_WebMessageReceived;
            coreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
            coreWebView2.DocumentTitleChanged -= CoreWebView2_DocumentTitleChanged;
            coreWebView2.DocumentTitleChanged += CoreWebView2_DocumentTitleChanged;

            initialized = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            _logger.LogError(ex, "Initialize WebView2 failed.");
        }
    }



    public async Task LoadPageAsync(bool force = false)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(WebUrl))
            {
                return;
            }
            if (!Uri.TryCreate(WebUrl.Trim(), UriKind.Absolute, out Uri? uri))
            {
                _logger.LogError("Invalid WebUrl: {WebUrl}", WebUrl);
                return;
            }

            await InitializeWebViewAsync();

            _androidDeviceInfo = await AppConfig.GetService<GameRecordRoleService>().GetDeviceInfoAsync(CurrentGameBiz.IsChinaServer() ? ServerRegion.miHoYo : ServerRegion.HoYoverse);

            var coreWebView2 = webview2.CoreWebView2;
            if (coreWebView2.Source is "about:blank" || force)
            {
                var manager = coreWebView2.CookieManager;
                string cookieUrl = uri.GetLeftPart(UriPartial.Authority);
                var cookies = await manager.GetCookiesAsync(cookieUrl);
                foreach (var cookie in cookies)
                {
                    manager.DeleteCookie(cookie);
                }

                await Task.Delay(60);
                ParseCookie();
                string cookieDomain = GetCookieDomain(uri);
                foreach (var cookie in cookieDic)
                {
                    manager.AddOrUpdateCookie(manager.CreateCookie(cookie.Key, cookie.Value, cookieDomain, "/"));
                }

                coreWebView2.Navigate(uri.AbsoluteUri);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }




    private static string GetCookieDomain(Uri uri)
    {
        if (uri.Host.EndsWith("hoyolab.com", StringComparison.OrdinalIgnoreCase))
        {
            return ".hoyolab.com";
        }
        if (uri.Host.EndsWith("mihoyo.com", StringComparison.OrdinalIgnoreCase))
        {
            return ".mihoyo.com";
        }
        return uri.Host;
    }




    private void ParseCookie()
    {
        cookieDic.Clear();
        var cookies = CurrentRole?.Cookie?.Split(';');
        if (cookies is null)
        {
            return;
        }
        foreach (var item in cookies)
        {
            int index = item.Trim().IndexOf('=');
            if (index > 0 && index < item.Length - 1)
            {
                cookieDic[item.Trim().Substring(0, index)] = item.Trim().Substring(index + 1);
            }
        }
    }







    #region Core WebView



    private async void Corewebview2_NavigationStarting(Microsoft.Web.WebView2.Core.CoreWebView2 sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationStartingEventArgs args)
    {
        try
        {
            await webview2.ExecuteScriptAsync(miHoYoJSInterface);
        }
        catch { }
    }


    private async void Corewebview2_DOMContentLoaded(Microsoft.Web.WebView2.Core.CoreWebView2 sender, Microsoft.Web.WebView2.Core.CoreWebView2DOMContentLoadedEventArgs args)
    {
        try
        {
            await webview2.ExecuteScriptAsync(HideScrollBarScript);
        }
        catch { }
    }


    private async void CoreWebView2_WebMessageReceived(Microsoft.Web.WebView2.Core.CoreWebView2 sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            string message = args.TryGetWebMessageAsString();
            Debug.WriteLine(message);
            JsParam param = JsonSerializer.Deserialize<JsParam>(message)!;
            JsResult? result = await HandleJsMessageAsync(param);
            Debug.WriteLine(JsonSerializer.Serialize(result));
            await CallbackAsync(param.Callback, result);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }


    private void CoreWebView2_DocumentTitleChanged(Microsoft.Web.WebView2.Core.CoreWebView2 sender, object args)
    {
        try
        {
            DocumentTitle = sender.DocumentTitle;
            Title = sender.DocumentTitle;
        }
        catch { }
    }


    #endregion




    #region Js Message Method




    private async Task CallbackAsync(string? callback, JsResult? result)
    {
        if (callback == null)
        {
            return;
        }
        var js = $"""
            javascript:mhyWebBridge("{callback}"{(result == null ? "" : "," + result.ToString())})
            """;

        await webview2.ExecuteScriptAsync(js);
    }



    private async Task<JsResult?> HandleJsMessageAsync(JsParam param)
    {
        return param.Method switch
        {
            "closePage" => ClosePage(param),
            "configure_share" => null,
            "eventTrack" => null,
            //"getActionTicket" => await GetActionTicketAsync(param),
            "getCookieInfo" => GetCookieInfo(param),
            "getCookieToken" => GetCookieToken(param),
            "getDS" => GetDynamicSecrectV1(param),
            "getDS2" => GetDynamicSecrectV2(param),
            "getHTTPRequestHeaders" => GetHttpRequestHeader(param),
            "getStatusBarHeight" => GetStatusBarHeight(param),
            "getUserInfo" => GetUserInfo(param),
            "hideLoading" => null,
            "login" => null,
            "pushPage" => PushPage(param),
            "showLoading" => null,
            "share" => await HandleShareAsync(param),
            "getCurrentLocale" => GetCurrentLocale(param),
            _ => null,
        };
    }



    private async Task<JsResult?> HandleShareAsync(JsParam param)
    {
        if (param.Payload?["type"]?.ToString() is "screenshot")
        {
            await CaptureScreenshotAsync();
        }
        else if (param.Payload?["type"]?.ToString() is "image")
        {
            string? base64 = param.Payload?["content"]?["image_base64"]?.ToString();
            await ConvertScreenshotFromBase64StringAsync(base64);
        }
        else if (param.Payload?["imageUrls"]?[0]?.ToString() is string { Length: > 0 } url)
        {
            await DownloadScreenshotAsync(url);
        }
        return null;
    }



    private byte[]? screenshotBytes;


    private async Task CaptureScreenshotAsync()
    {
        try
        {
            string data = await webview2.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", """{"captureBeyondViewport": true}""");
            string? base64 = JsonNode.Parse(data)?["data"]?.ToString();
            await ConvertScreenshotFromBase64StringAsync(base64);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "capture screenshot");
            Grid_Screenshot.Visibility = Visibility.Collapsed;
        }
    }



    private async Task ConvertScreenshotFromBase64StringAsync(string? base64)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(base64))
            {
                screenshotBytes = Convert.FromBase64String(base64);
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(new MemoryStream(screenshotBytes).AsRandomAccessStream());
                Image_Screenshot.Source = bitmap;
                Grid_Screenshot.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Convert screenshot from base64");
            Grid_Screenshot.Visibility = Visibility.Collapsed;
        }
    }



    private async Task DownloadScreenshotAsync(string url)
    {
        try
        {
            var source = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            screenshotBytes = await _httpClient.GetByteArrayAsync(url, source.Token);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(new MemoryStream(screenshotBytes).AsRandomAccessStream());
            Image_Screenshot.Source = bitmap;
            Grid_Screenshot.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "download screenshot");
            Grid_Screenshot.Visibility = Visibility.Collapsed;
        }
    }




    private async void Button_SaveScreenshot_Click(object sender, RoutedEventArgs e)
    {
        await SaveScreenshotAsync();
    }



    private async Task SaveScreenshotAsync()
    {
        try
        {
            if (screenshotBytes is not null)
            {
                string name = $"{DateTimeOffset.Now.ToUnixTimeMilliseconds()}.png";
                string? file = await FileDialogHelper.OpenSaveFileDialogAsync(RootGrid.XamlRoot, name, ("Png File", ".png"));
                if (!string.IsNullOrWhiteSpace(file))
                {
                    await File.WriteAllBytesAsync(file, screenshotBytes);
                    CloseScreenshotGrid();
                    var storage = await StorageFile.GetFileFromPathAsync(file);
                    var options = new FolderLauncherOptions();
                    options.ItemsToSelect.Add(storage);
                    await Launcher.LaunchFolderAsync(await storage.GetParentAsync(), options);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save screenshot");
        }
    }



    private async void Button_CopyScreenshot_Click(object sender, RoutedEventArgs e)
    {
        await CopyScreenshotAsync();
    }



    private async Task CopyScreenshotAsync()
    {
        try
        {
            if (screenshotBytes is not null)
            {
                string file = Path.GetTempFileName();
                await File.WriteAllBytesAsync(file, screenshotBytes);
                var storage = await StorageFile.GetFileFromPathAsync(file);
                ClipboardHelper.SetBitmap(storage);
                CloseScreenshotGrid();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Copy screenshot");
        }
    }



    private void Button_CloseScreenshot_Click(object sender, RoutedEventArgs e)
    {
        CloseScreenshotGrid();
    }



    private void CloseScreenshotGrid()
    {
        try
        {
            screenshotBytes = null;
            Grid_Screenshot.Visibility = Visibility.Collapsed;
        }
        catch { }
    }



    private JsResult? GetCurrentLocale(JsParam param)
    {
        int offset = TimeZoneInfo.Local.BaseUtcOffset.Hours;
        return new()
        {
            Data = new()
            {
                ["language"] = LanguageUtil.FilterLanguage(CultureInfo.CurrentUICulture.Name),
                ["timeZone"] = offset switch
                {
                    > 0 => $"GMT+{offset}",
                    < 0 => $"GMT{offset}",
                    _ => "GMT",
                },
            }
        };
    }



    private JsResult? GetCookieToken(JsParam param)
    {
        return new()
        {
            Data = new()
            {
                ["cookie_token"] = cookieDic.GetValueOrDefault("cookie_token") ?? cookieDic.GetValueOrDefault("cookie_token_v2") ?? "",
            },
        };
    }


    private JsResult? ClosePage(JsParam param)
    {
        if (webview2.CoreWebView2.CanGoBack)
        {
            webview2.CoreWebView2.GoBack();
        }
        else
        {
            WebPageClosed?.Invoke(this, EventArgs.Empty);
        }
        return null;
    }



    private JsResult? PushPage(JsParam param)
    {
        string? url = param.Payload?["page"]?.ToString();
        if (!string.IsNullOrWhiteSpace(url))
        {
            // 避免在浏览星穹铁道我的全部角色时，出现版本过低的错误
            url = url.Replace("rolePageAccessNotAllowed=&", "");
            webview2.CoreWebView2.Navigate(url);
        }
        return null;
    }


    private JsResult? GetUserInfo(JsParam param)
    {
        return new()
        {
            Data = new()
            {
                ["id"] = CurrentRole?.Uid ?? 0,
                ["gender"] = "",
                ["nickname"] = CurrentRole?.Nickname ?? "",
                ["introduce"] = "",
                ["avatar_url"] = "",
            },
        };
    }


    private JsResult? GetStatusBarHeight(JsParam param)
    {
        return new()
        {
            Data = new()
            {
                ["statusBarHeight"] = 0
            }
        };
    }


    private JsResult? GetCookieInfo(JsParam param)
    {
        var dict = cookieDic.ToDictionary(x => x.Key, x => (object)x.Value);
        return new()
        {
            Data = dict,
        };
    }


    private JsResult? GetHttpRequestHeader(JsParam param)
    {
        return new()
        {
            Data = new()
            {
                ["x-rpc-client_type"] = "2",
                ["x-rpc-app_version"] = CurrentGameBiz.IsChinaServer() ? GameRecordClientBase.HyperionAppVersion : GameRecordClientBase.HoyolabAppVersion,
                ["x-rpc-sys_version"] = "17",
                ["x-rpc-channel"] = CurrentGameBiz.IsChinaServer() ? "miyousheluodi" : "google",
                ["x-rpc-device_id"] = _androidDeviceInfo?.BbsDeviceId ?? "",
                ["x-rpc-device_fp"] = _androidDeviceInfo?.DeviceFp ?? "",
                ["x-rpc-device_name"] = _androidDeviceInfo?.ExtFields.DeviceName ?? "",
                ["x-rpc-device_model"] = _androidDeviceInfo?.ExtFields.Model ?? "",
                ["Referer"] = CurrentGameBiz.IsChinaServer() ? "https://app.mihoyo.com" : "https://app.hoyolab.com",
            },
        };
    }


    #endregion




    #region Dynamic Secret




    private JsResult? GetDynamicSecrectV1(JsParam param)
    {
        return new JsResult
        {
            Data = new()
            {
                ["DS"] = DynamicSecret.CreateWebDS1(CurrentGameBiz.IsChinaServer() ? ServerRegion.miHoYo : ServerRegion.HoYoverse),
            }
        };
    }



    private JsResult? GetDynamicSecrectV2(JsParam param)
    {
        string ApiSalt2;
        if (CurrentGameBiz.IsChinaServer())
        {
            ApiSalt2 = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
        }
        else
        {
            ApiSalt2 = "h4c1d6ywfq5bsbnbhm1bzq7bxzzv6srt";
        }

        int t = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string r = Random.Shared.Next(100000, 200000).ToString();
        var d = JsonSerializer.Deserialize<Dictionary<string, object>>(param.Payload?["query"]);
        string? b = param.Payload?["body"]?.ToString();
        string? q = null;
        if (d?.Any() ?? false)
        {
            q = string.Join('&', d.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"));
        }
        q = q?.Replace("True", "true").Replace("False", "false");
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes($"salt={ApiSalt2}&t={t}&r={r}&b={b}&q={q}"));
        var check = Convert.ToHexString(bytes).ToLower();
        string result = $"{t},{r},{check}";

        return new()
        {
            Data = new()
            {
                ["DS"] = result,
            }
        };
    }


    #endregion




    #region WebView Message Object



    private class JsParam
    {
        /// <summary>
        /// 方法名称
        /// </summary>
        [JsonPropertyName("method")]
        public string Method { get; set; }

        /// <summary>
        /// 数据 可以为空
        /// </summary>
        [JsonPropertyName("payload")]
        public JsonNode? Payload { get; set; }

        /// <summary>
        /// 回调的名称，调用 JavaScript:mhyWebBridge 时作为首个参数传入
        /// </summary>
        [JsonPropertyName("callback")]
        public string? Callback { get; set; }
    }



    private class JsResult
    {
        /// <summary>
        /// 代码
        /// </summary>
        [JsonPropertyName("retcode")]
        public int Code { get; set; }

        /// <summary>
        /// 消息
        /// </summary>
        [JsonPropertyName("message")]
        public string Message { get; set; } = string.Empty;

        /// <summary>
        /// 数据
        /// </summary>
        [JsonPropertyName("data")]
        public Dictionary<string, object> Data { get; set; } = default!;


        public override string ToString()
        {
            return JsonSerializer.Serialize(this);
        }

    }


    #endregion




    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= RootGrid_Loaded;
        _ = LoadPageAsync();
    }




    private void BBSWebBridgeWindow_Closed(object sender, WindowEventArgs args)
    {
        try
        {
            this.Closed -= BBSWebBridgeWindow_Closed;
            Button_SaveScreenshot.Click -= Button_SaveScreenshot_Click;
            Button_CopyScreenshot.Click -= Button_CopyScreenshot_Click;
            Button_CloseScreenshot.Click -= Button_CloseScreenshot_Click;

            if (webview2.CoreWebView2 is { } coreWebView2)
            {
                coreWebView2.NavigationStarting -= Corewebview2_NavigationStarting;
                coreWebView2.DOMContentLoaded -= Corewebview2_DOMContentLoaded;
                coreWebView2.WebMessageReceived -= CoreWebView2_WebMessageReceived;
                coreWebView2.DocumentTitleChanged -= CoreWebView2_DocumentTitleChanged;
                webview2.Close();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Close window");
        }
    }




}
