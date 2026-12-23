# Show-Vorbereitung · Fluxelier 0.29

Etappe A aus dem Alternativenvergleich: Recovery, Medienprüfung, Laufzeitdiagnose, Bibliotheksvorschau, individuelle Poster und Schutz vor Spaltenstarts. Eigener Code auf den bestehenden Komponenten; keine fremden Implementierungen oder neuen Pakete.

## Recovery

Nach Änderungen schreibt die Desktop-/Node-Oberfläche beim nächsten freien Heartbeat und danach höchstens alle 20 Sekunden einen separaten Snapshot nach `%LOCALAPPDATA%/VideoMixer/Recovery`. Pro laufender Instanz gibt es eine zufällige Datei und eine exklusiv gehaltene Besitzdatei. Es werden höchstens 16 Snapshots aufbewahrt, jeder maximal 6 MiB einschließlich des bis zu 4 MiB großen Projekts. Ein voller Speicher erzeugt einen sichtbaren Hinweis; alte, ungespeicherte oder beschädigte Dateien werden nicht automatisch entfernt. Kein Snapshot bei unverändertem Projekt, kein historisches Versionsarchiv und keine Kopie der Medien.

Beim Start werden verfügbare Snapshots angeboten; **Save ▾ → Recovery…** öffnet die Liste später erneut. Laufende andere Instanzen werden ausgelassen. **Restore selected** prüft den Inhalt, fragt gegebenenfalls nach den Änderungen der aktuellen Session und öffnet die Wiederherstellung **gestoppt, als ungespeichertes Projekt ohne Dateiziel**. Die exklusiv gehaltene Besitzdatei wird an die aktuelle Instanz übertragen; der vorhandene dauerhafte Snapshot bleibt ohne Lösch-/Schreiblücke erhalten. Damit funktioniert Restore auch bei vollständig belegtem Recovery-Speicher. Das nächste Save fragt nach einem Ziel. Ein veralteter Listeneintrag wird abgewiesen; fehlerhafte Dateien bleiben für eine bewusste Entscheidung erhalten. **Delete selected snapshot** entfernt ausdrücklich nur den gewählten Recovery-Snapshot. **Keep for later** verändert ihn nicht.

Ein erfolgreiches Speichern ohne zwischenzeitliche Änderungen, ein bestätigter Projektwechsel oder normales Schließen nach Save/Discard entfernt nur den Snapshot der eigenen Instanz. Cancel behält ihn. Es gibt keine automatische Wiederaufnahme von Clips, keine neuen Netzwerkverbindungen und kein Wiederholen unsicherer Node-Befehle. Die ursprüngliche Sessiondatei wird niemals durch Recovery überschrieben. Snapshot-Dateien enthalten lokale Medienpfade und Projektwerte, aber keine Laufzeit-Decoderdaten, API-Schlüssel oder Pairing-Einladungen. Ein Stromausfall unmittelbar vor dem nächsten Snapshot kann die jüngsten Änderungen verlieren; atomarer Austausch ist keine Garantie gegen jeden Hardwarefehler.

## Show check & diagnostics

**Save ▾ → Show check & diagnostics…** prüft einen unabhängigen Snapshot der gesamten Medienbibliothek einschließlich unplatzierter Quellen:

- fehlende lokale Dateien und fehlendes FFmpeg/ffprobe;
- Bild-/Videometadaten, Shader-Quellregeln und lokale Bundle-Ressourcen;
- In-Punkte außerhalb der gemeldeten Quelldauer, zu lange Out-Punkte und Poster hinter EOF;
- Hinweise auf Quellen oberhalb 1080p oder 60 fps, die mit tatsächlicher Hardware getestet werden sollten.

**Check media now** prüft Metadaten und Dateien. Befunde bieten passende Aktionen zum Neuverknüpfen, Öffnen der Matrixkachel, Trimmen oder Wählen eines Posters. Für Geräte und Werkzeuge öffnen die Aktionen die lokale Eingangsvorschau bzw. Systeminfo. Die Reparaturen verwenden die bestehenden Dialoge und deren Übernahme-, Undo- und Sperrregeln. Nach einer Set-Änderung die Prüfung erneut ausführen.

Für VJ-Spalten zählt die Prüfung die Dateidecoder der Node-Patches, die der Spaltenstart gemeinsam anfordert. Eine Datei an mehreren Eingängen desselben Patches zählt einmal, dieselbe Datei auf zwei Ebenen zweimal. Generatoren benötigen keinen Dateidecoder. Geschützte Ebenen und leere Slots nehmen am Spaltenstart nicht teil. Überschreitet die Spalte die Grenze von acht Decodern, führen die Schaltflächen direkt zu den beteiligten Kacheln. Die aktuelle Belegung einschließlich separat gestarteter Patches steht in der Live-Diagnose.

**Test next cue** prüft ausdrücklich den in **Show → Play** gewählten nächsten Cue. Für höchstens acht Ziele nacheinander prüft Fluxelier das erste dekodierbare Video- oder GIF-Bild am In-Punkt, lädt Bilder und kompiliert Shader in einer eigenen kleinen GL-Fläche. Fehlende Platzierungen, Looks und nicht vorbereitbare Kameraquellen erscheinen am betroffenen Ziel. Kameraaufnahmen und Node-Tests haben eigene Bedienwege. **Cancel test** oder das Schließen beendet die lokale Prüfung. Änderungen an Cue und Projekt sowie während der Prüfung erkannte Dateiänderungen entwerten das Ergebnis. Test, **Prepare** und **Go** sind getrennte Schritte. Die Auswertung betrifft den Quellstart und die Shader-Kompilierung auf diesem Rechner. Vollständige Wiedergabe, Effektkette und Ausgabe werden bei der Show-Probe überprüft.

Live-Diagnose zeigt FPS, FX-Pässe, Median/p95 der letzten maximal 120 CPU-Rendercallbacks pro sichtbarer Renderfläche und den Zustand aktiver Medien-Decoder. Zeit bis zum ersten veröffentlichten Frame umfasst Start bzw. Bereichsänderung einschließlich serieller Aufräumzeit. Die letzte Pipe-Wartezeit misst das Lesen eines Frames, ohne beabsichtigtes Wiedergabe-Pacing. Pausierte/abgeschlossene Decoder behalten ihren letzten Messwert. CPU-Callbacks umfassen auch Uploads/Treiberwartezeiten; das ist **keine GPU-Zeit, kein Display-Latenznachweis und kein Dropped-Frame-Zähler**. Ab 0.31 ergänzt [Show](SHOW_PLAYBACK.md) einen begrenzten Prepared-/Outgoing-Pool und Clip-Fades. Die Diagnose zählt zusätzliche und noch bereinigte Quellen getrennt.

## Bibliotheksvorschau und Poster

In **Media library** genau eine Quelle markieren und **Preview source…** wählen. Die Vorschau erzeugt keinen Matrixplatz, setzt keine Live-Effekte voraus und spielt die vollständige Quelle in einem eigenen MediaPool ab. Go live wird hier nicht angeboten. Anschließend bei Bedarf wie bisher über Insert selected platzieren. Clips behalten die separate, platzierungsbezogene **Preview…** mit eingefrorenem Look und explizitem Go live.

**Clip → Poster…** zeigt dieselbe begrenzte Quellzeitleiste wie der Ausschnitteditor. Ein Frame innerhalb des vorhandenen In-/Out-Bereichs kann mit **Use displayed frame** als Tile-Poster übernommen werden. Apply wartet auf das tatsächlich angezeigte Ergebnis. **Use automatic poster** entfernt die Vorgabe. Cancel verwirft sie. Ein Undo-Schritt, keine neue Medienkopie, kein Live-Seek und keine Änderung anderer Platzierungen. Neu ausgewählte Ausschnitte starten ohne explizites Poster; Bereichsänderungen entfernen einen nicht mehr gültigen Posterzeitpunkt und Undo stellt beides wieder her.

Entwürfe folgen demselben Clip innerhalb seiner Ebene und werden bei Projekt-/Quell-/Bereichs-/Posterwechsel sowie beim Wechsel in eine andere Ebene ungültig. Der Dialog prüft auch Dateigröße und Änderungszeit. Thumbnail-Schlüssel enthalten Quelle, Größe, Änderungszeit, Bereich und Posterzeitpunkt; bei geänderten Dateien wird neu extrahiert. Kein Inhalts-Hash für Änderungen mit identischer Größe/Zeit und keine Framegenauigkeitszusage; EOF bleibt eine angenäherte vorangehende Quelle. Die Zeitangabe wird gespeichert, kein Bitmap in der Session.

## Spaltenstart-Schutz

**Set → Selected layer → Protect from column launches** schützt die ausgewählte Ebene. Die Matrix kennzeichnet sie mit **COLUMN PROTECTED**. Spaltenstarts über UI, MIDI oder Node-Steuerung überspringen diese Ebene; Einzelclipstarts, Stop und Fader bleiben bedienbar. Beim Einschalten werden nur bereits vorgemerkte **Spalten**starts dieser Ebene verworfen, nicht unabhängig vorgemerkte Einzelclipstarts. Undo stellt keine verworfenen Starts wieder her.

## Speicherung und Anschluss an Etappe B

Schema **10** ergänzt `ClipDefinition.PosterSeconds` und `LayerState.IgnoreColumnLaunch`. Sessions 1–9 sowie Pakete mit Schema 6–9 werden weiter gelesen; neue Pakete verwenden Schema 10. Für alte Dateien gelten automatische Poster und ungeschützte Ebenen. Neu gespeicherte Sessions benötigen 0.29+. Presetformat 2, Medienressourcen, Protokollversion und bestehende IDs bleiben unverändert.

Das minimale Zielmodell für Etappe B wird auf den bestehenden Adressen festgelegt, ohne einen zweiten Steuerpfad einzuführen:

| Ziel | Stabile Adresse | Regel |
| --- | --- | --- |
| Effektparameter | `ControlTarget(Action=EffectParameter, EffectId, ParameterKey)` | Null-Key bleibt legacy Amount; Schlüssel und Werte durch `EffectParameters` validieren. |
| Effektmix/-Bypass | `ControlTarget(Action, EffectId)` | Effekt-ID, niemals Inspector-Auswahl oder Kettenindex. |
| Ebenendeckkraft | `ControlTarget(LayerOpacity, LayerId)` | Ebene bleibt über Verschiebung/Bankwechsel adressiert. |
| Masterdeckkraft | `ControlTarget(MasterOpacity)` | Projektgebunden; keine implizite Übernahme in eine neue Session. |

Neue Makro-/Modulationsentwürfe müssen zusätzlich ursprüngliche Projekt- und Zielinstanzen revalidieren. Edit-Gesten gehen durch die History-APIs, Live/MIDI durch Execute/ApplyMidi und Pickup. Fehlende Ziele werden sichtbar ungültig; keine automatische Neuzuordnung anhand von Namen. Slot-basierte bestehende Cliptrigger sind keine Parameteradresse. Numerische Grundwerte, wirksame modulierte Werte und Zuständigkeit werden erst in Etappe B ergänzt; 0.29 führt noch keine Makros oder allgemeine Modulatoren ein.
