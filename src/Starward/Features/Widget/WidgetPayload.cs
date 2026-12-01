namespace Starward.Features.Widget;

internal sealed record WidgetPayload(string Template, string Data, bool IsPlaceholderContent, string? BackgroundId = null)
{

    /// <summary>
    /// True when the payload shows an informational or error message instead
    /// of the widget's card data.
    /// </summary>
    public bool IsMessage { get; init; }


    /// <summary>
    /// True when the payload contains live card data and the widget can keep
    /// it on screen without rebuilding it.
    /// </summary>
    public bool IsCard => !IsPlaceholderContent && !IsMessage;

}
