# Configuration

The settings are in `_config/pipe.config` in the working directory of the app (in the `Pipe` section, JSON with comments). If the file is missing at the start, the app creates it from the prototype `_setup/proto/pipe.config`; adjust it afterwards. `appsettings.json` holds only ASP.NET Core settings like `Logging`. Environment variables and the command line override `pipe.config`. The start scripts of the ZIP set the folders as environment variables.

The login has its own file `_config/auth.config`, created the same way from `_setup/proto/auth.config` (see [Authentication](authentication.md)).

In the Docker image `/app/_config` is a volume, so the files survive updates.

## Keeping the configuration over updates

The variable `PIPE_CONFIG_PATH` moves the `_config` folder. The start scripts and `gview-pipe-service.bat install` set it to `<root>\_config`, next to the version folders, so every installation (root folder) has its own `pipe.config` and keeps it over updates. On the first start the app creates it there from the prototype. Edit `<root>\_config\pipe.config`; the version folder has no `_config` of its own.

## Settings

| Key | Default | Meaning |
|---|---|---|
| `Pipe:DataPath` | `data` | Folder for `workflows/`, `groups.json`, `executions/`, `credentials/` and the Data Protection `keys/`. |
| `Pipe:DocsPath` | `docs` | Folder with the built documentation, served under `/docs`. The ZIP and the Docker image contain it. Without it the Docs links go to the public documentation. |
| `Pipe:DocsUrl` | | Address the Docs links and the ? buttons of the UI point to. Default: `/docs` when the built documentation is there, else https://docs.gviewonline.com/other/gview-pipe/. |
| `Pipe:Map:Basemaps` | none | Basemaps of the Map view of the item tabs, each `{ "Name", "Url", "Attribution", "MaxZoom" }` with an XYZ template; the first is shown by default. None: the features are drawn on a plain background. See [Basemaps of the map](#basemaps-of-the-map). |
| `Pipe:Map:MaxFeatures` | `5000` | Most features one map draws. |
| `Pipe:PluginPath` | `plugins` | Folder with external plugins, one sub folder per plugin: `plugins/<Name>/<Name>.dll`. |
| `Pipe:ExternalPlugins` | | Full paths of plugin DLLs in other folders, e.g. in a gView GIS installation; see [Plugins](plugins.md#plugins-in-other-folders). |
| `Pipe:FileRoots` | `files` → `files` | Folders that Read File and Write File may use, by name. Nothing outside them is reachable. |
| `Pipe:Scripts:ScriptRoots` | `scripts` → `scripts` | Script folders for the script nodes, by name (see [Running scripts](scripts.md)). |
| `Pipe:Scripts:GitServers` | none | Git servers for Run Scripts Repo. |
| `Pipe:Scripts:RepositoriesPath` | `data/script-repos` | Where repositories are cloned for a run. |
| `Pipe:Scripts:Interpreters` | none | Interpreter per file extension, for example `.py` → `C:\Python313\python.exe`. |
| `Pipe:Scripts:GitPath` | `git` | The git command line. |
| `Pipe:Scripts:CodeTimeoutSeconds` | `300` | How long a Code node may run, e.g. *All items* over many features. Expressions stop after one second. |
| `Pipe:Scripts:CodeMemoryLimitMegabytes` | `0` | Megabytes a Code node may allocate; `0` means no limit. It counts all memory the script allocates, not what it holds: *All items* over 100,000 features easily allocates a gigabyte. Expressions keep their own 64 MB. See [Many items](../user-guide/expressions.md#many-items). |
| `Pipe:Scripts:ManyEvaluationsWarning` | `10000` | A node run that evaluates more expressions as JavaScript writes a warning to its log; `0` switches it off. |
| `Pipe:Environment` | `DEFAULT` | The environment this instance runs in. |
| `Pipe:Environments` | `TEST`, `STAGE`, `PROD` | Environments groups and workflows can choose, besides `DEFAULT`. |
| `Pipe:Variables` | none | Instance variables per environment. |
| `Pipe:SecretVariables` | none | Names of instance variables that are masked in logs and script output. |
| `Pipe:ErrorWorkflowId` | none | Id of the [error workflow](../user-guide/notifications.md) for all workflows whose group and workflow don't set one, for example `error-mail`. |
| `Pipe:PublicUrl` | none | Address users open the app at, for example `https://pipe.example.com`. Error workflows get a link to the failed run (`execution.url`). |
| `Pipe:ExecutionRetention` | `50` | Executions kept per workflow. A workflow can set its own value. |
| `Pipe:ExecutionRetentionDays` | `0` | Days executions are kept; `0` means no limit. A workflow can set its own value. Older executions are deleted once a day and after each run. |
| `Pipe:Executions:MaxSavedItems` | `1000` | Items an execution keeps per node and port; the rest is only counted. A workflow can set its own value. |
| `Pipe:Executions:MaxSavedMegabytes` | `20` | Megabytes of item JSON an execution keeps per node and port. A workflow can set its own value. |
| `Pipe:TempPath` | system temp folder | Where runs keep large binaries and the files of [record sets](../user-guide/expressions.md#record-sets), in `gview-pipe/<run>`. A run deletes its folder when it ends; folders of runs the service didn't finish are deleted at its next start and every hour. Needs room for the binaries of all running executions. |
| `Pipe:BinaryMemoryThreshold` | `1048576` | Bytes up to which a binary of a run stays in memory; larger ones go to `Pipe:TempPath`. |
| `Pipe:WorkflowVersions` | `50` | Saved [versions](operations.md#workflow-versions) kept per workflow; `0` keeps none. |
| `Pipe:AuditRetentionDays` | `365` | Days the [audit log](operations.md#audit-log) is kept, in whole months; `0` means no limit. |

Relative paths are resolved against the working directory of the app.

Example (`_config/pipe.config`):

```json
{
  "Pipe": {
    "DataPath": "D:\\gview-pipe\\data",
    "FileRoots": {
      "import": "D:\\exchange\\import",
      "export": "D:\\exchange\\export"
    }
  }
}
```

A workflow names the folder (`import`) and a path inside it. It can't leave the folder.

## Basemaps of the map

The **Map** view of the item tabs ([Editor](../user-guide/editor.md#run)) draws features on a plain background, because Pipe sends no request to a tile server unless you choose one: the browser of every editor would ask it for tiles of the area the data covers. To show a basemap, add one or more to `_config/pipe.config`:

```json
"Pipe": {
  "Map": {
    "Basemaps": [
      { "Name": "basemap.at", "Url": "https://mapsneu.wien.gv.at/basemap/geolandbasemap/normal/google3857/{z}/{y}/{x}.png", "Attribution": "basemap.at", "MaxZoom": 19 },
      { "Name": "OpenStreetMap", "Url": "https://tile.openstreetmap.org/{z}/{x}/{y}.png", "Attribution": "&copy; OpenStreetMap contributors", "MaxZoom": 19 }
    ]
  }
}
```

- `Url` is an XYZ template in Web Mercator with `{z}`, `{x}`, `{y}` and optionally `{s}`, whose values go into `Subdomains` (e.g. `"abc"`). A tile cache of gView Server works too.
- `Attribution` is shown in the corner of the map; HTML is allowed. Give what the provider asks for.
- Check the usage policy of the provider. The tile servers of OpenStreetMap are meant for light use and ask for an own server or a commercial provider for more.

## Environments and variables

Each instance runs in one **environment**: a test server in `TEST`, the production server in `PROD`. Groups and workflows inherit it unless they set their own, see [Variables and environments](../user-guide/variables.md). Users can't change the environment of the instance in the app.

```json
{
  "Pipe": {
    "Environment": "PROD",
    "Environments": [ "TEST", "STAGE", "PROD" ],
    "Variables": {
      "DATABASE_SERVER": { "DEFAULT": "db-test", "PROD": "db-prod" },
      "DATABASE_PASSWORD": { "PROD": "..." }
    },
    "SecretVariables": [ "DATABASE_PASSWORD" ]
  }
}
```

Variables of the configuration are the lowest level. Values entered on the **Variables** page of the app win over them, per environment. The app stores those in `variables.json` in the data folder; secret values are encrypted with the keys in `keys/`. Secret values of groups and workflows are encrypted the same way, so a workflow file copied to another installation loses them.

## Environment variables

Use two underscores for the nesting:

```
Pipe__DataPath=/var/lib/gview-pipe/data
Pipe__FileRoots__import=/srv/import
Pipe__Scripts__ScriptRoots__scripts=/srv/scripts
Pipe__Scripts__GitServers__company__Url=https://git.example.com
Pipe__Environment=PROD
Pipe__Variables__DATABASE_SERVER__PROD=db-prod
```

## Listening address

The start scripts listen on `http://localhost:5100` by default. To change it, for example for a second instance on the same machine, set `urls` at the top of `pipe.config` (next to `Pipe`, not inside it):

```json
{
  "urls": "http://localhost:5101",
  "Pipe": { ... }
}
```

`urls` in `pipe.config` wins over `ASPNETCORE_URLS`; `--urls` on the command line wins over both. The Windows service passes its port with `--urls` (`gview-pipe-service.bat install <name> <port>`). The Docker image uses `http://*:8080`.

## Limits that are not in the configuration

A few options can only be set in code (`Program.cs` of the Shell), for example how long a Wait node may wait (one hour), the JavaScript limits and the maximum body size of a webhook (10 MB). Ask your developer if you need to change them.

Per workflow you can set the **maximum concurrent runs** (default 1) in the workflow panel of the editor. More runs at the same time are skipped, and a webhook caller gets `429`, unless **Max queued runs** lets triggered runs wait.
