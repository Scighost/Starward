#:property BuiltInComInteropSupport = true
#:package Microsoft.Extensions.Configuration.Binder@11.0.0
#:package Microsoft.Extensions.Configuration.CommandLine@11.0.0
#:package Polly@8.9.1
#:package SharpSevenZip@2.0.130
#:package System.IO.Hashing@11.0.0
#:project src/Starward.Setup.Core/Starward.Setup.Core.csproj

using Microsoft.Extensions.Configuration;
using Polly;
using Polly.Retry;
using SharpSevenZip;
using Starward.Setup.Core;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.IO.Hashing;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;


const string UrlPrefix = "https://starward-static.scighost.com/release";


var knownCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "res",
    "compile",
    "pack",
    "manifest",
    "merge",
};

string command = "full";
string[] optionArgs = args;

if (args.Length > 0 && !args[0].StartsWith('-'))
{
    if (knownCommands.Contains(args[0]))
    {
        command = args[0].ToLowerInvariant();
        optionArgs = args[1..];
    }
    else
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"Error: Unknown subcommand '{args[0]}'. Supported subcommands: res, compile, pack, manifest, merge.");
        Console.ResetColor();
        return 0;
    }
}

var config = new ConfigurationBuilder().AddCommandLine(optionArgs).Build();

if (string.Equals(command, "res", StringComparison.OrdinalIgnoreCase))
{
    bool noBuild = config.GetValue<bool>("no-build");
    string tag = config.GetValue<string>("tag") ?? DateTimeOffset.UtcNow.ToString("yyyy.MMdd.HHmm");

    if (!noBuild)
    {
        if (File.Exists("src/Starward.Setup/Assets/Starward.7z"))
        {
            File.Delete("src/Starward.Setup/Assets/Starward.7z");
        }

        Environment.SetEnvironmentVariable("PATH", Environment.GetEnvironmentVariable("PATH") + @";C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\");

        await Process.Start("dotnet", "restore src/Starward/Starward.csproj").EnsureExitSuccessAsync();

        await Process.Start("dotnet", $"publish src/Starward.Setup -o publish/pub_res/ -r win-x64 -p:Version={tag}").EnsureExitSuccessAsync();
        File.Move("publish/pub_res/Starward.Setup.exe", $"publish/pub_res/Starward.Setup_x64_{tag}.exe", true);

        await Process.Start("dotnet", $"publish src/Starward.Setup -o publish/pub_res/ -r win-arm64 -p:Version={tag}").EnsureExitSuccessAsync();
        File.Move("publish/pub_res/Starward.Setup.exe", $"publish/pub_res/Starward.Setup_arm64_{tag}.exe", true);

        await Process.Start("msbuild", $"""
        src/Starward.Launcher -property:Configuration=Release;Platform=x64;Version={tag};OutDir={Path.GetFullPath("publish/pub_res/")}
        """).EnsureExitSuccessAsync();
        File.Move("publish/pub_res/Starward.exe", $"publish/pub_res/Starward_x64_{tag}.exe", true);

        await Process.Start("msbuild", $"""
        src/Starward.Launcher -property:Configuration=Release;Platform=arm64;Version={tag};OutDir={Path.GetFullPath("publish/pub_res/")}
        """).EnsureExitSuccessAsync();
        File.Move("publish/pub_res/Starward.exe", $"publish/pub_res/Starward_arm64_{tag}.exe", true);

        await Process.Start("upx", $"publish/pub_res/Starward.Setup_x64_{tag}.exe").EnsureExitSuccessAsync();
    }

    var buildRes = new BuildResource
    {
        Tag = tag,
        SetupX64 = new ReleaseSetup
        {
            FileName = "Starward.Setup.exe",
            Size = new FileInfo($"publish/pub_res/Starward.Setup_x64_{tag}.exe").Length,
            Hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes($"publish/pub_res/Starward.Setup_x64_{tag}.exe"))),
            Url = $"{UrlPrefix}/pub_res/Starward.Setup_x64_{tag}.exe",
        },
        SetupArm64 = new ReleaseSetup
        {
            FileName = "Starward.Setup.exe",
            Size = new FileInfo($"publish/pub_res/Starward.Setup_arm64_{tag}.exe").Length,
            Hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes($"publish/pub_res/Starward.Setup_arm64_{tag}.exe"))),
            Url = $"{UrlPrefix}/pub_res/Starward.Setup_arm64_{tag}.exe",
        },
        LauncherX64 = new ReleaseSetup
        {
            FileName = "Starward.exe",
            Size = new FileInfo($"publish/pub_res/Starward_x64_{tag}.exe").Length,
            Hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes($"publish/pub_res/Starward_x64_{tag}.exe"))),
            Url = $"{UrlPrefix}/pub_res/Starward_x64_{tag}.exe",
        },
        LauncherArm64 = new ReleaseSetup
        {
            FileName = "Starward.exe",
            Size = new FileInfo($"publish/pub_res/Starward_arm64_{tag}.exe").Length,
            Hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes($"publish/pub_res/Starward_arm64_{tag}.exe"))),
            Url = $"{UrlPrefix}/pub_res/Starward_arm64_{tag}.exe",
        },
    };

    byte[] buildResJsonBytes = JsonSerializer.SerializeToUtf8Bytes(buildRes, JsonContext.Default.BuildResource);
    await File.WriteAllBytesAsync("publish/pub_res/pub_res.json", buildResJsonBytes);
    await File.WriteAllBytesAsync($"publish/pub_res/pub_res_{tag}.json", buildResJsonBytes);

    return 0;
}

string? version = config.GetValue<string>("version");
bool rawEnableDiff = config.GetValue<bool>("diff");
string? rawArchOption = config.GetValue<string>("arch");

bool enableDiff = (string.Equals(command, "manifest", StringComparison.OrdinalIgnoreCase)
                || string.Equals(command, "full", StringComparison.OrdinalIgnoreCase))
                && rawEnableDiff;

string? archOption = command switch
{
    "compile" or "pack" or "manifest" or "full" => rawArchOption,
    _ => null,
};

List<Architecture> targetArchitectures = [];
if (string.IsNullOrWhiteSpace(archOption))
{
    targetArchitectures.Add(Architecture.X64);
    targetArchitectures.Add(Architecture.Arm64);
}
else
{
    if (!TryParseArchitecture(archOption, out Architecture selectedArch))
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine("Error: Invalid --arch value. Use x64 or arm64.");
        Console.ResetColor();
        return 0;
    }
    targetArchitectures.Add(selectedArch);
}

if (string.IsNullOrWhiteSpace(version))
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("Error: Version is required. Use --version to specify the version.");
    Console.ResetColor();
    return 0;
}

bool doCompile = false;
bool doPackage = false;
bool doManifest = false;
bool doMerge = false;

switch (command)
{
    case "compile":
        doCompile = true;
        break;
    case "pack":
        doPackage = true;
        break;
    case "manifest":
        doManifest = true;
        break;
    case "merge":
        doMerge = true;
        break;
    case "full":
        doCompile = true;
        doPackage = true;
        doManifest = true;
        doMerge = true;
        break;
    default:
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"Error: Unsupported execution mode '{command}'.");
        Console.ResetColor();
        return 0;
}

if (doMerge && !doCompile && !doPackage && !doManifest)
{
    await MergeReleaseInfoFilesAsync(version, targetArchitectures);
    return 0;
}


var _client = new BuildClient();


if (doCompile)
{
    List<string> appPaths = [];

    foreach (var arch in targetArchitectures)
    {
        string archName = arch.ToLower();
        string archPath = $"publish/{archName}";
        string appPath = $"{archPath}/Starward/app-{version}";
        if (Directory.Exists(archPath))
        {
            Directory.Delete(archPath, true);
        }

        Console.WriteLine($"Building {archName} release...");
        await Process.Start("dotnet", $"publish src/Starward -c Release -r win-{archName} -o {appPath} -p:Platform={archName} -p:Version={version}").EnsureExitSuccessAsync();
        await File.WriteAllTextAsync($"{archPath}/Starward/version.ini", $"version={version}");
        appPaths.Add(Path.GetFullPath(appPath));
    }

    string msixPath = await BuildIdentityPackageAsync(version, appPaths[0], "publish/package");
    foreach (string appPath in appPaths)
    {
        File.Copy(msixPath, Path.Combine(appPath, "Starward.Package.msix"), true);
    }
}


BuildResource? buildResource = null;
if (doPackage || doManifest)
{
    buildResource = await _client.PrepareBuildResourceAsync();
}

string hdiffz = string.Empty;
if (doManifest)
{
    hdiffz = await _client.GetHdiffzAsync();
}

ConcurrentDictionary<string, (string XXHash, string SHA256, string CompressedHash)> _hashCache = new();


var release_info = new ReleaseInfo
{
    Version = version,
    Releases = new(),
};


foreach (var arch in targetArchitectures)
{
    if (Directory.Exists($"publish/{arch.ToLower()}"))
    {
        await CreatePackageAsync(version, arch, InstallType.Setup, release_info, enableDiff, doPackage, doManifest);
        await CreatePackageAsync(version, arch, InstallType.Portable, release_info, enableDiff, doPackage, doManifest);
    }
}

if (doManifest)
{
    await WritePartialReleaseInfoFilesAsync(version, targetArchitectures, release_info);
    if (doMerge)
    {
        await MergeReleaseInfoFilesAsync(version, targetArchitectures);
    }
}


return 0;






async Task<string> BuildIdentityPackageAsync(string releaseVersion, string appOutputDirectory, string outputDirectory)
{
    string msixVersion = ToMsixVersion(releaseVersion);
    string stringsRoot = Path.GetFullPath("src/Starward/Strings");
    string screenshotPath = Path.Combine(appOutputDirectory, "Assets", "Widget", "WidgetScreenshot.png");
    string iconPath = Path.Combine(appOutputDirectory, "Assets", "icon.png");
    outputDirectory = Path.GetFullPath(outputDirectory);
    Directory.CreateDirectory(outputDirectory);

    if (!Directory.Exists(stringsRoot))
    {
        throw new Exception($"Widget string resources were not found: {stringsRoot}");
    }
    if (!File.Exists(screenshotPath))
    {
        throw new Exception($"Widget screenshot was not found: {screenshotPath}");
    }
    if (!File.Exists(iconPath))
    {
        throw new Exception($"Package icon was not found in the published app output: {iconPath}");
    }

    string[] resourceFiles = Directory.GetFiles(stringsRoot, "Resources.resw", SearchOption.AllDirectories)
                                      .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                                      .ToArray();
    if (resourceFiles.Length == 0)
    {
        throw new Exception($"No Resources.resw files were found under: {stringsRoot}");
    }

    string makePri = FindSdkTool("makepri.exe");
    string makeAppx = FindSdkTool("makeappx.exe");
    string priStage = Path.Combine(Path.GetTempPath(), "Starward.Package.Pri." + Guid.NewGuid().ToString("N"));
    string packageStage = Path.Combine(Path.GetTempPath(), "Starward.Package.Build." + Guid.NewGuid().ToString("N"));

    Console.WriteLine($"Building identity package {msixVersion}...");
    try
    {
        Directory.CreateDirectory(priStage);

        string stageAssets = Path.Combine(priStage, "Assets", "Widget");
        Directory.CreateDirectory(stageAssets);
        File.Copy(screenshotPath, Path.Combine(stageAssets, "WidgetScreenshot.png"), true);

        // Absolute .resw paths are indexed by the RESW indexer. The screenshot
        // must be relative to the index root, so it stays in the staging folder.
        string[] resfileLines = [.. resourceFiles, "Assets\\Widget\\WidgetScreenshot.png"];
        await File.WriteAllLinesAsync(Path.Combine(priStage, "resources.resfiles"), resfileLines, new UTF8Encoding(false));

        string priConfig = """
            <?xml version="1.0" encoding="utf-8"?>
            <resources targetOsVersion="10.0.0" majorVersion="1">
              <index root="\" startIndexAt="resources.resfiles">
                <default>
                  <qualifier name="Language" value="en-US" />
                  <qualifier name="Contrast" value="standard" />
                  <qualifier name="Scale" value="200" />
                  <qualifier name="HomeRegion" value="001" />
                  <qualifier name="TargetSize" value="256" />
                  <qualifier name="LayoutDirection" value="LTR" />
                  <qualifier name="DXFeatureLevel" value="DX9" />
                  <qualifier name="Configuration" value="" />
                  <qualifier name="AlternateForm" value="" />
                  <qualifier name="Platform" value="UAP" />
                </default>
                <indexer-config type="RESW" convertDotsToSlashes="true" />
                <indexer-config type="RESJSON" />
                <indexer-config type="RESFILES" qualifierDelimiter="." />
              </index>
            </resources>
            """;
        await File.WriteAllTextAsync(Path.Combine(priStage, "priconfig.xml"), priConfig, new UTF8Encoding(false));

        string priPath = Path.Combine(priStage, "resources.pri");
        await RunToolAsync(makePri, ["new", "/pr", priStage, "/cf", Path.Combine(priStage, "priconfig.xml"), "/of", priPath, "/in", "Starward", "/o"]);

        Directory.CreateDirectory(packageStage);
        File.Copy(priPath, Path.Combine(packageStage, "resources.pri"));

        // A sparse package must contain the file referenced by <Logo>; the
        // manifest icons all point at the same app icon.
        string packageAssets = Path.Combine(packageStage, "Assets");
        Directory.CreateDirectory(packageAssets);
        File.Copy(iconPath, Path.Combine(packageAssets, "icon.png"), true);

        // The package manifest is embedded in this build script.
        string manifestText = """
            <?xml version="1.0" encoding="utf-8"?>
            <Package
              xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
              xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
              xmlns:uap3="http://schemas.microsoft.com/appx/manifest/uap/windows10/3"
              xmlns:uap10="http://schemas.microsoft.com/appx/manifest/uap/windows10/10"
              xmlns:com="http://schemas.microsoft.com/appx/manifest/com/windows10"
              xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
              xmlns:desktop6="http://schemas.microsoft.com/appx/manifest/desktop/windows10/6"
              IgnorableNamespaces="uap uap3 uap10 com rescap desktop6">

              <Identity
                Name="Scighost.Starward"
                Publisher="CN=SignPath Foundation, O=SignPath Foundation, L=Lewes, S=Delaware, C=US"
                Version="1.0.0.0"
                ProcessorArchitecture="neutral" />

              <Properties>
                <DisplayName>Starward</DisplayName>
                <PublisherDisplayName>Scighost</PublisherDisplayName>
                <Logo>Assets\icon.png</Logo>
                <uap10:AllowExternalContent>true</uap10:AllowExternalContent>
                <desktop6:FileSystemWriteVirtualization>disabled</desktop6:FileSystemWriteVirtualization>
                <desktop6:RegistryWriteVirtualization>disabled</desktop6:RegistryWriteVirtualization>
              </Properties>

              <Resources>
                <Resource Language="en-US" />
                <Resource Language="de-DE" />
                <Resource Language="es-ES" />
                <Resource Language="id-ID" />
                <Resource Language="it-IT" />
                <Resource Language="ja-JP" />
                <Resource Language="ko-KR" />
                <Resource Language="ru-RU" />
                <Resource Language="th-TH" />
                <Resource Language="vi-VN" />
                <Resource Language="zh-CN" />
                <Resource Language="zh-TW" />
                <Resource Language="zh-HK" />
              </Resources>

              <Dependencies>
                <TargetDeviceFamily
                  Name="Windows.Desktop"
                  MinVersion="10.0.19041.0"
                  MaxVersionTested="10.0.26100.0" />
              </Dependencies>

              <Capabilities>
                <rescap:Capability Name="runFullTrust" />
                <rescap:Capability Name="unvirtualizedResources" />
                <Capability Name="internetClient" />
              </Capabilities>

              <Applications>
                <Application
                  Id="Starward"
                  Executable="Starward.exe"
                  uap10:TrustLevel="mediumIL"
                  uap10:RuntimeBehavior="win32App">
                  <uap:VisualElements
                    AppListEntry="none"
                    DisplayName="Starward"
                    Description="Starward"
                    BackgroundColor="transparent"
                    Square150x150Logo="Assets\icon.png"
                    Square44x44Logo="Assets\icon.png" />

                  <Extensions>
                    <com:Extension Category="windows.comServer">
                      <com:ComServer>
                        <com:ExeServer
                          Executable="Starward.exe"
                          Arguments="-WidgetComServer"
                          DisplayName="ms-resource:Resources/WidgetComServerDisplayName">
                          <com:Class
                            Id="B6F3D1E2-8A4C-4F7B-9D2E-5C1A7E9B3D60"
                            DisplayName="ms-resource:Resources/WidgetComServerDisplayName" />
                        </com:ExeServer>
                      </com:ComServer>
                    </com:Extension>

                    <uap3:Extension Category="windows.appExtension">
                      <uap3:AppExtension
                        Name="com.microsoft.windows.widgets"
                        DisplayName="ms-resource:Resources/WidgetExtensionDisplayName"
                        Id="StarwardWidgets">
                        <uap3:Properties>
                          <WidgetProvider>
                            <ProviderIcons>
                              <Icon Path="Assets\icon.png" />
                            </ProviderIcons>
                            <Activation>
                              <CreateInstance ClassId="B6F3D1E2-8A4C-4F7B-9D2E-5C1A7E9B3D60" />
                            </Activation>
                            <Definitions>
                              <Definition
                                Id="Starward_RealtimeNotes"
                                DisplayName="&#x200B;"
                                Description="&#x200B;"
                                AllowMultiple="true"
                                AdditionalInfoUri="https://starward.scighost.com">
                                <Capabilities>
                                  <Capability>
                                    <Size Name="medium" />
                                  </Capability>
                                </Capabilities>
                                <ThemeResources>
                                  <Icons>
                                    <Icon Path="Assets\icon.png" />
                                  </Icons>
                                  <Screenshots>
                                    <Screenshot Path="Assets\Widget\WidgetScreenshot.png"
                                      DisplayAltText="Starward" />
                                  </Screenshots>
                                  <DarkMode />
                                  <LightMode />
                                </ThemeResources>
                              </Definition>
                            </Definitions>
                          </WidgetProvider>
                        </uap3:Properties>
                      </uap3:AppExtension>
                    </uap3:Extension>
                  </Extensions>
                </Application>
              </Applications>
            </Package>
            """;
        var versionPattern = new Regex("(<Identity\\b[^>]*\\bVersion=\")[^\"]*(\")", RegexOptions.CultureInvariant);
        if (!versionPattern.IsMatch(manifestText))
        {
            throw new Exception("The Identity element with a Version attribute was not found in the embedded package manifest.");
        }
        manifestText = versionPattern.Replace(manifestText, match => match.Groups[1].Value + msixVersion + match.Groups[2].Value, 1);
        await File.WriteAllTextAsync(Path.Combine(packageStage, "AppxManifest.xml"), manifestText, new UTF8Encoding(false));

        string msixPath = Path.Combine(outputDirectory, "Starward.Package.msix");
        if (File.Exists(msixPath))
        {
            File.Delete(msixPath);
        }

        await RunToolAsync(makeAppx, ["pack", "/d", packageStage, "/p", msixPath, "/nv"]);
        if (!File.Exists(msixPath))
        {
            throw new Exception($"Identity package was not created: {msixPath}");
        }

        Console.WriteLine($"Identity package: {msixPath}");
        Console.WriteLine("--------------------");
        return msixPath;
    }
    finally
    {
        TryDeleteDirectory(priStage);
        TryDeleteDirectory(packageStage);
    }
}


static void TryDeleteDirectory(string path)
{
    try
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }
    }
    catch
    {
    }
}


static string FindSdkTool(string name)
{
    string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    foreach (string kitsRoot in new[]
    {
        Path.Combine(programFilesX86, "Windows Kits", "10", "bin"),
        Path.Combine(programFiles, "Windows Kits", "10", "bin"),
    })
    {
        if (!Directory.Exists(kitsRoot))
        {
            continue;
        }

        var versions = Directory.GetDirectories(kitsRoot)
                                .Select(path => (Path: path, Name: Path.GetFileName(path)))
                                .Where(x => Regex.IsMatch(x.Name, @"^\d+\.\d+\.\d+\.\d+$"))
                                .OrderByDescending(x => Version.Parse(x.Name));
        foreach (var version in versions)
        {
            foreach (string arch in new[] { "x64", "arm64" })
            {
                string candidate = Path.Combine(version.Path, arch, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
    }

    string nugetRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages", "microsoft.windows.sdk.buildtools");
    if (Directory.Exists(nugetRoot))
    {
        var versions = Directory.GetDirectories(nugetRoot)
                                .OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase);
        foreach (string version in versions)
        {
            foreach (string arch in new[] { "x64", "arm64" })
            {
                string? candidate = Directory.EnumerateFiles(version, name, SearchOption.AllDirectories)
                                             .FirstOrDefault(x => string.Equals(Path.GetFileName(Path.GetDirectoryName(x)), arch, StringComparison.OrdinalIgnoreCase));
                if (candidate is not null)
                {
                    return candidate;
                }
            }
        }
    }

    throw new Exception($"{name} was not found. Install the Windows SDK or restore Microsoft.Windows.SDK.BuildTools.");
}


static async Task RunToolAsync(string fileName, IEnumerable<string> arguments)
{
    var startInfo = new ProcessStartInfo
    {
        FileName = fileName,
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }

    using var process = Process.Start(startInfo) ?? throw new Exception($"Failed to start {fileName}.");
    Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
    Task<string> errorTask = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    string output = await outputTask;
    string error = await errorTask;
    if (process.ExitCode != 0)
    {
        throw new Exception($"{Path.GetFileName(fileName)} exited with code {process.ExitCode}.\n{output}\n{error}");
    }
}


static string ToMsixVersion(string version)
{
    string core = version.Trim();
    if (core.StartsWith("v", StringComparison.OrdinalIgnoreCase))
    {
        core = core[1..];
    }

    int separator = core.IndexOfAny(new[] { '-', '+' });
    if (separator >= 0)
    {
        core = core[..separator];
    }

    string[] parts = core.Split('.');
    if (parts.Length is < 1 or > 4)
    {
        throw new Exception($"Version '{version}' cannot be converted to a four-part MSIX version.");
    }

    List<int> values = [];
    foreach (string part in parts)
    {
        if (!int.TryParse(part, out int value) || value < 0 || value > 65535)
        {
            throw new Exception($"Version '{version}' contains an invalid MSIX version part '{part}'.");
        }
        values.Add(value);
    }

    while (values.Count < 4)
    {
        values.Add(0);
    }

    return string.Join('.', values);
}


async Task CreatePackageAsync(string version, Architecture arch, InstallType type, ReleaseInfo release_info, bool enableDiff, bool doPackage, bool doManifest)
{
    Console.WriteLine($"Creating package for ({version}, {arch}, {type})...");

    string rootPath = type is InstallType.Setup ? $"publish/{arch.ToLower()}/Starward/app-{version}/" : $"publish/{arch.ToLower()}/Starward/";

    if (type is InstallType.Setup && !File.Exists(Path.Join(rootPath, "Starward.Package.msix")))
    {
        throw new Exception($"The compiled app folder does not contain Starward.Package.msix: {rootPath}. Run the compile command again so it can build the identity package.");
    }

    // compress
    if (doPackage)
    {
        Directory.CreateDirectory("publish/release/package/");
        Directory.CreateDirectory("src/Starward.Setup/Assets/");
        var compressor = new SharpSevenZipCompressor { CompressionLevel = SharpSevenZip.CompressionLevel.Ultra };
        if (type is InstallType.Setup)
        {
            Console.WriteLine("Compressing setup package...");
            File.Copy($"publish/pub_res/Starward.Setup_{arch.ToLower()}.exe", Path.Join(rootPath, "Starward.Setup.exe"), true);
            compressor.CompressDirectory(rootPath, "src/Starward.Setup/Assets/Starward.7z");
            Console.WriteLine("Creating setup executable...");
            var p = Process.Start("dotnet", $"""
                publish src/Starward.Setup -o publish/{arch.ToLower()}-setup/ -r win-{arch.ToLower()} -p:Version={version} -p:OfflineInstaller=true
                """);
            await p.WaitForExitAsync();
            if (p.ExitCode != 0)
            {
                throw new Exception($"Publish setup exited with code {p.ExitCode}");
            }
            File.Move($"publish/{arch.ToLower()}-setup/Starward.Setup.exe", $"publish/release/package/Starward_Setup_{version}_{arch.ToLower()}.exe", true);
            File.Delete("src/Starward.Setup/Assets/Starward.7z");
            File.Delete(Path.Join(rootPath, "Starward.Setup.exe"));
        }
        else
        {
            Console.WriteLine("Compressing portable package...");
            File.Copy($"publish/pub_res/Starward_{arch.ToLower()}.exe", Path.Join(rootPath, "Starward.exe"), true);
            compressor.CompressDirectory(Path.GetDirectoryName(rootPath.TrimEnd('/', '\\'))!, $"publish/release/package/Starward_Portable_{version}_{arch.ToLower()}.7z");
        }
        Console.WriteLine("Compression completed.");
        Console.WriteLine("--------------------");
    }

    if (!doManifest)
    {
        return;
    }

    // manifest
    List<ReleaseManifest?> manifests = new();
    Directory.CreateDirectory("publish/release/file/");
    Directory.CreateDirectory("publish/release/manifest/");

    manifests.Add(await CreateManifestAsync(arch, type, rootPath, version));

    if (enableDiff)
    {
        var release = await _client.GetReleaseInfoDetailAsync(arch, type, CancellationToken.None);
        if (release is not null)
        {
            bool skipPre = false;
            int count = 0;
            manifests.Add(await CreateManifestAsync(arch, type, rootPath, version, release.Version));
            if (!release.Version.Contains("-"))
            {
                skipPre = true;
            }
            foreach (var item in release.Diffs)
            {
                if (!skipPre && item.Value.DiffVersion.Contains("-"))
                {
                    manifests.Add(await CreateManifestAsync(arch, type, rootPath, version, item.Value.DiffVersion));
                    count++;
                }
                if (!item.Value.DiffVersion.Contains("-"))
                {
                    manifests.Add(await CreateManifestAsync(arch, type, rootPath, version, item.Value.DiffVersion));
                    skipPre = true;
                    count++;
                }
                if (count >= 5)
                {
                    break;
                }
            }
        }
    }

    string packageFileName = type is InstallType.Setup ? $"Starward_Setup_{version}_{arch.ToLower()}.exe" : $"Starward_Portable_{version}_{arch.ToLower()}.7z";

    release_info.Releases.Add($"{arch}-{type}".ToLower(), new ReleaseInfoDetail
    {
        Version = version,
        Architecture = arch,
        InstallType = type,
        BuildTime = DateTimeOffset.UtcNow,
        ManifestUrl = $"{UrlPrefix}/manifest/manifest_{version.ToLower()}_{arch.ToLower()}_{type.ToLower()}.json",
        PackageUrl = $"{UrlPrefix}/package/{packageFileName}",
        PackageSize = new FileInfo($"publish/release/package/{packageFileName}").Length,
        PackageHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes($"publish/release/package/{packageFileName}"))),
        Diffs = manifests.Where(x => x?.DiffVersion != null && x.Architecture == arch && x.InstallType == type)
                         .Select(x => new ReleaseInfoDiff
                         {
                             DiffVersion = x!.DiffVersion!,
                             DiffSize = x.DiffSize,
                             ManifestUrl = $"{UrlPrefix}/manifest/manifest_{version}_{arch.ToLower()}_{type.ToLower()}_diff_{x.DiffVersion}.json",
                         })
                         .ToDictionary(x => x.DiffVersion),
        Setup = type is InstallType.Setup ? (arch is Architecture.X64 ? buildResource!.SetupX64 : buildResource!.SetupArm64) : null,
    });
}


async Task<ReleaseManifest?> CreateManifestAsync(Architecture arch, InstallType type, string rootPath, string version, string? diffVersion = null)
{
    Console.WriteLine($"Creating manifest for ({version}, {arch}, {type}, {diffVersion})...");
    ReleaseManifest manifest = new()
    {
        Architecture = arch,
        InstallType = type,
        Version = version,
        UrlPrefix = $"{UrlPrefix}/file/",
        Files = [],
    };
    ReleaseManifest? oldManifest = null;
    if (!string.IsNullOrWhiteSpace(diffVersion))
    {
        Console.WriteLine($"Getting diff manifest for version {diffVersion}...");
        oldManifest = await _client.GetManifestAsync(diffVersion, arch, type, CancellationToken.None);
        if (oldManifest is null)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"Warning: No manifest found for diff version {diffVersion}, skipping diff.");
            Console.ResetColor();
            Console.WriteLine("--------------------");
            return null;
        }
    }

    string[] files = Directory.GetFiles(rootPath, "*", SearchOption.AllDirectories);
    Console.WriteLine($"Found {files.Length} files to pack.");
    foreach (var item in files)
    {
        manifest.Files.Add(new ReleaseFile
        {
            Path = Path.GetRelativePath(rootPath, item),
        });
    }

    Console.ForegroundColor = ConsoleColor.DarkGray;
    await Parallel.ForEachAsync(manifest.Files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(8, Environment.ProcessorCount * 2) }, async (item, _) =>
    {
        string file = Path.Join(rootPath, item.Path);
        string xxhash;
        string sha256;
        string compressedHash;
        string id;
        string idPath;
        if (!_hashCache.TryGetValue(file, out var cachedHash))
        {
            byte[] bytes = await File.ReadAllBytesAsync(file);
            sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            xxhash = Convert.ToHexStringLower(XxHash3.Hash(bytes));
            id = $"{xxhash}_{sha256}";
            idPath = Path.Join("publish/release/file/", id);
            byte[] zstdBytes;
            using (var ms = new MemoryStream())
            {
                using (var zstd = new ZstandardStream(ms, new ZstandardCompressionOptions { Quality = 17 }, leaveOpen: true))
                {
                    await zstd.WriteAsync(bytes);
                }
                zstdBytes = ms.ToArray();
            }
            try
            {
                await File.WriteAllBytesAsync(idPath, zstdBytes);
            }
            catch
            {
                await Task.Delay(3000);
                await File.WriteAllBytesAsync(idPath, zstdBytes);
            }
            compressedHash = Convert.ToHexStringLower(SHA256.HashData(zstdBytes));
            _hashCache[file] = (xxhash, sha256, compressedHash);
        }
        else
        {
            xxhash = cachedHash.XXHash;
            sha256 = cachedHash.SHA256;
            compressedHash = cachedHash.CompressedHash;
            id = $"{xxhash}_{sha256}";
            idPath = Path.Join("publish/release/file/", id);
        }

        item.Id = id;
        item.Size = new FileInfo(file).Length;
        item.CompressedSize = new FileInfo(idPath).Length;
        item.Hash = sha256;
        item.CompressedHash = compressedHash;

        // diff
        if (oldManifest is not null)
        {
            if (oldManifest.Files.FirstOrDefault(x => x.Size == item.Size && string.Equals(x.Hash, item.Hash, StringComparison.OrdinalIgnoreCase)) is ReleaseFile oldItem)
            {
                item.Patch = new ReleaseFilePatch
                {
                    OldPath = oldItem.Path,
                    OldFileSize = oldItem.Size,
                    OldFileHash = oldItem.Hash,
                };
            }
            else if (MatchDiffFile(item.Path, oldManifest.Files) is ReleaseFile oldItem2)
            {
                string oldFilePath = Path.Join("publish/temp/", oldItem2.Id);
                await _client.DownloadZstdFileAndCheckHashAsync(oldManifest.UrlPrefix + oldItem2.Id, oldFilePath, oldItem2.Hash);
                string diffPath = Path.Combine("publish/temp/", $"diff_{item.Id}_{oldItem2.Id}");
                if (!File.Exists(diffPath))
                {
                    var p = Process.Start(new ProcessStartInfo
                    {
                        FileName = hdiffz,
                        Arguments = $"""
                        "{oldFilePath}" "{file}" "{diffPath}" -c-zstd-17
                        """,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    });
                    if (p is not null)
                    {
                        await p.WaitForExitAsync();
                        if (p.ExitCode != 0)
                        {
                            throw new Exception($"hdiffz exited with code {p.ExitCode}: {p.StandardError.ReadToEnd()}");
                        }
                    }
                }
                if (File.Exists(diffPath))
                {
                    long diffSize = new FileInfo(diffPath).Length;
                    item.Patch = new ReleaseFilePatch
                    {
                        Id = diffPath,
                        OldPath = oldItem2.Path,
                        OldFileSize = oldItem2.Size,
                        OldFileHash = oldItem2.Hash,
                        PatchSize = diffSize,
                        Length = diffSize,
                    };
                    // File.Move(diffPath, Path.Join("publish/release/file/", item.Patch.Id), true);
                }
            }
        }

    });

    manifest.FileCount = manifest.Files.Count;
    manifest.Size = manifest.Files.Sum(f => f.Size);
    manifest.CompressedSize = manifest.Files.Sum(f => f.CompressedSize);
    if (oldManifest is not null)
    {
        manifest.DiffVersion = oldManifest.Version;
        if (type is InstallType.Setup)
        {
            manifest.DeleteFiles = oldManifest.Files.Select(x => x.Path).Except(manifest.Files.Select(f => f.Path)).ToList();
        }


        var packages = PackDiffFiles(manifest.Files);

        foreach (var package in packages)
        {
            using var ms = new MemoryStream(package.Size > int.MaxValue ? 0 : (int)package.Size);
            long offset = 0;
            foreach (var file in package.Files)
            {
                string diffFilePath = file.Patch!.Id!; // 原id是路径
                byte[] diffBytes = await File.ReadAllBytesAsync(diffFilePath);
                file.Patch.Offset = offset;
                file.Patch.Length = diffBytes.Length;
                ms.Write(diffBytes);
                offset += diffBytes.Length;
            }

            byte[] packageBytes = ms.ToArray();
            string packageSha256 = Convert.ToHexStringLower(SHA256.HashData(packageBytes));
            string packageId = $"{Convert.ToHexStringLower(XxHash3.Hash(packageBytes))}_{packageSha256}";
            string packagePath = Path.Join("publish/release/file/", packageId);
            await File.WriteAllBytesAsync(packagePath, packageBytes);

            foreach (var file in package.Files)
            {
                file.Patch!.Id = packageId;
                file.Patch.PatchSize = packageBytes.LongLength;
                file.Patch.PatchHash = packageSha256;
            }
        }

        manifest.DiffFileCount = manifest.Files.Count(f => f.Patch == null) + packages.Count;
        manifest.DiffSize = manifest.Files.Where(x => x.Patch == null).Sum(x => x.CompressedSize) + packages.Sum(p => p.Size);
    }

    byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, JsonContext.Default.ReleaseManifest);
    string manifestName = $"manifest_{version}_{arch}_{type}{(oldManifest is null ? "" : $"_diff_{oldManifest.Version}")}.json";
    await File.WriteAllBytesAsync(Path.Join("publish/release/manifest/", manifestName.ToLower()), jsonBytes);

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine($"Compressed {manifest.FileCount} files. Total size: {manifest.Size / 1024.0:N2} KB -> {manifest.CompressedSize / 1024.0:N2} KB");
    Console.ResetColor();
    Console.WriteLine("--------------------");

    return manifest;
}


static List<(List<ReleaseFile> Files, long Size)> PackDiffFiles(IEnumerable<ReleaseFile> files)
{
    const long TargetPackageSize = 2 * 1024 * 1024; // 2MB
    const long MinPackageSize = 18 * 1024 * 1024 / 10; // 1.8MB
    const long MaxPackageSize = 22 * 1024 * 1024 / 10; // 2.2MB

    List<ReleaseFile> orderedFiles = files
        .Where(x => x.Patch?.Id is not null)
        .OrderByDescending(x => x.Patch!.Length)
        .ThenBy(x => x.Path, StringComparer.Ordinal)
        .ToList();

    var oversizedPackages = new List<(List<ReleaseFile> Files, long Size)>();
    var normalFiles = new List<ReleaseFile>();
    foreach (var file in orderedFiles)
    {
        long fileSize = file.Patch!.Length;
        if (fileSize >= MaxPackageSize)
        {
            oversizedPackages.Add((new List<ReleaseFile> { file }, fileSize));
        }
        else
        {
            normalFiles.Add(file);
        }
    }

    long totalNormalSize = normalFiles.Sum(x => x.Patch!.Length);
    int initialBinCount = totalNormalSize == 0 ? 0 : (int)Math.Ceiling((double)totalNormalSize / MaxPackageSize);

    var packages = new List<(List<ReleaseFile> Files, long Size)>();
    for (int i = 0; i < initialBinCount; i++)
    {
        packages.Add((new List<ReleaseFile>(), 0));
    }

    foreach (var file in normalFiles)
    {
        long fileSize = file.Patch!.Length;

        int bestPackageIndex = -1;
        long bestDistance = long.MaxValue;
        long bestSize = long.MinValue;
        for (int i = 0; i < packages.Count; i++)
        {
            long nextSize = packages[i].Size + fileSize;
            if (nextSize > MaxPackageSize)
            {
                continue;
            }

            long distance = Math.Abs(TargetPackageSize - nextSize);
            if (distance < bestDistance || (distance == bestDistance && nextSize > bestSize))
            {
                bestDistance = distance;
                bestSize = nextSize;
                bestPackageIndex = i;
            }
        }

        if (bestPackageIndex >= 0)
        {
            packages[bestPackageIndex].Files.Add(file);
            packages[bestPackageIndex] = (packages[bestPackageIndex].Files, packages[bestPackageIndex].Size + fileSize);
        }
        else
        {
            packages.Add((new List<ReleaseFile> { file }, fileSize));
        }
    }

    MergeUndersizedPackages(packages, MinPackageSize, TargetPackageSize, MaxPackageSize);
    packages.AddRange(oversizedPackages);
    packages.RemoveAll(static x => x.Files.Count == 0);
    return packages;
}


static void MergeUndersizedPackages(List<(List<ReleaseFile> Files, long Size)> packages, long minPackageSize, long targetPackageSize, long maxPackageSize)
{
    while (true)
    {
        int undersizedIndex = -1;
        long undersizedSize = long.MaxValue;
        for (int i = 0; i < packages.Count; i++)
        {
            if (packages[i].Size < minPackageSize && packages[i].Size < undersizedSize)
            {
                undersizedIndex = i;
                undersizedSize = packages[i].Size;
            }
        }

        if (undersizedIndex < 0)
        {
            return;
        }

        int mergeIndex = -1;
        long bestDistance = long.MaxValue;
        long bestMergedSize = long.MinValue;
        for (int i = 0; i < packages.Count; i++)
        {
            if (i == undersizedIndex)
            {
                continue;
            }

            long mergedSize = packages[i].Size + undersizedSize;
            if (mergedSize > maxPackageSize)
            {
                continue;
            }

            long distance = Math.Abs(targetPackageSize - mergedSize);
            if (distance < bestDistance || (distance == bestDistance && mergedSize > bestMergedSize))
            {
                bestDistance = distance;
                bestMergedSize = mergedSize;
                mergeIndex = i;
            }
        }

        if (mergeIndex < 0)
        {
            if (!TryBorrowForUndersizedPackage(packages, undersizedIndex, minPackageSize, targetPackageSize, maxPackageSize))
            {
                return;
            }
            continue;
        }

        packages[mergeIndex].Files.AddRange(packages[undersizedIndex].Files);
        packages[mergeIndex] = (packages[mergeIndex].Files, packages[mergeIndex].Size + packages[undersizedIndex].Size);
        packages.RemoveAt(undersizedIndex);
    }
}


static bool TryBorrowForUndersizedPackage(List<(List<ReleaseFile> Files, long Size)> packages, int undersizedIndex, long minPackageSize, long targetPackageSize, long maxPackageSize)
{
    int donorIndex = -1;
    ReleaseFile? borrowedFile = null;
    long bestScore = long.MaxValue;

    for (int i = 0; i < packages.Count; i++)
    {
        if (i == undersizedIndex || packages[i].Files.Count == 0)
        {
            continue;
        }

        foreach (var file in packages[i].Files)
        {
            long fileSize = file.Patch!.Length;
            long nextUndersized = packages[undersizedIndex].Size + fileSize;
            long nextDonor = packages[i].Size - fileSize;

            if (nextUndersized > maxPackageSize)
            {
                continue;
            }

            if (nextDonor > 0 && nextDonor < minPackageSize)
            {
                continue;
            }

            long score = Math.Abs(targetPackageSize - nextUndersized) + Math.Abs(targetPackageSize - nextDonor);
            if (score < bestScore)
            {
                bestScore = score;
                donorIndex = i;
                borrowedFile = file;
            }
        }
    }

    if (donorIndex < 0 || borrowedFile is null)
    {
        return false;
    }

    long borrowedSize = borrowedFile.Patch!.Length;
    packages[donorIndex].Files.Remove(borrowedFile);
    packages[donorIndex] = (packages[donorIndex].Files, packages[donorIndex].Size - borrowedSize);
    packages[undersizedIndex].Files.Add(borrowedFile);
    packages[undersizedIndex] = (packages[undersizedIndex].Files, packages[undersizedIndex].Size + borrowedSize);
    return true;
}


static ReleaseFile? MatchDiffFile(string newFile, List<ReleaseFile> oldFiles)
{
    var fileName = Path.GetFileName(newFile.AsSpan());
    int splitCount = newFile.AsSpan().Count(Path.DirectorySeparatorChar);
    var span = newFile.AsSpan();
    while (true)
    {
        foreach (var item in oldFiles)
        {
            var pathSpan = item.Path.AsSpan();
            if (pathSpan.EndsWith(span) && pathSpan.Count(Path.DirectorySeparatorChar) == splitCount && Path.GetFileName(pathSpan).SequenceEqual(fileName))
            {
                return item;
            }
        }
        int index = span.IndexOf(Path.DirectorySeparatorChar);
        if (index >= 0)
        {
            span = span[(index + 1)..];
        }
        else
        {
            return null;
        }
    }
}


async Task WritePartialReleaseInfoFilesAsync(string version, List<Architecture> architectures, ReleaseInfo releaseInfo)
{
    Directory.CreateDirectory("publish/release/version/");

    foreach (var arch in architectures)
    {
        string archName = arch.ToLower();
        string outputDir = Path.Join("publish/release/version", archName);
        Directory.CreateDirectory(outputDir);

        ReleaseInfo partial = new()
        {
            Version = releaseInfo.Version,
            Releases = releaseInfo.Releases
                                  .Where(x => x.Value.Architecture == arch)
                                  .ToDictionary(x => x.Key, x => x.Value),
        };

        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(partial, JsonContext.Default.ReleaseInfo);
        await File.WriteAllBytesAsync(Path.Join(outputDir, $"release_info_{version}.json"), jsonBytes);
        File.Copy(Path.Join(outputDir, $"release_info_{version}.json"), Path.Join(outputDir, version), true);
    }

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine($"Release info partial files for version {version} created successfully.");
    Console.ResetColor();
}


async Task MergeReleaseInfoFilesAsync(string version, IEnumerable<Architecture> architectures)
{
    ReleaseInfo merged = new()
    {
        Version = version,
        Releases = new(),
    };

    foreach (var arch in architectures.Distinct())
    {
        string archName = arch.ToLower();
        string inputPath = Path.Join("publish/release/version", archName, $"release_info_{version}.json");
        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException($"Release info file not found: {inputPath}");
        }

        byte[] jsonBytes = await File.ReadAllBytesAsync(inputPath);
        ReleaseInfo partial = JsonSerializer.Deserialize(jsonBytes, JsonContext.Default.ReleaseInfo)
                              ?? throw new Exception($"Failed to read release info: {inputPath}");

        foreach (var item in partial.Releases)
        {
            merged.Releases[item.Key] = item.Value;
        }
    }

    Directory.CreateDirectory("publish/release/version/");
    byte[] mergedJsonBytes = JsonSerializer.SerializeToUtf8Bytes(merged, JsonContext.Default.ReleaseInfo);
    await File.WriteAllBytesAsync($"publish/release/version/release_info_{version}.json", mergedJsonBytes);
    File.Copy($"publish/release/version/release_info_{version}.json", $"publish/release/version/{version}", true);

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine($"Release info for version {version} created successfully.");
    Console.ResetColor();
}


static bool TryParseArchitecture(string value, out Architecture architecture)
{
    architecture = default;
    if (string.Equals(value, "x64", StringComparison.OrdinalIgnoreCase))
    {
        architecture = Architecture.X64;
        return true;
    }
    if (string.Equals(value, "arm64", StringComparison.OrdinalIgnoreCase))
    {
        architecture = Architecture.Arm64;
        return true;
    }
    return false;
}


public class BuildClient
{

    private readonly HttpClient _httpClient;

    private readonly ReleaseClient _releaseClient;

    private readonly ResiliencePipeline _polly;


    public BuildClient()
    {
        _httpClient = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
        };
        _httpClient.DefaultRequestHeaders.Add("User-Agent", "Starward Build Tool");
        _releaseClient = new ReleaseClient(_httpClient);

        _polly = new ResiliencePipelineBuilder().AddRetry(new RetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            BackoffType = DelayBackoffType.Linear,
        }).Build();
    }


    public async Task<BuildResource> PrepareBuildResourceAsync()
    {
        Console.WriteLine("Preparing build resources...");
        BuildResource res = await GetBuildResourceAsync();
        Directory.CreateDirectory("publish/pub_res/");
        await DownloadFileAndCheckHashAsync(res.SetupX64.Url, "publish/pub_res/Starward.Setup_x64.exe", res.SetupX64.Hash);
        await DownloadFileAndCheckHashAsync(res.SetupArm64.Url, "publish/pub_res/Starward.Setup_arm64.exe", res.SetupArm64.Hash);
        await DownloadFileAndCheckHashAsync(res.LauncherX64.Url, "publish/pub_res/Starward_x64.exe", res.LauncherX64.Hash);
        await DownloadFileAndCheckHashAsync(res.LauncherArm64.Url, "publish/pub_res/Starward_arm64.exe", res.LauncherArm64.Hash);
        return res;
    }


    private async Task<BuildResource> GetBuildResourceAsync(CancellationToken cancellation = default)
    {
        return await _httpClient.GetFromJsonAsync("https://starward-release.scighost.com/release/pub_res/pub_res.json", JsonContext.Default.BuildResource, cancellation)
               ?? throw new Exception("Failed to get build resource from server.");
    }



    public async Task DownloadFileAsync(string url, string path, CancellationToken cancellation = default)
    {
        await _polly.ExecuteAsync(async token =>
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            using var hs = await response.Content.ReadAsStreamAsync(token);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var fs = File.Create(path);
            await hs.CopyToAsync(fs, token);
        }, cancellation);
    }


    public async Task DownloadFileAndCheckHashAsync(string url, string path, string hash, CancellationToken cancellation = default)
    {
        await _polly.ExecuteAsync(async token =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var fs = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            string fileHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, cancellation));
            if (string.Equals(fileHash, hash, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            fs.Position = 0;
            using HttpResponseMessage response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            using var hs = await response.Content.ReadAsStreamAsync(token);
            await hs.CopyToAsync(fs, token);
            fs.SetLength(fs.Position);
            fs.Position = 0;
            fileHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, cancellation));
            if (!string.Equals(fileHash, hash, StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception($"Hash mismatch for downloaded file. Expected: {hash}, Actual: {fileHash}");
            }
        }, cancellation);
    }


    public async Task DownloadZstdFileAndCheckHashAsync(string url, string path, string hash, CancellationToken cancellation = default)
    {
        await _polly.ExecuteAsync(async token =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var fs = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            string fileHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, cancellation));
            if (string.Equals(fileHash, hash, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            fs.Position = 0;
            using HttpResponseMessage response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            using var hs = await response.Content.ReadAsStreamAsync(token);
            using var zstd = new ZstandardStream(hs, System.IO.Compression.CompressionMode.Decompress);
            await zstd.CopyToAsync(fs, token);
            fs.SetLength(fs.Position);
            fs.Position = 0;
            fileHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, cancellation));
            if (!string.Equals(fileHash, hash, StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception($"Hash mismatch for downloaded file. Expected: {hash}, Actual: {fileHash}");
            }
        }, cancellation);
    }


    public async Task<string> GetHdiffzAsync(CancellationToken cancellation = default)
    {
        try
        {
            Process.Start("hdiffz", "-v").WaitForExit();
            return "hdiffz";
        }
        catch { }
        string exe = "publish/hdiffpatch/windows64/hdiffz.exe";
        if (File.Exists(exe))
        {
            return exe;
        }
        Console.WriteLine("Downloading hdiffz...");
        string zip = "publish/hdiffpatch/hdiffpatch.zip";
        const string url = "https://github.com/sisong/HDiffPatch/releases/download/v4.12.2/hdiffpatch_v4.12.2_bin_windows64.zip";
        Directory.CreateDirectory("publish/hdiffpatch");
        await DownloadFileAsync(url, zip, cancellation);
        ZipFile.ExtractToDirectory(zip, "publish/hdiffpatch/");
        return exe;
    }


    public async Task<ReleaseManifest?> GetManifestAsync(string version, Architecture arch, InstallType type, CancellationToken cancellation = default)
    {
        return await _polly.ExecuteAsync(async token =>
        {
            var info = await _releaseClient.GetReleaseInfoAsync(version, token);
            if (info.TryGetReleaseInfoDetail(arch, type, out ReleaseInfoDetail? detail))
            {
                return await _releaseClient.GetReleaseManifestAsync(detail.ManifestUrl, token);
            }
            else
            {
                return null;
            }
        }, cancellation);
    }



    public async Task<ReleaseInfoDetail?> GetReleaseInfoDetailAsync(Architecture arch, InstallType type, CancellationToken cancellation = default)
    {
        return await _polly.ExecuteAsync(async token =>
        {
            var info = await _releaseClient.GetLatestReleaseInfoAsync(true, "publish", token);
            if (info.TryGetReleaseInfoDetail(arch, type, out ReleaseInfoDetail? detail))
            {
                return detail;
            }
            else
            {
                return null;
            }
        }, cancellation);
    }



}


public class BuildResource
{
    [JsonPropertyName("tag")]
    public string Tag { get; set; }

    [JsonPropertyName("launcher-x64")]
    public ReleaseSetup LauncherX64 { get; set; }

    [JsonPropertyName("launcher-arm64")]
    public ReleaseSetup LauncherArm64 { get; set; }

    [JsonPropertyName("setup-x64")]
    public ReleaseSetup SetupX64 { get; set; }

    [JsonPropertyName("setup-arm64")]
    public ReleaseSetup SetupArm64 { get; set; }
}


public static class Extension
{
    public static string ToLower(this Enum @enum) => @enum.ToString().ToLower();


    public static async Task EnsureExitSuccessAsync(this Process process)
    {
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new Exception($"Process exited with code {process.ExitCode}");
        }
    }
}


[JsonSerializable(typeof(BuildResource))]
[JsonSerializable(typeof(ReleaseInfo))]
[JsonSerializable(typeof(ReleaseManifest))]
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
public partial class JsonContext : JsonSerializerContext { }

