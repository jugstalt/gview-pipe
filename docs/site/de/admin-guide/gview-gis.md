# gView-GIS-Plugin

Das Plugin `gView.Pipe.Plugins.Gis` bringt die Nodes **Read Features**, **Write Features** und **Feature Class**, die räumlichen Nodes **Geometry**, **Spatial Aggregate** und **Spatial Join** und den Credential-Typ **gView Datasource**. Sie lesen und schreiben Geodaten über gView GIS: PostGIS, SQL-Server-Geometrie, SDE, GeoPackage, Shape-Dateien und gView-Feature-Datenbanken. Ein Feature wandert als GeoJSON-Item.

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

Datenquellen über GDAL/OGR (*Other* mit der GUID des OGR-Plugins) brauchen die GDAL-Bibliotheken wie in gView selbst: Setze `GVIEW_GDAL_PATH` für den Pipe-Prozess. Ohne die Variable zeigt das Log beim Start `GDAL 3.x Exception`; die anderen Datenquellen funktionieren trotzdem.

## Änderungen am Schema

Der Node **Feature Class** listet und beschreibt Featureclasses, legt sie an, leert und löscht sie. Ein Describe mit anschließendem Create kopiert die Struktur einer Featureclass in eine andere Datenquelle, zum Beispiel um Write Features an einer Kopie zu testen.

Anlegen, Ersetzen, Leeren und Löschen gehen nur, wenn im Credential **Allow schema changes** eingeschaltet ist. Die Vorgabe ist aus: Schalte es für Testdatenbanken ein, nicht für produktive Daten. Lesen und Schreiben einzelner Features mit Read Features und Write Features braucht es nicht.

Einzelheiten der neuen Featureclass bestimmt das Ziel: eigene ID- und Geometriespalten (bei PostGIS zum Beispiel `gid` und `the_geom`) und die Groß- und Kleinschreibung der Namen. Create gibt das Schema aus, wie es angelegt wurde. Kann das gView-Plugin einer Datenquelle keine Featureclasses anlegen, gibt es einen Fehler.

## Räumliche Operationen

**Geometry** ändert jedes Item (Buffer, Schwerpunkt, Hülle, Vereinfachen, Reparieren, Verdichten, Fläche und Länge), **Spatial Aggregate** berechnet aus allen Items zusammen (Dissolve nach Feldern mit Aggregaten, Vereinigung, Voronoi, Delaunay, Hüllen, Linien zusammenfügen), und **Spatial Join** verbindet die Items seiner Eingänge `main` und `overlay` (Verschneiden, Ausschneiden, Differenz, Übernahme von Properties). Sie brauchen keine Datenquelle: Sie arbeiten auf den GeoJSON-Items, zum Beispiel der Ausgabe von Read Features.

- Sie rechnen in den Koordinaten der Items. Buffer, Flächen, Längen und Abstände brauchen ein projiziertes Koordinatensystem in Metern: Items mit einem geographischen `srs` wie 4326 werden abgelehnt. Lies sie mit einem *Target SRS* wie 31256.
- Items mit verschiedenem `srs` in einem Node sind ein Fehler; nichts wird still umgerechnet.
- Ein leeres Ergebnis, zum Beispiel eine Linie außerhalb des Overlays beim Ausschneiden, lässt das Item wegfallen, außer *Keep empty results* ist an.
- Die *Aggregates* von Dissolve ordnen einem Ausgabefeld eine Funktion zu: `count`, `sum(length)`, `min(…)`, `max(…)`, `avg(…)`, `first(…)`, `list(…)`.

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
