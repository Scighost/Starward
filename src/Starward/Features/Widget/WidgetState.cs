using Starward.Core.GameRecord;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;

namespace Starward.Features.Widget;

internal sealed class WidgetState
{

    private int _version;

    public WidgetState(string id, string definitionId)
    {
        Id = id;
        DefinitionId = definitionId;
    }


    public string Id { get; }

    public string DefinitionId { get; }

    /// <summary>
    /// Game key (<c>genshin</c>, <c>starrail</c> or <c>zzz</c>). Empty until the
    /// user picks a game on the setup card.
    /// </summary>
    public string GameKey { get; private set; } = "";

    public string? RoleBiz { get; private set; }

    public long RoleUid { get; private set; }

    /// <summary>
    /// Background image ids chosen for this widget. Empty means the first
    /// catalog image with a usable URL is used.
    /// </summary>
    public List<string> BackgroundIds { get; private set; } = [];

    /// <summary>
    /// Background shown by the last rendered card. It is not persisted and is
    /// only used to avoid showing the same image twice in a row.
    /// </summary>
    public string? LastBackgroundId { get; set; }

    /// <summary>
    /// State persisted by the widget host, for example
    /// <c>{"gamebiz":"hk4e_cn","uid":123456789,"backgrounds":["..."]}</c>.
    /// It stays <c>{}</c> until the user selects an account.
    /// </summary>
    public string CustomState { get; private set; } = "{}";

    public WidgetPayload? LastPayload { get; set; }

    /// <summary>
    /// <see cref="Environment.TickCount64"/> when a normal card was last
    /// pushed to the widget host. Null until this process shows a card.
    /// </summary>
    public long? LastCardUpdateTimestamp { get; set; }


    public int NextVersion() => Interlocked.Increment(ref _version);


    public bool IsCurrentVersion(int version) => Volatile.Read(ref _version) == version;


    public bool HasRole => !string.IsNullOrWhiteSpace(GameKey) && !string.IsNullOrWhiteSpace(RoleBiz) && RoleUid > 0;


    public void SetGame(string gameKey)
    {
        GameKey = gameKey;
        ResetRole();
        WriteCustomState();
        NextVersion();
    }


    public void SetRole(GameRecordRole role)
    {
        string? gameKey = GameWidgetDefinition.FindByBiz(role.GameBiz)?.Key;
        GameKey = gameKey ?? GameKey;
        RoleBiz = role.GameBiz;
        RoleUid = role.Uid;
        BackgroundIds = [];
        WriteCustomState();
        NextVersion();
    }


    public void SetBackgroundIds(IEnumerable<string> ids)
    {
        BackgroundIds = ids.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToList();
        WriteCustomState();
        NextVersion();
    }


    public void ClearSelection()
    {
        GameKey = "";
        ResetRole();
        WriteCustomState();
        NextVersion();
    }


    public void RestoreCustomState(string? customState)
    {
        if (string.IsNullOrWhiteSpace(customState))
        {
            return;
        }
        try
        {
            if (JsonNode.Parse(customState) is not JsonObject obj)
            {
                return;
            }

            string? roleBiz = obj["gamebiz"] is JsonValue bizValue && bizValue.TryGetValue(out string? biz) ? biz : null;
            long roleUid = obj["uid"] is JsonValue uidValue && uidValue.TryGetValue(out long uid) ? uid : 0;
            List<string> backgroundIds = [];
            if (obj["backgrounds"] is JsonArray backgrounds)
            {
                foreach (JsonNode? item in backgrounds)
                {
                    if (item is JsonValue value && value.TryGetValue(out string? backgroundId) && !string.IsNullOrWhiteSpace(backgroundId))
                    {
                        backgroundIds.Add(backgroundId);
                    }
                }
            }

            GameWidgetDefinition? game = GameWidgetDefinition.FindByBiz(roleBiz);
            bool valid = game is not null && !string.IsNullOrWhiteSpace(roleBiz) && roleUid > 0 && game.Bizs.Any(x => string.Equals(x.Value, roleBiz, StringComparison.OrdinalIgnoreCase));

            GameKey = valid ? game!.Key : "";
            RoleBiz = valid ? roleBiz : null;
            RoleUid = valid ? roleUid : 0;
            BackgroundIds = valid ? backgroundIds.Distinct(StringComparer.Ordinal).ToList() : [];
            WriteCustomState();
        }
        catch
        {
            // Ignore malformed custom state. The setup card asks for a game and
            // account again instead of silently picking one.
            GameKey = "";
            ResetRole();
            WriteCustomState();
        }
    }


    private void ResetRole()
    {
        RoleBiz = null;
        RoleUid = 0;
        BackgroundIds = [];
    }


    private void WriteCustomState()
    {
        var state = new JsonObject();
        if (HasRole)
        {
            state["gamebiz"] = RoleBiz;
            state["uid"] = RoleUid;
            if (BackgroundIds.Count > 0)
            {
                state["backgrounds"] = new JsonArray(BackgroundIds.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            }
        }
        CustomState = state.ToJsonString();
    }

}
