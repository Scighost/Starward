using Starward.Core;
using System;

namespace Starward.Features.Widget;

/// <summary>
/// Builds short descriptions for the COM server's error logs. Exceptions
/// raised while initializing the widget provider can contain request data,
/// so the logs never write exception messages or stack traces.
/// </summary>
internal static class WidgetLog
{

    public static string Describe(Exception ex)
    {
        if (ex is miHoYoApiException apiException)
        {
            return $"{nameof(miHoYoApiException)} ({apiException.ReturnCode})";
        }
        return $"{ex.GetType().Name} (0x{ex.HResult:X8})";
    }

}
