# Plugins

All nodes come from plugins. The built-in nodes (`gView.Pipe.Plugins.dll`) are always part of the app. The other plugins are separate, because they bring their own dependencies or can run code:

| Plugin | Nodes | Why separate |
|---|---|---|
| `gView.Pipe.Plugins.AI` | AI | Sends data of the items to a language model (Anthropic API or Azure OpenAI). Not installing it means no data goes to a model. |
| `gView.Pipe.Plugins.AzureStorage` | Azure Blob, Azure Blob Trigger | The Azure Storage SDK. |
| `gView.Pipe.Plugins.Database` | SQL | SQL Server, PostgreSQL and SQLite drivers. |
| `gView.Pipe.Plugins.Office` | none; adds the format *Excel* to Extract from File and Convert to File | The Excel library (MiniExcel). |
| `gView.Pipe.Plugins.Scripts` | Run Script, Run Scripts Folder, Run Scripts Repo | Runs scripts on the server. Not installing it means no script execution. |
| `gView.Pipe.Plugins.Sftp` | SFTP | The SSH library (SSH.NET). |
| `gView.Pipe.Plugins.Secrets` | none; adds the secret sources Azure Key Vault and IdentityServer.NET (see [Secrets](secrets.md)) | The Azure SDK and the IdentityServer client. |

The ZIP and the Docker image contain all of them. Remove a plugin folder to switch it off.

## Folder layout

Each plugin has its own folder below `Pipe:PluginPath` (default `plugins`). The main DLL must have the name of the folder:

```
pipe\
  plugins\
    gView.Pipe.Plugins.Database\
      gView.Pipe.Plugins.Database.dll
      (its dependencies)
    gView.Pipe.Plugins.Scripts\
      gView.Pipe.Plugins.Scripts.dll
```

A plugin is loaded into its own assembly context, so its dependencies don't clash with those of the app. Restart the app after adding or removing a plugin.

## Plugins in other folders

Some plugins live in the folder of another application whose assemblies they use, e.g. the [gView GIS plugin](gview-gis.md) in the folder of a gView GIS installation. List their main DLLs with full paths in `Pipe:ExternalPlugins` of `_config/pipe.config`:

```json
"ExternalPlugins": [ "C:\\gView\\gView.Pipe.Plugins.Gis.dll" ]
```

Each is loaded into its own assembly context, like a plugin in `plugins\`, and its dependencies come from its folder. The other application must be installed on the same machine; in Docker, mount its folder into the container and list the path inside the container. A path that doesn't exist gives a warning in the log and is skipped. Restart the app after changing the list.

## Warnings while loading

The log shows a warning starting with `Plugins:` when a plugin

- was built for another version of the app's contracts (`gView.Pipe.Abstraction`): it is skipped. Install a version of the plugin that fits the app.
- was built for a newer version of the same contracts, or for a newer version of a library the app provides: it is loaded, but may fail when a node runs. Update the app or install an older plugin.

At start the log also names the version of the contracts the app provides (`Plugins: host provides gView.Pipe.Abstraction 0.1.2`) and the one each plugin was built against. The contracts have a version of their own: an update of the app keeps plugins working as long as that version stays in the same line.

## Third-party plugins

Copy the plugin folder into `plugins\`. Only install plugins from sources you trust: a plugin runs with the rights of the app and can do anything the app can do. How to write one is described in the [Developer Guide](../developer-guide/index.md).

## Workflows that use a missing plugin

The workflow still opens and the node keeps its settings, but running it fails at that node with `Unknown node type … Is the plugin installed?`. Install the plugin and the workflow works again.
