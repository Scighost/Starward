using System.Diagnostics;
using System.Runtime.Versioning;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace Starward.Setup.Services;

public static class PackageService
{

    public const string PackageName = "Scighost.Starward";

    public const string MsixFileName = "Starward.Package.msix";

    private const int ERROR_PACKAGE_ALREADY_EXISTS = unchecked((int)0x80073CFB);

    private const int ERROR_PACKAGE_IN_USE = unchecked((int)0x80073D02);

    private const int ERROR_INSTALL_PACKAGE_DOWNGRADE = unchecked((int)0x80073D06);

    private const int ERROR_PACKAGE_MOVE_FAILED = unchecked((int)0x80073D0B);

    private const int ERROR_PACKAGE_NOT_FOUND = unchecked((int)0x80073CFA);

    private const int REGISTRATION_RETRY_COUNT = 2;


    [SupportedOSPlatformGuard("windows10.0.22000.0")]
    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);


    /// <summary>
    /// Registers the sparse package for the current user against the
    /// installation folder. The package is added directly first; if Windows
    /// refuses the update or keeps another external location, the current
    /// user's old registration is removed and the package is added again.
    /// Files at the old external location are not deleted.
    /// </summary>
    public static async Task RegisterAsync(string installFolder, CancellationToken cancellation = default)
    {
        if (!IsSupported)
        {
            return;
        }

        cancellation.ThrowIfCancellationRequested();

        string msixPath = Path.GetFullPath(Path.Combine(installFolder, MsixFileName));
        if (!File.Exists(msixPath))
        {
            Debug.WriteLine($"Sparse package not found: {msixPath}");
            return;
        }

        string externalLocation = NormalizeFolder(installFolder);
        var packageManager = new PackageManager();
        var options = new AddPackageOptions
        {
            ExternalLocationUri = new Uri(externalLocation, UriKind.Absolute),
            ForceAppShutdown = true,
            ForceUpdateFromAnyVersion = true,
        };
        var packageUri = new Uri(msixPath, UriKind.Absolute);

        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await packageManager.AddPackageByUriAsync(packageUri, options);
            }
            catch (Exception ex) when (attempt < REGISTRATION_RETRY_COUNT && IsRegistrationConflict(ex.HResult))
            {
                // Windows does not let us replace the same package version in
                // place. Remove only when the direct add is refused.
                Debug.WriteLine($"Removing the previous sparse package registration: {ex.Message}");
                await UnregisterAsync(cancellation).ConfigureAwait(false);
                await Task.Delay(500, cancellation).ConfigureAwait(false);
                continue;
            }

            Package[] packages = FindPackages(packageManager);
            bool atExternalLocation = packages.Length == 0;
            if (!atExternalLocation)
            {
                atExternalLocation = true;
                foreach (Package package in packages)
                {
                    if (!IsAtExternalLocation(package, externalLocation))
                    {
                        atExternalLocation = false;
                        break;
                    }
                }
            }

            if (atExternalLocation)
            {
                break;
            }

            if (attempt >= REGISTRATION_RETRY_COUNT)
            {
                throw new Exception("The sparse package was registered, but Windows kept another external location.");
            }

            // The add reported success without moving the package to the new
            // external location. Re-register it after removing the old one.
            Debug.WriteLine("The sparse package still points to another external location. Re-registering it.");
            await UnregisterAsync(cancellation).ConfigureAwait(false);
            await Task.Delay(500, cancellation).ConfigureAwait(false);
        }
    }


    /// <summary>
    /// Removes the sparse package registration for the current user. Files in
    /// the external location are not removed.
    /// </summary>
    public static async Task UnregisterAsync(CancellationToken cancellation = default)
    {
        if (!IsSupported)
        {
            return;
        }

        cancellation.ThrowIfCancellationRequested();

        var packageManager = new PackageManager();
        foreach (Package package in FindPackages(packageManager))
        {
            try
            {
                await packageManager.RemovePackageAsync(package.Id.FullName);
            }
            catch (Exception ex) when (ex.HResult == ERROR_PACKAGE_NOT_FOUND)
            {
                Debug.WriteLine($"Sparse package was already removed: {package.Id.FullName}");
            }
        }
    }


    private static Package[] FindPackages(PackageManager packageManager)
    {
        return packageManager.FindPackagesForUser(string.Empty)
                             .Where(package => string.Equals(package.Id.Name, PackageName, StringComparison.OrdinalIgnoreCase))
                             .ToArray();
    }


    [SupportedOSPlatform("windows10.0.19041.0")]
    private static bool IsAtExternalLocation(Package package, string externalLocation)
    {
        string location = package.UserExternalPath;
        if (string.IsNullOrWhiteSpace(location))
        {
            location = package.EffectiveExternalPath;
        }
        if (string.IsNullOrWhiteSpace(location))
        {
            location = package.MachineExternalPath;
        }

        return !string.IsNullOrWhiteSpace(location)
            && string.Equals(NormalizeFolder(location), externalLocation, StringComparison.OrdinalIgnoreCase);
    }


    private static bool IsRegistrationConflict(int hresult)
    {
        return hresult is ERROR_PACKAGE_ALREADY_EXISTS
                        or ERROR_PACKAGE_IN_USE
                        or ERROR_INSTALL_PACKAGE_DOWNGRADE
                        or ERROR_PACKAGE_MOVE_FAILED;
    }


    private static string NormalizeFolder(string path)
    {
        return Path.GetFullPath(path)
                   .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
               + Path.DirectorySeparatorChar;
    }

}
