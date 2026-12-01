using System;
using System.Threading;
using Vanara.PInvoke;

namespace Starward.Features.Widget;

/// <summary>
/// COM server activated by the Windows widgets host with
/// <c>-WidgetComServer</c>. It starts on the WinUI UI thread without a main
/// window and exits after a period without host requests.
/// </summary>
internal static class WidgetComServer
{

    // Must match com:Class Id and CreateInstance ClassId in appxmanifest.xml.
    public static readonly Guid Clsid = Guid.Parse("B6F3D1E2-8A4C-4F7B-9D2E-5C1A7E9B3D60");

    /// <summary>
    /// How long the provider process may stay idle before it exits.
    /// </summary>
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(3);

    private static readonly Lock _idleLock = new();

    private static WidgetProviderFactory<WidgetProvider>? _factory;

    private static uint _cookie;

    private static Timer? _idleTimer;

    /// <summary>
    /// Last host request, used to re-arm the timer when it fires at the same
    /// time a request arrives.
    /// </summary>
    private static long _lastRequestTimestamp;

    private static bool _started;



    /// <summary>
    /// Registers the COM class object and returns. The WinUI message loop keeps
    /// the process alive and dispatches the host's calls to this STA thread.
    /// </summary>
    public static bool Start()
    {
        lock (_idleLock)
        {
            if (_started)
            {
                return _cookie != 0;
            }
            _started = true;
            _lastRequestTimestamp = Environment.TickCount64;
        }

        try
        {
            // Build the service provider once so Serilog is configured before
            // the provider writes its first diagnostic message.
            AppConfig.GetLogger<WidgetProvider>();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Widget provider service initialization failed");
        }
        Serilog.Log.Information("Widget provider process starting, pid={Pid}", Environment.ProcessId);
        try
        {
            var factory = new WidgetProviderFactory<WidgetProvider>();
            HRESULT hr = Ole32.CoRegisterClassObject(in Clsid, factory, Ole32.CLSCTX.CLSCTX_LOCAL_SERVER, Ole32.REGCLS.REGCLS_MULTIPLEUSE, out uint cookie);
            Serilog.Log.Information("CoRegisterClassObject hr=0x{Hr:X8} cookie={Cookie}", hr.Code, cookie);
            hr.ThrowIfFailed();
            lock (_idleLock)
            {
                _factory = factory;
                _cookie = cookie;
                _idleTimer = new Timer(OnIdleTimeout, null, IdleTimeout, Timeout.InfiniteTimeSpan);
            }
            return true;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Widget COM server failed");
            return false;
        }
    }



    /// <summary>
    /// Resets the idle timeout. Called on every activation and provider callback.
    /// </summary>
    public static void ResetTimer()
    {
        lock (_idleLock)
        {
            _lastRequestTimestamp = Environment.TickCount64;
            _idleTimer?.Change(IdleTimeout, Timeout.InfiniteTimeSpan);
        }
    }



    private static void OnIdleTimeout(object? state)
    {
        lock (_idleLock)
        {
            long idleMilliseconds = Environment.TickCount64 - _lastRequestTimestamp;
            long timeoutMilliseconds = (long)IdleTimeout.TotalMilliseconds;
            if (idleMilliseconds < timeoutMilliseconds)
            {
                _idleTimer?.Change(TimeSpan.FromMilliseconds(timeoutMilliseconds - idleMilliseconds), Timeout.InfiniteTimeSpan);
                return;
            }
            _idleTimer?.Dispose();
            _idleTimer = null;
        }
        Serilog.Log.Information("No widget request for {Minutes} minutes, exiting", IdleTimeout.TotalMinutes);
        // Process termination unregisters the COM class object. CoRevokeClassObject
        // cannot be called from this pool thread because it was registered on the
        // UI apartment.
        Serilog.Log.CloseAndFlush();
        Environment.Exit(0);
    }

}
