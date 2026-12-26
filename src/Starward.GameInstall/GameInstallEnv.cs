namespace Starward.GameInstall;

public static class GameInstallEnv
{

    public static string CacheFolder { get; set; }

    /// <summary>
    /// 快速校验：文件大小、修改时间和文件 ID 与数据库记录一致时跳过 MD5 计算
    /// </summary>
    public static bool EnableQuickVerify { get; set; }


    static GameInstallEnv()
    {
        CacheFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Starward");
    }

}
