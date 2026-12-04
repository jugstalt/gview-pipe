using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Nuke.Common;
using Nuke.Common.IO;
using Nuke.Common.Tooling;
using Nuke.Common.Tools.DotNet;

using Serilog;

// Deploy build for gView.Pipe (same structure as gview-gis)
//
//   .\build.cmd                    => Test, Compile, CleanArtifacts, Zip, Docker
//   .\build.cmd Zip                => only the ZIP files (no docker)
//   .\build.cmd Deploy --skip Test
//   .\build.cmd Zip --platform win64
//   .\build.cmd DockerPush         => also push the image to ghcr.io
//   .\build.cmd PackAbstraction    => artifacts/packages/gView.Pipe.Abstraction.<version>.nupkg (for gview-gis)
//
// Output (DeployRoot, default c:\deploy\gview-pipe):
//   download\gview-pipe-{win64|linux64}-{version}.zip
//   docker\pipe\                   docker build context
//
// ZIP structure: {version}/pipe/... (app + plugins/<Name>/) and {version}/gview-pipe.{bat|sh}.
// Same layout as gview-gis, so gView.Deploy can install it. The start scripts keep the
// runtime state in {root}/data, next to the version folders, so it survives updates.
class Build : NukeBuild
{
    public static int Main() => Execute<Build>(x => x.Deploy);

    [Parameter("Configuration to build - Default is 'Release'")]
    readonly string Configuration = "Release";

    [Parameter("Version - Default is the <Version> from Directory.Build.props")]
    string Version;

    [Parameter("Platform to build - win64, linux64 (default: both)")]
    readonly string[] Platform = { "win64", "linux64" };

    [Parameter("Deploy root - Default is c:\\deploy\\gview-pipe")]
    readonly AbsolutePath DeployRoot = (AbsolutePath)@"c:\deploy\gview-pipe";

    [Parameter("Checkout of docs-gviewonline for DocsPublish - Default is the folder docs-gviewonline next to this repository")]
    readonly string DocsRepository;

    [Parameter("Docker exe file name")]
    readonly string DockerExe = "docker";

    [Parameter("Docker registry for DockerPush")]
    readonly string DockerRegistry = "ghcr.io/jugstalt";

    const string AppName = "pipe";
    const string ZipName = "gview-pipe";
    const string DockerImage = "gview-pipe";

    static readonly RelativePath ShellProject = (RelativePath)"src/gView.Pipe.Shell/gView.Pipe.Shell.csproj";
    static readonly RelativePath AbstractionProject = (RelativePath)"src/gView.Pipe.Abstraction/gView.Pipe.Abstraction.csproj";

    // external plugins: published into plugins/<Name>/ of the app
    static readonly RelativePath[] PluginProjects =
    {
        (RelativePath)"src/gView.Pipe.Plugins.AI/gView.Pipe.Plugins.AI.csproj",
        (RelativePath)"src/gView.Pipe.Plugins.AzureStorage/gView.Pipe.Plugins.AzureStorage.csproj",
        (RelativePath)"src/gView.Pipe.Plugins.Database/gView.Pipe.Plugins.Database.csproj",
        (RelativePath)"src/gView.Pipe.Plugins.Office/gView.Pipe.Plugins.Office.csproj",
        (RelativePath)"src/gView.Pipe.Plugins.Scripts/gView.Pipe.Plugins.Scripts.csproj",
        (RelativePath)"src/gView.Pipe.Plugins.Secrets/gView.Pipe.Plugins.Secrets.csproj",
        (RelativePath)"src/gView.Pipe.Plugins.Sftp/gView.Pipe.Plugins.Sftp.csproj",
    };

    AbsolutePath AssetsDirectory => RootDirectory / "publish";
    AbsolutePath ArtifactsDirectory => RootDirectory / "artifacts";
    AbsolutePath DownloadDirectory => DeployRoot / "download";
    AbsolutePath DockerDirectory => DeployRoot / "docker";

    AbsolutePath Artifacts(string platform) => ArtifactsDirectory / AppName / platform;

    static string RuntimeIdentifier(string platform) => platform switch
    {
        "win64" => "win-x64",
        "linux64" => "linux-x64",
        _ => throw new ArgumentException($"Unknown platform '{platform}'")
    };

    protected override void OnBuildInitialized()
    {
        if (String.IsNullOrEmpty(Version))
        {
            var buildProps = (RootDirectory / "Directory.Build.props").ReadAllText();
            var match = Regex.Match(buildProps, @"<Version>\s*([^<\s]+)\s*</Version>");
            Assert.True(match.Success, "Can't read <Version> from Directory.Build.props");
            Version = match.Groups[1].Value;
        }

        foreach (var platform in Platform)
        {
            Assert.True(platform is "win64" or "linux64", $"Unknown platform '{platform}'");
        }

        Log.Information("gView.Pipe {Version} for {Platform}", Version, String.Join(", ", Platform));
    }

    Target Test => _ => _
        .Before(Compile)
        .Executes(() =>
        {
            // Microsoft.Testing.Platform (global.json): the solution is passed with --solution
            DotNetTasks.DotNet($"test --solution {RootDirectory / "gView.Pipe.slnx"} --configuration {Configuration}");
        });

    Target Compile => _ => _
        .DependsOn(Test, Docs)
        .Executes(() =>
        {
            foreach (var platform in Platform)
            {
                var artifacts = Artifacts(platform);
                var runtime = RuntimeIdentifier(platform);

                Log.Information("Compile {App} {Platform}", AppName, platform);

                artifacts.CreateOrCleanDirectory();
                // Properties/PublishProfiles/{win64|linux64}.pubxml (runtime, framework dependent)
                DotNetTasks.DotNetPublish(s => s
                    .SetProject(RootDirectory / ShellProject)
                    .SetConfiguration(Configuration)
                    .SetProperty("PublishProfile", platform)
                    .SetProperty("PublishDir", artifacts)
                    .SetProperty("PipeVersion", Version));

                // the documentation, served by the Shell under /docs (nothing to copy when the Docs target was skipped)
                CopyDirectory(ArtifactsDirectory / "docs" / "site", artifacts / "docs", overwrite: true);

                foreach (var pluginProject in PluginProjects)
                {
                    var pluginName = Path.GetFileNameWithoutExtension(pluginProject);

                    Log.Information("Compile plugin {Plugin} {Platform}", pluginName, platform);

                    // per RID, so the native libraries (SQLite, SqlClient) match the platform
                    DotNetTasks.DotNetPublish(s => s
                        .SetProject(RootDirectory / pluginProject)
                        .SetConfiguration(Configuration)
                        .SetRuntime(runtime)
                        .SetSelfContained(false)
                        .SetProperty("PipeVersion", Version)
                        .SetProperty("InstallPipePlugin", "false")
                        .SetOutput(artifacts / "plugins" / pluginName));
                }

                CheckAbstractionVersion(artifacts);
            }
        });

    // ./build.cmd PackAbstraction => artifacts/packages/gView.Pipe.Abstraction.<version>.nupkg,
    // where GViewPipePackages.props of gview-gis looks for it (ADR 0052)
    Target PackAbstraction => _ => _
        .Executes(() =>
        {
            DotNetTasks.DotNetPack(s => s
                .SetProject(RootDirectory / AbstractionProject)
                .SetConfiguration(Configuration)
                .SetOutputDirectory(ArtifactsDirectory / "packages"));

            Log.Information("gView.Pipe.Abstraction {Version} packed into {Folder}", AbstractionVersion(), ArtifactsDirectory / "packages");
        });

    // the version of the Abstraction is its own (ADR 0052): every published copy must carry the one of its project file
    void CheckAbstractionVersion(AbsolutePath artifacts)
    {
        var expected = System.Version.Parse(AbstractionVersion());
        var files = artifacts.GlobFiles("**/gView.Pipe.Abstraction.dll").ToArray();

        Assert.True(files.Length > 0, $"No gView.Pipe.Abstraction.dll in {artifacts}");

        foreach (var file in files)
        {
            var actual = System.Reflection.AssemblyName.GetAssemblyName(file).Version;
            Assert.True(actual is not null
                && actual.Major == expected.Major && actual.Minor == expected.Minor && actual.Build == expected.Build,
                $"{file} has version {actual}, the project file says {expected}");
        }

        Log.Information("gView.Pipe.Abstraction {Version} in {Count} file(s)", expected, files.Length);
    }

    string AbstractionVersion()
    {
        var project = (RootDirectory / AbstractionProject).ReadAllText();
        var match = Regex.Match(project, @"<Version>\s*([^<\s]+)\s*</Version>");
        Assert.True(match.Success, $"Can't read <Version> from {AbstractionProject}");
        return match.Groups[1].Value;
    }

    Target CleanArtifacts => _ => _
        .DependsOn(Compile)
        .Executes(() =>
        {
            foreach (var platform in Platform)
            {
                var artifacts = Artifacts(platform);

                // never deploy runtime state or developer settings
                foreach (var directory in new[] { "data", "files", "scripts", "_config" })
                {
                    (artifacts / directory).DeleteDirectory();
                }
                foreach (var file in artifacts.GlobFiles("appsettings.Development.json", "*.user"))
                {
                    file.DeleteFile();
                }

                // third party pdb files and doc xml files
                foreach (var file in artifacts.GlobFiles("**/*.pdb", "**/*.xml"))
                {
                    // the docs site keeps its own files (sitemap.xml)
                    if (!file.Name.StartsWith("gView.", StringComparison.OrdinalIgnoreCase) && !(artifacts / "docs").Contains(file))
                    {
                        file.DeleteFile();
                    }
                }
            }
        });

    Target Zip => _ => _
        .DependsOn(CleanArtifacts)
        .Executes(() =>
        {
            DownloadDirectory.CreateDirectory();

            // the ZIP files are independent => create them in parallel
            Parallel.ForEach(Platform, platform =>
            {
                var zipFile = DownloadDirectory / $"{ZipName}-{platform}-{Version}.zip";

                // ZIP content as entry path => source file (no staging copy)
                var content = new ZipContent();
                var appPrefix = $"{Version}/{AppName}/";

                content.AddDirectory(Artifacts(platform), appPrefix, overwrite: true);
                content.AddDirectory(AssetsDirectory / AppName / "override", appPrefix, overwrite: true);
                content.AddDirectory(AssetsDirectory / AppName / platform / "override", appPrefix, overwrite: true);

                // start scripts
                foreach (var script in (AssetsDirectory / AppName / platform).GlobFiles("*.bat", "*.sh"))
                {
                    content.AddFile(script, $"{Version}/{script.Name}", overwrite: true);
                }

                var stopwatch = Stopwatch.StartNew();
                zipFile.DeleteFile();
                content.WriteZip(zipFile, $"{Version}/");

                Log.Information("Zip {ZipFile} ({Seconds:0.0}s)", zipFile, stopwatch.Elapsed.TotalSeconds);
            });
        });

    Target Docker => _ => _
        .DependsOn(CleanArtifacts)
        .After(Zip)
        .OnlyWhenStatic(() => Platform.Contains("linux64"))
        .Executes(() =>
        {
            var contextDirectory = DockerDirectory / AppName;

            contextDirectory.CreateOrCleanDirectory();

            CopyDirectory(Artifacts("linux64"), contextDirectory / "app", overwrite: true);
            CopyDirectory(AssetsDirectory / AppName / "override", contextDirectory / "app", overwrite: true);
            CopyDirectory(AssetsDirectory / AppName / "docker" / "override", contextDirectory / "app", overwrite: true);
            (AssetsDirectory / AppName / "docker" / "Dockerfile").Copy(contextDirectory / "Dockerfile", ExistsPolicy.FileOverwrite);

            BuildDockerImage(DockerImage, contextDirectory);
        });

    Target DockerPush => _ => _
        .DependsOn(Docker)
        .Executes(() =>
        {
            RunDocker($"push {DockerRegistry}/{DockerImage}:{Version}");
            RunDocker($"push {DockerRegistry}/{DockerImage}:latest");
        });

    // Static documentation site (MkDocs Material, see mkdocs.yml) in artifacts/docs/site.
    // Needs Python and "pip install -r docs/requirements.txt"; without them the target is skipped.
    Target Docs => _ => _
        .Executes(() =>
        {
            // never deploy the site of an earlier build when this one is skipped or fails
            (ArtifactsDirectory / "docs").DeleteDirectory();

            var check = ProcessTasks.StartProcess("python", "-m mkdocs --version", workingDirectory: RootDirectory, logger: (_, _) => { }, timeout: 30000);
            check.WaitForExit();
            if (check.ExitCode != 0)
            {
                Log.Warning("Docs skipped: MkDocs not found. Install Python, then run: pip install -r docs/requirements.txt");
                return;
            }

            // the node reference comes from the node attributes
            DotNetTasks.DotNetRun(s => s
                .SetProjectFile(RootDirectory / "src" / "gView.Pipe.Docs" / "gView.Pipe.Docs.csproj")
                .SetConfiguration(Configuration));

            // strict: broken links fail the build; a missing German page only warns (fallback to English)
            ProcessTasks.StartProcess("python", "-m mkdocs build --strict --clean",
                    workingDirectory: RootDirectory,
                    logger: (_, text) => Log.Information(text))
                .AssertZeroExitCode();

            Log.Information("Docs site: {Site}", ArtifactsDirectory / "docs" / "site");
        });

    // Publishes the docs together with the gView docs: mirrors the site into app/other/gview-pipe of the
    // docs-gviewonline repository, whose app folder a GitHub action deploys as it is. Nothing is committed or
    // pushed here; do that in the docs-gviewonline repository.
    //   .\build.cmd DocsPublish
    //   .\build.cmd DocsPublish --docs-repository D:\github\docs-gviewonline
    Target DocsPublish => _ => _
        .DependsOn(Docs)
        .Executes(() =>
        {
            var site = ArtifactsDirectory / "docs" / "site";
            Assert.DirectoryExists(site, "The Docs target made no site (is Python with MkDocs installed? pip install -r docs/requirements.txt)");

            var repository = DocsRepository is null ? RootDirectory.Parent / "docs-gviewonline" : (AbsolutePath)DocsRepository;
            Assert.DirectoryExists(repository / "app", $"{repository} is no checkout of docs-gviewonline (no app folder); set --docs-repository");

            var target = repository / "app" / "other" / "gview-pipe";

            // mirror, not merge: renamed or removed pages must not stay behind in the deployed folder
            target.DeleteDirectory();
            CopyDirectory(site, target, overwrite: true);

            Log.Information("Docs copied to {Target}. Commit and push it in {Repository} to publish.", target, repository);
        });

    // Screenshots of the docs (docs/site/images): starts the Shell with an empty data folder and drives it with
    // Playwright. Run it after a change of the UI, then commit the images. Needs Chromium once:
    //   dotnet run --project src/gView.Pipe.Docs.Screenshots -- --install
    Target DocsScreenshots => _ => _
        .Executes(() =>
        {
            DotNetTasks.DotNetRun(s => s
                .SetProjectFile(RootDirectory / "src" / "gView.Pipe.Docs.Screenshots" / "gView.Pipe.Docs.Screenshots.csproj")
                .SetConfiguration(Configuration));
        });

    Target Deploy => _ => _
        .DependsOn(Zip, Docker);

    void BuildDockerImage(string image, AbsolutePath contextDirectory, string buildArguments = "")
    {
        Log.Information("Build docker image {Image}:{Version}", image, Version);

        RunDocker($"build -t {image}:{Version} {buildArguments} -f Dockerfile .", contextDirectory);
        RunDocker($"tag {image}:{Version} {image}:latest");
        RunDocker($"tag {image}:{Version} {DockerRegistry}/{image}:{Version}");
        RunDocker($"tag {image}:{Version} {DockerRegistry}/{image}:latest");
    }

    void RunDocker(string arguments, AbsolutePath workingDirectory = null)
    {
        ProcessTasks.StartProcess(DockerExe, arguments,
                workingDirectory: workingDirectory,
                logger: (_, text) => Log.Information(text))
            .AssertZeroExitCode();
    }

    static void CopyDirectory(AbsolutePath source, AbsolutePath target, bool overwrite)
    {
        if (!source.DirectoryExists())
        {
            return;
        }

        target.CreateDirectory();

        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var targetFile = Path.Combine(target, Path.GetRelativePath(source, file));
            if (overwrite || !File.Exists(targetFile))
            {
                File.Copy(file, targetFile, overwrite);
            }
        }
    }
}
