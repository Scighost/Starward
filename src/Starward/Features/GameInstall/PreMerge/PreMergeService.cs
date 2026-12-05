using Grpc.Core;
using Microsoft.Extensions.Logging;
using Starward.Features.RPC;
using Starward.GameInstall;
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.GameInstall.PreMerge;


/// <summary>
/// 仅由 <see cref="PreMergeWindow"/> 使用的 GameInstaller 客户端。
/// 不经过 <see cref="GameInstallService"/>，避免影响现有游戏资源管理任务。
/// </summary>
internal class PreMergeService : IDisposable
{

    private readonly ILogger<PreMergeService> _logger = AppConfig.GetLogger<PreMergeService>();

    private readonly GameInstaller.GameInstallerClient _client;

    private readonly ConcurrentDictionary<string, GameInstallProgress> _tasks = new();

    private CancellationTokenSource? _progressCancellation;

    private Task? _progressTask;

    private GameInstallRequestDTO? _currentRequest;


    public event EventHandler<GameInstallProgress>? ProgressChanged;


    public PreMergeService()
    {
        _client = RpcService.CreateRpcClient<GameInstaller.GameInstallerClient>();
    }



    public async Task<GameInstallProgress?> StartTaskAsync(GameInstallRequestDTO request, CancellationToken cancellation)
    {
        if (!await RpcService.EnsureRpcServerRunningAsync())
        {
            return null;
        }
        _currentRequest = request;
        await SetRateLimiterAsync(cancellation);
        await _client.CreateContextAsync(request, cancellationToken: cancellation);
        GameInstallProgressDTO dto = await _client.StartOrContinueTaskAsync(request, deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: cancellation);
        GameInstallProgress task = AddOrUpdateTask(dto);
        StartProgress();
        return task;
    }



    public async Task<GameInstallProgress> PauseTaskAsync(GameInstallProgress task, CancellationToken cancellation)
    {
        GameInstallRequestDTO request = _currentRequest ?? ToRequestDTO(task);
        GameInstallProgressDTO dto = await _client.PauseTaskAsync(request, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: cancellation);
        GameInstallProgress result = AddOrUpdateTask(dto);
        StartProgress();
        return result;
    }



    public async Task<GameInstallProgress> ContinueTaskAsync(GameInstallProgress task, CancellationToken cancellation)
    {
        GameInstallRequestDTO request = _currentRequest ?? ToRequestDTO(task);
        await SetRateLimiterAsync(cancellation);
        GameInstallProgressDTO dto = await _client.StartOrContinueTaskAsync(request, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: cancellation);
        GameInstallProgress result = AddOrUpdateTask(dto);
        StartProgress();
        return result;
    }



    public async Task<GameInstallProgress> StopTaskAsync(GameInstallProgress task, CancellationToken cancellation)
    {
        GameInstallRequestDTO request = _currentRequest ?? ToRequestDTO(task);
        GameInstallProgressDTO dto = await _client.StopTaskAsync(request, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: cancellation);
        GameInstallProgress result = AddOrUpdateTask(dto);
        StartProgress();
        return result;
    }



    /// <summary>
    /// 开始任务的请求尚未返回时，按游戏 ID 停止服务端可能已经创建的任务。
    /// </summary>
    public async Task StopTaskAsync(string gameId, CancellationToken cancellation)
    {
        GameInstallRequestDTO? request = _currentRequest;
        if (request is null || !string.Equals(request.GameId.GameId, gameId, StringComparison.Ordinal))
        {
            return;
        }
        await _client.StopTaskAsync(request, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: cancellation);
    }



    private async Task SetRateLimiterAsync(CancellationToken cancellation)
    {
        int limit = Math.Clamp(AppConfig.SpeedLimitKBPerSecond * 1024, 0, int.MaxValue);
        await _client.SetRateLimiterAsync(new RateLimiterMessage { Enable = limit > 0, BytesPerSecond = limit }, cancellationToken: cancellation);
    }



    private void StartProgress()
    {
        if (_progressTask is { IsCompleted: false })
        {
            return;
        }
        _progressCancellation?.Cancel();
        _progressCancellation = new CancellationTokenSource();
        _progressTask = Task.Run(() => ProgressLoopAsync(_progressCancellation.Token));
    }



    private async Task ProgressLoopAsync(CancellationToken cancellation)
    {
        try
        {
            using AsyncServerStreamingCall<GameInstallProgressList> call = _client.GetProgress(new EmptyMessage(), cancellationToken: cancellation);
            await foreach (GameInstallProgressList list in call.ResponseStream.ReadAllAsync(cancellation))
            {
                foreach (GameInstallProgressDTO item in list.List)
                {
                    if (item.Operation is not (int)GameInstallOperation.PreMerge)
                    {
                        continue;
                    }
                    AddOrUpdateTask(item);
                }
            }
            if (!cancellation.IsCancellationRequested)
            {
                MarkTasksError();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Get pre-merge progress.");
            MarkTasksError();
        }
    }



    private void MarkTasksError()
    {
        foreach (GameInstallProgress task in _tasks.Values)
        {
            if (task.State is RunnerState.Running or RunnerState.Paused or RunnerState.Queue)
            {
                task.State = RunnerState.Error;
                task.ErrorMessage = Lang.RPCServiceExitedUnexpectedly;
                task.NetworkDownloadSpeed = 0;
                task.RemainTimeSeconds = 0;
                ProgressChanged?.Invoke(this, task);
            }
        }
    }



    private GameInstallProgress AddOrUpdateTask(GameInstallProgressDTO dto)
    {
        GameInstallProgress task = GameInstallProgress.FromDTO(dto);
        _tasks[dto.GameId.GameId] = task;
        ProgressChanged?.Invoke(this, task);
        return task;
    }



    private static GameInstallRequestDTO ToRequestDTO(GameInstallProgress task)
    {
        return new GameInstallRequestDTO
        {
            GameId = new GameIdDTO
            {
                Region = (int)task.LauncherConfig.Region,
                LauncherId = task.LauncherConfig.Id,
                Channel = task.LauncherConfig.Channel,
                SubChannel = task.LauncherConfig.SubChannel,
                IsBeta = task.LauncherConfig.IsBeta,
                GameBiz = task.GameId.GameBiz.Value,
                GameId = task.GameId.Id,
            },
            InstallPath = task.InstallPath,
            Operation = (int)task.Operation,
            AudioLanguage = (int)task.AudioLanguage,
            CategoryScenario = task.CategoryScenario,
            MergeMode = (int)task.MergeMode,
        };
    }



    public void Dispose()
    {
        try
        {
            _progressCancellation?.Cancel();
            _progressCancellation = null;
        }
        catch { }
        _tasks.Clear();
    }


}
