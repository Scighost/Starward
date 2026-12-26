using Microsoft.Extensions.Logging;
using Starward.Features.RPC;
using Starward.GameInstall;
using System;
using System.Threading.Tasks;


namespace Starward.Features.Setting;

public sealed partial class DownloadSetting : PageBase
{

    private readonly ILogger<DownloadSetting> _logger = AppConfig.GetLogger<DownloadSetting>();



    public DownloadSetting()
    {
        this.InitializeComponent();
    }



    #region 下载限速



    /// <summary>
    /// 下载限速
    /// </summary>
    public int SpeedLimit
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.SpeedLimitKBPerSecond = value;
                _ = SetRateLimiterAsync(value);
            }
        }
    } = AppConfig.SpeedLimitKBPerSecond;



    private async Task SetRateLimiterAsync(int value)
    {
        try
        {
            if (RpcService.CheckRpcServerRunning())
            {
                var client = RpcService.CreateRpcClient<GameInstaller.GameInstallerClient>();
                int limit = Math.Clamp(value * 1024, 0, int.MaxValue);
                await client.SetRateLimiterAsync(new RateLimiterMessage { Enable = limit > 0, BytesPerSecond = limit }, deadline: DateTime.UtcNow.AddSeconds(3));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Set rate limiter");
        }
    }


    #endregion



    #region 快速校验



    /// <summary>
    /// 快速校验：大小、修改时间和文件标识一致时跳过 MD5 计算
    /// </summary>
    public bool EnableQuickVerify
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.EnableQuickVerify = value;
                _ = SetQuickVerifyAsync(value);
            }
        }
    } = AppConfig.EnableQuickVerify;



    private async Task SetQuickVerifyAsync(bool value)
    {
        try
        {
            if (RpcService.CheckRpcServerRunning())
            {
                var client = RpcService.CreateRpcClient<GameInstaller.GameInstallerClient>();
                await client.SetQuickVerifyAsync(new QuickVerifyMessage { Enable = value }, deadline: DateTime.UtcNow.AddSeconds(3));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Set quick verify");
        }
    }


    #endregion



}
