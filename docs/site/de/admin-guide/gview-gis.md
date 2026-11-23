# gView-GIS-Plugin

Das Plugin `gView.Pipe.Plugins.Gis` bringt die Nodes **Read Features** und **Write Features** und den Credential-Typ **gView Datasource**. Sie lesen und schreiben Geodaten über gView GIS: PostGIS, SQL-Server-Geometrie, SDE, GeoPackage, Shape-Dateien und gView-Feature-Datenbanken. Ein Feature wandert als GeoJSON-Item.

Das Plugin gehört zu gView GIS, nicht zum Pipe-Download. Es benutzt die gView-Assemblies neben sich, deshalb muss gView GIS auf derselben Maschine installiert sein.

## Installation

1. Installiere gView GIS (Server oder Web-Apps) in derselben .NET-Version wie Pipe. Der App-Ordner von beiden enthält `gView.Pipe.Plugins.Gis.dll`; in gView selbst tut sie nichts.
2. Trage die DLL in `_config/pipe.config` ein:

    ```json
    "Pipe": {
      "ExternalPlugins": [ "C:\\gView\\gView.Pipe.Plugins.Gis.dll" ]
    }
    ```

3. Starte Pipe neu. Passt das Plugin nicht, zeigt das Log Warnungen, die mit `Plugins:` beginnen (siehe [Plugins](plugins.md#warnungen-beim-laden)).

In Docker hängst du den gView-Ordner in den Container ein und trägst den Pfad im Container ein. Die gView-Images haben das Plugin in `/app`; der Ordner eines Linux-Images braucht ein Linux-Pipe, ein Windows-Ordner ein Windows-Pipe, wegen der nativen Bibliotheken.

## Datenquellen

Lege ein Credential vom Typ **gView Datasource** an: die Art der Datenquelle und den Connection String in der Form, die gView verwendet, zum Beispiel

| Typ | Connection String |
|---|---|
| PostGIS | `server=db;port=5432;database=gis;user id=pipe;password=…` |
| SQL Server (geometry), SDE | `Server=db;Database=gis;Trusted_Connection=True` |
| Shape-Dateien | der Ordner, z. B. `D:\data\shapes` |
| GeoPackage | die Datei, z. B. `D:\data\gis.gpkg` |
| gView FDB (SQLite) | `Data Source=D:\data\grid.fdb;dsname=grid` |

Der Connection String ist ein geheimes Feld: Er kann aus einer Secret-Quelle kommen (siehe [Secrets](secrets.md)).

Shape-Dateien lassen sich lesen und ergänzen, aber gView kann darin keine Features ändern oder löschen.

## Features als Items

Ein Item ist ein Feature:

```json
{ "type": "Feature", "id": 101, "geometry": { "type": "LineString", "coordinates": [[-68210.5, 214033.2], [-68180.1, 214051.9]] },
  "properties": { "line_id": "L-1", "voltage": 400 }, "srs": 31256 }
```

- `id` ist die Objekt-ID des Features.
- Die Geometrie bleibt im Koordinatensystem der Quelle; `srs` ist dessen EPSG-Code (leer, wenn gView ihn nicht kennt). Anders als bei reinem GeoJSON wird nur dann nach WGS 84 umgerechnet, wenn *Target SRS* es verlangt.
- Datumswerte werden ISO-Text, Binärfelder fallen weg.

Pipe hält Items im Speicher. Lies pro Lauf einige zehntausend Features, nicht Millionen.
