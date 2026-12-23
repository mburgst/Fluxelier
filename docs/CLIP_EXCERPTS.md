# Mehrere Ausschnitte und Szenenerkennung · Fluxelier 0.44

**Clip → Excerpts…** oder **••• → Create excerpts…** öffnet einen Sammel-Editor für Videos und GIFs. Das gilt auch für lokal importierte YouTube-Videos. Beispielsweise lassen sich mehrere Szenen einer Demoscene-Produktion als getrennte Clips vorbereiten, ohne die Datei mehrfach zu importieren oder zu schneiden.

## Szenen automatisch vorschlagen

1. Im Ausschnitt-Editor **Detect scenes** wählen. Fluxelier prüft die ganze lokale Quelle, einschließlich der Bereiche vor und nach dem In/Out des Ausgangsclips. **Scene options…** stellt Empfindlichkeit und Mindestlänge ein. Standard ist eine Sekunde Mindestlänge. **Exclude dissolves from loops** ist standardmäßig aktiv. Wer nur harte Schnitte sucht, kann die Option ausschalten.
2. Nach dem Scan eine Zeile auswählen. Die Namen der Vorschläge beginnen mit der Szenennummer, die auch bei gekürzten Quelltiteln in der Matrix sichtbar bleibt. Die linke Vorschau zeigt das Quellbild am In-Punkt. **Go to In**, **Before Out** und die Zeitleiste helfen beim Prüfen der Ränder. Zeit und Wiedergabeart lassen sich ändern. **Update excerpt** speichert die Änderungen im Entwurf. **Merge next** verbindet zwei angrenzende Einträge.
3. Die Kontrollkästchen bestimmen, welche Entwürfe **Insert excerpts** gemeinsam übernimmt. Passt ein Ergebnisblock nicht in den verfügbaren Bereich, startet dieser Block ohne Häkchen. Wiederholte Scans ergänzen neue Zeitbereiche. Bereits vorhandene identische In-/Out-Paare werden übersprungen.

Bei einer erkannten Überblendung endet der Vorschlag für das ausgehende Motiv vor dem Übergang. Der Vorschlag für das folgende Motiv beginnt nach dem Übergang. Bei mehreren erkannten Motiven kann der Scan auch eine Schwarzblende am Anfang oder Ende ausschließen. Der Sicherheitsabstand kann am Szenenrand zusätzliche Bilder auslassen. Stabile Abschnitte unterhalb der gewählten Mindestlänge werden ausgelassen. Zwischen solchen Vorschlägen bleibt eine sichtbare Lücke in ihren In/Out-Zeiten. **Merge next** setzt angrenzende Bereiche voraus.

Der Scan verarbeitet lokale Bilddaten mit einem FFmpeg-Decoder. `scdet` prüft harte Schnitte in bis zu 320 × 180 Pixeln. Die Überblendungserkennung vergleicht 32 × 18 Pixel große RGB-Bilder bei 8 Hz über mehrere Zeitabstände. Sie berücksichtigt Bewegung vor und nach einem Wechsel sowie die Mischung der beiden Motive in der Mitte. Zeitlimit zehn Minuten, höchstens 256 Vorschläge. Abbruch verwirft das Scanergebnis. Die Quellvorschau wird für den Scan freigegeben und anschließend wieder verfügbar. [FFmpeg-Szenenerkennung](https://ffmpeg.org/ffmpeg-filters.html#scdet)

Der direkte YouTube-Import unterstützt bis zu 61 Minuten. Nach dem Import lässt sich die lokale Kopie wie jede andere Videodatei analysieren, sofern der Scan im Zeitbudget bleibt. [YouTube-Import](YOUTUBE_IMPORT.md)

**Use YouTube chapters** übernimmt bei einem unveränderten YouTube-Import die Kapitelzeiten und -titel als bearbeitbare In/Out-Vorschläge. Diese Zeiten kommen vom Anbieter und können mitten in einer Überblendung liegen. Sind die Kapitel bereits in der lokalen Importbeschreibung gespeichert, arbeitet der Editor offline. Bei älteren Importen kann die Taste die Metadaten ausdrücklich erneut abrufen. Die Videodatei wird dabei wiederverwendet. Ein einzelner, unveränderter Ganzvideo-Vorschlag aus einem Bildscan ohne Treffer wird durch die Kapitel ersetzt. Eigene Entwürfe bleiben erhalten.

## CSV-Marker importieren

**Import CSV…** hängt die Bereiche einer lokalen UTF-8-Datei in Dateireihenfolge an den Entwurf an. Die Kopfzeile braucht `In` und `Out`. `Name` ist optional. Die Spaltenreihenfolge und Großschreibung sind frei. Die Zeiten beziehen sich auf die ganze Quelldatei und werden auf Millisekunden gerundet. Gib Sekunden oder `hh:mm:ss.mmm` an. Bei Semikolon als Spaltentrenner kannst du Dezimalkommas verwenden.

```csv
Name,In,Out
Opening,0.250,00:00:04.500
"Main, part 1",4.500,12.750
```

Wähle einen Eintrag, um das Quellbild und den Bereich zu prüfen. Name, In/Out und Wiedergabe lassen sich mit **Update excerpt** im Entwurf übernehmen. Die Häkchen bestimmen, welche Bereiche **Insert excerpts** gemeinsam als einen Undo-Schritt einfügt. Passt der neue Block nicht in die Ebene, startet er ohne Häkchen.

Für den Import muss die Quelldauer bekannt sein. Jede Zeile braucht einen gültigen Bereich innerhalb der Dauer. Bei einer ungültigen Datenzeile nennt der Editor den ersten Fehler und behält die bisherige Liste. Pro Datei sind bis zu 256 KiB zulässig. Der gemeinsame Entwurf fasst bis zu 256 Bereiche.

## Bedienung

1. Ausgangsclip auswählen und **Create excerpts…** öffnen. Links stehen die bekannte Quellbildvorschau, die gesamte Quellzeitleiste sowie In-/Out- und Wiedergabefelder. Die laufende Ausgabe bleibt unverändert.
2. Einen Bereich mit **Set In here / Set Out here** oder den Zeitfeldern bestimmen. **Loop**, **One-shot · hold** oder **One-shot · clear** wählen, rechts einen Namen eintragen und **Add excerpt** drücken. Die Liste erhält einen unabhängigen Entwurf; die Session bleibt noch unverändert.
3. Weitere Bereiche sammeln. Jeder Eintrag zeigt Namen, Zeitbereich und Wiedergabeart. Überlappende oder wiederholte Bereiche sind ausdrücklich erlaubt. Der Editor zählt automatisch vorgeschlagene Namen weiter; diese können geändert werden.
4. Einen Listeneintrag auswählen, um ihn links zu betrachten und zu bearbeiten. **Update excerpt** übernimmt Änderungen in diesen Eintrag. Solange Felder geändert sind, verhindert der Editor das versehentliche Wechseln zu einem anderen Eintrag oder Einfügen der alten Liste. **Discard edits** stellt den vorherigen Feldstand wieder her. **New range** beendet eine unveränderte Eintragsauswahl und bereitet einen zusätzlichen Ausschnitt vor.
5. **↑ / ↓** ändern die Einfügereihenfolge; **Remove** entfernt nur den gewählten Entwurf. Die Session und Quelldatei bleiben dabei unberührt.
6. **Insert excerpts** fügt die markierten Einträge rechts neben dem Ausgangsclip in dessen Ebene ein. Belegte Slots rücken nach rechts. Ein gemeinsamer Undo-Schritt entfernt die neuen Platzierungen wieder. Redo erhält ihre IDs. **Cancel**, Escape oder Fensterschließen verwirft die Liste und bricht Quellvorschau und Scan ab.

Der Ausgangsclip wird beim Einfügen nicht getrimmt, umbenannt, gestoppt oder neu gestartet. Die neuen Clips werden ausgewählt, aber nicht automatisch abgespielt. Der ursprüngliche Clip und alle Ausschnitte verweisen auf dieselbe Medienressource. Die Dateien werden weder dupliziert noch geschnitten. Save/Exit behandeln die eingefügten Clips wie jede andere Sessionänderung.

## Kapazität, Quelle und Effekte

Der Editor zeigt die tatsächlich **rechts vom Ausgangsclip** verfügbare Kapazität. Freie Plätze links davon helfen nicht, wenn rechts bereits Slot 64 belegt ist. Höchstens 64 Clips pro Ebene; es gibt keinen Überlauf in andere Ebenen. Bei Platzmangel oder ungültigem Ziel wird der ganze Batch abgewiesen. Leere Slots können nach dem bestehenden Matrixverfahren aufgefüllt werden; benötigte Achterbänke wachsen automatisch.

Neue Clips erhalten eigene Clip- und Effekt-IDs. Blend-Modus, Padfarbe, Effektkette samt Bypass und benannten Werten sowie Herkunft und Attribution werden beim Öffnen des Editors unabhängig kopiert. Spätere Live-Effektänderungen verändern diesen vorbereiteten Look nicht. Clipbezogene MIDI-Zuordnungen werden nicht vervielfältigt; bestehende Zuordnungen verschobener Nachbarclips folgen weiterhin diesen Clips. Gemeinsame Ebenen- und Master-Effekte wirken anschließend wie gewohnt.

Der Entwurf gehört zum ursprünglichen Projekt, zur ursprünglichen Ebene und zur konkreten Ausgangsclip-Instanz. Ein Verschieben des Ausgangsclips innerhalb dieser Ebene wird über seine Identität verfolgt: eingefügt wird rechts von seiner aktuellen Position. Laden einer anderen Session, Ersetzen/Löschen des Clips, Verschieben in eine andere Ebene oder Relinking der Quelle sperrt die Übernahme. Eine neue Session mit denselben IDs genügt nicht. Eine Änderung des ursprünglichen Clipbereichs beeinflusst die bewusst separat gesammelten Bereiche nicht.

Bei der Szenenerkennung und beim CSV-Import prüft Fluxelier Größe und Änderungszeit der Quelldatei vor und nach dem Laden der Vorschläge sowie vor dem Einfügen. Ein Wechsel der Quelle sperrt die Übernahme und erfordert einen neu geöffneten Editor.

## Grenzen

- Die Liste existiert bis zum Einfügen oder Schließen. Ähnliche Motive, starke Bewegung, Blitze und reines Auf- oder Abblenden können zu fehlenden oder zusätzlichen Vorschlägen führen. Ein Clip mit passendem Motiv am In- und Out-Punkt kann beim Loop dennoch einen sichtbaren Bewegungssprung haben. Beide Punkte bleiben in der Quellvorschau prüfbar und bearbeitbar.
- Inklusive In-/exklusive Out-Grenzen, Quellzeitformat und Dauerprüfung entsprechen dem [Ausschnitt-Editor](CLIP_TIMELINE.md). Ohne lesbare Dauer ist manuelle Eingabe möglich; der Decoder meldet später ungültige Medienbereiche. Quellbilder sind keine Framegenauigkeitszusage.
- Vorschau-Cache und Decoder gehören zum Dialog. Beide Editorwege teilen eine Öffnungssperre bis zum Abschluss der Vorschau-Bereinigung. Keine Live-Suche, kein Videoexport und keine Audioausgabe.
- Gespeicherte Ausschnitte sind gewöhnliche Clipplatzierungen mit `ClipPlayback`. Ein `.mixpack` enthält die vollständige gemeinsame Quelldatei.

Die Tests verwenden eigene Farbvideo-Fixtures und programmatische UI-Ereignisse. Sie prüfen echte Quell-/Live-Bildwerte, erhaltene Decoder-/Frame-Identität, Entwürfe, Reorder/Update/Discard/Cancel, atomare Kapazitätsfehler, veraltete Ziele, Session-Roundtrip und Undo/Redo. Keine Behauptung physischer Touch-/Controller- oder Mehrfach-4K-Leistung.
