# Konfiguration

Die Einstellungen stehen in `_config/pipe.config` im Arbeitsordner der App (im Abschnitt `Pipe`, JSON mit Kommentaren). Fehlt die Datei beim Start, legt die App sie aus der Vorlage `_setup/proto/pipe.config` an; danach passt du sie an. `appsettings.json` enthält nur ASP.NET-Core-Einstellungen wie `Logging`. Umgebungsvariablen und die Kommandozeile überschreiben `pipe.config`. Die Startskripte im ZIP setzen die Ordner als Umgebungsvariablen.

Die Anmeldung hat eine eigene Datei `_config/auth.config`, die genauso aus `_setup/proto/auth.config` entsteht (siehe [Anmeldung](authentication.md)).

Im Docker-Image ist `/app/_config` ein Volume, damit die Dateien Updates überstehen.

## Konfiguration über Updates behalten

Die Variable `PIPE_CONFIG_PATH` verlegt den Ordner `_config`. Die Startskripte und `gview-pipe-service.bat install` setzen sie auf `<root>\_config`, neben die Versionsordner. So hat jede Installation (jeder Root-Ordner) ihre eigene `pipe.config` und behält sie über Updates. Beim ersten Start legt die App sie dort aus der Vorlage an. Bearbeite `<root>\_config\pipe.config`; der Versionsordner hat kein eigenes `_config`.

## Einstellungen

| Schlüssel | Vorgabe | Bedeutung |
|---|---|---|
| `Pipe:DataPath` | `data` | Ordner für `workflows/`, `groups.json`, `executions/`, `credentials/` und die Data-Protection-`keys/`. |
| `Pipe:DocsPath` | `docs` | Ordner mit der gebauten Dokumentation, die unter `/docs` ausgeliefert wird. ZIP und Docker-Image enthalten sie. Ohne ihn führen die Docs-Links zur öffentlichen Dokumentation. |
| `Pipe:DocsUrl` | | Adresse, auf die die Docs-Links und die ?-Buttons der Oberfläche zeigen. Standard: `/docs`, wenn die gebaute Dokumentation da ist, sonst https://docs.gviewonline.com/other/gview-pipe/. |
| `Pipe:Map:Basemaps` | keine | Hintergrundkarten der Ansicht Map der Item-Tabs, je `{ "Name", "Url", "Attribution", "MaxZoom" }` mit einer XYZ-Vorlage; die erste wird standardmäßig gezeigt. Keine: Die Features werden auf einem schlichten Hintergrund gezeichnet. Siehe [Hintergrundkarten der Karte](#hintergrundkarten-der-karte). |
| `Pipe:Map:MaxFeatures` | `5000` | Höchstzahl der Features, die eine Karte zeichnet. |
| `Pipe:PluginPath` | `plugins` | Ordner mit externen Plugins, je Plugin ein Unterordner: `plugins/<Name>/<Name>.dll`. |
| `Pipe:ExternalPlugins` | | Volle Pfade von Plugin-DLLs in anderen Ordnern, zum Beispiel in einer gView-GIS-Installation; siehe [Plugins](plugins.md#plugins-in-anderen-ordnern). |
| `Pipe:FileRoots` | `files` → `files` | Ordner, die Read File und Write File benutzen dürfen, nach Namen. Außerhalb davon ist nichts erreichbar. |
| `Pipe:Scripts:ScriptRoots` | `scripts` → `scripts` | Skriptordner für die Skript-Nodes, nach Namen (siehe [Skripte ausführen](scripts.md)). |
| `Pipe:Scripts:GitServers` | keine | Git-Server für Run Scripts Repo. |
| `Pipe:Scripts:RepositoriesPath` | `data/script-repos` | Wohin Repositories für einen Lauf geklont werden. |
| `Pipe:Scripts:Interpreters` | keine | Interpreter je Dateiendung, zum Beispiel `.py` → `C:\Python313\python.exe`. |
| `Pipe:Scripts:GitPath` | `git` | Die git-Kommandozeile. |
| `Pipe:Scripts:CodeTimeoutSeconds` | `300` | Wie lange ein Code-Node laufen darf, z. B. *All items* über viele Features. Ausdrücke werden nach einer Sekunde abgebrochen. |
| `Pipe:Scripts:CodeMemoryLimitMegabytes` | `0` | Megabytes, die ein Code-Node anlegen darf; `0` heißt ohne Grenze. Gezählt wird aller Speicher, den das Skript anlegt, nicht was es hält: *All items* über 100 000 Features legt leicht ein Gigabyte an. Ausdrücke behalten ihre eigenen 64 MB. Siehe [Viele Items](../user-guide/expressions.md#viele-items). |
| `Pipe:Scripts:ManyEvaluationsWarning` | `10000` | Ein Node-Lauf, der mehr Ausdrücke als JavaScript auswertet, schreibt eine Warnung in sein Log; `0` schaltet sie ab. |
| `Pipe:Environment` | `DEFAULT` | Das Environment, in dem diese Instanz läuft. |
| `Pipe:Environments` | `TEST`, `STAGE`, `PROD` | Environments, die Gruppen und Workflows neben `DEFAULT` wählen können. |
| `Pipe:Variables` | keine | Instanz-Variablen je Environment. |
| `Pipe:SecretVariables` | keine | Namen von Instanz-Variablen, die in Logs und Skriptausgaben maskiert werden. |
| `Pipe:ErrorWorkflowId` | keine | Id des [Fehler-Workflows](../user-guide/notifications.md) für alle Workflows, deren Gruppe und Workflow keinen festlegen, zum Beispiel `error-mail`. |
| `Pipe:PublicUrl` | keine | Adresse, unter der Benutzer die App öffnen, zum Beispiel `https://pipe.example.com`. Fehler-Workflows bekommen einen Link zum fehlgeschlagenen Lauf (`execution.url`). |
| `Pipe:ExecutionRetention` | `50` | Executions, die je Workflow behalten werden. Ein Workflow kann einen eigenen Wert setzen. |
| `Pipe:ExecutionRetentionDays` | `0` | Tage, die Executions behalten werden; `0` bedeutet keine Grenze. Ein Workflow kann einen eigenen Wert setzen. Ältere Executions werden einmal am Tag und nach jedem Lauf gelöscht. |
| `Pipe:Executions:MaxSavedItems` | `1000` | Items, die eine Execution pro Node und Port behält; der Rest wird nur gezählt. Ein Workflow kann einen eigenen Wert setzen. |
| `Pipe:Executions:MaxSavedMegabytes` | `20` | Megabyte Item-JSON, die eine Execution pro Node und Port behält. Ein Workflow kann einen eigenen Wert setzen. |
| `Pipe:TempPath` | Temp-Ordner des Systems | Wo Läufe große Binärdaten und die Dateien von [Record-Sets](../user-guide/expressions.md#record-sets) ablegen, in `gview-pipe/<Lauf>`. Ein Lauf löscht seinen Ordner, wenn er endet; Ordner von Läufen, die der Dienst nicht beendet hat, werden beim nächsten Start und stündlich gelöscht. Braucht Platz für die Binärdaten aller laufenden Ausführungen. |
| `Pipe:BinaryMemoryThreshold` | `1048576` | Bytes, bis zu denen eine Binärdatei eines Laufs im Speicher bleibt; größere kommen nach `Pipe:TempPath`. |
| `Pipe:WorkflowVersions` | `50` | Gespeicherte [Versionen](operations.md#workflow-versionen) pro Workflow; `0` behält keine. |
| `Pipe:AuditRetentionDays` | `365` | Tage, die das [Audit-Log](operations.md#audit-log) behalten wird, in ganzen Monaten; `0` bedeutet keine Grenze. |

Relative Pfade gelten relativ zum Arbeitsordner der App.

Beispiel (`_config/pipe.config`):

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

Ein Workflow nennt den Ordner (`import`) und einen Pfad darin. Er kann den Ordner nicht verlassen.

## Hintergrundkarten der Karte

Die Ansicht **Map** der Item-Tabs ([Editor](../user-guide/editor.md#run)) zeichnet Features auf einem schlichten Hintergrund, weil Pipe keine Anfrage an einen Kachelserver schickt, solange du keinen wählst: Der Browser jedes Bearbeiters würde ihn nach Kacheln des Gebiets fragen, das die Daten abdecken. Für eine Hintergrundkarte trage eine oder mehrere in `_config/pipe.config` ein:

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

- `Url` ist eine XYZ-Vorlage in Web Mercator mit `{z}`, `{x}`, `{y}` und optional `{s}`, dessen Werte in `Subdomains` stehen (zum Beispiel `"abc"`). Ein Kachel-Cache von gView Server geht auch.
- `Attribution` steht in der Ecke der Karte; HTML ist erlaubt. Gib an, was der Anbieter verlangt.
- Prüfe die Nutzungsbedingungen des Anbieters. Die Kachelserver von OpenStreetMap sind für geringe Nutzung gedacht und verlangen für mehr einen eigenen Server oder einen kommerziellen Anbieter.

## Environments und Variablen

Jede Instanz läuft in einem **Environment**: ein Testserver in `TEST`, der Produktionsserver in `PROD`. Gruppen und Workflows erben es, wenn sie kein eigenes setzen, siehe [Variablen und Environments](../user-guide/variables.md). Anwender können das Environment der Instanz in der App nicht ändern.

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

Variablen der Konfiguration sind die unterste Ebene. Werte, die auf der Seite **Variables** der App eingetragen werden, gewinnen je Environment gegen sie. Die App speichert sie in `variables.json` im Datenordner; geheime Werte werden mit den Schlüsseln in `keys/` verschlüsselt. Geheime Werte von Gruppen und Workflows werden genauso verschlüsselt, eine Workflow-Datei, die in eine andere Installation kopiert wird, verliert sie also.

## Umgebungsvariablen

Für die Verschachtelung nimmst du zwei Unterstriche:

```
Pipe__DataPath=/var/lib/gview-pipe/data
Pipe__FileRoots__import=/srv/import
Pipe__Scripts__ScriptRoots__scripts=/srv/scripts
Pipe__Scripts__GitServers__company__Url=https://git.example.com
Pipe__Environment=PROD
Pipe__Variables__DATABASE_SERVER__PROD=db-prod
```

## Lauschadresse

Die Startskripte lauschen standardmäßig auf `http://localhost:5100`. Um das zu ändern, etwa für eine zweite Instanz auf demselben Rechner, setze `urls` oben in `pipe.config` (neben `Pipe`, nicht darin):

```json
{
  "urls": "http://localhost:5101",
  "Pipe": { ... }
}
```

`urls` in `pipe.config` gewinnt gegen `ASPNETCORE_URLS`; `--urls` auf der Kommandozeile gewinnt gegen beide. Der Windows-Dienst übergibt seinen Port mit `--urls` (`gview-pipe-service.bat install <name> <port>`). Das Docker-Image nutzt `http://*:8080`.

## Grenzen, die nicht in der Konfiguration stehen

Einige Optionen lassen sich nur im Code setzen (`Program.cs` des Shell), zum Beispiel wie lange ein Wait-Node höchstens wartet (eine Stunde), die JavaScript-Grenzen und die maximale Body-Größe eines Webhooks (10 MB). Frag deinen Entwickler, wenn du sie ändern willst.

Pro Workflow stellst du die **maximale Zahl gleichzeitiger Läufe** (Vorgabe 1) im Workflow-Panel des Editors ein. Weitere gleichzeitige Läufe werden übersprungen, und ein Webhook-Aufrufer bekommt `429`, sofern **Max queued runs** getriggerte Läufe nicht warten lässt.
