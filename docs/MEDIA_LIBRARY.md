# Medienbibliothek und Import · 0.10

## Ressourcen und Platzierungen

`Core/MediaResources.cs` trennt `MediaResource` von `ClipDefinition`. Eine Ressource hat eine stabile ID sowie Name, Quelltyp, Quelle und optionale Herkunft/Attribution. Jede Platzierung hat eine eigene Clip-ID, Effekte, Padfarbe und Laufzeitzustand. `CreateClip` erzeugt eine frische Instanz ohne Effekte/MIDI-Zuordnungen. Die Matrix-Zwischenablage bleibt davon unabhängig und kopiert auch die Clip-Effektkette.

Gleicher Quelltyp und gleicher Pfad werden dedupliziert; unter Windows werden Groß-/Kleinschreibung und Pfadtrenner vereinheitlicht. Import-/Ladepfade werden zuvor absolut aufgelöst. Kein Inhalts-Hashing, keine Dateikopie, keine automatische Auflösung von Symlinks. Herkunft/Attribution bleiben zusätzlich an bestehenden Clip-Instanzen erhalten; die Ressource übernimmt beim ersten Registrieren die Quellenmetadaten.

Das Maximum ist 2.048 Ressourcen pro Session. `AddResources` plant vor jeder Änderung. `InsertClips` registriert neue Quellen erst nach erfolgreicher 64-Slot-Prüfung und innerhalb desselben Undo-Schritts. `PlaceResources(..., preview: true)` ist rein lesend. Importierte Bibliotheksquellen überleben das Undo einer späteren Platzierung. `RemoveResources` lehnt gemischte Auswahlen mit noch verwendeten Quellen vollständig ab. Keine dieser Operationen verändert Originaldateien.

## Persistenz

Seit Schema 4 bestehen `Resources` und `ClipDefinition.ResourceId`; das aktuelle Schema 6 enthält zusätzlich Transportwerte und MIDI-Werteabholung und erhält diesen Vertrag unverändert. Um den bestehenden Renderer-/Decodervertrag beizubehalten, tragen Clips weiterhin Quelltyp und Pfad; die Validierung fordert Konsistenz mit der referenzierten Ressource. Doppelte Ressourcen-IDs/-Quellen, fehlende Verweise, abweichende Quelltypen/-Pfade und Kollisionen mit Clip-IDs werden abgewiesen.

Schema 1–3 migriert die vorhandenen Clips zu einer Ressourcenliste. Clip-/Effekt-IDs und MIDI-Zuordnungen bleiben bestehen; bereits bestehende Schema-4-Ressourcen behalten ihre IDs. Relative Pfade werden gegen den Sessionordner aufgelöst; bei alten Sessions werden danach auch relative Pfadaliasse zusammengeführt. Unplatzierte Ressourcen werden gespeichert, Pfade wie bei Clips relativ geschrieben. Das gesamte Sessiondateilimit bleibt 4 MiB. Ältere Anwendungen ohne Schema-6-Unterstützung können neu gespeicherte Sessions nicht laden.

## Fenster, Auswahl und Drag-and-drop

`Desktop/MediaLibraryWindow.cs` ist ein eigenes nichtmodales Fenster. Suche und Typfilter begrenzen die sichtbaren Ergebnisse; die Auswahl bleibt über Filter und Seiten erhalten. Der Zähler weist darauf hin. Reihenfolge der Einfügung ist die Ressourcen-/Importreihenfolge, unabhängig von der Reihenfolge der Markierungen. 16 Zeilen pro Seite begrenzen Zahl der Controls und angefragten Vorschaubilder. Checkboxen und die Schaltfläche zum Einfügen bilden den Touch-Bedienweg; native Maus-Drags transportieren projektgebundene Ressourcen-IDs und verwenden Copy, Matrix-Umordnungen weiterhin Move.

`Desktop/MediaLibrary.cs` verbindet das Fenster mit der Matrix, behandelt Datei-/Clip-/YouTube-/Shadertoy-Link-Drops und hält das Einfügeziel aktuell. YouTube-Downloads sind seit 0.8 vorhanden; das Herkunfts-Badge bleibt unabhängig vom lokalen MP4-Wiedergabeformat. Shadertoy-Single-pass-Links mit optionalem Common-Code sind seit 0.13 vorhanden, einschließlich API-/GLSL-/JSON-Import, GPU-Vorprüfung und lokalem Cache; siehe [SHADERTOY_IMPORT.md](SHADERTOY_IMPORT.md). Matrixclips werden beim Ablegen in die Bibliothek nicht entfernt; ihre automatisch registrierten Quellen werden ausgewählt.

Matrix und Bibliothek teilen `ThumbnailCache`: zwei gleichzeitige Jobs, höchstens 128 fertige Bilder. Angefragt werden maximal 64 Matrixkacheln plus 16 Bibliothekszeilen. Identische Quellen teilen Bitmap und Decodearbeit. Shader-Poster laufen weiterhin im vorhandenen GL-Kontext; ein ungültiger inaktiver Shader ersetzt keine Live-Diagnose. Beim Schließen/Seitenwechsel entfallen die nicht mehr sichtbaren Aufträge. Fehlende Dateien werden in sichtbaren Zeilen nachgeprüft; der Missing-only-Filter wird mit Refresh neu ausgewertet.

## Abbrechbare Vorbereitung

`MediaImport.PrepareBatch` akzeptiert `CancellationToken` und Fortschrittsmeldungen. Es prüft Existenz und Endung und sammelt einzelne Fehler, führt aber keine Codec-Konvertierung oder vollständige Mediendekodierung durch. Fortschritt wird höchstens je 16 Einträge und am Ende gemeldet. Das komplette Ergebnis liegt erst nach erfolgreicher Vorbereitung vor.

Der Host führt die Vorbereitung in `Task.Run` aus und übernimmt sie synchron auf dem UI-/Control-Besitzer. Vor dem Commit werden Abbruch, Projektidentität und der aktuelle Zielzustand geprüft. Bei Abbruch werden weder Bibliothek noch Matrix verändert. Ein Sessionwechsel verwirft das Ergebnis; beim Schließen wird abgebrochen. Späte Fortschrittsmeldungen werden anhand der Jobidentität verworfen. Ein laufender synchroner Dateisystemzugriff kann nicht sofort abgebrochen werden; die nächste Tokenprüfung folgt nach seiner Rückkehr.

## Video-Proxys erstellen

In **Media library** die gewünschten Videos markieren und **Create video proxies** wählen. Die Auswahl gilt über Suchfilter und Seiten hinweg. Fluxelier berücksichtigt die Videoquellen der Auswahl und verwendet bereits gültige Proxy-Zuordnungen weiter. **Cancel operation**, das Schließen der Bibliothek und ein Fehler verwerfen den gesamten Auftrag. Die Anzeige nennt das gerade verarbeitete Video und zeigt den Fortschritt über den ganzen Auftrag.

Das installierte FFmpeg erstellt tonlose Dateien mit einzeln kodierten Bildern. Normale 8-Bit-Videos in YUV 4:2:0 mit geraden Abmessungen werden als MPEG-4 in MP4 gespeichert. Für andere Quellen, etwa Videos mit Alpha, verwendet Fluxelier FFV1 in Matroska. Das Profil passt Videos ohne Hochskalieren in 1280 × 720 beziehungsweise 720 × 1280 im Hochformat ein. FFV1-Dateien können größer als das Original ausfallen. Die Metadatenprüfung setzt eine bekannte Dauer und Bildrate voraus und vergleicht beide Werte sowie das Seitenverhältnis.

Nach vollständiger Prüfung speichert Fluxelier die fertigen Dateien unter `%LOCALAPPDATA%/VideoMixer/Media/Proxies` und verknüpft sie in einem Undo-Schritt. Temporäre Dateien eines abgebrochenen oder fehlgeschlagenen Auftrags werden aufgeräumt. Fertige Dateien bleiben für Redo und andere Sessions erhalten. Der nächste Start einer Platzierung nutzt den zugeordneten Proxy, sofern beide Dateien noch zur geprüften Version passen. Platzierungen mit **Use original pixel size**, die Set-Qualität **4K · source detail** und portable Pakete verwenden die Originaldateien. [Wiedergabe mit Proxys](CLIP_PLAYBACK.md)

## Mediendetails und Relinking

`Media/MediaProbe.cs` liest per externem ffprobe den ersten Video-/Bildstream: Codec, Dimensionen, Bildrate, Dauer und Pixelformat. Ein einzelner Prozess läuft höchstens acht Sekunden; stdout/stderr sind begrenzt, zugelassene Protokolle sind file/pipe. Probe-Budget: 5 MB und drei Sekunden Analyse; die Angaben sind kein vollständiger Integritätstest. Es wird keine Audiospur abgespielt. Bilder erhalten keine irreführende Standard-FPS/-Dauer. Shader werden bis 128 KiB gelesen und gegen `ShaderSourceRules` geprüft; GPU-Kompilierung bleibt Aufgabe des Renderers.

`MediaProbeCache` serialisiert Analysen und hält bis zu 128 erfolgreiche Ergebnisse nach Typ/Pfad/Dateigröße/Änderungszeit. Fehler werden nicht dauerhaft gecacht. Dateiänderungen während eines Auftrags verhindern die Übernahme des Ergebnisses. Es gibt keine automatische Analyse der gesamten Bibliothek und keine Schemaänderung. `FfmpegLocator.FindProbe` sucht zuerst `VIDEOMIXER_FFPROBE`, dann neben dem gefundenen FFmpeg und schließlich im PATH.

`RelinkPlanner.Search` erzeugt ausschließlich Vorschläge nach vollständigem Dateinamen (Windows ohne Beachtung der Großschreibung). Die Suche läuft in einem gewählten Ordner und bis zu 64 Unterordnerebenen; Reparse-Points und unzugängliche Ordner werden übersprungen. Mehr als 20.000 betrachtete Dateien brechen die Suche ohne Teilübernahme ab. Mehrere Treffer, zwei fehlende Quellen mit demselben Ziel und bereits von anderen Ressourcen belegte Ziele bleiben gesperrt. Es wird keine Inhaltsidentität behauptet.

`Desktop/RelinkReviewWindow.cs` zeigt höchstens 16 Vorschläge je Seite, vollständige alte/neue Pfade, Fehlerstatus, Checkboxen und explizites Apply. `MediaRelinking.cs` bindet Suche/Dateidialog an das ursprüngliche Projekt und prüft vor dem Commit erneut die Quellen-IDs/-Pfade. `RelinkValidation.PrepareAsync` prüft sämtliche ausgewählten Dateien auf Existenz, gleichen Quelltyp und lesbare Metadaten bzw. Shadervertrag. Fehler, Abbruch und veraltete Vorschläge führen zu keiner Änderung; Dateisystemzugriffe können den Abbruch bis zu ihrer Rückkehr verzögern.

`Core/ResourceRelinking.cs` ersetzt Ressourcenpfade und die Pfade aller zugehörigen Platzierungen in einem Undo-Schritt. Core greift dafür nicht auf das Dateisystem zu. Auch unplatzierte Ressourcen werden unterstützt. Bestehende Clip-/Effektobjekte sowie IDs, Namen, Farben, Herkunft und MIDI-Zuordnungen bleiben erhalten. Undo speichert nur Pfade und setzt keine Live-Werte zurück. `MediaPool` vergleicht zusätzlich den beim Decoderstart erfassten Pfad: Nur tatsächlich geänderte aktive Quellen werden neu geöffnet, Pause bleibt erhalten, gestoppte Clips bleiben gestoppt. Dies beginnt bei der ersten Videoposition; die Ebenen-/Effektuhr läuft unverändert weiter. Decoder- und Thumbnail-Aufträge erfassen einen Pfad-Snapshot, damit eine spätere Änderung nicht unbemerkt ihren Auftrag verändert.

Wiederherstellung einer Datei am unveränderten Pfad ist kein Relink-Schritt. Nach einem Decoderfehler den Clip erneut starten. Die Quellprüfung beseitigt keine späteren Decodefehler oder Shader-Compilerfehler. Originaldateien werden niemals verschoben, überschrieben oder gelöscht.

Seit 0.14 lassen sich `.vmshader`-Pakete mit eingebetteten lokalen Bildern wie normale Shaderdateien importieren, in der Bibliothek speichern und in die Matrix ziehen. Herkunft/Attribution aus dem Paket bleiben erhalten; Inspect zeigt die Kanalanzahl. Details: [SHADER_TEXTURES.md](SHADER_TEXTURES.md).

## Grenzen / nächste Schritte

- Keine globale, projektübergreifende Bibliotheksdatenbank, keine Ordnerüberwachung und keine Medienpakete.
- Keine automatische Transkodierung lokaler Dateiimporte, Inhalts-Hashes, Dateisammlung oder vollständige Frame-Validierung. Der YouTube-Import besitzt seinen eigenen MP4-Konvertierungsschritt.
- Maximal eine Import-/Analyse-/Suchvorbereitung gleichzeitig; Fortschritt und Abbruch laufen über dieselben Bedienelemente. YouTube-Einzelvideos mit lokaler Wiederverwendung und Konvertierung sind vorhanden; eine parallele Job-/Linkwarteschlange ist offen. Siehe [YOUTUBE_IMPORT.md](YOUTUBE_IMPORT.md).
- Tatsächliche Maus-Drags zwischen Fenstern und Touch-Gesten müssen am Gerät geprüft werden. Automatisiert sind die gerouteten Datei-/Ressourcen-Drops, Auswahl/Suche/Seiten, Abbruch, Cache und GPU-Ausgabe abgedeckt.
