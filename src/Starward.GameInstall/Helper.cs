using Polly;
using Starward.Core.HoYoPlay;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vanara.PInvoke;

namespace Starward.GameInstall;

internal static class Helper
{

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNull([NotNull] this object? obj, GameId gameId, string typeName)
    {
        if (obj is null)
        {
            throw new InvalidDataException($"{typeName} of game {gameId.GameBiz} ({gameId.Id}) is null.");
        }
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ThrowIfNull<T>([NotNull] this T? obj, GameId gameId) where T : class
    {
        if (obj is null)
        {
            throw new InvalidDataException($"{typeof(T).Name} of game {gameId.GameBiz} ({gameId.Id}) is null.");
        }
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T EnsureNotNull<T>(this T? obj, GameId gameId) where T : class
    {
        if (obj is null)
        {
            throw new InvalidDataException($"{typeof(T).Name} of game {gameId.GameBiz} ({gameId.Id}) is null.");
        }
        return obj;
    }


    public static async Task ForEachAsync<T>(this ResiliencePipeline pipeline, IEnumerable<T> source, CancellationToken cancellation, Func<T, CancellationToken, ValueTask> body)
    {
        await Parallel.ForEachAsync(source, cancellation, async (item, token) =>
        {
            await pipeline.ExecuteAsync(async ct => await body(item, ct).ConfigureAwait(false), token).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }


    public static async Task ForEachAsync<T>(this ResiliencePipeline pipeline, IEnumerable<T> source, ParallelOptions parallelOptions, Func<T, CancellationToken, ValueTask> body)
    {
        await Parallel.ForEachAsync(source, parallelOptions, async (item, token) =>
        {
            await pipeline.ExecuteAsync(async ct => await body(item, ct).ConfigureAwait(false), token).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }


    public static Task ForEachAsync<T>(this ResiliencePipeline pipeline, IEnumerable<T> source, int maxDegreeOfParallelism, CancellationToken cancellation, Func<T, CancellationToken, ValueTask> body)
    {
        return pipeline.ForEachAsync(source, new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = Math.Max(1, maxDegreeOfParallelism),
        }, body);
    }


    public static string GetUrlFileName(string url)
    {
        string name = Path.GetFileName(url);
        int i = name.IndexOf('?');
        if (i > 0)
        {
            name = name[..i];
        }
        return name;
    }


    public static unsafe bool? IsDeviceSeekPenalty(string path)
    {
        try
        {
            DriveInfo drive = new(path);
            string fileName = $@"\\.\{drive.Name.Trim('\\')}";
            using Kernel32.SafeHFILE hDevice = Kernel32.CreateFile(fileName, 0, FileShare.ReadWrite | FileShare.Delete, null, FileMode.Open, 0, HFILE.NULL);
            if (hDevice.IsInvalid)
            {
                return null;
            }
            STORAGE_PROPERTY_QUERY query = new()
            {
                PropertyId = Kernel32.STORAGE_PROPERTY_ID.StorageDeviceSeekPenaltyProperty,
                QueryType = Kernel32.STORAGE_QUERY_TYPE.PropertyStandardQuery,
            };
            Span<byte> buffer = stackalloc byte[512];
            fixed (byte* pBuffer = buffer)
            {
                bool result = Kernel32.DeviceIoControl(hDevice,
                                                       Kernel32.IOControlCode.IOCTL_STORAGE_QUERY_PROPERTY,
                                                       (nint)(&query),
                                                       (uint)sizeof(STORAGE_PROPERTY_QUERY),
                                                       (nint)pBuffer,
                                                       (uint)buffer.Length,
                                                       out uint bytesReturned,
                                                       IntPtr.Zero);
                if (!result || bytesReturned < sizeof(Kernel32.DEVICE_SEEK_PENALTY_DESCRIPTOR))
                {
                    return null;
                }
                Kernel32.DEVICE_SEEK_PENALTY_DESCRIPTOR* desc = (Kernel32.DEVICE_SEEK_PENALTY_DESCRIPTOR*)pBuffer;
                return desc->IncursSeekPenalty;
            }
        }
        catch { }
        return null;
    }


    [StructLayout(LayoutKind.Sequential)]
    internal struct STORAGE_PROPERTY_QUERY
    {
        public Kernel32.STORAGE_PROPERTY_ID PropertyId;
        public Kernel32.STORAGE_QUERY_TYPE QueryType;
        public byte AdditionalParameters;
    }


}