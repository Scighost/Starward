using Microsoft.UI.Dispatching;
using Microsoft.Windows.Widgets.Providers;
using Starward.Core.GameRecord;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Widget;

public sealed class WidgetProvider : IWidgetProvider
{

    private static readonly Lock _lock = new();

    private static readonly Dictionary<string, WidgetState> _widgets = new(StringComparer.Ordinal);

    /// <summary>
    /// How long a card pushed by this process is considered up to date.
    /// </summary>
    private static readonly TimeSpan CardUpdateInterval = TimeSpan.FromMinutes(1);

    private static readonly string[] _actionDataKeys = ["uid", "game", "account", "value", "id", "data", "Data"];



    private static WidgetDataService? _dataService;

    private static DispatcherQueue? _dispatcherQueue;



    public WidgetProvider()
    {
        try
        {
            _dataService ??= AppConfig.GetService<WidgetDataService>();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Widget data service initialization failed");
        }
        _dispatcherQueue ??= DispatcherQueue.GetForCurrentThread();
        RestoreWidgets();
    }



    public void CreateWidget(WidgetContext widgetContext)
    {
        WidgetComServer.ResetTimer();
        if (widgetContext is null || string.IsNullOrEmpty(widgetContext.Id))
        {
            Serilog.Log.Warning("CreateWidget called without a context");
            return;
        }
        if (!IsSupportedDefinition(widgetContext.DefinitionId))
        {
            Serilog.Log.Warning("CreateWidget ignored: unsupported definition '{Definition}'", widgetContext.DefinitionId);
            return;
        }
        Serilog.Log.Information("CreateWidget id={Id} definition={Definition} size={Size}", widgetContext.Id, widgetContext.DefinitionId, widgetContext.Size);
        EnsureLanguage();

        // A new widget starts unconfigured: the setup card asks for a game and
        // then for one of its accounts. Nothing is chosen automatically.
        var state = new WidgetState(widgetContext.Id, widgetContext.DefinitionId ?? "");
        lock (_lock)
        {
            _widgets[state.Id] = state;
        }
        PushSetup(state);
    }



    public void DeleteWidget(string widgetId, string customState)
    {
        WidgetComServer.ResetTimer();
        Serilog.Log.Information("DeleteWidget id={Id}", widgetId);
        lock (_lock)
        {
            _widgets.Remove(widgetId);
        }
        // Window objects are created on the provider's UI thread; close the
        // settings window there as well.
        RunOnUiThread(() => WidgetWindowHost.CloseBackgroundSettings(widgetId));
    }



    public void Activate(WidgetContext widgetContext)
    {
        WidgetComServer.ResetTimer();
        if (widgetContext is null || string.IsNullOrEmpty(widgetContext.Id))
        {
            return;
        }
        if (!IsSupportedDefinition(widgetContext.DefinitionId))
        {
            Serilog.Log.Warning("Activate ignored: unsupported definition '{Definition}'", widgetContext.DefinitionId);
            return;
        }
        Serilog.Log.Information("Activate id={Id} definition={Definition} size={Size}", widgetContext.Id, widgetContext.DefinitionId, widgetContext.Size);
        bool languageChanged = EnsureLanguage();

        WidgetState state;
        lock (_lock)
        {
            if (!_widgets.TryGetValue(widgetContext.Id, out WidgetState? found))
            {
                found = new WidgetState(widgetContext.Id, widgetContext.DefinitionId ?? "");
                _widgets[found.Id] = found;
            }
            state = found;
        }

        if (TryRestoreState(state, languageChanged))
        {
            return;
        }

        WidgetPayload payload = state.LastPayload!;
        if (payload.IsPlaceholderContent)
        {
            PushLoading(state);
            _ = RefreshAsync(state, forceUpdate: false);
            return;
        }
        Push(state, payload);
        if (payload.IsCard && IsCardUpdateFresh(state))
        {
            Serilog.Log.Information("Activate id={Id}: card was updated less than {Seconds}s ago, skip refresh", state.Id, CardUpdateInterval.TotalSeconds);
            return;
        }
        // Refresh without clearing the card so the previous content stays
        // visible until the new payload arrives.
        _ = RefreshAsync(state, forceUpdate: false);
    }



    public void Deactivate(string widgetId)
    {
        WidgetComServer.ResetTimer();
        Serilog.Log.Information("Deactivate id={Id}", widgetId);
    }



    public void OnActionInvoked(WidgetActionInvokedArgs actionInvokedArgs)
    {
        WidgetComServer.ResetTimer();
        if (actionInvokedArgs is null)
        {
            return;
        }
        WidgetContext context = actionInvokedArgs.WidgetContext;
        if (context is null || string.IsNullOrEmpty(context.Id))
        {
            return;
        }
        if (!IsSupportedDefinition(context.DefinitionId))
        {
            Serilog.Log.Warning("OnActionInvoked ignored: unsupported definition '{Definition}'", context.DefinitionId);
            return;
        }
        string verb = actionInvokedArgs.Verb ?? "";
        string rawData = actionInvokedArgs.Data ?? "";
        string data = NormalizeActionData(rawData);
        Serilog.Log.Information("OnActionInvoked id={Id} verb={Verb} data={Data} normalized={Normalized}", context.Id, verb, rawData, data);
        EnsureLanguage();

        WidgetState? state;
        lock (_lock)
        {
            _widgets.TryGetValue(context.Id, out state);
        }
        if (state is null)
        {
            Serilog.Log.Warning("OnActionInvoked ignored: unknown widget {Id}", context.Id);
            return;
        }

        if (string.Equals(verb, WidgetActionVerbs.SelectGame, StringComparison.Ordinal))
        {
            string gameKey = ReadActionInput(rawData, "game");
            if (string.IsNullOrWhiteSpace(gameKey))
            {
                gameKey = data;
            }
            if (!GameWidgetDefinition.TryGet(gameKey, out GameWidgetDefinition definition))
            {
                Serilog.Log.Warning("selectGame ignored: unknown game '{Game}'", gameKey);
                PushSetup(state);
                return;
            }
            lock (_lock)
            {
                state.SetGame(definition.Key);
            }
            PushSetup(state);
        }
        else if (string.Equals(verb, WidgetActionVerbs.SelectAccount, StringComparison.Ordinal))
        {
            string account = ReadActionInput(rawData, "account");
            SelectAccount(state, string.IsNullOrWhiteSpace(account) ? data : account);
        }
        else if (string.Equals(verb, WidgetActionVerbs.ResetGame, StringComparison.Ordinal))
        {
            lock (_lock)
            {
                state.ClearSelection();
            }
            PushSetup(state);
        }
        else if (string.Equals(verb, WidgetActionVerbs.Refresh, StringComparison.Ordinal))
        {
            if (state.HasRole)
            {
                _ = RefreshAsync(state, forceUpdate: true);
            }
            else
            {
                PushSetup(state);
            }
        }
        else if (string.Equals(verb, WidgetActionVerbs.Open, StringComparison.Ordinal))
        {
            try
            {
                Process.Start(new ProcessStartInfo(AppConfig.StarwardExecutePath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "Open Starward from widget failed");
            }
        }
        else if (string.Equals(verb, WidgetActionVerbs.OpenGameRecord, StringComparison.Ordinal))
        {
            OpenGameRecord(state);
        }
        else if (string.Equals(verb, WidgetActionVerbs.OpenBackgroundSettings, StringComparison.Ordinal))
        {
            OpenBackgroundSettings(state);
        }
    }



    private static void OpenGameRecord(WidgetState state)
    {
        if (!TryGetRole(state, out GameRecordRole? role) || role is null)
        {
            return;
        }
        GameRecordRole target = role;
        RunOnUiThread(() => WidgetWindowHost.ShowBattleRecord(target));
    }



    private static void OpenBackgroundSettings(WidgetState state)
    {
        if (!TryGetRole(state, out GameRecordRole? role) || role is null)
        {
            return;
        }
        GameRecordRole target = role;
        RunOnUiThread(() => WidgetWindowHost.ShowBackgroundSettings(state, target));
    }



    private static bool TryGetRole(WidgetState state, out GameRecordRole? role)
    {
        role = null;
        if (!state.HasRole)
        {
            PushSetup(state);
            return false;
        }
        if (!GameWidgetDefinition.TryGet(state.GameKey, out GameWidgetDefinition definition))
        {
            PushSetup(state);
            return false;
        }
        role = ResolveRole(definition, state.RoleBiz, state.RoleUid);
        if (role is null)
        {
            Serilog.Log.Warning("Widget {Id} account {Biz}/{Uid} no longer exists", state.Id, state.RoleBiz, state.RoleUid);
            return false;
        }
        return true;
    }



    /// <summary>
    /// True when a normal card was pushed to the host recently enough that
    /// activating the widget does not need to rebuild it.
    /// </summary>
    private static bool IsCardUpdateFresh(WidgetState state)
    {
        return state.LastCardUpdateTimestamp is long timestamp && Environment.TickCount64 - timestamp < (long)CardUpdateInterval.TotalMilliseconds;
    }



    private static void RunOnUiThread(Action action)
    {
        DispatcherQueue? dispatcher = _dispatcherQueue;
        if (dispatcher is null || dispatcher.HasThreadAccess)
        {
            action();
        }
        else
        {
            dispatcher.TryEnqueue(() => action());
        }
    }



    public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs)
    {
        WidgetComServer.ResetTimer();
        if (contextChangedArgs is null)
        {
            return;
        }
        WidgetContext context = contextChangedArgs.WidgetContext;
        if (context is null || string.IsNullOrEmpty(context.Id))
        {
            return;
        }
        if (!IsSupportedDefinition(context.DefinitionId))
        {
            return;
        }
        Serilog.Log.Information("OnWidgetContextChanged id={Id} definition={Definition} size={Size}", context.Id, context.DefinitionId, context.Size);
        bool languageChanged = EnsureLanguage();

        WidgetState? state;
        lock (_lock)
        {
            _widgets.TryGetValue(context.Id, out state);
        }
        if (state is null)
        {
            return;
        }
        if (TryRestoreState(state, languageChanged))
        {
            return;
        }
        if (state.LastPayload!.IsPlaceholderContent)
        {
            PushLoading(state);
        }
        else
        {
            Push(state, state.LastPayload);
        }
    }



    /// <summary>
    /// Handles the initial view shared by activation and context changes:
    /// setup when no account is selected, loading when the language changed or
    /// no payload is cached. Returns false when the caller should show the last
    /// payload.
    /// </summary>
    private static bool TryRestoreState(WidgetState state, bool languageChanged)
    {
        if (!state.HasRole)
        {
            PushSetup(state);
            return true;
        }
        if (languageChanged)
        {
            PushLoading(state);
            _ = RefreshAsync(state, forceUpdate: false);
            return true;
        }
        if (state.LastPayload is null)
        {
            // Keep the card from the previous provider process visible.
            _ = RefreshAsync(state, forceUpdate: false);
            return true;
        }
        return false;
    }



    private static void SelectAccount(WidgetState state, string data)
    {
        if (!long.TryParse(data, NumberStyles.Integer, CultureInfo.InvariantCulture, out long uid) || uid <= 0)
        {
            Serilog.Log.Warning("selectAccount ignored: '{Data}' is not a uid", data);
            return;
        }
        if (_dataService is null)
        {
            Push(state, WidgetDataService.BuildMessage(LocalizedDisplayName, Lang.Widget_StarwardDataServiceIsNotAvailable));
            return;
        }

        string gameKey;
        lock (_lock)
        {
            gameKey = state.GameKey;
        }
        if (!GameWidgetDefinition.TryGet(gameKey, out GameWidgetDefinition definition))
        {
            Serilog.Log.Warning("selectAccount ignored: no game selected");
            return;
        }

        GameRecordRole? role;
        try
        {
            role = _dataService.GetRoles(definition).FirstOrDefault(x => x.Uid == uid);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Find widget account failed for {Game} uid={Uid}", gameKey, uid);
            return;
        }
        if (role is null)
        {
            Serilog.Log.Warning("selectAccount ignored: uid={Uid} not found for {Game}", uid, gameKey);
            PushSetup(state);
            return;
        }

        lock (_lock)
        {
            if (!string.Equals(state.GameKey, gameKey, StringComparison.Ordinal))
            {
                return;
            }
            state.SetRole(role);
        }
        PushLoading(state);
        _ = RefreshAsync(state, forceUpdate: true);
    }



    private static void RestoreWidgets()
    {
        try
        {
            var infos = WidgetManager.GetDefault().GetWidgetInfos();
            Serilog.Log.Information("GetWidgetInfos returned {Count} widget(s)", infos?.Length ?? 0);
            if (infos is null)
            {
                return;
            }
            foreach (var info in infos)
            {
                if (info?.WidgetContext is null || string.IsNullOrEmpty(info.WidgetContext.Id))
                {
                    continue;
                }
                if (!IsSupportedDefinition(info.WidgetContext.DefinitionId))
                {
                    Serilog.Log.Information("Skipped restored widget {Id} with unsupported definition '{Definition}'", info.WidgetContext.Id, info.WidgetContext.DefinitionId);
                    continue;
                }
                lock (_lock)
                {
                    if (_widgets.ContainsKey(info.WidgetContext.Id))
                    {
                        continue;
                    }
                    var state = new WidgetState(info.WidgetContext.Id, info.WidgetContext.DefinitionId ?? "");
                    state.RestoreCustomState(info.CustomState);
                    _widgets[state.Id] = state;
                    Serilog.Log.Information("Restored widget id={Id} definition={Definition} game={Game} biz={Biz} uid={Uid}", state.Id, state.DefinitionId, state.GameKey, state.RoleBiz, state.RoleUid);
                }
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "GetWidgetInfos failed");
        }
    }



    private static GameRecordRole? ResolveRole(GameWidgetDefinition definition, string? biz, long uid)
    {
        return _dataService?.FindRole(definition, biz, uid);
    }



    private static async Task RefreshAsync(WidgetState state, bool forceUpdate)
    {
        if (!GameWidgetDefinition.TryGet(state.GameKey, out GameWidgetDefinition definition))
        {
            PushSetup(state);
            return;
        }
        if (!state.HasRole)
        {
            PushSetup(state);
            return;
        }
        if (_dataService is null)
        {
            Push(state, WidgetDataService.BuildMessage(definition.Title, Lang.Widget_StarwardDataServiceIsNotAvailable));
            return;
        }

        string? roleBiz;
        long roleUid;
        string[] backgroundIds;
        string? lastBackgroundId;
        int version;
        lock (_lock)
        {
            roleBiz = state.RoleBiz;
            roleUid = state.RoleUid;
            backgroundIds = state.BackgroundIds.ToArray();
            lastBackgroundId = state.LastBackgroundId;
            // Take the version inside the same critical section as the
            // snapshot so a selection made right after it invalidates this
            // refresh instead of being overwritten by stale data.
            version = state.NextVersion();
        }
        try
        {
            GameRecordRole? role = ResolveRole(definition, roleBiz, roleUid);
            if (role is null)
            {
                if (state.IsCurrentVersion(version))
                {
                    Serilog.Log.Warning("Widget account {Biz}/{Uid} no longer exists for {Game}", roleBiz, roleUid, definition.Key);
                    PushSetup(state);
                }
                return;
            }

            WidgetPayload payload = await _dataService.BuildAsync(definition, role, forceUpdate, backgroundIds, lastBackgroundId, CancellationToken.None);
            if (!state.IsCurrentVersion(version) || !state.HasRole || state.RoleUid != roleUid)
            {
                return;
            }
            state.LastBackgroundId = payload.BackgroundId;
            Push(state, payload, isNewCard: true);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Refresh widget {Id} failed", state.Id);
            if (state.IsCurrentVersion(version))
            {
                Push(state, WidgetDataService.BuildMessage(definition.Title, Lang.Widget_DailyNoteUnavailable));
            }
        }
    }



    internal static void UpdateBackgrounds(WidgetState state, IEnumerable<string> ids)
    {
        lock (_lock)
        {
            if (!_widgets.ContainsKey(state.Id))
            {
                return;
            }
            state.SetBackgroundIds(ids);
        }
        WidgetComServer.ResetTimer();
        if (state.LastPayload is not null)
        {
            // Persist the new CustomState even if the following refresh fails.
            Push(state, state.LastPayload);
        }
        _ = RefreshAsync(state, forceUpdate: false);
    }



    private static void PushSetup(WidgetState state)
    {
        if (_dataService is null)
        {
            Push(state, WidgetDataService.BuildMessage(LocalizedDisplayName, Lang.Widget_StarwardDataServiceIsNotAvailable, placeholder: true));
            return;
        }
        try
        {
            GameWidgetDefinition? game = null;
            var roles = new List<GameRecordRole>();
            if (GameWidgetDefinition.TryGet(state.GameKey, out GameWidgetDefinition definition))
            {
                game = definition;
                roles = _dataService.GetRoles(definition);
            }
            Push(state, _dataService.BuildSetup(game, roles));
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Build widget setup failed for {Id}", state.Id);
            Push(state, WidgetDataService.BuildMessage(LocalizedDisplayName, Lang.Widget_DailyNoteUnavailable, placeholder: true));
        }
    }



    private static void PushLoading(WidgetState state)
    {
        string title = LocalizedDisplayName;
        if (GameWidgetDefinition.TryGet(state.GameKey, out GameWidgetDefinition definition))
        {
            title = definition.Title;
            if (state.HasRole)
            {
                GameRecordRole? role = ResolveRole(definition, state.RoleBiz, state.RoleUid);
                if (role is not null)
                {
                    title = role.Nickname;
                }
            }
        }
        Push(state, WidgetDataService.BuildMessage(title, Lang.Widget_LoadingDailyNote, placeholder: true));
    }



    private static void Push(WidgetState state, WidgetPayload payload, bool isNewCard = false)
    {
        lock (_lock)
        {
            if (!_widgets.ContainsKey(state.Id))
            {
                return;
            }
        }
        try
        {
            var options = new WidgetUpdateRequestOptions(state.Id)
            {
                Template = payload.Template,
                Data = payload.Data,
                CustomState = state.CustomState,
                IsPlaceholderContent = payload.IsPlaceholderContent,
            };
            WidgetManager.GetDefault().UpdateWidget(options);
            state.LastPayload = payload;
            if (isNewCard && payload.IsCard)
            {
                state.LastCardUpdateTimestamp = Environment.TickCount64;
            }
            Serilog.Log.Information("UpdateWidget id={Id} definition={Definition} template={TemplateLength} data={DataLength}", state.Id, state.DefinitionId, payload.Template.Length, payload.Data.Length);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "UpdateWidget {Id} failed", state.Id);
        }
    }



    private static bool IsSupportedDefinition(string? definitionId)
    {
        return string.Equals(definitionId, WidgetDefinition.Id, StringComparison.Ordinal);
    }



    /// <summary>
    /// The widget provider runs in a separate, short-lived process. Follow
    /// language changes made in the main Starward process when a request
    /// arrives.
    /// </summary>
    private static bool EnsureLanguage()
    {
        string? configured = AppConfig.GetConfiguredLanguage();
        bool changed = !string.Equals(configured, AppConfig.Language, StringComparison.OrdinalIgnoreCase);
        if (changed)
        {
            WidgetTemplate.InvalidateCache();
            Serilog.Log.Information("Widget language changed to {Language}", configured ?? "system");
        }
        // Always apply the culture to the calling thread: pooled threads can
        // keep the culture they were created with.
        AppConfig.SetLanguage(configured);
        return changed;
    }



    private static string LocalizedDisplayName => Lang.Widget_StarwardDailyNote;



    private static string ReadActionInput(string? raw, string key)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }
        try
        {
            if (JsonNode.Parse(raw.Trim()) is JsonObject obj && TryReadScalar(obj[key], out string value))
            {
                return value;
            }
        }
        catch
        {
            // The host may pass the action's data as a plain, unquoted string.
        }
        return "";
    }



    private static string NormalizeActionData(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }
        string text = raw.Trim();
        try
        {
            JsonNode? node = JsonNode.Parse(text);
            if (node is null)
            {
                return "";
            }
            if (TryReadScalar(node, out string value))
            {
                return value;
            }
            if (node is JsonObject obj)
            {
                foreach (string key in _actionDataKeys)
                {
                    if (TryReadScalar(obj[key], out value))
                    {
                        return value;
                    }
                }
            }
        }
        catch
        {
            // The host may pass the action's data as a plain, unquoted string.
        }
        return text.Trim('"');
    }



    private static bool TryReadScalar(JsonNode? node, out string value)
    {
        if (node is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue(out string? text))
            {
                value = text.Trim();
                return true;
            }
            if (jsonValue.TryGetValue(out long number))
            {
                value = number.ToString(CultureInfo.InvariantCulture);
                return true;
            }
        }
        value = "";
        return false;
    }

}
