using Microsoft.Windows.Widgets.Providers;
using System;
using System.Runtime.InteropServices;
using WinRT;

namespace Starward.Features.Widget;

internal static class Guids
{
    public const string IClassFactory = "00000001-0000-0000-C000-000000000046";
}


[ComImport]
[ComVisible(false)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid(Guids.IClassFactory)]
internal interface IClassFactory
{
    [PreserveSig]
    int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject);

    [PreserveSig]
    int LockServer(bool fLock);
}


[ComVisible(true)]
internal sealed class WidgetProviderFactory<T> : IClassFactory
    where T : IWidgetProvider, new()
{

    private const int CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);



    public int CreateInstance(IntPtr pUnkOuter, ref Guid riid, out IntPtr ppvObject)
    {
        WidgetComServer.ResetTimer();
        ppvObject = IntPtr.Zero;
        if (pUnkOuter != IntPtr.Zero)
        {
            return CLASS_E_NOAGGREGATION;
        }

        IntPtr provider = IntPtr.Zero;
        try
        {
            provider = MarshalInspectable<IWidgetProvider>.FromManaged(new T());
            return Marshal.QueryInterface(provider, in riid, out ppvObject);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "WidgetProviderFactory.CreateInstance failed");
            return Marshal.GetHRForException(ex);
        }
        finally
        {
            if (provider != IntPtr.Zero)
            {
                Marshal.Release(provider);
            }
        }
    }



    public int LockServer(bool fLock)
    {
        WidgetComServer.ResetTimer();
        return 0;
    }

}
