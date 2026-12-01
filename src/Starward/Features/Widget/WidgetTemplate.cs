using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Starward.Features.Widget;

internal static class WidgetTemplate
{

    private enum TemplateKind
    {
        Card,
        Setup,
        Empty,
        Image,
    }



    private static readonly ConcurrentDictionary<(string Culture, TemplateKind Kind), string> _templates = new();



    public static string GetCardTemplate()
    {
        return _templates.GetOrAdd((CultureInfo.CurrentUICulture.Name, TemplateKind.Card), static _ => ResolveCardTemplate());
    }


    public static string GetSetupTemplate()
    {
        return _templates.GetOrAdd((CultureInfo.CurrentUICulture.Name, TemplateKind.Setup), static _ => ResolveSetupTemplate(WidgetTemplateJson.Setup));
    }


    public static string GetEmptyTemplate()
    {
        return _templates.GetOrAdd((CultureInfo.CurrentUICulture.Name, TemplateKind.Empty), static _ => ResolveHeader(WidgetTemplateJson.Empty));
    }


    public static string GetImageTemplate()
    {
        return _templates.GetOrAdd((CultureInfo.CurrentUICulture.Name, TemplateKind.Image), static _ => ResolveHeader(WidgetTemplateJson.Image));
    }


    /// <summary>
    /// Drops all cached templates so the next request resolves them for the
    /// current UI language.
    /// </summary>
    public static void InvalidateCache()
    {
        _templates.Clear();
    }


    public static string BuildMessageData(string title, string message)
    {
        return new JsonObject
        {
            ["title"] = title ?? "",
            ["message"] = message ?? "",
        }.ToJsonString();
    }


    public static string BuildImageData(string cardImageUrl)
    {
        return new JsonObject
        {
            ["cardImage"] = cardImageUrl ?? "",
        }.ToJsonString();
    }


    private static string ResolveCardTemplate()
    {
        string template = ResolveHeader(WidgetTemplateJson.Card);
        template = ReplaceToken(template, "{{refillPrefix}}", Lang.Widget_FullAt);
        template = ReplaceToken(template, "{{updatedPrefix}}", Lang.Widget_Updated);
        template = ReplaceToken(template, "{{fullyRecovered}}", Lang.Widget_FullyRecovered);
        return template;
    }


    private static string ResolveSetupTemplate(string template)
    {
        template = ReplaceToken(template, "{{setupHeader}}", Lang.Widget_StarwardDailyNote);
        template = ReplaceToken(template, "{{chooseGame}}", Lang.Widget_ChooseAGame);
        template = ReplaceToken(template, "{{chooseGameHint}}", Lang.Widget_ChooseAGameThenChooseOneOfItsAccounts);
        template = ReplaceToken(template, "{{chooseAccount}}", Lang.Widget_ChooseAnAccount);
        template = ReplaceToken(template, "{{next}}", Lang.Widget_Next);
        template = ReplaceToken(template, "{{confirm}}", Lang.Common_Confirm);
        template = ReplaceToken(template, "{{chooseGameFirst}}", Lang.Widget_ChooseAGameAboveFirst);
        template = ReplaceToken(template, "{{currentGamePrefix}}", Lang.Widget_CurrentGame);
        template = ReplaceToken(template, "{{noAccounts}}", Lang.Widget_ThisGameHasNoAvailableAccounts);
        template = ReplaceToken(template, "{{resetGame}}", Lang.Widget_ChooseAnotherGame);
        template = ReplaceToken(template, "{{gameGenshin}}", Lang.Widget_Genshin);
        template = ReplaceToken(template, "{{gameStarRail}}", Lang.Widget_StarRail);
        template = ReplaceToken(template, "{{gameZzz}}", Lang.Widget_ZZZ);
        return template;
    }


    private static string ResolveHeader(string template)
    {
        return ReplaceToken(template, "{{header}}", Lang.Widget_StarwardDailyNote);
    }


    private static string ReplaceToken(string template, string token, string value)
    {
        return template.Replace(token, EscapeForJsonString(value), StringComparison.Ordinal);
    }


    /// <summary>
    /// The tokens sit inside JSON string literals, so quotes and backslashes must be escaped.
    /// </summary>
    private static string EscapeForJsonString(string value)
    {
        return JsonValue.Create(value)?.ToJsonString()[1..^1] ?? "";
    }

}
