using Dapper;
using Microsoft.Data.Sqlite;
using Starward.Core.HoYoPlay;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using Vanara.PInvoke;

namespace Starward.GameInstall.Service;

public static class HardLinkService
{

    /// <summary>
    /// 单次事务内最多处理的记录数
    /// </summary>
    private const int BATCH_SIZE = 256;


    private enum GameFileOperation
    {
        Upsert,
        DeletePath,
        DeleteFolder,
        DeleteGame,
        Flush,
    }


    private readonly record struct GameFileOperationItem(GameFileOperation Kind, string Path, GameId? GameId, long Size, string? MD5, TaskCompletionSource? Signal = null);


    /// <summary>
    /// 数据库写入队列，避免每个文件都新建连接、开启事务
    /// </summary>
    private static readonly Channel<GameFileOperationItem> _operations = Channel.CreateUnbounded<GameFileOperationItem>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
    });


    private static readonly Task _writerTask = Task.Run(ProcessOperationsAsync);


    static HardLinkService()
    {
        // 触发表初始化，确保写入队列的后台任务被创建
        _ = _writerTask;
    }



    private static async Task ProcessOperationsAsync()
    {
        List<GameFileOperationItem> batch = new(BATCH_SIZE);
        List<TaskCompletionSource> signals = new();
        while (await _operations.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            signals.Clear();
            while (batch.Count < BATCH_SIZE && _operations.Reader.TryRead(out GameFileOperationItem item))
            {
                if (item.Kind is GameFileOperation.Flush)
                {
                    // 刷新请求作为批次边界，之前的写入全部落库后再通知调用方
                    if (item.Signal is not null)
                    {
                        signals.Add(item.Signal);
                    }
                    break;
                }
                batch.Add(item);
            }
            if (batch.Count > 0)
            {
                try
                {
                    ExecuteBatch(batch);
                }
                catch
                {
                    // 数据库写入失败不影响安装流程
                }
            }
            foreach (TaskCompletionSource signal in signals)
            {
                signal.TrySetResult();
            }
        }
    }



    /// <summary>
    /// 等待队列中的数据库写入全部完成
    /// </summary>
    public static Task FlushAsync()
    {
        TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_operations.Writer.TryWrite(new GameFileOperationItem(GameFileOperation.Flush, "", null, 0, null, signal)))
        {
            return signal.Task;
        }
        return Task.CompletedTask;
    }



    private static void ExecuteBatch(List<GameFileOperationItem> batch)
    {
        List<GameFileItem> upserts = new(batch.Count);
        foreach (GameFileOperationItem item in batch)
        {
            if (item.Kind is GameFileOperation.Upsert && TryCreateGameFileItem(item, out GameFileItem? gameFileItem))
            {
                upserts.Add(gameFileItem);
            }
        }
        using var con = GameFileDatabase.CreateConnection();
        using var t = con.BeginTransaction();
        foreach (GameFileItem item in upserts)
        {
            InsertGameFileItem(con, t, item);
        }
        foreach (GameFileOperationItem item in batch)
        {
            switch (item.Kind)
            {
                case GameFileOperation.DeletePath:
                    con.Execute("DELETE FROM GameFile WHERE Path = @path;", new { path = item.Path }, t);
                    break;
                case GameFileOperation.DeleteFolder:
                    string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(item.Path)) + Path.DirectorySeparatorChar;
                    // 路径中的通配符需要转义，否则 _ 和 % 会误删同前缀的其他目录
                    string pattern = prefix.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                    con.Execute("DELETE FROM GameFile WHERE Path LIKE @pattern || '%' ESCAPE '\\';", new { pattern }, t);
                    break;
                case GameFileOperation.DeleteGame:
                    con.Execute("DELETE FROM GameFile WHERE GameId = @Id;", new { item.GameId!.Id }, t);
                    break;
            }
        }
        t.Commit();
    }



    private static bool TryCreateGameFileItem(GameFileOperationItem operation, [NotNullWhen(true)] out GameFileItem? gameFileItem)
    {
        gameFileItem = null;
        try
        {
            FileInfo info = new(operation.Path);
            if (!info.Exists || operation.Size != info.Length)
            {
                return false;
            }
            GameFileItem item = new()
            {
                Path = operation.Path,
                GameId = operation.GameId?.Id,
                Size = operation.Size,
                MD5 = operation.MD5,
                LastWriteTime = info.LastWriteTime.ToFileTimeUtc(),
            };
            if (new DriveInfo(operation.Path).DriveFormat is "NTFS" or "ReFS")
            {
                using var handle = File.OpenHandle(operation.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var id = Kernel32.GetFileInformationByHandleEx<Kernel32.FILE_ID_INFO>(handle, Kernel32.FILE_INFO_BY_HANDLE_CLASS.FileIdInfo);
                item.VolumeSerialNumber = id.VolumeSerialNumber;
                item.FileId = id.FileId;
            }
            gameFileItem = item;
            return true;
        }
        catch
        {
            return false;
        }
    }



    public static async Task<bool> TryHardLinkAsync(GameId gameId, string path, long size, string md5, CancellationToken cancellation = default)
    {
        try
        {
            if (size < (1 << 10))
            {
                return false;
            }
            path = Path.GetFullPath(path);
            if (new DriveInfo(path).DriveFormat is not "NTFS" and not "ReFS")
            {
                return false;
            }
            using var con = GameFileDatabase.CreateConnection();
            IEnumerable<GameFileItem> list = con.Query<GameFileItem>("SELECT * FROM GameFile WHERE Path != @path AND Size = @size AND MD5 = @md5 ORDER BY LastWriteTime;", new { path, size, md5 });
            foreach (GameFileItem item in list)
            {
                if (!File.Exists(item.Path))
                {
                    DeleteGameFileItem(item.Path);
                    continue;
                }
                if (Path.GetPathRoot(path) != Path.GetPathRoot(item.Path))
                {
                    continue;
                }
                await UpdateGameFileItemAsync(item, cancellation).ConfigureAwait(false);
                if (item.Size == size && string.Equals(item.MD5, md5, StringComparison.OrdinalIgnoreCase))
                {
                    if (TryHardLink(path, item.Path))
                    {
                        InsertGameFileItem(gameId, path, size, md5);
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }



    /// <summary>
    /// 快速校验：数据库记录的大小、MD5、修改时间和文件 ID 都与当前文件一致时，认为文件没有被改动
    /// </summary>
    public static bool IsFileUnchanged(string path, long size, string md5)
    {
        try
        {
            path = Path.GetFullPath(path);
            using var con = GameFileDatabase.CreateConnection();
            GameFileItem? item = con.QueryFirstOrDefault<GameFileItem>("SELECT * FROM GameFile WHERE Path = @path LIMIT 1;", new { path });
            if (item is null)
            {
                return false;
            }
            if (item.Size != size || !string.Equals(item.MD5, md5, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            FileInfo info = new(path);
            if (!info.Exists || info.Length != size)
            {
                return false;
            }
            if (info.LastWriteTime.ToFileTimeUtc() != item.LastWriteTime)
            {
                return false;
            }
            if (new DriveInfo(path).DriveFormat is not "NTFS" and not "ReFS")
            {
                return false;
            }
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var id = Kernel32.GetFileInformationByHandleEx<Kernel32.FILE_ID_INFO>(handle, Kernel32.FILE_INFO_BY_HANDLE_CLASS.FileIdInfo);
            GameFileItem current = new() { FileId = id.FileId, VolumeSerialNumber = id.VolumeSerialNumber };
            return current.VolumeSerialNumber == item.VolumeSerialNumber
                   && current.FileIdLow == item.FileIdLow
                   && current.FileIdHigh == item.FileIdHigh;
        }
        catch
        {
            return false;
        }
    }



    private static bool TryHardLink(string path, string pathToTarget)
    {
        string? folder = Path.GetDirectoryName(path);
        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }
        string link = path + ".link";
        if (File.Exists(link))
        {
            File.Delete(link);
        }
        if (Kernel32.CreateHardLink(link, pathToTarget))
        {
            File.Move(link, path, true);
            return true;
        }
        else
        {
            return false;
        }
    }


    private static async Task UpdateGameFileItemAsync(GameFileItem item, CancellationToken cancellation = default)
    {
        var info = new FileInfo(item.Path);
        long lastWriteTime = info.LastWriteTime.ToFileTimeUtc();
        using var handle = File.OpenHandle(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var id = Kernel32.GetFileInformationByHandleEx<Kernel32.FILE_ID_INFO>(handle, Kernel32.FILE_INFO_BY_HANDLE_CLASS.FileIdInfo);
        GameFileItem current = new() { FileId = id.FileId, VolumeSerialNumber = id.VolumeSerialNumber };
        if (GameInstallEnv.EnableQuickVerify
            && item.Size == info.Length
            && item.LastWriteTime == lastWriteTime
            && item.VolumeSerialNumber == current.VolumeSerialNumber
            && item.FileIdLow == current.FileIdLow
            && item.FileIdHigh == current.FileIdHigh)
        {
            // 文件元数据没有变化，直接复用数据库中的 MD5，省去一次完整哈希
            return;
        }
        item.Size = info.Length;
        item.LastWriteTime = lastWriteTime;
        item.MD5 = await HashService.GetFileMD5Async(item.Path, cancellation).ConfigureAwait(false);
        item.VolumeSerialNumber = current.VolumeSerialNumber;
        item.FileId = current.FileId;
        InsertGameFileItem(item);
    }


    public static void InsertGameFileItem(GameId gameId, string path, long size, string md5)
    {
        _operations.Writer.TryWrite(new GameFileOperationItem(GameFileOperation.Upsert, path, gameId, size, md5));
    }


    private static void InsertGameFileItem(GameFileItem item)
    {
        item.Path = Path.GetFullPath(item.Path);
        using var con = GameFileDatabase.CreateConnection();
        InsertGameFileItem(con, null, item);
    }


    private static void InsertGameFileItem(SqliteConnection con, SqliteTransaction? transaction, GameFileItem item)
    {
        item.Path = Path.GetFullPath(item.Path);
        con.Execute("""
            INSERT INTO GameFile (Path, GameId, VolumeId, FileIdLow, FileIdHigh, Size, MD5, LastWriteTime)
            VALUES (@Path, @GameId, @VolumeId, @FileIdLow, @FileIdHigh, @Size, @MD5, @LastWriteTime)
            ON CONFLICT (Path) DO UPDATE SET GameId        = excluded.GameId,
                                             VolumeId      = excluded.VolumeId,
                                             FileIdLow     = excluded.FileIdLow,
                                             FileIdHigh    = excluded.FileIdHigh,
                                             Size          = excluded.Size,
                                             MD5           = excluded.MD5,
                                             LastWriteTime = excluded.LastWriteTime;
            """, item, transaction);
    }


    public static void DeleteGameFileItem(string path)
    {
        _operations.Writer.TryWrite(new GameFileOperationItem(GameFileOperation.DeletePath, path, null, 0, null));
    }


    public static void DeleteGameFolder(string folder)
    {
        _operations.Writer.TryWrite(new GameFileOperationItem(GameFileOperation.DeleteFolder, folder, null, 0, null));
    }


    public static void DeleteGameFileItem(GameId gameId)
    {
        _operations.Writer.TryWrite(new GameFileOperationItem(GameFileOperation.DeleteGame, "", gameId, 0, null));
    }



}

public class GameFileItem
{

    public string Path { get; set; }

    public string? GameId { get; set; }

    public long VolumeId { get; set; }

    public ulong VolumeSerialNumber { get => unchecked((ulong)VolumeId); set => VolumeId = unchecked((long)value); }

    public long FileIdLow { get; set; }

    public long FileIdHigh { get; set; }

    public Kernel32.FILE_ID_128 FileId
    {
        get
        {
            Kernel32.FILE_ID_128 id = new();
            Span<byte> span = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref id, 1));
            BinaryPrimitives.WriteInt64LittleEndian(span[..8], FileIdLow);
            BinaryPrimitives.WriteInt64LittleEndian(span[8..], FileIdHigh);
            return id;
        }
        set
        {
            ReadOnlySpan<byte> span = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref value, 1));
            FileIdLow = BinaryPrimitives.ReadInt64LittleEndian(span[..8]);
            FileIdHigh = BinaryPrimitives.ReadInt64LittleEndian(span[8..]);
        }
    }

    public long Size { get; set; }

    public string? MD5 { get; set; }

    /// <summary>
    /// Windows FileTime: FileInfo.LastWriteTime.ToFileTimeUtc()
    /// </summary>
    public long LastWriteTime { get; set; }

}
