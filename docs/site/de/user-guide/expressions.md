# Items und Ausdrücke

## Items

Daten fließen als **Items** durch einen Workflow. Ein Item ist ein JSON-Objekt, plus optionale binäre Anhänge (Dateien). Eine Verbindung trägt eine Liste von Items, und ein Node bekommt alle Items seiner Eingänge auf einmal.

```json
{ "id": 1, "customer": "Ada", "total": 120, "country": "AT" }
```

Die meisten Nodes bearbeiten jedes Item einzeln: Der Set-Node ergänzt Felder in jedem Item, If schickt jedes Item nach `true` oder `false`. Einige Nodes arbeiten auf der ganzen Liste: Aggregate sammelt viele Items in einem, Split Out macht aus einem Item viele, Limit und Sort verändern die Liste.

Items werden auf dem Weg in einen Node kopiert, parallele Zweige können sich also nicht gegenseitig die Daten ändern.

## Ausdrücke

Jeder Textparameter kann **Ausdrücke** in doppelten geschweiften Klammern enthalten. Der Inhalt ist JavaScript:

```
Hallo {{ $json.customer }}, deine Summe ist {{ $json.total * 1.2 }} EUR
```

- Besteht ein Parameter aus **einem** Ausdruck, behält er den Typ des Ergebnisses: `{{ $json.total * 1.2 }}` ist eine Zahl, `{{ $json.tags }}` ein Array.
- Steht Text um die Ausdrücke herum, ist das Ergebnis **Text**.
- Ausdrücke laufen einmal pro Item, mit diesem Item als `$json`.

### Variablen

| Variable | Bedeutung |
|---|---|
| `$json` | Das JSON des aktuellen Items. |
| `$itemIndex` | Die Position des aktuellen Items in der Liste (ab 0). |
| `$input.first()`, `$input.all()` | Das erste Item oder alle Items der Eingabe des Nodes. |
| `$node["Name"].json` | Das erste Item, das der Node *Name* erzeugt hat. `.all` ist die Liste aller seiner Items. |
| `$workflow` | Id und Name des Workflows. |
| `$execution` | Id des aktuellen Laufs. |
| `$now` | Die aktuelle Zeit als ISO-Text. |
| `$vars.NAME` | Eine Variable des Workflows, seiner Gruppe oder der Instanz, siehe [Variablen und Environments](variables.md). |
| `$environment` | Das Environment des Laufs, zum Beispiel `PROD`. |

Es gibt kein `$env`: Die Umgebungsvariablen des Servers enthalten oft Geheimnisse. Für gemeinsame Werte nimmst du [Variablen](variables.md), für Geheimnisse [Credentials](credentials.md).

### Beispiele

| Ziel | Ausdruck |
|---|---|
| Ein verschachteltes Feld | `{{ $json.address.city }}` |
| Sicherer Zugriff, wenn das Feld fehlen kann | `{{ $json.address?.city ?? 'unknown' }}` |
| Rechnen | `{{ Math.round($json.total * 1.2 * 100) / 100 }}` |
| Text verbinden | `{{ $json.first + ' ' + $json.last }}` |
| Bedingung | `{{ $json.total > 100 ? 'big' : 'small' }}` |
| Daten eines früheren Nodes | `{{ $node["Products"].json.name }}` |
| Body eines Webhooks | `{{ $json.body?.name ?? 'stranger' }}` |
| Items zählen | `{{ $input.all().length }}` |

!!! warning
    Der Zugriff auf ein Feld von etwas, das es nicht gibt, ist ein **Fehler**, wie in JavaScript: `$json.missing.deeper` schlägt fehl, wenn `missing` fehlt. Nimm `?.`: `$json.missing?.deeper`.

Werte werden in den Ausdruck kopiert: Wenn du `$json` im Ausdruck änderst, ändert sich das Item nicht. Ausdrücke können weder Netzwerk noch Dateien benutzen und werden nach einer Sekunde abgebrochen.

### Der Editor hilft

**Autovervollständigung:** Innerhalb von `{{ }}` schlägt das Feld vor, was du schreiben kannst: die Felder der Eingabe des Nodes (`$json.…`), die Ausgabe früherer Nodes (`$node["Name"].json.…`), die [Variablen](variables.md) des Environments (`$vars.…`, geheime ohne ihren Wert) und die globalen Namen (`$now`, `$workflow`, …). Jeder Vorschlag zeigt seinen Typ und einen Beispielwert aus dem letzten Lauf.

- Die Liste öffnet sich nach `{{`, `.` und `["` oder mit **Strg+Leertaste**.
- **↑ ↓** wählen, **Enter** oder **Tab** fügt ein, **Esc** schließt.
- Tippst du `{{`, wird `}}` ergänzt.
- Die Felder stammen aus dem im Editor angezeigten Lauf oder aus angehefteten Daten. Ohne beides lass den Workflow einmal laufen oder nutze *Run to here* am Node davor.
- Code-Felder (der Code-Node) bieten dasselbe, im Modus *All items* zusätzlich `items[0].…`.

![Vorschläge für $json beim Tippen eines Ausdrucks](../../images/expression-autocomplete.png)

Unter dem Feld zeigt `= …` den Wert des Ausdrucks für das erste Eingangs-Item des letzten Laufs.

Im Tab **Run** eines Nodes klickst du ein Feld der Eingabe an, um den passenden Ausdruck in den zuletzt bearbeiteten Parameter einzufügen.

## Der Code-Node

Für alles, was größer als ein Ausdruck ist, führt der **Code**-Node JavaScript aus. Er hat zwei Modi:

- **All items:** Dein Code bekommt `items` (ein Array mit dem JSON aller Eingangs-Items) und gibt ein Array von Objekten zurück, aus dem die Ausgangs-Items werden.
- **Each item:** Dein Code läuft einmal pro Item mit `$json` und gibt ein Objekt zurück, oder `null`, um das Item zu verwerfen.

```javascript
// Modus: All items
const orders = items.filter(order => order.total > 100);
console.log(`${orders.length} big orders`);
return orders.map(order => ({ ...order, big: true }));
```

```javascript
// Modus: Each item
if ($json.country === 'DE') return null;
return { ...$json, vat: $json.total * 0.2 };
```

- `console.log` schreibt in die **Logs** des Nodes.
- Die Variablen der Ausdrücke (`$node`, `$workflow`, `$now`, …) stehen zur Verfügung.
- Der Code wird nicht nach `{{ }}` durchsucht; schreibe einfaches JavaScript.
- Ein Code-Node darf bis zu 5 Minuten laufen (der Administrator kann das ändern). Er kann weder Netzwerk noch Dateien nutzen: Dafür gibt es die Nodes HTTP Request und Read File.
- Anhänge eines Items bleiben erhalten, wenn die Zahl der Items gleich bleibt.

## Viele Items

Geodaten aus einer Datenbank bringen leicht 100 000 Items und mehr in einen Lauf. Pipe hält alle Items eines Laufs im Speicher, die eigentliche Grenze ist also der Speicher. Als Faustregel brauchen 100 000 Features mit einigen Dutzend Stützpunkten etwa 1 GB für jeden Node, den sie durchlaufen, weil jeder Node seine Ausgabe bis zum Ende des Laufs behält. Auf einem Server mit 16 GB schafft ein kurzer Workflow einige Hunderttausend Features; Millionen gehören in die Datenquelle (siehe unten).

**Reine Verweise sind schnell.** Ein Ausdruck, der nur ein Feld liest, wird ohne JavaScript beantwortet, etwa 20-mal schneller:

| Schnell, ohne JavaScript | Läuft als JavaScript |
|---|---|
| `{{ $json.properties.oid }}` | `{{ $json.properties.oid * 2 }}` |
| `{{ $json["with space"] }}`, `{{ $json.list[0] }}` | `{{ $json.address?.city }}` |
| `{{ $itemIndex }}`, `{{ $vars.SERVER }}` | `{{ $json.name.toUpperCase() }}` |
| `id-{{ $json.properties.oid }}` (Text um Verweise) | `{{ $now }}`, `{{ $node["Name"].json.id }}` |

Wer mit dem Set-Node Felder kopiert, schreibt also reine Verweise. Ein Verweis auf ein Feld, das es nicht gibt, ergibt dasselbe wie in JavaScript (leer, oder den Fehler bei `$json.missing.deeper`).

**JavaScript über viele Items.** Alle Ausdrücke eines Node-Laufs teilen sich eine Script-Engine, und `$json` wird erst umgewandelt, wenn ein Ausdruck es verwendet. Ein Ausdruck, der `$json` liest, wandelt aber das ganze Item um, samt Geometrie; das macht ihn bei großen Features langsamer. Wertet ein Node mehr als 10 000 Ausdrücke als JavaScript aus, zeigt sein Log eine Warnung mit dem ersten solchen Ausdruck.

**Der Code-Node** bekommt mit *All items* alle Items auf einmal, umgewandelt in JavaScript-Objekte; das kostet zusätzlich Speicher und Zeit (200 000 Features: etwa eine Minute). Nimm *Each item* für Logik pro Item und *All items* für das, was alle braucht, etwa Zählen oder Gruppieren.

**Arbeite in der Datenquelle**, wo es geht: Ein Node, der in der Datenbank kopiert, ändert oder verfolgt, schiebt gar keine Items durch Pipe. Die Nodes von [gView GIS](../admin-guide/gview-gis.md) haben dafür *Copy Feature Class*, *Write Features* mit *Update where* und Ausgabefelder in *Network Trace*, dazu [Feature-Sets](../admin-guide/gview-gis.md#feature-sets), die Millionen Features durch Read Features, die räumlichen Nodes und Write Features bringen, ohne Items daraus zu machen.

Die Execution-Historie behält nur die ersten Items jedes Nodes (siehe [Große Läufe](executions.md#groe-laufe)), sie kostet also auch bei großen Läufen wenig.

## Anhänge

Dateien (zum Beispiel aus einem Webhook-Upload oder dem Node Read File) wandern als **binäre Anhänge** unter einem Namen mit dem Item. Sie sind nicht Teil des JSON. Nodes wie Write File und Send Email können sie benutzen. Die Bytes der Anhänge gibt es nur, solange die Execution läuft; in der Historie siehst du, dass ein Anhang existierte, kannst ihn danach aber nicht herunterladen.
