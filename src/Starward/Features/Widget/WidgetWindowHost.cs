using Microsoft.UI.Xaml;
using Starward.Core.GameRecord;
using Starward.Features.GameRecord;
using System;

namespace Starward.Features.Widget;

/// <summary>
/// Holds the windows opened from a widget. The widget provider has no main
/// window, so these windows are created in the provider process; the process
/// exits after a period without host requests.
/// </summary>
internal static class WidgetWindowHost
{

    private static readonly WindowSlot<BBSWebBridgeWindow> _battleWindow = new();

    private static readonly WindowSlot<WidgetBackgroundSelectionWindow> _backgroundWindow = new();



    public static void ShowBattleRecord(GameRecordRole role)
    {
        try
        {
            string? webUrl = GameRecordPage.GetBattleChronicleWebUrl(role);
            if (string.IsNullOrWhiteSpace(webUrl))
            {
                Serilog.Log.Warning("No battle chronicle url for {Biz}/{Uid}", role.GameBiz, role.Uid);
                return;
            }

            BBSWebBridgeWindow window = _battleWindow.GetOrCreate(() => new BBSWebBridgeWindow
            {
                WebUrl = webUrl,
                CurrentRole = role,
            }, existing =>
            {
                existing.WebUrl = webUrl;
                if (existing.CurrentRole != role)
                {
                    existing.CurrentRole = role;
                }
            });
            window.Activate();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Open widget battle record window failed");
        }
    }



    public static void ShowBackgroundSettings(WidgetState state, GameRecordRole role)
    {
        try
        {
            WidgetBackgroundSelectionWindow window = _backgroundWindow.GetOrCreate(static () => new WidgetBackgroundSelectionWindow());
            window.SetWidget(state, role);
            window.Activate();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Open widget background settings window failed");
        }
    }



    public static void CloseBackgroundSettings(string widgetId)
    {
        WidgetBackgroundSelectionWindow? window = _backgroundWindow.Current;
        if (window is not null && string.Equals(window.WidgetId, widgetId, StringComparison.Ordinal))
        {
            window.Close();
        }
    }



    /// <summary>
    /// One reusable window of a given type. The window is reused while it is
    /// open and replaced after it is closed. All members must be called on the
    /// UI thread; a lock would not make WinUI windows safe to use from another
    /// thread.
    /// </summary>
    private sealed class WindowSlot<T> where T : Window
    {

        private T? _window;



        public T? Current => _window;



        public T GetOrCreate(Func<T> create, Action<T>? update = null)
        {
            if (_window?.AppWindow is null)
            {
                T created = create();
                created.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_window, created))
                    {
                        _window = null;
                    }
                };
                _window = created;
            }
            T result = _window!;
            update?.Invoke(result);
            return result;
        }

    }

}
