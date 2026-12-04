# Plugins

Built-in nodes and external nodes use the same mechanism: assemblies are scanned for `[PipeNode]` and `[PipeCredentialType]` classes.

## An external plugin project

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
    <EnableDynamicLoading>true</EnableDynamicLoading>
  </PropertyGroup>

  <ItemGroup>
    <!-- the contracts come from the host: never ship them with the plugin -->
    <PackageReference Include="gView.Pipe.Abstraction" Version="…" ExcludeAssets="runtime" />
  </ItemGroup>

</Project>
```

`gView.Pipe.Plugins.Scripts` and `gView.Pipe.Plugins.Database` in the repository are complete examples. They use a project reference with `Private="false" ExcludeAssets="runtime"`.

Build, then copy the output into `plugins/<Name>/` of the app, where `<Name>` is the name of the main assembly:

```
plugins\
  MyCompany.PipeNodes\
    MyCompany.PipeNodes.dll
    (dependencies, native libraries)
```

## How plugins are loaded

- The app folder is scanned for `gView.Pipe.Plugins*.dll` (the built-in nodes). `Pipe:PluginPath` is scanned for plugin folders. `Pipe:ExternalPlugins` lists main assemblies in any other folder.
- Each plugin folder (and each external plugin) is loaded into its **own `AssemblyLoadContext`**, with its dependencies resolved from its `deps.json`. Plugins may use different versions of a library without conflicts.
- Assemblies named `gView.Pipe.Abstraction`, `Microsoft.Extensions.*`, `Microsoft.AspNetCore.*` and `System.*` always come from the host, so the plugin and the host share the same types. Don't ship them.
- Plugins are loaded when the host configures its services, so they can register services before the container is built. Plugins can't be unloaded: restart the app after an update.
- A problem while loading gives a warning in the log that starts with `Plugins:`, and the plugin is skipped. An id used by two classes keeps the first and warns.

Workflows that use a node of a plugin that isn't installed still load, and the node's data is kept. Running such a node fails with "Unknown node type".

## A plugin inside another application

A plugin that needs much of another .NET application, e.g. the gView GIS framework with its data sources, doesn't have to copy it. Publish the plugin into that application's folder, with its `deps.json`, and list the main assembly in `Pipe:ExternalPlugins` of the host. Its dependencies, native ones included, are then resolved from that folder.

- The application must target the same .NET as the host (currently `net10.0`).
- Shared assemblies (`System.*`, `Microsoft.Extensions.*`, …) still come from the host. When the plugin references one in a higher version than the host has, the host warns: such a plugin may fail with `MissingMethodException` at run time.
- Code of the other application that looks for its files relative to the entry assembly (`Assembly.GetEntryAssembly()`) or loads assemblies with `Assembly.LoadFrom` finds the host's folder and the default load context. Initialize it from your `IPipePluginStartup` with the folder of your own assembly, and load further assemblies into `AssemblyLoadContext.GetLoadContext(typeof(MyPluginStartup).Assembly)`.

## Versions of gView.Pipe.Abstraction

The host provides its own `gView.Pipe.Abstraction`. When loading a plugin it compares the version the plugin was built against with its own:

| Plugin built against | Result |
|---|---|
| the host's version or an older one of the same major | loaded |
| a newer one of the same major | loaded with a warning; contracts the host lacks fail at run time |
| another major | skipped with a warning |

While the version starts with `0.`, the minor counts as the major: a plugin built against `0.2.x` doesn't load in a host with `0.1.x`, and the other way round. Within a major, contracts are only added to.

The Abstraction has a version of its own, apart from the version of the app: a new release of the app doesn't change the line plugins are checked against. The log names both at start (`Plugins: host provides gView.Pipe.Abstraction 0.1.2`, and for each plugin the version it was built against).

### Changing a contract

The public API of the Abstraction is recorded in `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` next to its project file. A public type or member that isn't listed there, or one that is listed but gone, breaks the build; the IDE offers to add the line.

| Change | Version (while `0.x`) |
|---|---|
| a new type or member | the patch, e.g. `0.1.1` → `0.1.2` |
| a member changed or removed | the minor, e.g. `0.1.2` → `0.2.0`: a new line, plugins must be rebuilt |

The version is the `<Version>` in `src/gView.Pipe.Abstraction/gView.Pipe.Abstraction.csproj`; `PipeApiShippedVersion` there is the version `PublicAPI.Shipped.txt` describes. A test checks that the two fit the unshipped lines. Shipping a version moves the lines of `PublicAPI.Unshipped.txt` into `PublicAPI.Shipped.txt` and sets `PipeApiShippedVersion`, in one commit.

### The package

The package isn't on nuget.org yet. `./build.cmd PackAbstraction` writes `artifacts/packages/gView.Pipe.Abstraction.<version>.nupkg`; a plugin in another repository, e.g. the gView GIS plugin, restores it from there.

## Services and options

Implement `IPipePluginStartup` (public, parameterless constructor) to register services:

```csharp
public sealed class MyPluginStartup : IPipePluginStartup
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddOptions<MyOptions>().Configure<IServiceProvider>((options, provider) =>
        {
            if (provider.GetService<IConfiguration>() is { } configuration)
            {
                configuration.GetSection("Pipe:MyPlugin").Bind(options);
            }
        });
        services.AddHttpClient("my-plugin");
    }
}
```

Nodes get services through their constructor. Settings an administrator controls (released folders, servers) belong in options like this, never in a node parameter: that way a workflow can't widen what it is allowed to do.

## Credential types

A credential type is a POCO with `[PipeCredentialType]`; its properties are the fields of the form:

```csharp
[PipeCredentialType("5b7f3c2a-1d4e-4f7a-9c0b-2a6d8e1f3b45", "My Service", Description = "Token and URL of My Service")]
public sealed class MyServiceCredential
{
    [Required, PipeParameter(Label = "Base URL")]
    public string Url { get; set; } = "";

    [Required, Secret, PipeParameter(Label = "Token")]
    public string Token { get; set; } = "";
}
```

A node references it with `[PipeCredential("5b7f3c2a-…")]` on a `string?` parameter and reads it with `await context.GetCredentialAsync<MyServiceCredential>(parameters.CredentialId)`. Never log secret values and never copy them into items: items end up in the execution history.

## Rules for ids

- The GUID of a node or credential type is its identity in stored workflows. **Never change it**, and don't reuse it.
- Built-in ids are listed in `PipeBuiltIn.cs` of `gView.Pipe.Plugins`.
- When a node's parameters change incompatibly, increase `Version` and add an `IPipeNodeMigration` instead of a new id.
