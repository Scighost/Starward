using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.GameLauncher;
using Starward.Features.PlayTime;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Web;
using Vanara.PInvoke;

namespace Starward.Features.UrlProtocol;

internal class UrlProtocolService
{



    public static void RegisterProtocol()
    {
        UnregisterProtocol();
        string exe;
        if (AppConfig.IsPortable)
        {
            exe = AppConfig.StarwardPortableLauncherExecutePath ?? Path.Join(Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd('\\', '/')), "Starward.exe");
        }
        else
        {
            exe = AppConfig.StarwardExecutePath;
        }
        string command = $"""
            "{exe}" "%1"
            """;
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\Starward", "", "URL:Starward Protocol");
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\Starward", "URL Protocol", "");
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\Starward\DefaultIcon", "", "Starward.exe,1");
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\Starward\Shell\Open\Command", "", command);
    }


    public static void RegisterHypLoginProtocol()
    {
        UnregisterHypLoginProtocol();
        string exe = AppConfig.StarwardExecutePath;
        string command = $"""
            "{exe}" "%1"
            """;
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\starward-hyp-login", "", "URL:Starward Protocol");
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\starward-hyp-login", "URL Protocol", "");
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\starward-hyp-login\DefaultIcon", "", "Starward.exe,1");
        Registry.SetValue(@"HKEY_CURRENT_USER\Software\Classes\starward-hyp-login\Shell\Open\Command", "", command);
    }



    public static void UnregisterHypLoginProtocol()
    {
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\starward-hyp-login", false);
    }


    public static void UnregisterProtocol()
    {
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Starward", false);
    }



    public static GameId? GetStartGameId(Uri uri)
    {
        if (uri.Scheme is "starward" && uri.Host is "startgame" && GameBiz.TryParse(uri.AbsolutePath.Trim('/'), out GameBiz biz))
        {
            return GameId.FromGameBiz(biz);
        }
        return null;
    }


    public static async Task<bool> HandleUrlProtocolAsync(string url)
    {
        var log = AppConfig.GetLogger<UrlProtocolService>();
        try
        {
            if (Uri.TryCreate(url, UriKind.RelativeOrAbsolute, out Uri? uri))
            {
                if (uri.Host is "startgame")
                {
                    var gameId = GetStartGameId(uri) ?? throw new ArgumentException($"Cannot parse the game_biz \"{uri.AbsolutePath.Trim('/')}\".");
                    return await HandleStartGameAsync(gameId, HttpUtility.ParseQueryString(uri.Query)["install_path"]);
                }
                if (uri.Host is "playtime")
                {
                    if (GameBiz.TryParse(uri.AbsolutePath.Trim('/'), out GameBiz biz) && GameId.FromGameBiz(biz) is GameId gameId)
                    {
                        var kvs = HttpUtility.ParseQueryString(uri.Query);
                        if (int.TryParse(kvs["pid"], out int pid))
                        {
                            await AppConfig.GetService<PlayTimeRecordService>().StartProcessToLogAsync(gameId, pid);
                        }
                        else
                        {
                            await AppConfig.GetService<PlayTimeRecordService>().StartProcessToLogAsync(gameId);
                        }
                    }
                    else
                    {
                        throw new ArgumentException($"Cannot parse the game_biz \"{uri.AbsolutePath.Trim('/')}\".");
                    }
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Handle url protocol");
            User32.MessageBox(HWND.NULL, ex.Message, "Starward");
            return true;
        }
        return false;
    }


    private static async Task<bool> HandleStartGameAsync(GameId gameId, string? installPath)
    {
        var launcher = AppConfig.GetService<GameLauncherService>();
        if (gameId.GameBiz.Game is GameBiz.hk4e && AppConfig.GetEnableCutsceneManage(gameId))
        {
            // Match StartGameAsync's fallback when the URL does not point to a game executable.
            if (installPath is not null && !await launcher.IsGameExeExistsAsync(gameId, installPath))
            {
                installPath = null;
            }
            bool needsUpdate;
            try
            {
                needsUpdate = await launcher.CheckGenshinHotUpdateAsync(gameId, installPath);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"{Lang.GameLauncherPage_HotUpdateCheckFailed}\n{ex.Message}", ex);
            }
            if (needsUpdate)
            {
                // The launcher page can only update its configured installation.
                if (installPath is not null)
                {
                    string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installPath));
                    string configured = Path.TrimEndingDirectorySeparator(GameLauncherService.GetGameInstallPath(gameId) ?? "");
                    if (!target.Equals(configured, StringComparison.OrdinalIgnoreCase))
                    {
                        User32.MessageBox(HWND.NULL, target, Lang.StartGameButton_HotUpdate);
                        return true;
                    }
                }
                // Continue application activation instead of starting the game.
                return false;
            }
        }
        await launcher.StartGameAsync(gameId, installPath);
        return true;
    }

}
