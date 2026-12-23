# Clip-Matrix

## Verhalten

Die Matrix beginnt mit acht Slots und unterstützt bis zu acht Ebenen. Die horizontale Leiste unter den Clips verschiebt Kacheln und Spaltenköpfe stufenlos. Links stehen die Ebenenköpfe, rechts die Deckkraftregler. Import und **+ 8 slots** können für alle Ebenen gleichzeitig weitere Spalten bis Slot 64 anlegen. Import und Verschieben fügen ausgewählte Clips zusammenhängend ab dem Zielslot in die gewählte Ebene ein. Bestehende Clips werden bei einer Kollision weiter rechts geschoben. Lücken außerhalb des betroffenen Bereichs bleiben erhalten. Bei Kapazitätsmangel wird der ganze Vorgang abgewiesen.

Seit 0.11 enthält die Startvorlage jeden Generator und jede der 24 Demo-Dateien genau einmal. Die vier vorbereiteten Kategorien Generators/Motion/Stills/Shaders sind eine explizite Vorlage für eine neue Session, kein automatischer Importüberlauf. `InsertMissingSources` ist ein gesonderter, optionaler Core-Pfad für den Demo-Button: Vergleich nach Quelltyp und normalisiertem Pfad über alle Ebenen, dann atomare Einfügung der fehlenden Quellen in genau eine Zielebene. Normales Importieren/Kopieren bleibt ohne diese Filterung. Ein wirkungsloser Demo-Klick verändert weder Auswahl noch Verlauf oder Live-Zustand.

Ältere Sessions mit über 64 Slots werden nur dann gekürzt, wenn weder Clips noch Launch-Mappings den entfernten Bereich verwenden. Andernfalls schlägt das Laden mit einer Erklärung fehl, ohne die Datei oder die aktuelle Session zu ändern.

Kacheln sind 104 logische Pixel hoch und mit **Compact tiles** 74. **Select** erlaubt Mehrfachauswahl per Antippen ohne Launch; bei einer bereits markierten Kachel wird das Abwählen bis zum Loslassen verzögert, damit ein Gruppendrag möglich bleibt. Im Spielmodus lässt eine Wischgeste die Matrix scrollen. Cut/Move-here ist zusätzlich ohne Ziehen bedienbar. Native Touch-Bedienung muss noch am Gerät validiert werden.

Die Pfeiltasten bewegen den Fokus zur Nachbarkachel. Beim Erreichen einer Kachel außerhalb der Ansicht macht die Matrix sie sichtbar. **Enter** oder **Leertaste** starten im Spielmodus die fokussierte Kachel am gewählten Raster oder ändern im Auswahlmodus ihre Markierung. Im VJ-Modus öffnen **Umschalt+F10** und die **Menütaste** das Patch-Kontextmenü der fokussierten Kachel, sofern die Bearbeitung freigegeben ist. **Esc** schließt das Menü und gibt der Kachel den Fokus zurück. Fokusrahmen, Auswahlhaken und beschriftete Wiedergabestatus sind unabhängig sichtbar. **Booth view** im Hauptfenster dimmt die Kachelbilder. **F12** schaltet Blackout.

Die Core-Operationen `InsertClips` und `MoveClips` planen zuerst auf einer unabhängigen Slotliste. Ungültige/stale IDs, Kapazitätsfehler oder eine fehlende Ebene bewirken keine Teilmutation und kein Change-Event. `MoveClips(..., preview: true)` dient der Drop-Vorschau. Die Reihenfolge der Auswahl wird anhand der ursprünglichen Slots bestimmt, nicht anhand der Reihenfolge von Strg-Klicks.

Aktive Slots werden nach der Mutation anhand der vorher laufenden Clip-ID aufgelöst. Innerhalb einer Ebene bleiben Clip-Instanz, Uhr, PlaybackRevision, Pause und Decoder unverändert. Beim Entfernen aus einer Ebene endet die dortige Wiedergabe; eine andere Ebene wird nicht automatisch gestartet. Ebeneneffekte und Deckkraft bleiben bei der Ebene.

Benutzerdefinierte Launch-Mappings auf belegte Slots werden nach einer Anordnung anhand der vorherigen Clip-ID auf den neuen Ort umgesetzt. Zuordnungen auf zuvor leere Slots bleiben positionsgebunden. Clip-Effekt-Mappings behalten Effekt-ID und erhalten die neue Ebenen-ID. Das APC-Standardprofil und die Pad-LEDs verwenden die acht Positionen der gewählten APC-Bank. Die sichtbaren Slots und die APC-Bank werden getrennt angezeigt.

Die Spaltenköpfe sind Startknöpfe für alle belegten Zellen einer absoluten Spalte; leere Zellen lassen laufende Clips unverändert. Clip-/Spaltenstarts folgen dem globalen Beat-/Taktraster. Vorgemerkte Clips zeigen QUEUED und einen bernsteinfarbenen Rand. Beim Verschieben innerhalb derselben Ebene folgt die Vormerkung der Clip-ID; beim Löschen oder Ebenenwechsel entfällt sie dauerhaft. Bei 1100 DIP Fensterbreite passen Tempo, Raster und Warteschlange auf eine Zeile. [Transportsteuerung](TRANSPORT.md)

## Clips suchen

**Find clips…** unter der Matrix oder **Strg+F** öffnet die Suche über alle belegten Plätze im Set. Die Suchbegriffe können im Clipnamen, im Ebenennamen oder in einer zugehörigen Spalten-, Bereichs- oder Clipgruppe stehen. Die Treffer zeigen die Ebene und die absolute Slotnummer. Auch mehrere gleich benannte Platzierungen lassen sich so unterscheiden.

**Show in matrix** scrollt zur Platzierung und wählt sie aus. Die Wiedergabe und die APC-Bank bleiben dabei erhalten. Die Suche funktioniert auch im Performance-Schreibschutz. Während der Dialog offen ist, schließt **Esc** die Suche und **F12** schaltet Blackout. Verschobene Clips werden beim Bestätigen anhand ihrer ID gefunden. Treffer aus einem ersetzten Set oder inzwischen entfernte Clips werden abgewiesen.

Die Suche orientiert sich an der Filterbarkeit des [VDMX Media Bin](https://docs.vidvox.net/vdmx/vdmx_plugins#media-bin) und an der Navigation zu Treffern im [TouchDesigner Search Dialog](https://derivative.ca/UserGuide/SearchReplace_Dialog).

## Farbgruppen

**Direkt in der Matrix anlegen.** Oben rechts **New group…** öffnen und einen Auswahlmodus wählen.

- **Draw area** zeigt beim Ziehen einen Rahmen. An einer sichtbaren Kachel beginnen und bis zur gegenüberliegenden Ecke ziehen. Beide Eckzellen können leer sein. Beim Loslassen öffnet sich der Editor mit den gewählten Zeilen und Spalten.
- **Pick clips** sammelt einzelne Clips aus beliebigen Ebenen. Anklicken fügt einen Clip hinzu, erneutes Anklicken entfernt ihn aus der Auswahl. Die Auswahl bleibt beim Scrollen erhalten. **Name group…** öffnet den Editor mit den gewählten Clips.

Während der Auswahl sind Clipstarts über die Matrix ausgesetzt. **Cancel** oder **Esc** verwirft die Auswahl. Der Performance-Schreibschutz und Änderungen am Matrixaufbau beenden den Auswahlmodus. Im Editor Name und Farbe wählen und **Add group** drücken. Das Anlegen wird als ein Undo-Schritt gespeichert.

**Gruppen im Editor verwalten.**

1. **Groups…** oberhalb der Ebenennamen öffnet den Editor. Rechts oben **Column groups**, **Area groups** oder **Clip groups** wählen und mit **New group** einen Entwurf beginnen.
2. Einen Namen mit bis zu 64 Zeichen eingeben. Eine Farbkachel wählen oder einen sechsstelligen RGB-Hexwert wie `#7996B5` eingeben.
3. Bei **Column groups** die erste und letzte Spalte angeben. Für **Area groups** zusätzlich die erste und letzte Ebene wählen. Die Nummerierung beginnt bei 1. Beide Grenzen gehören zur Gruppe. Die Markierungen können freie Zellen einschließen. **+ 8 slots** legt bei Bedarf weitere Spalten an.
4. Bei **Clip groups** die gewünschten Clips in der Liste anklicken. Ein zweiter Klick hebt die Auswahl auf. Die Liste erlaubt Clips aus mehreren Ebenen mit beliebigen Lücken. Sie enthält freie Clips und die bisherigen Mitglieder der bearbeiteten Gruppe.
5. **Add group** übernimmt den Entwurf. Den Eintrag im Editor mit **Save group** bearbeiten oder über **Remove group** entfernen. Ein Klick auf den Streifen einer Spaltengruppe öffnet ihren Eintrag direkt.
6. **Save** oder **Strg+S** speichert die Gruppen mit dem Set. **Export portable package…** nimmt sie in das `.mixpack` auf.

Spaltengruppen markieren durchgehende Spalten über alle Ebenen. Ihr Streifen scrollt mit den Spaltenköpfen. Der Name beginnt am linken Rand des sichtbaren Teilbereichs.

Bereichsgruppen zeichnen einen benannten Rahmen um feste Zeilen und Spalten. Die Ansicht schneidet den Rahmen am Rand der sichtbaren Matrix ab. Die Kachelhöhe bleibt einheitlich. Wenn eine Ebene entfernt wird, bleiben die Koordinaten im verbliebenen Raster verankert. Hinausragende Grenzen werden gekürzt. Ein vollständig außerhalb liegendes Rechteck entfällt. Undo stellt die ursprünglichen Grenzen gemeinsam mit der Ebene wieder her.

Clipgruppen zeigen auf den Mitgliedskacheln eine farbige Beschriftung. Diese folgt der Clip-ID auch bei einem Ebenenwechsel. Kopien beginnen ohne Gruppenzugehörigkeit. Das Löschen oder Ersetzen eines Clips entfernt seine Mitgliedschaft. Sobald das letzte Mitglied entfällt, wird die Gruppe entfernt. Undo stellt die Mitgliedschaften gemeinsam mit den ursprünglichen Clips wieder her.

Eine Spalte kann zu höchstens einer Spaltengruppe gehören, eine Zelle zu höchstens einer Bereichsgruppe und ein Clip zu höchstens einer Clipgruppe. Verschiedene Gruppentypen können dieselbe Zelle markieren.

Anlegen, Ändern und Entfernen sind jeweils ein Undo-Schritt. **Cancel** verwirft offene Eingaben. Der Performance-Schreibschutz sperrt Gruppenänderungen. Anlegen und Bearbeiten greifen weder in die laufende Wiedergabe noch in die APC-Zuordnung ein.

## Zuständigkeiten

- `Core/ClipArrangement.cs`: Platzierung, Kapazitätsplanung, wachsende Slots, MIDI-/Playback-Zuordnung.
- `Core/ClipSelection.cs`: Mehrfachauswahl einer Ebene, Range/Toggle, stabile IDs.
- `Core/MatrixColumnGroup.cs`, `Core/MatrixAreaGroup.cs`, `Core/MatrixClipGroup.cs` und `Desktop/MatrixGroups.cs` verwalten gespeicherte Farbangaben, Spaltenbereiche, Rechtecke und Mitglieder sowie ihre Anzeige in der Matrix.
- `Core/ClipEditing.cs`: unabhängige Gruppenkopien, atomare Gruppenlöschung und Benennung.
- `Core/EditHistory.cs` und `Desktop/Editing.cs`: Undo/Redo ohne Wiedergabeneustart, UI-Zwischenablage, Benennungsdialoge und Preset-Dateidialoge. Siehe [EDITING.md](EDITING.md).
- `Core/ClipPresentation.cs`: Quelltyp und getrennte Herkunftskennzeichnung.
- `Desktop/ClipMatrix.cs`: horizontale Matrixnavigation, APC-Bank, Pointer-Schwelle, Drag-Daten, Drop-Ziele, Cut/Move-here und Batch-Import.
- `Media/MediaImport.cs`: lokale Dateityp-Erkennung und geordnete Import-Vorbereitung mit Einzeldatei-Fehlermeldungen.
- `Core/MediaResources.cs`: deduplizierte Quellen und neue, unabhängige Platzierungen; `Desktop/MediaLibrary.cs` / `MediaLibraryWindow.cs`: Bibliotheksfenster, Gruppen-Drops, Fortschritt und Abbruch.
- `Media/ThumbnailExtractor.cs`: begrenzte FFmpeg-Einzelbilddekodierung, transparente Ränder und Abbruch.
- `Desktop/ThumbnailCache.cs`: nach Quelle und Dateistand geteilter Cache für bis zu 128 Bilder mit zwei parallelen Aufträgen. Ein Sichtbarkeits-Update liest den Dateistand gemeinsam genutzter Quellen einmal. In, Out und Posterzeit bilden bei Bedarf eigene Cache-Einträge. Fertige Bilder und Fehler melden sich gesammelt bei der Oberfläche.
- `Desktop/Rendering/ShaderThumbnails.cs`: GPU-Standbilder für Generatoren und lokale Shader, höchstens ein Bild je Rendercallback, eigener wiederverwendbarer 160×90-Framebuffer.
- `Media/DemoLibrary.cs` und `Desktop/DemoMedia.cs`: Manifestvalidierung für 24 eigene Dateien, eindeutige Startvorlage und nur fehlende Demo-Quellen in eine gewählte Ebene einfügen; kein automatischer Medien-Launch.
- `Core/ProjectStorage.cs` liest Sessions 1–18 und Pakete 6–18. Schema 18 erhält vorhandene Spaltengruppen und speichert Bereichs- und Clipgruppen mit stabilen IDs.

Internes Drag-and-drop verwendet ein prozesslokales, typisiertes Avalonia-Datenformat mit Projektidentität, Ebene und Clip-IDs. Externe Dateien verwenden `DataFormat.File`; Pfade werden vor dem asynchronen Import kopiert. Die native Datenübertragung wird nicht nach Ende des Drop-Events weiter benutzt. Der Import schreibt ausschließlich Sessionreferenzen, niemals die Originaldateien.

Die Einbindung folgt den [Avalonia-12-Hinweisen zu Drag-and-drop](https://docs.avaloniaui.net/docs/how-to/drag-and-drop-how-to): PointerPressed-Argumente für den verzögerten Drag-Start aufbewahren, Transfer vom Framework freigeben lassen und DragEffects im Ziel setzen. Neue Pakete waren nicht nötig.

## Nächster Ausbau

Die Medienbibliothek mit eigenen Ressourcen-IDs, Quellenmetadaten, Suche und geteilten Thumbnails ist vorhanden. Jede Platzierung erzeugt eine unabhängige Clip-Instanz; Umordnen verschiebt weiterhin dieselbe Instanz. Gruppen aus der Bibliothek lassen sich per Copy-Drop in genau eine Ebene einfügen. Quellenimport und Platzierung sind getrennte, jeweils rückgängig zu machende Schritte. Details: [MEDIA_LIBRARY.md](MEDIA_LIBRARY.md). YouTube-Einzelvideos und seit 0.13 begrenzte Shadertoy-Image/Common-Links sind importierbar; siehe [SHADERTOY_IMPORT.md](SHADERTOY_IMPORT.md).

Undo/Redo für ganze Anordnungsoperationen, Copy/Paste, Gruppenlöschen und Bibliotheks-Drop sind umgesetzt. Über die Bankpfeile, Tastatur, Drag-Hover oder erlernte MIDI-Taster kann man die APC-Bank wählen und zu ihrer Achtergruppe springen. Die freie Scrollposition gehört zur Ansicht. Slotzahl und APC-Bank gehören zur Session. Weitere Schritte sind Strg-Drag zum Duplizieren und vertikale Navigation beim Ziehen an den Matrixrand.
## Kompakte Bedienung

**Compact tiles** zeigt niedrigere Clip-Kacheln. Clipnamen können an Wortgrenzen auf zwei Zeilen umbrechen. Der Tooltip zeigt den vollständigen Namen. **Hide inspector** legt Program und Cue-Bedienung über die Matrix, sodass die Clipspalten die volle Breite nutzen. Sobald der Clip-Tab ausgeblendet ist, stehen Name und Slot der aktuellen Kachel unter dem Setnamen. **View** zeigt die sichtbaren Spalten. **APC** zeigt den Bankbereich des Controllers.

