# gView-GIS-Plugin

Das Plugin `gView.Pipe.Plugins.Gis` bringt die Nodes **Read Features**, **Write Features**, **Feature Class** und **Copy Feature Class**, die räumlichen Nodes **Geometry**, **Spatial Aggregate** und **Spatial Join**, die Nodes **Geometry Fields**, **Validate Geometry** und **Check Topology**, den Node **Network Trace**, den Node **Raster Value** für Höhen und andere Rasterwerte, die Nodes **Render Map** und **Seed Tile Cache** für einen gView Server und die Credential-Typen **gView Datasource**, **gView Network**, **Raster** und **gView Server**. Sie lesen und schreiben Geodaten über gView GIS: PostGIS, SQL-Server-Geometrie, SDE, GeoPackage, Shape-Dateien, gView-Feature-Datenbanken, GML, WFS, KML und DXF. Ein Feature wandert als GeoJSON-Item.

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
| GeoJSON | die Datei oder eine URL, z. B. `D:\data\stops.geojson`; nur lesen, immer EPSG:4326, alle Felder Text |
| GML | eine GML-Datei (2.1 bis 3.2), z. B. `D:\data\parcels.gml`, oder ein Ordner davon; ein Schema (`.xsd`) daneben gibt die Feldtypen, sonst tun es die Werte |
| WFS | die URL, z. B. `https://example.com/wfs`, oder `url=https://example.com/wfs;user=pipe;password=…`; nur lesen |
| KML | eine `.kml`- oder `.kmz`-Datei, z. B. `D:\data\stops.kmz`, oder ein Ordner davon; immer EPSG:4326 |
| DXF | `path=D:\data\plan.dxf;srs=31256`, oder ein Ordner; ein DXF hat kein Koordinatensystem, `srs` gibt es ihm |

**GML** wird als Strom gelesen, auch große Dateien, GML 2.1, 3.1 und 3.2, mehrere Feature-Typen in einer Datei (jeder eine Featureclass). Ohne Schema werden die Feldtypen aus den ersten 1.000 Features geraten, wie bei Write Features. Koordinaten in einem URN-srs wie `urn:ogc:def:crs:EPSG::4326` stehen Hochwert zuerst und werden umgedreht. Neue GML-Dateien sind GML 3.2 (Simple Features) mit ihrem Schema.

**WFS** spricht zuerst 2.0, sonst 1.1 oder 1.0; die Optionen des Connection Strings sind `url`, `version` (`2.0.0`, `1.1.0`, `1.0.0` oder `auto`), `user` und `password` (Basic), `header` (z. B. `X-Api-Key: …`) und `pagesize`. Ein Server, der blättert (WFS 2.0 *ImplementsResultPaging*), wird Seite für Seite gelesen, höchstens 10.000 Features je Seite. Der Ausschnitt und das *Where* von Read Features gehen als Filter an den Server: Vergleiche, `AND`, `OR`, `NOT`, `LIKE`, `IN`, `BETWEEN` und `IS NULL`; alles andere ist ein Fehler, statt den ganzen Feature-Typ zu lesen. Ein Server, der nicht blättert und die Antwort abschneidet, gibt eine Warnung.

**KML** und **KMZ** haben die Featureclasses `points`, `lines` und `polygons`; ein Placemark mit gemischter *MultiGeometry* ist in jeder Klasse, von der er Teile hat. Die Felder sind `name`, `description`, `folder` (die Ordner darum, z. B. `Austria/Vienna`) und die Extended Data, typisiert durch ihr *Schema* oder durch die Werte. Neue Dateien bekommen ein *Schema* mit den Feldern, und ein Feld `folder` legt die Features in Ordner.

**DXF** (ASCII, ab R12; DWG und binäres DXF werden nicht gelesen) hat die Featureclasses `points`, `lines`, `polygons` (geschlossene Polylinien, Kreise, volle Ellipsen), `texts` (TEXT und MTEXT mit `text`, `height`, `rotation`) und `inserts` (Blockreferenzen mit `block`, `rotation`, `scale_x`, `scale_y` und ihren Attributen). Alle haben `layer`, `color` (ACI, BYLAYER über den Layer aufgelöst), `linetype` und `handle`. Bögen und Bulges werden Linien mit höchstens 0,5 % des Radius Abweichung. Papierbereich und andere Objekte (SPLINE, HATCH, DIMENSION, …) werden übersprungen und gezählt. Neue Dateien sind DXF R2000: Punkte, Polylinien und jeder Ring eines Polygons als geschlossene Polylinie, der Layer aus einem Feld `layer` (sonst die Featureclass), die Farbe aus `color`.

Für Dateien, die während eines Laufs ankommen, etwa per Mail, braucht es kein Credential: siehe [Dateien als Quelle und Ziel](#dateien-als-quelle-und-ziel).

Der Connection String ist ein geheimes Feld: Er kann aus einer Secret-Quelle kommen (siehe [Secrets](secrets.md)).

Shape-Dateien lassen sich lesen und ergänzen, aber gView kann darin keine Features ändern oder löschen.

Datenquellen über GDAL/OGR (*Other* mit der GUID des OGR-Plugins) brauchen die GDAL-Bibliotheken wie in gView selbst: Setze `GVIEW_GDAL_PATH` für den Pipe-Prozess. Ohne die Variable zeigt das Log beim Start `GDAL 3.x Exception`; die anderen Datenquellen funktionieren trotzdem.

## Änderungen am Schema

Der Node **Feature Class** listet und beschreibt Featureclasses, legt sie an, leert und löscht sie und baut ihren räumlichen Index neu (siehe [Räumlicher Index](#raumlicher-index-von-gview-feature-datenbanken)). Ein Describe mit anschließendem Create kopiert die Struktur einer Featureclass in eine andere Datenquelle, zum Beispiel um Write Features an einer Kopie zu testen.

Um die Struktur beim Kopieren zu ändern, setze bei Create **Additional fields** (ein Array wie `[{ "name": "status", "type": "text", "size": 20 }]`; Typen `boolean`, `smallInteger`, `integer`, `bigInteger`, `float`, `double`, `text`, `date`, `guid`, `binary`) und **Exclude fields** (Namen, durch Komma getrennt). Ein Feld, das es im Schema schon gibt, ist ein Fehler. Die neuen Felder bleiben leer; Vorgabewerte gibt es nicht.

Anlegen, Ersetzen, Leeren und Löschen gehen nur, wenn im Credential **Allow schema changes** eingeschaltet ist. Die Vorgabe ist aus: Schalte es für Testdatenbanken ein, nicht für produktive Daten. Lesen und Schreiben einzelner Features mit Read Features und Write Features braucht es nicht.

Einzelheiten der neuen Featureclass bestimmt das Ziel: eigene ID- und Geometriespalten (bei PostGIS zum Beispiel `gid` und `the_geom`) und die Groß- und Kleinschreibung der Namen. Create gibt das Schema aus, wie es angelegt wurde. Kann das gView-Plugin einer Datenquelle keine Featureclasses anlegen, gibt es einen Fehler.

## Copy Feature Class

**Copy Feature Class** kopiert eine Featureclass mit Schema und Features von einer Datenquelle in dieselbe oder eine andere. Die Features gehen innerhalb von gView in Batches von der Quelle zum Ziel und laufen nie als Items durch den Workflow, deshalb eignet der Node sich für Mengen weit über dem, wofür Items gedacht sind. Die Ausgabe ist ein Item mit `source`, `target`, `copied` und `seconds`.

- *Mode*: **Create** (bricht ab, wenn das Ziel existiert), **Append** (ergänzt ein vorhandenes Ziel; Felder, die es nicht hat, fallen weg) oder **Replace** (löscht das Ziel und legt es neu an). Create und Replace brauchen **Allow schema changes** im Credential des Ziels.
- *Where* und *Spatial filter* wählen die Features zum Kopieren, wie bei Read Features. *Additional fields* und *Exclude fields* ändern das Schema des Ziels wie bei Feature Class.
- Die Geometrien werden ins Koordinatensystem des Ziels projiziert (*Target SRS*, sonst das der Quelle).
- Quelle und Ziel dürfen nicht dieselbe Featureclass derselben Datenquelle sein.
- Quelle und Ziel können Dateien an den Items sein, zum Beispiel um ein gezipptes Shapefile in ein GeoPackage umzuwandeln; siehe [Dateien als Quelle und Ziel](#dateien-als-quelle-und-ziel).

## Räumlicher Index von gView-Feature-Datenbanken

Eine Featureclass in einer gView-Feature-Datenbank (FDB) braucht einen räumlichen Index, sonst lesen Kartenabfragen alle ihre Features. Bei der klassischen Speicherung ist das ein BinaryTree2 mit Ausdehnung und Tiefe (Levels), bei einer nativen Speicherung der eigene Index der Datenbank (PostGIS GiST, SQL-Server-Grid, SpatiaLite- oder GeoPackage-R-Tree). Die Nodes legen ihn an und halten ihn aktuell; andere Datenquellen verwalten ihren Index selbst, für sie gelten die Einstellungen unten nicht (eine Warnung im Log sagt das, wenn sie gesetzt sind).

- **Feature Class** (Create, Create if not exists) und **Copy Feature Class** (Create, Replace) legen den Index beim Anlegen der Featureclass fest. *Index bounds* sind `[minx, miny, maxx, maxy]` im Koordinatensystem der Featureclass; leer nimmt in dieser Reihenfolge den Index einer gView-FDB-Quelle mit gleicher Speicherung und gleichem Koordinatensystem (Copy), die Ausdehnung der Quelle (Copy, gleiches Koordinatensystem), die Vorgabe des Datasets. *Index levels* 0 richtet sich nach der Zahl der Features (etwa 500 je Knoten, 8 bis 30 Levels, 62 bei SQL Server). Ohne Ausdehnung bleibt ein BinaryTree2 undefiniert, bis Features geschrieben werden.
- **Write Features** (Insert, Update, Upsert) und **Copy Feature Class** halten den Index nach dem Schreiben aktuell, wie *Spatial index* (Advanced) es sagt. **Auto** baut ihn neu, wenn die Featureclass keinen hat, etwa eine ohne Ausdehnung oder mit einer älteren Version angelegte, oder wenn neue Features außerhalb seiner Ausdehnung liegen; sonst wächst nur die Ausdehnung der Featureclass. **Always** baut jedes Mal neu, **Never** lässt nur die Ausdehnung wachsen. Ein Feature außerhalb der Ausdehnung landet trotzdem im Index, in seinem Wurzelknoten, den jede Abfrage liest: Viele davon machen Abfragen langsam.
- Die Operation **Rebuild spatial index** von **Feature Class** berechnet die Ausdehnung und ordnet jedes Feature neu ein, mit *Index bounds* und *Index levels* oder, wenn leer, aus den Daten. Sie gibt `{ name, storage, seconds, bounds, levels }` aus und braucht kein *Allow schema changes*.
- Ein Neuaufbau liest alle Features der Featureclass und zeigt seinen Fortschritt am Node. Verwende **Always** nicht in Workflows, die gleichzeitig dieselbe Featureclass schreiben: Features, die während eines Neuaufbaus geschrieben werden, können noch nach dem alten Index eingeordnet werden.
- **Create if not exists** lässt eine vorhandene Featureclass, wie sie ist, mit oder ohne Index.

## Lesen und Schreiben

Die Featureclass von Read Features, Write Features, Feature Class und Copy Feature Class (Quelle und Ziel) **schlägt** beim Tippen die Featureclasses der gewählten Datenquelle **vor**; jeder andere Name lässt sich ebenso eingeben, zum Beispiel einer, den ein Create erst anlegt. Ein Name, der nicht in der Liste steht, ist als *New* markiert. Bleibt die Liste leer, ist die Datenquelle vom Pipe-Server aus nicht erreichbar; prüfe das Credential. Die Nodes benennen sich nach Featureclass und Operation, zum Beispiel `BEN_DISSOLVED (Create if not exists)`, bis du sie umbenennst.

**Read Features** hat neben den Filtern diese Optionen:

- *Output*: **Features**, **Distinct values** (ein Item je Kombination der *Fields*, ohne Geometrie, zum Beispiel eine Liste von Abgängen), **Count** (ein Item `{ featureClass, count }`), **Record set** (ein Item, das für die Features steht, jetzt in den Temp-Ordner des Laufs gelesen) oder **Record set (read on demand)** (dasselbe, gelesen von jedem Node, der es nimmt; siehe [Record-Sets](#record-sets)).
- *Order by*: Felder mit `asc` oder `desc`, zum Beispiel `voltage desc, line_id`; *Offset* mit *Limit* liest seitenweise. Nicht jede Datenquelle sortiert oder überspringt: Shape-Dateien tun es nicht.
- *Filter geometry* ist eine GeoJSON-Geometrie oder ein Feature, oder eine Bounding Box `[minx, miny, maxx, maxy]`.

**Write Features** hat diese Optionen:

- *Write fields* begrenzt die geschriebenen Felder (durch Komma getrennt, zum Beispiel `status`); andere Properties des Items bleiben draußen. *Write geometry* ist **If present**, **Never** (nur Attribute) oder **Always** (ein Item ohne Geometrie lässt sich nicht schreiben). *Key field* nennt das Feld, das ein Feature kennzeichnet, mit seinem Wert in den Properties des Items; leer, `id` oder das ID-Feld der Featureclass (zum Beispiel `FDB_OID`) nimmt die Objekt-ID aus dem `id` des Items, das Read Features setzt, sodass im Workflow gelesene und geänderte Features über ihre Objekt-ID aktualisiert werden. Ein Update ändert nichts, was es nicht bekommt: Mit `status` und ohne Geometrie ändert sich nur dieses Feld.
- *Field mapping* benennt Properties unterwegs um: Feld der Featureclass → Property des Items. *Unknown properties* ignoriert Properties, für die die Featureclass kein Feld hat (das Log nennt sie einmal pro Lauf), oder macht sie zum Fehler.
- *On error*: **Stop** lässt den Node beim ersten Item scheitern, das sich nicht schreiben lässt; vorher geschriebene Batches bleiben geschrieben, weil gView keine Transaktion über mehrere Aufrufe kennt. **Skip item** gibt dem Node einen Ausgang **Error** mit den gescheiterten Items und `error.message` und schreibt die übrigen; ein gescheiterter Batch wird noch einmal Item für Item geschrieben.
- Der Modus **Update where** braucht keine Items: Er setzt feste *Values* (Feld → Wert, zum Beispiel `SOURCE_CLASS` → `999`) auf jedes Feature der *Where*-Klausel (zum Beispiel `SOURCE_CLASS IS NULL`; leer: alle Features). Er läuft in gView in Batches und gibt ein Item mit `updated` aus, der Anzahl der Features. Nimm ihn für einen Standardwert, bevor ein Workflow die berechneten Werte schreibt, zum Beispiel für Leitungen, die kein Abzweig erreicht (siehe [Netzwerk-Trace](#netzwerk-trace)).

Um eine Featureclass **mit einer anderen abzugleichen**, liest du beide (bei vielen Features als Record-Sets, im selben Koordinatensystem) in [Compare Datasets](../user-guide/data.md#compare-datasets): das Ziel in *Old*, die Quelle in *New*, zugeordnet über einen Schlüssel wie `line_id`. Dann schreibst du Added mit **Insert**, Changed mit **Update** und Deleted mit **Delete**. Für das Update setzt du *Key field* auf diesen Schlüssel, nicht auf die Objekt-ID: Geänderte Features kommen aus der Quelle und tragen deren Objekt-IDs. Gelöschte Features kommen aus dem Ziel, deshalb findet Delete sie über ihre Objekt-ID.

## Dateien als Quelle und Ziel

Read Features, Write Features und Copy Feature Class arbeiten auch mit **Dateien, die mit den Items reisen**, zum Beispiel einem gezippten Shapefile aus dem [Email Trigger](../user-guide/triggers.md#email-trigger), einem GeoPackage von SFTP oder einem Upload im Portal. Es braucht keinen Ordner auf dem Server und kein Credential.

- **Source File** (Read Features, Copy Feature Class) liest den Anhang *Attachment* (Vorgabe `data`) jedes Eingangs-Items, einen nach dem anderen. *Feature class* darf leer bleiben, wenn die Datei eine Featureclass hat; bei mehreren nennt der Fehler sie. Copy macht eine Kopie je Eingangs-Item.
- **Target File** (Write Features, Copy Feature Class) macht eine **neue Datei** und hängt sie als `data` an das Ausgangs-Item, unter *File name* (zum Beispiel `stops.gpkg`, Ausdrücke erlaubt); leer nimmt die Featureclass als GeoPackage. Write Features gibt ein Item `{ featureClass, written, failed, fileName }` aus, Copy sein übliches Item mit `fileName`. Eine neue Datei beginnt leer: Write Features schreibt sie mit **Insert**, Copy mit **Create** oder **Replace**.
- Write Features legt die Featureclass der neuen Datei aus den Items an: den Geometrietyp der Geometrien (Punkte und Multipunkte werden Multipunkte, andere Mischungen sind ein Fehler: trenne sie vorher, zum Beispiel mit Switch auf `$json.geometry.type`), das `srs` der Items (oder *Item SRS*) und ein Feld je Property. Bei einem Record-Set bleiben die Text- und Datumsfelder des Sets; die übrigen Typen werden aus den ersten 1.000 Features geraten: ganze Zahlen als Integer oder Big Integer, andere Zahlen als Double, `true`/`false` als Boolean, der Rest als Text mit der längsten gesehenen Länge. *Schema* (Advanced) nimmt ein Schema, wie Describe von Feature Class es liefert, und gewinnt über das Raten, zum Beispiel um einen Code `007` als Text zu behalten. Copy nimmt das Schema seiner Quelle.

Das Format kommt aus der Endung des Dateinamens oder aus *Format* (Advanced):

| Endung | Format | Lesen | Schreiben |
|---|---|---|---|
| `.gpkg` | GeoPackage | ja | ja |
| `.fdb` | gView FDB (SQLite) | ja | ja |
| `.zip` mit `.shp` | Shape-Dateien, jede `.shp` eine Featureclass | ja | ja, als ZIP mit `.shp`, `.shx`, `.dbf` |
| `.geojson`, `.json` | GeoJSON (EPSG:4326, alle Felder Text) | ja | nein: Die Items sind schon GeoJSON, nimm Convert to File |
| `.gml`, `.xml` | GML, mit oder ohne seine `.xsd` | ja, auch in einem ZIP mit der `.xsd` | ja, als ZIP mit `.gml` und `.xsd` |
| `.kml`, `.kmz` | KML (EPSG:4326) | ja | ja, als `.kml`, oder `.kmz`, wenn der Dateiname auf `.kmz` endet |
| `.dxf` | DXF (ASCII) | ja, mit *File SRS* | ja, als DXF R2000 |

Eine Datei ohne Koordinatensystem, etwa ein DXF, bekommt eines aus *File SRS* (Advanced), z. B. `31256`; 0 lässt es, wie die Datei sagt.

Ein ZIP wird zuerst entpackt: Mit `.shp`-Dateien ist es ein Shape-Ordner, mit genau einer `.gpkg`, `.fdb`, `.geojson`, `.gml`, `.kml`, `.kmz` oder `.dxf` ist es diese Datei. Einträge außerhalb des Archivs (`..`, absolute Pfade) werden abgewiesen, ebenso ein Archiv, das mehr als 4 GB oder 10.000 Einträge ergibt.

Das Plugin schreibt die Dateien in einen eigenen Ordner im Temp-Ordner des Systems, `gview-pipe-gis/<execution>/<guid>`, und löscht ihn, wenn der Node endet, auch wenn er scheitert; Ordner, die älter als einen Tag sind, löscht es beim Start. *Output* **Record set (read on demand)** gibt es für eine Datei nicht, weil sie weg ist, wenn der Node endet; **Record set** liest sie sofort.

Eine **Formatumwandlung** braucht gar keine Datenquelle, zum Beispiel ein GeoJSON aus einer API in ein GeoPackage:

1. **Read File** (oder HTTP Request) mit dem GeoJSON als Anhang `data`.
2. **Copy Feature Class**: *Source* File, *Target* File, *Target file name* `stops.gpkg`.
3. **Write File** (oder Send Email, SFTP) mit dem Anhang `data`.

Das GeoJSON-Dataset von gView hat nur Textfelder, und Copy nimmt das Schema seiner Quelle. Um Zahlen zu behalten, nimm die Features als Items aus dem JSON selbst (zum Beispiel HTTP Request und Split Out auf `features`) und schreibe sie mit Write Features (*Target* File), das die Typen aus den Werten rät.

## Räumliche Operationen

**Geometry** ändert jedes Item (Buffer, Parallelkurve, Glätten, Punkt bei Abstand, Schwerpunkt, Hülle, Vereinfachen, Reparieren, Verdichten, Löcher entfernen, Umprojizieren, Bounding Box, Einrasten am Raster, Fläche, Länge und Anzahl der Stützpunkte) oder zerlegt es in seine Teile, Stützpunkte oder Rasterzellen, **Spatial Aggregate** berechnet aus allen Items zusammen (Dissolve nach Feldern mit Aggregaten, Vereinigung, Voronoi, Delaunay, Hüllen, Linien zusammenfügen, Polygonize, Linien verknoten, gemeinsames Einrasten, Überlagerung aller Flächen), und **Spatial Join** verbindet die Items seiner Eingänge `main` und `overlay` (Verschneiden, Ausschneiden, Differenz, Zerschneiden, Übernahme von Properties, Lage entlang einer Linie, Einrasten). Sie brauchen keine Datenquelle: Sie arbeiten auf den GeoJSON-Items, zum Beispiel der Ausgabe von Read Features, oder auf [Record-Sets](#record-sets).

- Sie rechnen in den Koordinaten der Items. Buffer, Flächen, Längen und Abstände brauchen ein projiziertes Koordinatensystem in Metern: Items mit einem geographischen `srs` wie 4326 werden abgelehnt. Lies sie mit einem *Target SRS* wie 31256, oder projiziere sie mit *Reproject* (siehe [Umwandeln, projizieren und prüfen](#umwandeln-projizieren-und-prufen)).
- Items mit verschiedenem `srs` in einem Node sind ein Fehler; nichts wird still umgerechnet.
- Ein leeres Ergebnis, zum Beispiel eine Linie außerhalb des Overlays beim Ausschneiden, lässt das Item wegfallen, außer *Keep empty results* ist an.
- Die *Aggregates* von Dissolve ordnen einem Ausgabefeld eine Funktion zu: `count`, `sum(length)`, `min(…)`, `max(…)`, `avg(…)`, `first(…)`, `list(…)`. Die Funktionen lesen die Properties der Items; `id` steht für die Objekt-ID des Items (zum Beispiel `min(id)`, `list(id)`), wenn es keine Property dieses Namens gibt. Zum Zählen der Features einer Gruppe nimm `count` ohne Feld.
- *Offset curve* verschiebt eine Linie oder die Ringe eines Polygons zur Seite: Ein positiver *Distance* liegt links von der Richtung der Linie, ein negativer rechts. *Point at distance* liefert den Punkt in einem Abstand vom Anfang einer Linie oder bei einem Anteil ihrer Länge, auf Wunsch neben der Linie (*Side offset*, positiv links). *Smooth* schneidet die Ecken ab (Chaikin); jede Iteration verdoppelt die Stützpunkte.
- *Polygonize* bildet je eingeschlossener Fläche ein Polygon; Linien, die nichts einschließen, ergeben kein Polygon.
- *Split parts* macht ein Item je Teil: aus einem Polygon mit mehreren Teilen eines je Teil mit seinen Löchern, aus einer Linie mit mehreren Pfaden eines je Pfad, aus einem Multipoint eines je Punkt; die Properties gehen mit jedem Teil. *Min area* lässt kleinere Polygonteile weg (Splitter), *Property* nummeriert die Teile. *Remove holes* füllt Löcher, die kleiner als *Min area* sind, bei 0 alle.
- Für eine Ebene, die in jedem Maßstab gut aussieht, etwa Wald aus den Benutzungsabschnitten eines Katasters: Read Features (Record-Set) → Spatial Aggregate (Dissolve, Group by Nutzung) → Geometry (Split parts, Min area 1) → Geometry (Remove holes, etwa 500) → Geometry (Simplify, *Preserve topology*) → Write Features; für kleine Maßstäbe dasselbe mit größerer Toleranz und Min area in eine eigene Featureclass.
- *Voronoi*-Zellen lassen sich auf eine *Clip geometry* zuschneiden, ein Polygon oder eine Bounding Box `[minx, miny, maxx, maxy]` im `srs` der Items.
- *Cut* zerschneidet die Polygone oder Linien von `main` entlang der Linien von `overlay`, ein Item je Stück mit den Properties seines Hauptfeatures. *Locate along line* sucht zu jedem Punkt von `main` die nächste Linie von `overlay` und ergänzt `position` (Abstand vom Anfang der Linie), `fraction`, `offset` (positiv links der Linie) und `distance`, mit dem *Prefix*; der Punkt kann auf die Linie einrasten (*Point on the line*), und *Locate max distance* begrenzt die Suche.
- 3D-Koordinaten (Z) werden nicht unterstützt: Items sind 2D.

### Beziehungen beim Join

*Relation* sagt, wann ein Feature von `overlay` zu einem Feature von `main` gehört. Die Beziehungen folgen den OGC Simple Features:

| Relation | Trifft zu, wenn | Beispiel |
|---|---|---|
| Intersects | die Geometrien einen Punkt gemeinsam haben | Leitungen in einem Bezirk |
| Within | main innerhalb von overlay liegt, nicht auf dessen Rand | Stationen in ihrem Bezirk |
| Contains | main overlay enthält | Bezirke mit ihren Stationen |
| Touches | sich die Ränder berühren, das Innere nicht | Grundstücke neben einem Straßengrundstück |
| Crosses | eine Linie durch die andere Geometrie läuft | Leitungen, die eine Bezirksgrenze queren |
| Overlaps | beide einen Teil haben, den die andere nicht hat, in derselben Dimension | Planungszonen, die sich teilweise überlappen |
| Equals | dieselbe Punktmenge vorliegt, egal in welcher Reihenfolge der Stützpunkte oder ab welchem Ringanfang | unveränderte Features zweier Lieferungen |
| Covers | wie Contains, aber ein Punkt auf dem Rand zählt | Grundstücke und die Anschlüsse, die auf ihrer Grenze enden |
| Covered by | wie Within, aber ein Punkt auf dem Rand zählt | ein Hausanschluss, der genau auf der Grundstücksgrenze endet |
| Nearest | die nächsten Features von overlay | die zwei nächsten Hydranten jedes Hauses |

- Equals ist exakt. Für Daten, die sich in den letzten Stellen unterscheiden, stell Geometry mit *Snap to grid* vor beide Eingänge.
- *Unmatched* sagt, was mit Features von `main` ohne Partner geschieht: **Keep** (in Main ohne Properties des Overlays), **Drop** oder **Output**, ein eigener Ausgang **Unmatched**, zum Beispiel die Hausanschlüsse, die keine Leitung berühren. Es gilt für Join und Locate along line. Eine Relation Disjoint gibt es nicht: Ihre Paare wären fast alle Paare; Unmatched beantwortet die eigentliche Frage.
- *Nearest* liefert *Count* Treffer (1 als Vorgabe), je ein Item mit `<prefix>distance` und `<prefix>rank` (1 ist der nächste); bei gleichem Abstand bleibt die Reihenfolge des Overlays. *Max distance* braucht ein projiziertes srs; ohne läuft Nearest auch in EPSG:4326, der Abstand ist dann aber in Grad. *First match only* gilt nicht für Nearest.
- Mit *Keep unmatched* gespeicherte Workflows werden umgestellt: an wird Keep, aus Drop.

### Einrasten und Knoten bilden

Daten aus Vermessungen und Umwandlungen passen selten genau zusammen. Toleranzen sind in Einheiten des srs und brauchen ein projiziertes srs. Einrasten fügt nie Features hinzu und entfernt keine, und es verschiebt nie das Overlay; eine Geometrie, die dabei ungültig wird, bleibt in der Ausgabe, also stell Validate Geometry dahinter.

- **Snap** (Spatial Join) verschiebt die Geometrien von `main` innerhalb von *Tolerance* auf das Overlay. *Snap to* **Vertices** verschiebt Stützpunkte auf das Overlay und fügt Stützpunkte des Overlays in nahe Segmente ein, zum Beispiel die Grundstücke einer neuen Vermessung auf die bestehenden. **Ends** verschiebt nur die losen Enden von Linien, zum Beispiel Anschlussleitungen auf die Hauptleitungen; *Ends* wählt **Nearest** (zum nächsten Punkt), **Extend** (das letzte Segment wird bis zum Ziel verlängert) oder **Extend or nearest**. `<prefix>snapped` sagt, ob sich die Geometrie bewegt hat.
- **Cut** (Spatial Join) nimmt in `overlay` auch Punkte: Linien werden an den Punkten geteilt, die innerhalb von *Tolerance* auf ihnen liegen, zum Beispiel Leitungen an ihren Schiebern.
- **Snap together** (Spatial Aggregate) lässt die Features eines Eingangs untereinander einrasten, in der Reihenfolge der Eingabe: Jedes rastet auf die vor ihm ein, also hängt das Ergebnis nur von der Reihenfolge ab.
- **Node lines** (Spatial Aggregate) teilt jede Linie dort, wo eine andere Linie des Eingangs sie quert oder auf ihr endet, ein Item je Stück mit `part` (ab 1, in Richtung der Linie). Linien, die sich nur an ihren Enden treffen, bleiben ganz; Polygone und Punkte gehen unverändert durch. *Tolerance* (0 als Vorgabe) verschiebt vorher lose Enden, die knapp vor einer anderen Linie aufhören, auf diese. Selbstkreuzungen einer Linie werden nicht geteilt, und kollineare Teile, die zwei Linien gemeinsam haben, bleiben in beiden.
- **Snap to grid** (Geometry) rundet die Koordinaten auf Vielfache von *Grid size*, zum Beispiel 0.01 für Zentimeter, und entfernt Teile, die dabei zusammenfallen. Es braucht kein projiziertes srs.

Ein Netz für Network Trace aus Linien, die ohne Knoten gezeichnet wurden: `Read Features (Linien)` → `Spatial Aggregate (Node lines, Tolerance 0.05)` → `Validate Geometry` → `Write Features (Target File)` oder `Network Trace`.

### Überlagerung aller Flächen

**Overlay areas** (Spatial Aggregate) legt alle Polygone des Eingangs übereinander: Jedes Stück der Ebene, das eine andere Menge von Polygonen bedeckt, wird ein Feature. Zwei Zonen, die sich überlappen, ergeben drei Stücke: nur Zone A, A und B, nur B.

| Property | Wert |
|---|---|
| `overlaps` | wie viele Polygone das Stück bedecken |
| `ids` | ihre Item-IDs, in der Reihenfolge der Eingabe |
| `sources` | mit *Properties* **List** (Standard): `[{ "id": 1, "properties": { "zone": "residential" } }, …]`, die Polygone über dem Stück |

- *Properties* **First** übernimmt die Properties des ersten Polygons über dem Stück flach, zum Beispiel nach einer Sortierung nach Priorität; **None** lässt nur `overlaps` und `ids`.
- *Gaps* liefert auch die Flächen, die von den Polygonen umschlossen, aber von keinem bedeckt sind, mit `overlaps` 0 und den IDs der Polygone rundherum in `ids`. Ein Loch, das kein anderes Polygon füllt, zählt auch.
- Um mehrere Layer zu überlagern, führe sie vorher zusammen, mit einer Property, die den Layer nennt; sie kommt in `sources` mit.
- *Group by* überlagert jede Gruppe für sich, zum Beispiel je Katastralgemeinde; die Gruppenwerte stehen vorne in den Properties. Linien und Punkte bleiben mit einer Warnung draußen.
- *Grid size* (Advanced, zum Beispiel 0.001) ist das Raster, auf dem die Grenzen verknotet werden, damit Grenzen, die sich in den letzten Stellen unterscheiden, keine Splitter ergeben. Stücke werden nie nach Größe verworfen.
- Alle Polygone einer Gruppe liegen im Speicher; eine Gruppe mit mehr als *Max features* (Advanced, Standard 200.000) schlägt vor der Überlagerung fehl. Überlagere große Daten je Gruppe.
- Punkt auf Fläche und Linie auf Fläche brauchen keine Überlagerung: Das machen Spatial Join mit Join (Within) und Intersect.

Konflikte von Widmungszonen: `Read Features (Zonen)` → `Spatial Aggregate (Overlay areas)` → `If (overlaps > 1)` → `Write Features` eines Konflikt-Layers.

## Umwandeln, projizieren und prüfen

Daten aus einer CSV- oder Excel-Datei, einer SQL-Tabelle oder einer API haben noch keine Geometrie, und manche Ziele wollen keine. **Geometry Fields** wandelt zwischen Geometrie und einfachen Feldern um, **Geometry** projiziert, und **Validate Geometry** sagt, welche Geometrien fehlerhaft sind und warum. Alle drei arbeiten auf Items und auf [Record-Sets](#record-sets).

**Geometry Fields** hat diese Operationen:

- **Point from X/Y** macht einen Punkt aus *X field* und *Y field*, zum Beispiel `lon` und `lat`; *Srs* ist der EPSG-Code der Koordinaten, zum Beispiel 4326. Zahlen werden mit Dezimalpunkt gelesen; ein Dezimalkomma wird angenommen, wenn der Text keinen Punkt hat, wie in vielen CSV-Dateien aus Excel.
- **From WKT** und **From WKB** lesen die Geometrie aus einem *Field* (WKB als Hex oder Base64, wie SQL-Werkzeuge es liefern). EWKT (`SRID=31256;POLYGON (…)`) und EWKB mit SRID setzen den `srs`; sonst tut es *Srs* oder der `srs`, den das Item hat.
- **To X/Y**, **To WKT** und **To WKB (hex)** schreiben die Geometrie in Felder. To X/Y braucht Punkte: Setze für andere Geometrien einen Geometry-Node mit *Centroid* oder *Point on surface* davor.
- Eine einfache Zeile wird ein Feature mit der Zeile als Properties. Die To-Operationen gehen mit *Flatten* (standardmäßig an) den umgekehrten Weg: Die Properties werden das Item, sodass Convert to File oder der SQL-Node einfache Spalten sehen. *Keep geometry* behält die Geometrie neben den neuen Feldern, *Remove source fields* lässt die X/Y-, WKT- oder WKB-Felder nach dem Lesen weg.
- Ein leerer Wert gibt ein Feature ohne Geometrie; die Zeile wird nicht verworfen. Ein Wert, der weder Zahl noch WKT ist, lässt das Item nach der Fehlereinstellung des Nodes scheitern, mit Wert und Zeile in der Meldung.

**Geometry** hat dafür diese Operationen:

- **Reproject** projiziert nach *Target srs* (ein EPSG-Code, zum Beispiel 4326) und setzt den `srs` des Items. Die Quelle ist der `srs` des Items; *Source srs* (Advanced) ist nur für Items ohne einen, zum Beispiel aus Geometry Fields ohne *Srs*. Ein Item ohne beides scheitert, weil eine Vermutung es an die falsche Stelle schieben würde. Die Projektion ist die von gView, dieselbe wie beim *Target SRS* von Read Features. Die Karte des Daten-Inspektors nutzt dieselbe Projektion: Mit diesem Plugin zeichnet sie Items in jedem EPSG-Code, den gView kennt.
- *Source grid* und *Target grid* (Advanced) wählen eine Datumsverschiebung mit Gitter für Quelle oder Ziel, zum Beispiel `AT_GIS_GRID.gsb` für MGI nach ETRS89, die auf den Zentimeter genau ist. Die Liste bietet die `.gsb`-Dateien an, die gView in seinem Ordner `PROJ_LIB` findet; für ein anderes Gitter lege seine Datei dorthin und starte Pipe neu. Leer behält das Datum der gView-Definition des srs.
- **Bounding box** ersetzt die Geometrie durch das Rechteck um sie, zum Beispiel als *Filter geometry* von Read Features; ein einzelner Punkt bleibt ein Punkt, und eine Ausdehnung ohne Breite oder Höhe wird eine Linie.
- **Vertices** macht einen Punkt je Stützpunkt, mit `vertex` (ab 1) und `part` (jeder Pfad und jeder Ring zählt als Teil); *Property* ist ein Präfix für beide, zum Beispiel ergibt `p_` die Felder `p_vertex` und `p_part`. Der Schlusspunkt eines Rings fällt weg. **Vertex count** schreibt die Anzahl der Stützpunkte in *Property* (standardmäßig `vertex_count`).
- **Grid** überdeckt jede Geometrie mit Zellen der *Cell size*, **Rectangle** oder **Hexagon** (Spitze oben), ein Item je Zelle mit `row`, `col` und den Properties des Items. Zeilen und Spalten zählen vom Ursprung des srs, sodass die Raster benachbarter Bezirke zusammenpassen. *Only intersecting cells* (standardmäßig an) behält nur die Zellen, die die Geometrie berühren; *Max cells* (Advanced, standardmäßig 100.000) hält eine zu kleine Zellgröße auf. Grid braucht ein projiziertes srs; für ein Raster über viele Items vereinige sie zuerst mit Spatial Aggregate.

**Validate Geometry** schickt die gültigen Items nach **Valid** und die anderen nach **Invalid**, mit dem Grund in *Reason property* (standardmäßig `invalid_reason`), zum Beispiel `SelfIntersection at 512301.2 5401200.7`.

- *Issue points* macht stattdessen ein Item je Fehler, mit dem Punkt, an dem er liegt: Schreib sie in einen Fehler-Layer, um die Fehler auf einer Karte zu sehen.
- *Require geometry* (standardmäßig an) zählt ein Item ohne Geometrie als ungültig (`NoGeometry`).
- *Duplicate vertices* und *Min segment length* (Advanced) ergänzen Prüfungen, die nach OGC gültig sind, aber ein Netzwerk oder einen CAD-Export stören: `DuplicateVertex` und `ShortSegment`. Min segment length braucht ein projiziertes srs.
- Validate meldet nur. Zum Reparieren setze Geometry mit *Make valid* davor oder hinter Invalid, und prüfe noch einmal.

Eine CSV-Datei von Schächten mit GPS-Koordinaten in eine gView-Featureclass: `Extract from File (CSV)` → `Geometry Fields (Point from X/Y, lon/lat, 4326)` → `Geometry (Reproject, 31256)` → `Validate Geometry` → `Write Features`. Eine Prüfung einer Featureclass: `Read Features (Record set)` → `Validate Geometry (Issue points)` → Invalid in `Write Features` eines Fehler-Layers.

## Topologie prüfen

Validate Geometry prüft jedes Feature für sich. **Check Topology** prüft die Features eines Eingangs gegeneinander: die Fehler, die *zwischen* Features liegen. Schalte die Regeln ein, auf die du dich verlässt; jede ist standardmäßig aus.

| Regel | Geometrie | Findet | Geometrie des Problems |
|---|---|---|---|
| *Overlaps* | Polygone | Flächen, die mehr als ein Polygon bedeckt | die Überlappung |
| *Gaps* | Polygone | Flächen, die von den Polygonen umschlossen, aber von keinem bedeckt sind | die Lücke |
| *Dangles* | Linien | Enden, die keine andere Linie berühren | der Endpunkt |
| *Undershoots* | Linien | offene Enden innerhalb der *Tolerance* einer anderen Linie, zum Beispiel 3 cm vor der Hauptleitung | die Linie vom Ende zum nächsten Punkt |
| *Overshoots* | Linien | Enden, die weniger als *Tolerance* über die letzte gekreuzte Linie hinausgehen | das Stück darüber hinaus |
| *Missing nodes* | Linien | Linien, die sich kreuzen, oder eine Linie, die auf einer anderen endet, ohne Stützpunkt beider dort | der Punkt |
| *Overlapping lines* | Linien | Teile, die zwei Linien gemeinsam haben | der gemeinsame Teil |
| *Pseudo nodes* | Linien | ein Punkt, an dem genau zwei Linienenden zusammentreffen und sonst nichts | der Punkt |
| *Duplicates* | alle | Features mit gleicher Geometrie; mit *Tolerance* nach Runden darauf | die Geometrie |

Die Ausgänge:

- **Valid**: die Features ohne Problem, wie sie kamen.
- **Invalid**: die Features mit mindestens einem Problem, mit den verletzten Regeln in *Issues property* (Standard `topology_issues`), zum Beispiel `["Overlaps", "Dangles"]`.
- **Issues**: ein Item je Problem, die Geometrie des Problems mit `rule`, `ids` (die beteiligten Features) und `area` oder `length`. Ein Problem zwischen zwei Features ist ein Problem mit beiden IDs. Schreibe es in einen Fehler-Layer oder sieh es im Daten-Inspektor an.

```json
{ "type": "Feature", "geometry": { "type": "LineString", "coordinates": [[5, 0.03], [5, 0]] },
  "properties": { "rule": "Undershoots", "ids": [1, 2], "length": 0.03 }, "srs": 31256 }
```

- *Tolerance* ist in Einheiten des srs und braucht ein projiziertes srs, zum Beispiel 0.05 für 5 cm. Undershoots und Overshoots brauchen sie.
- Der Eingang **End points** nimmt Features, an denen eine Linie enden darf, zum Beispiel Kästen, Gebäude oder Endgeräte: Eine Linie, die dort endet (innerhalb der *Tolerance*), ist kein offenes Ende, und ein Feature dort erklärt einen Pseudoknoten, zum Beispiel ein Schieber zwischen zwei Rohrabschnitten.
- *Min area* (Advanced) übergeht kleinere Überlappungen und Lücken, zum Beispiel 0,01 m² Rundungsrauschen; *Grid size* (Advanced) ist das Raster der Überlagerung hinter Overlaps und Gaps. Lücken sind nur umschlossene Flächen: Ob die Polygone eine Gemeinde füllen, ist Spatial Join *Difference* von Gemeinde und den vereinigten Polygonen.
- Regeln zwischen zwei Layern, etwa „jeder Schieber liegt auf einer Leitung“, sind Spatial Join mit *Covered by* und *Unmatched* **Output**.
- Alle Features liegen im Speicher, auch Record-Sets (Sets hinein ergeben Sets heraus). *Max issues* (Advanced, Standard 100.000) stoppt einen Lauf auf durch und durch fehlerhaften Daten.
- Check Topology ändert nie eine Geometrie. Zum Reparieren: Snap und Snap together für Undershoots und Lücken, Node lines für fehlende Knoten, Line merge für Pseudoknoten, Overlay areas mit einem If und Dissolve, um eine Überlappung einem Polygon zuzuschlagen. Prüfe danach erneut.

Ein Netz vor dem Bauen: `Read Features (Linien)` → `Check Topology (Dangles, Undershoots, Missing nodes, Tolerance 0.05; End points: die Hausanschlüsse)` → Issues in `Write Features` eines Fehler-Layers, Valid → `Network Trace` oder das Bauen in gView.

## Netzwerk-Trace

**Network Trace** sucht in einem Netz, das mit gView GIS gebaut wurde (in Carto, in der Server-Verwaltung oder mit gView.Cmd). Die Suche läuft in gView, deshalb gehen Netze mit Millionen Kanten nie durch den Workflow; nur das Ergebnis geht als Items weiter. Pipe baut keine Netze: Ändern sich die Daten, baue in gView neu.

Lege ein Credential vom Typ **gView Network** an, mit dem Ordner des gebauten Netzes auf dem Pipe-Rechner, dem mit `network.json`, zum Beispiel `D:\gview\maps\grid.network`.

Die Operation **Feeders** beschriftet jede Leitung mit der Quelle und dem Abzweig, an dem sie hängt, zum Beispiel um ein Niederspannungsnetz nach Trafo und Anlagenverbinder einzufärben. Die Beispiele verwenden ein Netz, dessen Typen `[Ebene,Objektart,*]` heißen (hier mit englischen Namen):

| Parameter | Beispiel |
|---|---|
| *Sources* | `[MediumVoltage,Transformer,*]`: die Trafos; leer nimmt die Quellen der Ebene |
| *Branches* | `[LowVoltage,Connector,*]`: die Kanten am Trafo, mit denen ein Abzweig beginnt |
| *Tier* | `LowVoltage` |
| *Output types* | `[LowVoltage,Line,*]`: die Kanten, die Items werden; leer: alle außer den Abzweigen |

Die Suche beginnt am fernen Ende jedes Anlagenverbinders und hält an den Trafos, so bleiben die Abzweige eines Trafos getrennt. Jedes Item ist eine Leitung:

```json
{ "type": "Feature", "id": 88, "geometry": null,
  "properties": { "layer": "Grid/Line", "oid": 88, "type": "LowVoltage.Line.Cable", "kind": "Edge",
                  "source": "Grid/Transformer#4711", "sourceOid": 4711, "branch": "Grid/Connector#123", "branchOid": 123,
                  "cost": 41.5, "length": 63.2, "parts": 2 }, "srs": 31256 }
```

- `id` ist die Objekt-ID der Leitung, wie bei Read Features; **Write Features** (Modus Update, ohne Key field) aktualisiert die Leitungs-Featureclass darüber.
- `kind` ist **Edge** für eine Leitung an genau einem Abzweig, **Multiple** für eine Leitung, die von mehr als einem Abzweig erreicht wird (geschlossener Ring, Doppelversorgung oder ein Datenfehler), und **Open** für eine offene Leitung (siehe unten). Bei Multiple nennen `source` und `branch` alle, den günstigsten zuerst; `sourceOid`, `branchOid` und `cost` sind die des günstigsten.
- `cost` ist die Länge (oder das *Weight*) vom Trafo bis zum nahen Ende der Leitung; `length` ist die Länge der Leitung.
- Eine Leitung, die im Netz an Knoten geteilt ist, ergibt ein Item (`parts` zählt die Teile); mit *Group parts* aus gibt es ein Item je Teil mit `part`.
- *Open lines* ergänzt die Leitungen, die an einem erreichten Knoten hängen, aber von keinem Abzweig befahren wurden, typischerweise an der Trennstelle eines Rings abgeschaltet: kind Open, mit den erreichten Enden in `source` und `branch`. Leitungen, die im Netz gar nicht verbunden sind, zum Beispiel durch einen Datenfehler, bekommen kein Item: Kein Abzweig erreicht sie.

**Ausgabefelder** schreiben, was die Featureclass braucht, direkt ins Item, ohne Code- oder Set-Node. Ein Feld mit leerem Namen wird nicht geschrieben.

| Parameter | Wert |
|---|---|
| *Source id field*, *Branch id field* | die Objekt-ID des Trafos und des Anlagenverbinders; bei Multiple und Open die des günstigsten |
| *Source ids field*, *Branch ids field* | alle Objekt-IDs als Text, durch Komma getrennt, die günstigste zuerst, zum Beispiel `4711,4712` und `2,3` bei Multiple; bei Edge eine ID |
| *Kind field* | `Edge`, `Multiple` oder `Open` |
| *Source class field*, *Branch class field* | eine Klasse von 0 bis *Classes*−1, aus der Objekt-ID abgeleitet (ID modulo *Classes*), in jedem Lauf gleich: für einen Renderer mit fester Anzahl Farben. Benachbarte Abzweige können dieselbe Klasse bekommen |
| *Multiple class* | die Klasse beider Klassenfelder für kind Multiple, zum Beispiel `997`, um Ringe und Doppelversorgung auf der Karte zu zeigen; leer: die Klasse des günstigsten Abzweigs |
| *Open class* | die Klasse beider Klassenfelder für kind Open, Standard `998` |
| *Only the output fields* | die Items behalten nur `id` und diese Felder: Hänge **Write Features** (Modus Update, ohne Key field) direkt an |

Das ist viel schneller als ein Code- oder Set-Node über Hunderttausende Leitungen, und ein Code-Node im Modus *Once for all items* braucht dort viel Speicher und Zeit (siehe [Viele Items](../user-guide/expressions.md#viele-items)). Leitungen, die kein Abzweig erreicht, bekommen kein Item: Für einen Wert setze vorher ein **Write Features** im Modus **Update where**, zum Beispiel `SOURCE_CLASS` → `999` für alle Leitungen.

Die Operation **Feeders of the input items** macht dasselbe, die Quellen sind aber die Eingangs-Items, zum Beispiel die Trafos eines Gebiets aus Read Features. *Node* sagt, welcher Netzknoten ein Item ist, als Layer#OID mit einem Ausdruck: `Transformer#{{ $json.id }}` für Items aus dem Trafo-Layer (die Item-ID ist die Objekt-ID) oder `{{ $json.properties.node }}`, wenn eine Property die Referenz enthält. Für einen Test mit einem Trafo brauchst du keine Items: nimm **Feeders** mit *Sources* `Transformer#4711`.

Die Operation **Trace from the input items** macht je Eingangs-Item einen Trace von seinem *Node*, zum Beispiel `CableBox#{{ $json.id }}`, und ergänzt jedes Item um `start`. Mit einer Ebene hält er an den Quellen der Ebene. Items, deren Knoten nicht im Netz ist, werden mit einer Warnung im Log übersprungen.

*Block*, *Unblock*, *Disable*, *Filter*, *Weight* und *Max cost* ändern die Suche wie in gView: *Disable* `Line#4576` schaltet zum Beispiel eine Leitung für diesen Lauf ab. Hat das Ergebnis mehr als *Max items* Items (Standard 100.000), schlägt der Node fehl, statt abzuschneiden: Teile den Lauf mit *Feeders of the input items* oder erhöhe die Grenze.

## Rasterwerte und Höhen

**Raster Value** liest für jedes Feature ein Raster: die Geländehöhe eines Schachts, das Höhenprofil einer geplanten Leitung, den Anteil versiegelter Fläche eines Grundstücks aus einem Bodenbedeckungsraster. Die Raster werden mit RasterNet gelesen, wie gView sie liest: GeoTIFF (auch Cloud Optimized GeoTIFF über HTTP), ArcInfo-Binär- und ASCII-Grids, ESRI `.hdr`, XYZ, SRTM `.hgt` und Bilder mit World-File.

Lege ein Credential vom Typ **Raster** an:

| Feld | Beispiel |
|---|---|
| *Path* | eine Datei `D:\data\dem.tif`, ein Ordner mit Kacheln `D:\data\dem` oder die URL eines Cloud Optimized GeoTIFF |
| *Pattern* | bei einem Ordner: die Dateien, die Kacheln sind, mit Unterordnern, Standard `*.tif`, zum Beispiel `*.asc` |
| *Srs* | der EPSG-Code eines Rasters, das seinen nicht selbst angibt (keine GeoTIFF-Keys, keine `.prj`), zum Beispiel `31256` |
| *Band* | das Band, ab 1; Standard 1 |
| *No data* | der Wert von Zellen ohne Daten, wenn die Datei ihn nicht angibt, zum Beispiel `-9999` |

Ein **Ordner mit Kacheln**, zum Beispiel ein Geländemodell in Kacheln zu 1 km × 1 km, ist für den Node ein Raster. Die Köpfe der Kacheln werden einmal gelesen und im Speicher gehalten, erneut nur für Dateien, deren Größe oder Zeit sich geändert hat. Ein Punkt wird aus der Kachel gelesen, in die er fällt; an der Naht zwischen zwei Kacheln nimmt die Interpolation die Zellen des Nachbarn. Die Kacheln müssen srs und Zellgröße teilen: Eine Kachel, die das nicht tut oder nicht gelesen werden kann, bleibt mit einer Warnung im Log, die sie nennt, außen vor.

Mit *Source* **File** ist das Raster stattdessen ein Anhang des Eingangs-Items (*Attachment*, Standard `data`), zum Beispiel ein mit einem Formular hochgeladenes GeoTIFF; *File SRS*, *Band* und *No data* (Advanced) sind die des Credentials.

*Operation*:

- **Value at point** (Standard): der Wert unter jedem Punkt in *Property* (Standard `value`), zum Beispiel `height`. Ein Multipoint bekommt ein Array, eine Linie oder ein Polygon den Wert an seinem Point on surface.
- **Line profile**: Die Linie wird alle *Step* (in Einheiten des srs der Items, Standard die Zellgröße des Rasters) und an ihren Stützpunkten abgetastet. *Property* bekommt ein Objekt:

    ```json
    "height": { "min": 410.1, "max": 411.4, "mean": 410.7, "start": 410.6, "end": 410.1, "ascent": 0.8, "descent": 1.3 }
    ```

    `ascent` und `descent` sind die Summen der Anstiege und Gefälle von Abtastpunkt zu Abtastpunkt. *Profile* ergänzt die Abtastpunkte: **Array** legt `profile: [[distance, value], …]` ins Objekt, zum Beispiel für ein Diagramm in einem Bericht; **Items** gibt statt der Linie ein Punkt-Item je Abtastpunkt mit `distance` und dem Wert, zum Beispiel um mit Sort und Limit die tiefsten Punkte zu finden. Ein Profil braucht ein projiziertes srs.
- **Zonal statistics**: für jedes Polygon die Zellen, deren Mittelpunkt darin liegt (ohne Löcher): `count`, `min`, `max`, `mean`, `sum` und `nodata` (Zellen ohne Wert). *Classes* ergänzt Anzahl und Anteil je Wert, für Bodenbedeckung und andere Klassenraster:

    ```json
    "cover": { "count": 16, "min": 1, "max": 2, "mean": 1.25, "sum": 20, "nodata": 0,
               "classes": { "1": { "count": 12, "share": 0.75 }, "2": { "count": 4, "share": 0.25 } } }
    ```

    *Max cells* (Advanced, Standard 10.000.000 je Polygon) schlägt vor dem Lesen fehl, damit ein Polygon über ein ganzes Land kein landesweites Geländemodell liest.

*Interpolation* ist **Bilinear** (Standard: zwischen den vier nächsten Zellmittelpunkten, richtig für Höhen) oder **Nearest** (die Zelle unter dem Punkt, wie Identify in gView; richtig für Klassenraster). Zonal statistics zählt immer ganze Zellen.

- No data ergibt `null`, nie die No-data-Zahl; am Rand der Daten gewichtet die bilineare Interpolation nur die Zellen mit Wert.
- Ein Punkt außerhalb des Rasters ergibt ebenfalls `null`; das Item fällt nicht weg, und das Log zählt solche Punkte.
- Items in einem anderen srs als das Raster werden Punkt für Punkt ins srs des Rasters projiziert; die Geometrie der Items ändert sich nicht.
- Items und Record-Sets: Der Node arbeitet Feature für Feature und hält nur die gelesenen Zellen im Speicher.
- Raster Value legt Linien nicht als Z-Koordinaten aufs Gelände: Items sind 2D. Das Profil gibt die Höhen.

Rezepte:

- Höhen von Schächten: `Read Features (Schächte)` → `Raster Value (Geländemodell, Property height)` → `Write Features (Update, Feld HOEHE aus height)`.
- Profil einer geplanten Leitung: `Raster Value (Line profile, Step 1, Profile Array)` → ein Bericht oder eine Mail mit `height.min`, `height.max` und dem Profil als Diagramm.
- Versiegelte Fläche je Grundstück: `Read Features (Grundstücke)` → `Raster Value (Bodenbedeckung, Zonal statistics, Property cover, Classes)` → `Write Features`. Der Anteil der Klasse 1 ist `cover.classes["1"].share`; ein Grundstück ohne solche Zellen hat dafür keinen Eintrag.

## Karten und Tile-Caches

**Render Map** und **Seed Tile Cache** zeichnen nichts in Pipe: Sie fragen einen **gView Server** über HTTP. Die Kartendienste, ihre Symbole und ihre Tile-Caches bleiben auf dem Server, und eine Karte aus Pipe sieht genauso aus wie die, die die Benutzer sehen.

Lege ein Credential vom Typ **gView Server** an:

| Feld | Beispiel |
|---|---|
| *URL* | `https://maps.example.com/gview-server`, die Adresse des Servers ohne Dienst |
| *Client id*, *Client secret* | ein Client des gView Servers; das Secret darf eine Referenz wie `secret:env/GVIEW_SERVER_SECRET` sein. Leer für Dienste ohne Zugriffsregeln |
| *Timeout (s)* | Sekunden, die eine Anfrage dauern darf, Standard 300; ein Bundle eines kompakten Caches zu rendern dauert lange |

Pipe holt mit Client-ID und Secret ein Token vom GeoJSON-Service des Servers, behält es bis kurz vor Ablauf und holt nach einem 401 ein neues. Token und Secret werden nie geloggt oder in Items geschrieben. Einen Test-Button gibt es nicht: Eine falsche URL oder ein falsches Secret zeigt sich im Fehler des ersten Laufs.

### Render Map

**Render Map** hängt den Items eine Karte an, standardmäßig unter der Binary-Property `map`, bereit für Send Email, Write File oder das Portal.

| Parameter | Beispiel |
|---|---|
| *Service* | `cadastre` oder `folder/parcels`; *Layers* `0,3,7` (IDs, leer: die im Dienst sichtbaren Layer) |
| *Extent* | **Per item** (eine Karte um jede Geometrie, zum Beispiel ein Plan je Grundstück), **All items** (eine Karte um alle) oder **Fixed box** (*Bbox* `-30000,200000,-20000,210000` mit *Srs*) |
| *Margin (%)*, *Point scale* | Rand um die Geometrien, Standard 10 %; ein Punkt wird im Maßstab 1:*Point scale* gezeigt, Standard 1:1000 |
| *Srs* | der EPSG-Code der Karte, Standard das `srs` der Items; andere Items werden dorthin projiziert |
| *Width*, *Height*, *Dpi* | Pixel, Standard 1200 × 800 bei 96 dpi; 150 dpi für den Druck |
| *Format* | **PNG** (*Transparent*), **JPEG** oder **PDF**: eine Seite mit der Karte als JPEG und optional einem *Title* darüber, zum Beispiel `Grundstück {{ $json.properties.number }}` |
| *Highlight* | **Geometries** (Standard: die Geometrien der Items werden darüber gezeichnet), **Object ids** (*Highlight layer* `3`, *Object id* `{{ $json.id }}`: Features des Dienstes, mit dem Symbol des Servers) oder **None** |
| *Layer filters* (Advanced) | eine Where-Klausel je Layer und Zeile, zum Beispiel `5=STATUS='open'` |
| *File name* (Advanced) | ohne Endung, zum Beispiel `parcel-{{ $json.id }}`; Standard `map-1`, `map-2` … |

Mit *Per item* geht jedes Item mit seiner Karte weiter; ein Item ohne Geometrie geht ohne Karte weiter, mit einer Warnung im Log. *All items* und *Fixed box* geben ein Item `{ "count": 2, "fileName": "map-1.png" }` mit der Karte.

Höchstens 1.000 Geometrien mit zusammen 100.000 Stützpunkten werden in einer Karte hervorgehoben; mehr schlägt vor der Anfrage fehl. Vereinfache sie mit **Geometry** oder hebe Objekt-IDs hervor. Geometrien hervorzuheben braucht einen gView Server mit ADR 0013 von gView GIS; Objekt-IDs gehen auch mit älteren Servern.

### Seed Tile Cache

**Seed Tile Cache** rendert oder erneuert die Kacheln eines Tile-Caches des Servers, zum Beispiel nach der Fortführung der Grundstücke: `Read Features` (die heute geänderten Grundstücke, oder *Changed* und *Added* von Compare Datasets) → `Seed Tile Cache`.

| Parameter | Beispiel |
|---|---|
| *Service*, *Srs* | der Dienst mit dem Cache, zum Beispiel `cadastre`, und der EPSG-Code des Caches (Standard: sein erster) |
| *Orientation*, *Cache format*, *Image format* | oben links (kompakte Caches immer), **Compact**-Bundles oder **Explicit**-Kacheln, PNG oder JPEG (Default: PNG, wenn der Cache es hat) |
| *Min scale*, *Max scale* | die Maßstäbe, zum Beispiel `500` bis `10000`; leer: alle |
| *Area* | **Items** (die Kacheln, die die Geometrien berühren, plus *Margin* Kacheln rundherum, Standard 1, für Symbole und Beschriftungen über den Rand), **Bbox** oder **Whole cache** |
| *Action* | **Refresh** (Standard: Kacheln verwerfen und neu rendern), **Render missing** (nur noch nicht gecachte Kacheln) oder **Invalidate only** (nur verwerfen; ein Dienst, der on the fly rendert, zeichnet sie, wenn sie angefragt werden) |
| *Parallel requests*, *Max tiles* (Advanced) | gleichzeitige Anfragen, Standard 2; mehr Kacheln als *Max tiles* (Standard 100.000) schlagen vor der ersten Anfrage fehl |

Ein kompakter Cache hält 128 × 128 Kacheln in einem Bundle und verwirft ein Bundle als Ganzes: *Refresh* rendert das ganze Bundle neu, *Render missing* nur die berührten Kacheln. Ein Bundle, das der Server gerade rendert, zählt als `busy` und bleibt ihm überlassen. Der Node gibt ein Item:

```json
{ "service": "cadastre", "srs": 31256, "action": "refresh", "cacheFormat": "compact", "scales": [10000, 5000, 2500, 1000, 500],
  "tiles": 21, "rendered": 5, "renderedUnit": "bundle", "invalidated": 5, "busy": 0, "failed": 0, "seconds": 84.2 }
```

Eine fehlgeschlagene Anfrage lässt den Node fehlschlagen, nachdem die anderen fertig sind, mit den ersten Fehlern in der Meldung.

Kacheln verwerfen braucht einen gView Server mit ADR 0013 von gView GIS und den Zugriffstyp **TileCache** für den Client auf dem Dienst (oder seinem Ordner), gesetzt in den Sicherheitseinstellungen des Servers wie *Map* und *Query*. Für anonyme Benutzer lehnt der Server es ab, auch bei Diensten ohne Zugriffsregeln. *Render missing* braucht beides nicht.

## Features als Items

Ein Item ist ein Feature:

```json
{ "type": "Feature", "id": 101, "geometry": { "type": "LineString", "coordinates": [[-68210.5, 214033.2], [-68180.1, 214051.9]] },
  "properties": { "line_id": "L-1", "voltage": 400 }, "srs": 31256 }
```

- `id` ist die Objekt-ID des Features.
- Die Geometrie bleibt im Koordinatensystem der Quelle; `srs` ist dessen EPSG-Code (leer, wenn gView ihn nicht kennt). Anders als bei reinem GeoJSON wird nur dann nach WGS 84 umgerechnet, wenn *Target SRS* es verlangt.
- Datumswerte werden ISO-Text, Binärfelder fallen weg.

Pipe hält Items im Speicher. Als Items lies pro Lauf einige zehntausend Features, nicht Millionen; für mehr nimm Record-Sets.

## Record-Sets

Ein **[Record-Set](../user-guide/expressions.md#record-sets)** ist ein Item, das für viele Datensätze steht, damit Millionen davon nie zu Items werden. Read Features liefert eines mit *Output* **Record set (read on demand)**:

```json
{ "type": "RecordSet", "source": "query", "provider": "gis", "query": { … }, "signature": "…", "fields": [ … ], "featureClass": "parcel_uses", "srs": 31256 }
```

Gelesen wird dabei noch nichts. **Spatial Aggregate**, **Geometry**, **Spatial Join** (`main` und `overlay`) und **Write Features** nehmen statt Items auch ein Set und lesen seine Features einzeln, während sie laufen, ebenso **Filter**, **If**, **Switch**, **Set** und **Limit**; kommt ein Set herein, geht ein Set hinaus, jetzt mit den Features in einer Datei des Laufs:

```json
{ "type": "RecordSet", "source": "file", "count": 14, "srs": 31256, "bbox": [-105211.4, 158032.9, 32115.0, 270114.6], "fields": [ … ], "preview": [ … ] }
```

Jedes Feature ist der Datensatz `{ type: "Feature", id, properties, srs }`, die Geometrie liegt kompakt daneben (WKB, das Binärfeld `geometry`). Ein Ausdruck sieht das Feature wie bisher, zum Beispiel `{{ $json.properties.landuse }}`; `{{ $json.geometry }}` liefert die Geometrie als GeoJSON, `{{ $set.srs }}` das Set. Der Tab **Run** zeigt ein Set mit seiner Anzahl und seinen ersten Datensätzen.

Ein Dissolve der Waldflächen eines Katasters sieht so aus:

`Read Features (Output Record set (read on demand))` → `Filter (landuse is forest)` → `Spatial Aggregate (Dissolve)` → `Write Features (Insert)`

- Jeder Node, der ein Set „read on demand“ bekommt, liest die Datenquelle neu: Zwei Nodes hinter einem Read Features lesen sie zweimal. *Output* **Record set** liest die Features einmal in den Temp-Ordner des Laufs, ebenso der Node **Record Set** mit *Cache* hinter einem beliebigen Set.
- *To items* von Record Set macht aus einem Set GeoJSON-Items, zum Beispiel für Code oder mit *Limit* `100`, um die ersten Features im Editor anzusehen. *From items* mit dem Binärfeld `geometry` vom Typ `wkb` macht aus Items ein Set.
- Die GIS-Nodes nehmen auch Sets anderer Nodes, zum Beispiel Zeilen des SQL-Nodes: Die Felder werden die Properties, die Geometrie ist ein Binärfeld vom Typ `wkb`.
- Ein Eingang nimmt Items oder Sets, nicht beides. Mehrere Sets an einem Eingang werden nacheinander gelesen.
- Workflows mit dem früheren Output *Feature set* und dem früheren Node **Feature Set** laufen weiter: Der Output ist jetzt *Record set (read on demand)*, und der Node, in der Palette ausgeblendet, tut, was Record Set tut.
- **Dissolve** hält je Gruppe die Aggregate und die Geometrien in kompakter Form (WKB). Eine Gruppe wird vereinigt, wenn sie endet: ihre Geometrien so sortiert, dass Nachbarn zusammenkommen, in Blöcken zu 1.000 auf allen Prozessoren (*Threads*, Advanced), dann die Ergebnisse zu je 16. Grenzen, die Nachbarn exakt teilen, wie in einem Kataster, kosten fast nichts. Sind die *Group by*-Felder Felder der Featureclass, sortiert die Datenquelle die Features danach, und jede Gruppe wird geschrieben, sobald die nächste beginnt; dann ist nur die gerade gelesene Gruppe im Speicher (etwa 250 MB für 750.000 Grundstücke). Gruppen, die zusammen mehr als 512 MB halten, werden früher vereinigt. Die anderen Operationen von Spatial Aggregate brauchen alle Geometrien auf einmal, halten sie aber kompakt, nicht als GeoJSON.
- Ausdrücke wie *Distance* `{{ $json.properties.width / 2 }}` von Geometry sehen jedes Feature als Item.
- **Write Features** schreibt ein Set in Häppchen der *Batch size*. *Main* bekommt statt der geschriebenen Features ein Item `{ featureClass, mode, written, failed }`; mit *On error* **Skip item** bekommt *Error* ein Set der gescheiterten Features, jedes mit dem Grund in der Property `error`. Kommt das Set aus der Datenquelle, in die geschrieben wird, wird es erst in den Temp-Ordner des Laufs gelesen: Ein offener Cursor würde eine SQLite-Datei sperren, anderswo die Zeilen, die sich ändern.
- Während sie laufen, zeigen die Nodes auf der Arbeitsfläche, wie weit sie sind: die Anzahl der Features, den Anteil, sobald die Datenquelle sie gezählt hat (sie zählt gleichzeitig, der Node wartet nicht darauf), und was sie gerade tun, zum Beispiel `group 4, 3 done · Uniting the geometries group by group`. Alle 10 Sekunden und bei jedem neuen Schritt schreiben sie eine Zeile ins Log, zum Beispiel `1,234,567 of 3,400,000 (36 %) features dissolved, 12,300/s, group 4, 3 done`, und am Ende die Summe mit der Dauer. *Waiting for the data source to sort by landuse* heißt, die Datenbank sortiert, bevor das erste Feature kommt; das kann Minuten dauern. Die History zeigt die Set-Items und das Log, nicht die Features.
- Die Dateien eines Laufs werden gelöscht, wenn er endet; ist der Pipe-Dienst während eines Laufs beendet worden, beim nächsten Start. Sie liegen im Temp-Ordner des Systems oder in `Pipe:TempPath` und brauchen Platz für die Features aller laufenden Sets.
- Ein Replay liest ein Set „read on demand“ neu aus der Datenquelle. Ein Set mit Datei gehört zu seinem Lauf: Replaye ab dem Node, der es erzeugt hat.

Gemessen mit Polygonen zu 32 Stützpunkten in 10 Gruppen (Read → Dissolve → Write, SQLite): 250.000 als Items 195 s und 6,3 GB Speicher, als Record-Set 33 s und 160 MB; eine Million als Record-Set 93 s und 220 MB.
