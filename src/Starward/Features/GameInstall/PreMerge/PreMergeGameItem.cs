using Starward.Core.HoYoPlay;

namespace Starward.Features.GameInstall.PreMerge;


public class PreMergeGameItem
{

    public GameId GameId { get; set; }

    public LauncherConfig LauncherConfig { get; set; }

    public string Name { get; set; }

    public string? Icon { get; set; }

    public string LauncherName { get; set; }

    public string? LauncherIcon { get; set; }

    public string InstallPath { get; set; }

    public string InstalledVersion { get; set; }

    public string PredownloadVersion { get; set; }

}
