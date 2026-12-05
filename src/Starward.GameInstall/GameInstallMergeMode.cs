namespace Starward.GameInstall;

public enum GameInstallMergeMode
{
    /// <summary>
    /// 生成完整的新版本目录
    /// </summary>
    FullVersion = 0,

    /// <summary>
    /// 仅生成新版本中新增的文件
    /// </summary>
    NewFilesOnly = 1,
}
