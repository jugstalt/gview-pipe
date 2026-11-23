# gView-GIS-Plugin

Das Plugin `gView.Pipe.Plugins.Gis` bringt die Nodes **Read Features**, **Write Features**, **Feature Class** und **Copy Feature Class**, die räumlichen Nodes **Geometry**, **Spatial Aggregate** und **Spatial Join** und den Credential-Typ **gView Datasource**. Sie lesen und schreiben Geodaten über gView GIS: PostGIS, SQL-Server-Geometrie, SDE, GeoPackage, Shape-Dateien und gView-Feature-Datenbanken. Ein Feature wandert als GeoJSON-Item.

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

Um die Struktur beim Kopieren zu ändern, setze bei Create **Additional fields** (ein Array wie `[{ "name": "status", "type": "text", "size": 20 }]`; Typen `boolean`, `smallInteger`, `integer`, `bigInteger`, `float`, `double`, `text`, `date`, `guid`, `binary`) und **Exclude fields** (Namen, durch Komma getrennt). Ein Feld, das es im Schema schon gibt, ist ein Fehler. Die neuen Felder bleiben leer; Vorgabewerte gibt es nicht.

Anlegen, Ersetzen, Leeren und Löschen gehen nur, wenn im Credential **Allow schema changes** eingeschaltet ist. Die Vorgabe ist aus: Schalte es für Testdatenbanken ein, nicht für produktive Daten. Lesen und Schreiben einzelner Features mit Read Features und Write Features braucht es nicht.

Einzelheiten der neuen Featureclass bestimmt das Ziel: eigene ID- und Geometriespalten (bei PostGIS zum Beispiel `gid` und `the_geom`) und die Groß- und Kleinschreibung der Namen. Create gibt das Schema aus, wie es angelegt wurde. Kann das gView-Plugin einer Datenquelle keine Featureclasses anlegen, gibt es einen Fehler.

## Copy Feature Class

**Copy Feature Class** kopiert eine Featureclass mit Schema und Features von einer Datenquelle in dieselbe oder eine andere. Die Features gehen innerhalb von gView in Batches von der Quelle zum Ziel und laufen nie als Items durch den Workflow, deshalb eignet der Node sich für Mengen weit über dem, wofür Items gedacht sind. Die Ausgabe ist ein Item mit `source`, `target`, `copied` und `seconds`.

- *Mode*: **Create** (bricht ab, wenn das Ziel existiert), **Append** (ergänzt ein vorhandenes Ziel; Felder, die es nicht hat, fallen weg) oder **Replace** (löscht das Ziel und legt es neu an). Create und Replace brauchen **Allow schema changes** im Credential des Ziels.
- *Where* und *Spatial filter* wählen die Features zum Kopieren, wie bei Read Features. *Additional fields* und *Exclude fields* ändern das Schema des Ziels wie bei Feature Class.
- Die Geometrien werden ins Koordinatensystem des Ziels projiziert (*Target SRS*, sonst das der Quelle).
- Quelle und Ziel dürfen nicht dieselbe Featureclass derselben Datenquelle sein.

## Lesen und Schreiben

Die Featureclass von Read Features, Write Features und Copy Feature Class ist eine **Auswahlliste** der gewählten Datenquelle. Bleibt die Liste leer, ist die Datenquelle vom Pipe-Server aus nicht erreichbar; prüfe das Credential. Eine Auswahlliste nimmt keine Ausdrücke, die Featureclass dieser Nodes steht also fest im Workflow.

**Read Features** hat neben den Filtern diese Optionen:

- *Output*: **Features**, **Distinct values** (ein Item je Kombination der *Fields*, ohne Geometrie, zum Beispiel eine Liste von Abgängen) oder **Count** (ein Item `{ featureClass, count }`).
- *Order by*: Felder mit `asc` oder `desc`, zum Beispiel `voltage desc, line_id`; *Offset* mit *Limit* liest seitenweise. Nicht jede Datenquelle sortiert oder überspringt: Shape-Dateien tun es nicht.
- *Filter geometry* ist eine GeoJSON-Geometrie oder ein Feature, oder eine Bounding Box `[minx, miny, maxx, maxy]`.

**Write Features** hat diese Optionen:

- *Write fields* begrenzt die geschriebenen Felder (durch Komma getrennt, zum Beispiel `status`); andere Properties des Items bleiben draußen. *Write geometry* ist **If present**, **Never** (nur Attribute) oder **Always** (ein Item ohne Geometrie lässt sich nicht schreiben). *Key field* nennt das Feld, das ein Feature kennzeichnet, mit seinem Wert in den Properties des Items; leer, `id` oder das ID-Feld der Featureclass (zum Beispiel `FDB_OID`) nimmt die Objekt-ID aus dem `id` des Items, das Read Features setzt, sodass im Workflow gelesene und geänderte Features über ihre Objekt-ID aktualisiert werden. Ein Update ändert nichts, was es nicht bekommt: Mit `status` und ohne Geometrie ändert sich nur dieses Feld.
- *Field mapping* benennt Properties unterwegs um: Feld der Featureclass → Property des Items. *Unknown properties* ignoriert Properties, für die die Featureclass kein Feld hat (das Log nennt sie einmal pro Lauf), oder macht sie zum Fehler.
- *On error*: **Stop** lässt den Node beim ersten Item scheitern, das sich nicht schreiben lässt; vorher geschriebene Batches bleiben geschrieben, weil gView keine Transaktion über mehrere Aufrufe kennt. **Skip item** gibt dem Node einen Ausgang **Error** mit den gescheiterten Items und `error.message` und schreibt die übrigen; ein gescheiterter Batch wird noch einmal Item für Item geschrieben.

## Räumliche Operationen

**Geometry** ändert jedes Item (Buffer, Parallelkurve, Glätten, Punkt bei Abstand, Schwerpunkt, Hülle, Vereinfachen, Reparieren, Verdichten, Fläche und Länge), **Spatial Aggregate** berechnet aus allen Items zusammen (Dissolve nach Feldern mit Aggregaten, Vereinigung, Voronoi, Delaunay, Hüllen, Linien zusammenfügen, Polygonize), und **Spatial Join** verbindet die Items seiner Eingänge `main` und `overlay` (Verschneiden, Ausschneiden, Differenz, Zerschneiden, Übernahme von Properties, Lage entlang einer Linie). Sie brauchen keine Datenquelle: Sie arbeiten auf den GeoJSON-Items, zum Beispiel der Ausgabe von Read Features.

- Sie rechnen in den Koordinaten der Items. Buffer, Flächen, Längen und Abstände brauchen ein projiziertes Koordinatensystem in Metern: Items mit einem geographischen `srs` wie 4326 werden abgelehnt. Lies sie mit einem *Target SRS* wie 31256.
- Items mit verschiedenem `srs` in einem Node sind ein Fehler; nichts wird still umgerechnet.
- Ein leeres Ergebnis, zum Beispiel eine Linie außerhalb des Overlays beim Ausschneiden, lässt das Item wegfallen, außer *Keep empty results* ist an.
- Die *Aggregates* von Dissolve ordnen einem Ausgabefeld eine Funktion zu: `count`, `sum(length)`, `min(…)`, `max(…)`, `avg(…)`, `first(…)`, `list(…)`. Die Funktionen lesen die Properties der Items; `id` steht für die Objekt-ID des Items (zum Beispiel `min(id)`, `list(id)`), wenn es keine Property dieses Namens gibt. Zum Zählen der Features einer Gruppe nimm `count` ohne Feld.
- *Offset curve* verschiebt eine Linie oder die Ringe eines Polygons zur Seite: Ein positiver *Distance* liegt links von der Richtung der Linie, ein negativer rechts. *Point at distance* liefert den Punkt in einem Abstand vom Anfang einer Linie oder bei einem Anteil ihrer Länge, auf Wunsch neben der Linie (*Side offset*, positiv links). *Smooth* schneidet die Ecken ab (Chaikin); jede Iteration verdoppelt die Stützpunkte.
- *Polygonize* bildet je eingeschlossener Fläche ein Polygon; Linien, die nichts einschließen, ergeben kein Polygon.
- *Voronoi*-Zellen lassen sich auf eine *Clip geometry* zuschneiden, ein Polygon oder eine Bounding Box `[minx, miny, maxx, maxy]` im `srs` der Items.
- *Cut* zerschneidet die Polygone oder Linien von `main` entlang der Linien von `overlay`, ein Item je Stück mit den Properties seines Hauptfeatures. *Locate along line* sucht zu jedem Punkt von `main` die nächste Linie von `overlay` und ergänzt `position` (Abstand vom Anfang der Linie), `fraction`, `offset` (positiv links der Linie) und `distance`, mit dem *Prefix*; der Punkt kann auf die Linie einrasten (*Point on the line*), und *Locate max distance* begrenzt die Suche.
- 3D-Koordinaten (Z) werden nicht unterstützt: Items sind 2D.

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
