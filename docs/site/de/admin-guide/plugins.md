# Plugins

Alle Nodes kommen aus Plugins. Die eingebauten Nodes (`gView.Pipe.Plugins.dll`) sind immer Teil der App. Die anderen Plugins sind getrennt, weil sie eigene Abhängigkeiten mitbringen oder Code ausführen können:

| Plugin | Nodes | Warum getrennt |
|---|---|---|
| `gView.Pipe.Plugins.AI` | AI | Schickt Daten der Items an ein Sprachmodell (Anthropic API oder Azure OpenAI). Ohne dieses Plugin gehen keine Daten an ein Modell. |
| `gView.Pipe.Plugins.AzureStorage` | Azure Blob, Azure Blob Trigger | Das Azure Storage SDK. |
| `gView.Pipe.Plugins.Database` | SQL | Treiber für SQL Server, PostgreSQL und SQLite. |
| `gView.Pipe.Plugins.Office` | keine; ergänzt das Format *Excel* in Extract from File und Convert to File | Die Excel-Bibliothek (MiniExcel). |
| `gView.Pipe.Plugins.Scripts` | Run Script, Run Scripts Folder, Run Scripts Repo | Führt Skripte auf dem Server aus. Ohne dieses Plugin gibt es keine Skriptausführung. |
| `gView.Pipe.Plugins.Sftp` | SFTP | Die SSH-Bibliothek (SSH.NET). |
| `gView.Pipe.Plugins.Secrets` | keine; ergänzt die Secret-Quellen Azure Key Vault und IdentityServer.NET (siehe [Secrets](secrets.md)) | Das Azure SDK und der IdentityServer-Client. |

ZIP und Docker-Image enthalten alle. Entferne einen Plugin-Ordner, um es abzuschalten.

## Ordnerstruktur

Jedes Plugin hat einen eigenen Ordner unterhalb von `Pipe:PluginPath` (Vorgabe `plugins`). Die Haupt-DLL muss den Namen des Ordners tragen:

```
pipe\
  plugins\
    gView.Pipe.Plugins.Database\
      gView.Pipe.Plugins.Database.dll
      (seine Abhängigkeiten)
    gView.Pipe.Plugins.Scripts\
      gView.Pipe.Plugins.Scripts.dll
```

Ein Plugin wird in einen eigenen Assembly-Kontext geladen, seine Abhängigkeiten kollidieren also nicht mit denen der App. Starte die App neu, nachdem du ein Plugin hinzugefügt oder entfernt hast.

## Plugins in anderen Ordnern

Manche Plugins liegen im Ordner einer anderen Anwendung, deren Assemblies sie benutzen, zum Beispiel das [gView-GIS-Plugin](gview-gis.md) im Ordner einer gView-GIS-Installation. Trage ihre Haupt-DLLs mit vollem Pfad in `Pipe:ExternalPlugins` von `_config/pipe.config` ein:

```json
"ExternalPlugins": [ "C:\\gView\\gView.Pipe.Plugins.Gis.dll" ]
```

Jedes wird wie ein Plugin in `plugins\` in einen eigenen Assembly-Kontext geladen, seine Abhängigkeiten kommen aus seinem Ordner. Die andere Anwendung muss auf derselben Maschine installiert sein; in Docker hängst du ihren Ordner in den Container ein und trägst den Pfad im Container ein. Ein Pfad, den es nicht gibt, ergibt eine Warnung im Log und wird übersprungen. Starte die App neu, nachdem du die Liste geändert hast.

## Warnungen beim Laden

Das Log zeigt eine Warnung, die mit `Plugins:` beginnt, wenn ein Plugin

- für eine andere Version der Verträge der App (`gView.Pipe.Abstraction`) gebaut wurde: Es wird übersprungen. Installiere eine Version des Plugins, die zur App passt.
- für eine neuere Version derselben Verträge gebaut wurde oder für eine neuere Version einer Bibliothek, die die App mitbringt: Es wird geladen, kann aber beim Ausführen eines Nodes fehlschlagen. Aktualisiere die App oder installiere ein älteres Plugin.

Beim Start nennt das Log auch die Version der Verträge, die die App mitbringt (`Plugins: host provides gView.Pipe.Abstraction 0.1.2`), und die, gegen die jedes Plugin gebaut wurde. Die Verträge haben eine eigene Version: Ein Update der App lässt Plugins weiterlaufen, solange diese Version in derselben Linie bleibt.

## Plugins von Dritten

Kopiere den Plugin-Ordner nach `plugins\`. Installiere nur Plugins aus Quellen, denen du vertraust: Ein Plugin läuft mit den Rechten der App und kann alles tun, was die App kann. Wie man eines schreibt, steht im [Entwicklerhandbuch](../developer-guide/index.md) (nur auf Englisch).

## Workflows, die ein fehlendes Plugin benutzen

Der Workflow lässt sich weiter öffnen, und der Node behält seine Einstellungen, aber der Lauf schlägt an diesem Node mit `Unknown node type … Is the plugin installed?` fehl. Installiere das Plugin, dann funktioniert der Workflow wieder.
